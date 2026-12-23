using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Smb2Godot;

/// <summary>
/// A remake (All-Stars or Advance): its pictures and how to put them together,
/// and the parts of its ROM with its sounds and levels.
/// </summary>
public sealed class StylePack
{
    /// <summary>A cell without a picture.</summary>
    public const uint Empty = 0xFFFF;

    /// <summary>One 8x8 cell: tile, first color / 4, and how it is turned.</summary>
    public readonly struct Cell
    {
        private readonly uint _bits;

        public Cell(uint bits) => _bits = bits;

        public bool IsEmpty => (_bits & 0xFFFF) == Empty;
        public int Tile => (int)(_bits & 0xFFFF);
        public int Color => (int)((_bits >> 16) & 0x7F) * 4;
        public bool FlipX => (_bits & (1u << 24)) != 0;
        public bool FlipY => (_bits & (1u << 25)) != 0;
        public bool InFront => (_bits & (1u << 26)) != 0;

        /// <summary>The tile and the colors, however it is turned.</summary>
        public uint Key => _bits & 0x7FFFFF;

        /// <summary>The same cell in a mirror.</summary>
        public Cell Mirrored => new(_bits ^ (1u << 24));
    }

    /// <summary>A scenery layer behind the level.</summary>
    public sealed class Layer
    {
        public int Width, Height;
        public float Ratio, Start;
        public Cell[] Cells;

        /// <summary>
        /// How many of its columns are known. The original screen never shows
        /// more; further on it repeats every so many columns, or, if it has no
        /// pattern, goes on as in a mirror.
        /// </summary>
        public int Known, Period;

        /// <summary>The column to draw for one that can be past the ends, and whether it is mirrored.</summary>
        public (int Column, bool Mirrored) At(int column)
        {
            if (column >= 0 && column < Known)
            {
                return (column, false);
            }

            if (Period > 0)
            {
                return column < 0
                    ? (((column % Period) + Period) % Period, false)
                    : (Known - Period + ((column - Known) % Period), false);
            }

            var turn = ((column % (Known * 2)) + (Known * 2)) % (Known * 2);
            return turn < Known ? (turn, false) : ((Known * 2) - 1 - turn, true);
        }
    }

    public sealed class Area
    {
        public bool Horizontal, Dark;
        public int Pages;
        public int[] Colors;
        public int[] Sky;
        public int[] SubspaceColors;
        public int Shade;         // how much darker it is inside of a jar
        public byte[] ShadeSpans; // from where to where, for each line
        public Dictionary<int, ushort[]> ColorCycles = new();
        public Dictionary<int, Cell[]> Blocks = new();
        public ushort[] Usual;    // the remake's block for each NES one
        public byte[] Original;   // the area as it starts on the NES
        public ushort[] Map;      // and in the remake
        public ushort[] NesMap;   // the remake's look of the area as it is on the NES
        public bool Still;        // the scenery does not move up and down
        public Layer[] Layers = new Layer[2];
        public ushort[][] Moving; // tiles that change every other frame
    }

    /// <summary>The upper and lower half of an 8x16 sprite, over time.</summary>
    public sealed class Look
    {
        public int Shift;
        public Cell[] Cells;

        /// <summary>More cells, for what is bigger in the remake: where they are from the corner of the sprite.</summary>
        public (int X, int Y, Cell Cell)[] More;

        public (Cell Top, Cell Bottom) At(int time)
        {
            var i = Shift == 255 ? 0 : ((time >> Shift) & 7) * 2;
            return (Cells[i], Cells[i + 1]);
        }
    }

    public const int Poses = 12;

    public int Style { get; private set; }

    /// <summary>The GBA has another 256 colors for sprites.</summary>
    private int ColorCount => Style == Styles.Advance ? 512 : 256;

    /// <summary>The colors of each tile, 64 bytes each; 0 is see-through.</summary>
    public byte[][] Tiles { get; private set; }
    public Dictionary<int, Area> Areas { get; } = new();

    /// <summary>[character][color], from color 1 on.</summary>
    public int[][] PlayerColors { get; private set; }

