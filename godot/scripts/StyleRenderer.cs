using Nescafe;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Smb2Godot;

/// <summary>
/// Draws a level of the running NES game with the art of a remake: the level
/// from the map in the game's memory, the sprites from the game's sprite list.
/// </summary>
public sealed partial class StyleRenderer
{
    private const ushort CurrentLevel = 0x0531;
    private const ushort CurrentArea = 0x0532;
    private const ushort FrameCounter = 0x0010;
    private const int PageSize = 0xF0;

    // What is in a pixel
    private const byte Level = 1;   // hides sprites that are behind the level
    private const byte InFront = 2; // hides all sprites
    private const byte Light = 4;   // shines through the scenery in dark places
    private const byte Sprite = 8;
    private const byte Near = 16;   // scenery in front of the level

    private readonly Nescafe.Console _console;
    private readonly StylePack _pack;
    private readonly int _firstHeartColor;

    private int[] _pixels = Array.Empty<int>();
    private byte[] _content = Array.Empty<byte>();
    private int _width;
    private int _nesLeft;
    private int _time;
    private readonly int[] _colors = new int[512];
    private readonly Dictionary<int, (int Pose, int Until)> _steps = new();
    private int _frame;

    /// <summary>
    /// Art for sprites the NES game does not have, or a different one for some
    /// that it has: returns true if it drew the sprite. Other features can add
    /// theirs here and look at <see cref="Style"/> for which style to use.
    /// </summary>
    public event Func<StyleRenderer, ExtraSprite, bool> DrawOwn;

    public StyleRenderer(Nescafe.Console console, StylePack pack)
    {
        _console = console;
        _pack = pack;
        _firstHeartColor = pack.Style == Styles.Advance ? 0x110 : 0x90;
    }

    /// <summary>1 is All-Stars, 2 Advance.</summary>
    public int Style => _pack.Style;

    public StylePack Pack => _pack;

    /// <summary>The finished picture, one R, G, B, A value for each pixel.</summary>
    public int[] Pixels => _pixels;

    /// <summary>
    /// A block of the level: what the NES game has there, its place in the map
    /// (-1 for none), and whether to show it as in a mirror.
    /// </summary>
    public readonly record struct Place(byte Block, int Index, bool Mirrored = false);

    /// <summary>Whether what is in the level has a shadow on the scenery behind it.</summary>
    public bool Shadows { get; set; }

    private void DrawShadows()
    {
        if (!Shadows)
        {
            return;
        }

        const int offset = WideRenderer.ShadowOffset;
        const byte covers = Level | InFront | Sprite | Near, casts = Level | Sprite;
        var length = _width - offset;

        for (var y = offset; y < 240; y++)
        {
            var here = _content.AsSpan((y * _width) + offset, length);
            var cause = _content.AsSpan((y - offset) * _width, length);
            var pixels = _pixels.AsSpan((y * _width) + offset, length);

            for (var x = 0; x < length; x++)
            {
                // Eight at a time where there is nothing to do
                if (x + 8 <= length && (MemoryMarshal.Read<ulong>(cause[x..]) & (casts * 0x0101010101010101UL)) == 0)
                {
                    x += 7;
                }
                else if ((cause[x] & casts) != 0 && (here[x] & covers) == 0)
                {
                    pixels[x] = WideRenderer.Shaded(pixels[x]);
                }
            }
        }
    }

    /// <summary>How much lower than usual the sprites are in this picture, for a view of another part of the area.</summary>
    public int Down { get; set; }

    /// <summary>The extra sprites of this view, or null for those of the finished frame.</summary>
    public List<ExtraSprite> Extra { get; set; }

    private int _lift;

    /// <summary>For testing: only the level.</summary>
    public bool HideSprites { get; set; }

    public bool Knows(CpuMemory ram) => Find(ram) != null;

    private const ushort InSubspaceOrJar = 0x0628;
    private const int Jar = StylePack.Jar;
    private const int AnyJar = (3 * 16) + Jar;

