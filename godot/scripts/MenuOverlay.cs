using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Smb2Godot;

/// <summary>
/// The title menu, the pause menu and the settings, drawn over the game with
/// the game's own font. Works with keyboard, controller and mouse.
/// </summary>
public partial class MenuOverlay : Node2D
{
    public enum Page
    {
        Title, Pause, Character, Modifiers, Settings, Achievements, Extras, Credits, Place, Connect, Counts, Local, Join, Players, Online, Wifi, Code, Profiles, DeleteProfile, Text,
        Files, Modes, StoryMode, Marathon, RunType, Levels, Results, Race, RaceCast, RaceVote, RaceDrawn, RaceResult, Battle, BattleHow, BattleResult,
        Custom, CustomLevel, CustomResult, Editor, EditorLevel, EditorArea, EditorExit, EditorLeave,
        Account, AccountForm, AccountCode, Saves, Mods, Devices, Linking, Unlink, Send, Updates,
    }

    private sealed class MenuItem
    {
        public string Id = "";          // tells rows with the same label apart
        public int Letters = 18;        // room for the value
        public string Label = "";
        public string Help = "";
        public Func<string> HelpNow;   // instead, if it depends on the value
        public Func<string> Value;
        public Action Activate;
        public Action<int> Adjust;
        public Func<int> Slider;        // 0-10
        public Action<int> SetSlider;
        public bool Field;              // shows that it is empty
        public string Binding;          // action rebound by this row
        public Func<(bool Left, bool Right)> Ways; // where a choice can still go
    }

    /// <summary>The menu under the line for a chat message.</summary>
    private sealed record Behind(Page Root, Page Page, List<MenuItem> Items, int Selected, int Scroll);

    private const int RowHeight = 12;
    private const int VisibleRows = 11;
    private const int SliderLeft = 144;
    private const int SliderStep = 6;
    private const double RepeatDelay = 0.4;
    private const double RepeatInterval = 0.1;
    private const double RebindTime = 3;
    private const double QuitTime = 2;      // how long Back is held in the first menu to leave the game
    private const int LineLetters = 26;     // in the settings, for a name and its value

    private static readonly Rect2 Panel = new(12, 14, 232, 212);
    private const int HeaderY = 26;
    private const int RowsY = 48;
    private const int LabelX = 24;
    private const int ValueRight = 232;
    private static readonly int[] SlotX = { 96, 168 };

    // The same tabs, in the same order, as Super Mario Bros. Definitive Edition.
    private static readonly string[] TabNames = new[]
    {
        "VIDEO", "AUDIO", "VISUALS", "RESOURCE PACKS", "GAMEPLAY", "MOVESET",
        "DIFFICULTY", "KEYBOARD", "CONTROLLER", Touch.Wanted ? "TOUCH" : "MOUSE", "DATA",
    };

    private static readonly string[] OnOff = { "OFF", "ON" };
    private static readonly string[] TouchSizes = { "TINY", "SMALL", "NORMAL", "LARGE", "HUGE" };

    private static readonly string[] RomHashes =
    {
        "47ba60fad332fdea5ae44b7979fe1ee78de1d316ee027fea2ad5fe3c0d86f25a",
        "6ca47e9da206914730895e45fef4f7393e59772c1c80e9b9befc1a01d7ecf724",
    };

    private static readonly string[] Credits =
    {
        "SUPER MARIO BROS. 2", "DEFINITIVE EDITION", "",
        "ORIGINAL GAME", "NINTENDO", "",
        "DISASSEMBLY", "XKEEPER", "",
        "NES CORE", "NESCAFE", "",
        "BLUE TOAD AND TOADETTE", "GLACIALSIREN484", "",
        "PORTAL GUN", "MARI0 BY STABYOURSELF", "",
        "ONLINE ROOMS", "WEBRTC NATIVE", "LIBDATACHANNEL",
    };

    private static readonly Rect2 IntroPanel = new(36, 34, 184, 150);
    private static readonly Color PanelColor = new(0.16f, 0.1f, 0.36f);
    private static readonly Color TextColor = new(1, 1, 1);
    private static readonly Color SelectedColor = new(1f, 216 / 255f, 100 / 255f);
    private static readonly Color DimColor = new(0.72f, 0.68f, 0.9f);
    private static readonly Color WarningColor = new("ff8170");
    private static readonly Color ShadowColor = new(0, 0, 0, 0.55f);

    private NesFont _font;
    private GameSettings _settings;
    private Main _main;
    private Texture2D _logo;
    private Texture2D _plainLogo; // the logo without what is behind it
    private Texture2D _backdrop;

    private Page _root;
    private Page _page;
    private bool _inLevel;
    private List<MenuItem> _items = new();
    private int _tab;
    private int _selected; // -1 is the tab header
    private int _scroll;
    private int _slot;

    private bool _rebinding;
    private double _rebindTime;
    private double _quitting;
    private bool _packsChanged;
    private bool _confirmReset;
    private Behind _behind;
    private bool _dragging;
    private string _romStatus = "";

    private string _padDirection = "";
    private double _repeat;

    private PlayMode _mode;
    private readonly List<string> _joined = new(); // the device of each player

    private string _message = "";
    private double _messageTime;
    private AudioStreamPlayer _blip;

    public bool IsOpen { get; private set; }

    /// <summary>Size of the whole picture, which can be larger than the NES screen.</summary>
    public Vector2 ViewSize { get; set; } = new(256, 240);

    public event Action<PlayMode, string[], RunPlan> PlayTogether;
    public event Action RestartLevel;
    public event Action ResetGame;

    /// <summary>These pages are long lists with more of them to the left and right.</summary>
    private bool InTabs => _page is Page.Settings or Page.Modifiers or Page.Achievements;

    private string[] Tabs => _page switch
    {
        Page.Modifiers => ModifierTabs,
        Page.Achievements => new[] { $"ACHIEVEMENTS {_main.Achievements.Percent}%" },
        _ => TabNames,
    };

    private static readonly string[] ModifierTabs = Modifiers.Groups.Select(g => g.Name).ToArray();

    private bool BindingTab => InTabs && Tabs[_tab] is "KEYBOARD" or "CONTROLLER";
    private bool ControllerTab => Tabs[_tab] == "CONTROLLER";

    public void Initialize(NesFont font, GameSettings settings, Main main)
    {
        _font = font;
        _settings = settings;
        _main = main;
        TextureFilter = TextureFilterEnum.Nearest;

        if (DisplayServer.GetName() != "headless")
        {
            _blip = new AudioStreamPlayer { Stream = MakeBlip() };
            AddChild(_blip);
        }
    }

    // --- Opening and closing -------------------------------------------------

    /// <summary>Opens the title menu, maybe on one of its other pages.</summary>
    public void OpenTitle(Image frame, Page page = Page.Title)
    {
        PrepareTitleArt(frame);
        Open(Page.Title);

        if (page != Page.Title)
        {
            GoTo(page);
            _selected = Math.Max(0, page == Page.Levels ? _result?.Plan.Level ?? 0 : 0);
        }
    }

    /// <summary>Whether the visual style shows its own frame behind the title menu.</summary>
    public bool HasFrame { get; set; }

    /// <summary>Whether the intro of Super Mario Advance is behind the title menu, which then needs a panel.</summary>
    public bool HasIntro { get; set; }

    /// <summary>Whether there is a whole title screen to show beside the big buttons.</summary>
    public bool HasWholeTitle { get; set; }

    /// <summary>The logo of the title menu, or null for that of the NES game.</summary>
    public Texture2D SmallLogo { get; set; }

    public bool AtTitle => (_behind?.Root ?? _root) == Page.Title;

    /// <summary>The page that can be seen, also under the line for a chat message.</summary>
    private Page ShownPage => _behind?.Page ?? _page;

    public void OpenPause(bool inLevel)
    {
        _inLevel = inLevel;
        Open(Page.Pause);
    }

    private void Open(Page root)
    {
        _root = root;
        _page = root; // start at the top, wherever the menu was last
        IsOpen = true;
        _padDirection = ReadPadDirection(); // a direction held in the game should not move the menu
        _repeat = RepeatDelay;
        GoTo(root);
    }

    public void Close()
    {
        IsOpen = false;
        _behind = null;
        _quitting = 0;
        _rebinding = false;
        _dragging = false;
    }

    public void ShowMessage(string text)
    {
        _message = text;
        _messageTime = 2.5;
    }

    public string Describe()
    {
        if (!IsOpen)
        {
            return "closed";
        }

        var item = _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;
        var tab = InTabs ? "/" + Tabs[_tab] : "";
        return $"{_page}{tab}/{item?.Label ?? "-"}={item?.Value?.Invoke()}{(_rebinding ? "(rebinding)" : "")}";
    }

    /// <summary>Where the logo of the title screen is, without the scrolls in the corners of the frame.</summary>
    public static readonly Rect2I[] TitleMiddle = { new(64, 45, 128, 12), new(47, 57, 162, 108) };

    /// <summary>Also when the colors change.</summary>
    public void PrepareTitleArt(Image frame)
    {
        // Keep the title screen's frame and characters, and clear its middle.
        var backdrop = (Image)frame.Duplicate();
        var background = frame.GetPixel(128, 172); // between the logo and the copyright
        Array.ForEach(TitleMiddle, area => backdrop.FillRect(area, background));
        _backdrop = ImageTexture.CreateFromImage(backdrop);

        var logo = frame.GetRegion(new Rect2I(48, 47, 160, 116));

        for (var y = 0; y < logo.GetHeight(); y++)
        {
            for (var x = 0; x < logo.GetWidth(); x++)
            {
                var c = logo.GetPixel(x, y);

                if (!(c.R > 0.9f && c.G > 0.9f && c.B > 0.9f))
                {
                    logo.SetPixel(x, y, background);
                }
            }
        }

        logo.Resize(80, 58, Image.Interpolation.Nearest);
        _logo = ImageTexture.CreateFromImage(logo);

        for (var y = 0; y < logo.GetHeight(); y++)
        {
            for (var x = 0; x < logo.GetWidth(); x++)
            {
                if (logo.GetPixel(x, y) == background)
                {
                    logo.SetPixel(x, y, Colors.Transparent);
                }
            }
        }

        _plainLogo = ImageTexture.CreateFromImage(logo);
    }

    // --- Pages ---------------------------------------------------------------

