using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// The settings and controls of this game. The common ones use the same
/// sections, names, order and values as the other Definitive Edition games;
/// each game keeps its own file, so the values stay separate.
/// </summary>
public sealed class GameSettings
{
    private static string Path => Profiles.At("settings.cfg");
    private const int Version = 7;

    public static readonly Vector2I[] Sizes = { new(256, 240), new(426, 240), new(256, 240) };
    public static readonly int[] FrameLimits = { 0, 60, 120, 144, 240 };
    public static readonly int[] FastForwardMultipliers = { 1, 2, 4 };

    private static readonly (string Section, string Key, int Default, int Max)[] Definitions = new (string, string, int, int)[]
    {
        ("game", "lang", 0, Language.Names.Length - 1),
        ("video", "mode", 0, 3),
        ("video", "hide_bars", 1, 1), // only on Android
        ("video", "size", 1, 2),
        ("video", "visuals", 0, 1),
        ("video", "scaling", 0, 1),
        ("video", "vsync", 1, 1),
        ("video", "drop_shadows", 1, 1),
        ("video", "hud_size", 0, 1),
        ("video", "frame_limit", 0, 4),
        ("video", "show_fps", 0, 1),
        ("audio", "master", 10, 10),
        ("audio", "music", 10, 10),
        ("audio", "sfx", 10, 10),
        ("audio", "extra_bgm", 0, 1),
        ("audio", "skid_sfx", 1, 1),
        ("audio", "extra_sfx", 0, 1),
        ("audio", "pause_bgm", 1, 2),
        ("audio", "music_style", 0, 2),
        ("audio", "sfx_style", 0, 2),
        ("audio", "voices", 0, 1),
        ("audio", "menu_bgm", 1, 1),
        ("audio", "when_not_focused", 1, 1),
        ("visuals", "text_shadows", 1, 1),
        ("visuals", "style", 0, 2),
        ("visuals", "parallax_style", 2, 2),
        ("visuals", "modern_hud", 0, 1),
        ("visuals", "backgrounds_classic", 0, 1),
        ("visuals", "backgrounds_all_stars", 1, 1),
        ("visuals", "backgrounds_advance", 1, 1),
        ("visuals", "visible_timers", 0, 1),
        ("difficulty", "inf_lives", 0, 1),
        ("mouse", "menus", 1, 1),
        ("mouse", "hover", 1, 1),
        ("mouse", "right_click", 1, 1),
        ("mouse", "wheel", 1, 2),
        ("mouse", "play", 1, 1),
        ("mouse", "play_buttons", 0, 1),
        ("mouse", "play_run", 0, 1),
        ("mouse", "play_distance", 1, 2),
        ("mouse", "cursor_style", 0, 2),
        ("mouse", "cursor_size", 1, 3),
        ("mouse", "cursor_colour", 0, 4),
        ("mouse", "hide_idle", 0, 2),
        ("mouse", "hide_play", 1, 1),
        ("mouse", "confine", 0, 2),
        ("touch", "show", 1, 2),
        ("touch", "menus", 1, 1),
        ("touch", "settings", 0, 1),
        ("touch", "menu_side", 1, 2),
        ("touch", "movement", 0, 2),
        ("touch", "move_size", 2, 4),
        ("touch", "button_size", 2, 4),
        ("touch", "side", 0, 1),
        ("touch", "swap", 0, 1),
        ("touch", "run", 0, 2),
        ("touch", "run_button", 0, 1),
        ("touch", "pound_button", 1, 1),
        ("touch", "jump_area", 0, 1),
        ("touch", "slide", 1, 1),
        ("touch", "diagonals", 1, 2),
        ("touch", "dead_zone", 1, 2),
        ("touch", "reach", 1, 2),
        ("touch", "visibility", 2, 4),
        ("touch", "colour", 0, 4),
        ("touch", "look", 0, 2),
        ("touch", "labels", 0, 2),
        ("touch", "fade", 0, 2),
        ("touch", "vibration", 0, 2),
        ("touch", "pause_button", 1, 1),
        ("touch", "back_button", 1, 1),

        ("online", "others_pick", 0, 1),

        // Only in this game
        ("gameplay", "fast_forward", 0, 2),
        ("gameplay", "fast_loading", 1, 1),
        ("gameplay", "slowdown", 0, 1),
        ("gameplay", "short_cards", 1, 1),
        ("gameplay", "skip_bonus", 0, 1),
        ("gameplay", "skip_cutscenes", 0, 1),
        ("gameplay", "join_in_level", 0, 1),
        ("gameplay", "auto_run", 0, 1),
        ("gameplay", "pause_unfocused", 0, 1),
        ("marathon", "ghost", 1, 1),
        ("race", "choice", 0, 2),
        ("race", "level", 0, 19),
        ("race", "bots", 7, 7),
        ("race", "strength", 1, 2),
        ("race", "character", 0, 3),
        ("custom", "grid", 1, 1),
        ("custom", "character", 0, 3),
        ("battle", "strength", 1, 2),
        ("battle", "character", 0, 3),
        ("battle", "previews", 1, 2),
        ("visuals", "level_timer", 0, 1),
        ("visuals", "extra_hud", 0, 1),
        ("visuals", "show_buttons", 0, 1),
        ("visuals", "colours", 0, 3),
        ("visuals", "scanlines", 0, 2),
        ("visuals", "sprite_flicker", 0, 1),
        ("visuals", "title_screen", 0, 1),
        ("visuals", "logo", 0, 1),
        ("visuals", "subtitle", 1, 1),
        ("visuals", "toad", 0, 1),
        ("visuals", "princess", 0, 1),
        ("visuals", "flashes", 1, 1),
        ("visuals", "screen_shake", 1, 1),
        ("difficulty", "start_lives", 0, 4),
        ("difficulty", "inf_continues", 0, 1),
        ("difficulty", "continue_at", 0, 2),
        ("difficulty", "damage", 0, 2),
        ("difficulty", "extra_checkpoints", 0, 1),
        ("difficulty", "exit_lives", 0, 1),
        ("difficulty", "time_limit", 0, 2),
        ("gameplay", "score", 0, 1),
        ("gameplay", "ace_coins", 0, 1),
        ("gameplay", "split_screen", 0, 2),
        ("gameplay", "layout", 0, 1),
        ("gameplay", "robirdo", 0, 1),
        ("gameplay", "multi_bet", 0, 1),
        ("gameplay", "vine_drop", 0, 1),
        ("gameplay", "shell_bounce", 0, 1),
        ("gameplay", "physics", 0, 2),
        ("moveset", "spin_jump", 0, 1),
        ("moveset", "air_twirl", 0, 2),
        ("moveset", "ground_pound", 0, 1),
        ("moveset", "wall_slide", 0, 1),
        ("moveset", "wall_jump", 0, 1),
        ("moveset", "dive", 0, 1),
        ("moveset", "jump_buffer", 0, 1),
        ("moveset", "coyote_time", 0, 1),
        ("difficulty", "more_hearts", 0, 1),
    }.Concat(Modifiers.Groups.SelectMany(g => g.Modifiers).Select(m => ("modifiers", m.Key, 0, m.Choices.Length - 1))).ToArray();

