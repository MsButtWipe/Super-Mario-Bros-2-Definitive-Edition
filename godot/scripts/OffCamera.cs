using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>An arrow at the edge of a view: where, where it points, and who is there.</summary>
public sealed record Marker(Vector2 At, Vector2 Way, string Name, Color Color, Rect2 View, Rect2 Area);

/// <summary>
/// Where things in the level are in the picture, which can be made of several
/// views, and arrows to the players who are outside of it, on this device or on
/// others. The same as in Super Mario Bros. Definitive Edition.
/// </summary>
public partial class Main
{
    private const float MarkerSlack = 6;     // how far outside someone has to be
    private const float MarkerEdge = 9;
    private const float BelowHud = 34;
    private const float MarkerRow = 13;
    private const float Arrow = 5;

    /// <summary>The views of the picture that is shown, or null while there is one for everyone.</summary>
    public SplitFrame Parts => _screen == GameScreen.Level ? _renderer?.PartsShown : null;

    private void PrepareSplit(Vector2 size)
    {
        var split = _party.Split;
        var dark = _extras.Modifiers.Get("dark") != 0; // there is one light
        split.Style = _party.Active && _party.Count > 1 && !dark ? _settings["gameplay/split_screen"] : SplitScreen.None;
        split.Size = size;
        _renderer.Split = _party.Active ? split : null;
        _renderer.Centered = _settings["video/hud_size"] == 1;
        _renderer.FindPicture = name => PixelArt.Get(name, _settings.VisualStyle);

        // The sides of vertical areas are only there if the picture is wider than on the NES.
        _wide.Extra = split.Style == SplitScreen.None ? _extra : Math.Max(16, split.Widest(_party.Count) - 256);
        _settings.Fine = _party.Active && SplitScreen.IsFine(split.Style, _party.Count, size);
    }

    /// <summary>Everywhere in the picture where something in the level is seen, from the corner of the NES screen, and how large.</summary>
    public IEnumerable<(Vector2 At, float Zoom)> Places(float x, float y)
    {
        if (Parts is not { } parts)
        {
            yield return (new Vector2(NesLeft + x, y), 1);
            yield break;
        }

        foreach (var (at, view) in parts.Seen(x + parts.CameraX, y + parts.CameraY))
        {
            yield return (at, view.Zoom);
        }
    }

    /// <summary>The same for one player, in their own view.</summary>
    private Vector2 PlaceOf(int player, float x, float y)
    {
        if (Parts is not { } parts)
        {
            return new Vector2(NesLeft + x, y);
        }

        var view = parts.Views.FirstOrDefault(v => v.Players.Contains(player)) ?? parts.Views[0];
        return view.Seen(x + parts.CameraX, y + parts.CameraY);
    }

    /// <summary>Adds an arrow for each view a player is outside of, but not to views with the same line between them.</summary>
    public void PointTo(List<Marker> found, Mark mark, string name, Color color, float width)
    {
        var (x, y) = (mark.X + 8, mark.Y + 16);

        if (Parts is not { } parts)
        {
            PointTo(found, new Vector2(NesLeft + x, y), new Rect2(Vector2.Zero, new Vector2(256 + _extra, 240)), name, color, width);
        }
        else if (parts.HasLine)
        {
            var view = parts.Views.FirstOrDefault(v => v.Players.Contains(mark.Player)) ?? parts.Views[0];
            PointTo(found, view.Seen(x + parts.CameraX, y + parts.CameraY), view.Place, name, color, width);
        }
        else
        {
            foreach (var view in parts.Views)
            {
                PointTo(found, view.Seen(x + parts.CameraX, y + parts.CameraY), view.Place, name, color, width);
            }
        }
    }

