using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// On-screen buttons for phones and tablets: the ones of Super Mario Bros.
/// Definitive Edition (TouchControls.gd), so change both together. Menus are tapped directly and only get a back button.
/// Run with "-- --touch" to try them on a computer.
/// </summary>
public partial class Touch : CanvasLayer
{
    private const string Pad = "pad", Jump = "A", Run = "B", Pause = "pause", Chat = "chat", Back = "back";
    private const float PadRadius = 30;
    private const float PadDeadzone = 7;

    private static readonly Color Fill = new(0, 0, 0, 0.3f);
    private static readonly Color HeldFill = new(1, 1, 1, 0.45f);
    private static readonly Color Line = new(1, 1, 1, 0.55f);

    // As bits, the way the game stores a controller
    private static readonly (int Bit, Vector2 Way)[] Ways = { (8, Vector2.Up), (4, Vector2.Down), (2, Vector2.Left), (1, Vector2.Right) };

    public static readonly bool Phone = OS.HasFeature("mobile");
    public static readonly bool Wanted = Phone || Array.IndexOf(OS.GetCmdlineUserArgs(), "--touch") >= 0;

    /// <summary>What the fingers hold, as the bits of a controller.</summary>
    public static int Held { get; private set; }

    // Which button each finger is on
    private readonly Dictionary<int, string> _fingers = new();
    private readonly Control _pad = new();
    private int _way;
    private bool _inMenu;
    private bool _hasBack;
    private bool _controller;
    private bool _online;
    private float _left, _right;

    public event Action Paused;
    public event Action WentBack;
    public event Action Chatted;

    public override void _Ready()
    {
        Layer = 20;
        _pad.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _pad.MouseFilter = Control.MouseFilterEnum.Ignore;
        _pad.Draw += DrawControls;
        AddChild(_pad);
        Visible = false;
    }

    public override void _ExitTree() => ReleaseAll();

