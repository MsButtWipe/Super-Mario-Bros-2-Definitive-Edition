using Godot;
using Nescafe;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// The picture while everyone has their own view: each is drawn from the map of
/// the area, wherever the game's own camera is, and then they are put together.
/// </summary>
public sealed partial class WideRenderer
{
    private byte[] _together = Array.Empty<byte>();
    private readonly Dictionary<ImageTexture, byte[]> _pictures = new();
    private readonly List<ExtraSprite> _viewSprites = new();
    private int _down;

    /// <summary>Set while players may have their own views.</summary>
    public SplitScreen Split { get; set; }

    /// <summary>Whether the hearts stay where they are on the NES.</summary>
    public bool Centered { get; set; }

    /// <summary>The views of the picture that is shown, or null for the usual one.</summary>
    public SplitFrame PartsShown { get; private set; }

    /// <summary>Finds a picture that is added to the level, by its name.</summary>
    public Func<string, ImageTexture> FindPicture { get; set; }

    private bool RenderViews()
    {
        SplitFrame frame = null;

        foreach (var sprite in _console.Ppu.FrameExtra)
        {
            frame = sprite.Note as SplitFrame ?? frame;
        }

        // On the way to another area the game sometimes shows a picture without its sprites.
        if (frame == null && Split.Active)
        {
            frame = PartsShown;
        }

        if (frame == null)
        {
            return false;
        }

        var ram = _console.CpuMemory;
        var sub = ram.Read(InSubspaceOrJar);
        var kind = sub == 2 && !TallLevel.IsTall(ram) ? SplitScreen.Subspace : WideLevel.IsWide(ram) ? SplitScreen.Wide : SplitScreen.Tall;

        // The map already is that of the next area, but the sprites are still from this one.
        if (kind != frame.Kind || (Style != null && !Style.Knows(ram)))
        {
            return PartsShown != null && Texture != null;
        }

        var scale = 1 / frame.Zoom;
        var (width, height) = ((int)Math.Round(frame.Size.X * scale), (int)Math.Round(frame.Size.Y * scale));

        if (_together.Length != width * height * 4)
        {
            _together = new byte[width * height * 4];
        }

        for (var i = 0; i < frame.Views.Length; i++)
        {
            var from = RenderView(frame, frame.Views[i]);
            Copy(frame, i, from, width, height, scale);
        }

        DrawLines(frame, width, height, scale);
        Show(_together, width, height);
        PartsShown = frame;
        return true;
    }

    /// <summary>Draws the part of the area a view shows. Returns the first line of it.</summary>
    private int RenderView(SplitFrame frame, PartView view)
    {
        var ram = _console.CpuMemory;
        var (left, top) = (view.Area.Position.X, frame.Kind == SplitScreen.Tall ? view.Area.Position.Y : 0);
        EnsureSize(view.Area.Size.X);
        NesLeft = frame.CameraX - left;
        _down = frame.CameraY - top;
        PickSprites(frame, view, frame.Kind == SplitScreen.Tall ? 0 : view.Area.Position.Y);

        // Where things are in the map
        Func<int, int, StyleRenderer.Place> placeAt;
        var jar = ram.Read(InSubspaceOrJar) == 1;
        var levelWidth = WideLevel.LevelWidth(ram);
        var tall = frame.Kind == SplitScreen.Tall;

        if (frame.Kind == SplitScreen.Wide)
        {
            placeAt = (column, row) =>
            {
                column = Math.Clamp(column, 0, (levelWidth / 16) - 1);
                var place = (column / 16 * PageSize) + (row * 16) + (column & 15);
                return new StyleRenderer.Place(ram.Read((ushort)(LevelMap + place)), place);
            };
        }
        else if (tall)
        {
            left -= frame.CameraX;
            placeAt = (column, row) =>
            {
                var page = jar ? 10 : Math.Clamp(row / 15, 0, 9);
                var line = Mod(row, 15);
                var place = column is < 0 or > 15 ? -1 : ((jar ? 0 : page) * PageSize) + (line * 16) + column;
                return new StyleRenderer.Place(TallLevel.Tile(ram, page, line, column), place);
            };
        }
        else
        {
            left -= frame.CameraX;
            placeAt = SubspacePlace(ram);
        }

        top += frame.Shake;

        if (Style != null)
        {
            Style.Down = _down;
            Style.Extra = _viewSprites;
            Style.Render(_width, NesLeft, left, top, tall, placeAt);
            Style.Down = 0;
            Style.Extra = null;
            Buffer.BlockCopy(Style.Pixels, 0, _pixels, 0, _pixels.Length);
        }
        else
        {
            Array.Clear(_content);
            PrepareScenery(left, top);

            // Subspace is mirrored by the game itself here, block by block.
            DrawMap(frame.Kind == SplitScreen.Subspace
                ? (column, row) => TallLevel.Tile(ram, TallLevel.JarPage, row, column)
                : (column, row) => placeAt(column, row).Block, left, 0, _width, top, tall);

            if (_console.Ppu.FrameHasSprites)
            {
                DrawSideSprites(_viewSprites);
            }

            for (var i = 0; i < _row.Length; i++)
            {
                Buffer.BlockCopy(_rgba, (_row[i] & 0x3F) * 4, _pixels, i * 4, 4);
            }

            if (Shadows)
            {
                DrawShadows(true, true);
            }
        }

        DrawPictures();
        _down = 0;
        return tall ? 0 : view.Area.Position.Y;
    }

