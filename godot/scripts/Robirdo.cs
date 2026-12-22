using System;

namespace Smb2Godot;

/// <summary>
/// Robirdo, the robot Birdo, at the end of 3-3. Mouser moves to 6-3, as in
/// Super Mario Advance. The game takes Robirdo for a Mouser: what it can stand and
/// what comes after the fight are the game's, moves and looks are ours.
/// </summary>
public sealed class Robirdo
{
    private const int RobirdoLevel = 8, RobirdoArea = 8, MouserLevel = 17, MouserArea = 6;

    private const ushort LevelMap = 0x6000, EnemyData = 0x7B00;
    private const ushort State = 0x51, Type = 0x90, Collision = 0x5B, Direction = 0x6F;
    private const ushort FlashTimer = 0x045C, Health = 0x0465, Hitbox = 0x0489;
    private const ushort SoundEffect1 = 0x0602, SoundEffect3 = 0x0605;
    private const ushort NewSlot = 0x00;
    private const byte Mouser = 0x1D, Egg = 0x1E, BossMouser = 0x5D, AttackAlbatoss = 0x47, StopAttack = 0x49;
    private const byte Right = 1, Left = 2;
    private const byte WideHitbox = 6;
    private const byte ShotSound = 0x01, RumbleSound = 0x04;

    private const byte Sky = 0x40, Chain = 0x07, Platform = 0x12;
    private static readonly byte[] Bricks = { 0x18, 0x9B, 0xD6 }; // by row, over and over

    private const int WalkTime = 144, ShakeTime = 44, ChargeTime = 110, RestTime = 50;
    private const int WalkSpeed = 0x08, ChargeSpeed = 0x30;

    private enum Phase { Walk, Shake, Charge, Rest }

    private readonly Extras _game;
    private Phase _phase;
    private int _time;
    private byte _facing = Left;

    public Robirdo(Extras game)
    {
        _game = game;

        if (!game.Code.Has("LevelLoaded", "MouserMove", "MouserPhysics", "RenderSprite", "SpitSlot", "SetAttributes"))
        {
            return;
        }

        game.Hook("LevelLoaded", BuildRooms);
        game.Hook("MouserMove", Move);
        game.Hook("RenderSprite", Draw);
    }

    private bool On => _game.On("gameplay/robirdo");
    private bool Here => On && _game.Level == RobirdoLevel && _game.Area == RobirdoArea && !_game.InSubspace;

    // --- Rooms ---------------------------------------------------------------

    private void BuildRooms()
    {
        if (!On)
        {
            return;
        }

        if (_game.Level == RobirdoLevel && _game.Area == RobirdoArea)
        {
            if (_game.Layout.Rom == null)
            {
                Fill(2, 1, 12, 30, Sky);

                foreach (var column in new[] { 5, 10, 14, 18, 22, 26 })
                {
                    Fill(2, column, 7, column, Chain);
                }
            }
            else
            {
                LowerFloor();
            }

            WriteEnemies((BossMouser, 24, 11));
            (_phase, _time, _facing) = (Phase.Walk, 0, Left);
        }
        else if (_game.Level == MouserLevel && _game.Area == MouserArea)
        {
            if (_game.Layout.Rom == null)
            {
                Fill(2, 2, 14, 30, Sky);
                Fill(2, 14, 5, 21, null);
                Fill(6, 14, 10, 14, Chain);
                Fill(6, 21, 10, 21, Chain);
                Fill(11, 14, 12, 21, null);
                Fill(8, 26, 8, 29, Platform);
                Fill(13, 0, 14, 31, null);
                Fill(2, 31, 14, 31, null);
            }

            WriteEnemies((StopAttack, 13, 2), (AttackAlbatoss, 22, 2), (BossMouser, 29, 6));
        }
    }

    /// <summary>
    /// The door that opens after a boss is always in the same place, a row
    /// lower than the floor of the Advance room: moves the floor to it, with
    /// the plants on it.
    /// </summary>
    private void LowerFloor()
    {
        for (var column = 2; column <= 30; column++)
        {
            var above = (ushort)(LevelMap + (column / 16 * 0xF0) + (11 * 16) + (column % 16));
            _game.Ram.Write((ushort)(above + 16), _game.Ram.Read(above));
            _game.Ram.Write(above, Sky);
        }

        Fill(13, 2, 13, 30, Platform);
    }

    /// <summary>Fills a part of the room with a tile, or with bricks.</summary>
    private void Fill(int top, int left, int bottom, int right, byte? tile)
    {
        for (var row = top; row <= bottom; row++)
        {
            for (var column = left; column <= right; column++)
            {
                var at = LevelMap + (column / 16 * 0xF0) + (row * 16) + (column % 16);
                _game.Ram.Write((ushort)at, tile ?? Bricks[row % 3]);
            }
        }
    }