    private StylePack.Area Find(CpuMemory ram)
    {
        if (ram.Read(InSubspaceOrJar) == 1)
        {
            return _pack.Areas.GetValueOrDefault((ram.Shown & ~15) + Jar) ?? _pack.Areas.GetValueOrDefault(AnyJar);
        }

        return _pack.Areas.GetValueOrDefault(ram.Shown);
    }

    private void SetSize(int width)
    {
        if (_width != width)
        {
            _width = width;
            _pixels = new int[width * 240];
            _content = new byte[width * 240];
        }
    }

    /// <summary>
    /// Draws the level. <paramref name="tileAt"/> gives the NES block at a
    /// column and row and where it is in the level map.
    /// </summary>
    public void Render(int width, int nesLeft, int left, int top, bool tall, Func<int, int, Place> tileAt)
    {
        SetSize(width);
        var ram = _console.CpuMemory;
        var area = Find(ram);
        _nesLeft = nesLeft;
        _time = ram.Read(FrameCounter);
        _frame += HideSprites ? 0 : 1;
        Array.Clear(_content);

        // Subspace is the same in the colors of the night, without scenery.
        var subspace = ram.Read(InSubspaceOrJar) == 2;
        (subspace ? area.SubspaceColors : area.Colors).CopyTo(_colors, 0);

        if (!subspace)
        {
            foreach (var (color, cycle) in area.ColorCycles)
            {
                _colors[color] = StylePack.ToRgb(cycle[(_time >> 1) & 63]);
            }
        }

        var jar = ram.Read(InSubspaceOrJar) == 1 || Array.IndexOf(StylePack.JarAreas, ram.Shown) >= 0;
        var scenery = ShowScenery || jar;

        // Without a wall behind it, a room is as dark as on the NES.
        var dark = !scenery && (area.Dark || (_console.Ppu.FramePalette[0] < 0x10 && IsBright(area.Sky[120])));

        for (var y = 0; y < 240; y++)
        {
            Array.Fill(_pixels, subspace ? _colors[0] : dark ? 255 << 24 : area.Sky[y], y * width, width);
        }

        if (subspace)
        {
            DrawBlocks(area, left, top, tall, tileAt, false);
            DrawBlocks(area, left, top, tall, tileAt, true);

            if (_console.Ppu.FrameHasSprites && !HideSprites)
            {
                DrawSprites();
            }

            DrawShadows();
            _lift = 0;
            return;
        }

        // From back to front: both layers of scenery, then the level.

        if (scenery)
        {
            DrawLayer(area, 1, left, top, false);
            DrawLayer(area, 0, left, top, false);
        }

        ShadeJar(area, left, area.ShadeSpans.Length > 480 ? top : 0);
        DrawBlocks(area, left, top, tall, tileAt, false);

        if (scenery)
        {
            DrawLayer(area, 0, left, top, true);
        }

        DrawBlocks(area, left, top, tall, tileAt, true);

        if (scenery)
        {
            DrawLayer(area, 1, left, top, true);
        }

        if (_console.Ppu.FrameHasSprites && !HideSprites)
        {
            DrawSprites();
        }

        _lift = 0;
        DrawShadows();
    }

    private static bool IsBright(int rgb) => (rgb & 255) + ((rgb >> 8) & 255) + ((rgb >> 16) & 255) > 450;

    /// <summary>What shows through the inside of a jar is darker.</summary>
    private void ShadeJar(StylePack.Area area, int left, int top)
    {
        for (var y = 0; area.Shade > 0 && y < 240; y++)
        {
            var line = Math.Clamp(top + y, 0, (area.ShadeSpans.Length / 2) - 1) * 2;
            var end = Math.Min(area.ShadeSpans[line + 1] - left, _width);

            for (var x = Math.Max(area.ShadeSpans[line] - left, 0); x < end; x++)
            {
                ref var pixel = ref _pixels[(y * _width) + x];
                pixel = StylePack.Darker(pixel, area.Shade);
            }
        }
    }