    // It was the button of the Air Twirl, and still is in the settings files, so that everybody keeps their buttons.
    private const string SpinAction = "air_twirl";

    /// <summary>Rebindable actions, in menu order, with their label.</summary>
    public static readonly (string Action, string Label)[] Actions =
    {
        ("jump", "JUMP"), ("run", "RUN"), ("action", "ACTION"),
        ("move_left", "LEFT"), ("move_right", "RIGHT"), ("move_up", "UP"), ("move_down", "DOWN"),
        (SpinAction, "SPIN JUMP"), ("dive", "DIVE"),
        ("portal_blue", "BLUE PORTAL"), ("portal_orange", "ORANGE PORTAL"), ("portal_reset", "CLOSE PORTALS"),
        ("ui_accept", "ACCEPT"), ("ui_back", "BACK"), ("pause", "PAUSE"),
    };

    private static readonly string[][] DefaultKeys =
    {
        new[] { "Z", "" }, new[] { "X", "" }, new[] { "X", "" },
        new[] { "Left", "" }, new[] { "Right", "" }, new[] { "Up", "" }, new[] { "Down", "" },
        new[] { "C", "" }, new[] { "D", "" },
        new[] { "V", "" }, new[] { "B", "" }, new[] { "R", "" },
        new[] { "Z", "" }, new[] { "X", "" }, new[] { "Escape", "" },
    };

