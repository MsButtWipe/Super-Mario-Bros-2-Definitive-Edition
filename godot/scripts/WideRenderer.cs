using Godot;
using Nescafe;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Smb2Godot;

/// <summary>What the game is currently showing.</summary>
public enum GameScreen
{
    Title,
    CharacterSelect,
    Level,
    GameOver,
    Other,
}

/// <summary>
/// Builds the final picture: the NES frame, extended to the width of the view.
/// In horizontal levels the extra area is drawn from the level map SMB2 keeps
/// in its work RAM, so it always shows the real level on both sides.
/// Sprites beside the NES screen come from <see cref="WideLevel"/>.
/// </summary>
public sealed partial class WideRenderer
{
    // SMB2 work RAM
    private const ushort LevelMap = 0x6000;
    private const ushort ScreenLeftHi = 0x04BE;
    private const ushort ScreenLeftLo = 0x04C0;
    private const ushort ScreenTopHi = 0x00CA;
    private const ushort ScreenTopLo = 0x00CB;
    private const ushort InSubspaceOrJar = 0x0628;
    private const ushort CurrentLevel = 0x0531;
    private const ushort CurrentArea = 0x0532;

    private const ushort StoryClears = 0x0017, StoryLine = 0x0018; // on the title screen

    private const int PageSize = 0xF0;

    private readonly Nescafe.Console _console;
    private readonly byte[] _rgba = new byte[64 * 4];
    private readonly Color[] _palette;
    private int _colors = -1;
    private readonly int _tileQuads;

    // What is in a pixel beside the NES screen, for the sprites in front of it
    private const byte Solid = 1;
    private const byte Taken = 2;
    private const byte Shown = 4;

    // How far down and to the right shadows are, and how dark, of 256
    public const int ShadowOffset = 3, ShadowShare = 76;

    private byte[] _row = Array.Empty<byte>();
    private byte[] _content = Array.Empty<byte>();
    private byte[] _pixels = Array.Empty<byte>();
    private Image _image;
    private int _width;

    public ImageTexture Texture { get; private set; }

    /// <summary>Where the NES screen's left edge is inside the picture.</summary>
    public int NesLeft { get; private set; }

    public WideRenderer(Nescafe.Console console, Color[] palette)
    {
        _console = console;
        _tileQuads = FindTileQuads(console.Cartridge);

        _palette = palette;
        SetColors(0);
    }

    /// <summary>Shows the colours as they are, vivid, soft or grey.</summary>
    /// <summary>Returns whether the colors are different now.</summary>
    public bool SetColors(int style)
    {
        if (style == _colors)
        {
            return false;
        }

        _colors = style;

        for (var i = 0; i < 64; i++)
        {
            var color = _palette[i];
            var grey = (color.R * 0.299f) + (color.G * 0.587f) + (color.B * 0.114f);
            var (strength, light) = style switch { 1 => (1.35f, 0f), 2 => (0.7f, 0.06f), 3 => (0f, 0f), _ => (1f, 0f) };

            byte Mix(float part) => (byte)Math.Clamp((int)Math.Round(((grey + ((part - grey) * strength)) * (1 - light) + light) * 255), 0, 255);

            _rgba[i * 4] = Mix(color.R);
            _rgba[(i * 4) + 1] = Mix(color.G);
            _rgba[(i * 4) + 2] = Mix(color.B);
            _rgba[(i * 4) + 3] = 255;
        }

        return true;
    }

    public Color GetColor(int i) => Color.Color8(_rgba[i * 4], _rgba[(i * 4) + 1], _rgba[(i * 4) + 2]);