    private void DrawLayer(StylePack.Area area, int number, int left, int top, bool front)
    {
        var half = area.Dark && number == 0;

        foreach (var (cell, x, y) in Scenery.Pieces(area, number, left, top, _width, Parallax))
        {
            if ((cell.InFront && !(area.Dark && number == 1)) == front)
            {
                DrawCell(area, cell, x, y, (byte)((number == 1 ? Light : 0) | (front ? Near : 0)), half);
            }
        }
    }

    /// <summary>Whether to show the scenery behind the level. Around and in jars it is a part of them.</summary>
    public bool ShowScenery { get; set; } = true;

    /// <summary>How it moves, one of the kinds in <see cref="Scenery"/>.</summary>
    public int Parallax { get; set; } = Scenery.Detailed;

    /// <summary>How this area started if its blocks are from Advance, else null: then the map of the look fits it.</summary>
    public byte[] Placed { get; set; }

    private void DrawBlocks(StylePack.Area area, int left, int top, bool tall, Func<int, int, Place> tileAt, bool front)
    {
        var placed = Style == Styles.Advance && Placed?.Length == area.Map.Length && _console.CpuMemory.Read(InSubspaceOrJar) != 1;
        var started = placed ? Placed : area.Original;
        var map = placed ? area.Map : area.NesMap;
        var made = _console.CpuMemory.Look != null; // its blocks are nowhere in the map of this look

        for (var column = left >> 4; column << 4 < left + _width; column++)
        {
            for (var line = top >> 4; line << 4 < top + 240; line++)
            {
                var row = tall ? Math.Max(0, line) : ((line % 15) + 15) % 15;
                var (block, place, mirrored) = tileAt(column, row);
                var id = !made && place >= 0 && place < started.Length && started[place] == block ? map[place] : area.Usual[block];

                if (placed && block == StylePack.WoodWall)
                {
                    id = area.Usual[block]; // with the holes where Advance has something of its own
                }

                // The ground around a jar on the NES is scenery here.
                if (tall && block == StylePack.JarWall && (place < 0 || place >= started.Length))
                {
                    continue;
                }

                if (!area.Blocks.TryGetValue(id, out var cells))
                {
                    continue;
                }

                for (var i = 0; i < 4; i++)
                {
                    var cell = mirrored ? cells[i ^ 1].Mirrored : cells[i];

                    if (!cell.IsEmpty && cell.InFront == front)
                    {
                        DrawCell(area, cell, (column << 4) - left + ((i & 1) * 8), (line << 4) - top + ((i >> 1) * 8), front ? (byte)(Level | InFront) : Level, false);
                    }
                }
            }
        }
    }

    private void DrawCell(StylePack.Area area, StylePack.Cell cell, int left, int top, byte content, bool half)
    {
        var number = cell.Tile;

        if ((number & 0x8000) != 0)
        {
            number = area.Moving[number & 0x7FFF][(_time >> 1) & 63];

            if (number == StylePack.Empty)
            {
                return;
            }
        }

        var tile = _pack.Tiles[number];

        if (!half && left >= 0 && top >= 0 && left + 8 <= _width && top + 8 <= 240)
        {
            DrawWhole(tile, cell, left, top, content);
            return;
        }

        for (var y = Math.Max(0, -top); y < 8 && top + y < 240; y++)
        {
            var row = (cell.FlipY ? 7 - y : y) * 8;
            var at = ((top + y) * _width) + left;

            for (var x = Math.Max(0, -left); x < 8 && left + x < _width; x++)
            {
                var color = tile[row + (cell.FlipX ? 7 - x : x)];

                if (color == 0)
                {
                    continue;
                }

                var rgb = _colors[cell.Color + color];

                // Indoors the scenery is dimmed, except where light falls on it.
                if (half)
                {
                    var under = (_content[at + x] & Light) != 0 ? _pixels[at + x] : 0;
                    rgb = ((rgb >> 1) & 0x7F7F7F) + ((under >> 1) & 0x7F7F7F) | (255 << 24);
                }

                _pixels[at + x] = rgb;
                _content[at + x] = content;
            }
        }
    }

