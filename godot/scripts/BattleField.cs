using Nescafe;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// The game's side of the 35 player battle: notices beaten enemies, coins and
/// mushrooms, lets the enemies of others in at the edge of the view, uses the
/// items, and ends it for a player who loses a life or runs out of time.
/// </summary>
public sealed class BattleField
{
    private const ushort XHi = 0x14, YHi = 0x1E, XLo = 0x28, YLo = 0x32, PlayerState = 0x50, HurtTimer = 0x85, Character = 0x8F, Direction = 0x9D;
    private const ushort ObjectXHi = 0x15, ObjectYHi = 0x1F, ObjectXLo = 0x29, ObjectYLo = 0x33, State = 0x51, Type = 0x90, DataOffset = 0x0441, SpawnsDoor = 0x049B;
    private const ushort CameraYHi = 0xCA, CameraYLo = 0xCB, Horizontal = 0xEC, LastPage = 0x053F, PlayerLock = 0x041B;
    private const ushort Health = 0x04C2, MostHearts = 0x04C3, Quake = 0x04C4, StarTimer = 0x04E0, Lives = 0x04ED, StopwatchTimer = 0x04FF;
    private const ushort Level = 0x0531, Area = 0x0532, AreaTransition = 0x0627, InSubspaceOrJar = 0x0628, Cherries = 0x062A, Coins = 0x062B;
    private const ushort Size = 0x06F6, Graphics = 0x06F9, Music = 0x0600, Sound2 = 0x0604, Sound3 = 0x0605;
    private const byte InvincibleMusic = 0x10, GrowSound = 0x20, QuakeSound = 0x04;
    private const int Active = 1, Dead = 2, Heart = 0, NoData = 0xFF;
    private const int CoinWorth = 5;

    private static readonly byte[] Banks = { 0, 2, 3, 1 }; // the sprites of each character

    /// <summary>
    /// The enemies that can go to someone else. Their place here is how they are
    /// sent. Only those whose pictures are there in every world.
    /// </summary>
    public static readonly byte[] Kinds = { 0x01, 0x03, 0x02, 0x04, 0x06, 0x05, 0x07, 0x0D, 0x0E, 0x09, 0x10, 0x0F, 0x24, 0x1C };

    /// <summary>The most dangerous one, a Birdo.</summary>
    public const int Boss = 13;

    // Enemies that arrive as another one, because they need something from their own level
    private static readonly Dictionary<int, byte> SentAs = new()
    {
        [0x08] = 0x03, [0x0A] = 0x09, [0x0B] = 0x09, [0x0C] = 0x09, [0x12] = 0x10, [0x13] = 0x04, [0x14] = 0x07, [0x18] = 0x05, [0x19] = 0x05, [0x1A] = 0x04,
        [0x1D] = 0x1C, [0x1F] = 0x1C, [0x21] = 0x1C, [0x23] = 0x24, [0x25] = 0x24, [0x26] = 0x05, [0x29] = 0x02, [0x2A] = 0x1C, [0x2C] = 0x1C,
        [0x2E] = 0x0E, [0x2F] = 0x0E, [0x30] = 0x0E, [0x31] = 0x0E,
    };

    private static readonly HashSet<int> Bosses = new() { 0x1C, 0x1D, 0x1F, 0x21, 0x2A, 0x2C };

    // How many of them are here at once, and how many frames until the next, at the start and when it is full
    private const int LeastHere = 2, MostHere = 4;
    private const int LongWait = 130, ShortWait = 45, FirstWait = 60;

    private readonly CpuMemory _ram;
    private readonly Cpu _cpu;
    private readonly Smb2Code _code;
    private readonly WideLevel _wide;
    private readonly LevelRun _run;
    private readonly Battle _battle;
    private readonly Random _random = new();
    private readonly (int State, int Type, int Data)[] _before = new (int, int, int)[Extras.Slots];
    private int _wait = FirstWait;
    private int _coins, _cherries;