    private ushort[] _players;
    private readonly Dictionary<long, Look> _looks = new();

    /// <summary>The four tiles of a full and of an empty heart.</summary>
    public ushort[] Hearts { get; private set; }

    /// <summary>The eight tiles of a player: the upper 16x16 pixels, then the lower.</summary>
    public ReadOnlySpan<ushort> Player(int character, bool small, bool holding, int pose)
    {
        var at = ((((((character * 2) + (small ? 1 : 0)) * 2) + (holding ? 1 : 0)) * Poses) + pose) * 8;
        return _players.AsSpan(at, 8);
    }

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SMBSTYL2");

    /// <summary>
    /// The ROM of the remake with only the parts that are used: pictures,
    /// sounds and, for Advance, levels. Everything else in it is zero.
    /// </summary>
    public byte[] Rom { get; private set; }

    /// <summary>Opens a pack, or returns null if it is not one.</summary>
    public static StylePack Open(byte[] file)
    {
        if (file.Length < Magic.Length || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            return null;
        }

        using var stream = new ZLibStream(new MemoryStream(file, Magic.Length, file.Length - Magic.Length), CompressionMode.Decompress);
        using var unpacked = new MemoryStream();
        stream.CopyTo(unpacked);
        unpacked.Position = 0;
        using var reader = new BinaryReader(unpacked);

        var pack = new StylePack { Style = reader.ReadInt32() };
        var start = unpacked.Position + 4;
        unpacked.Position = start + reader.ReadInt32();
        pack.Rom = ReadRom(reader);
        unpacked.Position = start;
        pack.Read(reader);
        return pack;
    }

    // Its size, then the parts: where, how long, and what is there.
    private static byte[] ReadRom(BinaryReader reader)
    {
        var rom = new byte[reader.ReadInt32()];

        for (var count = reader.ReadInt32(); count > 0; count--)
        {
            var place = reader.ReadInt32();
            var length = reader.ReadInt32();
            reader.ReadBytes(length).CopyTo(rom, place);
        }

        return rom;
    }

    private void Read(BinaryReader reader)
    {
        ReadTiles(reader);

        for (var count = reader.ReadUInt16(); count > 0; count--)
        {
            var level = reader.ReadByte();
            var number = reader.ReadByte();
            Areas[(level * 16) + number] = ReadArea(reader);
        }

        foreach (var (number, area) in Areas)
        {
            area.NesMap = MapForNes(area, number % 16 == Jar);
        }

        foreach (var area in Areas.Values)
        {
            Array.ForEach(area.Layers, layer => FindPattern(area, layer));
        }

        ShowJarScenery();
        ReadLooks(reader);
        MakeKnownLooks();
        PlayerColors = new int[4][];
        _players = new ushort[4 * 2 * 2 * Poses * 8];

        for (var character = 0; character < 4; character++)
        {
            PlayerColors[character] = Array.ConvertAll(ReadShorts(reader, 15), c => ToRgb(c));
            ReadShorts(reader, 2 * 2 * Poses * 8).CopyTo(_players, character * 2 * 2 * Poses * 8);
        }

        Hearts = ReadShorts(reader, 8);
        ReadPictures(reader);
    }

    /// <summary>A full screen outside of the levels, such as the title.</summary>
    public sealed class Picture
    {
        public bool Curtain;  // its frame goes around the whole view
        public int Width;     // in tiles; it is always 30 high
        public int[] Colors;
        public byte[] Rows;   // where text of the NES screen goes, by row; 255 is nowhere
        public Cell[] Cells;

        /// <summary>
        /// The cells of an Advance screen, from back to front, by their place on
        /// the NES screen. Some of them shine through others.
        /// </summary>
        public (int X, int Y, Cell Cell, bool Clear, bool Below)[] Pieces;

        public int ClearShare, BelowShare; // of 16
    }

    // In this order in the pack
    public const int TitlePicture = 0, StoryPicture = 1, SelectPicture = 2, BonusPicture = 6, GameOverPicture = 7, CardPicture = 8;

