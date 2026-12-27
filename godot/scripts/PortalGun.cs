using Godot;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>One picture over the level, placed by its middle, turned and tinted. From the corner of the NES screen.</summary>
public readonly record struct Stamp(string Name, Vector2 At, float Angle, Rect2 Place, Rect2? Part, Color Light);

/// <summary>Everything the portal gun shows in one picture of the game.</summary>
public sealed record Stamps(List<Stamp> List);

/// <summary>
/// A body in a portal. Only what is in front of the wall is seen of it, and the
/// rest comes out of the other portal, turned the way that one faces.
/// </summary>
public sealed record InPortal(Rect2 Box, float Angle, Vector2 Edge, Vector2 Normal, Vector2 OtherMiddle, float OtherAngle, bool OtherFlips, Vector2 OtherEdge, Vector2 OtherNormal, bool HasOther);

/// <summary>
/// The portal gun of mari0 by Maurice Guégan (Stabyourself), with the same
/// rules: https://github.com/Stabyourself/mari0, MIT License. It works like the
/// one in Super Mario Bros. Definitive Edition (PortalGun.gd and
/// PortalDoorway.gd), so change both together.
///
/// The game itself keeps moving everybody. While someone is in a portal it only
/// sees other tiles there: a hole of two tiles, with walls around it.
/// </summary>
public sealed class PortalGun
{
    /// <summary>What aims: the direction that is held, until the mouse or a stick is used.</summary>
    public enum Aiming { Held, Mouse, Stick }

    /// <summary>The middle of its two tiles, on the surface of the wall, in the area. The normal points away from the wall.</summary>
    private readonly record struct Portal(Vector2I At, Vector2I Normal)
    {
        public Vector2I Along => new(Math.Abs(Normal.Y), Math.Abs(Normal.X));
    }

    private sealed class Shot
    {
        public int Index;
        public Vector2 From, To;
        public Vector2I Side;
        public bool Fits, IsThere;
        public double Time, Length, Wave;
    }

    /// <summary>Someone who can go through, whose tables start here in the game's memory.</summary>
    private readonly record struct Body(int Slot, Vector2 Middle, Vector2 Size, Vector2 Speed);

    public static readonly Color[] Colours = { new("3cbcfc"), new("fca044") };

    private const double Second = 60.0988;
    private const int Delay = 12;                  // frames between two shots
    private const double ShotSpeed = 1600;
    private const double SparkTime = 0.002, SparkFade = 300.0 / 255, SparkAlpha = 0.6;
    private const double Wave = 100, WaveSize = 4.8;
    private const double DotsTime = 0.8;
    private const float DotsDistance = 19.2f, DotsInner = 10, DotsOuter = 70;
    private const int Half = 16;                   // half the length of a portal
    private const int Reach = 40, Deep = 14;       // how near the middle of a body is while it sees the hole
    private const int HoleDepth = 32;
    private const int Fastest = 0x39;              // what the game's floors can still stop
    private const int LeastUp = 0x3C;
    private const float TurnSpeed = 15f / 60;
    private const int PanSpeed = 6;                // the most the game can scroll in a frame

    private const ushort PlayerXHi = 0x14, PlayerYHi = 0x1E, PlayerXLo = 0x28, PlayerYLo = 0x32, XVelocity = 0x3C, YVelocity = 0x46;
    private const ushort State = 0x50, InAir = 0x99, Ducking = 0x9A, Direction = 0x9D, Held = 0xF7;
    private const ushort XFraction = 0x0407, YFraction = 0x0411;
    private const ushort ObjectXHi = 0x15, ObjectYHi = 0x1F, ObjectXLo = 0x29, ObjectYLo = 0x33, ObjectXVelocity = 0x3D, ObjectYVelocity = 0x47;
    private const ushort ObjectDirection = 0x6F, ObjectState = 0x51, ObjectType = 0x90, Carried = 0xA8, TileHitbox = 0x0492;
    private const ushort SoundEffect1 = 0x0602, ScrollLock = 0x04FA, LastPage = 0x053F, Stopwatch = 0x04FF, Transition = 0x0627;
    private const byte Sky = 0x40, Wall = 0x6E;
    private const byte ShootSound = 0x01, NoSound = 0x20, OpenSound = 0x02;
    private const int Climbing = 1, Alive = 1;
    private const int SubspacePage = TallLevel.JarPage;

