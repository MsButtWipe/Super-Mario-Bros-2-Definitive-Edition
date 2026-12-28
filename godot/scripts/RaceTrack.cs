using Nescafe;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// The game's side of a race: shows the computer players in the level, says how
/// far the real ones are, and lets someone who fell go on from where they were.
/// </summary>
public sealed class RaceTrack
{
    private const ushort XHi = 0x14, YHi = 0x1E, XLo = 0x28, YLo = 0x32, XVelocity = 0x3C, YVelocity = 0x46, State = 0x50, StateTimer = 0x82, HurtTimer = 0x85;
    private const ushort Character = 0x8F, InAir = 0x99, Ducking = 0x9A, Holding = 0x9C, Direction = 0x9D, Pose = 0xC7, Attributes = 0x64;
    private const ushort Horizontal = 0xEC, CameraYHi = 0xCA, CameraYLo = 0xCB, CameraHi = 0x04BE, CameraLo = 0x04C0;
    private const ushort ScreenX = 0x0428, ScreenYHi = 0x042A, ScreenYLo = 0x042B, PlayerLock = 0x041B, Health = 0x04C2, Star = 0x04E0;
    private const ushort Level = 0x0531, Area = 0x0532, InSubspaceOrJar = 0x0628, Palette = 0x0637, Size = 0x06F6, Graphics = 0x06F9;
    private const int Walking = 0, Standing = 2, DuckingPose = 4, Jumping = 6, Climbing = 10;
    private const ushort ScrollLock = 0x04FA;
    private const int CameraSpeed = 6;
    private const int SafeEvery = 10, SafeAge = 40, SpotsKept = 40;

    // The game's own: which sprites each character has, and their colors
    private static readonly byte[] Banks = { 0, 2, 3, 1 };
    private static readonly byte[][] Colors = { new byte[] { 0x01, 0x16, 0x27 }, new byte[] { 0x06, 0x25, 0x36 }, new byte[] { 0x01, 0x30, 0x27 }, new byte[] { 0x01, 0x2A, 0x36 } };

    private readonly CpuMemory _ram;
    private readonly Cpu _cpu;
    private readonly Smb2Code _code;
    private readonly Party _party;
    private readonly LevelRun _run;
    private readonly Race _race;
    private readonly OnlinePlayers _players;
    private readonly Dictionary<(int, int, bool, int), Appearance> _looks = new();
    private readonly List<(int Area, int X, int Y, int Frame)> _safe = new();
    private int _frame;

    public RaceTrack(Nescafe.Console console, Smb2Code code, Party party, LevelRun run, Race race, OnlinePlayers players)
    {
        (_ram, _cpu, _code, _party, _run, _race, _players) = (console.CpuMemory, console.Cpu, code, party, run, race, players);

        if (!code.Complete)
        {
            return;
        }

        void Hook(string name, Action action) => _cpu.SetHook(code.Offset(name), () =>
        {
            if (On)
            {
                action();
            }
        });

        Hook("FrameCommon", OnFrame);
        Hook("LevelCard", _safe.Clear);
        Hook("DeathSound", () => { if (!_party.Active && FindSpot() >= 0) _cpu.Jump((ushort)(_code.Address("DeathSound") + 5)); });

        // Coming back can be far away.
        Hook("CameraSpeed", () =>
        {
            if (!_party.Active && _ram.Read(ScrollLock) == 0 && Word(XHi, XLo) - 0x78 - CameraX is var away && Math.Abs(away) > CameraSpeed)
            {
                _cpu.A = (byte)Math.Clamp(away, -CameraSpeed, CameraSpeed);
            }
        });
        Hook("LoseLife", () => { if (!_party.Active) ComeBack(); });
    }

    private bool On => _run.Plan?.Kind == RunKind.Race && _race.Playing;