    // The same for most cells, of which nothing is beside the picture
    private void DrawWhole(byte[] tile, StylePack.Cell cell, int left, int top, byte content)
    {
        var (across, down) = (cell.FlipX ? 7 : 0, cell.FlipY ? 7 : 0);
        var colors = _colors.AsSpan(cell.Color);

        for (var y = 0; y < 8; y++)
        {
            var from = tile.AsSpan((y ^ down) * 8, 8);
            var at = ((top + y) * _width) + left;
            var pixels = _pixels.AsSpan(at, 8);
            var contents = _content.AsSpan(at, 8);

            for (var x = 0; x < 8; x++)
            {
                var color = from[x ^ across];

                if (color != 0)
                {
                    pixels[x] = colors[color];
                    contents[x] = content;
                }
            }
        }
    }

    private static readonly int[] Order = CreateOrder();

    private static int[] CreateOrder()
    {
        var order = new int[64];

        for (var i = 0; i < 64; i++)
        {
            order[i] = 63 - i;
        }

        return order;
    }

    private readonly Dictionary<(int, int, int), int> _places = new();

    private void DrawSprites()
    {
        var ppu = _console.Ppu;
        var oam = ppu.FrameOam;

        // Extra sprites are at the back.
        DrawExtraSprites(Extra ?? ppu.FrameExtra);
        _lift = 0;

        // The same tile can be the left and the right half of something.
        _places.Clear();

        for (var i = 0; i < 64; i++)
        {
            if (oam[i * 4] < 0xEF)
            {
                _places[(ppu.FrameOamX[i], oam[i * 4], ppu.FrameOamTag[i])] = i;
            }
        }

        var hasPlayer = oam[32] < 0xEF || oam[40] < 0xEF;
        var playerTop = oam[32] < 0xEF ? oam[32] : oam[40] - 16;

        foreach (var i in Order)
        {
            var y = oam[i * 4];
            var x = (int)ppu.FrameOamX[i];
            var tile = oam[(i * 4) + 1];
            var flags = oam[(i * 4) + 2];
            var tag = ppu.FrameOamTag[i];
            _lift = ppu.FrameOamLift[i];

            if (y >= 0xEF || (i is > 8 and < 12))
            {
                continue;
            }

            if (i == 8)
            {
                continue; // the player is drawn below, over what they carry
            }

            // The eyes of the NES players are a sprite of their own.
            if (i == ppu.FrameEyes)
            {
                continue;
            }

            if (hasPlayer && (tile & 1) != 0 && y == playerTop && (x == ppu.FrameOamX[8] || x == ppu.FrameOamX[9]))
            {
                continue;
            }

            if (tile is 0xB8 or 0xBA && y % 16 == 0 && y is >= 0x30 and < 0x90 && (flags & 0xC3) == 1)
            {
                DrawHeart(x, y, tile == 0xB8);
                continue;
            }

            DrawPart(i);
        }

        _lift = 0;

        if (hasPlayer)
        {
            DrawPlayer(-1, ppu.FrameOamTag[8], ppu.FrameOamX[8], playerTop, oam[34]);

            // A door closes in front of the player.
            for (var i = 7; i >= 0 && ppu.FrameDoorCloses; i--)
            {
                if (oam[i * 4] < 0xEF && CpuMemory.IsDoor(ppu.FrameOamTag[i]))
                {
                    _lift = ppu.FrameOamLift[i];
                    DrawPart(i);
                }
            }
        }
    }