    public Picture[] Pictures { get; private set; }

    /// <summary>The digits, letters and other signs, from the NES game's $D0 on.</summary>
    public Cell[] Font { get; private set; }

    public Cell Cursor { get; private set; }

    /// <summary>Snifit, cherry, star and turnip on the wheels of Bonus Chance, 4x4 tiles each.</summary>
    public Cell[] Wheels { get; private set; }

    private void ReadPictures(BinaryReader reader)
    {
        Pictures = new Picture[reader.ReadByte()];

        for (var i = 0; i < Pictures.Length; i++)
        {
            var picture = Pictures[i] = new Picture { Curtain = reader.ReadByte() == 1, Width = reader.ReadByte() };
            picture.Colors = Array.ConvertAll(ReadShorts(reader, ColorCount), c => ToRgb(c));
            picture.Rows = reader.ReadBytes(30);
            picture.Cells = ReadCells(reader, picture.Width * 30);

            if (Style == Styles.Advance)
            {
                picture.ClearShare = reader.ReadByte();
                picture.BelowShare = reader.ReadByte();
                picture.Pieces = new (int, int, Cell, bool, bool)[reader.ReadUInt16()];

                for (var j = 0; j < picture.Pieces.Length; j++)
                {
                    var (x, y, cell, how) = (reader.ReadInt16(), reader.ReadInt16(), new Cell(reader.ReadUInt32()), reader.ReadByte());
                    picture.Pieces[j] = (x, y, cell, (how & 1) != 0, (how & 2) != 0);
                }
            }
        }

        Font = ReadCells(reader, 48);
        Cursor = new Cell(reader.ReadUInt32());
        Wheels = ReadCells(reader, 4 * 16);
    }

    private void ReadTiles(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        var places = new uint[count];

        for (var i = 0; i < count; i++)
        {
            places[i] = reader.ReadUInt32();
        }

        var kinds = reader.ReadBytes(count);
        var own = new byte[reader.ReadInt32()][];

        for (var i = 0; i < own.Length; i++)
        {
            own[i] = reader.ReadBytes(reader.ReadByte());
        }

        Tiles = new byte[count][];

        for (var i = 0; i < count; i++)
        {
            var source = places[i] >= 0x80000000 ? own[places[i] & 0x7FFFFFFF] : Rom.AsSpan((int)places[i], kinds[i] == 1 ? 16 : kinds[i] == 3 ? 64 : 32);
            Tiles[i] = Decode(source, kinds[i]);
        }
    }

    /// <summary>The colors of an 8x8 tile. Kinds: 0 is SNES with 16 colors, 1 SNES with 4, 2 GBA with 16, 3 GBA with 256.</summary>
    private static byte[] Decode(ReadOnlySpan<byte> data, int kind)
    {
        if (kind == 3)
        {
            return data.ToArray();
        }

        var tile = new byte[64];

        for (var i = 0; i < 64; i++)
        {
            var y = i >> 3;
            var x = i & 7;

            if (kind == 2)
            {
                tile[i] = (byte)((data[(y * 4) + (x >> 1)] >> ((x & 1) * 4)) & 15);
                continue;
            }

            var bit = 7 - x;
            var color = ((data[y * 2] >> bit) & 1) | (((data[(y * 2) + 1] >> bit) & 1) << 1);

            if (kind == 0)
            {
                color |= (((data[16 + (y * 2)] >> bit) & 1) << 2) | (((data[17 + (y * 2)] >> bit) & 1) << 3);
            }

            tile[i] = (byte)color;
        }

        return tile;
    }

    /// <summary>The number the scenery and the map of a level's jar are under.</summary>
    public const int Jar = 15;

    public const byte JarWall = 0x9E, WoodWall = 0x93;
    private const byte NesSky = 0x40, AroundJar = 0xC6, WoodPlatform = 0x92;

    // The jars that are areas of their own: level * 16 + area
    public static readonly int[] JarAreas = { 0x13, 0x47, 0x65, 0xD4, 0xF3, 0xF5, 0xF6, 0x117 };