    private int Word(ushort hi, ushort lo) => (short)((_ram.Read(hi) << 8) | _ram.Read(lo));
    private int CameraX => Word(CameraHi, CameraLo);
    private int CameraY => Word(CameraYHi, CameraYLo);

    /// <summary>For the developer tools: the player is carried along with this racer.</summary>
    public static int Followed { get; set; } = -1;

    private void Carry()
    {
        if (Followed < 0 || !_race.Started || _ram.Read(0x0627) != 0 || _ram.Read(0x04EC) != 0)
        {
            return;
        }

        var spot = LevelRoute.Of(_race.Level).At(Race.RunOf(_race.Racers[Followed], _race.Clock));
        void Set(ushort at, int value) => _ram.Write(at, (byte)value);

        if (spot.Area != _ram.Read(Area))
        {
            foreach (var (address, value) in new (ushort, int)[] { (Area, spot.Area), (0x0533, (int)Math.Max(0, spot.X) >> 8), (0x04E8, spot.Area), (0x0534, 0), (0x0627, 1) })
            {
                Set(address, value);
            }

            if (spot.Y >= 240)
            {
                Set(0x0533, (int)spot.Y / 240);
            }

            return;
        }

        var (x, y) = ((int)spot.X, (int)spot.Y);
        Set(XHi, x >> 8);
        Set(XLo, x);
        Set(YHi, y >> 8);
        Set(YLo, y);
        Set(HurtTimer, 0x40);
        Set(YVelocity, 0);
        Set(XVelocity, 0);
        Set(State, 0);
        Set(Health, 0x1F);
    }

    private void OnFrame()
    {
        _frame++;
        Carry();

        if (_ram.Read(InSubspaceOrJar) != 0)
        {
            return;
        }

        var area = _ram.Read(Area);

        if (_party.Active)
        {
            foreach (var (player, x, y) in _party.Standing)
            {
                _race.Follow(player, area, x, y);
            }
        }
        else
        {
            var (x, y) = (Word(XHi, XLo), Word(YHi, YLo));
            _race.Follow(0, area, x, y);
            Remember(area, x, y);
        }

        DrawRunners(area);
    }

    // --- The computer players --------------------------------------------------

    private void DrawRunners(int area)
    {
        var route = LevelRoute.Of(_race.Level);

        for (var i = 0; i < _race.Racers.Count; i++)
        {
            var racer = _race.Racers[i];

            if (!racer.Bot || racer.Plan.Count == 0 || _race.Clock > racer.Finish + 0.4)
            {
                continue;
            }

            var now = Race.RunOf(racer, _race.Clock);
            var spot = route.At(now);

            if (spot.Area != area)
            {
                continue;
            }

            var x = (int)Math.Round(spot.X) - CameraX;
            var y = (int)Math.Round(spot.Y) - CameraY;

            if (x is < -300 or > 560 || y is < -48 or > 260)
            {
                continue;
            }

            var moves = Race.RunOf(racer, _race.Clock + 0.02) > now;
            var step = (_frame + (i * 3)) / 6;
            var pose = spot.How switch
            {
                LevelRoute.Walk => !moves ? _race.Started && _frame / 12 % 2 == 0 ? DuckingPose : Standing : step % 2 == 0 ? Walking : Standing,
                LevelRoute.Climb => Climbing,
                LevelRoute.Ride or LevelRoute.Door => Standing,
                LevelRoute.Wait => step % 6 < 3 ? Jumping : Standing,
                _ => Jumping,
            };
            var right = spot.How == LevelRoute.Climb ? step % 2 == 0 : spot.Way >= 0;
            _players.Draw(Look(racer.Look, pose, right), x, y, false);
            _ram.ExtraSprites.Add(new ExtraSprite { Note = new Mark(i, x, y - 1, MarkKind.Name, racer.Name[4..]) });
        }
    }

