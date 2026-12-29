using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// On-screen buttons for phones and tablets, with the same settings as in
/// Super Mario Bros. Definitive Edition (TouchControls.gd), so change both
/// together. Run with "-- --touch" to try them on a computer.
/// </summary>
public partial class Touch : CanvasLayer
{
    /// <summary>What is on the screen. Every menu but the settings can be tapped, and needs no other controls.</summary>
    public readonly record struct Scene(bool Shown, bool InMenu, bool InLevel, bool HasBack, bool InSettings, bool Preview, bool Chat, bool Choosing);

    // These names are also in the settings file, for buttons that were moved.
    private const string Pad = "dpad", Jump = "A", Run = "B", Pause = "pause", Chat = "chat", Back = "back";
    private const string RunWalk = "run", Twirl = "spin", Diving = "dive", Pounding = "pound", Blue = "blue", Orange = "orange", Aim = "aim"; // only there while their settings are on
    private static readonly string[] All = { Pad, Jump, Run, Pause, Chat, RunWalk, Twirl, Diving, Pounding, Blue, Orange, Aim };

    /// <summary>
    /// What the fingers on the buttons of the added moves add to what is held. No NES controller has them.
    /// The last one says that Down comes from the D-pad here, which leaves the ground pound to its own button.
    /// </summary>
    public const int SpinBit = 0x100, DiveBit = 0x200, PoundBit = 0x400, OnlyDownBit = 0x800;

    // Small pictures made of squares: arrows for running, one that turns for twirling, one that goes down for diving, one that hits the ground, and a portal
    private static readonly Dictionary<string, string[]> Pictures = new()
    {
        [RunWalk] = new[] { "X...X...", ".X...X..", "..X...X.", "...X...X", "..X...X.", ".X...X..", "X...X..." },
        [Twirl] = new[] { "..XXXX...", ".X....X..", "X......X.", "X.....XXX", "X......X.", "X........", ".X....X..", "..XXXX..." },
        [Diving] = new[] { "XX.......", "XXX......", ".XXX.....", "..XXX..X.", "...XXX.X.", "....XXXX.", ".....XXX.", "...XXXXX.", "........." },
        [Pounding] = new[] { "...XXX...", "...XXX...", "...XXX...", ".XXXXXXX.", "..XXXXX..", "...XXX...", "....X....", ".........", "XXXXXXXXX" },
        [Blue] = new[] { ".XX.", "X..X", "X..X", "X..X", "X..X", "X..X", "X..X", ".XX." },
        [Orange] = new[] { ".XX.", "X..X", "X..X", "X..X", "X..X", "X..X", "X..X", ".XX." },
    };

    // What the choices in the settings stand for
    private static readonly float[] Scales = { 0.7f, 0.85f, 1, 1.2f, 1.4f };
    private static readonly float[] DeadZones = { 4, 7, 12 };
    private static readonly float[] Diagonals = { 0.71f, 0.39f, 0.25f }; // over 0.71, no two directions fit at once
    private static readonly float[] Reaches = { 1, 1.35f, 1.7f };
    private static readonly float[] Strengths = { 0.2f, 0.4f, 0.6f, 0.8f, 1 };
    private static readonly double[] FadeTimes = { 0, 2, 5 };
    private const int Floating = 2;                // movement
    private const int RunSwitch = 1, RunAlways = 2; // run
    private const int Solid = 1, Outline = 2;      // look

    // As bits, the way the game stores a controller
    private static readonly (int Bit, Vector2 Way)[] Ways = { (8, Vector2.Up), (4, Vector2.Down), (2, Vector2.Left), (1, Vector2.Right) };

    public static readonly bool Phone = OS.HasFeature("mobile");
    public static readonly bool Wanted = Phone || (WebPage.Is && DisplayServer.IsTouchscreenAvailable()) || Array.IndexOf(OS.GetCmdlineUserArgs(), "--touch") >= 0;

    /// <summary>A phone or tablet, also in its browser: the game always fills these screens as far as its shape allows.</summary>
    public static readonly bool SmallScreen = Phone || OS.HasFeature("web_android") || OS.HasFeature("web_ios") || Array.IndexOf(OS.GetCmdlineUserArgs(), "--phone-screen") >= 0;

    /// <summary>iPhones and iPads have no back button or gesture.</summary>
    public static readonly bool SystemBack = OS.GetName() != "iOS";