    // What only decorates the sky in both remakes: the start of a waterfall
    // and the like. Everything else on it is a thing the NES area lacks.
    private static readonly int[] SkyDecoration = { 18, 19, 20, 21, 26, 31, 116, 117 };

    /// <summary>
    /// Areas are not quite the same in the remakes: some platforms and plants
    /// are in other places. With the areas of the NES game everything
    /// must look like what is really there.
    /// </summary>
    private ushort[] MapForNes(Area area, bool jar)
    {
        var map = (ushort[])area.Map.Clone();

        for (var i = 0; i < map.Length; i++)
        {
            var block = area.Original[i];
            var usual = area.Usual[block];

            // The wall of a jar has its own shape in the remakes.
            if (block is JarWall or AroundJar)
            {
                continue;
            }

            var extra = Style == Styles.Advance && (block is NesSky or <= 3) && !IsEmpty(area, map[i]) && Array.IndexOf(SkyDecoration, map[i]) < 0;
            var missing = IsEmpty(area, map[i]) && !IsEmpty(area, usual);

            var platform = block == WoodWall && map[i] == area.Usual[WoodPlatform];

            if (jar || extra || missing || platform)
            {
                map[i] = usual;
            }
        }

        return map;
    }

    private static bool IsEmpty(Area area, int block) => !area.Blocks.TryGetValue(block, out var cells) || Array.TrueForAll(cells, c => c.IsEmpty);

    // Of the widest view that was tried, 21:9, in pixels
    private const int WidestView = 560;

    /// <summary>
    /// Finds out how far a layer is known and how it goes on. What was past the
    /// right edge of the original screen at the end of an area is not a part of
    /// the picture: it is empty or left from something else.
    /// </summary>
    private void FindPattern(Area area, Layer layer)
    {
        layer.Known = layer.Width;
        layer.Period = Math.Min(64, layer.Width);

        // Behind a jar is a part from the middle of the picture, with more on both sides.
        if (area.Shade > 0 && layer.Ratio == 0 && layer.Start >= 256)
        {
            return;
        }

        // Light that falls in is not scenery.
        if (!area.Horizontal || layer.Width <= 32 || (area.Dark && layer == area.Layers[1]))
        {
            return;
        }

        var pixels = area.Pages * 256;
        var screen = Style == Styles.Advance ? 240 : 256;
        var seen = (int)((((pixels - screen) * layer.Ratio) + screen) / 8);
        var needed = (int)(((Math.Max(0, pixels - WidestView) * layer.Ratio) + WidestView) / 8) + 1;

        if (layer.Ratio >= 1 || seen >= layer.Width || seen >= needed)
        {
            return;
        }

        if (Style == Styles.Advance)
        {
            // These are longer than what is seen, often long enough.
            var last = layer.Width - 1;

            while (last > 0 && Same(layer, last, layer.Width - 1))
            {
                last--;
            }

            if (last >= needed || last < seen - 8)
            {
                return;
            }
        }

        layer.Known = seen;
        layer.Period = 0;

        foreach (var period in new[] { 2, 4, 8, 16, 32, 64, 128 })
        {
            var (from, same) = (Math.Max(period, seen - 64), 0);

            for (var column = from; column < seen; column++)
            {
                same += Same(layer, column, column - period) ? 1 : 0;
            }

            if (seen - from >= 8 && same >= (seen - from) * 0.95)
            {
                layer.Period = period;
                break;
            }
        }
    }

