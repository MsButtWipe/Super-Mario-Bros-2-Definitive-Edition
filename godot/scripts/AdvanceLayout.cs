using Nescafe;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// Plays the levels as they are laid out in Super Mario Advance. The
/// NES game loads its area as always; this puts the tiles, doors and enemies of
/// the other version in their place. Things only the Advance version has, such
/// as giant vegetables, are left out or become the nearest thing the NES game has.
/// </summary>
public sealed class AdvanceLayout
{
    private const ushort CurrentLevel = 0x0531, CurrentArea = 0x0532;
    private const ushort AreaPointers = 0x051D;
    private const ushort LastPage = 0x053F, IsHorizontal = 0xEC;
    private const ushort LevelMap = 0x6000, JarMap = 0x0700;
    private const ushort LevelData = 0x7800, JarData = 0x7A00, EnemyData = 0x7B00;
    private const int JarArea = 4;
    private const int PageSize = 0xF0;

    private const byte Sky = 0x40;
    private const byte AroundJar = 0xC6;
    private const int Dark = 0x000, AdvanceSky = 0x22, LightDoor = 0x34, WoodWall = 0x114, SmallJarTop = 0x2C6;

    // Looks of the areas inside jars, which some levels only have in the
    // Advance version. As the NES game writes them: colors and a jar's music.
    private const int JarLook = 0x74C, SandJarLook = 0x744;
    private static readonly byte[] JarHeader = { 0x18, 0xE3, 0x01, 0x01, 0xFF };

    // Tiles of the NES game for those of the Advance version, by number:
    // "from: tile tile tile"
    private const string TileTable =
        "000:000102030405060708090A0B0C0D090B0D1140404040080807 01A:40909090 01F:409090404142434445464748494A4B4C4D4E4F505152 " +
        "03A:58595A5B8081828384858687858684858586868783838A8B8C8D8E8F8E8F 059:C0C1C2C3 " +
        "060:C7C8C9838383835C5D5F5D5F5D5F5D5F5D5F5E5E40405C5C5D5F5D5F5D5F5D5F5D5F5E 087:5C5D5F5D5F5D5F5D5F5D5F5E4040 " +
        "096:44444B44 09E:40 100:12131415161765666666616465 10E:6768 113:9293949596976464CACECACBCCCDCECFD0D1D2D3D464646464646414 " +
        "200:18 202:1A 204:1C1D1E 208:202122D5D59999 210:A2A2A2A269 217:6C 21A:6F707172737475767778797AA2A4A4A4A4A4A4A4A4A4 231:99 " +
        "233:9B9C9D 237:A0A0 23C:76 242:AAAB18189B9BD6D6D5D6 24E:6062636161595959595959595AD5 " +
        "25D:D59C9C9C9C9C9C76A4A4A4A4A4A4A47677A0A0A0A0A0A0A0A0A0A09C9C9C9C 27E:A0A0A0A0A0A0A0A0A09CA0A0A0A0 28E:A0A0A0A0 " +
        "293:9CA0A09E9E9E9E9E9E9E9EC69E9E9E9E9E9EC69E9E9E9EC69E9EC69E9E9E9E9E9E9E9EC6C69E9E9E9E9E9E9E9E9E9E9E9E9E 2C6:4040";

    // The Advance version draws some tiles the same that differ here. Where the
    // NES area has one of these at the same place, it stays. Elsewhere it is the
    // usual tile, or for walls that of the nearest place that is known.
    private static readonly (int From, int To, bool Wall, byte[] Tiles)[] Alike =
    {
        (0x00A, 0x00A, true, new byte[] { 0x0C }),
        (AdvanceSky, AdvanceSky, false, new byte[] { 0x01, 0x02, 0x03, 0x88, 0x89 }), // in the background there
        (0x041, 0x041, false, new byte[] { 0xA8, 0xA9 }),
        (0x105, 0x105, false, new byte[] { 0x07 }),
        (0x10B, 0x10B, false, new byte[] { 0x19 }),
        (0x115, 0x116, true, new byte[] { 0x80, 0x81 }),
        (0x127, 0x127, false, new byte[] { 0xC2 }),
        (0x20B, 0x20C, false, new byte[] { 0x6C }),
        (0x21A, 0x21F, false, new byte[] { 0x73, 0x74 }),
        (0x25E, 0x263, true, new byte[] { 0x19, 0xD7 }),
        (0x26E, 0x295, true, new byte[] { 0x1F, 0x9C, 0x9F, 0xA5, 0xA6, 0xA7 }),
    };