    /// <summary>The sprites this view shows: of the hearts only those of its own players, at its edge.</summary>
    private void PickSprites(SplitFrame frame, PartView view, int from)
    {
        _viewSprites.Clear();
        var edge = Centered ? Math.Max(0, (view.Area.Size.X - 256) / 2) : 0;

        foreach (var sprite in _console.Ppu.FrameExtra)
        {
            if (sprite.Hud == 0)
            {
                _viewSprites.Add(sprite);
                continue;
            }

            // With only a line between them, the views share the edge of the picture and everyone's hearts.
            var place = frame.Blended ? sprite.Hud - 1 : Array.IndexOf(view.Players, sprite.Hud - 1);

            if (place >= 0)
            {
                _viewSprites.Add(sprite with { X = edge + 16 + (place * 12) - NesLeft, Lift = from - _down });
            }
        }
    }

    /// <summary>What the port adds to the level, which is drawn over the usual picture later.</summary>
    private void DrawPictures()
    {
        foreach (var sprite in _console.Ppu.FrameExtra)
        {
            if (sprite.Note is not Picture picture || FindPicture?.Invoke(picture.Name) is not { } texture)
            {
                continue;
            }

            var (width, height) = (texture.GetWidth(), texture.GetHeight());

            if (!_pictures.TryGetValue(texture, out var data))
            {
                var image = texture.GetImage();
                image.Convert(Image.Format.Rgba8);
                _pictures[texture] = data = image.GetData();
            }

            var flash = picture.Flash && Engine.GetFramesDrawn() / 3 % 2 == 0;

            for (var y = 0; y < height; y++)
            {
                var down = picture.Y + y + _down;

                for (var x = 0; x < width && down is >= 0 and < 240; x++)
                {
                    var across = NesLeft + picture.X + x;
                    var at = (((picture.Down ? height - 1 - y : y) * width) + (picture.Flip ? width - 1 - x : x)) * 4;

                    if (across < 0 || across >= _width || data[at + 3] < 128)
                    {
                        continue;
                    }

                    var to = ((down * _width) + across) * 4;
                    _pixels[to] = data[at];
                    _pixels[to + 1] = (byte)(flash ? data[at + 1] * 2 / 5 : data[at + 1]);
                    _pixels[to + 2] = (byte)(flash ? data[at + 2] * 2 / 5 : data[at + 2]);
                }
            }
        }
    }

    private void Copy(SplitFrame frame, int number, int from, int width, int height, float scale)
    {
        var view = frame.Views[number];
        var (atX, atY) = ((int)Math.Round(view.Place.Position.X * scale), (int)Math.Round(view.Place.Position.Y * scale));
        var (across, down) = (Math.Min(_width, width - atX), Math.Min(view.Area.Size.Y, height - atY));

        for (var y = 0; y < down && from + y < 240; y++)
        {
            var (start, end) = (0, across);

            if (frame.HasLine)
            {
                // The line crosses each row once: everything before or after it is this view's.
                (start, end) = Part(frame, number, y, across);
            }

            if (end > start)
            {
                Buffer.BlockCopy(_pixels, (((from + y) * _width) + start) * 4, _together, (((atY + y) * width) + atX + start) * 4, (end - start) * 4);
            }
        }
    }

    private static (int From, int To) Part(SplitFrame frame, int number, int y, int width)
    {
        var rest = (y + 0.5f - frame.Point.Y) * frame.Way.Y;

        if (Math.Abs(frame.Way.X) < 0.0001f)
        {
            return rest < 0 == (number == 0) ? (0, width) : (0, 0);
        }

        var cross = Math.Clamp((int)Math.Round(frame.Point.X - (rest / frame.Way.X)), 0, width);
        return frame.Way.X > 0 == (number == 0) ? (0, cross) : (cross, width);
    }

    private void DrawLines(SplitFrame frame, int width, int height, float scale)
    {
        // Many levels have a black sky in the Classic look, where a black line would not be seen.
        var color = Style == null && (_console.Ppu.FramePalette[0] & 0x3F) is (0x0D or 0x0E or 0x0F or 0x1D) ? unchecked((int)0xFF747474) : 255 << 24;
        void Black(int x, int y) => BitConverter.TryWriteBytes(_together.AsSpan(((y * width) + x) * 4, 4), color);

        void Fill(float fromX, float fromY, float toX, float toY)
        {
            for (var y = Math.Max(0, (int)Math.Round(fromY)); y < Math.Min(height, (int)Math.Round(toY)); y++)
            {
                for (var x = Math.Max(0, (int)Math.Round(fromX)); x < Math.Min(width, (int)Math.Round(toX)); x++)
                {
                    Black(x, y);
                }
            }
        }

        if (frame.HasLine)
        {
            var line = Math.Max(frame.Line, 0.71f); // thinner, it would have gaps

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (Math.Abs((new Vector2(x + 0.5f, y + 0.5f) - frame.Point).Dot(frame.Way)) < line)
                    {
                        Black(x, y);
                    }
                }
            }

            return;
        }

        if (frame.Views.Length < 2)
        {
            return;
        }

        var thick = SplitScreen.LineWidth * scale / 2;

        var part = frame.Views[0].Place.Size * scale;
        var (columns, rows) = ((int)Math.Round(width / part.X), (int)Math.Round(height / part.Y));

        for (var i = 1; i < columns; i++)
        {
            Fill((part.X * i) - thick, 0, (part.X * i) + thick, height);
        }

        for (var i = 1; i < rows; i++)
        {
            Fill(0, (part.Y * i) - thick, width, (part.Y * i) + thick);
        }

        // With three players, for example, there is nobody in the last quarter.
        color = 255 << 24;

        for (var i = frame.Views.Length; i < columns * rows; i++)
        {
            var (x, y) = (i % columns, i / columns);
            Fill((part.X * x) + (x > 0 ? thick : 0), (part.Y * y) + thick, x == columns - 1 ? width : (part.X * (x + 1)) - thick, y == rows - 1 ? height : (part.Y * (y + 1)) - thick);
        }
    }
}
