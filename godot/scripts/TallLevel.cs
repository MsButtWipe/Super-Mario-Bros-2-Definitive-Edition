using Nescafe;
using System;

namespace Smb2Godot;

/// <summary>
/// Makes vertical areas, which are one screen wide in the game, as wide as the
/// picture. Every area gets a page of 16 columns on both sides, made from the
/// area itself: walls, floors and hills at its edges just go on.
/// These are real: everybody can walk there. As in the game, who leaves the
/// picture on one side comes back on the other.
///
/// The game keeps the horizontal position in these areas in 8 bits. Its second
/// byte, always 0 there, says here which page it is: -1, 0 or 1.
/// </summary>
public sealed class TallLevel
{
    private const ushort ScreenKind = 0x0100;
    private const int InArea = 0x80;
    private const ushort PlayerXHi = 0x14, PlayerXLo = 0x28;
    private const ushort ObjectXHi = 0x15, ObjectXLo = 0x29;
    private const ushort CurrentObject = 0x12;
    private const ushort IsHorizontal = 0xEC, TileColumn = 0xE5, TilePage = 0xE8;
    private const ushort LastPage = 0x053F, CurrentLevel = 0x0531, CurrentArea = 0x0532;
    private const ushort NeedsScroll = 0xD8, RowsToScroll = 0x0504, Locks = 0x041B;
    private const ushort LevelMap = 0x6000, JarMap = 0x0700, InSubspaceOrJar = 0x0628;
    private const ushort ScreenLeftHi = 0x04BE, ScreenLeftLo = 0x04C0;
    private const ushort ObjectType = 0x90, ObjectState = 0x51;

    private const int PageSize = 0xF0;
    public const int JarPage = 10; // also of Subspace
    private const int SideSize = (JarPage + 1) * PageSize;
    public const int Furthest = 240; // as far as the added pages can be used

    // Tiles
    private const byte Sky = 0x40, CloudMiddle = 0x14, HillTop = 0xCC, HillInside = 0xC8;

    // Tiles with a left and a right version
    private static readonly byte[] Pairs =
    {
        0x01, 0x02, 0x09, 0x0D, 0x13, 0x15, 0x53, 0x55, 0x5C, 0x5E, 0x5D, 0x5F, 0x60, 0x62, 0x75, 0x77,
        0x84, 0x87, 0xC7, 0xC9, 0xCA, 0xCE, 0xCB, 0xCF, 0xD0, 0xD1, 0xD2, 0xD3,
    };

    private readonly CpuMemory _ram;
    private readonly Cpu _cpu;
    private readonly Smb2Code _code;

    private int _tileSide; // side the tile the game looks up is on
    private int _extra;

    public TallLevel(Nescafe.Console console, Smb2Code code)
    {
        _ram = console.CpuMemory;
        _cpu = console.Cpu;
        _code = code;

        if (!code.Complete)
        {
            return;
        }

        cpuHook("AreaStart", Build);
        cpuHook("TallLoop", Build);
        cpuHook("ScrollStops", Unlock);
        cpuHook("SubspaceMade", BuildSubspace);

        // Moving
        Hook("PlayerAcross", () => { Wrap(PlayerXHi, PlayerXLo); _cpu.Return(); });
        Hook("ObjectAcross", () => _cpu.Jump(code.Address("ObjectAcrossHi")));
        Hook("ObjectMoved", () => WrapObject(_ram.Read(CurrentObject)));

        foreach (var name in new[] { "ReplaceAcross0", "ReplaceAcross3", "SnapObject", "SnapPlayer0", "SnapPlayer3" })
        {
            Hook(name, () => _cpu.SetFlags(1)); // carry over to the second byte, as in horizontal areas
        }

        // Finding tiles
        Hook("PlayerTile", () => _cpu.Jump(code.Address("PlayerTileY")));
        Hook("ObjectTile", () => _cpu.Jump(code.Address("ObjectTileY")));

        foreach (var bank in new[] { "0", "3" })
        {
            Hook("TilePage" + bank, ChooseSide, ChooseSubspaceSide);
            Hook("TileAddress" + bank, PointToSide, PointToSide);
            Hook("ReplaceStore" + bank, ReplaceTile, ReplaceTile);
        }

        Hook("Explode", () => { if (_cpu.A != 0) _cpu.Jump(code.Address("ExplodeExit")); });

        // Touching each other
        Hook("HitboxA", () => _cpu.Jump(code.Address("HitboxAHeight")));
        Hook("HitboxB", () => _cpu.Jump(code.Address("HitboxBHeight")));
        Hook("HitWrap", () => _cpu.Jump(code.Address("HitNoWrap")));

        void cpuHook(string name, Action action) => _cpu.SetHook(code.Offset(name), action);
    }

