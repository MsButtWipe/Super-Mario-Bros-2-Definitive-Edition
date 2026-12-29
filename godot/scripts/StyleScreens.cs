using Nescafe;
using System;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// The screens outside of the levels in the style of a remake: a picture of
/// the remake's own screen, with the text the NES game shows now.
/// </summary>
public sealed partial class StyleRenderer
{
    // Which graphics the NES game has loaded tells its screens apart.
    private const int TitleGraphics = 0xA800, SelectGraphics = 0xB800, BonusGraphics = 0xD800, CardGraphics = 0x10000, WarpGraphics = 0x11000;

    private const ushort CurrentCharacter = 0x008F;
    private const int SmallDot = 40; // in the font
    private const int ContinueRow = 11, RetryRow = 13; // of the NES screen
    private const int StageMiddle = 28;
    private const byte FirstSign = 0xD0, Dot = 0xCF, CursorSign = 0xF6, LetterC = 0xDC, LetterS = 0xEC, LetterG = 0xE0, LetterW = 0xF0;

    // Where Bonus Chance has its three wheels here and in the NES sprites
    private const int WheelSpace = 48, FirstWheelSprite = 4;
    private int WheelsLeft => Style == Styles.Advance ? 65 : 64;
    private int WheelsTop => Style == Styles.Advance ? 105 : 95;

    private StylePack.Picture FindPicture(CpuMemory ram)
    {
        if (_pack.Pictures.Length == 0)
        {
            return null;
        }

        if (ForMenu)
        {
            return _pack.Pictures[WholeTitle ? StylePack.TitlePicture : StylePack.StoryPicture];
        }

        switch (_console.Ppu.FrameChr(0x1800))
        {
            case TitleGraphics:
                return _pack.Pictures[Letter(5, 14) == LetterS ? StylePack.StoryPicture : StylePack.TitlePicture];

            case SelectGraphics:
                // Those of All-Stars are in the order they stand in: Mario, Luigi, Toad and the Princess.
                var chosen = ram.Read(CurrentCharacter) & 3;
                return _pack.Pictures[StylePack.SelectPicture + (Style == Styles.Advance ? chosen : -chosen & 3)];

            case BonusGraphics:
                return _pack.Pictures[StylePack.BonusPicture];

            case CardGraphics when Letter(6, 11) == LetterW && ram.Read(CurrentLevel) < 20:
                return _pack.Pictures[StylePack.CardPicture + ram.Read(CurrentLevel)];

            case CardGraphics when Letter(14, 11) == LetterG || Letter(11, 12) == LetterC:
                return _pack.Pictures[StylePack.GameOverPicture];

            case CardGraphics or WarpGraphics when Letter(12, 14) == LetterW:
                return _pack.Pictures[StylePack.StoryPicture];
        }

        return null;
    }

    /// <summary>
    /// Where the NES game would have what is at this point of the screen being
    /// shown, for clicks on the character select and game over screens.
    /// </summary>
    public Godot.Vector2 ToNes(Godot.Vector2 point)
    {
        var picture = FindPicture(_console.CpuMemory);

        if (picture != null && picture == _pack.Pictures[StylePack.GameOverPicture])
        {
            var between = (picture.Rows[ContinueRow] + picture.Rows[RetryRow] + 1) * 4;
            point.Y += ((ContinueRow + RetryRow + 1) * 4) - between;
        }

        return point;
    }

    /// <summary>
    /// The stage of Advance shows the current character in the middle and the
    /// ones beside them left and right: -1, 0 or 1. Nothing for other screens.
    /// </summary>
    public int? StageSide(float x)
    {
        if (Style != Styles.Advance)
        {
            return null;
        }

        return x < 128 - StageMiddle ? -1 : x >= 128 + StageMiddle ? 1 : 0;
    }

    private byte Letter(int row, int column)
    {
        // The nearest page: cards are shown from a pixel beside theirs.
        var scroll = _console.Ppu.FrameScroll;
        var page = (((scroll >> 10) + ((scroll & 0x1F) >> 4)) & 1) * 0x400;
        return _console.PpuMemory.Read((ushort)(0x2000 + page + (row * 32) + column));
    }

    /// <summary>Whether to show only the frame of the story, for the menu to be drawn in.</summary>
    public bool ForMenu { get; set; }

    /// <summary>Whether the menu is beside the title screen, and not in it.</summary>
    public bool WholeTitle { get; set; }

    public bool HasPictures => _pack.Pictures.Length > 0;

