using Godot;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// 8x8 bitmap font decoded from the SMB2 CHR ROM. The game's font lives in
/// background CHR bank $2F: digits at tiles $D0-$D9, A-Z at $DA-$F3 and
/// punctuation at $F4+.
/// </summary>
public sealed class NesFont
{
    private const int ChrBank = 0x2F;
    private const int FirstTile = 0xC0;

    // Characters the game's font does not have, one byte per row.
    private static readonly (char Character, byte[] Rows)[] ExtraGlyphs =
    {
        ('<', new byte[] { 0x0C, 0x18, 0x30, 0x60, 0x30, 0x18, 0x0C }),
        ('>', new byte[] { 0x60, 0x30, 0x18, 0x0C, 0x18, 0x30, 0x60 }),
        (':', new byte[] { 0x00, 0x18, 0x18, 0x00, 0x18, 0x18, 0x00 }),
        ('/', new byte[] { 0x02, 0x06, 0x0C, 0x18, 0x30, 0x60, 0x40 }),
        ('+', new byte[] { 0x00, 0x18, 0x18, 0x7E, 0x18, 0x18, 0x00 }),
        ('=', new byte[] { 0x00, 0x00, 0x7E, 0x00, 0x7E, 0x00, 0x00 }),
        ('%', new byte[] { 0x62, 0x66, 0x0C, 0x18, 0x30, 0x66, 0x46 }),
        ('!', new byte[] { 0x18, 0x18, 0x18, 0x18, 0x00, 0x18, 0x18 }),
        ('(', new byte[] { 0x0C, 0x18, 0x30, 0x30, 0x30, 0x18, 0x0C }),
        (')', new byte[] { 0x30, 0x18, 0x0C, 0x0C, 0x0C, 0x18, 0x30 }),
        ('[', new byte[] { 0x3C, 0x30, 0x30, 0x30, 0x30, 0x30, 0x3C }),
        (']', new byte[] { 0x3C, 0x0C, 0x0C, 0x0C, 0x0C, 0x0C, 0x3C }),
        ('_', new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x7E }),
        ('\'', new byte[] { 0x18, 0x18, 0x30, 0x00, 0x00, 0x00, 0x00 }),
        ('&', new byte[] { 0x38, 0x6C, 0x38, 0x76, 0x6C, 0x6C, 0x3A }),
        ('a', new byte[] { 0x00, 0x00, 0x3C, 0x06, 0x3E, 0x66, 0x3E }),
        ('b', new byte[] { 0x60, 0x60, 0x7C, 0x76, 0x66, 0x66, 0x7C }),
        ('c', new byte[] { 0x00, 0x00, 0x3C, 0x60, 0x60, 0x66, 0x3C }),
        ('d', new byte[] { 0x06, 0x06, 0x3E, 0x6E, 0x66, 0x66, 0x3E }),
        ('e', new byte[] { 0x00, 0x00, 0x3C, 0x66, 0x7E, 0x60, 0x3C }),
        ('f', new byte[] { 0x1C, 0x36, 0x30, 0x78, 0x30, 0x30, 0x30 }),
        ('g', new byte[] { 0x00, 0x3E, 0x66, 0x66, 0x3E, 0x06, 0x3C }),
        ('h', new byte[] { 0x60, 0x60, 0x7C, 0x76, 0x66, 0x66, 0x66 }),
        ('i', new byte[] { 0x18, 0x00, 0x38, 0x18, 0x18, 0x18, 0x3C }),
        ('j', new byte[] { 0x0C, 0x00, 0x1C, 0x0C, 0x0C, 0x6C, 0x38 }),
        ('k', new byte[] { 0x60, 0x60, 0x6C, 0x78, 0x70, 0x78, 0x6C }),
        ('l', new byte[] { 0x38, 0x18, 0x18, 0x18, 0x18, 0x18, 0x3C }),
        ('m', new byte[] { 0x00, 0x00, 0x68, 0x54, 0x54, 0x44, 0x44 }),
        ('n', new byte[] { 0x00, 0x00, 0x7C, 0x76, 0x66, 0x66, 0x66 }),
        ('o', new byte[] { 0x00, 0x00, 0x3C, 0x66, 0x66, 0x66, 0x3C }),
        ('p', new byte[] { 0x00, 0x00, 0x7C, 0x66, 0x7C, 0x60, 0x60 }),
        ('q', new byte[] { 0x00, 0x00, 0x3E, 0x6E, 0x3E, 0x06, 0x06 }),
        ('r', new byte[] { 0x00, 0x00, 0x7C, 0x76, 0x60, 0x60, 0x60 }),
        ('s', new byte[] { 0x00, 0x00, 0x3C, 0x60, 0x3C, 0x06, 0x7C }),
        ('t', new byte[] { 0x30, 0x30, 0x78, 0x30, 0x30, 0x36, 0x1C }),
        ('u', new byte[] { 0x00, 0x00, 0x66, 0x66, 0x66, 0x6E, 0x3E }),
        ('v', new byte[] { 0x00, 0x00, 0x66, 0x66, 0x66, 0x3C, 0x18 }),
        ('w', new byte[] { 0x00, 0x00, 0x44, 0x44, 0x54, 0x54, 0x28 }),
        ('x', new byte[] { 0x00, 0x00, 0x66, 0x3C, 0x18, 0x3C, 0x66 }),
        ('y', new byte[] { 0x00, 0x00, 0x66, 0x66, 0x3E, 0x06, 0x3C }),
        ('z', new byte[] { 0x00, 0x00, 0x7E, 0x0C, 0x18, 0x30, 0x7E }),
        ('{', new byte[] { 0x0C, 0x18, 0x18, 0x30, 0x18, 0x18, 0x0C }),
        ('|', new byte[] { 0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18 }),
        ('}', new byte[] { 0x30, 0x18, 0x18, 0x0C, 0x18, 0x18, 0x30 }),
        ('~', new byte[] { 0x00, 0x00, 0x00, 0x3E, 0x6C, 0x00, 0x00 }),
        ('#', new byte[] { 0x28, 0x28, 0x7C, 0x28, 0x7C, 0x28, 0x28 }),
        ('$', new byte[] { 0x10, 0x3C, 0x50, 0x38, 0x14, 0x78, 0x10 }),
        ('"', new byte[] { 0x3C, 0x3C, 0x3C, 0x00, 0x00, 0x00, 0x00 }),
        ('*', new byte[] { 0x00, 0x28, 0x10, 0x7C, 0x10, 0x28, 0x00 }),
        (';', new byte[] { 0x00, 0x38, 0x38, 0x00, 0x38, 0x18, 0x30 }),
        ('@', new byte[] { 0x38, 0x44, 0x04, 0x34, 0x54, 0x54, 0x38 }),
        ('\\', new byte[] { 0x00, 0x60, 0x30, 0x18, 0x0C, 0x06, 0x00 }),
        ('^', new byte[] { 0x18, 0x3C, 0x66, 0x00, 0x00, 0x00, 0x00 }),
        ('`', new byte[] { 0x30, 0x18, 0x0C, 0x00, 0x00, 0x00, 0x00 }),
    };

    // Letters for when there is no ROM yet to take them from, one byte per row
    private static readonly (char Character, byte[] Rows)[] OwnGlyphs =
    {
        ('0', new byte[] { 0x38, 0x4C, 0xC6, 0xC6, 0xC6, 0x64, 0x38 }),
        ('1', new byte[] { 0x18, 0x38, 0x18, 0x18, 0x18, 0x18, 0x7E }),
        ('2', new byte[] { 0x7C, 0xC6, 0x0E, 0x3C, 0x78, 0xE0, 0xFE }),
        ('3', new byte[] { 0x7E, 0x0C, 0x18, 0x3C, 0x06, 0xC6, 0x7C }),
        ('4', new byte[] { 0x1C, 0x3C, 0x6C, 0xCC, 0xFE, 0x0C, 0x0C }),
        ('5', new byte[] { 0xFC, 0xC0, 0xFC, 0x06, 0x06, 0xC6, 0x7C }),
        ('6', new byte[] { 0x3C, 0x60, 0xC0, 0xFC, 0xC6, 0xC6, 0x7C }),
        ('7', new byte[] { 0xFE, 0xC6, 0x0C, 0x18, 0x30, 0x30, 0x30 }),
        ('8', new byte[] { 0x7C, 0xC6, 0xC6, 0x7C, 0xC6, 0xC6, 0x7C }),
        ('9', new byte[] { 0x7C, 0xC6, 0xC6, 0x7E, 0x06, 0x0C, 0x78 }),
        ('A', new byte[] { 0x38, 0x6C, 0xC6, 0xC6, 0xFE, 0xC6, 0xC6 }),
        ('B', new byte[] { 0xFC, 0xC6, 0xC6, 0xFC, 0xC6, 0xC6, 0xFC }),
        ('C', new byte[] { 0x3C, 0x66, 0xC0, 0xC0, 0xC0, 0x66, 0x3C }),
        ('D', new byte[] { 0xF8, 0xCC, 0xC6, 0xC6, 0xC6, 0xCC, 0xF8 }),
        ('E', new byte[] { 0xFE, 0xC0, 0xC0, 0xFC, 0xC0, 0xC0, 0xFE }),
        ('F', new byte[] { 0xFE, 0xC0, 0xC0, 0xFC, 0xC0, 0xC0, 0xC0 }),
        ('G', new byte[] { 0x3E, 0x60, 0xC0, 0xCE, 0xC6, 0x66, 0x3E }),
        ('H', new byte[] { 0xC6, 0xC6, 0xC6, 0xFE, 0xC6, 0xC6, 0xC6 }),
        ('I', new byte[] { 0x7E, 0x18, 0x18, 0x18, 0x18, 0x18, 0x7E }),
        ('J', new byte[] { 0x1E, 0x06, 0x06, 0x06, 0xC6, 0xC6, 0x7C }),
        ('K', new byte[] { 0xC6, 0xCC, 0xD8, 0xF0, 0xF8, 0xDC, 0xCE }),
        ('L', new byte[] { 0x60, 0x60, 0x60, 0x60, 0x60, 0x60, 0x7E }),
        ('M', new byte[] { 0xC6, 0xEE, 0xFE, 0xFE, 0xD6, 0xC6, 0xC6 }),
        ('N', new byte[] { 0xC6, 0xE6, 0xF6, 0xFE, 0xDE, 0xCE, 0xC6 }),
        ('O', new byte[] { 0x7C, 0xC6, 0xC6, 0xC6, 0xC6, 0xC6, 0x7C }),
        ('P', new byte[] { 0xFC, 0xC6, 0xC6, 0xC6, 0xFC, 0xC0, 0xC0 }),
        ('Q', new byte[] { 0x7C, 0xC6, 0xC6, 0xC6, 0xDE, 0xCC, 0x7A }),
        ('R', new byte[] { 0xFC, 0xC6, 0xC6, 0xCE, 0xF8, 0xDC, 0xCE }),
        ('S', new byte[] { 0x78, 0xCC, 0xC0, 0x7C, 0x06, 0xC6, 0x7C }),
        ('T', new byte[] { 0x7E, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18 }),
        ('U', new byte[] { 0xC6, 0xC6, 0xC6, 0xC6, 0xC6, 0xC6, 0x7C }),
        ('V', new byte[] { 0xC6, 0xC6, 0xC6, 0xEE, 0x7C, 0x38, 0x10 }),
        ('W', new byte[] { 0xC6, 0xC6, 0xD6, 0xFE, 0xFE, 0xEE, 0xC6 }),
        ('X', new byte[] { 0xC6, 0xEE, 0x7C, 0x38, 0x7C, 0xEE, 0xC6 }),
        ('Y', new byte[] { 0x66, 0x66, 0x66, 0x3C, 0x18, 0x18, 0x18 }),
        ('Z', new byte[] { 0xFE, 0x0E, 0x1C, 0x38, 0x70, 0xE0, 0xFE }),
        ('-', new byte[] { 0x00, 0x00, 0x00, 0x7E, 0x00, 0x00, 0x00 }),
        ('?', new byte[] { 0x7C, 0xC6, 0x0C, 0x18, 0x18, 0x00, 0x18 }),
        ('.', new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x60, 0x60 }),
        (',', new byte[] { 0x00, 0x00, 0x00, 0x00, 0x30, 0x30, 0x60 }),
    };

    private readonly ImageTexture _texture;
    private readonly Rect2[] _glyphs = new Rect2[128];

    // Letters of other languages, which can be higher: on their own picture
    private readonly ImageTexture _letters;
    private readonly Dictionary<char, Rect2> _places = new();

    /// <param name="chr">The pictures of the ROM, or null for letters that don't need one.</param>
    public NesFont(byte[] chr)
    {
        var atlas = Image.CreateEmpty(16 * 8, 8 * 8, false, Image.Format.Rgba8);
        atlas.Fill(new Color(1, 1, 1, 0));

        var column = 0;
        var row = 0;

        AddGlyph(atlas, chr, ' ', 0x00, ref column, ref row, false);

        for (var c = '0'; c <= '9'; c++)
        {
            AddGlyph(atlas, chr, c, (byte)(0xD0 + (c - '0')), ref column, ref row);
        }

        for (var c = 'A'; c <= 'Z'; c++)
        {
            AddGlyph(atlas, chr, c, (byte)(0xDA + (c - 'A')), ref column, ref row);
        }

        AddGlyph(atlas, chr, '-', 0xF4, ref column, ref row);
        AddGlyph(atlas, chr, '?', 0xF5, ref column, ref row);
        AddGlyph(atlas, chr, '.', 0xF6, ref column, ref row);
        AddGlyph(atlas, chr, ',', 0xF7, ref column, ref row);

        foreach (var (c, rows) in ExtraGlyphs)
        {
            var left = column * 8;
            var top = row * 8;
            AddGlyph(atlas, chr, c, 0, ref column, ref row, false);

            for (var y = 0; y < rows.Length; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    if ((rows[y] & (0x80 >> x)) != 0)
                    {
                        atlas.SetPixel(left + x, top + y, Colors.White);
                    }
                }
            }
        }

        _texture = ImageTexture.CreateFromImage(atlas);
        _letters = ImageTexture.CreateFromImage(MakeLetters(atlas));
    }

    private Image MakeLetters(Image atlas)
    {
        const int columns = 16;
        var rows = (NesLetters.All.Length + columns - 1) / columns;
        var picture = Image.CreateEmpty(columns * 8, rows * NesLetters.Rows, false, Image.Format.Rgba8);
        picture.Fill(new Color(1, 1, 1, 0));

        for (var i = 0; i < NesLetters.All.Length; i++)
        {
            var letter = NesLetters.All[i];
            var corner = new Vector2I(i % columns * 8, i / columns * NesLetters.Rows);
            _places[letter[0]] = new Rect2(corner, 8, NesLetters.Rows);

            if (letter[1] != ' ')
            {
                picture.BlitRect(atlas, (Rect2I)_glyphs[letter[1]], corner + new Vector2I(0, NesLetters.Above));
            }

            for (var y = 0; (y * 2) + 2 < letter.Length; y++)
            {
                var bits = Convert.ToByte(letter.Substring(2 + (y * 2), 2), 16);

                for (var x = 0; x < 8; x++)
                {
                    if ((bits & (0x80 >> x)) != 0)
                    {
                        picture.SetPixel(corner.X + x, corner.Y + y, Colors.White);
                    }
                }
            }
        }

        return picture;
    }

    private void AddGlyph(Image atlas, byte[] chr, char c, byte tile, ref int column, ref int row, bool decode = true)
    {
        var cellX = column * 8;
        var cellY = row * 8;

        _glyphs[c] = new Rect2(cellX, cellY, 8, 8);

        if (decode && chr == null)
        {
            var rows = Array.Find(OwnGlyphs, g => g.Character == c).Rows;

            for (var i = 0; i < rows.Length * 8; i++)
            {
                if ((rows[i >> 3] & (0x80 >> (i & 7))) != 0)
                {
                    atlas.SetPixel(cellX + (i & 7), cellY + (i >> 3), Colors.White);
                }
            }
        }
        else if (decode)
        {
            var offset = (ChrBank * 1024) + ((tile - FirstTile) * 16);

            for (var py = 0; py < 8; py++)
            {
                var lo = chr[offset + py];
                var hi = chr[offset + 8 + py];

                for (var px = 0; px < 8; px++)
                {
                    var bit = 7 - px;
                    var colorIndex = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);

                    if (colorIndex == 0)
                    {
                        continue;
                    }

                    atlas.SetPixel(cellX + px, cellY + py, Colors.White);
                }
            }
        }

        column++;

        if (column == 16)
        {
            column = 0;
            row++;
        }
    }

    /// <summary>The same letters for buttons and text fields, 8 pixels high.</summary>
    public FontFile ForControls()
    {
        const int size = 8, above = 7;
        var (signs, letters) = (_texture.GetImage(), _letters.GetImage());
        var all = Image.CreateEmpty(signs.GetWidth(), signs.GetHeight() + letters.GetHeight(), false, Image.Format.Rgba8);
        all.BlitRect(signs, new Rect2I(Vector2I.Zero, signs.GetSize()), Vector2I.Zero);
        all.BlitRect(letters, new Rect2I(Vector2I.Zero, letters.GetSize()), new Vector2I(0, signs.GetHeight()));

        var font = new FontFile { FixedSize = size, Antialiasing = TextServer.FontAntialiasing.None, SubpixelPositioning = TextServer.SubpixelPositioning.Disabled, AllowSystemFallback = false };
        var key = new Vector2I(size, 0);
        font.SetTextureImage(0, key, 0, all);
        font.SetCacheAscent(0, size, above);
        font.SetCacheDescent(0, size, 1);

        for (var c = 0; c < _glyphs.Length; c++)
        {
            if (_glyphs[c].Size.X > 0)
            {
                Add(c, _glyphs[c], above);
            }
        }

        foreach (var (c, place) in _places)
        {
            Add(c, new Rect2(place.Position + new Vector2(0, signs.GetHeight()), place.Size), above + NesLetters.Above);
        }

        return font;

        void Add(int glyph, Rect2 place, int up)
        {
            font.SetGlyphAdvance(0, size, glyph, new Vector2(8, 0));
            font.SetGlyphOffset(0, key, glyph, new Vector2(0, -up));
            font.SetGlyphSize(0, key, glyph, place.Size);
            font.SetGlyphUVRect(0, key, glyph, place);
            font.SetGlyphTextureIdx(0, key, glyph, 0);
        }
    }

    /// <summary>Whether text can have this character (as a capital).</summary>
    public static bool Has(char c)
    {
        return c is ' ' or '-' or '?' or '.' or ',' or (>= '0' and <= '9') or (>= 'A' and <= 'Z') || Array.Exists(ExtraGlyphs, g => g.Character == c);
    }

    /// <summary>As wide as the text is in the chosen language, unless it is drawn exactly as it is.</summary>
    public int TextWidth(string text, int scale = 1, bool exact = false)
    {
        return (exact ? text : Language.T(text.ToUpperInvariant())).Length * 8 * scale;
    }

    /// <summary>Draws a text in the chosen language and in capitals, or exactly as it is.</summary>
    public void Draw(CanvasItem canvas, string text, Vector2 position, Color color, int scale = 1, bool exact = false)
    {
        var x = position.X;

        foreach (var letter in exact ? text : Language.T(text.ToUpperInvariant()))
        {
            if (_places.TryGetValue(letter, out var place))
            {
                canvas.DrawTextureRectRegion(
                    _letters,
                    new Rect2(x, position.Y - (NesLetters.Above * scale), 8 * scale, NesLetters.Rows * scale),
                    place,
                    color);
            }
            else
            {
                var c = letter < 128 ? letter : '?';

                if (c != ' ' && _glyphs[c].Size.X > 0)
                {
                    canvas.DrawTextureRectRegion(
                        _texture,
                        new Rect2(x, position.Y, 8 * scale, 8 * scale),
                        _glyphs[c],
                        color);
                }
            }

            x += 8 * scale;
        }
    }
}
