using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Smb2Godot;

/// <summary>
/// The intro of Super Mario Advance in place of the title screen of the NES
/// game, drawn for each style. What happens in it is as in the original; the
/// picture shows more above and at the sides.
/// </summary>
public sealed class Intro
{
    /// <summary>The logo is at its place from this frame on.</summary>
    public const int Rest = 2282;

    private const int End = 4648, Fade = 16, Height = 240;

    // When the characters are more than shapes in the dark, when the light
    // comes, and from when on the logo comes down instead of going up
    private const int Seen = 669, Light = 1301, LightStep = 16, Falling = 2100;

    private const int CopyrightLeaves = 1446, CopyrightBack = 2280;
    private const int LogoWaits = 1600, LogoOut = 1884;
    private const int MostDark = 10; // of 16

    // The part of the picture that is light at first
    private const int WindowWidth = 160, WindowTop = 88, WindowBottom = 232;

    // Where the pictures of the level begin, in the level
    private const int LevelLeft = -192, WaterLeft = 11 * 16, WaterTop = 14 * 16;

    private const byte Black = 0x0F;
    private const int CloudRoom = 768;

    private const string File = "res://styles/intro.bin";

    // Which cloud, where, and how far above the lowest view
    private static readonly (int Kind, int X, int Y)[] Clouds =
    {
        (0, 330, 40), (1, 432, 88), (2, 362, 120), (1, 150, 60), (0, 40, 96), (2, 250, 20), (0, 560, 100), (1, 640, 36), (2, 500, 64),
        (1, 380, -44), (0, 210, -60), (2, 90, -30), (0, 610, -40), (2, 470, -16), (1, 700, -66),
    };

    /// <summary>What can be heard, by its frame.</summary>
    public enum Sound { None, Jump, Skid, LogoOut, LogoLands, Voice, VoiceEnd, Music }

    private sealed class Art
    {
        public int[] Colors;                    // NES colors, or RGBA
        public readonly int[] Sky = new int[256 * 8];
        public bool SkyMoves;
        public readonly Dictionary<string, Picture> Pictures = new();
        public readonly Picture[] People = new Picture[4 * Poses], Water = new Picture[8], Dust = new Picture[4], Cloud = new Picture[3];
        public Picture Level, Copyright, Clod;
        public Picture[] Logos;
        public ImageTexture[] Small = new ImageTexture[2];
    }

    private sealed class Picture
    {
        public int Width, Height;
        public byte[] Pixels;
        public List<Patch> Patches;
    }

    private readonly record struct Patch(int Place, int X, int Y, byte One, byte Two, byte Three, bool Flip);
    private readonly record struct Person(int X, int Y, int Pose, bool Flip);
    private readonly record struct Puff(int X, int Y, int Kind);
    private readonly record struct Moment(int X, int Y, int Logo, Person[] People, Puff[] Dust);
    private readonly record struct Clod(float X, float SpeedX, float Y, float SpeedY, float Gravity);

    private const int Poses = 11;

    private readonly Art[] _art = new Art[3];
    private readonly Moment[] _moments;
    private readonly Clod[] _clods;
    private Nescafe.Cartridge _cartridge; // whose tiles are in the pictures
    private int[] _picture = Array.Empty<int>();
    private int _width, _time;