    private readonly Extras _game;
    private readonly Party _party;
    private readonly Portal?[] _portals = new Portal?[2];
    private readonly Portal?[] _kept = new Portal?[2]; // of the area around Subspace or a jar
    private readonly List<Shot> _shots = new();
    private readonly List<(int Index, Vector2? Way)> _wanted = new();
    private readonly Dictionary<int, float> _turning = new();
    private readonly Random _random = new();
    private (int Level, int Area, int Sub) _where = (-1, -1, 0);
    private Vector2 _aim = Vector2.Right;
    private int _wait, _next, _looking;
    private bool _reset, _flung, _panning;

    public PortalGun(Extras game, Party party)
    {
        _game = game;
        _party = party;

        if (!game.Code.Complete || !game.Code.Has("PlayerLook", "PlayerFound", "ObjectLook", "ObjectFound"))
        {
            return;
        }

        var (ram, cpu) = (game.Ram, game.Cpu);

        game.Hook("PlayerLook", () => _looking = cpu.X - 1);
        game.Hook("ObjectLook", () => _looking = cpu.X - 1);
        game.Hook("PlayerFound", Look);
        game.Hook("ObjectFound", Look);
        game.Hook("PlayerStateRoutine", StepPlayer);

        game.Hook("ObjectStart", () =>
        {
            if (On && IsOpen && Travels(cpu.X))
            {
                GoThrough(ObjectBody(cpu.X));
            }
        });

        // Thrown out of a portal, a player keeps the speed until landing.
        game.Hook("RunLimit", () =>
        {
            if (_flung && ram.Read(InAir) != 0 && On)
            {
                cpu.Jump(game.Code.Address("RunLimited"));
            }
        });

        // The other portal can be far away.
        game.Hook("CameraSpeed", () =>
        {
            if (On && ram.Read(ScrollLock) == 0 && Middle(PlayerBody()).X - 128 - game.CameraX is var away && Math.Abs(away) > PanSpeed)
            {
                cpu.A = (byte)Math.Clamp((int)away, -PanSpeed, PanSpeed);
            }
        });

        game.Hook("PitCheck", () =>
        {
            if (_panning)
            {
                cpu.Return();
            }
        });

        // Coming out far away, the player is outside of the NES screen for a moment.
        game.Hook("DrawPlayer", () =>
        {
            if (On && !party.Active)
            {
                ram.SpriteBase = (short)((ram.Read(PlayerXHi) << 8) | ram.Read(PlayerXLo)) - game.CameraX;
            }
        });

        game.Hook("FrameCommon", Draw);
    }

    /// <summary>Whether the player has the gun.</summary>
    public bool On => _game.Modifiers.Get("portal_gun") != 0;

    /// <summary>The picture is on its way to the other portal, and everything waits for it.</summary>
    public bool Panning => _panning && On;

    /// <summary>Whoever aimed with something goes on with it in the next level.</summary>
    public Aiming AimsWith { get; set; }

    private bool IsOpen => _portals[0] != null && _portals[1] != null;

    private bool CanShoot => On && _game.Ram.Read(State) <= Climbing && _game.Ram.Read(Transition) == 0 && !_panning;

    // --- What the player wants -----------------------------------------------

    /// <summary>Aims somewhere, as it is in the level.</summary>
    public void Aim(Vector2 way, Aiming with)
    {
        AimsWith = with;

        if (way.Length() > 0.1f)
        {
            _aim = way.Normalized();
        }
    }

    public void Shoot(int index, Vector2? way = null) => _wanted.Add((index, way));

    /// <summary>One portal after the other, for whoever has only one button.</summary>
    public void ShootNext(Vector2? way = null) => _wanted.Add((-1, way));

    public void Reset() => _reset = true;

    /// <summary>Where shots start, from the corner of the NES screen.</summary>
    public Vector2 Start => Muzzle - new Vector2(_game.CameraX, _game.CameraY);

    private Vector2 Muzzle
    {
        get
        {
            var body = PlayerBody();
            return body.Middle - new Vector2(0, (body.Size.Y / 2) - 6);
        }
    }

    private Vector2 HeldDirection()
    {
        var held = _game.Ram.Read(Held);
        var way = new Vector2((held & 1) - ((held >> 1) & 1), ((held >> 2) & 1) - ((held >> 3) & 1));
        return way == Vector2.Zero ? new Vector2(_game.Ram.Read(Direction) != 0 ? 1 : -1, 0) : way.Normalized();
    }

    // --- Tiles ---------------------------------------------------------------

