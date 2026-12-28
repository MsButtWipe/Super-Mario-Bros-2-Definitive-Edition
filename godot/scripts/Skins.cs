using Godot;
using System;
using System.Collections.Generic;
using Nescafe;

namespace Smb2Godot;

/// <summary>
/// Other looks for characters: the blue Toad, and Toadette in the place of the
/// Princess, drawn by GlacialSiren484. They only change what is seen here. Each
/// style has one sheet: a row for each of the two, first big and then small. In
/// it are the game's 12 poses, the same with something held, the added moves, and
/// from the front for the character select: chosen and not.
/// </summary>
public static class Skins
{
    private const int Princess = 1, Toad = 2;
    private const int Poses = 12, MovesFrom = Poses * 2, LitColumn = MovesFrom + MoveArt.Count, Columns = LitColumn + 2;
    public const int Size = MoveArt.Size;
    private const int Ducking = 4;

    private static readonly string[] Sheets = { "classic", "allstars", "advance" };

    // The colors of the NES for the first three inks, which the sheet for it has as red, green and blue. White is the fourth.
    private static readonly byte[][] NesColors = { new byte[] { 0x01, 0x30, 0x27 }, new byte[] { 0x15, 0x25, 0x36 } };
    private static readonly Color[] Inks = { Colors.Red, Colors.Lime, Colors.Blue, Colors.White };

    private static readonly Image[] Images = new Image[3];
    private static readonly Dictionary<(int, int), int[]> Cut = new();
    private static readonly Dictionary<int, byte[]> CutInks = new();

    public static bool BlueToad { get; set; }
    public static bool Toadette { get; set; }

    /// <summary>
    /// Whether a level is being played in the look of the NES, where they replace
    /// its sprites. Outside of levels the player's sprites are something else.
    /// </summary>
    public static bool InNesLevel { get; set; }

    /// <summary>Whose rows of the sheet a character has, or -1 for the game's own look.</summary>
    public static int Of(int character) => character == Toad && BlueToad ? 0 : character == Princess && Toadette ? 1 : -1;

    /// <summary>The name of a character, as the game counts them.</summary>
    public static string Name(int character) => character switch { 0 => "MARIO", 1 => Toadette ? "TOADETTE" : "PRINCESS", 2 => "TOAD", _ => "LUIGI" };

    private static Color At(int style, int place, int i)
    {
        var sheet = Images[style] ??= GD.Load<Texture2D>($"res://skins/{Sheets[style]}.png").GetImage();
        return sheet.GetPixel((place % Columns * Size) + (i % Size), (place / Columns * Size) + (i / Size));
    }

    private static int Place(int character, bool small, int column) => (((Of(character) * 2) + (small ? 1 : 0)) * Columns) + column;

    private static int PoseColumn(int pose, bool holding) => pose + (holding ? Poses : 0);

    /// <summary>The colors of a picture in the style of a remake, as in its renderer, or 0 where it is see-through.</summary>
    private static int[] Pixels(int style, int place)
    {
        if (!Cut.TryGetValue((style, place), out var pixels))
        {
            pixels = new int[Size * Size];

            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = ToRgb(At(style, place, i));
            }

            Cut[(style, place)] = pixels;
        }