    // Controller bindings are a button number, or "axis,direction".
    private static readonly string[][] DefaultPad =
    {
        new[] { "0", "" }, new[] { "2", "" }, new[] { "2", "" },
        new[] { "0,-1", "13" }, new[] { "0,1", "14" }, new[] { "1,-1", "11" }, new[] { "1,1", "12" },
        new[] { "10", "" }, new[] { "9", "" },
        new[] { "4,1", "" }, new[] { "5,1", "" }, new[] { "7", "" },
        new[] { "0", "" }, new[] { "1", "" }, new[] { "6", "" },
    };

    private readonly Dictionary<string, int> _values = new();
    private readonly Dictionary<string, string[]> _keys = new();
    private readonly Dictionary<string, string[]> _pad = new();
    private Window _window;
    private bool _applying;

    public int Deadzone { get; set; } = 50;
    public Vector2I WindowSize { get; private set; } = new(1278, 720);
    /// <summary>The strongest is first, as in the other games.</summary>
    public List<string> ResourcePacks { get; } = new();
    /// <summary>How far the player dragged each touch button from its normal place.</summary>
    public Dictionary<string, Vector2> Moved { get; } = new();

    public int this[string name]
    {
        get => _values[name];
        set => _values[name] = value;
    }

    /// <summary>How the game looks: 0 as on the NES, 1 as in All-Stars, 2 as in Advance.</summary>
    /// <summary>Whether there is scenery behind the levels, for each style.</summary>
    public static readonly string[] BackgroundKeys = { "visuals/backgrounds_classic", "visuals/backgrounds_all_stars", "visuals/backgrounds_advance" };

    public int VisualStyle => _values.GetValueOrDefault("visuals/style");

    public GameSettings()
    {
        ResetValues();
    }

    private void ResetValues()
    {
        foreach (var d in Definitions)
        {
            _values[d.Section + "/" + d.Key] = d.Default;
        }

        if (Touch.SmallScreen)
        {
            _values["video/size"] = 2; // the whole screen
            _values["video/scaling"] = 1;
        }

        Deadzone = 50;
        Moved.Clear();
        ResetBindings(false);
        ResetBindings(true);
    }

    public void ResetBindings(bool controller)
    {
        for (var i = 0; i < Actions.Length; i++)
        {
            var source = controller ? DefaultPad[i] : DefaultKeys[i];
            (controller ? _pad : _keys)[Actions[i].Action] = (string[])source.Clone();
        }
    }

    public string[] Bindings(string action, bool controller) => (controller ? _pad : _keys)[action];

    // --- Reading input -------------------------------------------------------

    private static readonly Dictionary<string, Key> KeyCodes = new();

    private static Key KeyCode(string name)
    {
        if (!KeyCodes.TryGetValue(name, out var code))
        {
            KeyCodes[name] = code = OS.FindKeycodeFromString(name);
        }

        return code;
    }

    public bool IsPressed(string action)
    {
        foreach (var name in _keys[action])
        {
            if (name != "" && Input.IsKeyPressed(KeyCode(name)))
            {
                return true;
            }
        }

        return IsPadPressed(action) || PlayActions.Any(a => a.Action == action && (Touch.Held & a.Bit) != 0);
    }

    private bool IsPadPressed(string action)
    {
        return Pads().Any(device => _pad[action].Any(name => IsPadPressed(device, name)));
    }

    /// <summary>Whether a controller holds an action, or the fixed menu button or stick for it.</summary>
    public bool IsPadPressed(string action, JoyButton button, JoyAxis axis, int direction)
    {
        return IsPadPressed(action)
            || Pads().Any(d => Input.IsJoyButtonPressed(d, button) || Input.GetJoyAxis(d, axis) * direction > 0.5f);
    }

    // Scripted test input arrives as controller 0 without one being connected.
    private static IEnumerable<int> Pads() => Input.GetConnectedJoypads().Append(0).Distinct();

    private bool IsPadPressed(int device, string binding)
    {
        if (binding == "")
        {
            return false;
        }

        if (ParseAxis(binding, out var axis, out var direction))
        {
            // Never treat a resting stick as pressed, even with no deadzone.
            return Input.GetJoyAxis(device, axis) * direction >= Math.Max(0.05f, Deadzone / 100f);
        }

        return int.TryParse(binding, out var button) && Input.IsJoyButtonPressed(device, (JoyButton)button);
    }

    // --- Playing together ----------------------------------------------------

