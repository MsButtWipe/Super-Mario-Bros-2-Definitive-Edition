using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// The "Definitive" sign below the logo, a wooden plank as in Super Mario
/// Bros. Definitive Edition, small enough for this title screen.
/// </summary>
public static class SubTitle
{
    public const int Width = 112, Height = 20;

    private const int Wood = 0, Letter = 1, Dark = 2, Edge = 3, Shine = 4;

    private static readonly Dictionary<char, string[]> Letters = new()
    {
        ['D'] = new[] { "XXXXXXX.", "XXXXXXXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXXXXXXX", "XXXXXXX." },
        ['E'] = new[] { "XXXXXXXX", "XXXXXXXX", "XXX.....", "XXX.....", "XXXXXXX.", "XXXXXXX.", "XXX.....", "XXX.....", "XXXXXXXX", "XXXXXXXX" },
        ['F'] = new[] { "XXXXXXXX", "XXXXXXXX", "XXX.....", "XXX.....", "XXXXXXX.", "XXXXXXX.", "XXX.....", "XXX.....", "XXX.....", "XXX....." },
        ['I'] = new[] { "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX", "XXXX" },
        ['N'] = new[] { "XXXXXXX.", "XXXXXXXX", "XXXXXXXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX" },
        ['T'] = new[] { "XXXXXXXX", "XXXXXXXX", "XXXXXXXX", "..XXXX..", "..XXXX..", "..XXXX..", "..XXXX..", "..XXXX..", "..XXXX..", "..XXXX.." },
        ['V'] = new[] { "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXX..XXX", "XXXXXXXX", ".XXXXXX.", "..XXXX.." },
    };

    // The wood, the letters, their shadow, the edge, and the wood while it shines: for the NES by color number
    private static readonly int[] NesInks = { 0x27, 0x17, 0x0F, 0x17, 0x37 };
    private static readonly int[] Inks = { Rgb(255, 173, 74), Rgb(189, 99, 16), Rgb(33, 24, 24), Rgb(140, 66, 8), Rgb(255, 214, 132) };

    private static readonly byte[] Plank = Make();

    private static int Rgb(int r, int g, int b) => r | (g << 8) | (b << 16) | (255 << 24);

    private static byte[] Make()
    {
        var plank = new byte[Width * Height];

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var (across, down) = (Math.Min(x, Width - 1 - x), Math.Min(y, Height - 1 - y));
                plank[(y * Width) + x] = (byte)(across == 0 || down == 0 ? y == Height - 1 || x == Width - 1 ? Dark : Edge : across == 2 && down == 2 ? Dark : Wood);
            }
        }

        const string Text = "DEFINITIVE";
        const int Space = 2;
        var left = (Width - (Text.Sum(c => Letters[c][0].Length + Space) - Space)) / 2;

        foreach (var letter in Text.Select(c => Letters[c]))
        {
            // The shadow first, to the right and below
            foreach (var (shift, ink) in new[] { (1, Dark), (0, Letter) })
            {
                for (var y = 0; y < letter.Length; y++)
                {
                    for (var x = 0; x < letter[y].Length; x++)
                    {
                        if (letter[y][x] == 'X')
                        {
                            plank[((y + 5 + shift) * Width) + left + x + shift] = (byte)ink;
                        }
                    }
                }
            }

            left += letter[0].Length + Space;
        }

        return plank;
    }

    /// <summary>Draws it with its top in the middle at this place. For the NES style, the colors are those of the NES by number.</summary>
    public static void Draw(int middle, int top, int width, int height, bool nes, Action<int, int> put)
    {
        // Light runs over it now and then.
        var light = ((int)(Time.GetTicksMsec() / 8) % 480) - 20;
        var inks = nes ? NesInks : Inks;
        var left = middle - (Width / 2);

        for (var i = 0; i < Plank.Length; i++)
        {
            var (x, y) = (i % Width, i / Width);
            var (toX, toY) = (left + x, top + y);

            if (toX < 0 || toX >= width || toY < 0 || toY >= height)
            {
                continue;
            }

            var shines = Plank[i] == Wood && Math.Abs(x + y - light) < 5;
            put((toY * width) + toX, inks[shines ? Shine : Plank[i]]);
        }
    }
}