        return pixels;
    }

    /// <summary>The same for the renderer of a style, for a pose of the game.</summary>
    public static int[] Pose(int style, int character, bool small, int pose, bool holding) => Pixels(style, Place(character, small, PoseColumn(pose, holding)));

    /// <summary>And for one of the added moves.</summary>
    public static int[] Move(int style, int character, bool small, int move) => Pixels(style, Place(character, small, MovesFrom + move - 1));

    // --- Where characters are chosen ------------------------------------------

    /// <summary>Of the figures of the NES and All-Stars, from its corner: how wide they are here, and where the bottom is.</summary>
    public const int FigureWidth = 24, FigureTop = 144, FigureBottom = 176;

    // Not chosen, in the inks of the Classic sheet
    private static readonly byte[] NesUnlit = { 0x02, 0x12, 0x22, 0x32 };

    /// <summary>Where the left of a figure is.</summary>
    public static int FigureLeft(int character) => character == Toad ? 132 : 164;

    public static readonly int[] Figures = { Princess, Toad };

    public static int[] Figure(int style, int character, bool lit) => Pixels(style, Place(character, false, LitColumn + (lit ? 0 : 1)));

    /// <summary>The same in the colors of the NES, or -1 where it is see-through.</summary>
    public static int NesFigure(int character, bool lit, int i)
    {
        var ink = ArtInks(Place(character, false, LitColumn))[i];
        return ink == 0 ? -1 : !lit ? NesUnlit[ink - 1] : ink > 3 ? 0x30 : NesColors[Of(character)][ink - 1];
    }

    public const int StageSize = 48;
    private static readonly int[][] OnStage = new int[2][];

    /// <summary>The bigger pictures for the stage of Advance.</summary>
    public static int[] Stage(int character)
    {
        var place = Of(character);

        if (OnStage[place] == null)
        {
            var sheet = GD.Load<Texture2D>("res://skins/stage.png").GetImage();
            var pixels = OnStage[place] = new int[StageSize * StageSize];

            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = ToRgb(sheet.GetPixel((place * StageSize) + (i % StageSize), i / StageSize));
            }
        }

        return OnStage[place];
    }

    private static int ToRgb(Color color) => color.A < 0.5f ? 0 : color.R8 | (color.G8 << 8) | (color.B8 << 16) | (255 << 24);

    /// <summary>The colors with a star, which go around.</summary>
    public static int Star(int rgb, int turn)
    {
        var (r, g, b) = (rgb & 255, (rgb >> 8) & 255, (rgb >> 16) & 255);
        (r, g, b) = turn switch { 1 => (g, b, r), 2 => (b, r, g), 3 => (g, r, b), _ => (r, g, b) };
        return r | (g << 8) | (b << 16) | (255 << 24);
    }

    private static byte[] ArtInks(int place)
    {
        if (!CutInks.TryGetValue(place, out var pixels))
        {
            pixels = new byte[Size * Size];

            for (var i = 0; i < pixels.Length; i++)
            {
                var color = At(Styles.Classic, place, i);

                for (var ink = 0; color.A > 0.5f && ink < Inks.Length; ink++)
                {
                    pixels[i] = color.IsEqualApprox(Inks[ink]) ? (byte)(ink + 1) : pixels[i];
                }
            }

            CutInks[place] = pixels;
        }

        return pixels;
    }

    /// <summary>One picture from the side, for the menus.</summary>
    public static Image Picture(int style, int character, Func<int, Color> nesColor)
    {
        var place = Place(character, false, MovesFrom + MoveArt.Side - 1);
        var picture = Image.CreateEmpty(Size, Size, false, Image.Format.Rgba8);

        for (var i = 0; i < Size * Size; i++)
        {
            var color = At(style, place, i);

            if (color.A > 0.5f && style == Styles.Classic)
            {
                var ink = ArtInks(place)[i];
                color = nesColor(ink > 3 ? 0x30 : NesColors[Of(character)][ink - 1]);
            }

            picture.SetPixel(i % Size, i / Size, color);
        }

        return picture;
    }

    // --- In the place of the game's sprites -----------------------------------

    // In a tag: see CpuMemory.PlayerTag
    private const int Tagged = 0x8000, Held = 0x10, Small = 0x20;

    private static ExtraSprite Sprite(int character, bool small, int column, int x, int top, byte flags)
    {
        return new ExtraSprite
        {
            X = x - ((Size - 16) / 2),
            Y = (byte)Math.Clamp(top, 0, 255),
            Cut = Math.Clamp(-top, 0, Size),
            Flags = (byte)(flags & ~0x1C),
            Bank = -1,
            Colors = (flags & 3) == 0 ? NesColors[Of(character)] : null,
            Art = ArtInks(Place(character, small, column)),
            Tag = (ushort)(Tagged | (small ? Small : 0) | (character << 6)),
        };
    }

    /// <summary>What to show for the player's own four sprites, if their character has another look.</summary>
    public static ExtraSprite? Player(ushort tag, int x, int top, byte flags)
    {
        var (pose, small, character) = (tag & 0x0F, (tag & Small) != 0, (tag >> 6) & 3);

        if (!InNesLevel || (tag & Tagged) == 0 || pose >= Poses - 1 || Of(character) < 0)
        {
            return null;
        }

        var column = PoseColumn(pose, (tag & Held) != 0);
        return Sprite(character, small, column, x, top - (small && pose != Ducking ? 8 : 0), flags);
    }

    /// <summary>The same for everybody else, and for the added moves.</summary>
    public static void Dress(List<ExtraSprite> sprites)
    {
        if (!InNesLevel || !(BlueToad || Toadette))
        {
            return;
        }

        for (var i = 0; i < sprites.Count; i++)
        {
            var sprite = sprites[i];

            if (sprite.Note != null)
            {
                continue;
            }

            if ((sprite.Tag & Tagged) != 0)
            {
                var (character, small) = ((sprite.Tag >> 6) & 3, (sprite.Tag & Small) != 0);

                if (Of(character) < 0)
                {
                    continue;
                }

                if (sprite.Move != 0)
                {
                    sprite.Art = ArtInks(Place(character, small, MovesFrom + sprite.Move - 1));
                    sprite.Colors = (sprite.Flags & 3) == 0 ? NesColors[Of(character)] : null;
                    sprites[i] = sprite;
                }
                else if (sprite.Part == 0 && Player(sprite.Tag, sprite.X, sprite.Y, sprite.Flags) is { } dressed)
                {
                    sprites[i] = dressed with { Lift = sprite.Lift, Faint = sprite.Faint };
                }
                else
                {
                    sprites.RemoveAt(i--); // the rest of the body, or the eyes
                }
            }
            else if (sprite.Tag == 0 && OnlinePose.Starts(sprite) && OnlinePose.Find(sprites, i, out var tag, out var left, out var top, out var last)
                && Player(tag, left, top, sprite.Flags) is { } dressed)
            {
                sprites[i] = dressed with { Lift = sprite.Lift, Faint = sprite.Faint };
                sprites.RemoveRange(i + 1, last - i);
            }
        }
    }
}