    /// <summary>Everybody's own buttons: "keys", "keys2" (a second player on the keyboard) or "pad" and a number.</summary>
    public const string Keyboard = "keys";
    public const string SecondKeyboard = "keys2";
    public const string Pad = "pad";

    // As bits, the way the game stores a controller
    private static readonly (string Action, int Bit)[] PlayActions =
    {
        ("jump", 0x80), ("run", 0x40), ("action", 0x40),
        ("move_up", 8), ("move_down", 4), ("move_left", 2), ("move_right", 1), (SpinAction, Touch.SpinBit), ("dive", Touch.DiveBit),
    };

    // Fixed keys for sharing the keyboard: jump, run, up, down, left, right, and the added moves
    private static readonly int[] SetBits = { 0x80, 0x40, 8, 4, 2, 1, Touch.SpinBit, Touch.DiveBit };
    private static readonly Key[][] KeySets =
    {
        new[] { Key.G, Key.F, Key.W, Key.S, Key.A, Key.D, Key.H, Key.V },
        new[] { Key.Period, Key.Comma, Key.Up, Key.Down, Key.Left, Key.Right, Key.Slash, Key.M },
    };

    /// <summary>The keys that do not get in the way of the first player's own.</summary>
    private int SecondSet
    {
        get
        {
            var used = PlayActions.Select(a => a.Action).Append("pause").SelectMany(a => _keys[a])
                .Where(n => n != "").Select(n => KeyCode(n)).ToHashSet();
            return KeySets[0].Any(used.Contains) && !KeySets[1].Any(used.Contains) ? 1 : 0;
        }
    }

    /// <summary>For testing: what players without a device of their own hold.</summary>
    public static Dictionary<string, byte> Tested { get; } = new();

    public Key SecondJumpKey => KeySets[SecondSet][0];

    /// <summary>The same for the buttons of the added moves, as <see cref="Moveset"/> knows them.</summary>
    public int ReadMoves(string device, bool shared)
    {
        var held = (device == Keyboard ? Touch.Held : 0) | ReadSet(device, shared);

        foreach (var (action, bit) in PlayActions)
        {
            if (bit >= Touch.SpinBit && (device == Keyboard
                ? _keys[action].Any(n => n != "" && Input.IsKeyPressed(KeyCode(n)))
                : device.StartsWith(Pad) && _pad[action].Any(n => IsPadPressed(int.Parse(device[Pad.Length..]), n))))
            {
                held |= bit;
            }
        }

        return MovesOf(held);
    }

    /// <summary>The same for who plays alone, on any device.</summary>
    public int ReadMoves() => (IsPressed(SpinAction) ? Moveset.SpinButton : 0) | (IsPressed("dive") ? Moveset.DiveButton : 0) | MovesOf(Touch.Held);

    private static int MovesOf(int held) => ((held & Touch.SpinBit) != 0 ? Moveset.SpinButton : 0) | ((held & Touch.DiveBit) != 0 ? Moveset.DiveButton : 0)
        | ((held & Touch.PoundBit) != 0 ? Moveset.PoundButton : 0) | ((held & Touch.OnlyDownBit) != 0 ? Moveset.OnlyDown : 0);

    private int ReadSet(string device, bool shared)
    {
        var held = 0;

        if (device == SecondKeyboard || (device == Keyboard && shared))
        {
            var set = KeySets[device == SecondKeyboard ? SecondSet : 1 - SecondSet];

            for (var i = 0; i < set.Length; i++)
            {
                held |= Input.IsKeyPressed(set[i]) ? SetBits[i] : 0;
            }
        }

        return held;
    }

    /// <summary>The device whose jump button this is, or null.</summary>
    public string DeviceThatJumped(InputEvent @event) => @event switch
    {
        InputEventKey { Pressed: true, Echo: false } key when Matches("jump", key) => Keyboard,
        InputEventKey { Pressed: true, Echo: false } key when key.Keycode == SecondJumpKey => SecondKeyboard,
        InputEventJoypadButton { Pressed: true } button when Matches("jump", button) => Pad + button.Device,
        _ => null,
    };