    /// <summary>Draws a sprite of the NES game that is the left or right half of something.</summary>
    private void DrawPart(int i)
    {
        var ppu = _console.Ppu;
        var (y, tile, flags) = (ppu.FrameOam[i * 4], ppu.FrameOam[(i * 4) + 1], ppu.FrameOam[(i * 4) + 2]);
        var (x, tag) = ((int)ppu.FrameOamX[i], ppu.FrameOamTag[i]);
        var half = 0;

        while (_places.ContainsKey((x - (8 * (half + 1)), y, tag)))
        {
            half++;
        }

        var place = ((tile & 1) * 0x1000) + ((tile & 0xFE) * 16);
        DrawSprite(ppu.FrameChr(place) >> 4, x, y, flags, tag, half & 1);
    }

    private void DrawExtraSprites(List<ExtraSprite> sprites)
    {
        for (var i = 0; i < sprites.Count; i++)
        {
            var sprite = sprites[i];
            _lift = sprite.Lift;

            if (sprite.Note != null || (DrawOwn != null && DrawOwn(this, sprite)))
            {
                continue;
            }

            if (sprite.Move != 0)
            {
                DrawMove(sprite);
                continue;
            }

            // Players from another computer come without a tag.
            if (OnlinePose.Starts(sprite))
            {
                var first = i;

                if (OnlinePose.Find(sprites, first, out var tag, out var left, out var top, out i))
                {
                    DrawPlayer(1000 + first, tag, left, top, sprite.Flags);
                }

                continue;
            }

            if ((sprite.Tag & 0x8000) != 0)
            {
                // Four sprites for the body and maybe one for the eyes
                if (sprite.Part == 0)
                {
                    DrawPlayer(i, sprite.Tag, sprite.X, sprite.Y, sprite.Flags);
                }

                continue;
            }

            if (sprite.Tile is 0xB8 or 0xBA && sprite.Colors != null)
            {
                DrawHeart(sprite.X, sprite.Y, sprite.Tile == 0xB8);
                continue;
            }

            var place = ((sprite.Tile & 1) * 0x1000) + ((sprite.Tile & 0xFE) * 16);
            var chr = sprite.Bank < 0 ? _console.Ppu.FrameChr(place) : (sprite.Bank * 1024) + (place & 0x3FF);
            DrawSprite(chr >> 4, sprite.X, sprite.Y, sprite.Flags, sprite.Tag, sprite.Part & 1);
        }
    }

    private void DrawHeart(int x, int y, bool full)
    {
        for (var i = 0; i < 4; i++)
        {
            DrawTile(_pack.Hearts[(full ? 0 : 4) + i], x - 8 + ((i & 1) * 8), y - 8 + ((i >> 1) * 8), false, false, _firstHeartColor + (full ? 0 : 16), _colors, false, false);
        }
    }

    private void DrawSprite(int chr, int x, int y, byte flags, ushort tag, int half)
    {
        _grey = (tag & 0xC000) == CpuMemory.GreyTag;
        DrawObject(chr, x, y, flags, tag, half);
        _grey = false;
    }

    private bool _grey; // for enemies that somebody else sent

    /// <summary>A color as bright as this one, without the color.</summary>
    private static int Grey(int rgb)
    {
        var (a, b, c) = (rgb & 0xFF, (rgb >> 8) & 0xFF, (rgb >> 16) & 0xFF);
        var light = Math.Min(255, ((a + (b * 2) + c) / 4) + 16);
        return (rgb & ~0xFFFFFF) | light | (light << 8) | (light << 16);
    }

    private void DrawObject(int chr, int x, int y, byte flags, ushort tag, int half)
    {
        var look = _pack.Find(chr, tag & 0xFF, (tag >> 8) & 0x3F, flags & 3, flags >> 6, half, out var turn);
        var behind = (flags & 0x20) != 0;

        if (look == null)
        {
            if (Report != null && _reported.Add((chr, tag & 0xFF, flags & 0xC3)))
            {
                Report($"No {(Style == 1 ? "All-Stars" : "Advance")} art: tile {chr << 4:X} object {tag & 0xFF:X} state {tag >> 8} flags {flags:X} in {_console.CpuMemory.Read(CurrentLevel)},{_console.CpuMemory.Read(CurrentArea)}");
            }

            DrawNesSprite(chr << 4, x, y, flags);
            return;
        }

        var (top, bottom) = look.At(_time);

        if ((turn & 2) != 0)
        {
            (top, bottom) = (bottom, top);
        }

        DrawSpriteCell(top, x, y, turn, behind);
        DrawSpriteCell(bottom, x, y + 8, turn, behind);

        // The hole behind a hawkmouth is in the wall, which covers it.
        behind |= (tag & 0xFF) is 0x42 or 0x43;

        foreach (var (acrossMore, downMore, cell) in look.More)
        {
            DrawSpriteCell(cell, x + ((turn & 1) != 0 ? -acrossMore : acrossMore), y + ((turn & 2) != 0 ? 8 - downMore : downMore), turn, behind);
        }
    }

