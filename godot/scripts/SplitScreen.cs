using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// One player's part of the picture, or that of a few who are close together: where
/// it is, how large the level is in it, and what it shows of the level.
/// </summary>
public sealed record PartView(Rect2 Place, float Zoom, Rect2I Area, int[] Players)
{
    /// <summary>Where something in the level is in the picture.</summary>
    public Vector2 Seen(float x, float y) => Place.Position + (new Vector2(x - Area.Position.X, y - Area.Position.Y) * Zoom);
}

/// <summary>How the picture is made for one frame of the game, passed on with its sprites.</summary>
public sealed record SplitFrame(PartView[] Views, Vector2 Size, float Zoom, int Kind, int CameraX, int CameraY, int Shake, bool Blended, Vector2 Point, Vector2 Way, float Line)
{
    /// <summary>Whether two views share the picture, with a line that turns between them.</summary>
    public bool HasLine => Blended && Views.Length == 2;

    /// <summary>Which of the two views a point of the picture belongs to.</summary>
    public bool Shows(int view, Vector2 at) => !HasLine || ((at - Point).Dot(Way) < 0) == (view == 0);

    /// <summary>Everywhere something in the level can be seen: its place in the picture, and which view that is in.</summary>
    public IEnumerable<(Vector2 At, PartView View)> Seen(float x, float y, float slack = 0)
    {
        for (var i = 0; i < Views.Length; i++)
        {
            var at = Views[i].Seen(x, y);

            if (Views[i].Place.Grow(slack).HasPoint(at) && Shows(i, at))
            {
                yield return (at, Views[i]);
            }
        }
    }
}

/// <summary>What the views have to know about a player: the middle of their body, in the level.</summary>
public readonly record struct Seat(int X, int Y, bool Lost, bool OnGround);

/// <summary>
/// Gives the players on one device their own views of the level, just as in Super
/// Mario Bros. Definitive Edition. Static is always split: halves for two players,
/// quarters for three or four, and smaller parts for up to eight. Dynamic shares one picture while everyone is close.
/// Two groups that move apart get a dividing line that turns with the direction
/// between them, and the picture never jumps, because the views only drift apart as
/// far as they have to. Three or four players who are all in different places get
/// quarters there too.
/// </summary>
public sealed class SplitScreen
{
    public const int None = 0, Dynamic = 1, Static = 2;

    /// <summary>What kind of area it is: a wide one, a vertical one or a jar, or Subspace.</summary>
    public const int Wide = 0, Tall = 1, Subspace = 2;

    public const float LineWidth = 2;

    private const float WideShape = 1.6f;      // below this, two views next to each other would be too narrow
    private const float Narrow = 160;          // below this many pixels across, there are more rows instead
    private const float StackedZoom = 0.75f;   // with one view above the other
    private const float Together = 0.5f;       // how much of the picture everyone may take up before it splits
    private const float Glide = 10;            // pixels in a frame
    private const int Mourn = 90;              // frames until the view of a lost player moves to the others

    // Players this close share a view when someone else is far away. The larger one ends it.
    private static readonly Vector2 GroupNear = new(70, 90), GroupFar = new(96, 110);

    private Vector2[] _spots = Array.Empty<Vector2>();
    private int[] _lost = Array.Empty<int>();
    private List<int[]> _groups = new();
    private bool _fresh = true;

    /// <summary>The setting: None, Dynamic or Static.</summary>
    public int Style { get; set; }

    /// <summary>How large the picture is.</summary>
    public Vector2 Size { get; set; } = new(256, 240);

    /// <summary>
    /// Whether the views replace the game's camera now. Turned off in the middle of
    /// an area, that stays so with one view for all, as the game's own picture of
    /// the area no longer fits.
    /// </summary>
    public bool Active { get; private set; }

    public SplitFrame Frame { get; private set; }

    /// <summary>Whether everyone can go where they want.</summary>
    public bool Free => Active && Style != None;

    /// <summary>Whether the picture has more pixels than usual.</summary>
    public static bool IsFine(int style, int players, Vector2 size)
    {
        return style != None && (players > 2 || (style == Static && size.X < size.Y * WideShape));
    }