    /// <summary>
    /// Finds the pointers to the four tables of 2x2 tile blocks in the ROM by
    /// looking for the code that reads them, so other revisions and mods work.
    /// Returns the address of the pointer table, or -1.
    /// </summary>
    private static int FindTileQuads(Cartridge cartridge)
    {
        var size = cartridge.PrgRomBanks * 0x4000;

        for (var i = 0; i < size - 10; i++)
        {
            // LDA lo,Y / STA $00 / LDA hi,Y / STA $01
            if (cartridge.ReadPrgRom(i) != 0xB9 || cartridge.ReadPrgRom(i + 3) != 0x85 || cartridge.ReadPrgRom(i + 4) != 0x00
                || cartridge.ReadPrgRom(i + 5) != 0xB9 || cartridge.ReadPrgRom(i + 8) != 0x85 || cartridge.ReadPrgRom(i + 9) != 0x01)
            {
                continue;
            }

            var lo = cartridge.ReadPrgRom(i + 1) | (cartridge.ReadPrgRom(i + 2) << 8);
            var hi = cartridge.ReadPrgRom(i + 6) | (cartridge.ReadPrgRom(i + 7) << 8);

            // The tables live in the last 16 KB, which is always mapped at $C000.
            if (lo >= 0xC000 && hi == lo + 4)
            {
                return lo;
            }
        }

        return -1;
    }

    /// <summary>
    /// Whether the last picture was made without that of the NES, which then
    /// need not be drawn. See <see cref="Nescafe.Ppu.Unseen"/>.
    /// </summary>
    public bool HasOwnPicture { get; private set; }

    public void Render(int width, GameScreen screen)
    {
        HasOwnPicture = true;

        if (screen == GameScreen.Level && Split != null && Intro == null && _console.Ppu.FrameHasBackground && RenderViews())
        {
            return;
        }

        PartsShown = null;
        EnsureSize(width);

        var extra = width - 256;
        NesLeft = extra / 2;

        if (IntroStyle == Styles.Advance && ShowsLogo(screen))
        {
            Logos.DrawEnd(_pixels, width, _rgba);
            Update();
            return;
        }

        if (Intro != null)
        {
            Intro.Use(_console.Cartridge);
            Intro.Draw(_pixels, width, IntroStyle, _rgba);
            Update();
            return;
        }

        // The game can still count as in the level when it shows Warp or Game Over.
        if (Style != null && (Style.RenderScreen(width, NesLeft) || (screen == GameScreen.Level && RenderStyled(extra))))
        {
            Buffer.BlockCopy(Style.Pixels, 0, _pixels, 0, _pixels.Length);

            if (screen == GameScreen.Level)
            {
                ShowInPortals(extra);
            }

            DrawLogo(screen);
            Update();
            return;
        }

        HasOwnPicture = false;

        if (extra <= 0 && (Backgrounds == null || screen != GameScreen.Level) && !Unseen(screen))
        {
            NesLeft = 0;
            CopyFrame();
        }
        else
        {
            switch (screen)
            {
                case GameScreen.Level:
                    RenderLevel(extra);
                    break;

                case GameScreen.CharacterSelect:
                    CopyFrame();
                    ExtendCharacterSelect();
                    break;

                case GameScreen.Title:
                    CopyFrame();
                    ExtendEdges();
                    break;

                default:
                    FillSides(_console.Ppu.FramePalette[0]);
                    CopyFrame();
                    break;
            }
        }

        PaintRow();

        DrawLogo(screen);

        if (Shadows && screen == GameScreen.Level && _console.Ppu.FrameHasBackground)
        {
            DrawShadows(extra > 0 || Unseen(screen), Unseen(screen));
        }

        if (screen == GameScreen.Level && _console.Ppu.FrameHasBackground)
        {
            ShowInPortals(extra);
        }

        Update();
    }

    // The picture of the NES is missing if this is the first time it is needed.
    // Then all of the level is drawn from the map, as beside the NES screen.
    private bool Unseen(GameScreen screen) => screen == GameScreen.Level && _tileQuads >= 0 && _console.Ppu.Unseen && _console.Ppu.FrameHasBackground;

    public static int Shaded(int rgb)
    {
        int Part(int shift) => ((rgb >> shift) & 255) * (256 - ShadowShare) / 256 << shift;
        return (255 << 24) | Part(0) | Part(8) | Part(16);
    }

    // Turns the color numbers into colors
    private void PaintRow()
    {
        var colors = MemoryMarshal.Cast<byte, int>(_rgba.AsSpan());
        var pixels = MemoryMarshal.Cast<byte, int>(_pixels.AsSpan());
        var row = _row;

        for (var i = 0; i < row.Length; i++)
        {
            pixels[i] = colors[row[i] & 0x3F];
        }
    }

