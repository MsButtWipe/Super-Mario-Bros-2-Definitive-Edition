using Godot;
using System;
using System.Collections.Generic;
using Nescafe;

namespace Smb2Godot;

/// <summary>
/// The pictures of the added moves. Each style has one sheet: a row for every
/// character, first big and then small, and a column for every picture.
/// </summary>
public static class MoveArt
{
    public const int Front = 1, Back = 2, Slide = 3, Kick = 4, Dive = 5, Pound = 6, Side = 7, Count = 7;

    /// <summary>Each picture is this wide and high, with the player's feet at its bottom.</summary>
    public const int Size = 32;

    private static readonly string[] Sheets = { "classic", "allstars", "advance" };
    private static readonly Color[] NesInks = { Colors.Red, Colors.Lime, Colors.Blue, Colors.White };
    private static readonly int[] CharacterBanks = { 0, 2, 3, 1 };
    private static readonly Dictionary<(int, int), byte[]> Cut = new();
    private static readonly Dictionary<int, Image> Images = new();

    /// <summary>The colors of a picture by number, or 0 where it is see-through. In the Classic style, 4 is the white of the eyes.</summary>
    public static byte[] Pixels(int style, int character, bool small, int look, int[] colors = null)
    {
        var place = (((character * 2) + (small ? 1 : 0)) * Count) + look - 1;

        if (Cut.TryGetValue((style, place), out var pixels))
        {
            return pixels;
        }

        if (!Images.TryGetValue(style, out var sheet))
        {
            sheet = Images[style] = GD.Load<Texture2D>($"res://moves/{Sheets[style]}.png").GetImage();
        }

        pixels = new byte[Size * Size];

        for (var i = 0; i < pixels.Length; i++)
        {
            var color = sheet.GetPixel((place % Count * Size) + (i % Size), (place / Count * Size) + (i / Size));
            pixels[i] = color.A < 0.5f ? (byte)0 : (byte)(1 + Nearest(color, colors));
        }

        return Cut[(style, place)] = pixels;
    }

    /// <summary>Which character someone else looks like.</summary>
    public static int CharacterOf(Appearance look) => Math.Max(0, Array.IndexOf(CharacterBanks, look.Graphics & 3));

    /// <summary>One picture on its own. The Classic style needs the character's three colors.</summary>
    public static Image Picture(int style, int character, int look, Color[] colors)
    {
        var sheet = GD.Load<Texture2D>($"res://moves/{Sheets[style]}.png").GetImage();
        sheet.Convert(Image.Format.Rgba8);
        var picture = sheet.GetRegion(new Rect2I((look - 1) * Size, character * 2 * Size, Size, Size));

        for (var i = 0; colors != null && i < Size * Size; i++)
        {
            var color = picture.GetPixel(i % Size, i / Size);

            if (color.A > 0.5f)
            {
                var ink = Nearest(color, null);
                picture.SetPixel(i % Size, i / Size, ink < 3 ? colors[ink] : Colors.White);
            }
        }

        return picture;
    }

    private static int Nearest(Color color, int[] colors)
    {
        var best = 0;
        var least = float.MaxValue;

        for (var i = 0; i < (colors?.Length ?? NesInks.Length); i++)
        {
            // As in the renderers' pictures: red is in the lowest byte.
            var one = colors == null ? NesInks[i] : Color.Color8((byte)colors[i], (byte)(colors[i] >> 8), (byte)(colors[i] >> 16));
            var far = ((one.R - color.R) * (one.R - color.R)) + ((one.G - color.G) * (one.G - color.G)) + ((one.B - color.B) * (one.B - color.B));

            if (far < least)
            {
                (best, least) = (i, far);
            }
        }

        return best;
    }

    /// <summary>A sprite for one of the pictures. The place is the corner of where the NES game has a big player.</summary>
    public static ExtraSprite Sprite(int look, int character, bool small, int x, int y, byte flags, byte[] colors)
    {
        return new ExtraSprite
        {
            X = x - ((Size - 16) / 2),
            Y = (byte)Math.Clamp(y - 1, 0, 255),
            Cut = Math.Clamp(1 - y, 0, Size),
            Flags = (byte)(flags & ~0x1C),
            Bank = -1,
            Colors = colors,
            Move = (byte)look,
            Art = Pixels(Styles.Classic, character, small, look),
            Tag = (ushort)(0x8000 | Jump | (small ? 0x20 : 0) | (character << 6)),
        };
    }

    private const int Jump = 6;

    /// <summary>The same for a player from another computer, whose graphics say who it is.</summary>
    public static ExtraSprite Sprite(int look, int graphics, int x, int y, byte flags, byte[] colors)
    {
        return Sprite(look, Array.IndexOf(CharacterBanks, graphics & 3), (graphics & 4) != 0, x, y, flags, colors);
    }
}