    /// <summary>What the game would draw for a character like that. It is asked once for every pose.</summary>
    private Appearance Look(int character, int pose, bool right)
    {
        var key = (character, pose, right, 0);

        if (_looks.TryGetValue(key, out var look))
        {
            return look;
        }

        var memory = new byte[0x800];

        for (var i = 0; i < memory.Length; i++)
        {
            memory[i] = _ram.Read((ushort)i);
        }

        void Set(ushort at, int value) => _ram.Write(at, (byte)value);

        var (a, x, y) = (_cpu.A, _cpu.X, _cpu.Y);
        var spriteX = (short[])_ram.SpriteX.Clone();
        var spriteBase = _ram.SpriteBase;
        Set(XLo, CameraX + 0x78);
        Set(XHi, (CameraX + 0x78) >> 8);
        Set(YLo, CameraY + 0x60);
        Set(YHi, (CameraY + 0x60) >> 8);
        Set(ScreenX, 0x78);
        Set(ScreenYLo, 0x60);
        Set(ScreenYHi, 0);
        Set(Character, character);
        Set(Pose, pose);
        Set(Direction, right ? 1 : 0);
        Set(Ducking, pose == DuckingPose ? 1 : 0);
        Set(Attributes, 0);
        Set(Graphics, Banks[character]);

        foreach (var at in new[] { State, StateTimer, HurtTimer, Holding, InAir, Star, Size })
        {
            Set(at, 0);
        }

        look = new Appearance { Graphics = Banks[character], Colors = Colors[character], Sprites = _players.Capture() };

        for (var i = 0; i < memory.Length; i++)
        {
            // The stack goes on below what is in use now.
            _ram.Write((ushort)i, memory[i]);
        }

        spriteX.CopyTo(_ram.SpriteX, 0);
        _ram.SpriteBase = spriteBase;
        (_cpu.A, _cpu.X, _cpu.Y) = (a, x, y);
        return _looks[key] = look;
    }

    // --- Losing a life, which only costs time ----------------------------------

    private void Remember(int area, int x, int y)
    {
        if (_frame % SafeEvery == 0 && _ram.Read(State) == 0 && _ram.Read(InAir) == 0 && _ram.Read(HurtTimer) == 0 && _ram.Read(PlayerLock) == 0 && (y & 15) == 0)
        {
            _safe.Add((area, x, y, _frame));

            if (_safe.Count > SpotsKept)
            {
                _safe.RemoveAt(0);
            }
        }
    }

    /// <summary>The last safe place a moment before it happened, which has to be on the screen.</summary>
    private int FindSpot()
    {
        var area = _ram.Read(Area);
        return _ram.Read(InSubspaceOrJar) != 0 ? -1
            : _safe.FindLastIndex(s => s.Area == area && _frame - s.Frame > SafeAge && s.X - CameraX is > 8 and < 232 && s.Y - CameraY is > 0 and < 200);
    }

    private void ComeBack()
    {
        var found = FindSpot();

        if (found < 0)
        {
            return; // the game starts the area over
        }

        var spot = _safe[found];

        // When the same place goes wrong again, it is one before that, if there is one.
        _safe.RemoveRange(Math.Max(1, found), _safe.Count - Math.Max(1, found));

        void Set(ushort at, int value) => _ram.Write(at, (byte)value);

        Set(XHi, spot.X >> 8);
        Set(XLo, spot.X);
        Set(YHi, spot.Y >> 8);
        Set(YLo, spot.Y);
        Set(ScreenX, spot.X - CameraX);
        Set(ScreenYHi, 0);
        Set(ScreenYLo, spot.Y - CameraY);
        Set(Health, 0x1F);
        Set(HurtTimer, 0x7F);
        Set(Pose, Standing);
        Set(Graphics, Banks[_ram.Read(Character) & 3]);

        foreach (var at in new[] { State, StateTimer, XVelocity, YVelocity, InAir, Ducking, Holding, PlayerLock, Size })
        {
            Set(at, 0);
        }

        _cpu.Return();
    }
}