    /// <summary>A tile of the area, or null outside of it. Rows go on from page to page in vertical areas.</summary>
    private byte? TileAt(int column, int row)
    {
        var ram = _game.Ram;

        if (_game.InSubspace || _game.InJar)
        {
            // Both are kept as page 10.
            var (x, y) = _game.Horizontal ? (column - (SubspacePage * 16), row) : (column, row - (SubspacePage * 15));
            return x is < -16 or > 31 || y is < 0 or > 14 ? null : TallLevel.Tile(ram, SubspacePage, y, x);
        }

        var pages = Math.Min((int)ram.Read(LastPage), 9) + 1;

        if (_game.Horizontal)
        {
            return column < 0 || column >= pages * 16 || row is < 0 or > 14 ? null : TallLevel.Tile(ram, column >> 4, row, column & 15);
        }

        return column is < -16 or > 31 || row < 0 || row >= pages * 15 ? null : TallLevel.Tile(ram, row / 15, row % 15, column);
    }

    private static bool IsSolid(byte? tile) => tile is { } t && (t & 0x3F) >= (t >> 6) switch { 0 => 0x18, 1 => 0x29, 2 => 0x18, _ => 0x15 };

    /// <summary>Whether someone can stand on it, even if they can go up through it.</summary>
    private static bool IsFloor(byte? tile) => tile is { } t && (t & 0x3F) >= (t >> 6) switch { 0 => 0x12, 1 => 0x20, 2 => 0x11, _ => 0x0A };

    /// <summary>What the game finds in a place, for whoever is in a portal.</summary>
    private void Look()
    {
        if (!On || !IsOpen)
        {
            return;
        }

        var ram = _game.Ram;

        if (_looking >= 0 && !Travels(_looking))
        {
            return;
        }

        var body = _looking < 0 ? PlayerBody() : ObjectBody(_looking);
        var place = new Vector2I(((sbyte)ram.Read(3) * 256) + ram.Read(5) + 8, ((sbyte)ram.Read(4) * 256) + ram.Read(6) + 8);

        for (var i = 0; i < 2; i++)
        {
            var portal = _portals[i].Value;

            if (!IsNear(body, portal))
            {
                continue;
            }

            var away = place - portal.At;
            var depth = -Dot(away, portal.Normal);

            if (depth is <= 0 or > HoleDepth)
            {
                continue;
            }

            var beside = Math.Abs(Dot(away, portal.Along));

            if (beside < Half)
            {
                _game.Cpu.A = Sky;
                return;
            }

            // Nobody gets out sideways, even where there is nothing beside the two tiles.
            if (beside < Half + 16 && Gap(body, portal) < 0)
            {
                _game.Cpu.A = Wall;
                return;
            }
        }
    }

    // --- Bodies --------------------------------------------------------------

    private Body PlayerBody()
    {
        var ram = _game.Ram;
        var x = (short)((ram.Read(PlayerXHi) << 8) | ram.Read(PlayerXLo));
        var y = (short)((ram.Read(PlayerYHi) << 8) | ram.Read(PlayerYLo));
        var top = ram.Read(Ducking) != 0 ? 14 : 6;
        return new Body(-1, new Vector2(x + 8, y + ((top + 32) / 2f)), new Vector2(14, 32 - top),
            new Vector2((sbyte)ram.Read(XVelocity), (sbyte)ram.Read(YVelocity)) / 16);
    }

    private Body ObjectBody(int slot)
    {
        var x = (short)((_game.Get(ObjectXHi, slot) << 8) | _game.Get(ObjectXLo, slot));
        var y = (short)((_game.Get(ObjectYHi, slot) << 8) | _game.Get(ObjectYLo, slot));
        var small = _game.Get(TileHitbox, slot) == 0x0D;
        var size = small ? new Vector2(8, 8) : new Vector2(16, 16);
        return new Body(slot, new Vector2(x, y + (small ? 4 : 0)) + (size / 2), size,
            new Vector2((sbyte)_game.Get(ObjectXVelocity, slot), (sbyte)_game.Get(ObjectYVelocity, slot)) / 16);
    }

    private static Vector2 Middle(Body body) => body.Middle;

    /// <summary>Enemies on two legs, shots, and everything that can be carried. Not bosses, doors or what flies through walls.</summary>
    private bool Travels(int slot)
    {
        return _game.Get(ObjectState, slot) is Alive or Alive + 1 && _game.Get(Carried, slot) == 0
            && _game.Get(ObjectType, slot) is >= 0x01 and <= 0x07 or 0x09 or 0x0D or 0x0E or 0x1B or 0x1E or 0x20 or 0x24
                or (>= 0x32 and <= 0x37) or 0x39 or 0x3A or 0x3D or 0x3E or 0x3F or 0x40 or 0x44;
    }