    /// <summary>The most a view shows of the level across.</summary>
    public int Widest(int players) => IsFine(Style, players, Size) && players <= 2 ? (int)Math.Round(Size.X / StackedZoom) : (int)Size.X;

    /// <summary>Everyone is somewhere else at once.</summary>
    public void Restart()
    {
        _fresh = true;
        _groups.Clear();

        if (Style == None)
        {
            Stop();
        }
    }

    public void Stop()
    {
        Active = false;
        Frame = null;
    }

    /// <summary>One frame of the game: moves the views along. The bounds are those of the area.</summary>
    public SplitFrame Step(IReadOnlyList<Seat> seats, int leader, Rect2I bounds, int kind, int cameraX, int cameraY, int shake)
    {
        Active |= Style != None;

        if (!Active)
        {
            return null;
        }

        if (_spots.Length != seats.Count)
        {
            _spots = new Vector2[seats.Count];
            _lost = new int[seats.Count];
            _fresh = true;
        }

        for (var i = 0; i < seats.Count; i++)
        {
            Follow(i, seats, leader);
        }

        _fresh = false;
        var everyone = Enumerable.Range(0, seats.Count).ToArray();
        _groups = Style switch
        {
            Static when seats.Count > 1 => everyone.Select(i => new[] { i }).ToList(),
            Dynamic => Group(everyone),
            _ => new List<int[]> { everyone },
        };

        var blended = _groups.Count < 2 || (Style != Static && _groups.Count < 3);
        var places = blended ? _groups.ConvertAll(_ => new Rect2(Vector2.Zero, Size)) : Places(_groups.Count);
        var zoom = blended ? 1 : _groups.Count > 2 ? 1f / PartsFor(_groups.Count, Size).Y : places[1].Position.X > 0 ? 1 : StackedZoom;
        var look = (places[0].Size / zoom).Round();
        var spread = Around(everyone);
        var share = 1f;

        if (blended && Style == Dynamic)
        {
            share = Math.Min(1, Math.Min(Size.X * Together / Math.Max(spread.Size.X, 1), Size.Y * Together / Math.Max(spread.Size.Y, 1)));
        }

        var views = new PartView[_groups.Count];

        for (var i = 0; i < views.Length; i++)
        {
            var spot = Style == None ? _spots[leader] : Around(_groups[i]).GetCenter();

            if (blended && Style == Dynamic)
            {
                spot -= (spot - spread.GetCenter()) * share;
            }

            views[i] = new PartView(places[i], zoom, Limit(spot, look, bounds), _groups[i]);
        }

        var (point, way) = (Vector2.Zero, Vector2.Right);

        if (blended && views.Length == 2)
        {
            var seen = new Vector2[2];

            for (var i = 0; i < 2; i++)
            {
                var middle = Around(_groups[i]).GetCenter();
                seen[i] = views[i].Seen(middle.X, middle.Y);
            }

            // Every small jump would turn it otherwise.
            way = (seen[1] - seen[0]) * new Vector2(1, 0.5f);
            way = way.Length() < 1 ? Vector2.Right : way.Normalized();
            point = (seen[0] + seen[1]) / 2;
        }

        // Thin at first, so that it doesn't appear out of nowhere.
        var line = Math.Clamp((1 - share) * 8, 0, 1) * LineWidth / 2;
        return Frame = new SplitFrame(views, Size, zoom, kind, cameraX, cameraY, shake, blended, point, way, line);
    }