    private void DrawSpriteCell(StylePack.Cell cell, int x, int y, int turn, bool behind)
    {
        if (!cell.IsEmpty)
        {
            DrawTile(cell.Tile, x, y, cell.FlipX ^ ((turn & 1) != 0), cell.FlipY ^ ((turn & 2) != 0), cell.Color, _colors, behind, false);
        }
    }

    /// <summary>For testing: is told about each sprite the pack has no art for.</summary>
    public Action<string> Report { get; set; }

    private readonly HashSet<(int, int, int)> _reported = new();

    /// <summary>Something the remake has no picture for: as on the NES.</summary>
    private void DrawNesSprite(int chr, int left, int top, byte flags)
    {
        for (var y = 0; y < 16; y++)
        {
            var row = (flags & 0x80) != 0 ? 15 - y : y;
            var lo = _console.Cartridge.ReadChr(chr + (row & 7) + ((row & 8) * 2));
            var hi = _console.Cartridge.ReadChr(chr + 8 + (row & 7) + ((row & 8) * 2));

            for (var x = 0; x < 8; x++)
            {
                var bit = (flags & 0x40) != 0 ? x : 7 - x;
                var color = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);

                if (color != 0)
                {
                    Put(_nesLeft + left + x, top + 1 + y, NesColors[_console.Ppu.FramePalette[0x10 | ((flags & 3) * 4) | color] & 0x3F], (flags & 0x20) != 0);
                }
            }
        }
    }

    /// <summary>The NES palette, in the format of <see cref="Pixels"/>.</summary>
    public int[] NesColors { get; set; } = new int[64];

    /// <summary>Draws a player: who, how big and in which pose is in the tag.</summary>
    private void DrawPlayer(int key, ushort tag, int x, int y, byte flags)
    {
        var pose = tag & 0x0F;
        var holding = (tag & 0x10) != 0;
        var small = (tag & 0x20) != 0;
        var character = (tag >> 6) & 3;

        if (pose >= StylePack.Poses - 1)
        {
            return;
        }

        // Between two steps the remake shows one more picture for a moment.
        var shown = pose;
        var last = _steps.GetValueOrDefault(key, (pose, 0));

        if (last.Item1 != pose)
        {
            last = (pose, last.Item1 + pose == 2 && last.Item1 is 0 or 2 && pose is 0 or 2 ? _frame + 2 : 0);
        }

        _steps[key] = last;

        if (_frame < last.Item2)
        {
            shown = StylePack.Poses - 1;
        }

        var ducking = pose == 4;

        if (Skins.Of(character) >= 0)
        {
            var high = y - (small && !ducking ? 8 : 0);
            DrawSkin(Skins.Pose(Style, character, small, shown, holding), x - ((Skins.Size - 16) / 2), high, 0, flags, false);
            return;
        }

        var tiles = _pack.Player(character, small, holding, shown);
        var facesRight = (flags & 0x40) != 0 && pose is not 7;
        var behind = (flags & 0x20) != 0;
        var top = y - (small && !ducking ? 8 : 0);
        var colors = ColorsOf(character, flags);

        if (ducking)
        {
            facesRight = (flags & 0x40) != 0;
        }

        for (var i = ducking ? 4 : 0; i < 8; i++)
        {
            var column = (i & 1) ^ (facesRight ? 1 : 0);
            DrawTile(tiles[i], x + (column * 8), top + ((i >> 1) * 8), facesRight, false, -1, colors, behind, false);
        }
    }

    /// <summary>Draws a player in one of the added moves.</summary>
    private void DrawMove(in ExtraSprite sprite)
    {
        var character = (sprite.Tag >> 6) & 3;

        if (Skins.Of(character) >= 0)
        {
            DrawSkin(Skins.Move(Style, character, (sprite.Tag & 0x20) != 0, sprite.Move), sprite.X, sprite.Y, sprite.Cut, sprite.Flags, sprite.Faint);
            return;
        }

        var art = MoveArt.Pixels(Style, character, (sprite.Tag & 0x20) != 0, sprite.Move, _pack.PlayerColors[character]);
        var colors = ColorsOf(character, sprite.Flags);

        for (var y = sprite.Cut; y < MoveArt.Size; y++)
        {
            for (var x = 0; x < MoveArt.Size; x++)
            {
                var ink = art[(y * MoveArt.Size) + ((sprite.Flags & 0x40) == 0 ? MoveArt.Size - 1 - x : x)];

                if (ink != 0 && !(sprite.Faint && ((x + y) & 1) != 0))
                {
                    Put(_nesLeft + sprite.X + x, sprite.Y + 1 + y - sprite.Cut, colors[ink - 1], (sprite.Flags & 0x20) != 0);
                }
            }
        }
    }

    /// <summary>Draws a character with another look, whose picture has its own colors.</summary>
    private void DrawSkin(int[] art, int left, int top, int cut, byte flags, bool faint)
    {
        for (var y = cut; y < Skins.Size; y++)
        {
            for (var x = 0; x < Skins.Size; x++)
            {
                var rgb = art[(y * Skins.Size) + ((flags & 0x40) == 0 ? Skins.Size - 1 - x : x)];

                if (rgb != 0 && !(faint && ((x + y) & 1) != 0))
                {
                    Put(_nesLeft + left + x, top + 1 + y - cut, Skins.Star(rgb, flags & 3), (flags & 0x20) != 0);
                }
            }
        }
    }

    /// <summary>The colors of a player from the first on, which change with a star.</summary>
    private ReadOnlySpan<int> ColorsOf(int character, byte flags)
    {
        return (flags & 3) == 0 ? _pack.PlayerColors[character]
            : _colors.AsSpan((Style == Styles.Advance ? 0x100 + ((flags & 3) * 0x10) : 0x80 + ((flags & 3) * 0x20)) + 1, 15);
    }

    /// <summary>
    /// Draws an 8x8 tile of the pack, from the corner of the NES screen. Like
    /// all NES sprites it appears one line below its place.
    /// </summary>
    public void DrawTile(int number, int left, int top, bool flipX, bool flipY, int firstColor, ReadOnlySpan<int> colors, bool behind, bool overAll)
    {
        if (number == StylePack.Empty)
        {
            return;
        }

        var tile = _pack.Tiles[number];

        for (var y = 0; y < 8; y++)
        {
            var row = (flipY ? 7 - y : y) * 8;

            for (var x = 0; x < 8; x++)
            {
                var color = tile[row + (flipX ? 7 - x : x)];

                if (color != 0)
                {
                    Put(_nesLeft + left + x, top + 1 + y, colors[firstColor + color], behind, overAll);
                }
            }
        }
    }

    private void Put(int x, int y, int rgb, bool behind, bool overAll = false)
    {
        y += Down + _lift;

        if (x < 0 || y < 0 || x >= _width || y >= 240)
        {
            return;
        }

        var at = (y * _width) + x;

        if (overAll || ((_content[at] & InFront) == 0 && (!behind || (_content[at] & Level) == 0)))
        {
            _pixels[at] = _grey ? Grey(rgb) : rgb;

            if (!overAll)
            {
                _content[at] |= Sprite;
            }
        }
    }
}