    /// <summary>How far the front of a body is from the wall. Below 0 it is inside.</summary>
    private static float Gap(Body body, Portal portal)
    {
        return (body.Middle - portal.At).Dot(portal.Normal) - (Math.Abs(body.Size.Dot(portal.Normal)) / 2);
    }

    private static bool IsNear(Body body, Portal portal)
    {
        var away = body.Middle - portal.At;
        return Math.Abs(away.Dot(portal.Along)) < Half && away.Dot(portal.Normal) is > -Deep and < Reach;
    }

    private void Move(Body body, Vector2 middle, Vector2 speed, Vector2I way)
    {
        var ram = _game.Ram;
        var corner = body.Middle - middle;
        var vx = (byte)(sbyte)Math.Clamp((int)Math.Round(speed.X * 16), -Fastest, Fastest);
        var vy = (byte)(sbyte)Math.Clamp((int)Math.Round(speed.Y * 16), -0x70, Fastest);
        var player = body.Slot < 0;
        var (xHi, yHi, xLo, yLo) = player ? (PlayerXHi, PlayerYHi, PlayerXLo, PlayerYLo) : ((ushort)(ObjectXHi + body.Slot), (ushort)(ObjectYHi + body.Slot), (ushort)(ObjectXLo + body.Slot), (ushort)(ObjectYLo + body.Slot));
        var x = (short)((ram.Read(xHi) << 8) | ram.Read(xLo)) - (int)Math.Round(corner.X);
        var y = (short)((ram.Read(yHi) << 8) | ram.Read(yLo)) - (int)Math.Round(corner.Y);

        ram.Write(xHi, (byte)(x >> 8));
        ram.Write(xLo, (byte)x);
        ram.Write(yHi, (byte)(y >> 8));
        ram.Write(yLo, (byte)y);
        ram.Write((ushort)(XFraction + body.Slot + 1), 0);
        ram.Write((ushort)(YFraction + body.Slot + 1), 0);
        SetSpeed(body.Slot, vx, vy);

        if (way.X != 0)
        {
            if (player)
            {
                ram.Write(Direction, (byte)(way.X > 0 ? 1 : 0));
            }
            else
            {
                _game.Set(ObjectDirection, body.Slot, way.X > 0 ? 1 : 2);
            }
        }
    }

    private void SetSpeed(int slot, byte vx, byte vy)
    {
        _game.Ram.Write((ushort)(XVelocity + slot + 1), vx);
        _game.Ram.Write((ushort)(YVelocity + slot + 1), vy);
    }

    // --- Going through -------------------------------------------------------

    private static int Dot(Vector2I a, Vector2I b) => (a.X * b.X) + (a.Y * b.Y);

    /// <summary>Where the middle of a body comes out, how far it turns, and whether it is mirrored.</summary>
    private static (Vector2 At, float Turn, bool Flips) OtherSide(Vector2 middle, Vector2 size, Portal from, Portal to)
    {
        Vector2 wayIn = from.Along, wayOut = to.Along;
        var beyond = -(middle - from.At).Dot(from.Normal);
        var beside = (middle - from.At).Dot(wayIn);
        var turn = (-(Vector2)from.Normal).AngleTo(to.Normal);
        var back = from.Normal == to.Normal;
        var roomIn = Math.Max(Half - (size.Dot(wayIn) / 2), 0);
        var roomOut = Math.Max(Half - (size.Dot(wayOut) / 2), 0);

        if (from.Along != to.Along)
        {
            beside = roomIn == 0 ? 0 : Math.Sign(Math.Round(wayIn.Rotated(turn).Dot(wayOut))) * beside / roomIn * roomOut;
        }

        return (to.At + ((Vector2)to.Normal * beyond) + (wayOut * Math.Clamp(beside, -roomOut, roomOut)),
            back ? (from.Normal.Y != 0 ? -MathF.PI : 0) : from.Normal == -to.Normal ? 0 : turn, back && from.Normal.X != 0);
    }

    private static Vector2 TurnedSpeed(Vector2 speed, Portal from, Portal to)
    {
        Vector2 normal = from.Normal;
        return from.Normal == -to.Normal ? speed
            : from.Normal == to.Normal ? speed - (2 * speed.Dot(normal) * normal)
            : speed.Rotated((-normal).AngleTo(to.Normal));
    }