    /// <summary>Called every frame with what is on the screen.</summary>
    public void Update(bool shown, bool inMenu, bool hasBack, bool online)
    {
        shown &= Wanted && !_controller && (!inMenu || hasBack);

        if (shown != Visible || inMenu != _inMenu)
        {
            ReleaseAll();
        }

        (Visible, _inMenu, _hasBack, _online) = (shown, inMenu, hasBack, online);

        // Not under the camera or the round corners
        var window = DisplayServer.WindowGetSize();
        var safe = Phone ? DisplayServer.GetDisplaySafeArea() : new Rect2I(Vector2I.Zero, window);
        var scale = window.X > 0 ? _pad.Size.X / window.X : 0;
        _left = Math.Clamp(safe.Position.X * scale, 0, 40);
        _right = Math.Clamp((window.X - safe.End.X) * scale, 0, 40);
        _pad.QueueRedraw();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationApplicationPaused)
        {
            ReleaseAll();
        }
    }

    private Vector2 Center(string control)
    {
        var area = _pad.Size;
        return control switch
        {
            Pad => new Vector2(_left + 42, area.Y - 44),
            Jump => new Vector2(area.X - _right - 26, area.Y - 52),
            Run => new Vector2(area.X - _right - 64, area.Y - 32),
            Back => new Vector2(_left + 18, 18),
            Chat => new Vector2(area.X - _right - 42, 14),
            _ => new Vector2(area.X - _right - 16, 14),
        };
    }

    private static float Radius(string control) => control switch { Pad => PadRadius, Jump or Run => 18, Back => 12, _ => 9 };

    private IEnumerable<string> Shown => _inMenu ? (_hasBack ? new[] { Back } : Array.Empty<string>()) : _online ? new[] { Pad, Jump, Run, Pause, Chat } : new[] { Pad, Jump, Run, Pause };

    private string At(Vector2 point) =>
        Visible ? Shown.FirstOrDefault(c => point.DistanceTo(Center(c)) <= Radius(c) * 1.35f) : null;

    /// <summary>A finger also counts as a mouse. That one is not for the game when it is on a button, or plays a level.</summary>
    public bool Takes(InputEventMouse mouse, bool playing) =>
        Wanted && mouse.Device == (int)InputEvent.DeviceIdEmulation && (playing || At(mouse.Position) != null);

    public override void _Input(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventJoypadButton { Pressed: true }:
                _controller = true;
                break;

            case InputEventScreenTouch touch:
                _controller = false;

                if (!touch.Pressed)
                {
                    Release(touch.Index);
                }
                else if (At(touch.Position) is { } control)
                {
                    _fingers[touch.Index] = control;
                    Press(control, touch.Position);
                }

                break;

            case InputEventScreenDrag drag when _fingers.TryGetValue(drag.Index, out var held):
                if (held == Pad)
                {
                    Steer(drag.Position);
                }
                else if (At(drag.Position) is Jump or Run && held is Jump or Run)
                {
                    // A thumb can roll from one button to the other.
                    _fingers[drag.Index] = At(drag.Position);
                    Refresh();
                }

                break;
        }
    }

    private void Press(string control, Vector2 point)
    {
        switch (control)
        {
            case Pad: Steer(point); break;
            case Pause: Paused?.Invoke(); break;
            case Back: WentBack?.Invoke(); break;
            case Chat: Chatted?.Invoke(); break;
            default: Refresh(); break;
        }
    }

    private void Steer(Vector2 point)
    {
        var offset = point - Center(Pad);

        // Within about 67 degrees of a direction, so between two it presses both.
        _way = offset.Length() <= PadDeadzone ? 0 : Ways.Where(w => offset.Normalized().Dot(w.Way) > 0.39f).Sum(w => w.Bit);
        Refresh();
    }

    private void Release(int finger)
    {
        if (_fingers.Remove(finger, out var control) && control == Pad)
        {
            _way = 0;
        }

        Refresh();
    }

    private void ReleaseAll()
    {
        _fingers.Clear();
        _way = 0;
        Held = 0;
    }

    private void Refresh()
    {
        Held = _way | (_fingers.ContainsValue(Jump) ? 0x80 : 0) | (_fingers.ContainsValue(Run) ? 0x40 : 0);
    }

    private void DrawControls()
    {
        foreach (var control in Shown)
        {
            var (at, radius) = (Center(control), Radius(control));
            _pad.DrawCircle(at, radius, control != Pad && _fingers.ContainsValue(control) ? HeldFill : Fill);
            _pad.DrawArc(at, radius, 0, MathF.Tau, 32, Line, 1);

            switch (control)
            {
                case Pad:
                    foreach (var (bit, way) in Ways)
                    {
                        var side = way.Orthogonal() * 6;
                        _pad.DrawColoredPolygon(new[] { at + (way * 25), at + (way * 14) + side, at + (way * 14) - side }, (_way & bit) != 0 ? Colors.White : Line);
                    }

                    break;

                case Pause:
                    _pad.DrawRect(new Rect2(at + new Vector2(-3, -4), new Vector2(2, 8)), Line);
                    _pad.DrawRect(new Rect2(at + new Vector2(1, -4), new Vector2(2, 8)), Line);
                    break;

                case Chat:
                    _pad.DrawRect(new Rect2(at + new Vector2(-5, -4), new Vector2(10, 6)), Line);
                    _pad.DrawColoredPolygon(new[] { at + new Vector2(-3, 2), at + new Vector2(1, 2), at + new Vector2(-3, 5) }, Line);
                    break;

                case Back:
                    _pad.DrawColoredPolygon(new[] { at + new Vector2(-6, 0), at + new Vector2(3, -6), at + new Vector2(3, 6) }, Line);
                    break;

                default:
                    _pad.DrawString(ThemeDB.FallbackFont, at + new Vector2(-8, 6), control, HorizontalAlignment.Center, 16, 16, Line);
                    break;
            }
        }
    }
}
