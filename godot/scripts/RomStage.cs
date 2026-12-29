using Godot;
using System;

namespace Smb2Godot;

/// <summary>
/// The stage where characters are chosen, for the screen that asks for the
/// ROM. All of it comes from the All-Stars file, so it can be shown without
/// one. It is wider than in the game, to have room for text.
/// </summary>
public sealed partial class RomStage : Control
{
    public const int Tall = 240;

    /// <summary>How wide the black part between the drapes is.</summary>
    public const int Opening = 264;

    private const int Original = 256, Frame = 16;
    private const int Inner = 47; // of the original screen, where the drapes begin to end

    // The valance hangs from here to here in one arc, which is there twice.
    private const int ArcFrom = 68, ArcTo = 188;

    private const int FigureWide = 24, FigureTall = 32, FigureTop = 144, Feet = 220, ArrowTop = 104;
    private static readonly int[] FigureLefts = { 68, 100, 132, 164 };
    private static readonly int[] Places = { -122, -103, 103, 122 }; // from the middle of the stage

    private readonly StylePack _pack;
    private readonly ImageTexture[,] _figures = new ImageTexture[4, 2]; // grey, and lit
    private readonly ImageTexture _pattern;
    private readonly ImageTexture _arrow, _potion;
    private ImageTexture _curtains;
    private int _wide;
    private double _time;

    /// <summary>Who is in the light: 0 to 3, or 4 for all of them.</summary>
    public int Lit { get; set; }

    /// <summary>What the potion is beside, or nothing.</summary>
    public Control Chosen { get; set; }

    public RomStage(StylePack pack)
    {
        _pack = pack;
        MouseFilter = MouseFilterEnum.Ignore;
        TextureRepeat = TextureRepeatEnum.Enabled;
        _potion = Outlined(GD.Load<Texture2D>("res://icons/potion.png").GetImage());

        // Dark diamonds like those of the frame
        var pattern = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);

        for (var i = 0; i < 256; i++)
        {
            var (x, y) = (i % 16, i / 16);
            var inside = Math.Abs(x - 7.5f) + Math.Abs(y - 7.5f) < 8;
            pattern.SetPixel(x, y, new Color(inside ? "14101f" : "000000"));
        }

        _pattern = ImageTexture.CreateFromImage(pattern);

        for (var character = 0; _pack != null && character < 4; character++)
        {
            for (var lit = 0; lit < 2; lit++)
            {
                _figures[character, lit] = Cut(MakeOriginal(lit == 1 ? character : (character + 1) & 3), character, FigureTop);
            }
        }