    /// <summary>Takes a body to the other portal once its middle is about to be through this one. Returns whether it went.</summary>
    private bool GoThrough(Body body)
    {
        for (var i = 0; i < 2; i++)
        {
            var (from, to) = (_portals[i].Value, _portals[1 - i].Value);
            var inward = -body.Speed.Dot(from.Normal);

            if (!IsNear(body, from) || inward <= 0 || (body.Middle - from.At).Dot(from.Normal) > inward)
            {
                continue;
            }

            // The whole body has to be in the opening.
            if (Math.Abs((body.Middle - from.At).Dot(from.Along)) + (body.Size.Dot(from.Along) / 2) > Half + 5)
            {
                continue;
            }

            var goal = OtherSide(body.Middle, body.Size, from, to);
            var speed = TurnedSpeed(body.Speed, from, to);

            if (!IsFree(goal.At, body.Size, to))
            {
                speed = from.Normal.Y != 0 ? new Vector2(body.Speed.X, body.Speed.Y * -0.95f) : new Vector2(-body.Speed.X, body.Speed.Y);
                SetSpeed(body.Slot, (byte)(sbyte)Math.Clamp((int)(speed.X * 16), -Fastest, Fastest), (byte)(sbyte)Math.Clamp((int)(speed.Y * 16), -0x70, Fastest));
                return false;
            }

            if (to.Normal.Y < 0 && from.Normal.Y <= 0)
            {
                // Slower than this it would only fall back in.
                speed.Y = Math.Min(speed.Y, -LeastUp / 16f);
            }

            Move(body, goal.At, speed, goal.Flips || (to.Normal.X != 0 && from.Normal.X == 0) ? to.Normal : Vector2I.Zero);

            if (goal.Turn != 0)
            {
                _turning[body.Slot] = Mathf.Wrap(_turning.GetValueOrDefault(body.Slot) + goal.Turn, -MathF.PI - 0.01f, MathF.PI);
            }

            return true;
        }

        return false;
    }