    private void WriteEnemies(params (byte Type, int X, int Y)[] enemies)
    {
        var at = EnemyData;

        for (var page = 0; page < 2; page++)
        {
            var here = Array.FindAll(enemies, e => e.X / 16 == page);
            _game.Ram.Write(at++, (byte)((here.Length * 2) + 1));

            foreach (var (type, x, y) in here)
            {
                _game.Ram.Write(at++, type);
                _game.Ram.Write(at++, (byte)((x << 4) | y));
            }
        }

        _game.Ram.Write(at, 1);
    }

    // --- The fight -----------------------------------------------------------

    /// <summary>In place of what Mouser does while standing on the ground.</summary>
    private void Move()
    {
        if (!Here)
        {
            return;
        }

        var slot = _game.Cpu.X;
        _game.Set(Hitbox, slot, WideHitbox);
        _time++;

        switch (_phase)
        {
            case Phase.Walk:
                _facing = PlayerSide(slot);
                var angry = _game.Get(Health, slot) < 2;

                if (_time % 48 == 24 || (angry && _time % 48 == 40))
                {
                    Spit(slot);
                }

                if (_time >= WalkTime)
                {
                    Begin(Phase.Shake);
                }

                Go(slot, _time / 36 % 2 == 0 ? WalkSpeed : -WalkSpeed);
                break;

            case Phase.Shake:
                _facing = PlayerSide(slot);

                if (_time >= ShakeTime)
                {
                    Begin(Phase.Charge);
                    _game.Ram.Write(SoundEffect3, RumbleSound);
                }

                Go(slot, 0);
                break;

            case Phase.Charge:
                if ((_game.Get(Collision, slot) & _facing) != 0 || _time >= ChargeTime)
                {
                    Begin(Phase.Rest);
                    _game.Ram.Write(SoundEffect3, RumbleSound);
                    Go(slot, 0);
                    break;
                }

                Go(slot, _facing == Right ? ChargeSpeed : -ChargeSpeed);
                break;

            default:
                if (_time >= RestTime)
                {
                    Begin(Phase.Walk);
                }

                Go(slot, 0);
                break;
        }
    }

    private void Begin(Phase phase) => (_phase, _time) = (phase, 0);

    private byte PlayerSide(int slot)
    {
        var x = _game.ObjectPlace(slot).X;
        var nearest = (Distance: int.MaxValue, Side: _facing);

        foreach (var (playerX, _) in _game.Players())
        {
            if (Math.Abs(playerX - x) < nearest.Distance)
            {
                nearest = (Math.Abs(playerX - x), playerX > x ? Right : Left);
            }
        }

        return nearest.Side;
    }

    /// <summary>Goes on in the game's routine, which moves it by this speed.</summary>
    private void Go(int slot, int speed)
    {
        // Not into the wall it stands at
        var wall = speed > 0 ? Right : Left;
        _game.Cpu.Y = (byte)((_game.Get(Collision, slot) & wall) != 0 ? 0 : speed);
        _game.Cpu.Jump(_game.Code.Address("MouserPhysics"));
    }

    private void Spit(int slot)
    {
        if (!Array.Exists(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }, i => _game.Get(State, i) == 0))
        {
            return;
        }

        var cpu = _game.Cpu;
        _game.Set(Direction, slot, _facing);
        cpu.X = (byte)slot;
        cpu.Call(_game.Code.Address("SpitSlot"));

        var egg = _game.Ram.Read(NewSlot);
        _game.Set(Type, egg, Egg);
        cpu.X = egg;
        cpu.Call(_game.Code.Address("SetAttributes"));
        cpu.X = (byte)slot;
        _game.Ram.Write(SoundEffect1, ShotSound);
    }

    // --- Looks ---------------------------------------------------------------

    private void Draw()
    {
        if (!Here)
        {
            return;
        }

        int slot = _game.Cpu.X;
        var (x, y) = _game.ObjectPlace(slot);

        switch (_game.Get(Type, slot))
        {
            case Mouser:
                var shake = _phase == Phase.Shake || _phase == Phase.Charge ? (_game.Frame / 2 % 2 * 2) - 1 : 0;
                var step = _phase == Phase.Walk && _game.Frame / 8 % 2 == 0 ? 1 : 0;
                var dead = _game.Get(State, slot) != 1;
                var hurt = _game.Get(FlashTimer, slot) != 0;
                _game.Show(new Picture("robirdo", x - 8 + (dead ? 0 : shake), y - 7 - step, _facing == Right, dead, hurt));
                break;

            case Egg:
                _game.Show(new Picture("birdo_egg", x + 1, y));
                break;

            default:
                return;
        }

        _game.Cpu.Return();
    }
}
