using Godot;
using Nescafe;
using System;

namespace Smb2Godot;

/// <summary>
/// Playing with the mouse, and how the cursor looks and behaves. Works like
/// Super Mario Bros. Definitive Edition: a click in a level takes over, and
/// the keyboard or a controller takes the controls back.
/// </summary>
public partial class Main
{
    private const int RunDistance = 72;
    private const int UpDistance = 28; // SMB2 needs Up and Down for climbing, so pointing there works too
    private const double WheelUpTime = 0.2;
    private static readonly int[] StopDistances = { 6, 14, 30 };
    private static readonly double[] IdleTimes = { 0, 2, 5 };
    public static readonly Color[] CursorColors = { Colors.White, new("f83800"), new("38b838"), new("f8b800"), new("5c94fc") };

    // X is the outline and o the filling. The first character is the point.
    private static readonly string[] ArrowCursor =
    {
        "X", "XX", "XoX", "XooX", "XoooX", "XooooX", "XoooooX", "XooooooX", "XoooooXXX", "XooXooX", "XoX XooX", "XX  XooX", "X    XX",
    };

    private static readonly string[] GloveCursor =
    {
        "   XX", "  XooX", "  XooX", "  XooX", "  XooXXX", "  XooXooXXX", "XXXooXooXooX", "XooooooooooX", "XooooooooooX",
        " XoooooooooX", "  XoooooooX", "   XoooooX", "   XXXXXXX",
    };

    private bool _mouseActive;
    private bool _mouseLeft;
    private bool _mouseRight;
    private bool _mouseMiddle;
    private bool _mouseLeftTap;
    private bool _mouseRightTap;
    private bool _mouseWalking;
    private double _mouseUp;
    private double _mouseIdle;
    private (int, int, int) _cursorShown;

    private bool MousePlays => _mouseActive && _settings["mouse/play"] == 1;

    /// <summary>Whether to offer a pause button: the mouse has none of its own.</summary>
    public bool ShowsPauseButton => !_menu.IsOpen && MousePlays && _screen == GameScreen.Level;

    /// <summary>The pause button, from the corner of the picture.</summary>
    public static readonly Vector2 PauseButtonSize = new(16, 16);
    public Vector2 PauseButton => new(_menu.ViewSize.X - 22, 6);

    // Everybody can chat with a click, as long as the mouse is in use.
    private const double ChatButtonTime = 3;
    public static readonly Vector2 ChatButtonSize = new(16, 14);
    public bool ShowsChatButton => _menu.CanChat && !_touch.Visible && _mouseIdle < ChatButtonTime && _settings["mouse/menus"] == 1;
    public Vector2 ChatButton => _menu.ViewSize - ChatButtonSize - new Vector2(4, _settings["visuals/show_buttons"] == 1 && ShowsLevel ? 26 : 4);

    // How far a finger goes to move on by one character, and the least that isn't a tap
    private const float SwipeStep = 48, SwipeLeast = 14;
    private Vector2? _swipeFrom;
    private bool _swiped;
    private int _swipes;
    private int _swipeTimer;

    /// <summary>A finger goes through the characters like through pages. A tap chooses one, when it is let go.</summary>
    private bool SwipeCharacters(InputEventMouse finger)
    {
        if (finger.Device != (int)InputEvent.DeviceIdEmulation || _screen != GameScreen.CharacterSelect || _party.Active)
        {
            _swipeFrom = null;
            return false;
        }

        var point = ((InputEventMouse)MakeInputLocal(finger)).Position;

        if (finger is InputEventMouseButton { Pressed: true })
        {
            (_swipeFrom, _swiped) = (point, false);
            return true;
        }

        if (_swipeFrom is not { } from)
        {
            return false;
        }

        var across = point.X - from.X;
        var ends = finger is InputEventMouseButton;

        if (Math.Abs(across) >= SwipeStep || (ends && !_swiped && Math.Abs(across) >= SwipeLeast))
        {
            _swiped = true;
            _swipes -= Math.Sign(across);
            _swipeFrom = from + new Vector2(SwipeStep * Math.Sign(across), 0);
        }
        else if (ends && !_swiped)
        {
            ClickScreen(point);
        }

        if (ends)
        {
            _swipeFrom = null;
        }

        return true;
    }

    private void StopMouse()
    {
        _swipes = _swipeTimer = 0;
        _mouseLeft = _mouseRight = _mouseMiddle = _mouseWalking = false;
        _mouseLeftTap = _mouseRightTap = false;
        _mouseUp = 0;
    }

    /// <summary>
    /// The character walks towards the pointer. One button jumps, the other
    /// runs, picks up and throws. The wheel turned up is Up, the middle button
    /// Down; pointing straight above or below the character is as well.
    /// </summary>
    private int ReadMouse(int number, int playerX, int playerY)
    {
        var (left, right) = (_mouseLeft || _mouseLeftTap, _mouseRight || _mouseRightTap);
        var (jump, run) = _settings["mouse/play_buttons"] == 0 ? (left, right) : (right, left);
        var held = (jump ? 0x80 : 0) | (run ? 0x40 : 0);
        var player = _origin + SeenAt(PlaceOf(number, playerX + 8, playerY + 16));
        var away = GetLocalMousePosition() - player;

        // Once walking, go all the way instead of stopping and starting.
        var stop = StopDistances[_settings["mouse/play_distance"]] / (_mouseWalking ? 2 : 1);
        _mouseWalking = Math.Abs(away.X) > stop;

        if (_mouseWalking)
        {
            held |= away.X < 0 ? 2 : 1;
        }
        else if (Math.Abs(away.Y) >= UpDistance)
        {
            held |= away.Y < 0 ? 8 : 4;
        }

        if (_settings["mouse/play_run"] == 1 && Math.Abs(away.X) > RunDistance)
        {
            held |= 0x40;
        }

        held |= _mouseMiddle ? 4 : 0;

        return _mouseUp > 0 ? (held & ~4) | 8 : held;
    }

