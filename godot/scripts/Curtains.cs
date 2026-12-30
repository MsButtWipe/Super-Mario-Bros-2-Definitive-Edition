using System;
using System.Runtime.InteropServices;

namespace Smb2Godot;

/// <summary>
/// Draws the rest of the curtains of the character select, which the original
/// screens cut off at their sides: the valance goes on in arcs, the drapes that
/// are tied up get their outer half, and behind them hangs another curtain.
/// </summary>
public sealed class Curtains<T> where T : struct
{
    private readonly int _top, _bottom, _start, _valanceTurn, _drapeTurn, _ribbonTop, _ribbonBottom, _edge;
    private readonly int[] _valance, _drape;
    private readonly int _drapeTop;
    private readonly T[] _folds;
    private readonly T _plain;
    private readonly Func<T, bool> _isGold, _isCurtain;
    private readonly float _shade;

    /// <summary>Everything is in pixels of the original screen, for its left side; the right one is the same in a mirror.</summary>
    /// <param name="style">Which version of the game the screen is from.</param>
    /// <param name="folds">The colors of the curtain at the back, from dark to light.</param>
    /// <param name="plain">The color of the drapes.</param>
    /// <param name="isGold">Whether something is a part of the ribbon.</param>
    /// <param name="isCurtain">Whether it is a part of the curtains, with their gold.</param>
    public Curtains(int style, T[] folds, T plain, Func<T, bool> isGold, Func<T, bool> isCurtain)
    {
        (_folds, _plain, _isGold, _isCurtain) = (folds, plain, isGold, isCurtain);
        _shade = style == Styles.Classic ? 0.03f : 0.1f; // the NES has too few colors for more

        (_top, _bottom, _start, _valanceTurn, _drapeTurn, _ribbonTop, _ribbonBottom, _drapeTop, _edge) = style switch
        {
            Styles.Classic => (16, 224, 16, 31, 44, 64, 108, 62, 16),
            Styles.AllStars => (16, 224, 24, 47, 60, 56, 100, 56, 16),
            _ => (56, 177, 16, 31, 52, 88, 126, 88, 8),
        };

        _valance = style == Styles.Classic ? ClassicValance : Array.ConvertAll(RemakeValance, y => y + (style == Styles.Advance ? 32 : 0));
        _drape = style == Styles.Classic ? ClassicDrape : RemakeDrape;
    }

    // Down to where the valance goes, for every second column from 16 to the middle
    private static readonly int[] ClassicValance =
    {
        63, 63, 63, 62, 62, 61, 61, 60, 60, 59, 58, 57, 56, 55, 54, 52, 50, 49, 48, 45, 44, 42, 39, 36, 33, 28, 24, 32, 34,
        35, 36, 37, 38, 38, 39, 39, 40, 41, 41, 42, 42, 43, 43, 43, 44, 44, 44, 44, 45, 45, 45, 46, 46, 46, 46, 46, 46,
    };

    private static readonly int[] RemakeValance =
    {
        55, 55, 55, 55, 55, 55, 55, 54, 54, 53, 53, 52, 52, 51, 50, 49, 49, 48, 46, 44, 42, 41, 39, 37, 33, 28, 28, 32, 34,
        35, 36, 37, 38, 38, 39, 39, 40, 41, 41, 42, 42, 43, 43, 43, 44, 44, 44, 44, 45, 45, 45, 46, 46, 46, 46, 46, 46,
    };

    // The first column beside the drape, for every fourth line
    private static readonly int[] ClassicDrape =
    {
        31, 33, 35, 36, 37, 38, 39, 40, 40, 41, 41, 42, 42, 42, 43, 43, 43, 44, 44, 40, 40,
        40, 41, 41, 41, 41, 41, 40, 40, 39, 38, 38, 38, 39, 39, 40, 40, 40, 40, 39, 39,
    };

    private static readonly int[] RemakeDrape =
    {
        40, 42, 44, 45, 46, 47, 48, 48, 48, 48, 49, 50, 50, 50, 51, 51, 52, 49, 47, 46, 46, 46,
        46, 47, 48, 48, 48, 48, 47, 46, 46, 46, 46, 46, 46, 45, 45, 45, 45, 45, 45, 45,
    };

    // The widths of the folds, one after the other
    private static readonly int[] Widths = { 13, 9, 15, 11, 8, 14, 10, 12 };