    private void GoTo(Page page)
    {
        var from = _page;
        _page = page;
        _sure = -1;
        _scroll = 0;
        _selected = 0;
        _dragging = false;
        _netError = "";

        if (page != from)
        {
            Say("");
        }

        switch (page)
        {
            case Page.Title:
                _items = new List<MenuItem>
                {
                    Item("PLAY GAME", OpenPlay),
                    Item("SETTINGS", () => GoTo(Page.Settings)),
                    Item(Mark("EXTRAS", Account.Conflict), () => GoTo(Page.Extras)),
                    new MenuItem { Label = "PROFILE", Value = () => Profiles.NameOf(Profiles.Active), Letters = 16, Activate = () => GoTo(Page.Profiles) },
                };
                break;

            case Page.Pause:
                _items = new List<MenuItem> { Item("RESUME", Close) };

                if (_inLevel && _main.Run.Plan is { Kind: RunKind.FullMarathon or RunKind.LevelMarathon } run)
                {
                    _items.Add(Item("RESTART RUN", () => PlayRun?.Invoke(run)));
                }
                else if (_inLevel && _main.Run.Plan?.Kind is not (RunKind.Race or RunKind.Battle or RunKind.Custom))
                {
                    _items.Add(Item("RESTART LEVEL", () => RestartLevel?.Invoke()));
                }

                _items.Add(Item("SETTINGS", () => GoTo(Page.Settings)));

                if (_main.Run.Plan?.Kind == RunKind.LevelMarathon)
                {
                    _items.Add(GhostRow());
                }

                if (Net.CanChat)
                {
                    _items.Add(Item("CHAT", () => OpenChat(true)));
                }

                if (_main.CanChangePlayers)
                {
                    _items.Add(Item("ADD/REMOVE PLAYERS", OpenPlayers));
                }

                if (_main.CanChangeCharacter)
                {
                    _items.Add(Item("CHARACTER", () => GoTo(Page.Character)));
                }

                if (_inLevel && _main.Extras.Modifiers.Usable)
                {
                    _items.Add(new MenuItem
                    {
                        Label = "MODIFIERS",
                        Value = () => Modifiers.CountOn(_settings) is > 0 and var on ? $"{on} ON" : "",
                        Activate = () => GoTo(Page.Modifiers),
                    });
                }

                _items.Add(Item(_main.TriesLevel ? "BACK TO THE EDITOR" : "QUIT TO MENU", LeaveRun));
                break;

            case Page.Character:
                _items = Enumerable.Range(0, 4).Select(place => Item(Main.CharacterAt(place), () => { _main.ChangeCharacter(place); Close(); })).ToList();
                _items.Add(Item("BACK", Back));
                _selected = _main.CharacterPlace;
                break;

            case Page.Extras:
                _items = new List<MenuItem>
                {
                    Item("STORY", () => ShowStory?.Invoke()),
                    Item("ACHIEVEMENTS", () => GoTo(Page.Achievements)),
                    Item("CREDITS", () => GoTo(Page.Credits)),
                    Item(Account.Conflict ? "ACCOUNT !" : "ACCOUNT", OpenAccount),
                    Item(Mark("UPDATES"), OpenUpdates),
                    Item("BACK", Back),
                };

                if (WebPage.Is)
                {
                    _items.RemoveAt(4); // a page is always the newest
                }

                break;

            case Page.Place:
                _items = PlaceItems();
                _selected = _local ? 1 : 0;
                break;

            case Page.Connect:
                _items = ConnectItems();
                break;

            case Page.Counts:
                _items = CountItems();
                ShowCard(_playerCount - LeastPlayers, true);
                break;

            case Page.Players:
                _items = PlayerItems();
                _selected = _items.Count - 1;
                break;

            case Page.Local: _items = LocalItems(); break;

            case Page.Join:
                _items = new List<MenuItem>();

                for (var i = 0; i < _playerCount; i++)
                {
                    var row = i;
                    _items.Add(new MenuItem { Label = "", Value = () => JoinText(row), Activate = () => ClickPlayer(row) });
                }

                _items.Add(Item("START", StartTogether));
                _items.Add(Item("BACK", Back));
                _selected = _playerCount;
                break;

            case Page.Online: _items = OnlineItems(); break;

            case Page.Wifi:
                _items = WifiItems();
                _selected = _settings.OnlineName == "" ? 0 : 1;
                break;

            case Page.Code:
                _items = CodeEntryItems();
                _selected = _settings.OnlineAddress == "" ? 0 : 1;
                break;

            case Page.Files:
                _items = FileItems();
                _selected = _erasing ? 0 : Saves.Slot - 1;
                break;

            case Page.Profiles:
                _items = ProfileItems();
                _selected = Array.IndexOf(Listed, Profiles.Active);
                break;

            case Page.DeleteProfile: _items = ProfileItems(); break;
            case Page.Modes: _items = ModeItems(); break;
            case Page.StoryMode:
                _items = StoryItems();
                _selected = 1; // the story that was begun
                break;

            case Page.Marathon: _items = MarathonItems(); break;
            case Page.RunType: _items = RunTypeItems(); break;
            case Page.Results: _items = ResultItems(); break;
            case Page.Race: _items = RaceItems(); break;
            case Page.RaceCast: _items = RaceCastItems(); break;
            case Page.RaceVote: _items = VoteItems(); break;
            case Page.RaceResult: _items = RaceResultItems(); break;
            case Page.Battle: _items = BattleItems(); break;
            case Page.BattleHow: _items = new List<MenuItem> { Item("BACK", Back) }; break;
            case Page.BattleResult: _items = BattleResultItems(); break;
            case Page.Custom: _items = CustomItems(); break;
            case Page.CustomLevel: _items = CustomLevelItems(); break;
            case Page.CustomResult: _items = CustomResultItems(); break;
            case Page.Editor: _items = EditorItems(); break;
            case Page.EditorLevel: _items = EditorLevelItems(); break;
            case Page.EditorArea: _items = EditorAreaItems(); break;
            case Page.EditorExit: _items = EditorExitItems(); break;
            case Page.EditorLeave: _items = EditorLeaveItems(); break;
            case Page.Account: _items = AccountItems(); break;
            case Page.AccountForm: _items = FormItems(); break;
            case Page.AccountCode: _items = CodeItems(); break;
            case Page.Saves: _items = SaveItems(); break;
            case Page.Mods: _items = ModItems(); break;
            case Page.Devices: _items = DeviceItems(); break;
            case Page.Linking or Page.Unlink or Page.Send: _items = DeviceStepItems(); break;
            case Page.Updates: _items = UpdateItems(); break;

            case Page.Levels:
                _items = LevelItems();
                _items.Add(Item("BACK", Back));
                _selected = from == Page.RunType ? _runLevel ?? 0 : 0;
                break;

            case Page.Settings or Page.Modifiers or Page.Achievements:
                _tab = from == page ? _tab : page == Page.Settings ? _settingsTab : 0;
                BuildTab();
                _selected = page == Page.Achievements ? 0 : -1;
                break;

            default:
                _items = new List<MenuItem>();
                break;
        }

        // Coming back: stay on the row that led there.
        var origin = from switch
        {
            Page.Settings => "SETTINGS",
            Page.Character => "CHARACTER",
            Page.Modifiers => "MODIFIERS",
            Page.Achievements => "ACHIEVEMENTS",
            Page.Extras => "EXTRAS",
            Page.Players => "ADD/REMOVE PLAYERS",
            Page.Connect => "ONLINE",
            Page.Counts => "LOCAL",
            Page.Code => "JOIN GAME",
            Page.Profiles => "PROFILE",
            Page.DeleteProfile => "DELETE PROFILE",
            Page.Files when page == Page.Online => "SAVE",
            Page.Online or Page.Wifi when page == Page.Connect => _overWifi ? "WI-FI/LAN" : "CODE",
            Page.Place => "PLAY GAME",
            Page.Join when _joiningRace => "RACE",
            Page.Join => _mode switch { PlayMode.Turns => "TAKE TURNS", PlayMode.Coop => "CO-OP", _ => "VS" },
            Page.Credits => "CREDITS",
            Page.Account => "ACCOUNT",
            Page.Updates => "UPDATES",
            Page.Files when page == Page.Place => "SOLO",
            Page.StoryMode => _local ? "CO-OP" : "STORY",
            Page.Marathon => "MARATHON",
            Page.Race => "RACE",
            Page.RaceCast => "CHARACTERS",
            Page.Battle => "35 PLAYER BATTLE",
            Page.BattleHow => "HOW TO PLAY",
            Page.RunType => "FULL MARATHON",
            Page.Levels when page == Page.Marathon => "SINGLE LEVEL",
            Page.Levels => _choosing == RunKind.EggHunt ? "YOSHI EGG HUNT" : "SINGLE LEVEL",
            Page.AccountForm => FormTitle(_formKind),
            Page.Saves => "WHAT TO SAVE",
            Page.Mods => "MODS",
            Page.Devices => "OTHER DEVICES",
            Page.Send => "SEND OVER WI-FI/LAN",
            _ => "",
        };

        _selected = Math.Max(_selected, _items.FindIndex(i => i.Label.TrimEnd(' ', '!') == origin && page != Page.Settings));
    }

    private void Back()
    {
        switch (_page)
        {
            case Page.Title:
                _quitting = Touch.Phone || WebPage.Is ? 0 : QuitTime; // if it is held
                break;

            case Page.Pause:
                Close();
                break;

            case Page.Credits:
            case Page.Achievements:
            case Page.Account:
            case Page.Updates:
                GoTo(Page.Extras);
                break;

            case Page.Files when _erasing:
                _erasing = false;
                GoTo(Page.Files);
                break;

            case Page.Files when _pickingSave: GoTo(Page.Online); break;
            case Page.Files: GoTo(_local ? Page.Counts : Page.Place); break;
            case Page.Counts or Page.Connect: GoTo(Page.Place); break;
            case Page.Players: LeavePlayers(); break;
            case Page.Custom when _copies: _copies = false; GoTo(Page.Custom); break;
            case Page.Custom: GoTo(Net.InRoom ? Page.Online : _local ? Page.Local : Page.Place); break;
            case Page.CustomLevel: GoTo(Page.Custom); break;
            case Page.CustomResult: LeaveMade(); break;
            case Page.Editor or Page.EditorExit: Close(); break;
            case Page.Local: GoTo(Page.Files); break;
            case Page.Join when _joined.Count == 0 && _together?.Custom != null: GoTo(Page.CustomLevel); break;
            case Page.Join when _joined.Count == 0 && _together != null && Saves.HasStory: GoTo(Page.StoryMode); break;
            case Page.StoryMode when _local: GoTo(Page.Local); break;
            case Page.Modes: GoTo(Page.Files); break;
            case Page.Code: GoTo(Page.Online); break;
            case Page.Profiles: GoTo(Page.Title); break;
            case Page.DeleteProfile: GoTo(Page.Profiles); break;
            case Page.StoryMode or Page.Marathon: GoTo(Page.Modes); break;
            case Page.Levels when _choosing == RunKind.Race && _picking: LeaveVote(); break;
            case Page.Levels when _choosing == RunKind.Race: GoTo(Page.Race); break;
            case Page.Levels: GoTo(_choosing == RunKind.LevelMarathon ? Page.Marathon : Page.Modes); break;
            case Page.RunType: GoTo(_runLevel == null ? Page.Marathon : Page.Levels); break;
            case Page.Results or Page.RaceResult or Page.BattleResult: LeaveRun(); break;
            case Page.Race: GoTo(Race.Shared ? Page.Local : Net.InRoom ? Page.Online : Page.Modes); break;
            case Page.RaceCast: GoTo(Page.Race); break;
            case Page.Battle: GoTo(Net.InRoom ? Page.Online : Page.Modes); break;
            case Page.BattleHow: GoTo(Page.Battle); break;
            case Page.RaceVote: LeaveVote(); break;
            case Page.RaceDrawn: break;
            case Page.AccountForm: _form.Clear(); GoTo(Page.Account); break;
            case Page.AccountCode: break; // it is shown only once
            case Page.Saves or Page.Mods or Page.Devices: GoTo(Page.Account); break;
            case Page.Linking or Page.Unlink or Page.Send: GoTo(Page.Devices); break;

            case Page.Online when Net.InRoom: GoTo(Page.Title); break;

            case Page.Online or Page.Wifi:
                GoTo(Page.Connect);
                break;

            case Page.Join when _joined.Count > 0:
                _joined.RemoveAt(_joined.Count - 1);
                break;

            case Page.Join:
                GoTo(Page.Local);
                break;

            case Page.Settings when _packsChanged && _root == Page.Title:
                _packsChanged = false;
                ResetGame?.Invoke();
                break;

            default:
                GoTo(_root);
                break;
        }
    }

    // --- Playing together ----------------------------------------------------