    private void DrawShadows(bool sides, bool all)
    {
        var behind = _console.Ppu.Behind;
        var content = _content;
        var width = _width;

        for (var y = 0; y < 240; y++)
        {
            var row = content.AsSpan(y * width, width);

            for (var x = 0; x < row.Length; x++)
            {
                row[x] = (byte)(sides && (row[x] & (Solid | Shown)) != 0 ? 1 : 0);
            }

            if (!all)
            {
                var frame = behind.AsSpan(y * 256, 256);
                var inside = row.Slice(NesLeft, 256);

                for (var x = 0; x < inside.Length; x++)
                {
                    inside[x] = (byte)(frame[x] ? 0 : 1);
                }
            }
        }

        var pixels = MemoryMarshal.Cast<byte, int>(_pixels.AsSpan());

        for (var y = ShadowOffset; y < 240; y++)
        {
            var row = content.AsSpan((y * width) + ShadowOffset, width - ShadowOffset);
            var above = content.AsSpan((y - ShadowOffset) * width, width - ShadowOffset);

            for (var x = 0; x < row.Length; x++)
            {
                if (row[x] == 0 && above[x] != 0)
                {
                    ref var pixel = ref pixels[(y * width) + ShadowOffset + x];
                    pixel = Shaded(pixel);
                }
            }
        }
    }

    // Until the title screen tells its story
    private bool ShowsLogo(GameScreen screen) => screen == GameScreen.Title && Logos != null && Intro == null
        && (WholeTitle != null || (_console.Ppu.FrameHasBackground && _console.CpuMemory.Read(StoryLine) == 0));

    private void DrawLogo(GameScreen screen)
    {
        if (ShowsLogo(screen))
        {
            // Behind the menu the game may already tell its story.
            for (var i = 0; WholeTitle != null && IntroStyle == Styles.Classic && i < WholeTitle.Length; i++)
            {
                Array.Copy(_rgba, (WholeTitle[i] & 0x3F) * 4, _pixels, ((i / 256 * _width) + NesLeft + (i % 256)) * 4, 4);
            }

            Logos.DrawOnTitle(_pixels, _width, NesLeft, IntroStyle, _rgba, WholeTitle == null && _console.CpuMemory.Read(StoryClears) != 0);
        }
    }

    /// <summary>Only draws into memory, for pictures that are made in the background.</summary>
    public bool Still { get; init; }

    /// <summary>The level as it is on the NES screen now, four bytes for each pixel.</summary>
    public byte[] Picture()
    {
        Render(256, GameScreen.Level);
        return (byte[])_pixels.Clone();
    }

    private void Update()
    {
        if (Still)
        {
            return;
        }

        Show(_pixels, _width, 240);
    }

    private void Show(byte[] pixels, int width, int height)
    {
        if (_image == null || _image.GetWidth() != width || _image.GetHeight() != height)
        {
            _image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, pixels);
            Texture = ImageTexture.CreateFromImage(_image);
            return;
        }