    public BattleField(Nescafe.Console console, Smb2Code code, WideLevel wide, LevelRun run, Battle battle)
    {
        (_ram, _cpu, _code, _wide, _run, _battle) = (console.CpuMemory, console.Cpu, code, wide, run, battle);

        if (!code.Complete || !code.Has("InitEnemy", "MushroomTaken"))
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

        Hook("ObjectStart", LetOneIn);
        Hook("DeathSound", _battle.IAmOut);
        Hook("LoseLife", _run.Finish);
        Hook("MushroomTaken", () => { if (_ram.Read((ushort)(Type + _cpu.X)) == 0x3F) _battle.MushroomTaken(); });
        Hook("PlayerStateRoutine", () =>
        {
            if (_battle.Alive && _battle.Time <= 0 && _ram.Read(PlayerState) <= 1)
            {
                _cpu.Call(_code.Address("KillPlayer"));
            }
        });
    }

    private bool On => _run.Plan?.Kind == RunKind.Battle && _battle.Playing;

    private byte Get(ushort table, int slot) => _ram.Read((ushort)(table + slot));
    private void Set(ushort table, int slot, int value) => _ram.Write((ushort)(table + slot), (byte)value);
    private int Word(ushort hi, ushort lo) => (short)((_ram.Read(hi) << 8) | _ram.Read(lo));

    /// <summary>Whether time runs: in a level that can be played.</summary>
    public bool Runs => On && _ram.Read(AreaTransition) == 0 && _ram.Read(PlayerLock) == 0;

    /// <summary>After every frame of a level.</summary>
    public void Tick()
    {
        if (!On)
        {
            return;
        }

        for (var slot = 0; slot < Extras.Slots; slot++)
        {
            Watch(slot);
        }

        if (Rose(Coins, ref _coins))
        {
            _battle.Take(CoinWorth);
        }

        if (Rose(Cherries, ref _cherries))
        {
            _battle.Take(1);
        }

        // It is set back after every frame.
        if (_ram.Read(Lives) == LevelRun.SafeLives + 1)
        {
            _battle.LifeTaken();
        }

        if (_ram.Read(InSubspaceOrJar) == 0)
        {
            _battle.StandsAt(_ram.Read(Level), _ram.Read(Area), Word(XHi, XLo), Word(YHi, YLo));
        }
    }

    private bool Rose(ushort address, ref int before)
    {
        var now = _ram.Read(address);
        var rose = now == before + 1;
        before = now;
        return rose;
    }

    private static int Plain(int type) => type >= 0x5C ? type - 0x40 : type;

    private void Watch(int slot)
    {
        var now = (State: (int)Get(State, slot), Type: Plain(Get(Type, slot)), Data: (int)Get(DataOffset, slot));
        var before = _before[slot];
        _before[slot] = now;
        var sent = (_ram.GreySlots >> slot & 1) != 0;

        if (now.State == 0 || (sent && now.Type != before.Type))
        {
            _ram.GreySlots &= ~(1 << slot);
        }

        // Every eighth enemy or so turns into a heart at once.
        if (before.State != Active || !Score.IsFoe(before.Type) || !((now.State == Dead && now.Type == before.Type) || (now.State == Active && now.Type == Heart)))
        {
            return;
        }

        var kind = Array.IndexOf(Kinds, SentAs.GetValueOrDefault(before.Type, (byte)before.Type));
        _battle.Beat(kind, Bosses.Contains(before.Type), sent, !sent && before.Data == NoData);
    }

    // --- Enemies of others -----------------------------------------------------------------

    private void LetOneIn()
    {
        if (--_wait > 0 || _battle.Incoming.Count == 0 || !_battle.Alive || !Runs || _ram.Read(InSubspaceOrJar) != 0 || _ram.Read(PlayerState) > 1)
        {
            return;
        }

        var (free, here, room) = (-1, 0, 0);

        for (var slot = 0; slot < Extras.Slots; slot++)
        {
            here += _ram.GreySlots >> slot & 1;

            if (Get(State, slot) == 0)
            {
                room++;
                free = slot < 5 ? slot : free;
            }
        }

        // The level's own things need a place too.
        if (free < 0 || room < 3 || here >= LeastHere + ((MostHere - LeastHere) * _battle.Fullness))
        {
            return;
        }

        var (kind, _) = _battle.Incoming[0];
        var type = Kinds[kind];

        if (FindPlace(type is 0x0F or 0x10) is not var (x, y))
        {
            _wait = 8;
            return;
        }

        _battle.Incoming.RemoveAt(0);
        _wait = (int)(LongWait + ((ShortWait - LongWait) * _battle.Fullness));
        var (a, oldX, oldY) = (_cpu.A, _cpu.X, _cpu.Y);
        var current = _ram.Read(0x12);
        _ram.Write(0x12, (byte)free);
        Set(State, free, Active);
        Set(Type, free, type);
        Set(SpawnsDoor, free, 0);
        Set(ObjectXHi, free, x >> 8);
        Set(ObjectXLo, free, x);
        Set(ObjectYHi, free, y >> 8);
        Set(ObjectYLo, free, y);
        (_cpu.A, _cpu.X) = (type, (byte)free);
        _cpu.CallAside(_code.Address("InitEnemy"));
        Set(DataOffset, free, NoData);
        _ram.Write(0x12, current);
        (_cpu.A, _cpu.X, _cpu.Y) = (a, oldX, oldY);
        _ram.GreySlots |= 1 << free;
        _before[free] = (Active, type, NoData);
    }