    private void Hook(string name, Action action, Action inSubspace = null)
    {
        _cpu.SetHook(_code.Offset(name), () =>
        {
            if (Active)
            {
                action();
            }
            else if (inSubspace != null && _extra > 0 && IsSubspace(_ram))
            {
                inSubspace();
            }
        });
    }

    /// <summary>How much wider than the NES screen the picture is.</summary>
    public int Extra
    {
        get => _extra;
        set
        {
            if (_extra == value)
            {
                return;
            }

            var before = _extra;
            _extra = value;

            if (_code.Complete && _ram.Read(ScreenKind) >= InArea && IsTall(_ram))
            {
                if (before <= 0)
                {
                    Build();
                }

                // Nobody may stay where the picture no longer goes.
                Wrap(PlayerXHi, PlayerXLo);

                for (var slot = 0; slot < 9; slot++)
                {
                    WrapObject(slot);
                }
            }
        }
    }

    public bool Active => _extra > 0 && _code.Complete && IsTall(_ram);

    public static bool IsTall(CpuMemory ram) => ram.Read(IsHorizontal) == 0;

    public static bool IsSubspace(CpuMemory ram) => ram.Read(IsHorizontal) != 0 && ram.Read(InSubspaceOrJar) == 2;

    /// <summary>Edges of the picture in the area.</summary>
    public int Left => -(_extra / 2);
    public int Right => 256 + _extra + Left;

    /// <summary>
    /// Everybody stands still while a vertical area scrolls. The game forgets
    /// to let them go if the area ends before it has scrolled all the way.
    /// </summary>
    private void Unlock()
    {
        if ((_ram.Read(NeedsScroll) & 4) != 0 && _ram.Read(RowsToScroll) is > 0 and < 0x12)
        {
            for (var i = 0; i < 8; i++)
            {
                _ram.Write((ushort)(Locks + i), 0);
            }
        }
    }

    // --- Moving --------------------------------------------------------------

    private void WrapObject(int slot) => Wrap((ushort)(ObjectXHi + slot), (ushort)(ObjectXLo + slot));

    private void Wrap(ushort hi, ushort lo)
    {
        var x = Wrap((short)((_ram.Read(hi) << 8) | _ram.Read(lo)));
        _ram.Write(hi, (byte)(x >> 8));
        _ram.Write(lo, (byte)x);
    }

    /// <summary>Out of the picture on one side is into it on the other.</summary>
    public int Wrap(int x)
    {
        if (_extra <= 0)
        {
            return x & 0xFF;
        }

        var from = Math.Max(Left, -Furthest) - 16;
        var to = Math.Min(Right, 256 + Furthest);
        var size = to - from;
        return ((((x - from) % size) + size) % size) + from;
    }

    // --- Tiles ---------------------------------------------------------------