    private void PointTo(List<Marker> found, Vector2 place, Rect2 view, string name, Color color, float width)
    {
        if (view.Grow(MarkerSlack).HasPoint(place))
        {
            return;
        }

        var room = view.Grow(-MarkerEdge);

        if (view.Position.Y == 0)
        {
            room = room.GrowSide(Side.Top, MarkerEdge - BelowHud);
        }

        var at = place.Clamp(room.Position, room.End);

        // Only the sides that they are really outside of count, or everyone near the top would seem to be above.
        var way = new Vector2((place.X > view.End.X ? 1 : 0) - (place.X < view.Position.X ? 1 : 0), (place.Y > view.End.Y ? 1 : 0) - (place.Y < view.Position.Y ? 1 : 0));

        if (_extras.Modifiers.Mirrored)
        {
            way.X = -way.X;
        }

        if (_extras.Modifiers.UpsideDown)
        {
            way.Y = -way.Y;
        }

        at = SeenAt(at);
        var middle = at.Y > SeenAt(view.GetCenter()).Y;

        while (true)
        {
            // The name is on the inside of the arrow.
            var left = way.X > 0 ? at.X - Arrow - 5 - width : way.X < 0 ? at.X + Arrow + 5 : Math.Clamp(at.X - (width / 2), view.Position.X + 3, view.End.X - width - 3);
            var top = way.X != 0 ? at.Y - 4 : way.Y > 0 ? at.Y - Arrow - 13 : at.Y + Arrow + 5;
            var area = new Rect2(left - 2, top - 2, width + 4, 12).Merge(new Rect2(at, Vector2.Zero).Grow(Arrow));

            if (!found.Any(other => other.View == view && other.Area.Intersects(area)))
            {
                found.Add(new Marker(at, way, name, color, view, area));
                return;
            }

            at.Y += middle ? -MarkerRow : MarkerRow;
        }
    }
}

/// <summary>Draws those arrows, in the look of each game.</summary>
public partial class MenuOverlay
{
    private void DrawMarker(Marker marker)
    {
        var style = _settings.VisualStyle;
        var at = marker.At - new Vector2(Position.X, 0);
        var width = _font.TextWidth(marker.Name);
        var way = marker.Way;
        var text = new Vector2(
            way.X > 0 ? at.X - Arrow - 5 - width : way.X < 0 ? at.X + Arrow + 5 : marker.Area.GetCenter().X - Position.X - (width / 2),
            way.X != 0 ? at.Y - 4 : way.Y > 0 ? at.Y - Arrow - 13 : at.Y + Arrow + 5);
        var plate = new Rect2(text - new Vector2(2, 2), new Vector2(width + 4, 11));

        // Classic has a plain black plate, All-Stars a framed one, and Advance one with round corners and a light edge.
        if (style == Styles.Classic)
        {
            DrawRect(plate, new Color(0, 0, 0));
        }
        else
        {
            var edge = style == Styles.Advance ? Colors.White : marker.Color.Darkened(0.25f);
            DrawRect(plate.GrowIndividual(0, 1, 0, 1), edge);
            DrawRect(plate.GrowIndividual(1, 0, 1, 0), edge);
            DrawRect(plate, style == Styles.Advance ? marker.Color.Darkened(0.65f) : new Color("181038"));
        }

        DrawText(marker.Name, text, marker.Color);
        var turn = way.Angle();
        var picture = PixelArt.Get("marker", style);
        var middle = picture.GetSize() / 2;

        if (style == Styles.Advance)
        {
            DrawSetTransform(at, turn);

            foreach (var side in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
            {
                DrawTexture(PixelArt.Outline("marker"), side - middle);
            }
        }

        DrawSetTransform(at, turn);
        DrawTexture(picture, -middle, marker.Color);
        DrawSetTransform(Vector2.Zero);
    }

    private const float Arrow = 5;

    /// <summary>Whether the players on this device have their own views of a level.</summary>
    private MenuItem SplitChoice()
    {
        var item = Choice("SPLIT-SCREEN", "gameplay/split_screen", "", new[] { "NONE", "DYNAMIC", "STATIC" });
        item.HelpNow = () => _settings["gameplay/split_screen"] switch
        {
            SplitScreen.None => "EVERYONE HERE\nSHARES ONE PICTURE",
            SplitScreen.Dynamic => "SPLITS WHEN PLAYERS\nMOVE APART",
            _ => "ALWAYS A VIEW\nFOR EACH PLAYER",
        };
        return item;
    }
}