        _arrow = _pack == null ? null : Cut(MakeOriginal(0), 0, ArrowTop);
    }

    public override void _Process(double delta)
    {
        _time += delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var wide = Math.Max(Original, (int)Math.Ceiling(Size.X));

        if (_pack != null && wide != _wide)
        {
            _wide = wide;
            _curtains = MakeCurtains(wide);
        }

        var drift = (float)(_time * 4 % 16);
        DrawTextureRectRegion(_pattern, new Rect2(0, 0, wide, Tall), new Rect2(drift, drift, wide, Tall));

        if (_curtains != null)
        {
            DrawTexture(_curtains, Vector2.Zero);
        }

        var middle = MathF.Round(Size.X / 2);

        for (var i = 0; _pack != null && i < 4; i++)
        {
            var lit = Lit == i || Lit == 4;
            var hop = Lit == 4 ? MathF.Round(Math.Abs(MathF.Sin((float)(_time * 7) + i)) * 10) : 0;
            DrawTexture(_figures[i, lit ? 1 : 0], new Vector2(middle + Places[i] - (FigureWide / 2), Feet - FigureTall - hop));

            if (Lit == i)
            {
                var up = MathF.Round(MathF.Sin((float)_time * 5) * 1.5f);
                DrawTexture(_arrow, new Vector2(middle + Places[i] - (FigureWide / 2), Feet - (FigureTall * 2) - 4 + up));
            }
        }

        if (Chosen is { } chosen && IsInstanceValid(chosen) && chosen.IsVisibleInTree())
        {
            var place = chosen.GetGlobalRect();
            var sway = MathF.Round(MathF.Sin((float)_time * 5));
            DrawTexture(_potion, (place.Position - GlobalPosition + new Vector2(-_potion.GetWidth() - 3 + sway, (place.Size.Y - _potion.GetHeight()) / 2)).Round());
        }
    }

    // --- Its pictures ----------------------------------------------------------

    /// <summary>One of the four pictures of the stage, by who is chosen in it, as it is on the original screen.</summary>
    private int[] MakeOriginal(int character)
    {
        var picture = _pack.Pictures[StylePack.SelectPicture + character];
        var pixels = new int[Original * Tall];
        Array.Fill(pixels, picture.Colors[0]);

        for (var i = 0; i < 32 * 30; i++)
        {
            DrawCell(pixels, Original, picture, i % 32, i / 32, i % 32 * 8);
        }

        return pixels;
    }

    private void DrawCell(int[] pixels, int width, StylePack.Picture picture, int column, int row, int left)
    {
        var cell = picture.Cells[(row * 32) + column];

        if (cell.IsEmpty)
        {
            return;
        }

        var tile = _pack.Tiles[cell.Tile];

        for (var i = 0; i < 64; i++)
        {
            var color = tile[(cell.FlipY ? 56 - (i & 56) : i & 56) + (cell.FlipX ? 7 - (i & 7) : i & 7)];
            var x = left + (i & 7);

            if (color != 0 && x >= 0 && x < width)
            {
                pixels[(((row * 8) + (i >> 3)) * width) + x] = picture.Colors[cell.Color + color];
            }
        }
    }

    private static bool IsBlack(int rgb) => (rgb & 0xFFFFFF) == 0;

    /// <summary>The figure of a character, or what is above it.</summary>
    private static ImageTexture Cut(int[] pixels, int character, int top)
    {
        var figure = new int[FigureWide * FigureTall];

        for (var i = 0; i < figure.Length; i++)
        {
            figure[i] = pixels[((top + (i / FigureWide)) * Original) + FigureLefts[character] + (i % FigureWide)];
        }

        Clear(figure, FigureWide, FigureTall, i => i / FigureWide == 0 || i % FigureWide is 0 or FigureWide - 1);
        return ToTexture(figure, FigureWide, FigureTall);
    }

    private ImageTexture MakeCurtains(int width)
    {
        const int added = ArcTo - ArcFrom;

        // The screen with one arc, then the other arc in its middle
        var narrow = Math.Max(Original, width - added);
        var left = (narrow - Original) / 2;
        var original = MakeOriginal(0);
        var single = new int[narrow * Tall];
        Array.Fill(single, 255 << 24);

        for (var y = Frame; y < Tall - Frame; y++)
        {
            for (var x = 0; x < Original; x++)
            {
                var figure = y >= ArrowTop && x >= FigureLefts[0] && x < FigureLefts[3] + FigureWide;
                var frame = x is < Frame + 8 or >= Original - Frame - 8;

                // The frame at its sides goes to the edges of the view.
                var from = frame ? (x < Frame ? Frame + 8 + (x & 7) : x >= Original - Frame ? Original - Frame - 16 + (x & 7) : x) : x;
                single[(y * narrow) + left + x] = figure ? 255 << 24 : original[(y * Original) + from];
            }
        }

        static int Red(int red) => red | (255 << 24);
        new Curtains<int>(Styles.AllStars, new[] { Red(0x42), Red(0x5A), Red(0x7B), Red(0x9C), Red(0xBD) }, Red(0xFF),
            rgb => ((rgb >> 8) & 255) > 90, rgb => ((rgb >> 16) & 255) == 0 && (rgb & 255) > 60).Draw(single, narrow, left);

        var pixels = new int[width * Tall];
        var cut = (narrow + added - width) / 2;

        for (var y = 0; y < Tall; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var from = x + cut;
                pixels[(y * width) + x] = single[(y * narrow) + (from < left + ArcTo ? from : from - added)];
            }
        }

        Clear(pixels, width, Tall, i => i == (Tall / 2 * width) + (width / 2));
        DrawFrame(pixels, width);
        return ToTexture(pixels, width, Tall);
    }

    // The diamonds, which go around the view
    private void DrawFrame(int[] pixels, int width)
    {
        var picture = _pack.Pictures[StylePack.SelectPicture];
        var start = ((width / 2) % 32) - 32;

        for (var row = 0; row < 30; row++)
        {
            if (row is < 2 or >= 28)
            {
                for (var i = 0; start + (i * 8) < width; i++)
                {
                    DrawCell(pixels, width, picture, 5 + ((i + 3) % 4), row, start + (i * 8));
                }

                continue;
            }

            for (var i = 0; i < 2; i++)
            {
                DrawCell(pixels, width, picture, 1 + i, row, i * 8);
                DrawCell(pixels, width, picture, 29 + i, row, width - 16 + (i * 8));
            }
        }
    }

    /// <summary>Makes the black see-through that can be reached from where it starts.</summary>
    private static void Clear(int[] pixels, int width, int height, Func<int, bool> starts)
    {
        var open = new System.Collections.Generic.Stack<int>();

        for (var i = 0; i < pixels.Length; i++)
        {
            if (starts(i))
            {
                open.Push(i);
            }
        }

        while (open.TryPop(out var at))
        {
            if (pixels[at] == 0 || !IsBlack(pixels[at]))
            {
                continue;
            }

            pixels[at] = 0;
            var (x, y) = (at % width, at / width);

            if (x > 0) open.Push(at - 1);
            if (x < width - 1) open.Push(at + 1);
            if (y > 0) open.Push(at - width);
            if (y < height - 1) open.Push(at + width);
        }
    }

    /// <summary>With a light line around it, to be seen on black.</summary>
    private static ImageTexture Outlined(Image picture)
    {
        picture.Convert(Image.Format.Rgba8);
        var all = Image.CreateEmpty(picture.GetWidth() + 2, picture.GetHeight() + 2, false, Image.Format.Rgba8);
        var part = new Rect2I(Vector2I.Zero, picture.GetSize());

        for (var y = 0; y < all.GetHeight(); y++)
        {
            for (var x = 0; x < all.GetWidth(); x++)
            {
                foreach (var side in new[] { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down })
                {
                    var from = new Vector2I(x - 1, y - 1) + side;

                    if (part.HasPoint(from) && picture.GetPixelv(from).A > 0.5f)
                    {
                        all.SetPixel(x, y, Colors.White);
                    }
                }
            }
        }

        all.BlendRect(picture, part, Vector2I.One);
        return ImageTexture.CreateFromImage(all);
    }

    private static ImageTexture ToTexture(int[] pixels, int width, int height)
    {
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        return ImageTexture.CreateFromImage(Image.CreateFromData(width, height, false, Image.Format.Rgba8, bytes));
    }
}