    /// <summary>Draws both sides of a picture in which the original screen starts at the given column.</summary>
    public void Draw(T[] picture, int width, int left)
    {
        if (_width != width || _left != left)
        {
            (_width, _left) = (width, left);
            _drawn = new T[width * _bottom];
            _madeFrom = new T[256 * _bottom];
            _known = new bool[_bottom];
        }

        var (ends, begins) = (left + _start, width - (width - left - 256 + _start));

        for (var y = _top; y < _bottom; y++)
        {
            // A line is only made from the same line of the original part. It stays the same most of the time.
            var line = picture.AsSpan(y * width, width);
            var drawn = _drawn.AsSpan(y * width, width);
            var original = line.Slice(left, 256);
            var before = _madeFrom.AsSpan(y * 256, 256);

            if (!_known[y] || !MemoryMarshal.AsBytes(original).SequenceEqual(MemoryMarshal.AsBytes(before)))
            {
                original.CopyTo(before);
                _known[y] = true;

                for (var x = _edge; x < ends; x++)
                {
                    drawn[x] = At(picture, width, left, x - left, y, false);
                }

                for (var x = _edge; x < width - begins; x++)
                {
                    drawn[width - 1 - x] = At(picture, width, left, x - (width - left - 256), y, true);
                }
            }

            if (ends > _edge)
            {
                drawn[_edge..ends].CopyTo(line[_edge..]);
            }

            if (width - _edge > begins)
            {
                drawn[begins..(width - _edge)].CopyTo(line[begins..]);
            }
        }
    }

    private int _width, _left;
    private T[] _drawn, _madeFrom;
    private bool[] _known;

    private static T Original(T[] picture, int width, int left, int x, int y, bool right)
    {
        return picture[(y * width) + left + (right ? 255 - x : x)];
    }

    private int ValanceEnd(int x)
    {
        x = _valanceTurn - x;
        x = x > 127 ? 255 - x : x;
        return _valance[Math.Clamp((x - 16) >> 1, 0, _valance.Length - 1)];
    }

    private int DrapeEnd(int y) => _drapeTurn - _drape[Math.Clamp((y - _drapeTop) >> 2, 0, _drape.Length - 1)];

    private T At(T[] picture, int width, int left, int x, int y, bool right)
    {
        var end = ValanceEnd(x);

        if (y <= end && _valanceTurn - x < 256 - _start)
        {
            var color = Original(picture, width, left, _valanceTurn - x, y, right);

            if (_isCurtain(color))
            {
                return color;
            }
        }

        var drape = DrapeEnd(y);

        if (x > drape && y >= _drapeTop)
        {
            var color = Original(picture, width, left, _drapeTurn - x, y, right);

            if (_isCurtain(color))
            {
                return y >= _ribbonTop && y < _ribbonBottom && _isGold(color) ? _plain : color;
            }
        }

        return Fold(x, y, y - end, drape - x);
    }

    // The back never changes, so each of its pixels is only worked out once.
    private readonly T[] _back = new T[1024 * 256];
    private readonly bool[] _backKnown = new bool[1024 * 256];

    private T Fold(int x, int y, int below, int beside)
    {
        var at = ((400 - x) << 8) + y;

        if (at < 0 || at >= _back.Length)
        {
            return MakeFold(x, y, below, beside);
        }

        if (!_backKnown[at])
        {
            _back[at] = MakeFold(x, y, below, beside);
            _backKnown[at] = true;
        }

        return _back[at];
    }

    // The curtain at the back is darker where the others keep the light from it.
    private T MakeFold(int x, int y, int below, int beside)
    {
        var place = 400 - x;
        var fold = 0;

        while (place >= Widths[fold])
        {
            place -= Widths[fold];
            fold = (fold + 1) % Widths.Length;
        }

        // From a sharp crease it gets lighter, and then slowly darker again.
        var across = (place + 0.5f) / Widths[fold];
        var light = across < 0.35f ? across / 0.35f : 1 - ((across - 0.35f) / 0.65f * 0.85f);
        light -= Math.Max(0, 10 - below) * 0.7f * _shade;
        light -= Math.Max(0, 6 - beside) * _shade;

        var steps = Math.Clamp(light, 0, 0.99f) * (_folds.Length - 1);
        var step = (int)steps;
        var mixed = steps - step;

        // Between two colors every other pixel has the next one.
        return _folds[mixed > 0.66f || (mixed > 0.33f && ((x + y) & 1) == 0) ? step + 1 : step];
    }
}