    /// <summary>What the fingers hold, as the bits of a controller.</summary>
    public static int Held { get; private set; }

    /// <summary>Whether the character runs without holding B, and which player uses the screen (-1 is nobody).</summary>
    public static bool Runs { get; private set; }

    /// <summary>Whether that player chose to walk with the button, which counts more than Auto Run.</summary>
    public static bool Walks { get; private set; }

    /// <summary>Auto Run is on, and counts here. The button for running then starts out as pressed.</summary>
    public bool AutoRuns { get; set; }

    private bool Switches => Option("run_button") == 1 || Option("run") == RunSwitch;
    private bool Running => (Switches && _runs) != (Option("run") == RunAlways || AutoRuns);
    public static int Player { get; set; }

    // Which button each finger is on
    private readonly Dictionary<int, string> _fingers = new();
    private readonly Control _pad = new();

    // Holds the pad while the picture is narrower than the screen, so the buttons stay at the edges of the screen
    private readonly ScreenEdges _edges = new();
    private Vector2 _origin;    // where the pad starts, seen from the game's picture
    private Scene _scene;
    private int _way;
    private Vector2 _stick;     // where the finger on the stick is, from its middle
    private Vector2 _aim;       // the same for the stick that aims
    private Vector2? _floating; // where the floating stick appeared
    private bool _runs;
    private bool _controller;
    private bool _mouseTaken;
    private double _idle;

    public GameSettings Settings { get; set; }
    public NesFont Font { get; set; }

    /// <summary>The player is dragging the buttons to new places.</summary>
    public bool Editing { get; private set; }

    /// <summary>Room that a camera or round corners take on the left (X) and right (Y).</summary>
    public Vector2 Insets { get; private set; }

    /// <summary>For testing: insets without a phone.</summary>
    public Vector2? TestInsets { get; set; }

    public event Action Paused;
    public event Action WentBack;
    public event Action Chatted;
    public Func<Vector2, bool> Tapped { get; set; } // beside the buttons in a level, also while other fingers play: whether that was for something
    public event Action<int, Vector2?> Shot; // a portal: which one, or where in the picture
    public event Action<bool> Chosen; // A (true) or B in a menu

    public override void _Ready()
    {
        Layer = 20;
        _pad.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _pad.MouseFilter = Control.MouseFilterEnum.Ignore;
        _pad.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        _pad.Draw += DrawControls;
        AddChild(_pad);
        AddChild(_edges);
        Visible = false;
    }

    public override void _ExitTree()
    {
        ReleaseAll();

        if (_edges.Active)
        {
            _edges.Stop(GetTree().Root);
        }
    }

    /// <summary>The buttons keep their places on the screen, however wide the game's picture is.</summary>
    private void UpdateArea()
    {
        var window = GetTree().Root;
        var bars = Wanted && _edges.Measure(window);

        if (bars)
        {
            _edges.Fit(window);
        }

        if (bars != _edges.Active)
        {
            ReleaseAll();

            if (bars)
            {
                _edges.Start(window);
            }
            else
            {
                _edges.Stop(window);
            }

            _pad.Reparent(bars ? _edges : this, false);
            _pad.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }

        _pad.Visible = Visible;
        _origin = bars ? _edges.Area.Position : Vector2.Zero;
    }

    /// <summary>The part of the insets that reaches into the game's picture.</summary>
    public Vector2 PictureInsets
    {
        get
        {
            var right = _pad.Size.X + _origin.X - GetViewport().GetVisibleRect().Size.X;
            return (Insets - new Vector2(-_origin.X, right)).Max(Vector2.Zero);
        }
    }

    /// <summary>What is on the screen, for test pictures.</summary>
    public Image Picture() => _edges.Active ? _edges.Picture() : GetViewport().GetTexture().GetImage();

    /// <summary>Whether there are portals to shoot now.</summary>
    public bool HasPortals { get; set; }

    /// <summary>Whether the moves from the settings work in what is played.</summary>
    public bool HasMoves { get; set; }

    /// <summary>Where the second stick points, from 0 to 1.</summary>
    public Vector2 AimStick => _fingers.ContainsValue(Aim) ? (_aim / (Radius(Aim) * 0.6f)).LimitLength() : Vector2.Zero;