        _image.SetData(width, height, false, Image.Format.Rgba8, pixels);
        Texture.Update(_image);
    }

    /// <summary>What to show in place of the title screen, or null for the title screen itself.</summary>
    public Intro Intro { get; set; }

    /// <summary>Has the logos for the title screen, or null while it is only a frame for the menu or the story.</summary>
    public Intro Logos { get; set; }

    public int IntroStyle { get; set; }

    /// <summary>The title screen in NES color numbers while the menu is beside it, or null.</summary>
    public byte[] WholeTitle { get; set; }

    /// <summary>Draws levels with the art of a remake, or null for the NES art.</summary>
    public StyleRenderer Style
    {
        get => _style;
        set
        {
            _style = value;

            if (value != null)
            {
                Buffer.BlockCopy(_rgba, 0, value.NesColors, 0, _rgba.Length);
            }
        }
    }

    private StyleRenderer _style;

    /// <summary>The scenery to show behind levels with the NES art, or null for none.</summary>
    public Scenery Backgrounds { get; set; }

    /// <summary>Whether what is in a level has a shadow on what is behind it.</summary>
    public bool Shadows { get; set; }

    /// <summary>How it moves, one of the kinds in <see cref="Scenery"/>.</summary>
    public int Parallax { get; set; } = Scenery.Detailed;

    private byte[] _scenery = Array.Empty<byte>();
    private bool _hasScenery;

    // Subspace is empty behind the level in every version.
    private void PrepareScenery(int left, int top)
    {
        var ram = _console.CpuMemory;
        var where = ram.Read(InSubspaceOrJar);
        var level = ram.Shown & ~15;

        _hasScenery = Backgrounds != null && where != 2
            && Backgrounds.Draw(_scenery, _width, level + (where == 1 ? StylePack.Jar : ram.Shown & 15), left, top, Parallax, _console.Ppu.FramePalette[0]);
    }

    private void CopyLevelFrame()
    {
        if (_noSprites || Unseen(GameScreen.Level))
        {
            return;
        }

        CopyFrame();

        if (!_hasScenery)
        {
            return;
        }

        var behind = _console.Ppu.Behind;

        for (var y = 0; y < 240; y++)
        {
            for (var x = 0; x < 256; x++)
            {
                if (behind[(y * 256) + x])
                {
                    var at = (y * _width) + NesLeft + x;
                    _row[at] = _scenery[at];
                }
            }
        }
    }

    /// <summary>
    /// A level in another style. Works out what part of the area to show just
    /// as <see cref="RenderLevel"/> does. Returns false if it has to be the NES picture.
    /// </summary>
    private bool RenderStyled(int extra)
    {
        var ram = _console.CpuMemory;
        var ppu = _console.Ppu;

        if (!ppu.FrameHasBackground || !Style.Knows(ram))
        {
            return false;
        }

        var scroll = ppu.FrameScroll;
        var scrollY = (((scroll >> 5) & 0x1F) * 8) + ((scroll >> 12) & 7);
        var wide = WideLevel.IsWide(ram);
        var show = wide || _wasWide;
        _wasWide = wide;

        if (show)
        {
            var shown = ((scroll & 0x1F) * 8) + ppu.FrameFineX;
            var camera = (ram.Read(ScreenLeftHi) * 256) + ram.Read(ScreenLeftLo);
            camera += Mod(shown - camera + 128, 256) - 128;
            var levelWidth = WideLevel.LevelWidth(ram);
            NesLeft = extra <= 0 ? 0 : WideLevel.LeftPart(camera, levelWidth, extra);
            Style.Render(_width, NesLeft, camera - NesLeft, scrollY, false, (column, row) =>
            {
                column = Math.Clamp(column, 0, (levelWidth / 16) - 1);
                var place = (column / 16 * PageSize) + (row * 16) + (column & 15);
                return new StyleRenderer.Place(ram.Read((ushort)(LevelMap + place)), place);
            });
            return true;
        }

        if (TallLevel.IsTall(ram) || ram.Read(InSubspaceOrJar) == 1)
        {
            var camera = (short)((ram.Read(ScreenTopHi) << 8) | ram.Read(ScreenTopLo));
            var jar = ram.Read(InSubspaceOrJar) == 1;
            camera += (short)(Mod(scrollY - camera + 120, 240) - 120);
            Style.Render(_width, NesLeft, -NesLeft, camera, true, (column, row) =>
            {
                var page = jar ? 10 : Math.Clamp(row / 15, 0, 9);
                var line = Mod(row, 15);
                var place = column is < 0 or > 15 ? -1 : ((jar ? 0 : page) * PageSize) + (line * 16) + column;
                return new StyleRenderer.Place(TallLevel.Tile(ram, page, line, column), place);
            });
            return true;
        }

        // Subspace: what was on the screen, in a mirror. What was changed there
        // since is only in the game's own copy of it.
        NesLeft = WideLevel.LeftPartInSubspace(ram, extra);
        Style.Render(_width, NesLeft, -NesLeft, scrollY, false, SubspacePlace(ram));
        return true;
    }

    private static Func<int, int, StyleRenderer.Place> SubspacePlace(CpuMemory ram)
    {
        var first = WideLevel.SubspaceColumn(ram);
        var columns = WideLevel.LevelWidth(ram) / 16;

        return (column, row) =>
        {
            var from = Math.Clamp(first + 15 - column, 0, columns - 1);
            var beyond = from != first + 15 - column;
            var place = (from / 16 * PageSize) + (row * 16) + (from & 15);
            var block = ram.Read((ushort)(LevelMap + place));
            var now = TallLevel.Tile(ram, TallLevel.JarPage, row, column);
            return TallLevel.IsInSubspace(block, now) && block is not (0x41 or 0x42) ? new StyleRenderer.Place(block, place, !beyond) : new StyleRenderer.Place(now, -1);
        };
    }

    private void CopyFrame()
    {
        var frame = _console.Ppu.BitmapData;

        for (var y = 0; y < 240; y++)
        {
            Buffer.BlockCopy(frame, y * 256, _row, (y * _width) + NesLeft, 256);
        }
    }

    private void FillSides(byte color)
    {
        Array.Fill(_row, color);
    }

    /// <summary>Repeats the 16 pixels at each edge (the title screen's red curtain).</summary>
    private void ExtendEdges()
    {
        for (var y = 0; y < 240; y++)
        {
            var line = y * _width;

            for (var x = 0; x < NesLeft; x++)
            {
                _row[line + x] = _row[line + NesLeft + Mod(x - NesLeft, 16)];
            }

            for (var x = NesLeft + 256; x < _width; x++)
            {
                _row[line + x] = _row[line + NesLeft + 240 + Mod(x - NesLeft, 16)];
            }
        }
    }

    // Black, dark red and red
    private readonly Curtains<byte> _curtains = new(Styles.Classic, new byte[] { 0x0F, 0x06, 0x06, 0x16 }, 0x16, c => (c & 0x3F) == 0x28, c => (c & 0x3F) is 0x06 or 0x16 or 0x28);

    /// <summary>Moves the diamond frame out to the edges and draws the rest of the curtains.</summary>
    private void ExtendCharacterSelect()
    {
        var frame = _console.Ppu.BitmapData;

        for (var y = 0; y < 240; y++)
        {
            var line = y * _width;
            var source = y * 256;
            var border = y < 16 || y >= 224;

            for (var x = 0; x < _width; x++)
            {
                var nesX = x - NesLeft;

                if (nesX >= 16 && nesX < 240)
                {
                    continue;
                }

                int from;

                if (border)
                {
                    from = 32 + Mod(nesX, 32);
                }
                else if (x < 16)
                {
                    from = x;
                }
                else if (x >= _width - 16)
                {
                    from = 256 - (_width - x);
                }
                else
                {
                    from = nesX < 16 ? 16 : 239;
                }

                _row[line + x] = frame[source + from];
            }
        }

        _curtains.Draw(_row, _width, NesLeft);

        foreach (var character in Skins.Figures)
        {
            DrawFigure(character);
        }
    }

    /// <summary>A character who can be chosen, with another look than in the game.</summary>
    private void DrawFigure(int character)
    {
        if (Skins.Of(character) < 0)
        {
            return;
        }

        var left = NesLeft + Skins.FigureLeft(character);
        var lit = false;

        for (var y = Skins.FigureTop; y < Skins.FigureBottom; y++)
        {
            for (var x = left; x < left + Skins.FigureWidth; x++)
            {
                lit |= (_row[(y * _width) + x] & 0x3F) is 0x30 or 0x27 or 0x25 or 0x36 or 0x06;
                _row[(y * _width) + x] = 0x0F;
            }
        }

        for (var i = 0; i < Skins.Size * Skins.Size; i++)
        {
            var color = Skins.NesFigure(character, lit, i);

            if (color >= 0)
            {
                _row[((Skins.FigureTop + (i / Skins.Size)) * _width) + left - ((Skins.Size - Skins.FigureWidth) / 2) + (i % Skins.Size)] = (byte)color;
            }
        }
    }

    private bool _wasWide;

    private void RenderLevel(int extra)
    {
        var ram = _console.CpuMemory;
        var ppu = _console.Ppu;

        // There is nothing to show while the screen is off between areas.
        if (_tileQuads < 0 || !ppu.FrameHasBackground)
        {
            FillSides(ppu.FrameHasBackground ? (byte)0x0F : ppu.BitmapData[0]);
            CopyFrame();
            return;
        }

        // On the way into Subspace the game says so one picture too early.
        var wide = WideLevel.IsWide(ram);
        var show = wide || _wasWide;
        _wasWide = wide;

        if (!show)
        {
            RenderOneScreen(ram);
            return;
        }

        // The page comes from the game (areas can start on either nametable, so
        // that says nothing); the position in it from the frame shown.
        var scroll = ppu.FrameScroll;
        var shown = ((scroll & 0x1F) * 8) + ppu.FrameFineX;
        var camera = (ram.Read(ScreenLeftHi) * 256) + ram.Read(ScreenLeftLo);
        camera += Mod(shown - camera + 128, 256) - 128;

        var levelWidth = WideLevel.LevelWidth(ram);
        var scrollY = (((scroll >> 5) & 0x1F) * 8) + ((scroll >> 12) & 7);

        NesLeft = extra <= 0 ? 0 : WideLevel.LeftPart(camera, levelWidth, extra);
        var left = camera - NesLeft;

        Array.Clear(_content);
        PrepareScenery(left, scrollY);
        DrawSides((column, row) => LevelTile(column, row, levelWidth / 16), left, scrollY);

        if (ppu.FrameHasSprites && !_noSprites)
        {
            DrawSideSprites(Unseen(GameScreen.Level) ? _console.Ppu.FrameExtra : null);
        }

        CopyLevelFrame();
    }

    /// <summary>A vertical area, a jar or Subspace: areas one screen wide in the game.</summary>
    private void RenderOneScreen(CpuMemory ram)
    {
        var scroll = _console.Ppu.FrameScroll;
        var shownY = (((scroll >> 5) & 0x1F) * 8) + ((scroll >> 12) & 7);
        Array.Clear(_content);

        if (TallLevel.IsTall(ram))
        {
            // Rows are counted from the top of the area, 15 to a page.
            var camera = (short)((ram.Read(ScreenTopHi) << 8) | ram.Read(ScreenTopLo));
            var jar = ram.Read(InSubspaceOrJar) == 1;
            camera += (short)(Mod(shownY - camera + 120, 240) - 120);
            PrepareScenery(-NesLeft, camera);
            DrawSides((column, row) => TallLevel.Tile(ram, jar ? 10 : Math.Clamp(row / 15, 0, 9), Mod(row, 15), column), -NesLeft, camera, tall: true);
        }
        else
        {
            // Subspace mirrors the 16 columns that were on the screen; beside
            // it are the ones that were beside them.
            NesLeft = _width <= 256 ? 0 : ram.Read(InSubspaceOrJar) == 1 ? (_width - 256) / 2 : WideLevel.LeftPartInSubspace(ram, _width - 256);
            PrepareScenery(-NesLeft, shownY);
            DrawSides((column, row) => TallLevel.Tile(ram, TallLevel.JarPage, row, column), -NesLeft, shownY);
        }

        if (_console.Ppu.FrameHasSprites && !_noSprites)
        {
            DrawSideSprites(Unseen(GameScreen.Level) ? _console.Ppu.FrameExtra : null);
        }

        CopyLevelFrame();
    }

    /// <summary>A tile of a horizontal area. Its first and last column go on beyond its ends.</summary>
    private byte LevelTile(int column, int row, int columns)
    {
        column = Math.Clamp(column, 0, columns - 1);
        return _console.CpuMemory.Read((ushort)(LevelMap + (column / 16 * PageSize) + (row * 16) + (column & 15)));
    }

    // Drawn before the others, which can cover it: extra sprites are at the back.
    private void DrawExtraSprite(in ExtraSprite sprite)
    {
        for (var y = 0; y < sprite.Height && sprite.Y + 1 + y < 240; y++)
        {
            for (var x = 0; x < sprite.Width; x++)
            {
                var across = NesLeft + sprite.X + x;
                var line = sprite.Y + 1 + y + sprite.Lift + _down;
                var color = across < 0 || across >= _width || line is < 0 or >= 240 ? -1 : _console.Ppu.ExtraPixel(sprite, x, y, true);
                var at = (line * _width) + across;

                if (color >= 0 && ((sprite.Flags & 0x20) == 0 || (_content[at] & Solid) == 0))
                {
                    _row[at] = (byte)color;
                    _content[at] |= Shown;
                }
            }
        }
    }

    /// <summary>Draws the sprites, or the parts of them, beside the NES screen.</summary>
    private void DrawSideSprites(List<ExtraSprite> extra = null)
    {
        var ppu = _console.Ppu;
        var oam = ppu.FrameOam;
        var height = ppu.TallSprites ? 16 : 8;

        foreach (var sprite in extra ?? ppu.FrameExtra)
        {
            DrawExtraSprite(sprite);
        }

        for (var order = 0; order < 64; order++)
        {
            if (order == 8 && ppu.FrameLook is { } look)
            {
                DrawLook(look, extra != null);
            }

            var i = Nescafe.Ppu.SpriteAt(order, ppu.FrameEyes);
            var left = ppu.FrameOamX[i];
            var top = oam[i * 4] + 1;

            if ((extra == null && left >= 0 && left <= 248) || top >= 240)
            {
                continue;
            }

            top += ppu.FrameOamLift[i] + _down;

            var tile = oam[(i * 4) + 1];
            var flags = oam[(i * 4) + 2];
            var patterns = ppu.TallSprites ? ((tile & 1) * 0x1000) + ((tile & 0xFE) * 16) : tile * 16;

            for (var y = Math.Max(0, -top); y < height && top + y < 240; y++)
            {
                var row = (flags & 0x80) != 0 ? height - 1 - y : y;
                var address = patterns + (row & 7) + (row >= 8 ? 16 : 0);
                var lo = _console.Ppu.FramePattern(address);
                var hi = _console.Ppu.FramePattern(address + 8);

                for (var x = 0; x < 8; x++)
                {
                    var across = NesLeft + left + x;
                    var bit = (flags & 0x40) != 0 ? x : 7 - x;
                    var color = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);

                    if (color == 0 || across < 0 || across >= _width)
                    {
                        continue;
                    }

                    // As on the NES, the first sprite in the list has the
                    // pixel, also when it is behind the background there.
                    var at = ((top + y) * _width) + across;
                    var content = _content[at];
                    _content[at] |= Taken;

                    if ((content & Taken) == 0 && ((flags & 0x20) == 0 || (content & Solid) == 0))
                    {
                        var shown = _console.Ppu.FramePalette[0x10 | ((flags & 3) * 4) | color];
                        _row[at] = (ppu.FrameOamTag[i] & 0xC000) == CpuMemory.GreyTag ? CpuMemory.Grey(shown) : shown;
                        _content[at] |= Shown;
                    }
                }
            }
        }
    }

    /// <summary>The player with another look, in the place of their sprites.</summary>
    private void DrawLook(in ExtraSprite look, bool whole)
    {
        for (var y = 0; y < look.Height; y++)
        {
            for (var x = 0; x < look.Width; x++)
            {
                var across = NesLeft + look.X + x;
                var line = look.Y + 1 + y + look.Lift + _down;

                if (across < 0 || across >= _width || line is < 0 or >= 240 || (!whole && look.X + x is >= 0 and < 256))
                {
                    continue;
                }

                var color = _console.Ppu.ExtraPixel(look, x, y, true);
                var at = (line * _width) + across;
                var content = _content[at];

                if (color >= 0)
                {
                    _content[at] |= Taken;

                    if ((content & Taken) == 0 && ((look.Flags & 0x20) == 0 || (content & Solid) == 0))
                    {
                        _row[at] = (byte)color;
                        _content[at] |= Shown;
                    }
                }
            }
        }
    }

    /// <summary>Draws the background beside the NES screen from the tiles of the area.</summary>
    private void DrawSides(Func<int, int, byte> tileAt, int left, int top, bool tall = false)
    {
        if (_noSprites || Unseen(GameScreen.Level))
        {
            DrawMap(tileAt, left, 0, _width, top, tall);
            return;
        }

        DrawMap(tileAt, left, 0, NesLeft, top, tall);
        DrawMap(tileAt, left, NesLeft + 256, _width, top, tall);
    }

    private void DrawMap(Func<int, int, byte> tileAt, int left, int fromX, int toX, int top, bool tall)
    {
        var ram = _console.CpuMemory;
        var patterns = _console.Ppu.BackgroundPatternTable;
        var backdrop = _console.Ppu.FramePalette[0];

        // Work through the area one 8x8 tile column at a time.
        for (var x = fromX; x < toX;)
        {
            var worldX = left + x;
            var fine = worldX & 7;
            var count = Math.Min(8 - fine, toX - x);
            var rightHalf = (worldX >> 3) & 1;

            for (var screenY = 0; screenY < 240;)
            {
                var y = tall ? Math.Max(0, screenY + top) : Mod(screenY + top, 240);
                var block = tileAt(worldX >> 4, y >> 4);
                var palette = block >> 6;
                var quads = ram.Read((ushort)(_tileQuads + palette)) | (ram.Read((ushort)(_tileQuads + 4 + palette)) << 8);
                var part = (((y >> 3) & 1) * 2) + rightHalf;
                var tile = ram.Read((ushort)(quads + ((block & 0x3F) * 4) + part));

                do
                {
                    var address = patterns + (tile * 16) + (y & 7);
                    var lo = _console.Ppu.FramePattern(address);
                    var hi = _console.Ppu.FramePattern(address + 8);

                    for (var i = 0; i < count; i++)
                    {
                        var bit = 7 - fine - i;
                        var color = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                        var at = (screenY * _width) + x + i;
                        _row[at] = color == 0 ? (_hasScenery ? _scenery[at] : backdrop) : _console.Ppu.FramePalette[(palette * 4) + color];
                        _content[at] = color == 0 ? (byte)0 : Solid;
                    }

                    screenY++;
                    y++;
                }
                while (screenY < 240 && (y & 7) != 0);
            }

            x += count;
        }
    }

    private void EnsureSize(int width)
    {
        if (_width == width)
        {
            return;
        }

        _width = width;
        _row = new byte[width * 240];
        _scenery = new byte[width * 240];
        _content = new byte[width * 240];
        _pixels = new byte[width * 240 * 4];
    }

    /// <summary>
    /// For testing: the whole area the game is in, without sprites, in the style
    /// that is set. Vertical areas come with their added sides, page under page.
    /// </summary>
    public Image DrawWholeArea()
    {
        var ram = _console.CpuMemory;
        var ppu = _console.Ppu;
        var jar = ram.Read(InSubspaceOrJar) == 1;
        var tall = jar || TallLevel.IsTall(ram);
        var pages = jar ? 1 : Math.Min((int)ram.Read(0x053F), 9) + 1;
        var width = tall ? 256 + 192 : pages * 256;
        var whole = Image.CreateEmpty(width, tall ? pages * 240 : 240, false, Image.Format.Rgba8);
        EnsureSize(width);

        for (var page = 0; page < (tall ? pages : 1); page++)
        {
            var left = tall ? -96 : 0;

            if (Style != null)
            {
                Style.HideSprites = true;
                Style.Render(width, 0, left, page * 240, tall, (column, row) =>
                {
                    if (!tall)
                    {
                        var at = (column / 16 * PageSize) + (row * 16) + (column & 15);
                        return new StyleRenderer.Place(ram.Read((ushort)(LevelMap + at)), at);
                    }

                    var number = Math.Clamp(row / 15, 0, pages - 1);
                    var place = column is < 0 or > 15 ? -1 : (number * PageSize) + (row % 15 * 16) + column;
                    return new StyleRenderer.Place(TallLevel.Tile(ram, jar ? 10 : number, row % 15, column), place);
                });
                Style.HideSprites = false;
                Buffer.BlockCopy(Style.Pixels, 0, _pixels, 0, _pixels.Length);
            }
            else
            {
                PrepareScenery(left, page * 240);
                DrawMap((column, row) => tall
                    ? TallLevel.Tile(ram, jar ? 10 : Math.Min(row / 15, pages - 1), row % 15, column)
                    : LevelTile(column, row, pages * 16), left, 0, width, page * 240, tall);

                PaintRow();
            }

            whole.BlitRect(Image.CreateFromData(width, 240, false, Image.Format.Rgba8, _pixels), new Rect2I(0, 0, width, 240), new Vector2I(0, page * 240));
        }

        return whole;
    }

    private static int Mod(int value, int divisor)
    {
        return ((value % divisor) + divisor) % divisor;
    }
}