    /// <summary>The game found the page of a tile; A is that, $02 the page across.</summary>
    private void ChooseSide()
    {
        var column = ((sbyte)_ram.Read(2) * 16) + _ram.Read(TileColumn);

        // Past the edge of the picture is what is at the other edge, so
        // nobody comes out inside a wall there.
        if (column * 16 >= Right)
        {
            column = Left >> 4;
        }
        else if ((column * 16) + 16 <= Left)
        {
            column = (Right - 1) >> 4;
        }

        column = Math.Clamp(column, -16, 31);
        _tileSide = column >> 4;
        _ram.Write(2, 0);
        _ram.Write(TileColumn, (byte)(column & 15));
    }

    /// <summary>The same in Subspace, which is page 10 of a horizontal area.</summary>
    private void ChooseSubspaceSide()
    {
        var column = Math.Clamp((((sbyte)_ram.Read(2) - JarPage) * 16) + _ram.Read(TileColumn), -16, 31);
        _tileSide = column >> 4;
        _ram.Write(2, JarPage);
        _cpu.A = JarPage; // the page to read from
        _ram.Write(TileColumn, (byte)(column & 15));
    }

    private void PointToSide()
    {
        if (_tileSide != 0)
        {
            var address = CpuMemory.AddedStart + SideOffset(_tileSide) + (_ram.Read(TilePage) * PageSize);
            _ram.Write(1, (byte)address);
            _ram.Write(2, (byte)(address >> 8));
            _tileSide = 0;
        }
    }

    /// <summary>
    /// The game puts tile A in place, and then on the NES screen, which the
    /// added pages are not on.
    /// </summary>
    private void ReplaceTile()
    {
        var address = _ram.Read(1) | (_ram.Read(2) << 8);

        if (address >= CpuMemory.AddedStart && address < LevelMap)
        {
            _ram.Write((ushort)(address + _cpu.Y), _cpu.A);
            _cpu.X = _ram.Read(3);
            _cpu.Return();
        }
    }

    private static int SideOffset(int side) => side < 0 ? 0 : SideSize;

    /// <summary>The tile at a row and column of the area; columns go from -16 to 31.</summary>
    public static byte Tile(CpuMemory ram, int page, int row, int column)
    {
        column = Math.Clamp(column, -16, 31);
        var place = (row * 16) + (column & 15);

        if (column is >= 0 and < 16)
        {
            return ram.Read((ushort)((page == JarPage ? JarMap : LevelMap + (page * PageSize)) + place));
        }

        return ram.Added[SideOffset(column < 0 ? -1 : 1) + (page * PageSize) + place];
    }

    /// <summary>Makes the added pages for the area the game just loaded.</summary>
    private void Build()
    {
        if (!IsTall(_ram))
        {
            return;
        }

        var last = Math.Min((int)_ram.Read(LastPage), 9);

        for (var page = 0; page <= JarPage; page++)
        {
            for (var row = 0; row < 15; row++)
            {
                BuildRow(page, row, -1, last);
                BuildRow(page, row, 1, last);
            }
        }
    }

    // --- Subspace ------------------------------------------------------------

    /// <summary>
    /// The game mirrors the 16 columns on the screen for Subspace. Beside them
    /// come the ones that were beside the screen, mirrored just the same.
    /// </summary>
    private void BuildSubspace()
    {
        var first = ((_ram.Read(ScreenLeftHi) * 256) + _ram.Read(ScreenLeftLo) + 8) >> 4;
        var width = WideLevel.LevelWidth(_ram);
        var shown = _extra - WideLevel.LeftPart(first * 16, width, _extra);

        for (var column = -16; column < 32; column++)
        {
            if (column == 0)
            {
                column = 16;
            }

            var from = first + 15 - column;
            var inside = from >= 0 && from < width / 16;
            var visible = inside && (column * 16) + 16 > -shown && column * 16 < 256 + _extra - shown;
            from = Math.Clamp(from, 0, (width / 16) - 1);

            for (var row = 0; row < 15; row++)
            {
                var address = LevelMap + (from / 16 * PageSize);
                var place = (row * 16) + (from & 15);
                var tile = _ram.Read((ushort)(address + place));

                if (visible && tile is 0x41 or 0x42)
                {
                    CreateMushroom(tile, address, place, column, row);
                }

                _ram.Added[SideOffset(column < 0 ? -1 : 1) + (JarPage * PageSize) + (row * 16) + (column & 15)] =
                    !inside && IsSpecial(tile) ? Sky : InSubspace(tile);
            }
        }
    }