    /// <summary>Draws the screen the NES game shows, or returns false if there is no picture for it.</summary>
    public bool RenderScreen(int width, int nesLeft)
    {
        if (!_console.Ppu.FrameHasBackground || FindPicture(_console.CpuMemory) is not { } picture)
        {
            return false;
        }

        SetSize(width);
        _nesLeft = nesLeft;
        _frame++;
        Array.Clear(_content);
        picture.Colors.CopyTo(_colors, 0);
        Array.Fill(_pixels, _colors[0]);

        if (picture.Pieces != null)
        {
            DrawPieces(picture);
            FillSides(picture);

            if (IsSelect(picture))
            {
                WidenStage();
            }

            DrawText(picture);
            return true;
        }

        var left = nesLeft - ((picture.Width - 32) * 4);

        for (var row = 0; row < 30; row++)
        {
            for (var x = left - (((left + 7) >> 3) * 8); x < width; x += 8)
            {
                var column = (x - left) >> 3;

                if (picture.Curtain && column is >= 3 and < 29)
                {
                    DrawScreenCell(picture.Cells[(row * 32) + column], x, row * 8);
                }
                else if (picture.Curtain)
                {
                    // The curtain goes on to the sides, and so do the diamonds above and below it.
                    var from = row is >= 2 and < 28 ? (column < 1 ? 3 : 28) : 5 + (((column - 5) % 4) + 4) % 4;
                    DrawScreenCell(picture.Cells[(row * 32) + from], x, row * 8);
                }
                else
                {
                    DrawScreenCell(picture.Cells[(row * picture.Width) + Math.Clamp(column, 0, picture.Width - 1)], x, row * 8);
                }
            }
        }

        if (picture.Curtain)
        {
            DrawCurtainFrame(picture);

            if (_width > 256 && IsSelect(picture))
            {
                Curtains.Draw(_pixels, _width, _nesLeft);
            }
        }

        if (Style != Styles.Advance && IsSelect(picture))
        {
            foreach (var character in Skins.Figures)
            {
                DrawFigure(character);
            }
        }

        DrawText(picture);

        if (picture == _pack.Pictures[StylePack.BonusPicture])
        {
            DrawWheels();
        }

        return true;
    }

    /// <summary>A character who can be chosen, with another look than in the game.</summary>
    private void DrawFigure(int character)
    {
        if (Skins.Of(character) < 0)
        {
            return;
        }

        var left = _nesLeft + Skins.FigureLeft(character);
        var lit = false;

        for (var y = Skins.FigureTop; y < Skins.FigureBottom; y++)
        {
            for (var x = left; x < left + Skins.FigureWidth; x++)
            {
                // The others are grey.
                var rgb = _pixels[(y * _width) + x];
                lit |= (rgb & 255) != ((rgb >> 8) & 255);
                _pixels[(y * _width) + x] = 255 << 24;
            }
        }

        var art = Skins.Figure(Style, character, lit);

        for (var i = 0; i < art.Length; i++)
        {
            if (art[i] != 0)
            {
                _pixels[((Skins.FigureTop + (i / Skins.Size)) * _width) + left - ((Skins.Size - Skins.FigureWidth) / 2) + (i % Skins.Size)] = art[i];
            }
        }
    }

    // On the stage of Advance: the colors of who is there and of their name, and where that is
    private const int StageToad = 288, StagePrincess = 304, StageName = 384, NameTop = 177;

    /// <summary>Draws somebody on the stage who has another look, at the first of their pieces. Returns whether it is one of them.</summary>
    private bool DrawOnStage(StylePack.Picture picture, int color, ref int drawn)
    {
        var character = color == StageToad ? 2 : color == StagePrincess ? 1 : 0;

        if (Skins.Of(character) < 0 || !IsSelect(picture))
        {
            return false;
        }

        if ((drawn & (1 << character)) != 0)
        {
            return true;
        }

        drawn |= 1 << character;
        var pieces = picture.Pieces.Where(p => p.Cell.Color == color).ToList();
        var left = _nesLeft + ((pieces.Min(p => p.X) + pieces.Max(p => p.X) + 8 - Skins.StageSize) / 2);
        var top = pieces.Max(p => p.Y) + 8 - Skins.StageSize;
        var art = Skins.Stage(character);

        for (var i = 0; i < art.Length; i++)
        {
            var (across, down) = (left + (i % Skins.StageSize), top + (i / Skins.StageSize));

            if (art[i] != 0 && across >= 0 && across < _width && down is >= 0 and < 240)
            {
                _pixels[(down * _width) + across] = art[i];
                _content[(down * _width) + across] = Light;
            }
        }

        return true;
    }

    private (int X, int Y, StylePack.Cell Cell, bool Clear, bool Below)[] _toadette;