    /// <summary>Whether a control has something to do. When the buttons are being moved, the settings decide.</summary>
    private bool IsUsed(string control) => control switch
    {
        RunWalk => Option("run_button") == 1,
        Twirl => HasMove("spin_jump") || HasMove("air_twirl", 2),
        Diving => HasMove("dive"),
        Pounding => Option("pound_button") == 1 && HasMove("ground_pound"),
        Blue or Orange or Aim => HasPortals || ((Editing || _scene.Preview) && Settings["modifiers/portal_gun"] == 1),
        _ => true,
    };

    private bool HasMove(string move, int choice = 1) => Settings["moveset/" + move] == choice && (Editing || _scene.Preview || HasMoves);

    private int Option(string key) => Settings["touch/" + key];

    /// <summary>Whether pausing needs a button on the screen.</summary>
    private bool NeedsPause => !SystemBack || Option("back_button") == 0;

    /// <summary>The settings are open, and fingers only work on the buttons.</summary>
    private bool OnlyPad => _scene.InSettings && Option("settings") == 0;

    /// <summary>Called every frame with what is on the screen.</summary>
    public void Update(Scene scene, double delta)
    {
        var controller = _controller || Input.GetConnectedJoypads().Count > 0;
        var shown = Wanted && (Editing || (scene.Shown
            && (scene.InMenu || Option("show") != 0 || NeedsPause)
            && (Option("show") == 2 || (scene.InSettings && Option("settings") == 0) || !controller))); // nothing else on the screen works in the settings

        if (shown != Visible || scene.InMenu != _scene.InMenu || scene.InSettings != _scene.InSettings)
        {
            ReleaseAll();
        }

        (Visible, _scene) = (shown, scene);
        UpdateArea();
        Insets = FindInsets();

        _idle += delta;
        var fade = FadeTimes[Option("fade")];
        var faded = fade > 0 && _idle > fade && _fingers.Count == 0 && !Editing && scene.InLevel;
        _pad.Modulate = new Color(1, 1, 1, Mathf.MoveToward(_pad.Modulate.A, faded ? 0 : 1, (float)delta * (faded ? 2 : 10)));

        // Only the running, so nothing gets thrown by itself
        Runs = shown && scene.InLevel && Running;
        Walks = shown && scene.InLevel && Switches && !Running;
        _pad.QueueRedraw();
    }