    /// <summary>What is held on a device. When two share the keyboard, the first gets the other set of keys as well.</summary>
    public byte ReadDevice(string device, bool shared)
    {
        if (Tested.TryGetValue(device, out var tested))
        {
            return tested;
        }

        var held = ReadSet(device, shared) & 0xFF;

        foreach (var (action, bit) in PlayActions)
        {
            var down = device == Keyboard
                ? _keys[action].Any(n => n != "" && Input.IsKeyPressed(KeyCode(n)))
                : device.StartsWith(Pad) && _pad[action].Any(n => IsPadPressed(int.Parse(device[Pad.Length..]), n));
            held |= down && bit < Touch.SpinBit ? bit : 0;
        }

        return CleanDirections(device == Keyboard ? held | Touch.Held : held);
    }

    /// <summary>A real NES pad cannot press opposite directions, and SMB2 glitches if it does.</summary>
    public static byte CleanDirections(int held)
    {
        held &= (held & 0x0C) == 0x0C ? ~0x0C : ~0;
        return (byte)(held & ((held & 3) == 3 ? ~3 : ~0));
    }

    public static string DeviceName(string device) => device switch
    {
        Keyboard => Touch.Phone ? "TOUCH SCREEN" : "KEYBOARD",
        SecondKeyboard => "KEYBOARD 2",
        _ => "CONTROLLER " + (int.TryParse(device[Pad.Length..], out var number) ? number + 1 : device),
    };

    /// <summary>Whether a key or button press belongs to an action.</summary>
    public bool Matches(string action, InputEvent @event)
    {
        return @event switch
        {
            InputEventKey key => _keys[action].Any(n => n != "" && KeyCode(n) == key.Keycode),
            InputEventJoypadButton button => _pad[action].Contains(((int)button.ButtonIndex).ToString()),
            _ => false,
        };
    }

    public static bool ParseAxis(string binding, out JoyAxis axis, out int direction)
    {
        var parts = binding.Split(',');
        axis = JoyAxis.Invalid;
        direction = 0;

        if (parts.Length != 2 || !int.TryParse(parts[0], out var number) || !int.TryParse(parts[1], out direction))
        {
            return false;
        }

        axis = (JoyAxis)number;
        return true;
    }

    /// <summary>
    /// Assigns a binding. If another action already used it as its only
    /// binding the two swap, so no action is ever left without a control.
    /// </summary>
    public void Bind(string action, bool controller, int slot, string binding)
    {
        var map = controller ? _pad : _keys;

        if (map[action][1 - slot] == binding)
        {
            map[action][1 - slot] = "";
        }

        if (binding == "" && map[action][1 - slot] == "")
        {
            return;
        }

        var previous = map[action][slot];
        var clashes = Actions.Select(a => a.Action)
            .Where(o => o != action && Conflicts(o, action) && binding != "" && map[o].Contains(binding))
            .ToList();

        // Refuse to take another action's only control when there is nothing to give back.
        if (previous == "" && clashes.Any(o => map[o].Contains("")))
        {
            return;
        }

        foreach (var other in clashes)
        {
            map[other][Array.IndexOf(map[other], binding)] = map[other].Contains("") ? previous : "";
        }

        map[action][slot] = binding;
    }

    // Menu actions may reuse game buttons, and run and action are the same NES button.
    private static bool Conflicts(string a, string b)
    {
        static int Group(string action) => action switch { "ui_accept" or "ui_back" => 1, _ => 0 };
        return Group(a) == Group(b) && !(a is "run" or "action" && b is "run" or "action");
    }

    /// <summary>The file progress is saved in, from 1 to 3.</summary>
    public int SaveSlot { get; set; } = 1;

    // --- Online --------------------------------------------------------------

    public string OnlineName { get; set; } = "";

    /// <summary>The code that was typed last.</summary>
    public string OnlineAddress { get; set; } = "";

    // --- Applying ------------------------------------------------------------

    public void Attach(Window window)
    {
        _window = window;
        ApplyWindow();
        Apply();
    }

    private bool _fine, _everyone, _tall;

    /// <summary>Whether the picture has more pixels than usual, as with a view for each of four players.</summary>
    public bool Fine
    {
        set
        {
            if (_fine != value)
            {
                _fine = value;
                Apply();
            }
        }
    }

    /// <summary>Whether there has to be room for the other players of a battle, beside the level or above it.</summary>
    public bool Everyone
    {
        set
        {
            var tall = _window.Size.Y > _window.Size.X;

            if (_everyone != value || (value && _tall != tall))
            {
                (_everyone, _tall) = (value, tall);
                Apply();
            }
        }
    }

    private static readonly Vector2I Beside = new(426, 240), Above = new(256, 375);

