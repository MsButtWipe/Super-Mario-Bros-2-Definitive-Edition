using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Smb2Godot;

/// <summary>
/// A way through every level, for the computer players in races and the battle.
/// tools/level_routes made them. Places are the player's, as the game counts them.
/// </summary>
public sealed class LevelRoute
{
    public const int Walk = 0, Climb = -1, Rise = -2, Drop = -3, Door = -4, Wait = -5, Ride = -6, Fall = -7;

    private const string File = "res://styles/routes.json";

    /// <summary>To this place, from the one before, in so many seconds. Above 0, How is the height of a jump in pixels.</summary>
    public readonly record struct Point(int Area, int X, int Y, double Begins, double Takes, int How);

    /// <summary>Where someone is, which way they go and how.</summary>
    public readonly record struct Spot(int Area, double X, double Y, int Way, int How, bool Shown, bool Up);

    private static LevelRoute[] _all;

    private readonly List<Point> _points = new();

    public double Time { get; private set; }

    public static LevelRoute Of(int level) => (_all ??= Load())[level];

    private static LevelRoute[] Load()
    {
        using var json = JsonDocument.Parse(FileAccess.GetFileAsString(File));
        return json.RootElement.EnumerateArray().Select(parts =>
        {
            var route = new LevelRoute();

            foreach (var part in parts.EnumerateArray())
            {
                var numbers = part[1].EnumerateArray().Select(n => n.GetDouble()).ToArray();

                for (var i = 0; i < numbers.Length; i += 4)
                {
                    route._points.Add(new Point(part[0].GetInt32(), (int)numbers[i], (int)numbers[i + 1], route.Time, numbers[i + 2], (int)numbers[i + 3]));
                    route.Time += numbers[i + 2];
                }
            }

            return route;
        }).ToArray();
    }

    /// <summary>Where someone is after so many seconds.</summary>
    public Spot At(double seconds)
    {
        var (low, high) = (0, _points.Count - 1);

        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            (low, high) = _points[middle].Begins <= seconds ? (middle, high) : (low, middle - 1);
        }

        var to = _points[low];
        var from = low > 0 && _points[low - 1].Area == to.Area && to.How != Door ? _points[low - 1] : to;
        var share = Math.Clamp((seconds - to.Begins) / Math.Max(to.Takes, 0.01), 0, 1);
        var x = from.X + ((to.X - from.X) * share);
        var y = to.How switch
        {
            Rise => to.Y + ((from.Y - to.Y) * (1 - share) * (1 - share)),
            Drop => from.Y + ((to.Y - from.Y) * share * share),
            > 0 => Curve(from.Y, to.Y, to.How, share),
            Wait => from.Y - (24 * Math.Max(0, Math.Sin(share * to.Takes * 4))), // hopping around a boss
            _ => from.Y + ((to.Y - from.Y) * share),
        };
        var up = to.How > 0 ? share < 0.5 : to.How == Rise;
        return new Spot(to.Area, x, y, Math.Sign(to.X - from.X), to.How, true, up);
    }

    /// <summary>A jump that goes so many pixels higher than where it starts.</summary>
    private static double Curve(double from, double to, double height, double share)
    {
        var rise = from - to;
        height = Math.Max(height, rise + 1);
        var up = Math.Sqrt(height);
        var t = (share * (up + Math.Sqrt(Math.Max(height - rise, 0)))) - up;
        return from - (height - (t * t));
    }

    /// <summary>How far someone is, from 0 to 1, or as before if this isn't on the way.</summary>
    public double Progress(int area, double x, double y, double before)
    {
        var (best, found) = (double.MaxValue, before);

        for (var i = 1; i < _points.Count; i++)
        {
            var (from, to) = (_points[i - 1], _points[i]);

            if (to.Area != area || from.Area != area)
            {
                continue;
            }

            var (dx, dy) = ((double)(to.X - from.X), (double)(to.Y - from.Y));
            var length = (dx * dx) + (dy * dy);
            var share = length > 0 ? Math.Clamp((((x - from.X) * dx) + ((y - from.Y) * dy)) / length, 0, 1) : 1;
            var away = Math.Abs(from.X + (dx * share) - x) + Math.Abs(from.Y + (dy * share) - y);
            var here = (to.Begins + (to.Takes * share)) / Time;

            // Some areas are crossed twice.
            away += Math.Abs(here - before) * 200;

            if (away < best)
            {
                (best, found) = (away, here);
            }
        }

        return found;
    }
}