    // Single tiles of a wall, which are not in other places
    private static readonly byte[] Unique = { 0x9F, 0xA5, 0xA6, 0xA7 };

    private static readonly Dictionary<int, byte> Tiles = ReadTable();

    // Enemies with another number here, and the nearest to those only the
    // Advance version has. What is not listed and above the last plain one of
    // the NES game is left out.
    private static readonly Dictionary<int, byte> Enemies = new()
    {
        [0x02] = 0x03, // pink Shy Guy
        [0x03] = 0x02, // Tweeter
        [0x32] = 0x01, // giant Shy Guy
        [0x36] = 0x03, // giant pink Shy Guy
        [0x37] = 0x0E, // giant Ninji
        [0x41] = 0x3B, // falling logs
        [0x43] = 0x3D, // key
        [0x48] = 0x42, // Hawkmouth to the right
        [0x49] = 0x43, // Hawkmouth to the left
        [0x4A] = 0x44, // crystal ball
        [0x4F] = 0x47, // more and more Albatosses
        [0x50] = 0x48, // more and more Beezos
        [0x51] = 0x49, // no more of those
    };

    private const int LastPlainEnemy = 0x31;
    private const int FirstBoss = 0x5C;

    // Bosses: they stay where the NES game has them.
    private static readonly HashSet<int> AdvanceBosses = new() { 0x1D, 0x1F, 0x2A, 0x21, 0x2C, 0x34, 0x69, 0x6A };

    // Where Robirdo is and where Mouser is instead: level and area
    private static readonly HashSet<(int, int)> BossRooms = new() { (8, 8), (17, 6) };

    private const ushort State = 0x51, Type = 0x90, YLo = 0x33, YHi = 0x1F, ListPlace = 0x0441;

    private readonly CpuMemory _ram;
    private readonly int[] _heartY = new int[Extras.Slots];
    private int _level = -1;

    public AdvanceLayout(Nescafe.Console console, Smb2Code code)
    {
        _ram = console.CpuMemory;

        if (!code.Has("LevelCopied", "LevelLoaded", "JarCopied", "JarLoaded"))
        {
            return;
        }

        if (code.Has("AttemptOver"))
        {
            console.Cpu.SetHook(code.Offset("AttemptOver"), () => _level = -1);
        }

        console.Cpu.SetHook(code.Offset("LevelCopied"), PrepareLevel);
        console.Cpu.SetHook(code.Offset("LevelLoaded"), ReplaceLevel);
        console.Cpu.SetHook(code.Offset("JarCopied"), PrepareJar);
        console.Cpu.SetHook(code.Offset("JarLoaded"), ReplaceJar);
    }

    /// <summary>The ROM the layout comes from, or null to play the NES one.</summary>
    public AdvanceRom Rom { get; private set; }

    /// <summary>What to play from the next level or try on.</summary>
    public Func<AdvanceRom> Choice { get; init; }

    /// <summary>Whether the rooms of the bosses that differ stay those of the NES game.</summary>
    public Func<bool> KeepBossRooms { get; init; }

    private AdvanceArea Area(int area)
    {
        var level = _ram.Read(CurrentLevel);
        return Rom == null || (BossRooms.Contains((level, area)) && KeepBossRooms()) ? null : Rom.Area(level, area);
    }

    /// <summary>Where a tile of the Advance version is in the area being loaded, if it has it.</summary>
    public int? Find(int tile)
    {
        var at = Area(_ram.Read(CurrentArea)) is { } area ? Array.FindIndex(area.Tiles, t => t == tile) : -1;
        return at < 0 ? null : at;
    }

    // --- Loading -------------------------------------------------------------