    private static bool Same(Layer layer, int column, int other)
    {
        for (var row = 0; row < layer.Height; row++)
        {
            if (!layer.Cells[(row * layer.Width) + column].Equals(layer.Cells[(row * layer.Width) + other]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The Advance version keeps no scenery for the jars that are areas of
    /// their own. They get that of the other jars of their world.
    /// </summary>
    private void ShowJarScenery()
    {
        // The jar of 5-2 is two screens high, but only one of them has its shade.
        if (Style == Styles.AllStars && Areas.TryGetValue(0xD4, out var tall) && tall.Shade > 0)
        {
            var first = tall.ShadeSpans;
            ShadeRooms(tall);
            first.CopyTo(tall.ShadeSpans, 0);
        }

        if (Style != Styles.Advance)
        {
            return;
        }

        // Area 3 of 2-1 repeats the first page of area 2, without its scenery.
        if (Areas.TryGetValue(0x33, out var copy) && Areas.TryGetValue(0x32, out var room))
        {
            copy.Layers = room.Layers;
            copy.Moving = copy.Moving.Length >= room.Moving.Length ? copy.Moving : room.Moving;
            copy.Sky = room.Sky;
            Array.Copy(room.Colors, copy.Colors, 256);
            copy.Shade = room.Shade;
            copy.ShadeSpans = room.ShadeSpans;
        }

        foreach (var number in JarAreas)
        {
            if (!Areas.TryGetValue(number, out var area) || !Areas.TryGetValue((number & ~15) + Jar, out var jar))
            {
                continue;
            }

            area.Still = true;
            area.Layers = jar.Layers;
            area.Moving = area.Moving.Length >= jar.Moving.Length ? area.Moving : jar.Moving;
            area.Sky = jar.Sky;
            Array.Copy(jar.Colors, area.Colors, 256);
            area.Shade = jar.Shade;
            ShadeRooms(area);
        }
    }

    /// <summary>Shades every row of the area from its first open block to its last.</summary>
    private static void ShadeRooms(Area area)
    {
        area.ShadeSpans = new byte[area.Pages * 480];

        for (var y = 0; y < area.Pages * 240; y++)
        {
            var row = area.Map.AsSpan(y / 16 * 16, 16);
            var (first, last) = (0, 15);

            while (first < 16 && IsEmpty(area, row[first]))
            {
                first++;
            }

            while (last > first && IsEmpty(area, row[last]))
            {
                last--;
            }

            if (first < last)
            {
                area.ShadeSpans[y * 2] = (byte)((first * 16) + 8);
                area.ShadeSpans[(y * 2) + 1] = (byte)((last * 16) + 8);
            }
        }
    }

    private Area ReadArea(BinaryReader reader)
    {
        var area = new Area { Horizontal = reader.ReadByte() != 0, Pages = reader.ReadByte(), Dark = reader.ReadByte() != 0 };
        area.Colors = Array.ConvertAll(ReadShorts(reader, ColorCount), c => ToRgb(c));
        area.Sky = Array.ConvertAll(ReadShorts(reader, 240), c => ToRgb(c));

        area.SubspaceColors = Array.ConvertAll(ReadShorts(reader, ColorCount), c => ToRgb(c));
        area.Shade = reader.ReadByte();
        area.ShadeSpans = area.Shade > 0 ? reader.ReadBytes(480) : [];

        for (var count = reader.ReadUInt16(); count > 0; count--)
        {
            var color = reader.ReadUInt16();
            area.ColorCycles[color] = ReadShorts(reader, 64);
        }

        var ids = ReadShorts(reader, reader.ReadUInt16());

        foreach (var id in ids)
        {
            area.Blocks[id] = null;
        }

        foreach (var id in ids)
        {
            area.Blocks[id] = ReadCells(reader, 4);
        }

        area.Usual = ReadShorts(reader, 256);
        area.Original = reader.ReadBytes(area.Pages * 240);
        area.Map = ReadShorts(reader, area.Pages * 240);

        for (var i = 0; i < area.Layers.Length; i++)
        {
            var layer = new Layer { Width = reader.ReadUInt16(), Height = reader.ReadUInt16(), Ratio = reader.ReadSingle(), Start = reader.ReadSingle() };
            layer.Cells = ReadCells(reader, layer.Width * layer.Height);
            area.Layers[i] = layer;
        }

        area.Moving = new ushort[reader.ReadUInt16()][];

        for (var i = 0; i < area.Moving.Length; i++)
        {
            area.Moving[i] = ReadShorts(reader, 64);
        }

        return area;
    }

    private void ReadLooks(BinaryReader reader)
    {
        var empty = new List<(int[] Keys, Look Look)>();

        for (var count = reader.ReadInt32(); count > 0; count--)
        {
            var type = reader.ReadByte();
            var state = reader.ReadByte();
            var palette = reader.ReadByte();
            var flip = reader.ReadByte();
            var half = reader.ReadByte();
            var shift = reader.ReadByte();
            var tile = SameInAllWorlds(reader.ReadUInt16());
            var look = new Look { Shift = shift, Cells = ReadCells(reader, shift == 255 ? 2 : 16) };
            look.More = new (int, int, Cell)[reader.ReadByte()];

            for (var i = 0; i < look.More.Length; i++)
            {
                look.More[i] = (reader.ReadSByte(), reader.ReadSByte(), new Cell(reader.ReadUInt32()));
            }

            // The items are the same in every step of the animation, but some
            // were only seen as they were about to appear.
            if (tile is >= FirstMoving and < FirstMoving + 0x40 && look.More.Length == 0 && Array.TrueForAll(look.Cells, c => c.IsEmpty))
            {
                empty.Add((new[] { type, state, tile, palette, flip, half }, look));
                continue;
            }

            // The most common ones come first. What is not known exactly gets
            // the nearest thing: another state, the other half, another object.
            Add(type, state, tile, palette, flip, half, look);
        }

        foreach (var (k, look) in empty)
        {
            Add(k[0], k[1], k[2], k[3], k[4], k[5], look);
        }
    }

    private void Add(int type, int state, int tile, int palette, int flip, int half, Look look)
    {
        _looks.TryAdd(Key(0, type, state, tile, palette, flip, half), look);
        _looks.TryAdd(Key(1, type, 0, tile, palette, flip, half), look);
        _looks.TryAdd(Key(2, type, 0, tile, palette, flip, 0), look);
        _looks.TryAdd(Key(3, 0, 0, tile, palette, flip, half), look);
        _looks.TryAdd(Key(4, 0, 0, tile, palette, flip, 0), look);
    }

    // --- Doors and mushrooms --------------------------------------------------

    private const int Door = 0x3C, Mushroom = 0x3F, BossRoom = 0x40; // the same objects with a boss have this added
    private const int MushroomTile = 0x24, OpenDoorTile = 0x7E;

    private readonly Look[] _door = new Look[4]; // upper left and right, lower left and right
    private readonly Look[] _mushroom = new Look[2];
    private Look _openDoor;

    /// <summary>
    /// The door of a potion and the mushroom of Subspace, which are put
    /// together here because the pack mixes them up with what is around them.
    /// </summary>
    private void MakeKnownLooks()
    {
        var advance = Style == Styles.Advance;
        var color = advance ? 0x440000u : 0x240000u;

        Look Make(uint top, uint bottom) => new() { Shift = 255, Cells = new[] { new Cell(color | top), new Cell(color | bottom) }, More = [] };

        (_door[0], _door[1], _door[2], _door[3]) = advance
            ? (Make(0xB4C, 0xB4D), Make(0xB4E, 0xB4F), Make(0x65, 0x66), Make(0x62, 0x64))
            : (Make(0xB8F, 0xB90), Make(0xB91, 0xB92), Make(0x99, 0x9A), Make(0x96, 0x98));

        // All-Stars keeps the mushroom upside down.
        (_mushroom[0], _mushroom[1]) = advance ? (Make(0xA41, 0xA42), Make(0xA43, 0xA44)) : (Make(0xBEF, 0xBEE), Make(0xBF1, 0xBF0));

        // Behind an open door it is as dark as the line around the door.
        var line = Array.Find(Tiles[_door[2].Cells[0].Tile], c => c != 0);
        var dark = new byte[64];
        Array.Fill(dark, line);
        Tiles = [.. Tiles, dark];
        _openDoor = Make((uint)Tiles.Length - 1, (uint)Tiles.Length - 1);
    }

    private Look FindKnown(int tile, int type, int flip, int half, out int turn)
    {
        turn = flip;

        if (tile is < FirstMoving or >= FirstMoving + MovingSize)
        {
            return null;
        }

        tile &= 0x7F;

        switch (type & ~BossRoom)
        {
            case Door when tile == OpenDoorTile:
                return _openDoor;

            case Door when tile < 8:
                return _door[tile >> 1];

            case Mushroom when tile == MushroomTile:
                turn = 0;
                return _mushroom[half];

            default:
                return null;
        }
    }

    private const int FirstMoving = 0x600, MovingSize = 0x380;

    private static long Key(int kind, int type, int state, int tile, int palette, int flip, int half)
    {
        return ((long)tile << 32) | ((long)kind << 24) | ((long)type << 16) | ((long)state << 8) | (uint)((palette << 4) | (flip << 1) | half);
    }

    // Each world has its enemies elsewhere in the NES graphics, but in the same order.
    private static int SameInAllWorlds(int tile)
    {
        return tile switch
        {
            // Each character has a page of their own, with the same smoke in it.
            < 0x200 when (tile & 0x3F) is >= 0x34 and < 0x3C => tile & 0x3F,
            >= 0x300 and < 0x400 => 0x300 | (tile & 0x3F),
            >= 0x280 and < 0x600 => 0x400 | (tile & 0x7F),
            // Eight steps of an animation of the scenery, with the items between it: those stay the same.
            >= FirstMoving and < FirstMoving + MovingSize when (tile & 0x40) != 0 || (tile & 0x3F) is < 0x18 or 0x24 or (>= 0x2A and < 0x30) or (>= 0x32 and < 0x3A) => FirstMoving | (tile & 0x7F),
            _ => tile,
        };
    }

    /// <summary>
    /// The look of an 8x16 NES sprite: its place in the NES graphics / 16, the
    /// object it belongs to, and whether it is a right half. The turn says how
    /// to flip the result as well.
    /// </summary>
    public Look Find(int tile, int type, int state, int palette, int flip, int half, out int turn)
    {
        if (FindKnown(tile, type, flip, half, out turn) is { } known)
        {
            return known;
        }

        state = Math.Min(state, 3);
        tile = SameInAllWorlds(tile);

        for (var kind = 0; kind < 5; kind++)
        {
            for (turn = 0; turn < 4; turn++)
            {
                var otherHalf = kind is 2 or 4 ? 0 : (turn & 1) != 0 ? 1 - half : half;

                if (_looks.TryGetValue(Key(kind, kind < 3 ? type : 0, kind == 0 ? state : 0, tile, palette, flip ^ turn, otherHalf), out var look))
                {
                    return look;
                }
            }
        }

        // The same object, seen with other colors only
        for (var other = 0; other < 4; other++)
        {
            for (turn = 0; turn < 4; turn++)
            {
                if (_looks.TryGetValue(Key(1, type, 0, tile, other, flip ^ turn, (turn & 1) != 0 ? 1 - half : half), out var look))
                {
                    return look;
                }
            }
        }

        turn = 0;
        return null;
    }

    private static Cell[] ReadCells(BinaryReader reader, int count)
    {
        var cells = new Cell[count];

        for (var i = 0; i < count; i++)
        {
            cells[i] = new Cell(reader.ReadUInt32());
        }

        return cells;
    }

    private static ushort[] ReadShorts(BinaryReader reader, int count)
    {
        var values = new ushort[count];

        for (var i = 0; i < count; i++)
        {
            values[i] = reader.ReadUInt16();
        }

        return values;
    }

    /// <summary>From 15-bit colors to bytes R, G, B, A in memory.</summary>
    public static int ToRgb(int color)
    {
        static int Wide(int c) => (c << 3) | (c >> 2);
        return Wide(color & 31) | (Wide((color >> 5) & 31) << 8) | (Wide((color >> 10) & 31) << 16) | (255 << 24);
    }

    /// <summary>A color with some steps (of 31) less of red, green and blue.</summary>
    public static int Darker(int rgb, int steps)
    {
        int Less(int shift) => Math.Max(((rgb >> (shift + 3)) & 31) - steps, 0);
        return ToRgb(Less(0) | (Less(8) << 5) | (Less(16) << 10));
    }
}