    private void OpenOnline(bool overWifi)
    {
        if (_main.CanPlayTogether)
        {
            // At first, the name of the account
            if (_settings.OnlineName is "" or "PLAYER" && Account.SignedIn)
            {
                _settings.OnlineName = Online.Clean(Account.Username, Online.NameLength);
            }

            _overWifi = overWifi;
            GoTo(Net.Active ? Page.Online : StartPage);
        }
        else
        {
            ShowMessage("NOT WITH THIS RESOURCE PACK");
        }
    }

    private void OpenJoin(PlayMode mode, RunPlan story = null)
    {
        _mode = mode;
        _together = story;
        _joiningRace = false;
        _joined.Clear();
        GoTo(Page.Join);
    }

    private string JoinText(int player)
    {
        return $"PLAYER {player + 1}: " + (player < _joined.Count ? GameSettings.DeviceName(_joined[player]) : Touch.Phone && _joined.Count == 0 ? "TAP HERE" : "PRESS JUMP");
    }

    private void Join(string device)
    {
        // Taking turns, several players can use the same controls.
        if (_joined.Count >= _playerCount || (_mode != PlayMode.Turns && _joined.Contains(device)))
        {
            return;
        }

        _joined.Add(device);
        Blip();
    }

    /// <summary>With the mouse: the next player gets the keyboard, then the keys beside it.</summary>
    private void ClickPlayer(int player)
    {
        if (player >= _joined.Count)
        {
            Join(_joined.Contains(GameSettings.Keyboard) && !Touch.Phone ? GameSettings.SecondKeyboard : GameSettings.Keyboard);
        }
    }

    private void StartTogether()
    {
        if (_joined.Count < _playerCount)
        {
            ShowMessage("SOMEONE IS STILL MISSING");
            return;
        }

        if (_joiningRace)
        {
            OpenRace(_joined.ToArray());
            return;
        }

        if (_together?.Custom is { } made)
        {
            _madeDevices = _joined.ToArray();
            PlayMade?.Invoke(made, _madeDevices);
            return;
        }

        PlayTogether?.Invoke(_mode, _joined.ToArray(), _together);
    }

    private void DrawJoinNote()
    {
        var note = Touch.Phone || _joined.Contains(GameSettings.SecondKeyboard) ? ""
            : $"SECOND PLAYER ON THIS KEYBOARD: PRESS {OS.GetKeycodeString(_settings.SecondJumpKey).ToUpperInvariant()}.";

        if (_mode == PlayMode.Turns)
        {
            note += "\nPRESS JUMP TWICE TO SHARE CONTROLS.";
        }

        DrawNote(note.Trim(), ListY + (_items.Count * ListSpacing) + 6, DimColor);
    }

    /// <summary>A longer text, in lines of whole words.</summary>
    private void DrawNote(string text, int y, Color color, int letters = 27)
    {
        foreach (var line in Wrapped(text, letters))
        {
            DrawCentered(line, y, color);
            y += 10;
        }
    }

    private static List<string> Wrapped(string text, int letters) => Language.Lines(text, letters);