    private void Follow(int player, IReadOnlyList<Seat> seats, int leader)
    {
        var seat = seats[player];
        _lost[player] = seat.Lost && !_fresh ? _lost[player] + 1 : 0;

        if (seat.Lost)
        {
            if (!_fresh && _lost[player] < Mourn)
            {
                return;
            }

            seat = seats[leader];
        }

        if (_fresh)
        {
            _spots[player] = new Vector2(seat.X, seat.Y);
            return;
        }

        // Across it goes along with the player, but up only once they stand there.
        var stacked = Style == Static && seats.Count == 2 && Size.X < Size.Y * WideShape;
        var reach = stacked ? 0.5f / StackedZoom : 1;
        var y = _spots[player].Y;

        if (seat.Y < y && seat.OnGround)
        {
            y = Mathf.MoveToward(y, seat.Y, 3);
        }

        var to = new Vector2(seat.X, Math.Clamp(y, seat.Y - (32 * reach), seat.Y + (64 * reach)));
        _spots[player] = _spots[player].MoveToward(to, Math.Max(Glide, _spots[player].DistanceTo(to) * 0.15f));
    }

    private Rect2 Around(IEnumerable<int> players)
    {
        var area = new Rect2(_spots[players.First()], Vector2.Zero);
        return players.Aggregate(area, (all, player) => all.Expand(_spots[player]));
    }

    private bool Fits(IEnumerable<int> players, Vector2 room)
    {
        var size = Around(players).Size;
        return size.X <= room.X && size.Y <= room.Y;
    }

    /// <summary>One group while everyone fits, two if the players can be parted that way, or everyone alone. From left to right.</summary>
    private List<int[]> Group(int[] everyone)
    {
        if (Fits(everyone, Size * Together))
        {
            return new List<int[]> { everyone };
        }

        if (everyone.Length > 2)
        {
            var order = everyone.OrderBy(i => _spots[i].X).ToArray();
            var room = _groups.Count > 2 ? GroupNear : GroupFar;
            var (best, bestGap) = (0, -1f);

            for (var cut = 1; cut < order.Length; cut++)
            {
                var gap = _spots[order[cut]].X - _spots[order[cut - 1]].X;

                if (gap > bestGap && Fits(order[..cut], room) && Fits(order[cut..], room))
                {
                    (best, bestGap) = (cut, gap);
                }
            }

            if (best > 0)
            {
                return new List<int[]> { order[..best], order[best..] };
            }
        }

        // Two are kept in the same order, so that jumping over someone doesn't swap the views.
        return everyone.Select(i => new[] { i }).ToList();
    }

    private List<Rect2> Places(int count)
    {
        var half = Size / 2;

        return count switch
        {
            1 => new List<Rect2> { new(Vector2.Zero, Size) },
            2 when Size.X >= Size.Y * WideShape => new List<Rect2> { new(0, 0, half.X, Size.Y), new(half.X, 0, half.X, Size.Y) },
            2 => new List<Rect2> { new(0, 0, Size.X, half.Y), new(0, half.Y, Size.X, half.Y) },
            _ => Grid(count),
        };
    }

    private List<Rect2> Grid(int count)
    {
        var parts = PartsFor(count, Size);
        var part = Size / parts;
        return Enumerable.Range(0, count).Select(i => new Rect2(part * new Vector2(i % parts.X, i / parts.X), part)).ToList();
    }

    /// <summary>How many views fit next to and above each other.</summary>
    public static Vector2I PartsFor(int count, Vector2 size)
    {
        if (count <= 4)
        {
            return new Vector2I(2, 2);
        }

        for (var rows = 2; rows <= 3; rows++)
        {
            var columns = (count + rows - 1) / rows;

            if (size.X / columns * rows >= Narrow)
            {
                return new Vector2I(columns, rows);
            }
        }

        return new Vector2I(2, (count + 1) / 2);
    }

    /// <summary>What a view shows around a spot, without looking past the ends of the area.</summary>
    private static Rect2I Limit(Vector2 spot, Vector2 look, Rect2I bounds)
    {
        static int Within(float middle, float size, int from, int length)
        {
            return size >= length ? from + (int)Math.Floor((length - size) / 2) : (int)Math.Round(Math.Clamp(middle - (size / 2), from, from + length - size));
        }

        return new Rect2I(Within(spot.X, look.X, bounds.Position.X, bounds.Size.X), Within(spot.Y, look.Y, bounds.Position.Y, bounds.Size.Y), (int)look.X, (int)look.Y);
    }
}