    private void HandleMouse(InputEventMouseButton mouse)
    {
        var point = ((InputEventMouseButton)MakeInputLocal(mouse)).Position;
        var click = mouse.Pressed && mouse.ButtonIndex == MouseButton.Left;

        if (click && _screen == GameScreen.Title)
        {
            TryOpenMenu();
            return;
        }

        // The buttons at the side of the mouse, or the one in the corner.
        if (mouse.Pressed && (mouse.ButtonIndex is MouseButton.Xbutton1 or MouseButton.Xbutton2
            || (click && ShowsPauseButton && new Rect2(PauseButton, PauseButtonSize).Grow(3).HasPoint(point))))
        {
            TryOpenMenu();
            return;
        }

        if (_screen == GameScreen.Level)
        {
            if (!ShootWithMouse(mouse))
            {
                PlayWithMouse(mouse);
            }
        }
        else if (mouse.Pressed && _extras.Betting != null && mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            _extras.BetSteps += mouse.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
        }
        else if (click && _settings["mouse/menus"] == 1)
        {
            ClickScreen(point);
        }
    }

    private void PlayWithMouse(InputEventMouseButton mouse)
    {
        if (_settings["mouse/play"] == 0)
        {
            return;
        }

        _mouseActive |= mouse.Pressed;

        switch (mouse.ButtonIndex)
        {
            case MouseButton.Left:
                _mouseLeft = mouse.Pressed;
                _mouseLeftTap |= mouse.Pressed;
                break;

            case MouseButton.Right:
                _mouseRight = mouse.Pressed;
                _mouseRightTap |= mouse.Pressed;
                break;

            case MouseButton.Middle:
                _mouseMiddle = mouse.Pressed;
                break;

            case MouseButton.WheelUp:
                _mouseUp = WheelUpTime;
                break;
        }
    }

    /// <summary>A click on one of the game's own screens between levels.</summary>
    private void ClickScreen(Vector2 point)
    {
        switch (_screen)
        {
            case GameScreen.CharacterSelect:
                // The characters stand 32 pixels apart, starting at x = 80.
                var across = point.X - _renderer.NesLeft;
                var place = Math.Clamp((int)(across - 64) / 32, 0, 3);

                if (_renderer.Style?.StageSide(across) is { } side)
                {
                    place = (Array.IndexOf(CharacterOrder, _console.CpuMemory.Read(CurrentCharacter) & 3) + side + 4) % 4;
                }

                var character = CharacterOrder[place];

                if (_party.Active)
                {
                    var player = Array.IndexOf(_devices, GameSettings.Keyboard);

                    if (player >= 0)
                    {
                        _party.Pick(player, character);
                    }

                    break;
                }

                _characterTarget = character;
                _characterTimer = 0;
                break;

            case GameScreen.GameOver:
                // CONTINUE is on the line at y = 88 and RETRY at y = 104.
                var line = point - _origin;
                var choice = (_renderer.Style?.ToNes(line) ?? line).Y < 100 ? 0 : 1;

                if (_console.CpuMemory.Read(GameOverChoice) != choice)
                {
                    _mouseTapSelect = 4;
                }
                else
                {
                    _mouseTapStart = 4;
                }

                break;

            case GameScreen.Other:
                _mouseTapA = 4;
                break;
        }
    }

    // --- The cursor ----------------------------------------------------------

    private void UpdateCursor(double delta)
    {
        _mouseIdle += delta;
        _mouseUp -= delta;

        var idle = _settings["mouse/hide_idle"];
        var hide = (idle > 0 && _mouseIdle > IdleTimes[idle])
            || (_settings["mouse/hide_play"] == 1 && !_menu.IsOpen && !_mouseActive && _mouseIdle > 1);
        var confine = _settings["mouse/confine"] == 2 || (_settings["mouse/confine"] == 1 && _settings["video/mode"] == 3);

        var mode = (confine, hide) switch
        {
            (true, true) => Input.MouseModeEnum.ConfinedHidden,
            (true, false) => Input.MouseModeEnum.Confined,
            (false, true) => Input.MouseModeEnum.Hidden,
            _ => Input.MouseModeEnum.Visible,
        };

        if (Input.MouseMode != mode)
        {
            Input.MouseMode = mode;
        }

        var look = (_settings["mouse/cursor_style"], _settings["mouse/cursor_size"], _settings["mouse/cursor_colour"]);

        if (look != _cursorShown && DisplayServer.GetName() != "headless")
        {
            _cursorShown = look;
            var (style, size, color) = look;
            var picture = style == 0 ? null : MakeCursor(style == 1 ? ArrowCursor : GloveCursor, CursorColors[color], size + 1);
            Input.SetCustomMouseCursor(picture, Input.CursorShape.Arrow, style == 2 ? new Vector2(4, 0) * (size + 1) : Vector2.Zero);
        }
    }

    private static ImageTexture MakeCursor(string[] rows, Color color, int scale)
    {
        var width = 0;

        foreach (var row in rows)
        {
            width = Math.Max(width, row.Length);
        }

        var image = Image.CreateEmpty(width, rows.Length, false, Image.Format.Rgba8);

        for (var y = 0; y < rows.Length; y++)
        {
            for (var x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] != ' ')
                {
                    image.SetPixel(x, y, rows[y][x] == 'X' ? Colors.Black : color);
                }
            }
        }

        image.Resize(width * scale, rows.Length * scale, Image.Interpolation.Nearest);
        return ImageTexture.CreateFromImage(image);
    }
}