    /// <summary>The pieces of the picture where the princess is chosen, with the other name, out of the letters of TOAD and PEACH.</summary>
    private (int X, int Y, StylePack.Cell Cell, bool Clear, bool Below)[] WithToadette()
    {
        if (_toadette == null)
        {
            var princess = _pack.Pictures[StylePack.SelectPicture + 1].Pieces;
            var letters = _pack.Pictures[StylePack.SelectPicture + 2].Pieces.Where(IsName).OrderBy(p => p.X).ToList();
            letters.Add(princess.Where(IsName).OrderBy(p => p.X).ElementAt(1));
            var pieces = princess.Where(p => !IsName(p)).ToList();
            var x = 116 - (4 * 8);

            foreach (var letter in "01234004")
            {
                pieces.Add(letters[letter - '0'] with { X = x });
                x += 8;
            }

            _toadette = pieces.ToArray();
        }

        return _toadette;
    }

    private static bool IsName((int X, int Y, StylePack.Cell Cell, bool Clear, bool Below) piece) => piece.Cell.Color == StageName && piece.Y == NameTop;

    /// <summary>A screen of the Advance game, whose layers shine through each other.</summary>
    private void DrawPieces(StylePack.Picture picture)
    {
        var wheels = picture == _pack.Pictures[StylePack.BonusPicture];

        var pieces = Skins.Toadette && picture == _pack.Pictures[StylePack.SelectPicture + 1] ? WithToadette() : picture.Pieces;
        var drawn = 0;

        foreach (var (x, y, cell, clear, below) in pieces)
        {
            if (DrawOnStage(picture, cell.Color, ref drawn))
            {
                continue;
            }

            // The glass of the wheels is in front of what is on them.
            if (clear && wheels)
            {
                DrawWheels();
                wheels = false;
            }

            var tile = _pack.Tiles[cell.Tile];

            for (var i = 0; i < 64; i++)
            {
                var color = tile[(cell.FlipY ? 56 - (i & 56) : i & 56) + (cell.FlipX ? 7 - (i & 7) : i & 7)];
                var across = _nesLeft + x + (i & 7);
                var down = y + (i >> 3);

                if (color == 0 || across < 0 || across >= _width || down is < 0 or >= 240)
                {
                    continue;
                }

                var at = (down * _width) + across;
                var rgb = _colors[cell.Color + color];

                if (clear && _content[at] == Light)
                {
                    rgb = Mix(rgb, picture.ClearShare, _pixels[at], picture.BelowShare);
                }

                _pixels[at] = rgb;
                _content[at] = below ? Light : Level;
            }
        }
    }

    /// <summary>The pictures are as wide as 16:9. On a wider screen, such as a phone's, their sides are mirrored outwards.</summary>
    private void FillSides(StylePack.Picture picture)
    {
        var from = Math.Max(0, _nesLeft + picture.Pieces.Min(p => p.X));
        var to = Math.Min(_width, _nesLeft + picture.Pieces.Max(p => p.X) + 8);

        for (var y = 0; y < 240; y++)
        {
            var line = _pixels.AsSpan(y * _width, _width);

            for (var x = from - 1; x >= 0; x--)
            {
                line[x] = line[Math.Min((2 * from) - 1 - x, to - 1)];
            }

            for (var x = to; x < _width; x++)
            {
                line[x] = line[Math.Max((2 * to) - 1 - x, from)];
            }
        }
    }

    private Curtains<int> _curtains;

    // Nothing else around them is without any blue.
    private static bool IsCurtain(int rgb) => ((rgb >> 16) & 255) == 0 && (rgb & 255) > 60;

    private Curtains<int> Curtains
    {
        get
        {
            static int Red(int red) => red | (255 << 24);
            static bool IsGold(int rgb) => ((rgb >> 8) & 255) > 90;

            return _curtains ??= Style == Styles.Advance
                ? new(Style, new[] { Red(0x6B), Red(0x84), Red(0x9C), Red(0xB5), Red(0xCE) }, Red(0xFF), IsGold, IsCurtain)
                : new(Style, new[] { Red(0x42), Red(0x5A), Red(0x7B), Red(0x9C), Red(0xBD) }, Red(0xFF), IsGold, IsCurtain);
        }
    }

    private bool IsSelect(StylePack.Picture picture) => Array.IndexOf(_pack.Pictures, picture) is >= StylePack.SelectPicture and < StylePack.SelectPicture + 4;

    // Of the stage of Advance: under its roof, where its floor ends, the bar
    // there, and how wide the posts at its sides are, the last with their foot
    private const int StageTop = 56, StageBottom = 177, BarBottom = 185, MasksTop = 38, MaskSpace = 32, Post = 8, Foot = 16;