    private Vector2 FindInsets()
    {
        if (TestInsets is { } test)
        {
            return test;
        }

        var safe = DisplayServer.GetDisplaySafeArea();

        if (!Phone || safe.Size.X <= 0 || _pad.Size.X <= 0)
        {
            return Vector2.Zero;
        }

        var toGame = GetViewport().GetFinalTransform().AffineInverse();
        var left = (toGame * (Vector2)safe.Position).X - _origin.X;
        var right = _pad.Size.X - ((toGame * (Vector2)safe.End).X - _origin.X);
        return new Vector2(Math.Clamp(MathF.Round(left), 0, 60), Math.Clamp(MathF.Round(right), 0, 60));
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationApplicationPaused)
        {
            ReleaseAll();
        }
    }

    // --- Where everything is -------------------------------------------------

    private float ScaleOf(string control) => Scales[Option(control == Pad ? "move_size" : "button_size")];

    private float Radius(string control) => control switch
    {
        Back => 16,
        Pad => 30 * ScaleOf(control),
        Jump or Run => 18 * ScaleOf(control),
        Aim => 24 * ScaleOf(control),
        Twirl => 14 * ScaleOf(control),
        Blue or Orange or Diving => 12 * ScaleOf(control),
        RunWalk or Pounding => 11 * ScaleOf(control),
        _ => 9 * ScaleOf(control),
    };

    private Vector2 Center(string control)
    {
        if (control == Pad && _floating is { } place)
        {
            return place;
        }

        var area = _pad.Size;
        var size = ScaleOf(control);
        var mirrored = Option("side") == 1;

        if (control == Back)
        {
            // Always in the same corner, opposite the pause button
            return new Vector2(mirrored ? area.X - 22 - Insets.Y : 22 + Insets.X, 20);
        }

        var swapped = Option("swap") == 1;
        var at = control switch
        {
            Pad => new Vector2(12 + (30 * size), area.Y - 14 - (30 * size)),
            Jump or Run when control == Jump != swapped => new Vector2(area.X - 8 - (18 * size), area.Y - 34 - (18 * size)),
            Jump or Run => new Vector2(area.X - 8 - (56 * size), area.Y - 14 - (18 * size)),
            RunWalk => new Vector2(area.X - 8 - (60 * size), area.Y - 14 - (56 * size)),
            Twirl => new Vector2(area.X - 8 - (18 * size), area.Y - 34 - (56 * size)),
            Diving => new Vector2(area.X - 8 - (90 * size), area.Y - 14 - (12 * size)),
            Pounding => new Vector2(area.X - 8 - (24 * size), area.Y - 2 - (12 * size)), // right under the jump button
            Aim => new Vector2(area.X - 10 - (24 * size), area.Y - 34 - (96 * size)),
            Blue => new Vector2(area.X - 8 - (92 * size), area.Y - 14 - (40 * size)),
            Orange => new Vector2(area.X - 8 - (87 * size), area.Y - 14 - (65 * size)),
            Chat => new Vector2(area.X - 7 - (35 * size), 5 + (9 * size)),
            _ => new Vector2(area.X - 7 - (9 * size), 5 + (9 * size)),
        };

        at += Settings.Moved.GetValueOrDefault(control);
        at.X = mirrored ? area.X - at.X : at.X;

        // Beside the camera, whichever side the control ended up on
        var inset = at.X < area.X / 2 ? Insets.X : Insets.Y;
        at.X += at.X < area.X / 2 ? inset : -inset;

        // These would land on the time or the score, so they go below them.
        if (control is Pause or Chat && inset > 0 && !Settings.Moved.ContainsKey(control))
        {
            at.Y = Math.Max(at.Y, 34 + Radius(control));
        }

        return Inside(at, control);
    }

    private Vector2 Inside(Vector2 at, string control)
    {
        var edge = Vector2.One * Radius(control);
        return at.Clamp(edge, (_pad.Size - edge).Max(edge));
    }

    /// <summary>How much of a top corner the pause and chat buttons take, so that numbers can go below them.</summary>
    public int CoveredTop(bool left)
    {
        if (!Visible || (_scene.InMenu && !_scene.Chat))
        {
            return 0;
        }

        var width = GetViewport().GetVisibleRect().Size.X;
        var covered = Shown.Where(c => c is Pause or Chat).Select(c => (At: Center(c) + _origin, Radius: Radius(c)))
            .Where(c => c.At.X < width / 2 == left && c.At.Y - c.Radius < 20 && Math.Min(c.At.X, width - c.At.X) < 100
                && c.At.X + c.Radius > 0 && c.At.X - c.Radius < width)
            .Select(c => c.At.Y + c.Radius - 6);
        return (int)covered.Append(0).Max();
    }

    private IEnumerable<string> Shown
    {
        get
        {
            if (Editing)
            {
                return All.Where(IsUsed);
            }

            if (_scene.InMenu)
            {
                // Every menu but the first has a back button, whatever else is on the screen.
                return All.Append(Back).Where(c => c switch
                {
                    Back => _scene.HasBack,
                    Chat => _scene.Chat && !_scene.Preview,
                    Pad or Jump => OnlyPad || _scene.Preview || (_scene.InSettings && Option("show") != 0 && Option("menus") == 1),
                    Pause => _scene.Preview && HasPause,
                    _ => _scene.Preview && IsUsed(c),
                });
            }

            return All.Where(c => c switch { Pause => HasPause, Chat => _scene.Chat, _ => IsUsed(c) && Option("show") != 0 && !(_scene.Choosing && Option("menus") == 0) && !(c is RunWalk or Twirl or Diving or Pounding or Blue or Orange or Aim && !_scene.InLevel) });
        }
    }

    private bool HasPause => Option("pause_button") == 1 || NeedsPause;

    /// <summary>The nearest control within reach, as large touch areas can overlap.</summary>
    private string At(Vector2 point)
    {
        if (!Visible)
        {
            return null;
        }

        var reach = Reaches[Option("reach")];
        var found = Shown.Select(c => (Control: c, Distance: point.DistanceTo(Center(c)) / Radius(c)))
            .Where(c => c.Distance <= reach).OrderBy(c => c.Distance).FirstOrDefault().Control;

        if (found != null || Editing || Option("show") == 0 || !_scene.InLevel)
        {
            return found;
        }

        if (point.X < _pad.Size.X / 2 == (Option("side") == 0))
        {
            return Option("movement") == Floating ? Pad : null;
        }

        return Option("jump_area") == 1 ? Jump : null;
    }

    // --- Fingers -------------------------------------------------------------

    /// <summary>
    /// The first finger also counts as a mouse, and that comes before the touch
    /// itself. It is not for the game when it is on a button, or plays a level.
    /// </summary>
    public bool Takes(InputEventMouse mouse)
    {
        if (!Wanted || mouse.Device != (int)InputEvent.DeviceIdEmulation)
        {
            return false;
        }

        if (mouse is InputEventMouseButton { Pressed: true })
        {
            _mouseTaken = At(mouse.Position - _origin) != null;
        }

        return _mouseTaken || _scene.InLevel || OnlyPad;
    }

    public override void _Input(InputEvent @event)
    {
        if (!Wanted || Settings == null)
        {
            return;
        }

        if (@event is InputEventScreenTouch or InputEventScreenDrag)
        {
            _idle = 0;
        }

        // From here on, places are seen from where the pad starts.
        if (_origin != Vector2.Zero && @event is InputEventScreenTouch or InputEventScreenDrag)
        {
            @event = @event.XformedBy(Transform2D.Identity, -_origin);
        }

        if (Editing)
        {
            Edit(@event);
            GetViewport().SetInputAsHandled();
            return;
        }

        switch (@event)
        {
            case InputEventJoypadButton { Pressed: true }:
                _controller = true;
                break;

            case InputEventScreenTouch { Pressed: true } touch:
                _controller = false;

                // Two fingers can't share the D-pad.
                if (At(touch.Position) is { } control && !(control is Pad or Aim && _fingers.ContainsValue(control)))
                {
                    Press(touch.Index, control, touch.Position);
                }
                else if (Visible && _scene.InLevel && At(touch.Position) == null && Tapped?.Invoke(touch.Position + _origin) == true)
                {
                    // It was for something on the display.
                }
                else if (Visible && _scene.InLevel && HasPortals && At(touch.Position) == null)
                {
                    Shot?.Invoke(-1, touch.Position + _origin);
                }

                break;

            case InputEventScreenTouch touch:
                Release(touch.Index);
                break;

            case InputEventScreenDrag drag when _fingers.TryGetValue(drag.Index, out var held):
                if (held == Pad)
                {
                    Steer(drag.Position);
                }
                else if (held == Aim)
                {
                    _aim = drag.Position - Center(Aim);
                }
                else if (held is Jump or Run && Option("slide") == 1)
                {
                    Slide(drag.Index, drag.Position);
                }

                break;
        }
    }

    private void Press(int finger, string control, Vector2 point)
    {
        _fingers[finger] = control;

        if (Option("vibration") is var strength and > 0)
        {
            Input.VibrateHandheld(strength == 1 ? 15 : 35, strength == 1 ? 0.3f : 1);
        }

        switch (control)
        {
            case Pad:
                if (Option("movement") == Floating && _scene.InLevel)
                {
                    _floating = Inside(point, Pad);
                }

                Steer(point);
                break;

            case Aim: _aim = point - Center(Aim); break;
            case RunWalk: _runs = !_runs; break;
            case Twirl or Diving or Pounding: Refresh(); break;
            case Blue or Orange when _scene.InLevel: Shot?.Invoke(control == Blue ? 0 : 1, null); break;
            case Back: WentBack?.Invoke(); break;
            case Pause when !_scene.InMenu: Paused?.Invoke(); break;
            case Chat: Chatted?.Invoke(); break;
            case Jump or Run when _scene.InMenu: Chosen?.Invoke(control == Jump); break;

            case Jump or Run:
                _runs ^= control == Run && _scene.InLevel && Option("run_button") == 0;
                Refresh();
                break;
        }
    }

    /// <summary>Lets a thumb roll between A and B without lifting. Only the buttons themselves, or half the screen would count as A.</summary>
    private void Slide(int finger, Vector2 point)
    {
        var reach = Reaches[Option("reach")];
        var to = new[] { Jump, Run }.Select(c => (Control: c, Distance: point.DistanceTo(Center(c)) / Radius(c)))
            .Where(c => c.Distance <= reach).OrderBy(c => c.Distance).FirstOrDefault().Control;

        if (to != null && to != _fingers[finger])
        {
            Press(finger, to, point);
        }
    }

    private void Steer(Vector2 point)
    {
        var offset = point - Center(Pad);
        var furthest = Radius(Pad) * 1.3f;

        // A floating stick comes along when the thumb goes too far.
        if (_floating != null && offset.Length() > furthest)
        {
            _floating = point - offset.LimitLength(furthest);
            offset = offset.LimitLength(furthest);
        }

        _stick = offset;
        _way = offset.Length() <= DeadZones[Option("dead_zone")] * ScaleOf(Pad)
            ? 0 : Ways.Where(w => offset.Normalized().Dot(w.Way) > Diagonals[Option("diagonals")]).Sum(w => w.Bit);
        Refresh();
    }

    private void Release(int finger)
    {
        if (_fingers.Remove(finger, out var control) && control == Pad)
        {
            _way = 0;
            _floating = null;
        }

        Refresh();
    }

    private void ReleaseAll()
    {
        _fingers.Clear();
        _floating = null;
        _way = 0;
        Held = 0;
    }

    private void Refresh()
    {
        Held = _way | (_fingers.ContainsValue(Jump) ? 0x80 : 0) | (_fingers.ContainsValue(Run) ? 0x40 : 0) | (_fingers.ContainsValue(Twirl) ? SpinBit : 0) | (_fingers.ContainsValue(Diving) ? DiveBit : 0);

        if (_scene.InLevel && !_scene.InMenu && IsUsed(Pounding))
        {
            Held |= (_way & 4) != 0 ? OnlyDownBit : 0;
            Held |= _fingers.ContainsValue(Pounding) ? PoundBit | 4 : 0; // on the ground it crouches, like Down
        }
    }

    // --- Moving the buttons --------------------------------------------------

    public void StartEditing()
    {
        ReleaseAll();
        Editing = true;
    }

    public void StopEditing()
    {
        _fingers.Clear();
        Editing = false;
        Settings.Save();
    }

    /// <summary>The two choices in the middle: done, and back to the normal places.</summary>
    private Rect2 EditChoice(int index) => new((_pad.Size / 2).Floor() + new Vector2(-62 + (64 * index), 4), new Vector2(60, 24));

    private void Edit(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventScreenTouch { Pressed: true } touch when EditChoice(0).HasPoint(touch.Position):
            case InputEventKey { Pressed: true, Echo: false }:
            case InputEventJoypadButton { Pressed: true }:
                StopEditing();
                break;

            case InputEventScreenTouch { Pressed: true } touch when EditChoice(1).HasPoint(touch.Position):
                Settings.Moved.Clear();
                break;

            case InputEventScreenTouch { Pressed: true } touch when At(touch.Position) is { } control:
                _fingers[touch.Index] = control;
                break;

            case InputEventScreenTouch { Pressed: false } touch:
                _fingers.Remove(touch.Index);
                break;

            case InputEventScreenDrag drag when _fingers.TryGetValue(drag.Index, out var held):
                var before = Center(held);
                var change = Inside(before + drag.Relative, held) - before;
                change.X = Option("side") == 1 ? -change.X : change.X;
                Settings.Moved[held] = Settings.Moved.GetValueOrDefault(held) + change;
                break;
        }
    }

    // --- Drawing -------------------------------------------------------------

    private void DrawControls()
    {
        if (Font == null)
        {
            return;
        }

        if (Editing)
        {
            _pad.DrawRect(new Rect2(Vector2.Zero, _pad.Size), new Color(0, 0, 0, 0.75f));
            _pad.DrawRect(new Rect2((_pad.Size / 2).Floor() + new Vector2(-84, -34), new Vector2(168, 68)), Colors.Black);
            Write("DRAG THE BUTTONS", new Vector2(_pad.Size.X / 2, (_pad.Size.Y / 2) - 24), 1, Colors.White);
            Write("WHERE YOU WANT THEM", new Vector2(_pad.Size.X / 2, (_pad.Size.Y / 2) - 12), 1, Colors.White);

            for (var i = 0; i < 2; i++)
            {
                _pad.DrawRect(EditChoice(i), Colors.White);
                _pad.DrawRect(EditChoice(i).Grow(-1), Colors.Black);
                Write(i == 0 ? "DONE" : "RESET", EditChoice(i).GetCenter(), 1, Colors.White);
            }
        }

        var strength = Strengths[Option("visibility")];
        var color = Main.CursorColors[Option("colour")];
        var look = Option("look");
        var line = new Color(color, strength);
        var fill = look switch { Solid => new Color(color, strength * 0.8f), Outline => Colors.Transparent, _ => new Color(0, 0, 0, strength * 0.5f) };
        var heldFill = look == Solid ? new Color(color.Darkened(0.4f), strength) : new Color(color, strength * 0.75f);
        var mark = look == Solid ? new Color(0, 0, 0, strength) : line; // on top of a filled button

        foreach (var control in Shown)
        {
            var (at, radius) = (Center(control), Radius(control));
            var held = _fingers.ContainsValue(control);

            if (control == Back)
            {
                var clear = new Color(color, Math.Max(strength, 0.8f));
                _pad.DrawCircle(at, radius, held ? new Color(color, 0.6f) : new Color(0, 0, 0, 0.6f));
                _pad.DrawArc(at, radius, 0, MathF.Tau, 32, clear, 1);
                _pad.DrawColoredPolygon(new[] { at + new Vector2(-8, 0), at + new Vector2(4, -7), at + new Vector2(4, 7) }, clear);
                continue;
            }

            var on = control != Pad && (held || (control == Run && Option("run") == RunSwitch && Option("run_button") == 0 && Running) || (control == RunWalk && (Editing || Running)));
            _pad.DrawCircle(at, radius, on ? heldFill : fill);
            _pad.DrawArc(at, radius, 0, MathF.Tau, 32, line, 1);
            var size = ScaleOf(control);

            switch (control)
            {
                case Pad when Option("movement") == 0 || !(_scene.InLevel || _scene.Preview || Editing): // menus only know four directions
                    foreach (var (bit, way) in Ways)
                    {
                        var side = way.Orthogonal() * 6 * size;
                        _pad.DrawColoredPolygon(new[] { at + (way * 25 * size), at + (way * 14 * size) + side, at + (way * 14 * size) - side },
                            (_way & bit) == 0 ? mark : look == Solid ? Colors.White : color);
                    }

                    break;

                case Pad:
                    _pad.DrawCircle(at + (held ? _stick.LimitLength(radius * 0.6f) : Vector2.Zero), 13 * size, held ? heldFill : mark);
                    break;

                case Aim:
                    _pad.DrawCircle(at + (held ? _aim.LimitLength(radius * 0.6f) : Vector2.Zero), 10 * size, held ? heldFill : mark);
                    break;

                case RunWalk or Twirl or Diving or Pounding or Blue or Orange:
                    var rows = Pictures[control];
                    var dot = 1.5f * size;
                    var start = at - (new Vector2(rows[0].Length, rows.Length) * dot / 2);
                    var tint = look == Solid || control is not (Blue or Orange) ? mark : new Color(PortalGun.Colours[control == Blue ? 0 : 1], Math.Max(mark.A, 0.8f));

                    for (var y = 0; y < rows.Length; y++)
                    {
                        for (var x = 0; x < rows[y].Length; x++)
                        {
                            if (rows[y][x] == 'X')
                            {
                                _pad.DrawRect(new Rect2(start + (new Vector2(x, y) * dot), Vector2.One * dot), tint);
                            }
                        }
                    }

                    break;

                case Pause:
                    _pad.DrawRect(new Rect2(at + (new Vector2(-3, -4) * size), new Vector2(2, 8) * size), mark);
                    _pad.DrawRect(new Rect2(at + (new Vector2(1, -4) * size), new Vector2(2, 8) * size), mark);
                    break;

                case Chat:
                    _pad.DrawRect(new Rect2(at + (new Vector2(-5, -4) * size), new Vector2(10, 6) * size), mark);
                    _pad.DrawColoredPolygon(new[] { at + (new Vector2(-3, 2) * size), at + (new Vector2(1, 2) * size), at + (new Vector2(-3, 5) * size) }, mark);
                    break;

                default:
                    switch (Option("labels"))
                    {
                        case 0: Write(control, at, 2 * size, mark); break;
                        case 1: Write(control == Jump ? "JUMP" : "RUN", at, 1, mark, (radius - 1) * 2); break;
                    }

                    break;
            }
        }
    }

    private void Write(string text, Vector2 middle, float size, Color color, float width = float.MaxValue)
    {
        size = Math.Min(size, width / Font.TextWidth(text));
        // The letters leave the right and bottom edge of their squares empty.
        _pad.DrawSetTransform((middle - (new Vector2(Font.TextWidth(text) - 1, 7) * size / 2)).Round(), 0, Vector2.One * size);
        Font.Draw(_pad, text, Vector2.Zero, color);
        _pad.DrawSetTransform(Vector2.Zero);
    }
}