    // Everything the game keeps for each of its nine objects
    private static readonly ushort[] ObjectTables =
    {
        0x15, 0x1F, 0x29, 0x33, 0x3D, 0x47, 0x51, 0x5B, 0x65, 0x6F, 0x79, 0x86, 0x90, 0x9F, 0xA8, 0xB1,
        0x0408, 0x0412, 0x042F, 0x0438, 0x0441, 0x044A, 0x0453, 0x045C, 0x0465, 0x046E, 0x0477, 0x0480,
        0x0489, 0x0492, 0x049B, 0x04A4, 0x04CC, 0x04D6,
    };

    /// <summary>
    /// A mushroom beside the NES screen. The game always makes them as its
    /// first object, so that one is put aside and the new one gets another place.
    /// </summary>
    private void CreateMushroom(byte tile, int address, int place, int column, int row)
    {
        var slot = Array.FindIndex(new[] { 1, 2, 3, 4 }, i => _ram.Read((ushort)(ObjectState + i)) == 0) + 1;

        if (slot == 0)
        {
            return;
        }

        var kept = Array.ConvertAll(ObjectTables, table => _ram.Read(table));
        var registers = (_cpu.A, _cpu.X, _cpu.Y);
        _ram.Write(ObjectType, 0xFF);
        _ram.Write(1, (byte)address);
        _ram.Write(2, (byte)(address >> 8));
        _cpu.A = tile;
        _cpu.X = (byte)((row * 16) + (column & 15));
        _cpu.Y = (byte)place;
        _cpu.Call(_code.Address("SubspaceTile"));
        (_cpu.A, _cpu.X, _cpu.Y) = registers;

        if (_ram.Read(ObjectType) != 0xFF) // else it was taken before
        {
            foreach (var table in ObjectTables)
            {
                _ram.Write((ushort)(table + slot), _ram.Read(table));
            }

            _ram.Write((ushort)(ObjectXHi + slot), (byte)(JarPage + (column >> 4)));
        }

        for (var i = 0; i < ObjectTables.Length; i++)
        {
            _ram.Write(ObjectTables[i], kept[i]);
        }
    }

    /// <summary>
    /// What is at the edge of the area goes straight on beside it: walls,
    /// floors and hills. That is also as far as it was from there around to the
    /// other side. Nothing begins there, except for clouds in the background.
    /// </summary>
    private void BuildRow(int page, int row, int side, int last)
    {
        if (page != JarPage && _ram.Look == null && _ram.Read(CurrentLevel) == 0 && _ram.Read(CurrentArea) == 0)
        {
            BuildFlat(page, row, side, last);
            return;
        }

        var edge = side < 0 ? 0 : 15;
        var own = Tile(_ram, page, row, edge);
        var tile = own switch
        {
            0x13 or 0x15 => CloudMiddle,
            0xC7 or 0xC9 => HillInside,
            0xCA or 0xCE or (>= 0xD0 and <= 0xD3) => HillTop,
            _ when IsLoose(own) => Behind(page, row, side),
            _ => own,
        };

        if (tile != own && !IsLoose(own) && _extra > 0)
        {
            // It does not end at the edge of the area anymore.
            _ram.Write((ushort)((page == JarPage ? JarMap : LevelMap + (page * PageSize)) + (row * 16) + edge), tile);
        }

        for (var i = 0; i < 16; i++)
        {
            var mirrored = Tile(_ram, page, row, edge - (side * i));
            _ram.Added[SideOffset(side) + (page * PageSize) + (row * 16) + (side < 0 ? 15 - i : i)] =
                tile == Sky && IsCloud(mirrored) ? Mirror(mirrored) : tile;
        }
    }