    /// <summary>On the join page every device's jump button adds a player.</summary>
    private bool HandleJoining(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventKey { Pressed: true, Echo: false } key when key.Keycode is Key.Enter or Key.KpEnter:
                if (_selected < _playerCount)
                {
                    _selected = _playerCount;
                }

                Activate();
                return true;

            case InputEventKey { Pressed: true, Echo: false } key when _settings.Matches("jump", key):
                Join(GameSettings.Keyboard);
                return true;

            case InputEventKey { Pressed: true, Echo: false } key when key.Keycode == _settings.SecondJumpKey:
                Join(GameSettings.SecondKeyboard);
                return true;

            case InputEventJoypadButton { Pressed: true } button when button.ButtonIndex == JoyButton.Start || _settings.Matches("pause", button):
                StartTogether();
                return true;

            case InputEventJoypadButton { Pressed: true } button when _settings.Matches("jump", button) && !_settings.Matches("ui_back", button):
                Join(GameSettings.Pad + button.Device);
                return true;

            default:
                return false;
        }
    }

    private int _settingsTab;

    private void SwitchTab(int direction)
    {
        _tab = Wrap(_tab + direction, Tabs.Length);
        _settingsTab = _page == Page.Settings ? _tab : _settingsTab;
        _selected = -1;
        _scroll = 0;
        BuildTab();
    }

    private void BuildTab()
    {
        _confirmReset = false;
        _items = _page switch
        {
            Page.Modifiers => ModifierItems(),
            Page.Achievements => AchievementItems(),
            _ => TabItems(),
        };

        if (_page != Page.Settings)
        {
            return;
        }

        if (Touch.Phone || WebPage.Is)
        {
            // These are about windows and folders.
            _items.RemoveAll(i => i.Label is "MODE" or "AUDIO WHEN NOT FOCUSED" or "PAUSE UNFOCUSED" or "OPEN DATA FOLDER"
                || (i.Label == "OPEN FOLDER" && Tabs[_tab] == "RESOURCE PACKS"));
        }

        if (Touch.SmallScreen)
        {
            _items.RemoveAll(i => i.Label == "SCALING"); // always fills the screen there
        }

        if (OS.GetName() != "Android")
        {
            _items.RemoveAll(i => i.Label == "HIDE PHONE BARS");
        }

        if (!Touch.SystemBack)
        {
            // Only Android has a back button or gesture, so elsewhere the pause button has to stay.
            _items.RemoveAll(i => i.Label is "PAUSE BUTTON" or "BACK GESTURE");
        }
    }

    private List<MenuItem> TabItems()
    {
        return Tabs[_tab] switch
        {
            "VIDEO" => new List<MenuItem>
            {
                Choice("LANGUAGE", "game/lang", "WHAT MENUS ARE WRITTEN IN", Language.Names),
                Choice("MODE", "video/mode", "HOW THE WINDOW IS SHOWN", new[] { "WINDOWED", "MAXIMIZED", "BORDERLESS", "FULLSCREEN" }, _settings.ApplyWindow),
                Choice("HIDE PHONE BARS", "video/hide_bars", "SWIPE FROM THE EDGE FOR THEM", OnOff, _settings.ApplyWindow),
                Choice("SIZE", "video/size", "SHAPE OF THE PICTURE", new[] { "NES", "16:9", "UNLOCKED" }),
                Choice("RENDERING", "video/visuals", "SHARP OR SMOOTH PIXELS", new[] { "PIXELATED", "SMOOTH" }),
                Choice("SCALING", "video/scaling", "EVEN PIXELS OR FILL WINDOW", new[] { "INTEGER", "FRACTIONAL" }),
                Choice("VSYNC", "video/vsync", "PREVENTS SCREEN TEARING", OnOff),
                Choice("DROP SHADOWS", "video/drop_shadows", "BEHIND WHAT IS IN A LEVEL", OnOff),
                Choice("HUD SPACING", "video/hud_size", "ON WIDE SCREENS", new[] { "STRETCHED", "CENTERED" }),
                Choice("FRAMERATE LIMIT", "video/frame_limit", "", new[] { "UNLIMITED", "60FPS", "120FPS", "144FPS", "240FPS" }),
                Choice("VISIBLE FPS", "video/show_fps", "ALSO ON F4", OnOff),
            },
            "AUDIO" => new List<MenuItem>
            {
                Slider("MASTER", "audio/master"),
                Slider("MUSIC", "audio/music"),
                Slider("SFX", "audio/sfx"),
                Choice("EXTRA BGM", "audio/extra_bgm", "FASTER OR SLOWER IN PLACES", OnOff),
                Choice("SKID SFX", "audio/skid_sfx", "WHEN YOU TURN AROUND", OnOff),
                Choice("EXTRA SFX", "audio/extra_sfx", "SOUNDS IN THE MENUS", OnOff),
                Choice("PAUSE BGM", "audio/pause_bgm", "MUSIC WHILE PAUSED", new[] { "OFF", "MUFFLED", "ON" }),
                Choice("MENU BGM", "audio/menu_bgm", "MUSIC IN THE TITLE MENU", OnOff),
                Choice("AUDIO WHEN NOT FOCUSED", "audio/when_not_focused", "SOUND BEHIND OTHER WINDOWS", OnOff),
                StyleChoice("MUSIC STYLE", "audio/music_style", "WHICH VERSION THE MUSIC IS FROM"),
                StyleChoice("SFX STYLE", "audio/sfx_style", "WHICH VERSION SOUNDS ARE FROM"),
                Choice("VOICES", "audio/voices", "THE CHARACTERS TALK", OnOff),
            },
            "VISUALS" => new List<MenuItem>
            {
                Choice("SUB-TITLE", "visuals/subtitle", "DEFINITIVE EDITION BELOW THE LOGO", OnOff),
                Choice("TEXT SHADOWS", "visuals/text_shadows", "", OnOff),
                Choice("VISIBLE TIMERS", "visuals/visible_timers", "HOW LONG STARS LAST", OnOff),
                StyleChoice("GAME STYLE", "visuals/style", "WHICH VERSION IT LOOKS LIKE"),
                Choice("TOAD", "visuals/toad", "THE COLOUR OF HIS SPOTS", new[] { "NORMAL", "BLUE" }),
                Choice("PRINCESS", "visuals/princess", "TOADETTE CAN TAKE HER PLACE", new[] { "PEACH", "TOADETTE" }),
                Choice("BACKGROUNDS", () => GameSettings.BackgroundKeys[_settings.VisualStyle], "EACH GAME STYLE HAS ITS OWN", OnOff),
                Choice("PARALLAX", "visuals/parallax_style", "HOW BACKGROUNDS MOVE", new[] { "NONE", "BASIC", "DETAILED" }),
                Choice("HUD STYLE", "visuals/modern_hud", "OF EXTRA HUD AND THE CLOCKS", new[] { "CLASSIC", "MODERN" }),
                Choice("LEVEL TIMER", "visuals/level_timer", "YOUR TIME IN THIS LEVEL", OnOff),
                Choice("EXTRA HUD", "visuals/extra_hud", "LIVES, COINS AND CHERRIES", OnOff),
                Choice("SHOW BUTTONS", "visuals/show_buttons", "WHAT YOU PRESS", OnOff),
                Choice("COLOURS", "visuals/colours", "", new[] { "NORMAL", "VIVID", "SOFT", "GREY" }),
                Choice("SCANLINES", "visuals/scanlines", "LIKE AN OLD TV", new[] { "OFF", "LIGHT", "STRONG" }),
                Choice("TITLE SCREEN", "visuals/title_screen", "ADVANCE HAS A LONGER INTRO", new[] { "CLASSIC", "ADVANCE" }),
                Choice("LOGO", "visuals/logo", "ON THE TITLE SCREEN", new[] { "MARIO BROS 2", "ADVANCE" }),
                Choice("SPRITE FLICKER", "visuals/sprite_flicker", "AS ON THE NES", OnOff),
                Choice("FLASHES", "visuals/flashes", "WHEN SOMETHING EXPLODES", OnOff),
                Choice("SCREEN SHAKE", "visuals/screen_shake", "WHEN A POW HITS", OnOff),
            },
            "RESOURCE PACKS" => PackItems(),
            "GAMEPLAY" => new List<MenuItem>
            {
                Choice("FAST FORWARD", "gameplay/fast_forward", "", new[] { "OFF", "2X", "4X" }),
                Choice("FAST LOADING", "gameplay/fast_loading", "SKIPS BLACK SCREENS", OnOff),
                Choice("SLOWDOWN", "gameplay/slowdown", "WITH MANY ENEMIES, AS ON NES", OnOff),
                Choice("SHORT CARDS", "gameplay/short_cards", "LESS WAITING BEFORE LEVELS", OnOff),
                Choice("SKIP BONUS CHANCE", "gameplay/skip_bonus", "NO SLOTS AFTER LEVELS", OnOff),
                Choice("JOIN IN A LEVEL", "gameplay/join_in_level", "BY PRESSING JUMP, FOR CO-OP", OnOff),
                Choice("SKIP CUTSCENES", "gameplay/skip_cutscenes", "NOT THE CREDITS", OnOff),
                Choice("PAUSE UNFOCUSED", "gameplay/pause_unfocused", "WHEN YOU SWITCH WINDOWS", OnOff),
                Choice("SCORE", "gameplay/score", "POINTS AND COMBOS", OnOff),
                Choice("ACE COINS", "gameplay/ace_coins", "FIVE RED COINS IN EACH LEVEL", OnOff),
                Choice("ROBIRDO", "gameplay/robirdo", "THE BOSS OF 3-3 IN ADVANCE", OnOff),
                Choice("BIGGER BETS", "gameplay/multi_bet", "MORE COINS IN BONUS CHANCE", OnOff),
                SplitChoice(),
                Choice("BOUNCING SHELLS", "gameplay/shell_bounce", "OFF WALLS", OnOff),
                Item("RESET GAME", () => ResetGame?.Invoke(), "BACK TO THE TITLE SCREEN"),
            },
            "MOVESET" => new List<MenuItem>
            {
                Choice("SPIN JUMP", "moveset/spin_jump", "CRUSHES ENEMIES, SAFE ON SPIKES", OnOff),
                Choice("AIR TWIRL", "moveset/air_twirl", "SLOWS YOUR FALL FOR A MOMENT", new[] { "OFF", "JUMP", "SPIN JUMP" }),
                Choice("GROUND POUND", "moveset/ground_pound", Touch.Wanted && _settings["touch/pound_button"] == 1 ? "ITS OWN BUTTON IN THE AIR" : "DOWN IN THE AIR", OnOff),
                Choice("WALL SLIDE", "moveset/wall_slide", "HOLD TOWARDS A WALL IN THE AIR", OnOff),
                Choice("WALL JUMP", "moveset/wall_jump", "JUMP OFF A WALL BESIDE YOU", OnOff),
                Choice("DIVE", "moveset/dive", "LEAP AHEAD THROUGH ENEMIES", OnOff),
                Choice("JUMP BUFFER", "moveset/jump_buffer", "PRESS JUMP JUST BEFORE LANDING", OnOff),
                Choice("COYOTE TIME", "moveset/coyote_time", "JUMP JUST AFTER AN EDGE", OnOff),
                Choice("DROP OFF VINES", "gameplay/vine_drop", "LET GO WITH JUMP", OnOff),
                Choice("AUTO RUN", "gameplay/auto_run", "RUN WITHOUT HOLDING RUN", OnOff),
                Choice("PHYSICS STYLE", "gameplay/physics", "HOW EVERYONE RUNS AND THROWS", Styles.Names),
            },
            "DIFFICULTY" => new List<MenuItem>
            {
                Choice("DAMAGE", "difficulty/damage", "", new[] { "NORMAL", "NONE", "ONE HIT" }),
                Choice("EXTRA CHECKPOINTS", "difficulty/extra_checkpoints", "HALFWAY THROUGH LONG AREAS", OnOff),
                Choice("INFINITE LIVES", "difficulty/inf_lives", "", OnOff),
                Choice("PERFECT EXIT LIVES", "difficulty/exit_lives", "FINISH WITH EVERY HEART", OnOff),
                Choice("TIME LIMIT", "difficulty/time_limit", "", new[] { "OFF", "ON", "SLOW" }),
                Choice("STARTING LIVES", "difficulty/start_lives", "FROM THE NEXT GAME", Comfort.StartingLives.Select(l => l.ToString()).ToArray()),
                Choice("INFINITE CONTINUES", "difficulty/inf_continues", "", OnOff),
                Choice("GAME OVER", "difficulty/continue_at", "WHERE CONTINUE STARTS", new[] { "START OF WORLD", "START OF LEVEL", "START OF GAME" }),
                Choice("LEVEL DESIGN", "gameplay/layout", "FROM THE NEXT TRY ON", new[] { "CLASSIC", "ADVANCE" }),
                Choice("MORE HEARTS", "difficulty/more_hearts", "UP TO FIVE, AND FOR COMBOS", OnOff),
            },
            "KEYBOARD" => BindingItems(),
            "CONTROLLER" => BindingItems(),
            "MOUSE" => new List<MenuItem>
            {
                Choice("USE IN MENUS", "mouse/menus", "", OnOff),
                Choice("POINT TO SELECT", "mouse/hover", "", OnOff),
                Choice("RIGHT CLICK", "mouse/right_click", "IN MENUS", new[] { "NOTHING", "BACK" }),
                Choice("WHEEL", "mouse/wheel", "IN MENUS", new[] { "OFF", "NORMAL", "REVERSED" }),
                Choice("PLAY LEVELS", "mouse/play", "CLICK IN A LEVEL TO START", OnOff),
                Choice("JUMP", "mouse/play_buttons", "", new[] { "LEFT BUTTON", "RIGHT BUTTON" }),
                Choice("RUN", "mouse/play_run", "", new[] { "OTHER BUTTON", "POINT FAR" }),
                Choice("STOP FROM CURSOR", "mouse/play_distance", "", new[] { "NEAR", "NORMAL", "FAR" }),
                Choice("CURSOR", "mouse/cursor_style", "", new[] { "SYSTEM", "ARROW", "GLOVE" }),
                Choice("CURSOR SIZE", "mouse/cursor_size", "ARROW AND GLOVE", new[] { "1", "2", "3", "4" }),
                Choice("CURSOR COLOUR", "mouse/cursor_colour", "ARROW AND GLOVE", new[] { "WHITE", "RED", "GREEN", "YELLOW", "BLUE" }),
                Choice("HIDE WHEN STILL", "mouse/hide_idle", "", new[] { "NEVER", "2 SECONDS", "5 SECONDS" }),
                Choice("HIDE IN LEVELS", "mouse/hide_play", "UNLESS YOU PLAY WITH IT", OnOff),
                Choice("KEEP IN WINDOW", "mouse/confine", "", new[] { "NEVER", "FULL SCREEN", "ALWAYS" }),
            },
            "TOUCH" => new List<MenuItem>
            {
                Choice("BUTTONS", "touch/show", "ON THE SCREEN", new[] { "OFF", "WITHOUT CONTROLLER", "ALWAYS" }),
                Choice("SHOW IN MENUS", "touch/menus", "MENUS CAN ALSO BE TAPPED", OnOff),
                Choice("SETTINGS MENU", "touch/settings", "HOW FINGERS USE THIS MENU", new[] { "D-PAD ONLY", "TAPPING TOO" }),
                Choice("MENU LAYOUT", "touch/menu_side", "WHERE THE BIG BUTTONS ARE", new[] { "CENTRE", "BUTTONS RIGHT", "BUTTONS LEFT" }),
                Choice("MOVEMENT", "touch/movement", "", new[] { "D-PAD", "STICK", "FLOATING STICK" }),
                Choice("MOVEMENT SIZE", "touch/move_size", "", TouchSizes),
                Choice("BUTTON SIZE", "touch/button_size", "", TouchSizes),
                Choice("LAYOUT", "touch/side", "WHICH HAND PRESSES A AND B", new[] { "RIGHT-HANDED", "LEFT-HANDED" }),
                Choice("SWAP A AND B", "touch/swap", "", OnOff),
                Choice("RUN", "touch/run", "B STILL THROWS", new[] { "HOLD", "TAP ON OR OFF", "ALWAYS" }),
                Choice("RUN/WALK BUTTON", "touch/run_button", "ITS OWN BUTTON FOR RUNNING", OnOff),
                Choice("POUND BUTTON", "touch/pound_button", "ITS OWN BUTTON TO GROUND POUND", OnOff),
                Choice("JUMP BY TAPPING", "touch/jump_area", "OR HALF OF THE SCREEN", new[] { "THE BUTTON", "HALF THE SCREEN" }),
                Choice("SLIDE A TO B", "touch/slide", "WITHOUT LIFTING YOUR THUMB", OnOff),
                Choice("DIAGONALS", "touch/diagonals", "TWO DIRECTIONS AT ONCE", new[] { "OFF", "NORMAL", "EASY" }),
                Choice("DEAD ZONE", "touch/dead_zone", "MIDDLE THAT DOES NOTHING", new[] { "SMALL", "NORMAL", "LARGE" }),
                Choice("TOUCH AREA", "touch/reach", "AROUND EACH BUTTON", new[] { "SMALL", "NORMAL", "LARGE" }),
                Choice("VISIBILITY", "touch/visibility", "", new[] { "20%", "40%", "60%", "80%", "100%" }),
                Choice("COLOUR", "touch/colour", "", new[] { "WHITE", "RED", "GREEN", "YELLOW", "BLUE" }),
                Choice("STYLE", "touch/look", "", new[] { "GLASS", "SOLID", "OUTLINE" }),
                Choice("LABELS", "touch/labels", "", new[] { "A AND B", "JUMP AND RUN", "NONE" }),
                Choice("FADE WHEN UNUSED", "touch/fade", "IN LEVELS", new[] { "NEVER", "2 SECONDS", "5 SECONDS" }),
                Choice("VIBRATION", "touch/vibration", "WHEN YOU PRESS A BUTTON", new[] { "OFF", "LIGHT", "STRONG" }),
                Choice("PAUSE BUTTON", "touch/pause_button", "THE BACK GESTURE PAUSES TOO", OnOff),
                Choice("BACK GESTURE", "touch/back_button", "", new[] { "NOTHING", "PAUSE, BACK" }),
                Item("MOVE BUTTONS", () => MoveButtons?.Invoke(), "DRAG THEM TO NEW PLACES"),
            },
            _ => new List<MenuItem>
            {
                DeleteRow("DELETE CAMPAIGN DATA", "story"),
                DeleteRow("DELETE CHALLENGE DATA", "challenge"),
                DeleteRow("DELETE MARATHON DATA", "marathon"),
                DeleteRow("DELETE EVERYTHING", null),
                new() { Label = "REVERIFY ROM", Value = () => _romStatus, Activate = VerifyRom, Help = "CHECK THE GAME FILE" },
                Item("BACK UP SAVES", () => _items[_selected].Label = Progress.BackUp() ? "SAVES BACKED UP" : "BACKUP FAILED", "COPIES EVERY FILE"),
                Item("RESET SETTINGS", ResetSettings, "BACK TO THE DEFAULTS"),
                Item("OPEN DATA FOLDER", () => OS.ShellOpen(DataFolder.Full("")), "SETTINGS AND SCREENSHOTS"),
            },
        };
    }

    private MenuItem DeleteRow(string label, string kind) => Careful(label, () =>
    {
        // A run in progress would save itself again.
        if (_root == Page.Title)
        {
            Saves.Delete(kind);
            ShowMessage("DELETED");
        }
        else
        {
            ShowMessage("ONLY ON THE TITLE SCREEN!");
        }
    }, $"ONLY FROM FILE {Saves.Slot}", kind == null);

    private List<MenuItem> PackItems()
    {
        var items = new List<MenuItem>
        {
            Item("OPEN FOLDER", () => OS.ShellOpen(_main.PackDirectory), "PUT .IPS OR .BPS MODS HERE"),
            Item("REFRESH LIST", BuildTab, "LOOK FOR NEW PACKS"),
        };

        // On Android and in browsers, players can't reach the pictures.
        if (OS.GetName() != "Android" && !WebPage.Is)
        {
            items.Add(Item("CREATE NEW PACK", () =>
            {
                ShowMessage(_main.CreatePack() is { } name ? "MADE " + name.ToUpperInvariant() : "COULD NOT MAKE IT");
                BuildTab();
            }, "EDIT THE GAME'S PICTURES"));
        }

        if (OS.GetName() == "Android" || WebPage.Is)
        {
            items.Insert(0, Item("ADD A MOD", ChoosePack, "AN .IPS OR .BPS FILE"));
        }

        var files = FolderPack.List(_main.PackDirectory);

        if (Account.SignedIn)
        {
            CloudSaves.KeepMods(Saves, files);
        }

        // Forget packs that were deleted.
        if (_settings.ResourcePacks.RemoveAll(p => !files.Contains(p)) > 0)
        {
            _packsChanged = true;
            _settings.Save();
        }

        foreach (var file in files)
        {
            void Toggle()
            {
                if (!_settings.ResourcePacks.Remove(file))
                {
                    _settings.ResourcePacks.Insert(0, file); // the newest is the strongest
                }

                _packsChanged = true;
                _settings.Save();
            }

            items.Add(new MenuItem
            {
                Label = Shorten(Path.GetFileNameWithoutExtension(file), 21),
                Value = () => _settings.ResourcePacks.IndexOf(file) is var place and >= 0 ? (place + 1).ToString() : "",
                Activate = Toggle,
                Adjust = _ => Toggle(),
                Help = "1 IS THE STRONGEST",
            });
        }

        return items;
    }

    /// <summary>Players can't reach the game's folder on Android, so this copies a mod into it.</summary>
    private void ChoosePack()
    {
        if (WebPage.Is)
        {
            WebPage.Choose(".ips,.bps", (name, file) => ChoosePack(name, file));
            return;
        }

        DisplayServer.FileDialogShow("", "", "", false, DisplayServer.FileDialogMode.OpenFile, Array.Empty<string>(),
            Callable.From((bool chosen, string[] files, int _) =>
            {
                if (chosen && files.Length > 0)
                {
                    ChoosePack(files[0], Godot.FileAccess.GetFileAsBytes(files[0]));
                }
            }));
    }

    private void ChoosePack(string from, byte[] data)
    {
        ShowMessage(AddPack(from, data) ? "MOD ADDED" : "NOT AN .IPS OR .BPS FILE");
        BuildTab();
    }

    private bool AddPack(string from, byte[] data)
    {
        var ending = data.AsSpan().StartsWith("PATCH"u8) ? ".ips" : data.AsSpan().StartsWith("BPS1"u8) ? ".bps" : null;

        if (ending == null)
        {
            return false;
        }

        // The end of the address is usually the name, but it can be anything.
        var name = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(from).Split('/', ':')[^1]);
        name = new string(name.Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_').Take(40).ToArray()).Trim();
        using var file = Godot.FileAccess.Open($"{_main.PackDirectory}/{(name == "" ? "mod" : name)}{ending}", Godot.FileAccess.ModeFlags.Write);
        return file != null && file.StoreBuffer(data);
    }

    private List<MenuItem> BindingItems()
    {
        var items = new List<MenuItem>();

        if (ControllerTab)
        {
            items.Add(new MenuItem
            {
                Label = "DEADZONE",
                Value = () => (_settings.Deadzone / 10).ToString(),
                Slider = () => _settings.Deadzone / 10,
                SetSlider = v => { _settings.Deadzone = v * 10; _settings.Save(); },
            });
        }

        foreach (var (action, label) in GameSettings.Actions)
        {
            items.Add(new MenuItem { Label = label, Binding = action, Activate = StartRebinding, Help = "PRESS F5 TO RESET BINDINGS" });
        }

        items.Add(Item("RESET BINDINGS", ResetBindings));
        return items;
    }

    private static MenuItem Item(string label, Action activate, string help = "")
    {
        return new MenuItem { Label = label, Activate = activate, Help = help };
    }

    private MenuItem Choice(string label, string key, string help, string[] values, Action apply = null) => Choice(label, () => key, help, values, apply);

    // The setting can depend on another one, which the player may change on the same page.
    private MenuItem Choice(string label, Func<string> key, string help, string[] values, Action apply = null)
    {
        void Set(int value)
        {
            if (_settings[key()] != value)
            {
                _settings[key()] = value;
                (apply ?? _settings.Apply)();
                _settings.Save();
            }
        }

        return new MenuItem
        {
            Label = label,
            Help = help,
            Value = () => values[_settings[key()]],
            Ways = () => (_settings[key()] > 0, _settings[key()] < values.Length - 1),

            // Left and right stop at the ends. A click only goes one way, so it starts over.
            Adjust = direction => Set(Math.Clamp(_settings[key()] + direction, 0, values.Length - 1)),
            Activate = () => Set(Wrap(_settings[key()] + 1, values.Length)),
        };
    }

    private MenuItem Slider(string label, string key)
    {
        return new MenuItem
        {
            Label = label,
            Value = () => _settings[key].ToString(),
            Slider = () => _settings[key],
            SetSlider = v => { _settings[key] = v; _settings.Apply(); _settings.Save(); },
        };
    }

    private void ResetBindings()
    {
        _settings.ResetBindings(ControllerTab);
        _settings.Save();
        ShowMessage("BINDINGS RESET");
    }

    private void ResetSettings()
    {
        var row = _items[_selected];

        if (!_confirmReset)
        {
            _confirmReset = true;
            row.Label = "RESET SETTINGS: SURE?";
            return;
        }

        _confirmReset = false;
        _settings.Reset();
        row.Label = "SETTINGS RESET";
    }

    /// <summary>Whatever had to be chosen a second time wasn't.</summary>
    private void ForgetSure()
    {
        _sure = -1;

        if (_confirmReset)
        {
            _confirmReset = false;
            _items.First(i => i.Label == "RESET SETTINGS: SURE?").Label = "RESET SETTINGS";
        }
    }

    private void VerifyRom()
    {
        var hash = Convert.ToHexString(SHA256.HashData(_main.OriginalRom)).ToLowerInvariant();
        _romStatus = RomHashes.Contains(hash) ? "OK" : "UNKNOWN";
    }

    // --- Input ---------------------------------------------------------------

    /// <summary>Handles an event whose position is in this node's coordinates.</summary>
    public void HandleInput(InputEvent @event)
    {
        if (_waiting)
        {
            return;
        }

        if (_rebinding)
        {
            HandleRebinding(@event);
            return;
        }

        if (_page == Page.Text)
        {
            HandleTyping(@event);
            return;
        }

        if (_page == Page.Players && AddPlayer(@event))
        {
            return;
        }

        if (_page == Page.Join && HandleJoining(@event))
        {
            return;
        }

        switch (@event)
        {
            case InputEventMouse mouse:
                HandleMouse(mouse);
                break;

            case InputEventKey { Pressed: true } key:
                if (key.Keycode == Key.F5 && BindingTab)
                {
                    ResetBindings();
                    break;
                }

                var command = KeyCommand(key);

                if (!key.Echo || command is "up" or "down" or "left" or "right")
                {
                    Run(command);
                }

                break;

            case InputEventJoypadButton { Pressed: true } button:
                // Directions are read in _Process, where they can repeat.
                if (ReadPadDirection() == "" || _settings.Matches("ui_accept", button) || _settings.Matches("ui_back", button))
                {
                    Run(PadCommand(button));
                }

                break;
        }
    }

    /// <summary>Whether there is a page to go back to, or a game.</summary>
    public bool CanGoBack => IsOpen && !_waiting && _page != Page.Title;

    /// <summary>The back button of a phone, or the one on the screen.</summary>
    public void GoBack()
    {
        if (!CanGoBack)
        {
            return;
        }

        if (_rebinding)
        {
            _rebinding = false;
        }
        else if (_page == Page.Text)
        {
            LeaveTyping();
        }
        else
        {
            Run("back");
        }
    }

    private void Run(string command)
    {
        if (_page == Page.Text)
        {
            if (command != "")
            {
                _letters = true;
                MoveLetter(command == "left" ? -1 : command == "right" ? 1 : 0, command == "up" ? -1 : command == "down" ? 1 : 0);
            }

            return;
        }

        switch (command)
        {
            case "up": Move(-1); break;
            case "down": Move(1); break;
            case "left": Adjust(-1); break;
            case "right": Adjust(1); break;
            case "accept": Activate(); break;
            case "back": Blip(); Back(); break;
        }
    }

    private string KeyCommand(InputEventKey key)
    {
        // Enter and Escape always work, so no binding can lock the player out.
        switch (key.Keycode)
        {
            case Key.Enter or Key.KpEnter: return "accept";
            case Key.Escape: return "back";
        }

        if (_settings.Matches("ui_accept", key)) return "accept";
        if (_settings.Matches("ui_back", key) || _settings.Matches("pause", key)) return "back";
        if (_settings.Matches("move_up", key)) return "up";
        if (_settings.Matches("move_down", key)) return "down";
        if (_settings.Matches("move_left", key)) return "left";
        if (_settings.Matches("move_right", key)) return "right";

        return key.Keycode switch
        {
            Key.Up or Key.W => "up",
            Key.Down or Key.S => "down",
            Key.Left or Key.A => "left",
            Key.Right or Key.D => "right",
            Key.Space => "accept",
            _ => "",
        };
    }

    private string PadCommand(InputEventJoypadButton button)
    {
        if (_settings.Matches("ui_accept", button)) return "accept";
        if (_settings.Matches("ui_back", button)) return "back";

        if (_settings.Matches("pause", button) || button.ButtonIndex == JoyButton.Start)
        {
            return _page == Page.Title ? "accept" : "back";
        }

        if (InTabs && button.ButtonIndex is JoyButton.LeftShoulder or JoyButton.RightShoulder)
        {
            Blip();
            SwitchTab(button.ButtonIndex == JoyButton.LeftShoulder ? -1 : 1);
        }

        return "";
    }

    private string ReadPadDirection()
    {
        if ((Touch.Held & 8) != 0 || _settings.IsPadPressed("move_up", JoyButton.DpadUp, JoyAxis.LeftY, -1)) return "up";
        if ((Touch.Held & 4) != 0 || _settings.IsPadPressed("move_down", JoyButton.DpadDown, JoyAxis.LeftY, 1)) return "down";
        if ((Touch.Held & 2) != 0 || _settings.IsPadPressed("move_left", JoyButton.DpadLeft, JoyAxis.LeftX, -1)) return "left";
        if ((Touch.Held & 1) != 0 || _settings.IsPadPressed("move_right", JoyButton.DpadRight, JoyAxis.LeftX, 1)) return "right";
        return "";
    }

    private void StartRebinding()
    {
        _rebinding = true;
        _rebindTime = RebindTime;
    }

    /// <summary>As in Super Mario Bros. Definitive Edition, Escape empties a place, and waiting changes nothing.</summary>
    private void HandleRebinding(InputEvent @event)
    {
        var action = _items[_selected].Binding;

        switch (@event)
        {
            case InputEventMouseButton { Pressed: true }:
                _rebinding = false;
                return;

            // Pausing is what Escape is for.
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } when ControllerTab || action != "pause":
                Bind(action, "");
                return;

            case InputEventKey { Pressed: true, Echo: false } key when !ControllerTab && key.Keycode != Key.None:
                Bind(action, OS.GetKeycodeString(key.Keycode));
                return;

            case InputEventJoypadButton { Pressed: true } button when ControllerTab:
                Bind(action, ((int)button.ButtonIndex).ToString());
                return;

            case InputEventJoypadMotion motion when ControllerTab && Math.Abs(motion.AxisValue) > 0.6f:
                Bind(action, $"{(int)motion.Axis},{Math.Sign(motion.AxisValue)}");
                return;
        }
    }

    private void Bind(string action, string binding)
    {
        _settings.Bind(action, ControllerTab, _slot, binding);
        _settings.Save();
        _rebinding = false;
        _padDirection = ReadPadDirection();
        _repeat = RepeatDelay;

        if (_settings.Bindings(action, ControllerTab)[_slot] != binding)
        {
            ShowMessage("EVERY ACTION NEEDS A CONTROL");
        }
    }

    private void Move(int direction)
    {
        Blip();
        ForgetSure();

        if (_page == Page.Levels)
        {
            MoveInLevels(direction * LevelColumns);
            return;
        }

        if (_page == Page.Counts)
        {
            StepCards(0, direction);
            return;
        }

        if (_items.Count == 0)
        {
            return;
        }

        // The tab header counts as the row above the first one.
        var header = InTabs ? 1 : 0;
        var next = _selected + header + direction;
        var count = _items.Count + header;
        _selected = (GoesAround ? Wrap(next, count) : Math.Clamp(next, 0, count - 1)) - header;
        ScrollToSelection();
    }

    /// <summary>Whether the last row leads to the first again. The same menus as in Super Mario Bros. Definitive Edition.</summary>
    private bool GoesAround => _page is Page.Files or Page.Place or Page.Connect or Page.Local or Page.Join or Page.Players or Page.Online or Page.Wifi or Page.Code
        or Page.Updates or Page.Race or Page.RaceCast or Page.RaceVote or Page.RaceResult or Page.Battle or Page.BattleResult || InAccount;

    private const int LevelColumns = 3;

    /// <summary>Through the levels, and BACK below them.</summary>
    private void MoveInLevels(int step)
    {
        if (_selected > Levels.Last)
        {
            _selected = step < 0 ? Levels.Last : 0;
        }
        else
        {
            var next = _selected + step;
            _selected = next < 0 ? _items.Count - 1 : Math.Min(next, _items.Count - 1);
        }
    }

    private void ScrollToSelection()
    {
        if (InTabs)
        {
            var row = Math.Max(0, _selected);
            _scroll = Math.Clamp(_scroll, Math.Max(0, row - VisibleRows + 1), row);
        }
    }

    private void Adjust(int direction)
    {
        if (InTabs && _selected < 0)
        {
            Blip();
            SwitchTab(direction);
            return;
        }

        if (_page == Page.Levels)
        {
            Blip();
            MoveInLevels(direction);
            return;
        }

        if (_page == Page.Counts)
        {
            Blip();
            StepCards(direction, 0);
            return;
        }

        if (_selected < 0 || _selected >= _items.Count)
        {
            return;
        }

        var item = _items[_selected];

        if (item.Binding != null)
        {
            _slot = 1 - _slot;
            Blip();
        }
        else if (item.Slider != null)
        {
            item.SetSlider(Math.Clamp(item.Slider() + direction, 0, 10));
            Blip();
        }
        else if (item.Adjust != null)
        {
            item.Adjust(direction);
            Blip();
        }
    }

    private void Activate()
    {
        Blip();

        if (_page == Page.Credits)
        {
            Back();
        }
        else if (InTabs && _selected < 0)
        {
            SwitchTab(1);
        }
        else if (_selected >= 0 && _selected < _items.Count)
        {
            _items[_selected].Activate?.Invoke();
        }
    }

    // --- Mouse ---------------------------------------------------------------

    private void HandleMouse(InputEventMouse mouse)
    {
        var point = mouse.Position;

        // Fingers always work, whatever the mouse is set to.
        var touch = mouse.Device == (int)InputEvent.DeviceIdEmulation;

        if (_settings["mouse/menus"] == 0 && !touch)
        {
            return;
        }

        if (touch && HandleFinger(mouse))
        {
            return;
        }

        if (mouse is InputEventMouseMotion)
        {
            if (_dragging)
            {
                DragSlider(point);
            }
            else if (_settings["mouse/hover"] == 1 || touch)
            {
                PointAt(point);
            }

            return;
        }

        if (mouse is not InputEventMouseButton button)
        {
            return;
        }

        if (!button.Pressed)
        {
            _dragging = false;
            return;
        }

        switch (button.ButtonIndex)
        {
            case MouseButton.WheelUp or MouseButton.WheelDown when _settings["mouse/wheel"] > 0:
                var step = (button.ButtonIndex == MouseButton.WheelUp) == (_settings["mouse/wheel"] == 1) ? -1 : 1;

                if (_page == Page.Counts)
                {
                    Adjust(step);
                }
                else
                {
                    Move(step);
                }

                break;

            // It never leaves the first menu, which a stray click should not do.
            case MouseButton.Right when _settings["mouse/right_click"] == 1 && _page != Page.Title:
                Run("back");
                break;

            case MouseButton.Left:
                Click(point);
                break;
        }
    }

    // Where a finger in the settings went down, or last moved them on
    private Vector2? _fingerFrom;
    private bool _fingerMoved, _fingerAcross;
    private const float SwipeStep = 48;

    /// <summary>In the settings, a finger can drag the list, or swipe to the next tab. So a tap only counts when it is let go.</summary>
    private bool HandleFinger(InputEventMouse mouse)
    {
        var point = mouse.Position;

        switch (mouse)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
                when InTabs && Panel.HasPoint(point) && !OnSlider(point):
                (_fingerFrom, _fingerMoved, _fingerAcross) = (point, false, false);
                return true;

            case InputEventMouseMotion when _fingerFrom is { } from:
                var across = point.X - from.X;

                if (Math.Abs(across) >= SwipeStep && (_fingerAcross || !_fingerMoved))
                {
                    _fingerMoved = _fingerAcross = true;
                    _fingerFrom = point;
                    Blip();
                    SwitchTab(across < 0 ? 1 : -1);
                    return true;
                }

                var rows = _fingerAcross || Math.Abs(across) > Math.Abs(point.Y - from.Y) ? 0 : (int)((from.Y - point.Y) / RowHeight);

                if (rows != 0)
                {
                    _fingerMoved = true;
                    _fingerFrom = from - new Vector2(0, rows * RowHeight);
                    _scroll = Math.Clamp(_scroll + rows, 0, Math.Max(0, _items.Count - VisibleRows));
                    _selected = _selected < 0 ? _selected : Math.Clamp(_selected, _scroll, _scroll + VisibleRows - 1);
                }

                return true;

            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } when _fingerFrom != null:
                _fingerFrom = null;

                if (!_fingerMoved)
                {
                    Click(point);
                }

                return true;

            default:
                return false;
        }
    }

    private bool OnSlider(Vector2 point) => point.X >= SliderLeft - SliderStep
        && _items.Where((item, i) => item.Slider != null && RowRect(i).HasPoint(point)).Any();

    private void Click(Vector2 point)
    {
        if (_page == Page.Credits)
        {
            Activate();
            return;
        }

        if (InTabs && point.Y < RowsY - 6 && Panel.HasPoint(point))
        {
            // Click either side of the header to change tabs.
            Blip();
            SwitchTab(point.X < 128 ? -1 : 1);
            return;
        }

        if (ClickCardArrow(point) || !PointAt(point))
        {
            return;
        }

        if (_items[_selected].Slider != null)
        {
            if (point.X >= SliderLeft - SliderStep)
            {
                _dragging = true;
                DragSlider(point);
            }

            return;
        }

        Activate();
    }

    private void DragSlider(Vector2 point)
    {
        var item = _items[_selected];
        var value = Math.Clamp((int)Math.Round((point.X - SliderLeft) / SliderStep), 0, 10);

        if (item.Slider != null && item.Slider() != value)
        {
            item.SetSlider(value);
            Blip();
        }
    }

    /// <summary>Selects the row under the pointer. Returns whether there is one.</summary>
    private bool PointAt(Vector2 point)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (!RowRect(i).HasPoint(point))
            {
                continue;
            }

            if (_selected != i)
            {
                _selected = i;

                if (_page == Page.Counts)
                {
                    ShowCard(i);
                }

                ForgetSure();
                Blip();
            }

            if (_items[i].Binding != null)
            {
                _slot = point.X >= SlotX[1] - 4 ? 1 : 0;
            }

            return true;
        }

        return false;
    }

    private int ListY => _page switch { Page.Title => 104, Page.Pause or Page.Character => 100, Page.Local => 65, Page.Custom => 42, Page.CustomLevel => 106, Page.CustomResult => 150, Page.Editor or Page.EditorLevel or Page.EditorArea or Page.EditorExit => 48, Page.Race or Page.RaceCast or Page.RaceVote or Page.Battle => 50, Page.BattleHow => 200, Page.BattleResult => 154, Page.RaceResult => _items.Count > 3 ? 154 : 166, Page.Modes => 68, Page.Join or Page.Players => 50, Page.Online or Page.Wifi or Page.Code or Page.Profiles or Page.DeleteProfile => 50, Page.Files or Page.Place or Page.Marathon => 76, Page.StoryMode or Page.RunType => 84,
        Page.Results => _items.Count > 2 ? 150 : 160, Page.Account => 46, Page.Saves or Page.Mods or Page.Devices => 60, Page.Linking or Page.Unlink or Page.Send => 140, Page.AccountForm => _formKind == Form.Delete ? 112 : 64, Page.AccountCode => 100, Page.Updates => 148, _ => 84 };
    private int ListSpacing => _page is Page.Join or Page.Players or Page.RaceCast && _items.Count > 8 ? 11 : _page is Page.Local ? 11 : _page is Page.Custom ? 12 : _page is Page.CustomLevel or Page.CustomResult or Page.Editor or Page.EditorLevel or Page.EditorArea or Page.EditorExit or Page.Race or Page.RaceCast or Page.RaceVote or Page.RaceResult or Page.Battle or Page.BattleResult ? 13 : _page is Page.Players or Page.Title or Page.Profiles or Page.DeleteProfile or Page.Join or Page.Online or Page.Wifi or Page.Files or Page.Modes or Page.Place or Page.Results or Page.Account ? 13 : 16;
    private int ListWidth => OnMadePage || _page is Page.Online or Page.Wifi or Page.Code or Page.Race or Page.Battle or Page.RaceVote or Page.RaceCast || InAccount ? 224 : _page is Page.Join or Page.Players ? 200 : 160;

    private Rect2 RowRect(int index)
    {
        if (_page == Page.Levels)
        {
            return index > Levels.Last
                ? new Rect2(146, 190, 60, 14)
                : new Rect2(GridX + (Levels.InWorld(index) * GridAcross), GridY + (Levels.World(index) * GridDown), GridAcross - 4, GridDown - 2);
        }

        if (_page == Page.Counts)
        {
            return CountRow(index);
        }

        if (HasBigButtons)
        {
            return BigButton(index);
        }

        if (!InTabs)
        {
            return new Rect2(128 - (ListWidth / 2), ListY + (index * ListSpacing) - 3, ListWidth, ListSpacing);
        }

        var row = index - _scroll;
        return row < 0 || row >= VisibleRows
            ? new Rect2(0, 0, 0, 0)
            : new Rect2(Panel.Position.X, RowsY + (row * RowHeight) - 2, Panel.Size.X, RowHeight);
    }

    // --- Every frame ---------------------------------------------------------

    public override void _Process(double delta)
    {
        if (_font == null)
        {
            return;
        }

        _messageTime -= delta;
        _noticeTime -= delta;
        _cardTime += delta;
        GlideCards(delta);
        _fitTime = _fitRow == (_page, _selected) ? _fitTime + delta : 0;
        _fitRow = (_page, _selected);

        CheckDevicePages();

        // Looks for games as long as the list is on the screen
        if (Net?.Finder is { } finder && finder.Looking != (IsOpen && _page == Page.Wifi))
        {
            if (finder.Looking)
            {
                finder.Stop();
            }
            else
            {
                finder.Look();
            }
        }

        if (_rebinding && (_rebindTime -= delta) <= 0)
        {
            _rebinding = false;
        }

        if (_quitting > 0 && !WebPage.Is)
        {
            _quitting -= HoldsBack ? delta : QuitTime;

            if (HoldsBack && _quitting <= 0)
            {
                GetTree().Quit();
            }
        }

        if (IsOpen && !_rebinding)
        {
            var direction = ReadPadDirection();
            _repeat -= delta;

            if (direction != _padDirection || (direction != "" && _repeat <= 0))
            {
                _repeat = direction != _padDirection ? RepeatDelay : RepeatInterval;
                _padDirection = direction;
                Run(direction);
            }
        }

        QueueRedraw();
    }

    private bool HoldsBack => IsOpen && _page == Page.Title
        && (Input.IsKeyPressed(Key.Escape) || _settings.IsPressed("ui_back") || _settings.IsPressed("pause"));

    public void Blip()
    {
        if (_blip != null && _settings["audio/extra_sfx"] == 1 && _settings["audio/sfx"] > 0)
        {
            _blip.VolumeLinear = _settings["audio/sfx"] / 10f;
            _blip.Play();
        }
    }

    private static AudioStreamWav MakeBlip()
    {
        const int rate = 22050;
        var data = new byte[rate / 25];

        for (var i = 0; i < data.Length; i++)
        {
            var level = 24 * (data.Length - i) / data.Length;
            data[i] = (byte)(sbyte)(i / 10 % 2 == 0 ? level : -level);
        }

        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format8Bits, MixRate = rate, Data = data };
    }

    // --- Drawing -------------------------------------------------------------

    public override void _Draw()
    {
        if (_font == null)
        {
            return;
        }

        var view = new Rect2(-Position, ViewSize);
        DrawExtras();
        DrawPlayers();
        DrawHud(view);

        if (IsOpen)
        {
            DrawMenu(view);
        }

        if (_main.Online != null)
        {
            DrawChat(view);
            DrawChatButton();
        }

        if (_settings["video/show_fps"] == 1)
        {
            var fps = "FPS " + Engine.GetFramesPerSecond();
            DrawText(fps, new Vector2(view.End.X - 8 - _font.TextWidth(fps), view.Position.Y + 8 + _main.TouchControls.CoveredTop(false)), TextColor);
        }

        if (!IsOpen && _main.Caption is { } caption)
        {
            var y = caption.Y;

            foreach (var line in caption.Text.Split('\n'))
            {
                DrawCentered(line, y, caption.Color);
                y += 10;
            }
        }

        DrawNotice(view);

        if (_messageTime > 0)
        {
            var lines = Wrapped(_message, 30);
            var width = lines.Max(l => _font.TextWidth(l));
            var top = 222 - ((lines.Count - 1) * 10);
            DrawRect(new Rect2(((256 - width) / 2) - 6, top - 5, width + 12, 8 + (lines.Count * 10)), new Color(0, 0, 0, 0.85f));

            foreach (var line in lines)
            {
                DrawCentered(line, top, TextColor);
                top += 10;
            }
        }
    }

    /// <summary>Who is who: names, bubbles, and players who are out of the picture.</summary>
    private void DrawPlayers()
    {
        var corner = new Vector2(_main.PictureLeft + _main.NesLeft - Position.X, 0);
        var away = new List<Marker>();

        foreach (var mark in _main.Marks)
        {
            var color = Main.PlayerColor(mark.Player);
            var name = mark.Name ?? $"P{mark.Player + 1}";

            foreach (var (place, zoom) in _main.Places(mark.X + 8, mark.Y + 16))
            {
                var at = SeenAt(place - new Vector2(Position.X, 0));

                if (mark.Kind == MarkKind.Bubble)
                {
                    _bubble ??= MakeBubble();
                    DrawTextureRect(_bubble, new Rect2(at - (new Vector2(18, 16) * zoom), _bubble.GetSize() * zoom), false);
                }

                var above = mark.Kind == MarkKind.Name ? 16 : mark.Y < 24 ? -28 : 17;
                DrawText(name, at - new Vector2(_font.TextWidth(name) / 2, (above * zoom) + (above > 0 ? 8 : 0)), color);
            }

            if (!IsOpen && mark.Kind == MarkKind.Name)
            {
                _main.PointTo(away, mark, name, color, _font.TextWidth(name));
            }
        }

        foreach (var marker in away)
        {
            DrawMarker(marker);
        }

        var player = 0;
        var below = new int[4];

        foreach (var (place, ready) in _main.Choices)
        {
            var row = below[place]++;
            var at = corner + (_main.Party.Count <= 4 ? new Vector2(72 + (place * 32), 176 + (9 * row)) : new Vector2(72 + (place * 32) + (row / 2 % 2 * 16), 176 + (((row % 2) + (row / 4 * 2)) * 9)));
            var name = $"P{player + 1}";

            if (_main.ShowsStage)
            {
                // Only three characters are on the stage of Advance, so this names them.
                var many = _main.Party.Count > 4;
                var step = Math.Min(104, (int)ViewSize.X / 4);
                at = many ? new Vector2(129 - (step * 2) + (player % 4 * step), 221 + (player / 4 * 10)) : corner + new Vector2(24 + (player % 2 * 112), 221 + (player / 2 * 10));
                name += " " + Main.CharacterAt(place);
                name = many && step < 90 ? name[..Math.Min(name.Length, (step / 8) - 1)] : name;
                DrawRect(new Rect2(at - new Vector2(1, 1), new Vector2(_font.TextWidth(name) + 2, 9)), new Color(0, 0, 0, 0.7f));
            }

            if (ready)
            {
                DrawRect(new Rect2(at - new Vector2(1, 1), new Vector2(_font.TextWidth(name) + 2, 9)), Main.PlayerColor(player));
                _font.Draw(this, name, at, new Color(0, 0, 0));
            }
            else
            {
                DrawText(name, at, Main.PlayerColor(player));
            }

            player++;
        }
    }

    private ImageTexture _bubble;

    private static ImageTexture MakeBubble()
    {
        const int size = 36;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var from = new Vector2(x - ((size - 1) / 2f), y - ((size - 1) / 2f));
                var distance = from.Length();
                var shine = distance is > 11 and < 14 && from.X < -2 && from.Y < -2;
                var alpha = distance > 17.6f ? 0 : distance > 16 || shine ? 1 : 0.18f;
                image.SetPixel(x, y, new Color(1, 1, 1, alpha));
            }
        }

        return ImageTexture.CreateFromImage(image);
    }

    private void DrawMenu(Rect2 view)
    {
        if (_page == Page.Text)
        {
            if (_behind is { } menu)
            {
                // The menu under the line for a chat message
                var typing = new Behind(_root, _page, _items, _selected, _scroll);
                (_root, _page, _items, _selected, _scroll) = menu;
                DrawMenu(view);
                (_root, _page, _items, _selected, _scroll) = typing;
            }

            DrawTyping(view);
            return;
        }

        if (_root == Page.Title)
        {
            if (HasIntro)
            {
                if (!HasBigButtons || _page != Page.Title) // the big buttons are beside it
                {
                    DrawPanel(new Rect2(IntroPanel.Position + new Vector2(PageShift, 0), IntroPanel.Size));
                }
            }
            else if (!HasFrame && !ShowsWholeTitle)
            {
                DrawTexture(_backdrop, new Vector2(PageShift, 0));
            }
        }
        else
        {
            DrawRect(view, new Color(0, 0, 0, 0.55f));
        }

        DrawSetTransform(new Vector2(PageShift, 0));

        switch (_page)
        {
            case Page.Title:
                if (ShowsWholeTitle)
                {
                    // It is behind the menu.
                }
                else if (SmallLogo is { } logo)
                {
                    DrawTexture(logo, new Vector2(128 - (logo.GetWidth() / 2), 41));
                }
                else
                {
                    DrawTexture(HasFrame || HasIntro ? _plainLogo : _logo, new Vector2(88, 44), HasFrame || HasIntro ? TextColor : Colors.White);
                }

                DrawList();
                DrawCentered(_quitting > 0 ? "QUITTING GAME..." : "", ShowsWholeTitle ? 6 : 152, TextColor);
                break;

            case Page.Pause or Page.Character when HasBigButtons:
                var top = BigButton(0).Position.Y - 24;
                DrawPanel(new Rect2(48, top, 160, BigButton(_items.Count - 1).End.Y + 10 - top));
                DrawCentered(_page == Page.Character ? "CHARACTER" : "PAUSED", (int)top + 9, SelectedColor);
                DrawList();
                break;

            case Page.Character:
                DrawPanel(PausePanel);
                DrawCentered("CHARACTER", 76, SelectedColor);
                DrawList();
                break;

            case Page.Pause:
                DrawPanel(PausePanel);
                DrawCentered("PAUSED", 76, SelectedColor);
                DrawList();
                break;

            case Page.Extras:
                DrawCentered("EXTRAS", 60, SelectedColor);
                DrawList();
                break;

            case Page.Place or Page.Connect:
                DrawCentered(_page == Page.Place ? "PLAY GAME" : "ONLINE", 60, SelectedColor);
                DrawList();
                break;

            case Page.Counts: DrawCounts(); break;
            case Page.Players: DrawPlayerList(); break;

            case Page.Local:
                DrawCentered("LOCAL", 52, SelectedColor);
                DrawList();
                break;

            case Page.Join:
                DrawPanel(Panel);
                DrawCentered(_joiningRace ? "RACE" : _mode switch { PlayMode.Turns => "TAKE TURNS", PlayMode.Coop => "CO-OP", _ => "VS" }, 30, SelectedColor);
                DrawList();
                DrawJoinNote();
                break;

            case Page.Online or Page.Wifi or Page.Code:
                DrawOnline();
                break;

            case Page.Settings or Page.Modifiers or Page.Achievements:
                DrawSettings();
                break;

            case Page.Files:
                DrawCentered(_sure >= 0 ? "PRESS AGAIN TO ERASE" : _erasing ? "ERASE WHICH FILE?" : "SELECT FILE", 54, _erasing ? WarningColor : SelectedColor);
                DrawList();
                break;

            case Page.Modes:
                DrawCentered($"FILE {Saves.Slot}", 52, SelectedColor);
                DrawList();
                break;

            case Page.StoryMode:
                DrawCentered("STORY", 56, SelectedColor);
                DrawList();
                break;

            case Page.Marathon: DrawMarathon(); break;
            case Page.RunType: DrawRunType(); break;
            case Page.Levels: DrawLevels(); break;
            case Page.Results: DrawResults(); break;
            case Page.Race or Page.RaceCast or Page.RaceVote or Page.RaceDrawn or Page.RaceResult: DrawRacePage(); break;
            case Page.Battle or Page.BattleHow or Page.BattleResult: DrawBattlePage(); break;
            case var _ when OnMadePage: DrawMadePage(); break;
            case var _ when InAccount: DrawAccount(); break;
            case Page.Updates: DrawUpdates(); break;
            case Page.Profiles or Page.DeleteProfile: DrawProfiles(); break;

            case Page.Credits:
                DrawTextPage("CREDITS", Credits);
                break;
        }

        DrawSetTransform(Vector2.Zero);
    }

    /// <summary>As wide as its longest text needs.</summary>
    private Rect2 PausePanel
    {
        get
        {
            var width = Math.Clamp(_items.Max(i => _font.TextWidth(i.Label)) + 40, 144, 232);
            return new Rect2(128 - (width / 2), 62, width, ListY + (_items.Count * ListSpacing) - 60);
        }
    }

    private void DrawPanel(Rect2 area)
    {
        DrawRect(area, new Color(0, 0, 0));
        DrawRect(area.Grow(-1), TextColor);
        DrawRect(area.Grow(-2), PanelColor);
    }

    private void DrawTextPage(string title, string[] lines)
    {
        DrawPanel(Panel);
        DrawCentered(title, HeaderY, SelectedColor);

        // What comes first in each group is its heading.
        var y = RowsY + 4;
        var (line, gap) = lines.Length > 17 ? (9, 4) : (10, 6);

        for (var i = 0; i < lines.Length; i++)
        {
            DrawCentered(lines[i], y, i > 0 && lines[i - 1] == "" ? DimColor : TextColor);
            y += lines[i] == "" ? gap : line;
        }
    }

    private void DrawList()
    {
        for (var i = 0; i < _items.Count; i++)
        {
            var player = (_page == Page.Join && i < _playerCount) || (_page == Page.Players && i < _players.Count);
            var label = Language.T(player ? _items[i].Value() : _items[i].Label);

            if (!player && _items[i].Value?.Invoke() is { } value && (value != "" || _items[i].Field))
            {
                var room = _items[i].Field ? Math.Min(18, (ListWidth / 8) - 5 - label.Length) : _items[i].Letters;
                var set = Language.T(value.ToUpperInvariant());
                label += ": " + (value == "" ? "-" : HasBigButtons ? set : Fit(set, Math.Max(room, 6), i == _selected));
            }

            // Where both don't fit, the question alone will do.
            if (!HasBigButtons && i == _sure && label.Length > 24 && _items[i].Value?.Invoke() is { Length: > 0 } question)
            {
                label = Language.T(question);
            }

            if (!HasBigButtons)
            {
                label = Fit(label, 28, i == _selected);
            }

            if (HasBigButtons)
            {
                DrawBigButton(i, label);
                continue;
            }

            var y = ListY + (i * ListSpacing);
            var color = !player ? _page == Page.Join && i == _playerCount && _joined.Count < _playerCount ? DimColor : TextColor
                : _page == Page.Join && i >= _joined.Count ? DimColor : Main.PlayerColor(i);
            DrawCentered(label, y, i == _selected ? SelectedColor : color);

            if (i == _selected)
            {
                DrawText(">", new Vector2(CenterX(label) - 14, y), SelectedColor);
            }
        }

        if (_page is Page.Place or Page.Connect or Page.Local or Page.Modes or Page.StoryMode or Page.RunType && _selected >= 0 && _selected < _items.Count)
        {
            var lines = Wrapped(HelpOf(_items[_selected]), Language.Now == 0 ? 30 : 23); // inside the title's frame

            for (var i = 0; i < lines.Count; i++)
            {
                DrawCentered(lines[i], (_page switch { Page.RunType => 134, Page.Local => 148, Page.Modes => ListY + (_items.Count * ListSpacing) + 2, _ => 144 }) + (i * 10), DimColor);
            }
        }
    }

    private static string HelpOf(MenuItem item) => item.HelpNow?.Invoke() ?? item.Help;

    private void DrawSettings()
    {
        DrawPanel(Panel);

        var header = _selected < 0 ? SelectedColor : TextColor;
        DrawCentered(Fit(Language.T(Tabs[_tab]), 23, true), HeaderY, header);

        if (Tabs.Length > 1)
        {
            DrawText("<", new Vector2(LabelX, HeaderY), header);
            DrawText(">", new Vector2(ValueRight - 8, HeaderY), header);
        }

        DrawRect(new Rect2(LabelX, HeaderY + 12, ValueRight - LabelX, 1), DimColor);

        for (var i = _scroll; i < _items.Count && i < _scroll + VisibleRows; i++)
        {
            DrawRow(i, RowsY + ((i - _scroll) * RowHeight));
        }

        if (_scroll > 0)
        {
            DrawArrow(new Vector2(128, RowsY - 5), true);
        }

        if (_scroll + VisibleRows < _items.Count)
        {
            DrawArrow(new Vector2(128, RowsY + (VisibleRows * RowHeight) + 1), false);
        }

        var help = _rebinding
            ? (ControllerTab ? "PRESS A BUTTON - ESC EMPTIES" : "PRESS A KEY - ESC EMPTIES")
            : _selected < 0 ? _page == Page.Modifiers ? "ACHIEVEMENTS HAVE TO WAIT" : Tabs.Length > 1 ? "LEFT OR RIGHT CHANGES TAB" : "" : _sure >= 0 ? "WARNING! THIS DELETES DATA!" : HelpOf(_items[_selected]);
        var lines = Wrapped(help, 27);

        for (var i = 0; i < lines.Count; i++)
        {
            DrawCentered(lines[i], 206 - ((lines.Count - 1) * 5) + (i * 10), DimColor);
        }
    }

    private void DrawRow(int index, int y)
    {
        var item = _items[index];
        var selected = index == _selected;
        var color = selected ? SelectedColor : TextColor;

        if (selected)
        {
            DrawRect(new Rect2(Panel.Position.X + 4, y - 2, Panel.Size.X - 8, RowHeight), new Color(1, 1, 1, 0.12f));
        }

        if (item.Binding != null)
        {
            DrawText(Scrolled(Language.T(item.Label), 8, selected), new Vector2(LabelX, y), color);
            var bindings = _settings.Bindings(item.Binding, ControllerTab);

            for (var slot = 0; slot < 2; slot++)
            {
                var active = selected && slot == _slot;
                var name = active && _rebinding ? "..." : BindingName(bindings[slot]);
                DrawText(Shorten(Language.T(name.ToUpperInvariant()), 8), new Vector2(SlotX[slot], y), active ? SelectedColor : TextColor);
            }

            return;
        }

        if (item.Slider != null)
        {
            var filled = item.Slider();

            for (var i = 0; i < 10; i++)
            {
                DrawRect(new Rect2(SliderLeft + (i * SliderStep), y, SliderStep - 1, 7), i < filled ? color : new Color(0, 0, 0, 0.5f));
            }
        }

        var value = Fit(Language.T(item.Value?.Invoke() ?? ""), 15, selected);
        var letters = item.Slider != null ? 14 : value == "" ? LineLetters : LineLetters - 1 - value.Length;
        DrawText(Scrolled(Language.T(item.Label), letters, selected), new Vector2(LabelX, y), color);
        var left = ValueRight - _font.TextWidth(value);
        DrawText(value, new Vector2(left, y), index == _sure ? WarningColor : color);

        if (selected && item.Ways?.Invoke() is var (less, more))
        {
            DrawSideArrow(new Vector2(left - 5, y + 3), less, -2);
            DrawSideArrow(new Vector2(ValueRight + 4, y + 3), more, 2);
        }
    }

    /// <summary>What doesn't fit goes past while its row is selected, and is cut off otherwise.</summary>
    private static string Scrolled(string text, int letters, bool selected)
    {
        if (text.Length <= letters)
        {
            return text;
        }

        // Waits a moment at both ends
        var hidden = text.Length - letters;
        var step = selected ? (int)(Time.GetTicksMsec() / 250 % (ulong)(hidden + 8)) : 0;
        return text.Substring(Math.Clamp(step - 4, 0, hidden), letters);
    }

    private void DrawSideArrow(Vector2 center, bool shown, int tip)
    {
        if (shown)
        {
            DrawColoredPolygon(new[] { center + new Vector2(-tip, -4), center + new Vector2(-tip, 4), center + new Vector2(tip, 0) }, SelectedColor);
        }
    }

    private string BindingName(string binding)
    {
        if (binding == "")
        {
            return "-";
        }

        if (!ControllerTab)
        {
            return binding;
        }

        if (GameSettings.ParseAxis(binding, out var axis, out var direction))
        {
            return axis switch
            {
                JoyAxis.LeftX => direction < 0 ? "LS LEFT" : "LS RIGHT",
                JoyAxis.LeftY => direction < 0 ? "LS UP" : "LS DOWN",
                JoyAxis.RightX => direction < 0 ? "RS LEFT" : "RS RIGHT",
                JoyAxis.RightY => direction < 0 ? "RS UP" : "RS DOWN",
                JoyAxis.TriggerLeft => PadName("LT", "L2", "ZL"),
                JoyAxis.TriggerRight => PadName("RT", "R2", "ZR"),
                _ => "AXIS " + (int)axis,
            };
        }

        return (JoyButton)int.Parse(binding) switch
        {
            JoyButton.A => PadName("A", "CROSS", "B"),
            JoyButton.B => PadName("B", "CIRCLE", "A"),
            JoyButton.X => PadName("X", "SQUARE", "Y"),
            JoyButton.Y => PadName("Y", "TRIANGLE", "X"),
            JoyButton.Back => PadName("VIEW", "SHARE", "MINUS"),
            JoyButton.Guide => "HOME",
            JoyButton.Start => PadName("MENU", "OPTIONS", "PLUS"),
            JoyButton.LeftStick => PadName("LS", "L3", "LS"),
            JoyButton.RightStick => PadName("RS", "R3", "RS"),
            JoyButton.LeftShoulder => PadName("LB", "L1", "L"),
            JoyButton.RightShoulder => PadName("RB", "R1", "R"),
            JoyButton.DpadUp => "D-UP",
            JoyButton.DpadDown => "D-DOWN",
            JoyButton.DpadLeft => "D-LEFT",
            JoyButton.DpadRight => "D-RIGHT",
            _ => "BUTTON" + binding,
        };
    }

    private static string PadName(string xbox, string playStation, string nintendo)
    {
        var pads = Input.GetConnectedJoypads();
        var name = pads.Count > 0 ? Input.GetJoyName(pads[0]).ToLowerInvariant() : "";

        if (name.Contains("sony") || name.Contains("ps3") || name.Contains("ps4") || name.Contains("ps5")
            || name.Contains("playstation") || name.Contains("dualsense") || name.Contains("dualshock"))
        {
            return playStation;
        }

        return name.Contains("nintendo") || name.Contains("switch") || name.Contains("joy-con") ? nintendo : xbox;
    }

    private const double FitWait = 1.2, FitLetters = 6; // seconds, and letters per second
    private (Page Page, int Row) _fitRow;
    private double _fitTime;

    /// <summary>Text that is too long moves along in the chosen row, so that all of it can be read.</summary>
    private string Fit(string text, int length, bool chosen)
    {
        var hidden = text.Length - length;

        if (hidden <= 0 || !chosen)
        {
            return Shorten(text, length);
        }

        var at = (_fitTime % ((FitWait * 2) + (hidden / FitLetters))) - FitWait;
        return text.Substring(Math.Clamp((int)(at * FitLetters), 0, hidden), length);
    }

    private static string Shorten(string text, int length)
    {
        return text.Length <= length ? text : text[..(length - 1)] + ".";
    }

    private void DrawCentered(string text, int y, Color color)
    {
        DrawText(text, new Vector2(CenterX(text), y), color);
    }

    private void DrawText(string text, Vector2 position, Color color)
    {
        if (_settings["visuals/text_shadows"] == 1)
        {
            _font.Draw(this, text, position + new Vector2(1, 1), ShadowColor);
        }

        _font.Draw(this, text, position, color);
    }

    private void DrawArrow(Vector2 center, bool up)
    {
        var tip = up ? -2 : 2;
        DrawColoredPolygon(new[] { center + new Vector2(-4, -tip), center + new Vector2(4, -tip), center + new Vector2(0, tip) }, SelectedColor);
    }

    private int CenterX(string text) => (256 - _font.TextWidth(text)) / 2;

    private static int Wrap(int value, int count) => ((value % count) + count) % count;
}
