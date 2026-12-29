using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// "Definitive Edition" below the logo, in letters like those of the logo:
/// white as on the NES, blue as in All-Stars, or colorful as in Advance.
/// </summary>
public static class SubTitle
{
    public const int Width = 172, Height = 20;

    private const string Text = "DEFINITIVE EDITION";
    private const int LetterHeight = 10, LettersTop = 5, Gap = 2, WordGap = 8;

    public enum Look { White, Blue, Colorful }

    private static readonly Dictionary<char, string[]> Letters = new()
    {
        ['D'] = new[] { "XXXXXXX.", "XXXXXXXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXXXXXXX", "XXXXXXX." },
        ['E'] = new[] { "XXXXXXXX", "XXXXXXXX", "XXX.....", "XXX.....", "XXXXXXX.", "XXXXXXX.", "XXX.....", "XXX.....", "XXXXXXXX", "XXXXXXXX" },
        ['F'] = new[] { "XXXXXXXX", "XXXXXXXX", "XXX.....", "XXX.....", "XXXXXXX.", "XXXXXXX.", "XXX.....", "XXX.....", "XXX.....", "XXX....." },
        ['I'] = new[] { "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX" },
        ['N'] = new[] { "XXXXXXX.", "XXXXXXXX", "XXXXXXXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX" },
        ['O'] = new[] { ".XXXXXX.", "XXXXXXXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXXXXXXX", ".XXXXXX." },
        ['T'] = new[] { "XXXXXXXX", "XXXXXXXX", "XXXXXXXX", "..XXXX..", "..XXXX..", "..XXXX..", "..XXXX..", "..XXXX..", "..XXXX..", "..XXXX.." },
        ['V'] = new[] { "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXXXXXXX", ".XXXXXX.", "..XXXX.." },
    };

    private static readonly Dictionary<(Look, bool), int[]> Made = new();

    private static int Rgb(int rgb) => (rgb >> 16) | (rgb & 0xFF00) | ((rgb & 0xFF) << 16) | (255 << 24);

    // The letters of the logo of Advance: their color, where light falls on them, and where it doesn't. First by NES color number.
    private static readonly (int Middle, int Light, int Dark)[] NesColors = { (0x2C, 0x3C, 0x1C), (0x16, 0x26, 0x06), (0x27, 0x37, 0x17), (0x35, 0x30, 0x25), (0x21, 0x31, 0x11) };
    private static readonly (int Middle, int Light, int Dark)[] ManyColors = { (0x58B8A0, 0x98E0C8, 0x309080), (0xE85060, 0xF898A0, 0xB82840), (0xF8D820, 0xF8F088, 0xE0A000), (0xD8A0D8, 0xF0D0F0, 0xA868B0), (0x78B0F0, 0xB8D8F8, 0x4078C8) };

    /// <summary>All of it: colors, NES colors by number, or -1 where nothing is.</summary>
    private static int[] Make(Look look, bool nes)
    {
        // Which letter is where, or -1
        var letters = new int[Width * Height];
        Array.Fill(letters, -1);
        var wide = Text.Sum(c => c == ' ' ? WordGap - Gap : Letters[c][0].Length + Gap) - Gap;
        var (left, count) = ((Width - wide) / 2, 0);

        foreach (var c in Text)
        {
            if (c == ' ')
            {
                left += WordGap - Gap;
                continue;
            }

            var letter = Letters[c];

            for (var i = 0; i < letter.Length * letter[0].Length; i++)
            {
                var (x, y) = (i % letter[0].Length, i / letter[0].Length);

                if (letter[y][x] == 'X')
                {
                    letters[((y + LettersTop) * Width) + left + x] = count;
                }
            }

            count++;
            left += letter[0].Length + Gap;
        }

        int At(int x, int y) => x < 0 || x >= Width || y < 0 || y >= Height ? -1 : letters[(y * Width) + x];

        // Whether a letter is this near, with round corners
        bool Near(int x, int y, int far)
        {
            for (var down = -far; down <= far; down++)
            {
                for (var across = -far; across <= far; across++)
                {
                    if (Math.Abs(down) + Math.Abs(across) < far * 2 && At(x + across, y + down) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        var all = new int[Width * Height];
        var black = nes ? 0x0F : Rgb(0);
        var white = nes ? 0x30 : Rgb(0xF8F8F8);

        for (var i = 0; i < all.Length; i++)
        {
            var (x, y) = (i % Width, i / Width);
            var letter = letters[i];
            var low = y >= LettersTop + (LetterHeight * 2 / 3);

            all[i] = look switch
            {
                Look.White => letter >= 0 ? white : At(x, y - 1) >= 0 ? black : -1,
                Look.Blue => letter >= 0 ? Rgb(low ? 0x004ABD : 0x2173EF)
                    : Near(x, y, 1) ? Rgb(low ? 0x8CCEFF : 0xB5EFFF)
                    : Near(x - 1, y - 2, 1) ? Rgb(0x42634A) : -1,
                _ => letter >= 0 ? Shaded((nes ? NesColors : ManyColors)[letter % NesColors.Length], At(x - 1, y) < 0 || At(x, y - 1) < 0, At(x, y + 1) < 0)
                    : Near(x, y, 1) ? black : Near(x, y, 2) ? white : Near(x, y, 3) ? black : -1,
            };
        }

        return all;

        int Shaded((int Middle, int Light, int Dark) color, bool light, bool dark)
        {
            var shown = dark ? color.Dark : light ? color.Light : color.Middle;
            return nes ? shown : Rgb(shown);
        }
    }

    /// <summary>Draws it with its top in the middle at this place. For the NES style, the colors are those of the NES by number.</summary>
    public static void Draw(int middle, int top, int width, int height, Look look, bool nes, Action<int, int> put)
    {
        if (!Made.TryGetValue((look, nes), out var all))
        {
            Made[(look, nes)] = all = Make(look, nes);
        }

        for (var i = 0; i < all.Length; i++)
        {
            var (x, y) = (middle - (Width / 2) + (i % Width), top + (i / Width));

            if (all[i] != -1 && x >= 0 && x < width && y >= 0 && y < height)
            {
                put((y * width) + x, all[i]);
            }
        }
    }
}