    /// <summary>
    /// The game copied an area and is about to build it. An area the NES game
    /// does not have needs a header, or it would build whatever is in the ROM.
    /// </summary>
    private void PrepareLevel()
    {
        // Not halfway through a level: its areas belong together.
        if (_ram.Read(CurrentLevel) != _level)
        {
            _level = _ram.Read(CurrentLevel);
            Rom = Choice();
        }

        if (Area(_ram.Read(CurrentArea)) is not { } area)
        {
            return;
        }

        if (IsJar(area))
        {
            WriteHeader(LevelData, area);
        }

        var pages = _ram.Read(LevelData + 2);
        _ram.Write(LevelData + 2, (byte)((area.LastPage << 4) | (pages & 15)));
    }

    private void PrepareJar()
    {
        if (Area(JarArea) is { } area && IsJar(area))
        {
            WriteHeader(JarData, area);
            WriteEnemies(area);
        }
    }

    private static bool IsJar(AdvanceArea area) => area.Look is JarLook or SandJarLook;

    private void WriteHeader(ushort address, AdvanceArea area)
    {
        for (var i = 0; i < JarHeader.Length; i++)
        {
            _ram.Write((ushort)(address + i), i == 2 ? (byte)((area.LastPage << 4) | JarHeader[i]) : JarHeader[i]);
        }
    }

    private void ReplaceLevel()
    {
        Placed = null;

        if (Area(_ram.Read(CurrentArea)) is not { } area)
        {
            return;
        }

        WriteTiles(area, LevelMap);
        Placed = new byte[area.Tiles.Length];

        for (var i = 0; i < Placed.Length; i++)
        {
            Placed[i] = _ram.Read((ushort)(LevelMap + i));
        }

        for (var page = 0; page < area.Pointers.Length; page++)
        {
            _ram.Write((ushort)(AreaPointers + (page * 2)), (byte)(area.Pointers[page] >> 8));
            _ram.Write((ushort)(AreaPointers + (page * 2) + 1), (byte)area.Pointers[page]);
        }

        WriteEnemies(area);
    }

    private void ReplaceJar()
    {
        if (Area(JarArea) is { } area && IsJar(area))
        {
            WriteTiles(area, JarMap);
        }
    }

    /// <summary>The blocks of this area as it started, or null if it is not from Advance.</summary>
    public byte[] Placed { get; private set; }

    /// <summary>Hearts that are a part of the level stay where they are; those of enemies float away.</summary>
    public void Tick()
    {
        for (var slot = 0; slot < Extras.Slots; slot++)
        {
            var placed = Rom != null && _ram.Read((ushort)(State + slot)) == 1 && _ram.Read((ushort)(Type + slot)) == 0
                && _ram.Read((ushort)(ListPlace + slot)) != 0xFF;
            var y = (_ram.Read((ushort)(YHi + slot)) << 8) | _ram.Read((ushort)(YLo + slot));

            if (!placed)
            {
                _heartY[slot] = -1;
            }
            else if (_heartY[slot] < 0)
            {
                _heartY[slot] = y;
            }
            else
            {
                _ram.Write((ushort)(YHi + slot), (byte)(_heartY[slot] >> 8));
                _ram.Write((ushort)(YLo + slot), (byte)_heartY[slot]);
            }
        }
    }

    // --- Tiles ---------------------------------------------------------------