    /// <summary>Applies everything except the window's mode and size.</summary>
    public void Apply()
    {
        Language.Use(this["game/lang"]);
        var size = this["video/size"];
        var smooth = this["video/visuals"] == 1 || this["visuals/scanlines"] > 0 || _fine; // these need the window's own pixels

        _window.ContentScaleSize = _everyone ? _tall ? Above : Beside : Sizes[size];
        _window.ContentScaleAspect = size == 2 ? Window.ContentScaleAspectEnum.Expand : Window.ContentScaleAspectEnum.Keep;
        
        // Whole steps would leave a black border all around on a phone, whatever the settings from another device say.
        _window.ContentScaleStretch = this["video/scaling"] == 0 && !Touch.SmallScreen
            ? Window.ContentScaleStretchEnum.Integer
            : Window.ContentScaleStretchEnum.Fractional;
        _window.ContentScaleMode = smooth ? Window.ContentScaleModeEnum.CanvasItems : Window.ContentScaleModeEnum.Viewport;

        DisplayServer.WindowSetVsyncMode(this["video/vsync"] == 1 ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = FrameLimits[this["video/frame_limit"]];

        AudioServer.SetBusVolumeLinear(0, this["audio/master"] / 10f);
    }

    /// <summary>Applies the window mode. Only called when it changes, so the window is not reset by other settings.</summary>
    public void ApplyWindow()
    {
        if (WebPage.Is)
        {
            return; // the page is the window
        }

        if (Touch.Phone)
        {
            if (OS.GetName() == "Android")
            {
                DisplayServer.WindowSetMode(this["video/hide_bars"] == 1 ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
            }

            return;
        }

        _applying = true;

        switch (this["video/mode"])
        {
            case 0:
                _window.Mode = Window.ModeEnum.Windowed;
                _window.Borderless = false;
                _window.Size = FitToScreen(WindowSize);
                _window.MoveToCenter();
                break;

            case 1:
                _window.Borderless = false;
                _window.Mode = Window.ModeEnum.Maximized;
                break;

            case 2:
                var screen = _window.CurrentScreen;
                _window.Mode = Window.ModeEnum.Windowed;
                _window.Borderless = true;
                _window.Position = DisplayServer.ScreenGetPosition(screen);
                _window.Size = DisplayServer.ScreenGetSize(screen);
                break;

            case 3:
                _window.Mode = Window.ModeEnum.Fullscreen;
                break;
        }

        _applying = false;
    }

    private Vector2I FitToScreen(Vector2I size)
    {
        var usable = DisplayServer.ScreenGetUsableRect(_window.CurrentScreen).Size;
        return usable.X <= 0 ? size : new Vector2I(Math.Clamp(size.X, 256, usable.X), Math.Clamp(size.Y, 240, usable.Y));
    }

    /// <summary>Remembers the size and mode the player gave the window.</summary>
    public void OnWindowResized()
    {
        if (_applying || Touch.Phone || WebPage.Is || this["video/mode"] >= 2)
        {
            return;
        }

        if (_window.Mode == Window.ModeEnum.Maximized)
        {
            this["video/mode"] = 1;
        }
        else if (_window.Mode == Window.ModeEnum.Windowed)
        {
            this["video/mode"] = 0;
            WindowSize = _window.Size;
        }
    }

    public void ToggleFullscreen()
    {
        this["video/mode"] = this["video/mode"] == 3 ? 0 : 3;
        ApplyWindow();
        Save();
    }

    public void Reset()
    {
        var language = this["game/lang"];
        ResetValues();
        this["game/lang"] = language;
        WindowSize = new Vector2I(1278, 720);
        ApplyWindow();
        Apply();
        Save();
    }

    // --- Saving --------------------------------------------------------------

    /// <summary>The settings were saved.</summary>
    public event Action Saved;

    // These belong to one device: its screen.
    private static readonly string[] OfDevice =
    {
        "video/mode", "video/hide_bars", "video/size", "video/scaling", "video/vsync", "video/frame_limit",
    };

    /// <summary>What the devices of one player can have in common, by name.</summary>
    public IEnumerable<(string Name, string Value)> Shared()
    {
        foreach (var d in Definitions)
        {
            var name = d.Section + "/" + d.Key;

            if (!OfDevice.Contains(name))
            {
                yield return (name, _values[name].ToString());
            }
        }

        yield return ("controller/deadzone", Deadzone.ToString());

        foreach (var (action, _) in Actions)
        {
            yield return ("keyboard/" + action, string.Join('|', _keys[action]));
            yield return ("controller/" + action, string.Join('|', _pad[action]));
        }
    }

    public void UseShared(Dictionary<string, string> values)
    {
        foreach (var d in Definitions)
        {
            var name = d.Section + "/" + d.Key;

            if (!OfDevice.Contains(name) && values.TryGetValue(name, out var text) && int.TryParse(text, out var value))
            {
                _values[name] = Math.Clamp(value, 0, d.Max);
            }
        }

        if (!values.ContainsKey("moveset/wall_slide") && values.ContainsKey("moveset/wall_jump"))
        {
            _values["moveset/wall_slide"] = _values["moveset/wall_jump"]; // from a device where they are still one option
        }

        if (!values.ContainsKey("moveset/spin_jump") && values.ContainsKey("moveset/air_twirl"))
        {
            _values["moveset/spin_jump"] = _values["moveset/air_twirl"] = Math.Min(_values["moveset/air_twirl"], 1);
        }

        if (values.TryGetValue("controller/deadzone", out var zone) && int.TryParse(zone, out var percent))
        {
            Deadzone = Math.Clamp(percent, 0, 100);
        }

        foreach (var (action, _) in Actions)
        {
            foreach (var (section, map) in new[] { ("keyboard", _keys), ("controller", _pad) })
            {
                if (values.TryGetValue(section + "/" + action, out var both) && both.Split('|') is { Length: 2 } parts && parts.Any(p => p != ""))
                {
                    map[action] = parts;
                }
            }
        }

        Save();
    }

    public void Save()
    {
        var config = new ConfigFile();
        config.SetValue("meta", "version", Version);

        foreach (var d in Definitions)
        {
            config.SetValue(d.Section, d.Key, _values[d.Section + "/" + d.Key]);
        }

        config.SetValue("video", "window_size", new Godot.Collections.Array { WindowSize.X, WindowSize.Y });
        config.SetValue("controller", "deadzone", Deadzone / 100.0);
        config.SetValue("visuals", "resource_packs", ResourcePacks.ToArray());
        config.SetValue("game", "save_slot", SaveSlot);

        var moved = new Godot.Collections.Dictionary();

        foreach (var (control, change) in Moved)
        {
            moved[control] = change;
        }

        config.SetValue("touch", "moved", moved);
        config.SetValue("online", "name", OnlineName);
        config.SetValue("online", "address", OnlineAddress);

        foreach (var (action, _) in Actions)
        {
            config.SetValue("keyboard", action, _keys[action]);
            config.SetValue("controller", action, _pad[action]);
        }

        if (config.Save(Path) != Error.Ok)
        {
            GD.PushWarning("Could not save the settings.");
        }

        Saved?.Invoke();
    }

    /// <summary>Everything of another profile. The window stays as it is.</summary>
    public void LoadProfile()
    {
        var window = WindowSize;
        ResetValues();
        ResourcePacks.Clear();
        SaveSlot = 1;
        Load();
        WindowSize = window;
        ApplyWindow();
        Apply();
    }

    public void Load()
    {
        var config = new ConfigFile();

        if (config.Load(Path) != Error.Ok)
        {
            return;
        }

        var version = config.GetValue("meta", "version", 0).AsInt32();

        if (version < 2)
        {
            LoadOldFormat(config);
            Save();
            return;
        }

        foreach (var d in Definitions)
        {
            _values[d.Section + "/" + d.Key] = Math.Clamp(config.GetValue(d.Section, d.Key, d.Default).AsInt32(), 0, d.Max);
        }

        if (version < 4)
        {
            _values["audio/menu_bgm"] = 1; // it used to be off unless chosen
        }

        if (version < 5)
        {
            _values["video/size"] = WithoutSpecial(config.GetValue("video", "size", 2).AsInt32());
        }

        if (version < 6)
        {
            _values["moveset/wall_slide"] = _values["moveset/wall_jump"]; // they used to be one option
        }

        if (version < 7)
        {
            _values["moveset/spin_jump"] = _values["moveset/air_twirl"]; // so did these, and the twirl is on Jump then
        }

        // Mouse play used to be a gameplay option.
        if (!config.HasSectionKey("mouse", "play") && config.HasSectionKey("gameplay", "mouse_control"))
        {
            _values["mouse/play"] = Math.Clamp(config.GetValue("gameplay", "mouse_control").AsInt32(), 0, 1);
        }

        SaveSlot = Math.Clamp(config.GetValue("game", "save_slot", 1).AsInt32(), 1, 3);

        var size = config.GetValue("video", "window_size", new Godot.Collections.Array()).AsGodotArray();

        if (size.Count == 2)
        {
            WindowSize = new Vector2I(Math.Max(256, size[0].AsInt32()), Math.Max(240, size[1].AsInt32()));
        }

        Deadzone = Math.Clamp((int)Math.Round(config.GetValue("controller", "deadzone", 0.5).AsDouble() * 100), 0, 100);
        ResourcePacks.AddRange(config.GetValue("visuals", "resource_packs", Array.Empty<string>()).AsStringArray());

        if (version < 3)
        {
            ResourcePacks.Reverse(); // the strongest used to be last
        }

        foreach (var (control, change) in config.GetValue("touch", "moved", new Godot.Collections.Dictionary()).AsGodotDictionary())
        {
            if (change.VariantType == Variant.Type.Vector2 && change.AsVector2().IsFinite())
            {
                Moved[control.AsString()] = change.AsVector2();
            }
        }

        OnlineName = Online.Clean(config.GetValue("online", "name", OnlineName).AsString(), Online.NameLength);
        OnlineAddress = config.GetValue("online", "address", "").AsString();

        foreach (var (action, _) in Actions)
        {
            LoadBinding(config, "keyboard", action, _keys);
            LoadBinding(config, "controller", action, _pad);
        }
    }

    /// <summary>There used to be a size between the first and widescreen, which widescreen now stands in for.</summary>
    private static int WithoutSpecial(int size) => Math.Clamp(size == 0 ? 0 : Math.Max(size, 2) - 1, 0, 2);

    private static void LoadBinding(ConfigFile config, string section, string action, Dictionary<string, string[]> map)
    {
        var stored = config.GetValue(section, action, map[action]).AsStringArray();

        if (stored.Length == 2 && stored.Any(b => b != ""))
        {
            map[action] = stored;
        }
    }

    /// <summary>Carries over a settings file written before the settings were made common.</summary>
    private void LoadOldFormat(ConfigFile config)
    {
        void Take(string name, string section, string key, int max, Func<Variant, int> convert)
        {
            if (config.HasSectionKey(section, key))
            {
                _values[name] = Math.Clamp(convert(config.GetValue(section, key)), 0, max);
            }
        }

        static int Flag(Variant v) => v.AsBool() ? 1 : 0;

        Take("video/mode", "video", "mode", 3, v => v.AsInt32());
        Take("video/size", "video", "aspect", 2, v => WithoutSpecial(v.AsInt32()));
        Take("video/visuals", "video", "smooth", 1, Flag);
        Take("video/vsync", "video", "vsync", 1, Flag);
        Take("video/frame_limit", "video", "framelimit", 4, v => v.AsInt32());
        Take("video/show_fps", "video", "visible_fps", 1, Flag);
        Take("audio/master", "audio", "volume", 10, v => (int)Math.Round(v.AsInt32() / 10.0));
        Take("visuals/text_shadows", "visuals", "text_shadows", 1, Flag);
        Take("difficulty/inf_lives", "cheats", "infinite_lives", 1, Flag);
        Take("gameplay/fast_forward", "gameplay", "fast_forward", 2, v => v.AsInt32());

        // Widescreen always filled the window before, whatever the scaling option said.
        _values["video/scaling"] = _values["video/size"] >= 1 || Flag(config.GetValue("video", "integer_scaling", true)) == 0 ? 1 : 0;

        if (config.HasSectionKey("input", "deadzone"))
        {
            Deadzone = Math.Clamp(config.GetValue("input", "deadzone").AsInt32(), 0, 100);
        }

        foreach (var (action, label) in Actions)
        {
            var key = label.ToLowerInvariant();

            // Enter used to be the pause key; Escape and Enter both pause now.
            if (config.HasSectionKey("input", key))
            {
                var code = (Key)config.GetValue("input", key).AsInt64();

                if (code != Key.None && !(action == "pause" && code == Key.Enter))
                {
                    _keys[action][0] = OS.GetKeycodeString(code);
                }
            }
        }
    }
}