    /// <summary>
    /// Just outside of the view, on the side the player looks to, on the ground that
    /// is closest to their height. In vertical areas, from above.
    /// </summary>
    private (int X, int Y)? FindPlace(bool flies)
    {
        var (playerX, playerY) = (Word(XHi, XLo), Word(YHi, YLo));
        var pages = Math.Min((int)_ram.Read(LastPage), 9) + 1;

        if (_ram.Read(Horizontal) == 0)
        {
            var top = Word(CameraYHi, CameraYLo) - 24;
            var column = _random.Next(1, 14);
            return top < 0 || Tile(column, top / 16, pages) is not { } tile || PortalGun.IsFloor(tile) || Math.Abs((column * 16) - playerX) < 40 ? null : (column * 16, top);
        }

        var (left, right) = _wide.View();
        var toRight = _ram.Read(Direction) != 0;

        for (var i = 0; i < 2; i++, toRight = !toRight)
        {
            var x = toRight ? right + 4 : left - 20;

            if (x < 8 || x > (pages * 256) - 40)
            {
                continue;
            }

            if (flies)
            {
                return (x, Math.Clamp(playerY - _random.Next(0, 40), 32, 176));
            }

            (int X, int Y)? best = null;

            for (var row = 1; row < 14; row++)
            {
                // Two tiles free, with ground below, for its left and right half
                if (!Free(x, row) || !Free(x, row - 1) || !(Floor(x + 4, row + 1) && Floor(x + 11, row + 1)))
                {
                    continue;
                }

                if (best == null || Math.Abs((row * 16) - 16 - playerY) < Math.Abs(best.Value.Y - 16 - playerY))
                {
                    best = (x, row * 16);
                }
            }

            return best;
        }

        return null;

        bool Floor(int x, int row) => PortalGun.IsFloor(Tile(x >> 4, row, pages));
        bool Free(int x, int row) => !Floor(x + 2, row) && !Floor(x + 13, row);
    }

    private byte? Tile(int column, int row, int pages)
    {
        if (_ram.Read(Horizontal) == 0)
        {
            return column is < 0 or > 15 || row < 0 || row >= pages * 15 ? null : TallLevel.Tile(_ram, row / 15, row % 15, column);
        }

        return column < 0 || column >= pages * 16 || row is < 0 or > 14 ? null : TallLevel.Tile(_ram, column >> 4, row, column & 15);
    }

    // --- Items -----------------------------------------------------------------------------

    public void Use(Battle.Item item)
    {
        if (!On || _ram.Read(PlayerState) > 1)
        {
            return;
        }

        switch (item)
        {
            case Battle.Item.Mushroom:
                var most = Math.Min(_ram.Read(MostHearts) + 1, 2);
                _ram.Write(MostHearts, (byte)most);
                _ram.Write(Health, (byte)(((most + 1) << 4) | 15));
                _ram.Write(Size, 0);
                _ram.Write(Graphics, Banks[_ram.Read(Character) & 3]);
                _ram.Write(Sound2, GrowSound);
                break;

            case Battle.Item.Star:
                _ram.Write(StarTimer, 0x3F);
                _ram.Write(Music, InvincibleMusic);
                break;

            case Battle.Item.Stopwatch:
                _ram.Write(StopwatchTimer, 0xFF);
                break;

            case Battle.Item.Pow:
                _ram.Write(Quake, 0x20);
                _ram.Write(Sound3, QuakeSound);
                break;
        }
    }
}