    /// <summary>The stage of Advance goes on to the edges of the view, with its posts there and more of its curtains.</summary>
    private void WidenStage()
    {
        if (_nesLeft <= 0)
        {
            return;
        }

        var right = _width - _nesLeft - 256;
        var grass = _pixels[(238 * _width) + _nesLeft + 64];

        for (var y = MasksTop; y < 240; y++)
        {
            var line = y * _width;
            var foot = y is >= StageBottom and < BarBottom ? Foot : Post;

            // From the outside in: at the left, and the same in a mirror at the right
            for (var side = 0; side < 2; side++)
            {
                var space = side == 0 ? _nesLeft : right;
                int At(int x) => line + (side == 0 ? x : _width - 1 - x);

                if (y < StageTop)
                {
                    for (var x = space + 15; x >= 0; x--)
                    {
                        _pixels[At(x)] = _pixels[At(x + MaskSpace)];
                    }

                    continue;
                }

                for (var x = 0; x < foot; x++)
                {
                    _pixels[At(x)] = _pixels[At(space + 8 + x)];
                }

                // The top of the post is in front of the curtain.
                for (var x = space + 22; y < StageTop + 8 && x >= space + 16; x--)
                {
                    if (!IsCurtain(_pixels[At(x)]))
                    {
                        _pixels[At(x)] = _pixels[At(x + 1)];
                    }
                }

                for (var x = foot; y >= StageBottom && x < space + (y < BarBottom ? 24 : 16); x++)
                {
                    _pixels[At(x)] = y < BarBottom ? _pixels[At(space + 24)] : grass;
                }
            }
        }

        Curtains.Draw(_pixels, _width, _nesLeft);
    }

    private static int Mix(int rgb, int share, int under, int underShare)
    {
        int Part(int shift) => Math.Min(((((rgb >> shift) & 255) * share) + (((under >> shift) & 255) * underShare)) >> 4, 255) << shift;
        return Part(0) | Part(8) | Part(16) | (255 << 24);
    }

    private void DrawScreenCell(StylePack.Cell cell, int x, int y)
    {
        if (!cell.IsEmpty)
        {
            DrawCell(null, cell, x, y, Level, false);
        }
    }

    // Moves the diamonds at the sides out to the edges of the view.
    private void DrawCurtainFrame(StylePack.Picture picture)
    {
        for (var row = 2; row < 28; row++)
        {
            for (var column = 1; column < 3 && _nesLeft > 0; column++)
            {
                DrawScreenCell(picture.Cells[(row * 32) + 3], _nesLeft + (column * 8), row * 8);
                DrawScreenCell(picture.Cells[(row * 32) + 28], _nesLeft + 224 + (column * 8), row * 8);
            }

            for (var i = 0; i < 2; i++)
            {
                DrawScreenCell(picture.Cells[(row * 32) + 1 + i], i * 8, row * 8);
                DrawScreenCell(picture.Cells[(row * 32) + 29 + i], _width - 16 + (i * 8), row * 8);
            }
        }
    }

    private void DrawText(StylePack.Picture picture)
    {
        if (ForMenu)
        {
            return;
        }

        for (var row = 0; row < 30; row++)
        {
            // The words of Warp are where those of the story are.
            if (picture.Rows[row] == 255)
            {
                continue;
            }

            for (var column = 4; column < 28; column++)
            {
                var sign = Letter(row, column);
                var cell = sign switch
                {
                    CursorSign when picture == _pack.Pictures[StylePack.GameOverPicture] => _pack.Cursor,
                    Dot => _pack.Font[SmallDot],
                    >= FirstSign and < FirstSign + 42 => _pack.Font[sign - FirstSign],
                    _ => new StylePack.Cell(StylePack.Empty),
                };

                DrawScreenCell(cell, _nesLeft + (column * 8), picture.Rows[row] * 8);
            }
        }
    }

    private void DrawWheels()
    {
        for (var wheel = 0; wheel < 3; wheel++)
        {
            var symbol = (_console.Ppu.FrameOam[((FirstWheelSprite + (wheel * 2)) * 4) + 1]) switch
            {
                0x01 => 0,
                0x05 => 1,
                0x09 => 2,
                0x0B => 3,
                _ => -1,
            };

            for (var i = 0; symbol >= 0 && i < 16; i++)
            {
                DrawCell(null, _pack.Wheels[(symbol * 16) + i], _nesLeft + WheelsLeft + (wheel * WheelSpace) + ((i & 3) * 8), WheelsTop + ((i >> 2) * 8), Light, false);
            }
        }
    }
}
