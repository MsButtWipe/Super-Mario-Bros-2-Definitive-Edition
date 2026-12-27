using Godot;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// Whoever is in a portal. The picture is made once with everybody and once
/// without: what is different where they are is what they look like. So this
/// works for every style.
/// </summary>
public sealed partial class WideRenderer
{
    private byte[] _with = Array.Empty<byte>(), _shown = Array.Empty<byte>();
    private bool _noSprites; // only the level is drawn

    private void ShowInPortals(int extra)
    {
        var bodies = new List<InPortal>();

        foreach (var sprite in _console.Ppu.FrameExtra)
        {
            if (sprite.Note is InPortal body)
            {
                bodies.Add(body);
            }
        }

        if (bodies.Count == 0 || !_console.Ppu.FrameHasSprites)
        {
            return;
        }

        _with = (byte[])_pixels.Clone();
        _shown = (byte[])_pixels.Clone();
        DrawWithoutSprites(extra);

        foreach (var body in bodies)
        {
            ShowInPortal(body);
        }

        Buffer.BlockCopy(_shown, 0, _pixels, 0, _pixels.Length);
    }

    private void DrawWithoutSprites(int extra)
    {
        if (Style != null)
        {
            Style.HideSprites = true;
            RenderStyled(extra);
            Style.HideSprites = false;
            Buffer.BlockCopy(Style.Pixels, 0, _pixels, 0, _pixels.Length);
            return;
        }

        _noSprites = true;
        RenderLevel(extra);
        _noSprites = false;

        for (var i = 0; i < _row.Length; i++)
        {
            Buffer.BlockCopy(_rgba, (_row[i] & 0x3F) * 4, _pixels, i * 4, 4);
        }

        if (Shadows)
        {
            DrawShadows(true, true);
        }
    }

    private void ShowInPortal(InPortal body)
    {
        var (left, top) = ((int)MathF.Round(body.Box.Position.X) + NesLeft, (int)MathF.Round(body.Box.Position.Y));
        var (width, height) = ((int)body.Box.Size.X, (int)body.Box.Size.Y);
        var look = new int[width * height];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (left + x < 0 || left + x >= _width || top + y is < 0 or >= 240)
                {
                    continue;
                }

                var at = (((top + y) * _width) + left + x) * 4;
                var color = BitConverter.ToInt32(_with, at);

                if (color != BitConverter.ToInt32(_pixels, at))
                {
                    look[(y * width) + x] = color;
                    Buffer.BlockCopy(_pixels, at, _shown, at, 4);
                }
            }
        }

        var shift = new Vector2(NesLeft, 0);
        Turn(look, width, height, new Vector2(left + (width / 2f), top + (height / 2f)), body.Angle, false, body.Edge + shift, body.Normal);

        if (body.HasOther)
        {
            Turn(look, width, height, body.OtherMiddle + shift, body.OtherAngle, body.OtherFlips, body.OtherEdge + shift, body.OtherNormal);
        }
    }

    /// <summary>Draws a turned picture around a place, as far as it is in front of a wall.</summary>
    private void Turn(int[] look, int width, int height, Vector2 middle, float angle, bool flips, Vector2 edge, Vector2 normal)
    {
        var reach = (int)MathF.Ceiling(MathF.Sqrt((width * width) + (height * height)) / 2) + 1;

        for (var y = Math.Max(0, (int)middle.Y - reach); y < Math.Min(240, middle.Y + reach); y++)
        {
            for (var x = Math.Max(0, (int)middle.X - reach); x < Math.Min(_width, middle.X + reach); x++)
            {
                var place = new Vector2(x + 0.5f, y + 0.5f);

                if (normal != Vector2.Zero && (place - edge).Dot(normal) <= 0)
                {
                    continue;
                }

                var from = (place - middle).Rotated(-angle);
                var fromX = (int)MathF.Floor((flips ? -from.X : from.X) + (width / 2f) + 0.001f);
                var fromY = (int)MathF.Floor(from.Y + (height / 2f) + 0.001f);

                if (fromX >= 0 && fromX < width && fromY >= 0 && fromY < height && look[(fromY * width) + fromX] is var color and not 0)
                {
                    BitConverter.TryWriteBytes(_shown.AsSpan(((y * _width) + x) * 4), color);
                }
            }
        }
    }
}