    /// <summary>Whether nothing is in the way in front of a portal.</summary>
    private bool IsFree(Vector2 middle, Vector2 size, Portal portal)
    {
        var box = new Rect2(middle - (size / 2), size).Grow(-1);

        for (var row = (int)Math.Floor(box.Position.Y / 16); row <= (int)Math.Floor(box.End.Y / 16); row++)
        {
            for (var column = (int)Math.Floor(box.Position.X / 16); column <= (int)Math.Floor(box.End.X / 16); column++)
            {
                if (Dot(new Vector2I((column * 16) + 8, (row * 16) + 8) - portal.At, portal.Normal) > 0 && IsSolid(TileAt(column, row)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Before the game moves the player.</summary>
    private void StepPlayer()
    {
        var ram = _game.Ram;
        Remember();

        if (!On)
        {
            Forget(false);
            _panning = false;
            return;
        }

        // Nothing goes on until the picture is where the player is.
        var body = PlayerBody();
        var (x, y) = (body.Middle.X - 8 - _game.CameraX, body.Middle.Y - 19 - _game.CameraY);
        var wide = _game.Horizontal && !_game.InSubspace && !_game.InJar && ram.Read(ScrollLock) == 0;
        _panning &= ram.Read(State) <= Climbing && (wide ? x is < 8 or > 0xE8 : !_game.Horizontal && y is < 0x18 or > 0xB8);

        if (_panning)
        {
            if (!wide)
            {
                ram.Write(InAir, 0); // or the game would wait with scrolling up
            }

            ram.Write(Stopwatch, Math.Max(ram.Read(Stopwatch), (byte)2));
            _game.Cpu.Return();
            return;
        }

        if (AimsWith == Aiming.Held)
        {
            _aim = HeldDirection();
        }

        _wait = Math.Max(_wait - 1, 0);

        foreach (var (index, way) in _wanted)
        {
            Fire(index < 0 ? _next : index, way);
        }

        _wanted.Clear();

        if (_reset)
        {
            Forget(true);
        }

        for (var i = 0; i < 2; i++)
        {
            // The tiles behind it may be gone.
            if (_portals[i] is { } portal && !HasRoom(portal))
            {
                Close(i);
            }
        }

        foreach (var shot in _shots.ToArray())
        {
            shot.Time += 1 / Second;

            if (!shot.IsThere && shot.Time >= shot.Length)
            {
                shot.IsThere = true;
                Open(shot);
            }

            if (shot.Time > shot.Length + (SparkAlpha / SparkFade))
            {
                _shots.Remove(shot);
            }
        }

        _flung &= ram.Read(InAir) != 0;

        if (IsOpen && ram.Read(State) == 0 && GoThrough(PlayerBody()))
        {
            ram.Write(InAir, 1);
            ram.Write(SoundEffect1, OpenSound);
            _flung = true;
            _panning = true; // only if it is outside of the picture, which the next step finds out
        }
    }

    // --- Shooting ------------------------------------------------------------

    /// <summary>Follows a shot from tile to tile, up to the edge of the picture.</summary>
    private (Vector2 To, Vector2I Side, Portal? Portal) Trace(int index)
    {
        var from = Muzzle;
        var (left, right) = _party.View;
        var (top, bottom) = (_game.CameraY, _game.CameraY + 240);
        var tile = new Vector2I((int)Math.Floor(from.X / 16), (int)Math.Floor(from.Y / 16));
        var step = new Vector2I(Math.Sign(_aim.X), Math.Sign(_aim.Y));

        float Until(float at, float way, int cell, int sign) => sign == 0 ? float.PositiveInfinity : (((cell + (sign > 0 ? 1 : 0)) * 16) - at) / way;

        var next = new Vector2(Until(from.X, _aim.X, tile.X, step.X), Until(from.Y, _aim.Y, tile.Y, step.Y));
        var each = new Vector2(step.X == 0 ? 0 : 16 / Math.Abs(_aim.X), step.Y == 0 ? 0 : 16 / Math.Abs(_aim.Y));
        var inside = IsSolid(TileAt(tile.X, tile.Y));

        while (true)
        {
            var across = next.X < next.Y;
            var far = across ? next.X : next.Y;
            var at = from + (_aim * far);

            if (at.X < left - 1 || at.X > right + 1 || at.Y < top - 16 || at.Y > bottom + 1 || far > 1000)
            {
                return (at, Vector2I.Zero, null);
            }

            tile += across ? new Vector2I(step.X, 0) : new Vector2I(0, step.Y);
            next += across ? new Vector2(each.X, 0) : new Vector2(0, each.Y);
            var side = across ? new Vector2I(-step.X, 0) : new Vector2I(0, -step.Y);
            var found = TileAt(tile.X, tile.Y);
            var solid = IsSolid(found);

            if ((solid && !inside) || (side.Y < 0 && IsFloor(found)))
            {
                return (at, side, Fit(at, side, index));
            }

            inside &= solid;
        }
    }

    /// <summary>The two tiles there where a whole portal has room. The half of the tile that was hit decides what is tried first.</summary>
    private Portal? Fit(Vector2 at, Vector2I side, int index)
    {
        var along = new Vector2I(Math.Abs(side.Y), Math.Abs(side.X));
        var wall = new Vector2I(along.X != 0 ? 0 : (int)Math.Round(at.X / 16) * 16, along.Y != 0 ? 0 : (int)Math.Round(at.Y / 16) * 16);
        var place = at.Dot(along) / 16;
        var nearest = (int)Math.Round(place);

        foreach (var step in new[] { nearest, nearest > place ? nearest - 1 : nearest + 1 })
        {
            var portal = new Portal(wall + (along * step * 16), side);

            if (HasRoom(portal) && !(_portals[1 - index] is { } other && other.Normal == portal.Normal
                && Dot(other.At - portal.At, portal.Normal) == 0 && Math.Abs(Dot(other.At - portal.At, along)) < 32)
                && !SharesTile(portal, _portals[1 - index]))
            {
                return portal;
            }
        }

        return null;
    }

    private static Vector2I[] Behind(Portal portal)
    {
        Vector2I Tile(int side)
        {
            var at = portal.At + (portal.Along * 8 * side) - (portal.Normal * 8);
            return new Vector2I(at.X >> 4, at.Y >> 4);
        }

        return new[] { Tile(-1), Tile(1) };
    }

    /// <summary>No tile can have two portals.</summary>
    private static bool SharesTile(Portal portal, Portal? other)
    {
        return other is { } o && Array.Exists(Behind(portal), tile => Array.IndexOf(Behind(o), tile) >= 0);
    }

    private bool HasRoom(Portal portal)
    {
        foreach (var tile in Behind(portal))
        {
            var behind = TileAt(tile.X, tile.Y);
            var front = TileAt(tile.X + portal.Normal.X, tile.Y + portal.Normal.Y);

            if (!(portal.Normal.Y < 0 ? IsFloor(behind) : IsSolid(behind)) || (portal.Normal.Y < 0 ? IsFloor(front) : IsSolid(front)))
            {
                return false;
            }
        }

        return true;
    }

    private void Fire(int index, Vector2? way)
    {
        if (!CanShoot || _wait > 0)
        {
            return;
        }

        if (way is { } aim && aim.Length() > 0.1f)
        {
            _aim = aim.Normalized();
        }

        _wait = Delay;
        _next = 1 - index;
        var (to, side, portal) = Trace(index);
        _shots.Add(new Shot { Index = index, From = Muzzle, To = to, Side = side, Fits = portal != null, Wave = _random.NextDouble() * 31, Length = Muzzle.DistanceTo(to) / ShotSpeed });
        _game.Ram.Write(SoundEffect1, ShootSound);
    }

    private void Open(Shot shot)
    {
        // Something may have changed since the shot started.
        var portal = shot.Fits ? Fit(shot.To, shot.Side, shot.Index) : null;

        if (portal == null)
        {
            _game.Ram.Write(SoundEffect1, NoSound);
        }
        else if (portal != _portals[shot.Index])
        {
            Close(shot.Index);
            _portals[shot.Index] = portal;
            _game.Ram.Write(SoundEffect1, OpenSound);
        }
    }

    /// <summary>Before a portal closes or moves, whoever is in it is pushed out.</summary>
    private void Close(int index)
    {
        if (IsOpen)
        {
            var portal = _portals[index].Value;

            for (var slot = -1; slot < Extras.Slots; slot++)
            {
                if (slot >= 0 && !Travels(slot))
                {
                    continue;
                }

                var body = slot < 0 ? PlayerBody() : ObjectBody(slot);

                if (IsNear(body, portal) && Gap(body, portal) is var gap and < 0)
                {
                    Move(body, body.Middle - ((Vector2)portal.Normal * MathF.Floor(gap)), body.Speed, Vector2I.Zero);
                }
            }
        }

        _portals[index] = null;
    }

    private void Forget(bool heard)
    {
        _reset = false;

        if (_portals[0] == null && _portals[1] == null)
        {
            return;
        }

        Close(0);
        Close(1);

        if (heard)
        {
            _game.Ram.Write(SoundEffect1, OpenSound);
        }
    }

    /// <summary>Portals stay in their area, also while the player is in Subspace or a jar.</summary>
    private void Remember()
    {
        var now = (_game.Level, _game.Area, _game.InSubspace ? 2 : _game.InJar ? 1 : 0);

        if (now == _where)
        {
            return;
        }

        var same = (now.Level, now.Area) == (_where.Level, _where.Area);

        if (same && _where.Sub == 0)
        {
            Array.Copy(_portals, _kept, 2);
            Array.Clear(_portals);
        }
        else if (same && now.Item3 == 0)
        {
            Array.Copy(_kept, _portals, 2);
        }
        else
        {
            Array.Clear(_portals);
            Array.Clear(_kept);
        }

        _where = now;
        _shots.Clear();
        _wanted.Clear();
        _turning.Clear();
        _panning = _flung = false;
    }

    /// <summary>The level starts over: nothing is where it was.</summary>
    public void NewTry() => _where = (-1, -1, 0);

    // --- The picture ---------------------------------------------------------

    private void Draw()
    {
        if (!On)
        {
            return;
        }

        var ram = _game.Ram;
        var camera = new Vector2(_game.CameraX, _game.CameraY);
        var list = new List<Stamp>();
        var time = _game.Frame / Second;

        for (var i = 0; i < 2; i++)
        {
            if (_portals[i] is { } portal)
            {
                var step = ((int)(time * 1000) / 80 % 6) + 1;
                var angle = ((Vector2)portal.Normal).Angle() + (MathF.PI / 2);

                if (IsOpen)
                {
                    list.Add(new Stamp("portalglow", portal.At - camera, angle, new Rect2(-16, -15, 32, 16), null, new Color(1, 1, 1, (80 - (Math.Abs(step - 3) * 10)) / 255f)));
                }

                list.Add(new Stamp("portal", portal.At - camera, angle, new Rect2(-16, -3, 32, 4), new Rect2(0, step * 4, 32, 4), Colours[i]));
            }
        }

        foreach (var shot in _shots)
        {
            DrawShot(list, shot, camera);
        }

        if (CanShoot && ram.Read(State) <= Climbing)
        {
            DrawAim(list, camera, time);
        }

        _game.Show(new Stamps(list));

        if (IsOpen || _turning.Count > 0)
        {
            ShowBodies(camera);
        }
    }

    private static void DrawShot(List<Stamp> list, Shot shot, Vector2 camera)
    {
        var light = Colours[shot.Index];
        var way = (shot.To - shot.From).Normalized();
        var latest = Math.Min(shot.Time, shot.Length);
        var one = new Rect2(0, 0, 1, 1);

        for (var number = (int)Math.Ceiling(Math.Max(shot.Time - (SparkAlpha / SparkFade), 0) / SparkTime); number <= latest / SparkTime; number++)
        {
            var time = number * SparkTime;
            var alpha = (float)(SparkAlpha - ((shot.Time - time) * SparkFade));

            if (alpha <= 0)
            {
                continue;
            }

            var at = shot.From + (way * (float)(time * ShotSpeed)) - camera;
            var beside = way.Orthogonal() * (float)(Math.Sin((time * Wave) + shot.Wave) * WaveSize);
            var dim = new Color(light.Darkened(0.5f), alpha);
            list.Add(new Stamp("portalprojectileparticle", (at + beside).Floor(), 0, one, null, dim));
            list.Add(new Stamp("portalprojectileparticle", (at - beside).Floor(), 0, one, null, dim));
            list.Add(new Stamp("portalprojectileparticle", at.Floor(), 0, one, null, new Color(light, alpha)));
        }

        if (!shot.IsThere)
        {
            list.Add(new Stamp("portalprojectile", (shot.From + (way * (float)(latest * ShotSpeed)) - camera).Floor(), 0, default, null, light));
        }
    }

    /// <summary>Dots that wander to where a shot would go, green where a portal fits and red where it doesn't.</summary>
    private void DrawAim(List<Stamp> list, Vector2 camera, double time)
    {
        var from = Muzzle;
        var (to, side, portal) = Trace(_next);
        var light = portal == null ? Godot.Colors.Red : Godot.Colors.Lime;
        var length = from.DistanceTo(to);

        for (var far = (float)(time % DotsTime / DotsTime) * DotsDistance; far < length; far += DotsDistance)
        {
            var alpha = Math.Clamp((far - DotsInner) / (DotsOuter - DotsInner), 0, 1);
            list.Add(new Stamp("portaldot", (from + (_aim * far) - camera).Floor(), 0, default, null, new Color(light, alpha)));
        }

        if (side != Vector2I.Zero)
        {
            list.Add(new Stamp("portalcrosshair", (to - camera).Floor(), ((Vector2)side).Angle() + (MathF.PI / 2), new Rect2(-4, -8, 8, 8), null, light));
        }
    }

    /// <summary>Whoever is half in a portal, or still turns upright after coming out.</summary>
    private void ShowBodies(Vector2 camera)
    {
        for (var slot = -1; slot < Extras.Slots; slot++)
        {
            var angle = _turning.GetValueOrDefault(slot);

            if (angle != 0)
            {
                angle = Mathf.MoveToward(angle, 0, TurnSpeed);

                if (angle == 0)
                {
                    _turning.Remove(slot);
                }
                else
                {
                    _turning[slot] = angle;
                }
            }

            if (slot < 0 ? _game.Ram.Read(State) != 0 : !Travels(slot))
            {
                _turning.Remove(slot);
                continue;
            }

            var body = slot < 0 ? PlayerBody() : ObjectBody(slot);
            var box = new Rect2(body.Middle - (body.Size / 2) - camera, body.Size).Grow(slot < 0 ? 5 : 3);
            var shown = false;

            for (var i = 0; i < 2 && IsOpen; i++)
            {
                var (from, to) = (_portals[i].Value, _portals[1 - i].Value);

                if (IsNear(body, from) && Gap(body, from) < 0.5f)
                {
                    var goal = OtherSide(body.Middle, body.Size, from, to);
                    _game.Show(new InPortal(box, angle, from.At - camera, from.Normal, goal.At - camera, goal.Turn + angle, goal.Flips, to.At - camera, to.Normal, true));
                    shown = true;
                    break;
                }
            }

            if (!shown && angle != 0)
            {
                _game.Show(new InPortal(box, angle, Vector2.Zero, Vector2.Zero, Vector2.Zero, 0, false, Vector2.Zero, Vector2.Zero, false));
            }
        }
    }
}