    private Intro(BinaryReader reader)
    {
        for (var style = 0; style < 3; style++)
        {
            _art[style] = ReadArt(reader, style == Styles.Classic);
        }

        _moments = new Moment[reader.ReadUInt16()];

        for (var i = 0; i < _moments.Length; i++)
        {
            var (x, y, logo) = (reader.ReadInt16(), reader.ReadInt16(), reader.ReadByte());
            var people = new Person[4];

            for (var j = 0; j < 4; j++)
            {
                people[j] = new Person(reader.ReadInt16(), reader.ReadInt16(), reader.ReadByte(), reader.ReadByte() != 0);
            }

            var dust = new Puff[reader.ReadByte()];

            for (var j = 0; j < dust.Length; j++)
            {
                dust[j] = new Puff(reader.ReadInt16(), reader.ReadInt16(), reader.ReadByte());
            }

            _moments[i] = new Moment(x, y, logo, people, dust);
        }

        _clods = new Clod[reader.ReadByte()];

        for (var i = 0; i < _clods.Length; i++)
        {
            _clods[i] = new Clod(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }
    }

    /// <summary>The intro, or null if its file is missing.</summary>
    public static Intro Open()
    {
        if (!Godot.FileAccess.FileExists(File))
        {
            GD.PushWarning("Missing: " + File);
            return null;
        }

        using var reader = new BinaryReader(new ZLibStream(new MemoryStream(Godot.FileAccess.GetFileAsBytes(File)), CompressionMode.Decompress));
        return new Intro(reader);
    }

    private static Art ReadArt(BinaryReader reader, bool nes)
    {
        int Read() => reader.ReadUInt16() is var color && nes ? color : StylePack.ToRgb(color);

        var art = new Art { Colors = new int[reader.ReadUInt16()] };

        for (var i = 0; i < art.Colors.Length; i++)
        {
            art.Colors[i] = Read();
        }

        art.SkyMoves = reader.ReadBoolean();

        for (var i = 0; i < art.Sky.Length; i++)
        {
            art.Sky[i] = Read();
        }

        for (var count = reader.ReadUInt16(); count > 0; count--)
        {
            var name = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
            var picture = new Picture { Width = reader.ReadUInt16(), Height = reader.ReadUInt16(), Patches = new List<Patch>() };
            picture.Pixels = reader.ReadBytes(picture.Width * picture.Height);

            for (var patches = reader.ReadUInt16(); patches > 0; patches--)
            {
                picture.Patches.Add(new Patch(reader.ReadInt32(), reader.ReadInt16(), reader.ReadInt16(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadBoolean()));
            }

            art.Pictures[name] = picture;
        }

        void Fill(Picture[] list, Func<int, string> name)
        {
            for (var i = 0; i < list.Length; i++)
            {
                list[i] = art.Pictures[name(i)];
            }
        }

        Fill(art.People, i => $"p{i / Poses}_{i % Poses}");
        Fill(art.Water, i => $"water{i}");
        Fill(art.Dust, i => $"dust{i}");
        Fill(art.Cloud, i => $"cloud{i}");
        (art.Level, art.Copyright, art.Clod) = (art.Pictures["level"], art.Pictures["copyright"], art.Pictures["clod"]);
        art.Logos = new[] { art.Pictures["logo"], art.Pictures["logo2"] };
        return art;
    }

    /// <summary>The Classic art is in the player's own ROM. The file only tells where.</summary>
    public void Use(Nescafe.Cartridge cartridge)
    {
        if (cartridge == _cartridge)
        {
            return;
        }

        _cartridge = cartridge;

        foreach (var picture in _art[Styles.Classic].Pictures.Values)
        {
            foreach (var patch in picture.Patches)
            {
                Draw(cartridge, picture, patch);
            }
        }
    }

    private static void Draw(Nescafe.Cartridge cartridge, Picture picture, Patch patch)
    {
        for (var y = 0; y < 8; y++)
        {
            var (low, high) = (cartridge.ReadChr(patch.Place + y), cartridge.ReadChr(patch.Place + y + 8));

            for (var x = 0; x < 8; x++)
            {
                var bit = patch.Flip ? x : 7 - x;
                var color = (((low >> bit) & 1) | (((high >> bit) & 1) << 1)) switch { 1 => patch.One, 2 => patch.Two, 3 => patch.Three, _ => (byte)0 };
                var (atX, atY) = (patch.X + x, patch.Y + y);

                if (color != 0 && atX >= 0 && atX < picture.Width && atY >= 0 && atY < picture.Height)
                {
                    picture.Pixels[(atY * picture.Width) + atX] = color;
                }
            }
        }
    }

    // --- Time ----------------------------------------------------------------

    public int Frame { get; private set; }

    /// <summary>Whether the title menu is open, which has the logo itself.</summary>
    public bool ForMenu { get; private set; }

    /// <summary>Which logo to show: that of Super Mario Bros. 2, or that of Super Mario Advance.</summary>
    public int Logo { get; set; }

    /// <summary>Whether "Definitive Edition" is below the logo.</summary>
    public bool SubTitled { get; set; }

    /// <summary>Whether the title menu has room for the whole logo, because its buttons are beside it.</summary>
    public bool BesideMenu { get; set; }

    /// <summary>How far the logo moves aside for the buttons.</summary>
    public int Aside { get; set; }

    /// <summary>While it is not shown. The clouds go on, for the title screen of Advance.</summary>
    public void Wait()
    {
        Frame = 0;
        ForMenu = false;
        _time++;
    }

    /// <summary>Draws the end of the intro, which is the title screen of Advance.</summary>
    public void DrawEnd(byte[] pixels, int width, byte[] nesColors)
    {
        Frame = Rest;
        Draw(pixels, width, Styles.Advance, nesColors);
        Frame = 0;
    }

    /// <summary>Goes on by a frame. With the menu open the intro is over. Returns what can be heard now.</summary>
    public Sound Tick(bool menu)
    {
        _time++;
        ForMenu = menu;

        if (menu)
        {
            Frame = Rest;
            return Sound.None;
        }

        if (++Frame >= End)
        {
            Frame = 0;
            return Sound.Music;
        }

        return Frame switch
        {
            261 or 316 or 702 or 754 or 806 or 858 => Sound.Jump,
            242 or 246 or 250 or 254 or 258 or 1278 or 1282 or 1286 or 1290 => Sound.Skid,
            1868 => Sound.LogoOut,
            2181 => Sound.LogoLands,
            2233 => Sound.Voice,
            2258 => Sound.VoiceEnd,
            _ => Sound.None,
        };
    }

    // --- Drawing -------------------------------------------------------------

    /// <summary>Draws this frame in RGBA. The NES colors are those that are shown.</summary>
    public void Draw(byte[] pixels, int width, int style, byte[] nesColors)
    {
        var art = _art[style];
        var nes = style == Styles.Classic;
        var now = _moments[Math.Min(Frame, _moments.Length - 1)];
        _width = width;

        if (_picture.Length != width * Height)
        {
            _picture = new int[width * Height];
        }

        // The view is as wide to both sides of what the original shows, and higher.
        var left = now.X + 120 - (width / 2);
        var top = now.Y - 80;
        DrawSky(art, top);

        foreach (var (kind, x, y) in Clouds)
        {
            var at = Wrap(x - (_time >> 3) - left, CloudRoom) - 64;
            Put(art, art.Cloud[kind], at, y - top, false);
        }

        if ((!ForMenu || BesideMenu) && Frame >= LogoWaits)
        {
            var logo = art.Logos[Logo];
            var logoTop = LogoTop(now, logo.Height) - (SubTitled ? 14 : 0);

            if (SubTitled)
            {
                SubTitle.Draw((width / 2) + Aside, logoTop + logo.Height + 3, width, Height, LogoLook(style), nes, (at, color) => _picture[at] = color);
            }

            Put(art, logo, ((width - logo.Width) / 2) + Aside, logoTop, false);
        }

        DrawLevel(art, left, top);
        Put(art, art.Water[(_time >> (style == Styles.Advance ? 4 : 3)) & 7], WaterLeft - left, WaterTop - top, false);

        foreach (var puff in now.Dust)
        {
            Put(art, art.Dust[puff.Kind], puff.X - left, puff.Y - top, false);
        }

        for (var i = 3; i >= 0; i--)
        {
            var person = now.People[i];
            Put(art, art.People[(i * Poses) + person.Pose], person.X - left, person.Y - top, person.Flip, Frame < Seen ? nes ? Black : 255 << 24 : null);
        }

        if (Frame is >= LogoOut and < LogoOut + 120)
        {
            float t = Frame - LogoOut;

            foreach (var clod in _clods)
            {
                Put(art, art.Clod, (int)MathF.Round(clod.X + (clod.SpeedX * t)) - left, (int)MathF.Round(clod.Y + (clod.SpeedY * t) + (clod.Gravity * t * t)) - top, false);
            }
        }

        var dark = Frame < Light ? MostDark : Math.Max(0, MostDark - 1 - ((Frame - Light) / LightStep));

        if (dark > 0)
        {
            Darken(dark, nes);
        }

        if (Frame < CopyrightLeaves || Frame >= CopyrightBack)
        {
            Put(art, art.Copyright, ((width - art.Copyright.Width) / 2) + Aside, 226 - art.Copyright.Height, false);
        }

        var shade = Math.Max(0, Math.Max(Fade - Frame, Frame - (End - 1 - Fade)));

        for (var i = 0; i < _picture.Length; i++)
        {
            var color = shade > 0 ? Darker(_picture[i], shade, nes) : _picture[i];

            if (nes)
            {
                BitConverter.TryWriteBytes(pixels.AsSpan(i * 4, 4), BitConverter.ToInt32(nesColors, (color & 0x3F) * 4));
            }
            else
            {
                BitConverter.TryWriteBytes(pixels.AsSpan(i * 4, 4), color);
            }
        }
    }

    // Classic and All-Stars have their own logo of Super Mario Bros. 2.
    private SubTitle.Look LogoLook(int style) => Logo == 1 || style == Styles.Advance ? SubTitle.Look.Colorful : style == Styles.Classic ? SubTitle.Look.White : SubTitle.Look.Blue;

    private const int LogoMiddle = 104, SignTop = 160, SignRoom = 7;
    private const int TwoTop = 138, TwoGap = 13; // the 2 of All-Stars has room above it

    // The 2 of All-Stars is lower than that of the NES.
    private static readonly Rect2I LowTwo = new(88, 165, 80, 16);

    /// <summary>
    /// Puts the logo of Advance on the title screen of Classic or All-Stars that
    /// was drawn. The NES game takes its logo away before it tells the story.
    /// </summary>
    public void DrawOnTitle(byte[] pixels, int width, int nesLeft, int style, byte[] nesColors, bool leaving)
    {
        var art = _art[style];
        var logo = art.Logos[Logo];

        if ((Logo == 0 && !SubTitled) || style == Styles.Advance)
        {
            return;
        }

        var up = SubTitled ? SignRoom : 0;
        var (left, top) = (nesLeft + 128 - (logo.Width / 2), LogoMiddle - (logo.Height / 2) - up);
        var behind = BitConverter.ToInt32(pixels, ((150 * width) + nesLeft + 52) * 4);

        void Clear(Rect2I area)
        {
            for (var i = 0; i < area.Area; i++)
            {
                BitConverter.TryWriteBytes(pixels.AsSpan((((area.Position.Y + (i / area.Size.X)) * width) + nesLeft + area.Position.X + (i % area.Size.X)) * 4, 4), behind);
            }
        }

        // The game's own logo only moves up, and the low 2 of All-Stars a bit more.
        var own = new List<(int At, int Color)>();

        if (Logo == 0)
        {
            foreach (var area in MenuOverlay.TitleMiddle.Append(LowTwo).Take(style == Styles.AllStars ? 3 : 2))
            {
                for (var i = 0; i < area.Area; i++)
                {
                    var (x, y) = (area.Position.X + (i % area.Size.X), area.Position.Y + (i / area.Size.X));
                    var color = BitConverter.ToInt32(pixels, ((y * width) + nesLeft + x) * 4);

                    if (color != behind)
                    {
                        own.Add((((y - up - (style == Styles.AllStars && y >= TwoTop ? TwoGap : 0)) * width) + nesLeft + x, color));
                    }
                }
            }
        }

        Array.ForEach(MenuOverlay.TitleMiddle, Clear);

        if (style == Styles.AllStars)
        {
            Clear(LowTwo);
            leaving = false;
        }

        if (leaving)
        {
            return;
        }

        if (SubTitled)
        {
            SubTitle.Draw(nesLeft + 128, SignTop, width, Height, LogoLook(style), style == Styles.Classic, (at, color) =>
                BitConverter.TryWriteBytes(pixels.AsSpan(at * 4, 4), style == Styles.Classic ? BitConverter.ToInt32(nesColors, color * 4) : color));
        }

        if (Logo == 0)
        {
            own.ForEach(p => BitConverter.TryWriteBytes(pixels.AsSpan(p.At * 4, 4), p.Color));
            return;
        }

        for (var i = 0; i < logo.Pixels.Length; i++)
        {
            var (x, y) = (left + (i % logo.Width), top + (i / logo.Width));

            if (logo.Pixels[i] == 0 || x < 0 || x >= width)
            {
                continue;
            }

            var color = art.Colors[logo.Pixels[i]];
            BitConverter.TryWriteBytes(pixels.AsSpan(((y * width) + x) * 4, 4), style == Styles.Classic ? BitConverter.ToInt32(nesColors, (color & 0x3F) * 4) : color);
        }
    }

    /// <summary>The logo at half its size for the menu, or null where that of the NES game does.</summary>
    public Texture2D SmallLogo(int style, Func<int, Color> nesColor)
    {
        if (Logo == 0 && style != Styles.Advance)
        {
            return null;
        }

        var art = _art[style];

        if (art.Small[Logo] == null)
        {
            var logo = art.Logos[Logo];
            var image = Image.CreateEmpty(logo.Width, logo.Height, false, Image.Format.Rgba8);

            for (var i = 0; i < logo.Pixels.Length; i++)
            {
                if (logo.Pixels[i] != 0)
                {
                    var color = art.Colors[logo.Pixels[i]];
                    image.SetPixel(i % logo.Width, i / logo.Width, style == Styles.Classic ? nesColor(color) : Color.Color8((byte)color, (byte)(color >> 8), (byte)(color >> 16)));
                }
            }

            image.PremultiplyAlpha();
            image.Resize(logo.Width / 2, logo.Height / 2, Image.Interpolation.Bilinear);
            art.Small[Logo] = ImageTexture.CreateFromImage(image);
        }

        return art.Small[Logo];
    }

    private static int Wrap(int value, int size) => ((value % size) + size) % size;

    // It waits under the ground, flies out of the picture, and comes down to its place.
    private int LogoTop(Moment now, int height)
    {
        if (Frame < Falling)
        {
            return 194 - (now.Logo * (194 + height) / 240);
        }

        var rest = 104 - (height / 2);
        return rest + ((112 - now.Logo) * (rest + height) / 128);
    }

    private void DrawSky(Art art, int top)
    {
        for (var y = 0; y < Height; y++)
        {
            var row = Math.Clamp(art.SkyMoves ? y + top : y, 0, 255) * 8;

            for (var x = 0; x < _width; x++)
            {
                _picture[(y * _width) + x] = art.Sky[row + (x & 7)];
            }
        }
    }

    // Beside its picture the ground goes on.
    private void DrawLevel(Art art, int left, int top)
    {
        var level = art.Level;

        for (var x = 0; x < _width; x++)
        {
            var from = x + left - LevelLeft;
            from = from < 0 ? from & 15 : from >= level.Width ? level.Width - 16 + (from & 15) : from;

            for (var y = Math.Max(0, -top); y < Height && y + top < level.Height; y++)
            {
                if (level.Pixels[((y + top) * level.Width) + from] is > 0 and var color)
                {
                    _picture[(y * _width) + x] = art.Colors[color];
                }
            }
        }
    }

    private void Put(Art art, Picture picture, int left, int top, bool flip, int? only = null)
    {
        for (var y = Math.Max(0, -top); y < picture.Height && y + top < Height; y++)
        {
            for (var x = Math.Max(0, -left); x < picture.Width && x + left < _width; x++)
            {
                if (picture.Pixels[(y * picture.Width) + (flip ? picture.Width - 1 - x : x)] is > 0 and var color)
                {
                    _picture[((y + top) * _width) + x + left] = only ?? art.Colors[color];
                }
            }
        }
    }

    // All but the window in the middle, where the people are more than shapes from the start.
    private void Darken(int dark, bool nes)
    {
        var left = (_width - WindowWidth) / 2;

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                if (y < WindowTop || y >= WindowBottom || x < left || x >= left + WindowWidth)
                {
                    ref var color = ref _picture[(y * _width) + x];
                    color = Darker(color, dark, nes);
                }
            }
        }
    }

    // By sixteenths, or on the NES by rows of its colors
    private static int Darker(int color, int by, bool nes)
    {
        if (nes)
        {
            color -= by > 13 ? 0x40 : by > 6 ? 0x20 : by > 2 ? 0x10 : 0;
            return color < 0 || (color & 0x0F) >= 0x0D ? Black : color;
        }

        by = 16 - Math.Min(by, 16);
        return ((((color & 0xFF00FF) * by) >> 4) & 0xFF00FF) | ((((color & 0xFF00) * by) >> 4) & 0xFF00) | (255 << 24);
    }
}