    /// <summary>What is behind something at the edge that must be there only once.</summary>
    private byte Behind(int page, int row, int side)
    {
        for (var i = 1; i < 16; i++)
        {
            var next = Tile(_ram, page, row, (side < 0 ? 0 : 15) - (side * i));

            if (IsBackground(next))
            {
                return next;
            }
        }

        return Sky;
    }

    /// <summary>
    /// Beside the very first area of the game is only flat ground, as high as
    /// at the edge of the area, which goes on into it without a corner.
    /// </summary>
    private void BuildFlat(int page, int row, int side, int last)
    {
        var edge = side < 0 ? 0 : 15;
        var ground = page == last && row >= 13;
        var tile = !ground ? Sky : row == 14 && IsGround(Tile(_ram, page, 13, edge)) ? HillInside : HillTop;

        if (page == last && row == 13 && !IsGround(Tile(_ram, page, 13, edge)))
        {
            tile = Sky;
        }

        // A hill that is cut off by the edge of the area ends there.
        var own = Tile(_ram, page, row, edge);
        var end = own switch
        {
            HillTop => side < 0 ? (byte)0xCA : (byte)0xCE,
            HillInside => side < 0 ? (byte)0xC7 : (byte)0xC9,
            _ => own,
        };

        if (!ground && end != own && _extra > 0)
        {
            _ram.Write((ushort)(LevelMap + (page * PageSize) + (row * 16) + edge), end);
        }

        if (tile != Sky && _extra > 0)
        {
            _ram.Write((ushort)(LevelMap + (page * PageSize) + (row * 16) + edge), tile);
        }

        for (var i = 0; i < 16; i++)
        {
            _ram.Added[SideOffset(side) + (page * PageSize) + (row * 16) + i] = tile;
        }
    }

    private static bool IsGround(byte tile) => tile is >= 0xC7 and <= 0xD3;

    // Solid from all sides, or what is around a jar
    private static bool IsWall(byte tile) => tile is >= 0x18 and < 0x40 or >= 0x6D and < 0x80 or >= 0x98 and < 0xC0 or 0xC6 or >= 0xD5;

    // Doors, jars, things to pick up and mushrooms
    private static bool IsSpecial(byte tile) => tile is >= 0x41 and <= 0x57 or >= 0x59 and <= 0x5B or >= 0x69 and <= 0x74 or 0x83;

    private static bool IsClimbable(byte tile) => tile is 0x07 or 0x17 or 0x80 or 0x81 or 0x94 or 0x95 or (>= 0xC1 and <= 0xC4) or 0xD4;

    private static bool IsLoose(byte tile) => IsSpecial(tile) || IsClimbable(tile) || IsCloud(tile);

    // Small ones in the background; 0x13 to 0x15 are those to stand on
    private static bool IsCloud(byte tile) => tile is >= 0x01 and <= 0x03;

    private static bool IsBackground(byte tile) => tile is 0x00 or (>= 0x04 and <= 0x06) or 0x08 or 0x0A or Sky or 0x88 or 0x89 or 0x90;

    private static byte Mirror(byte tile)
    {
        var at = Array.IndexOf(Pairs, tile);
        return at < 0 ? tile : Pairs[at ^ 1];
    }

    /// <summary>What a tile is in Subspace, where everything is mirrored.</summary>
    public static byte InSubspace(byte tile) => tile is 0x41 or 0x42 ? (byte)0x41 : Mirror(tile);

    /// <summary>
    /// Whether a tile in Subspace is just what the mirror makes of one of the
    /// level. The game mixes up the inside of hills with their edges, which
    /// look the same on the NES, and leaves out some others.
    /// </summary>
    public static bool IsInSubspace(byte tile, byte now)
    {
        return now == InSubspace(tile) || now == tile || (tile is >= 0xC7 and <= 0xC9 && now is >= 0xC7 and <= 0xC9);
    }
}