    private void WriteTiles(AdvanceArea area, ushort map)
    {
        var size = map == JarMap ? PageSize : area.Tiles.Length;
        var here = new byte[size];

        for (var i = 0; i < size; i++)
        {
            here[i] = _ram.Read((ushort)(map + i));
        }

        // Rows and columns of the area, whichever way its pages go on
        var across = !IsJar(area) && _ram.Read(IsHorizontal) != 0;
        var pages = size / PageSize;
        var (width, height) = across ? (pages * 16, 15) : (16, pages * 15);
        int At(int x, int y) => across ? (x / 16 * PageSize) + (y * 16) + (x & 15) : (y * 16) + x;
        bool Inside(int x, int y) => x >= 0 && y >= 0 && x < width && y < height;
        int From(int x, int y) => Inside(x, y) ? area.Tiles[At(x, y)] : -1;

        var tiles = new byte[size];
        var known = new bool[size];

        for (var i = 0; i < size; i++)
        {
            tiles[i] = Tiles.GetValueOrDefault(area.Tiles[i], Sky);
            known[i] = here[i] == tiles[i];

            if (!known[i] && IndexAlike(area.Tiles[i]) is >= 0 and var alike && Array.IndexOf(Alike[alike].Tiles, here[i]) >= 0)
            {
                tiles[i] = here[i];
                known[i] = true;
            }
        }

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var at = At(x, y);
                var tile = area.Tiles[at];

                if (!known[at] && IndexAlike(tile) is >= 0 and var alike && Alike[alike].Wall)
                {
                    tiles[at] = Nearest(x, y, alike) ?? tiles[at];
                }
                else if (tile == SmallJarTop && From(x, y + 1) is >= 0x21B and <= 0x21D)
                {
                    tiles[at] = here[at] is 0x73 or 0x74 ? here[at] : (byte)0x74;
                }
                else if (tile == Dark && here[at] == Sky && From(x - 1, y) != Dark && From(x + 1, y) != Dark && From(x, y - 1) != Dark)
                {
                    // The top of a door that is higher there
                    tiles[at] = Sky;
                }
                else if (tile == AdvanceSky && From(x - 1, y) == WoodWall && From(x + 1, y) == WoodWall)
                {
                    // Behind something only that version has
                    tiles[at] = Tiles[WoodWall];
                }
                else if (From(x, y - 1) == Dark && tile is AdvanceSky or (>= 0x26 and <= 0x2C) or (>= 0x96 and <= 0x99))
                {
                    // In a cave below the open: what is behind these is dark.
                    tiles[at] = 0;
                }
                else if (tiles[at] is 0x01 or 0x02)
                {
                    // Half a cloud is none.
                    var other = tiles[at] == 1 ? x + 1 : x - 1;

                    if (From(other, y) != AdvanceSky || here[At(other, y)] != (tiles[at] ^ 3))
                    {
                        tiles[at] = Sky;
                    }
                }
            }
        }

        LightDoors();

        if (IsJar(area))
        {
            FillAround();
        }

        for (var i = 0; i < size; i++)
        {
            _ram.Write((ushort)(map + i), tiles[i]);
        }

        // The wall tile that is used around here
        byte? Nearest(int x, int y, int alike)
        {
            var best = int.MaxValue;
            byte? found = null;

            for (var row = 0; row < height; row++)
            {
                // The bricks of a boss room change from row to row.
                var away = Math.Abs(row - y) * 4;

                for (var column = Math.Max(0, x - 24); column < Math.Min(width, x + 25); column++)
                {
                    var i = At(column, row);

                    if (away + Math.Abs(column - x) < best && known[i] && IndexAlike(area.Tiles[i]) == alike && Array.IndexOf(Unique, tiles[i]) < 0)
                    {
                        best = away + Math.Abs(column - x);
                        found = tiles[i];
                    }
                }
            }

            return found;
        }

        // Light falls in through these, further with each row.
        void LightDoors()
        {
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (From(x, y) != LightDoor || From(x, y - 1) == LightDoor)
                    {
                        continue;
                    }

                    var rows = 1;

                    while (From(x, y + rows) == LightDoor)
                    {
                        rows++;
                    }

                    foreach (var side in new[] { -1, 1 })
                    {
                        if (From(x + side, y) == LightDoor || !FallsTo(side, x, y))
                        {
                            continue;
                        }

                        for (var row = 0; row < rows; row++)
                        {
                            for (var i = 0; i <= row && From(x + (side * (i + 1)), y + row) == AdvanceSky; i++)
                            {
                                tiles[At(x + (side * (i + 1)), y + row)] = (byte)(i < row ? 0x54 : side < 0 ? 0x55 : 0x53);
                            }
                        }
                    }
                }
            }
        }

        // As on the NES, or else to where there is more room
        bool FallsTo(int side, int x, int y)
        {
            for (var row = -4; row <= 4; row++)
            {
                for (var column = -4; column <= 4; column++)
                {
                    if (Inside(x + column, y + row) && here[At(x + column, y + row)] is (0x53 or 0x55) and var light)
                    {
                        return light == (side < 0 ? 0x55 : 0x53);
                    }
                }
            }

            return Room(side) > Room(-side) || (side > 0 && Room(side) == Room(-side));

            int Room(int way)
            {
                var room = 0;

                for (var i = x + way; From(i, y) == LightDoor || From(i, y) == AdvanceSky; i += way)
                {
                    room++;
                }

                return room;
            }
        }

        // What is around a jar, up to its walls
        void FillAround()
        {
            var next = new Queue<(int X, int Y)>();

            for (var y = 0; y < height; y++)
            {
                next.Enqueue((0, y));
                next.Enqueue((width - 1, y));
            }

            for (var x = 0; x < width; x++)
            {
                next.Enqueue((x, height - 1));
            }

            while (next.TryDequeue(out var place))
            {
                if (Inside(place.X, place.Y) && From(place.X, place.Y) == AdvanceSky && tiles[At(place.X, place.Y)] != AroundJar)
                {
                    tiles[At(place.X, place.Y)] = AroundJar;
                    next.Enqueue((place.X - 1, place.Y));
                    next.Enqueue((place.X + 1, place.Y));
                    next.Enqueue((place.X, place.Y - 1));
                    next.Enqueue((place.X, place.Y + 1));
                }
            }
        }
    }

    private static int IndexAlike(int tile) => Array.FindIndex(Alike, a => tile >= a.From && tile <= a.To);

    private static Dictionary<int, byte> ReadTable()
    {
        var table = new Dictionary<int, byte>();

        foreach (var run in TileTable.Split(' '))
        {
            var first = Convert.ToInt32(run[..3], 16);
            var tiles = Convert.FromHexString(run[4..]);

            for (var i = 0; i < tiles.Length; i++)
            {
                table[first + i] = tiles[i];
            }
        }

        return table;
    }

    // --- Enemies -------------------------------------------------------------

    /// <summary>
    /// Writes the enemies the way the game keeps them: for each page the size
    /// of its list, then a type and a place for each.
    /// </summary>
    private void WriteEnemies(AdvanceArea area)
    {
        var pages = new List<(byte Type, byte Place)>[area.LastPage + 1];
        var horizontal = !IsJar(area) && _ram.Read(IsHorizontal) != 0;

        for (var page = 0; page < pages.Length; page++)
        {
            pages[page] = new List<(byte, byte)>();
        }

        foreach (var (type, x, y) in area.Objects)
        {
            var page = horizontal ? x >> 4 : y >> 4;

            if (page < pages.Length && Enemy(type) is { } enemy)
            {
                pages[page].Add((enemy, (byte)((x << 4) | (y & 15))));
            }
        }

        if (!IsJar(area))
        {
            AddBosses(pages);
        }

        var at = 0;

        foreach (var page in pages)
        {
            _ram.Write((ushort)(EnemyData + at++), (byte)((page.Count * 2) + 1));

            foreach (var (type, place) in page)
            {
                _ram.Write((ushort)(EnemyData + at++), type);
                _ram.Write((ushort)(EnemyData + at++), place);
            }
        }

        _ram.Write((ushort)(EnemyData + at), 1);
    }

    private static byte? Enemy(int type)
    {
        if (Enemies.TryGetValue(type, out var enemy))
        {
            return enemy;
        }

        return type <= LastPlainEnemy && !AdvanceBosses.Contains(type) ? (byte)type : null;
    }

    private void AddBosses(List<(byte, byte)>[] pages)
    {
        var at = 0;

        foreach (var page in pages)
        {
            var size = _ram.Read((ushort)(EnemyData + at));

            for (var i = 1; i + 1 < size; i += 2)
            {
                var type = _ram.Read((ushort)(EnemyData + at + i));

                if ((type & 0x7F) >= FirstBoss)
                {
                    page.Add((type, _ram.Read((ushort)(EnemyData + at + i + 1))));
                }
            }

            at += Math.Max((int)size, 1);
        }
    }
}
