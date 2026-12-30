using Godot;
using Nescafe;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Smb2Godot;

/// <summary>
/// Godot host for the SMB2 NES runtime: runs the NES core, shows its picture,
/// plays its sound and feeds it keyboard, controller and mouse input.
/// </summary>
public partial class Main : Node2D
{
    private const double NesFrameTime = 1.0 / 60.0988;
    public static readonly string UserRom = DataFolder.At("smb2.nes");
    private const ulong LoadingTime = 12000; // microseconds in one frame
    private static string PackFolder => Profiles.At("resource_packs");

    // SMB2 work RAM
    private const ushort PlayerScreenY = 0x042B;
    private const ushort CurrentCharacter = 0x008F;
    private const ushort GameOverChoice = 0x0008;
    private const ushort ScreenKind = 0x0100;
    private const ushort GameMode = 0x04EC;
    private const ushort ExtraLives = 0x04ED;
    private const ushort SoundEffect1 = 0x0607; // pulse 2
    private const ushort Sample = 0x0608;
    private const ushort MusicPlaying = 0x0609;
    private const ushort StoryWait = 0x0002, StoryPlace = 0x0016; // on the title screen
    private const byte StoryReady = 0x52;
    private const ushort SoundEffect2 = 0x060D; // pulse 1
    private const ushort SoundEffect3 = 0x060E; // noise
    private const ushort Milestone = 0x06F3;    // 0 only on the title screen

    private const int ScreenMenu = 0x40;
    private const int ScreenArea = 0x80; // entering or playing an area
    private const int MusicWithSamples = 0x14;  // these songs play drums as samples

    private static readonly byte[] TextPlease = { 0xE9, 0xE5, 0xDE, 0xDA, 0xEC, 0xDE };
    private static readonly byte[] TextRetry = { 0xEB, 0xDE, 0xED, 0xEB, 0xF2 };
    private static readonly byte[] TextWarp = { 0xF0, 0xDA, 0xEB, 0xE9 };

    // Characters from left to right on the select screen, as numbered by the game.
    private static readonly int[] CharacterOrder = { 0, 3, 2, 1 };

    private static readonly string[] PaletteHex =
    {
        "626262", "001FB2", "2404C8", "5200B2", "76007A", "88003C", "840000", "661400",
        "3C2A00", "004000", "004610", "00444C", "003290", "000000", "000000", "000000",
        "A8A8A8", "004CFF", "4C2CFF", "8A14FF", "B600CA", "CC007A", "C61A00", "A23800",
        "6C5400", "006C00", "00742C", "007082", "0056E6", "101010", "000000", "000000",
        "FEFEFE", "388CFF", "8468FF", "C44CFF", "F038FF", "FF38C0", "FF502C", "F47800",
        "BE9A00", "2CB800", "00C44C", "00C0B4", "009CFF", "484848", "000000", "000000",
        "FEFEFE", "A8D8FF", "D0C0FF", "ECB8FF", "FFB8FF", "FFB8D8", "FFC0B0", "FFD8A0",
        "F0E080", "B8F080", "90F8A0", "80F0D8", "80E0FF", "A0A0A0", "000000", "000000",
    };

    private static readonly Color[] NesPalette = BuildPalette();

    private readonly GameSettings _settings = new();
    private readonly bool[] _buttons = new bool[8];
    private readonly bool[] _pressed = new bool[8];

    private Nescafe.Console _console;
    private WideRenderer _renderer;
    private readonly Styles _styles = new();
    private StyleSound _sound;
    private WideLevel _wide;
    private Party _party;
    private LevelRun _run;
    private Race _race;
    private Progress _progress;
    private Accounts _accounts;
    private ImportTransfer _transfer;
    private NearbyCopy _nearby;
    private Updater _updates;
    private Extras _extras;
    private readonly YoshiHunt _hunt = new();
    private bool _story;        // the title screen is telling the story, chosen in the menu
    private bool _storyEnds;

    // Playing together. Taking turns, each player has a whole game of their own.
    private sealed record Game(Nescafe.Console Console, WideRenderer Renderer, WideLevel Wide, Party Party, TurnWatch Watch, LevelRun Run, Comfort Comfort, Extras Extras)
    {
        public bool Out { get; set; }
        public bool Played { get; set; }
    }


    private List<Game> _games = new();
    private int _turn;
    private int _nextTurn = -1;
    private PlayMode _mode = PlayMode.Alone;
    private string[] _devices = Array.Empty<string>();
    private readonly byte[] _taps = new byte[Party.MaxPlayers];
    private readonly int[] _moveTaps = new int[Party.MaxPlayers];
    private readonly byte[] _blockedPads = new byte[Party.MaxPlayers];
    private bool _playing;
    private MenuOverlay _menu;
    private Online _online;
    private byte[] _originalRom;
    private byte[] _rom;
    private double _accumulator;
    private const ushort SoundQueues = 0x0600;
    private GameScreen _screen = GameScreen.Other;
    private byte[] _titleFrame; // the title screen, in the NES's color numbers
    private int _titleFrames;
    private readonly Intro _intro = Intro.Open();
    private int _startFrames;
    private Vector2 _origin;
    private int _extra;

    private int _mouseTapA;
    private int _mouseTapStart;
    private int _mouseTapSelect;
    private int _characterTarget = -1;
    private int _characterTimer;

    private AudioStreamPlayer _audioPlayer;
    private AudioStreamGeneratorPlayback _playback;
    private int _audioCapacity;
    private float _lastSample;

    private DevTools _dev;
    private readonly Touch _touch = new();
    private readonly LevelLook _look = new();
    private Achievements _achievements;

    private static Color[] BuildPalette()
    {
        var colors = new Color[64];

        for (var i = 0; i < 64; i++)
        {
            var hex = PaletteHex[i];
            colors[i] = new Color(
                Convert.ToInt32(hex.Substring(0, 2), 16) / 255f,
                Convert.ToInt32(hex.Substring(2, 2), 16) / 255f,
                Convert.ToInt32(hex.Substring(4, 2), 16) / 255f);
        }

        return colors;
    }

    public Touch TouchControls => _touch;

    /// <summary>The unmodified ROM, for verification.</summary>
    public byte[] OriginalRom => _originalRom;

    public override void _Ready()
    {
        _dev = new DevTools(OS.GetCmdlineUserArgs());
        _menu = GetNode<MenuOverlay>("Menu");

        GetWindow().Title = "Super Mario Bros. 2 Definitive Edition";
        _settings.Load();
        Language.Use(_settings["game/lang"]);
        _settings.Attach(GetWindow());
        GetWindow().SizeChanged += _settings.OnWindowResized;

        DirAccess.MakeDirRecursiveAbsolute(PackFolder);

        // The back button of Android is for going back, not for closing the game.
        GetTree().QuitOnGoBack = false;
        _touch.Paused += PauseByTouch;
        _touch.Shot += ShootByTouch;
        _touch.Tapped = point => UseBattleAt(GetGlobalTransformWithCanvas().AffineInverse() * point);
        _touch.WentBack += _menu.GoBack;
        _touch.Chosen += _menu.ChooseByTouch;
        _touch.Settings = _settings;
        _touch.TestInsets = _dev.Insets;
        _menu.MoveButtons += _touch.StartEditing;
        _touch.Chatted += () =>
        {
            _menu.OpenChat(true);
            BlockHeldButtons();
        };
        AddChild(_touch);
        _look.Initialize(this);
        AddChild(_look);
        AddChild(_curtain);
        MoveChild(_look, 0); // under the menu and the numbers
        MoveChild(_curtain, 1);

        _originalRom = FindRom();
        Profiles.MoveOldAccounts(_settings.SaveSlot);
        _progress = new Progress(_settings.SaveSlot);
        _accounts = new Accounts(_progress, _dev.AccountServer) { CanReplace = () => _console != null && _screen == GameScreen.Title && _menu.IsOpen };
        ImportTransfer.IsPlayable = IsPlayable;
        _transfer = new ImportTransfer(_accounts, _originalRom, () => PackDirectory, _dev.DriveServer, _dev.AccountServer != null);
        _nearby = new NearbyCopy { Loopback = _dev.Loopback };
        AddChild(_nearby);

        if (_originalRom == null)
        {
            ShowRomPrompt();
            return;
        }

        _accounts.Received += () =>
        {
            CloudSaves.UseSettings(_progress, _settings);
            _settings.Apply();
        };
        _settings.Saved += () =>
        {
            if (_accounts.SignedIn && CloudSaves.KeepSettings(_progress, _settings))
            {
                _progress.Announce();
            }
        };
        _accounts.Changed += _menu.RefreshAccount;
        _updates = new Updater(_dev.UpdateServer, _dev.UpdateSystem);
        _updates.Changed += _menu.RefreshUpdates;

        var font = new NesFont(LoadChr(_originalRom));
        _touch.Font = font;
        _menu.Initialize(font, _settings, this);
        _ = _transfer.KeepUp();
        _menu.PlayRun += StartRun;
        _menu.ShowStory += ShowStory;
        _menu.Leave += ReturnToTitle;
        _menu.PlayTogether += PlayTogether;
        _menu.RestartLevel += RestartLevel;
        _menu.ResetGame += PowerOn;
        _hunt.Finished += FinishEggHunt;
        Extras.AdvanceRom = AdvanceRom.Open(_styles.Rom(Styles.Advance));

        _achievements = new Achievements(_progress);
        _achievements.Unlocked += _menu.ShowAchievements;
        var changed = Modifiers.Unlocked(_progress);
        _progress.Changed += () => changed = Modifiers.Unlocked(_progress);
        _progress.Saved += () =>
        {
            if (!changed && Modifiers.Unlocked(_progress))
            {
                changed = true;
                _menu.ShowNotice("YOU FINISHED EVERY LEVEL!", "MODIFIERS ARE NOW IN THE PAUSE MENU.");
            }
        };
        _online = new Online(_settings) { Loopback = _dev.Loopback };
        _online.Problem += _menu.ShowOnlineProblem;
        _online.Changed += _menu.RefreshOnline;
        _online.GamePicked += _menu.OnGamePicked;
        _race = new Race(_settings, _online) { InLobby = () => _menu.WaitsForRace };
        _race.VoteBegan += _menu.OnVote;
        _race.VoteStopped += _menu.OnVoteStopped;
        _race.Drawn += _menu.OnDrawn;
        _race.Changed += _menu.OnRaceChanged;
        _race.Enter += StartRace;
        _race.TimeUp += () => { _run.Finish(); ShowResults(); };
        SetUpBattle();
        SetUpEditor(font);
        AddChild(_online);

        SetupAudio();
        PowerOn();

        foreach (var setting in _dev.Settings)
        {
            var parts = setting.Split('=');
            _settings[parts[0]] = int.Parse(parts[1]);
        }

        if (_dev.Settings.Count > 0)
        {
            _settings.Apply();
        }

        Language.Use(_settings["game/lang"]);

        // Not in every test
        if ((!_dev.Turbo && !WebPage.Is) || _dev.UpdateServer != null)
        {
            _ = _updates.Check();
        }
    }

    public override void _ExitTree()
    {
        Backstage.Close();
        GetWindow().SizeChanged -= _settings.OnWindowResized;

        if (_console != null)
        {
            _settings.Save();
        }
    }

    // --- Starting the game ---------------------------------------------------

    /// <summary>Starts the game from the beginning, with the enabled resource packs.</summary>
    private void PowerOn()
    {
        _online.BackInLobby();
        _rom = ApplyPacks(out var problem);

        if (!StartConsole(_rom))
        {
            problem = "PACK DOES NOT WORK";
            _rom = _originalRom;
            StartConsole(_rom);
        }

        _menu.Close();

        if (problem != null)
        {
            _menu.ShowMessage(problem);
        }
    }

    /// <summary>Goes on to the title screen at once, without its black screen.</summary>
    private void Boot(int titleFrames)
    {
        for (var i = 0; i < 300 && _titleFrames < titleFrames; i++)
        {
            _console.GoUntilFrame();
            _console.Apu.TakeSamples();
            UpdateScreen();
        }
    }

    /// <summary>Starts what was chosen in the menu, from the title screen or after a run.</summary>
    private void StartRun(RunPlan plan) => StartRun(plan, null);

    /// <summary>The same with friends on this device, who go on with the story together.</summary>
    private void StartRun(RunPlan plan, string[] devices)
    {
        if (plan.OwnStory && _online.MayPick)
        {
            _online.PickGame(SharedGame.Of(plan, _progress, Comfort.StartingLives[_settings["difficulty/start_lives"]]));
        }
        else
        {
            _online.BackInLobby();
        }

        StartConsole(_rom);
        var game = _games[0];
        game.Comfort.Fair = plan.Kind is not (RunKind.Story or RunKind.Custom);
        game.Run.Choose(plan);

        if (plan.Kind == RunKind.LevelMarathon && _settings["marathon/ghost"] == 1)
        {
            game.Run.Best = Ghost.Load(_progress.ReadFile(RecordingName(plan.Level, plan.Warp)));
        }

        game.Extras.Begin(plan);

        if (devices != null)
        {
            _mode = plan.Kind == RunKind.Race ? PlayMode.Versus : PlayMode.Coop;
            _devices = devices;
            _party.Begin(_mode, devices.Length);

            if (plan.Kind == RunKind.Race)
            {
                Array.ConvertAll(_race.Racers.Take(devices.Length).ToArray(), r => r.Look).CopyTo(_party.Characters, 0);
            }
        }

        game.Watch.SkipTitle();
        _menu.Close();
        BlockHeldButtons();
    }

    /// <summary>Everybody starts the level of the race.</summary>
    private void StartRace() => StartRun(new RunPlan(RunKind.Race, _race.Level, Character: _race.Racers[_race.Me].Look), _race.Devices);

    private static string RecordingName(int level, bool warp) => $"{Progress.Recordings}/{Levels.Name(level)}{(warp ? "w" : "")}.json";

    private void OnLevelBegun()
    {
        if (_extras.InEggHunt)
        {
            _extras.NewTry();
        }

        if (_run.Plan?.Kind == RunKind.EggHunt)
        {
            _hunt.Start();
        }
    }

    private int _eggFrames;

    /// <summary>Both eggs were found after this many frames.</summary>
    private void FinishEggHunt(int frames)
    {
        _eggFrames = frames;
        _run.Finish();
    }

    /// <summary>Saves how a run ended, and shows it.</summary>
    private void ShowResults()
    {
        var plan = _run.Plan;
        var name = Levels.Name(plan.Level);

        if (plan.Kind == RunKind.Custom)
        {
            EndMadeLevel();
            return;
        }

        if (plan.Kind == RunKind.Battle)
        {
            EndBattleLevel();
            return;
        }

        if (plan.Kind == RunKind.Race)
        {
            if (!_race.Shared)
            {
                _race.Reached(0);
            }

            _menu.OpenRaceResult();
            BlockHeldButtons();
            return;
        }

        RunResult result;

        switch (plan.Kind)
        {
            case RunKind.EggHunt:
                result = new RunResult(plan, _eggFrames, _progress.Get("egg_hunt/" + name), false);
                _eggFrames = 0;

                if (result.NewBest)
                {
                    _progress.Set("egg_hunt/" + name, result.Frames);
                }

                break;

            default:
                int? level = plan.OneLevel ? plan.Level : null;
                result = new RunResult(plan, _run.Frames, _progress.BestTime(level, _run.Warped), _run.Warped);

                if (result.NewBest)
                {
                    if (_run.Recording != null)
                    {
                        _progress.WriteFile(RecordingName(plan.Level, _run.Warped), _run.Recording.Save());
                    }

                    _progress.Set(Progress.TimeName(level, _run.Warped), result.Frames);
                }

                break;
        }

        _menu.OpenResults(result);
        BlockHeldButtons();
    }

    /// <summary>From a run back to the title menu, on the page it was chosen from.</summary>
    private void ReturnToTitle(MenuOverlay.Page page)
    {
        _race.Leave();
        _battle.Leave();
        PowerOn();
        Boot(31);
        _menu.OpenTitle(TitleImage(), page);
        BlockHeldButtons();
    }

    public void SelectSlot(int slot)
    {
        if (slot == _progress.Slot)
        {
            return;
        }

        _progress.Select(slot);
        _settings.SaveSlot = slot;
        _settings.Save();
    }

    public bool CanChangeProfile => !_accounts.Busy && !_transfer.Busy && !_online.Active;

    /// <summary>Everything that belongs to a player is another one's from here on.</summary>
    public bool ChooseProfile(int id)
    {
        _settings.Save();

        if (!CanChangeProfile || !Profiles.Choose(id))
        {
            return false;
        }

        DirAccess.MakeDirRecursiveAbsolute(PackFolder);
        _settings.LoadProfile();
        Language.Use(_settings["game/lang"]);
        _progress.Select(_settings.SaveSlot);
        _accounts.LoadSession();
        _ = _transfer.KeepUp();
        ReturnToTitle(MenuOverlay.Page.Title);
        return true;
    }

    // --- The story of the title screen, from the Extras menu -----------------

    private void ShowStory()
    {
        PowerOn();
        Boot(31);

        // The title screen is ready when it has set up where the story goes.
        for (var i = 0; i < 300 && _console.CpuMemory.Read(StoryPlace) != StoryReady; i++)
        {
            Boot(_titleFrames + 1);
        }

        // It counts down to its story. Let it be there already.
        _console.CpuMemory.Write(StoryWait, 7);
        _console.CpuMemory.Write(0x10, 0x0F);
        _story = true;
        _storyEnds = false;
        _mouseIdle = 10;
    }

    /// <summary>The story starts the title screen over when it has been told.</summary>
    private void WatchStory()
    {
        if (!_story)
        {
            return;
        }

        var told = _console.CpuMemory.Read(0x19) != 0;

        if (_storyEnds && !told)
        {
            EndStory();
        }
        else
        {
            _storyEnds = told;
        }
    }

    private void EndStory()
    {
        _story = false;
        ReturnToTitle(MenuOverlay.Page.Extras);
    }

    private bool EndsStory(InputEvent @event) => @event switch
    {
        InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } => true,
        InputEventKey { Pressed: true, Echo: false } key => key.Keycode is Key.Enter or Key.KpEnter or Key.Escape or Key.Space
            || _settings.Matches("ui_accept", key) || _settings.Matches("ui_back", key) || _settings.Matches("pause", key),
        InputEventJoypadButton { Pressed: true } button => button.ButtonIndex == JoyButton.Start
            || _settings.Matches("ui_accept", button) || _settings.Matches("ui_back", button) || _settings.Matches("pause", button),
        _ => false,
    };

    private bool StartConsole(byte[] rom)
    {
        var game = MakeGame(rom);

        if (game == null)
        {
            return false;
        }

        _hunt.Stop();

        _games = new List<Game> { game };
        _mode = PlayMode.Alone;
        _turn = 0;
        _nextTurn = -1;
        Use(game);
        _accumulator = 0;
        _startFrames = 0;
        _titleFrames = 0;
        _screen = GameScreen.Other;
        _playing = false;
        _story = false;
        return true;
    }

    private Game MakeGame(byte[] rom)
    {
        var console = new Nescafe.Console { DrawAction = _ => { } };

        if (!console.LoadCartridge(rom))
        {
            return null;
        }

        console.Ppu.Look = Skins.Player;
        console.Ppu.Dress = Skins.Dress;
        OnlinePose.Learn(console);
        var code = new Smb2Code(console.Cartridge);

        if (code.Has("SoundFrame"))
        {
            console.Cpu.SetHook(code.Offset("SoundFrame"), () =>
            {
                // What the game asks for has to be heard, because it takes that back soon.
                if (console.Apu.StandsStill && !Enumerable.Range(SoundQueues, 6).Any(queue => console.CpuMemory.Read((ushort)queue) != 0))
                {
                    console.Cpu.Return();
                }
            });
        }
        var wide = new WideLevel(console, code);
        var party = new Party(console, code, wide);
        var comfort = new Comfort(console, code, party, _settings);
        var run = new LevelRun(console, code, _progress, party); // after Comfort: a saved story has its own lives
        var extras = new Extras(console, code, party, _settings, _progress, _hunt);
        _ = new CustomLoader(console, code) { Playing = () => run.Plan?.Custom };
        var game = new Game(console, new WideRenderer(console, NesPalette), wide, party, new TurnWatch(console, code), run, comfort, extras);
        var players = new OnlinePlayers(console, code, party, _online, run) { Look = () => extras.Moveset.Look };
        _ = new RaceTrack(console, code, party, run, _race, players);
        _field = new BattleField(console, code, wide, run, _battle);
        run.LevelBegun += OnLevelBegun;
        extras.Reached += OnReached;
        game.Party.Won += player =>
        {
            if (run.Plan?.Kind == RunKind.Race)
            {
                _race.Reached(player);
            }
            else
            {
                _menu.ShowMessage($"PLAYER {player + 1} WINS");
            }
        };
        game.Party.Changed += OnPlayersChanged;
        game.Watch.LostLife += last => OnLifeLost(game, last);
        game.Watch.Continued += OnContinue;
        CanPlayTogether = code.Complete;
        return game;
    }

    private void OnReached(string what)
    {
        if (what != "level")
        {
            _achievements.Give(what);
        }
        else if (_mode is PlayMode.Coop or PlayMode.Versus || _online.Others.Any())
        {
            _achievements.Give("together");
        }
    }

    private void Use(Game game)
    {
        _console = game.Console;
        _sound ??= new StyleSound(_styles, _settings) { Report = _dev.ReportSounds ? text => GD.Print(text) : null };
        _sound.Listen(_console, game.Extras.Code);
        _renderer = game.Renderer;
        _wide = game.Wide;
        _party = game.Party;
        _run = game.Run;
        _wide.Extra = _extra;
        _wide.Centered = _settings["video/hud_size"] == 1;
        _extras = game.Extras;
    }

    // --- Playing together ----------------------------------------------------

    public Online Online => _online;
    public Progress Progress => _progress;
    public Achievements Achievements => _achievements;
    public Accounts Accounts => _accounts;
    public ImportTransfer Transfer => _transfer;
    public NearbyCopy Nearby => _nearby;
    public Updater Updates => _updates;
    public LevelRun Run => _run;
    public Race Race => _race;

    /// <summary>Whether the picture shows a level, and not the black or the card before it.</summary>
    public bool ShowsLevel => _screen == GameScreen.Level && !_games[_turn].Watch.OnCard && _console.Ppu.FrameHasBackground;

    /// <summary>For how long this level has been played, however it was started.</summary>
    public int LevelFrames => _run.LevelFrames;

    /// <summary>Whether the ROM, with its packs, still has everything this needs.</summary>
    public bool CanPlayTogether { get; private set; }

    private void PlayTogether(PlayMode mode, string[] devices, RunPlan story)
    {
        if (story != null)
        {
            StartRun(story, devices);
            return;
        }

        _mode = mode;
        _devices = devices;
        _playing = false;

        if (mode == PlayMode.Turns)
        {
            _games[0].Played = true;

            for (var i = 1; i < devices.Length; i++)
            {
                var game = MakeGame(_rom);
                game.Watch.SkipTitle();
                _games.Add(game);
            }
        }
        else
        {
            _party.Begin(mode, devices.Length);
        }

        _menu.Close();
        BlockHeldButtons();
        _startFrames = 60;
    }

    // --- Coming and going in the middle of a level ---------------------------

    private string _lastDevice = GameSettings.Keyboard; // what someone who plays alone holds
    private (string Device, int Id)[] _playersWanted;

    public Color NesColor(int number) => _renderer.GetColor(number);

    /// <summary>Whether players can be added and removed. The story and co-op allow it, but not runs that are about being fair.</summary>
    public bool CanChangePlayers => CanPlayTogether && _screen == GameScreen.Level && ShowsLevel && _mode != PlayMode.Turns && !_online.Active
        && (_run.Plan == null ? _party.Active : _run.Plan.Kind == RunKind.Story);

    /// <summary>What each player holds and who they are now, with the changes that are still to come.</summary>
    public (string Device, int Id)[] PlayersWanted => _party.Changing ? _playersWanted
        : (_party.Active ? _devices : new[] { _lastDevice }).Select((device, id) => (device, id)).ToArray();

    /// <summary>Sets who should play once the level goes on. Someone new has -1 as their number.</summary>
    public void WantPlayers((string Device, int Id)[] players)
    {
        var same = players.Length == (_party.Active ? _party.Count : 1) && !players.Where((p, i) => p.Id != i).Any();
        _playersWanted = same ? null : players;
        _party.Change(same ? null : Array.ConvertAll(players, p => p.Id));
    }

    private void OnPlayersChanged(int[] from)
    {
        _mode = _party.Mode;
        _devices = Array.ConvertAll(_playersWanted, p => p.Device);
        _playersWanted = null;
        Array.Clear(_taps);
        Array.Clear(_moveTaps);
        Array.Clear(_blockedPads);
        _extras.Moveset.Arrange(from);
    }

    /// <summary>Pressing Jump on something nobody plays with yet joins in, if that is turned on.</summary>
    private bool JoinInLevel(InputEvent @event)
    {
        if (_menu.IsOpen)
        {
            return false;
        }

        if (_settings["gameplay/join_in_level"] == 1 && CanChangePlayers && !_party.Changing && _party.Count < Party.MaxPlayers
            && _settings.DeviceThatJumped(@event) is { } device && !Array.Exists(PlayersWanted, p => p.Device == device))
        {
            WantPlayers(PlayersWanted.Append((device, -1)).ToArray());
            return true;
        }

        if (_mode == PlayMode.Alone)
        {
            _lastDevice = @event switch
            {
                InputEventJoypadButton { Pressed: true } button => GameSettings.Pad + button.Device,
                InputEventKey { Pressed: true } or InputEventMouseButton { Pressed: true } => GameSettings.Keyboard,
                _ => _lastDevice,
            };
        }

        return false;
    }

    /// <summary>Back on the title screen, everybody chooses again how to play.</summary>
    private void EndTogether()
    {
        _mode = PlayMode.Alone;
        _party.End();
        _games = new List<Game> { _games[_turn] };
        _turn = 0;
        _nextTurn = -1;
    }

    /// <summary>Taking turns: after losing a life it is the next player's turn.</summary>
    private void OnLifeLost(Game game, bool last)
    {
        if (_mode != PlayMode.Turns)
        {
            return;
        }

        game.Out = last;

        for (var i = 1; i <= _games.Count; i++)
        {
            var next = (_turn + i) % _games.Count;

            if (!_games[next].Out)
            {
                _nextTurn = next;
                game.Console.StopNow = next != _turn;
                return;
            }
        }
    }

    /// <summary>Taking turns: a continue is for everybody.</summary>
    private void OnContinue(byte left)
    {
        if (_mode != PlayMode.Turns || !_games.TrueForAll(g => g.Out))
        {
            return;
        }

        for (var i = 0; i < _games.Count; i++)
        {
            _games[i].Out = false;
            _games[i].Played = i == _turn; // back at the character select screen

            if (i != _turn)
            {
                _games[i].Watch.ContinueWith(left);
            }
        }
    }

    private void ChangeTurn()
    {
        if (_nextTurn < 0)
        {
            return;
        }

        if (_nextTurn != _turn)
        {
            _turn = _nextTurn;
            Use(_games[_turn]);
            BlockHeldButtons();

            // The first time, the character select screen says it already.
            if (_games[_turn].Played)
            {
                _menu.ShowMessage($"PLAYER {_turn + 1}");
            }

            _games[_turn].Played = true;
        }

        _nextTurn = -1;
    }

    /// <summary>The player whose buttons the game itself gets.</summary>
    private int InCharge => _mode == PlayMode.Turns ? _turn : _party.Leader;

    /// <summary>Signs around the players, from the corner of the NES screen.</summary>
    public IEnumerable<Mark> Marks
    {
        get
        {
            if (_console == null || _screen != GameScreen.Level || !_console.Ppu.FrameHasSprites)
            {
                yield break;
            }

            foreach (var sprite in _console.Ppu.FrameExtra)
            {
                if (sprite.Note is Mark mark)
                {
                    yield return mark;
                }
            }
        }
    }

    /// <summary>Pictures and points to draw over the level, in time with the picture.</summary>
    public IEnumerable<object> Notes
    {
        get
        {
            if (_console == null || _screen != GameScreen.Level || !_console.Ppu.FrameHasSprites)
            {
                yield break;
            }

            foreach (var sprite in _console.Ppu.FrameExtra)
            {
                if (sprite.Note is Picture or Points or Stamps)
                {
                    yield return sprite.Note;
                }
            }
        }
    }

    /// <summary>The character each player points at, from left to right, and whether they are sure.</summary>
    public IEnumerable<(int Place, bool Ready)> Choices
    {
        get
        {
            for (var i = 0; _party.Active && _party.Choosing && _screen == GameScreen.CharacterSelect && _console.Ppu.FrameHasBackground && i < _party.Count; i++)
            {
                yield return (Array.IndexOf(CharacterOrder, _party.Characters[i]), _party.Ready(i));
            }
        }
    }

    /// <summary>Each style has its own choice of whether there is scenery behind the levels.</summary>
    private void ShowBackgrounds(WideRenderer renderer, int style)
    {
        var show = _settings[GameSettings.BackgroundKeys[style]] != 0;
        renderer.Backgrounds = show && renderer.Style == null ? _styles.ClassicScenery : null;
        renderer.Parallax = _settings["visuals/parallax_style"];
        renderer.Shadows = _settings["video/drop_shadows"] == 1;

        if (renderer.Style != null)
        {
            renderer.Style.ShowScenery = show;
            renderer.Style.Parallax = renderer.Parallax;
            renderer.Style.Shadows = renderer.Shadows;
        }
    }

    /// <summary>For testing: pictures of the whole area in each style.</summary>
    public void DrawWholeArea(string path)
    {
        for (var style = 0; style < 3; style++)
        {
            var renderer = new WideRenderer(_console, NesPalette) { Style = _styles.Renderer(_console, style) };
            ShowBackgrounds(renderer, style);

            if (renderer.Style != null)
            {
                renderer.Style.Placed = _extras.Layout.Placed;

                if (!renderer.Style.Knows(_console.CpuMemory))
                {
                    GD.Print($"No area in style {style}");
                    continue;
                }
            }

            renderer.DrawWholeArea().SavePng($"{path}_{style}.png");
        }
    }

    /// <summary>Whether characters are chosen on the stage of Advance, which shows three of them.</summary>
    public bool ShowsStage => _screen == GameScreen.CharacterSelect && _renderer.Style?.Style == Styles.Advance;

    public static string CharacterAt(int place) => Skins.Name(CharacterOrder[place]);

    /// <summary>Who is playing, for the screens around the levels.</summary>
    public (string Text, Color Color, int Y)? Caption
    {
        get
        {
            if (_mode == PlayMode.Alone || !_playing)
            {
                return null;
            }

            var onCard = _games[_turn].Watch.OnCard;

            if (_screen == GameScreen.CharacterSelect && !onCard)
            {
                return _mode != PlayMode.Turns ? null : ($"PLAYER {InCharge + 1}", PlayerColor(InCharge), 62);
            }

            if (_mode == PlayMode.Turns && (onCard || _screen == GameScreen.GameOver))
            {
                return ($"PLAYER {_turn + 1}", PlayerColor(_turn), 12);
            }

            if (_mode == PlayMode.Turns || !onCard)
            {
                return null;
            }

            var names = new List<string>();

            for (var i = 0; i < _party.Count; i++)
            {
                var name = Skins.Name(_party.Characters[i]);
                names.Add(_mode == PlayMode.Versus ? $"{name} {_party.Wins[i]}" : name);
            }

            var between = _mode == PlayMode.Versus ? "  " : " + ";
            return names.Count <= 4 ? (string.Join(between, names), Colors.White, 12)
                : (string.Join(between, names.Take(4)) + "\n" + string.Join(between, names.Skip(4)), Colors.White, 6);
        }
    }

    // The same colors as Super Mario Bros. Definitive Edition.
    public static Color PlayerColor(int player)
    {
        return new Color(new[] { "5050ff", "f73910", "1a912e", "ffb762", "a83ce0", "00a8a8", "ff70b8", "909090" }[player % 8]).Lerp(Colors.White, 0.4f);
    }

    private byte[] ApplyPacks(out string problem)
    {
        var rom = _originalRom;
        problem = null;

        // The first is the strongest, so it goes on top of the others.
        foreach (var pack in _settings.ResourcePacks.AsEnumerable().Reverse())
        {
            var file = Path.Combine(ProjectSettings.GlobalizePath(PackFolder), pack);

            try
            {
                rom = Directory.Exists(file) ? FolderPack.Apply(rom, _originalRom, file) : RomPatcher.Apply(rom, File.ReadAllBytes(file));
            }
            catch (Exception e)
            {
                GD.PushWarning($"Could not apply {pack}: {e.Message}");
                problem = "COULD NOT APPLY A PACK";
            }
        }

        return rom;
    }

    /// <summary>Makes a new resource pack from the player's own copy. Returns its name, or null.</summary>
    public string CreatePack()
    {
        try
        {
            return FolderPack.Create(PackDirectory, _originalRom);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("Could not make a pack: " + e.Message);
            return null;
        }
    }

    public string PackDirectory => ProjectSettings.GlobalizePath(PackFolder);

    /// <summary>In the story, a level can go on with somebody else.</summary>
    public bool CanChangeCharacter => _screen == GameScreen.Level && _mode == PlayMode.Alone && _run.Plan?.Kind == RunKind.Story && CanPlayTogether;

    public int CharacterPlace => Array.IndexOf(CharacterOrder, _console.CpuMemory.Read(CurrentCharacter) & 3);

    public void ChangeCharacter(int place)
    {
        if (place != CharacterPlace)
        {
            _extras.Rules.NextCharacter = CharacterOrder[place];
        }

        BlockHeldButtons();
    }

    private void RestartLevel()
    {
        // The game's own way of starting the level over, without losing a life.
        _console.CpuMemory.Write(GameMode, 1);
        _extras.NewTry();
        _menu.Close();
    }

    private byte[] FindRom()
    {
        var beside = DataFolder.Beside;
        var candidates = new List<string>();

        if (_dev.RomPath != null)
        {
            candidates.Add(_dev.RomPath);
        }
        else if (_dev.NoRom)
        {
            candidates.Add(UserRom);
        }
        else
        {
            candidates.Add("res://rom/smb2.nes");
            candidates.Add(Path.Combine(beside, "smb2.nes"));
            candidates.Add(UserRom);

            // On an iPhone, players put it in the game's folder with the Files app.
            if (Touch.Phone)
            {
                candidates.AddRange(DirAccess.GetFilesAt("user://").Where(f => f.EndsWith(".nes", StringComparison.OrdinalIgnoreCase)).Select(f => "user://" + f));
            }

            if (OS.HasFeature("editor"))
            {
                candidates.Add(ProjectSettings.GlobalizePath("res://../smb2-xkeeper/bin/smb2.nes"));
            }
        }

        foreach (var candidate in candidates)
        {
            if (!Godot.FileAccess.FileExists(candidate))
            {
                continue;
            }

            var data = Godot.FileAccess.GetFileAsBytes(candidate);

            if (IsPlayable(data))
            {
                GD.Print("Loading ROM: " + candidate);
                return data;
            }

            GD.PushWarning("Not a usable SMB2 ROM: " + candidate);
        }

        return null;
    }

    private static bool IsPlayable(byte[] data)
    {
        var cartridge = new Cartridge(data);
        return !cartridge.Invalid && cartridge.MapperNumber == 4 && !cartridge.UsesChrRam
            && cartridge.PrgRomBanks == 8 && cartridge.ChrBanks == 16;
    }

    private void ShowRomPrompt()
    {
        var prompt = new RomPrompt { Settings = _settings, Accounts = _accounts, Transfer = _transfer, Nearby = _nearby, Looks = _styles, Heard = _dev.Record };
        prompt.Got += Use;
        prompt.Again += () =>
        {
            if (FindRom() == null)
            {
                prompt.ShowProblem("NO SUPER MARIO BROS. 2 (USA) ROM WAS FOUND THERE.");
                return;
            }

            GetTree().CallDeferred(SceneTree.MethodName.ReloadCurrentScene);
        };
        prompt.Chosen += path =>
        {
            Use(Godot.FileAccess.GetFileAsBytes(path));
        };

        AddChild(prompt);

        void Use(byte[] data)
        {
            if (!IsPlayable(data))
            {
                prompt.ShowProblem("THAT FILE IS NOT A SUPER MARIO BROS. 2 (USA) ROM.");
                return;
            }

            using (var file = Godot.FileAccess.Open(UserRom, Godot.FileAccess.ModeFlags.Write))
            {
                if (file == null || !file.StoreBuffer(data))
                {
                    prompt.ShowProblem("THE ROM COULD NOT BE SAVED.");
                    return;
                }
            }

            prompt.Thank(() => GetTree().CallDeferred(SceneTree.MethodName.ReloadCurrentScene));
        }
    }

    private static byte[] LoadChr(byte[] rom)
    {
        var start = 16 + ((rom[6] & 4) != 0 ? 512 : 0) + (rom[4] * 16384);
        return rom.AsSpan(start, rom[5] * 8192).ToArray();
    }

    // --- Frame loop ----------------------------------------------------------

    public override void _Process(double delta)
    {
        var began = Time.GetTicksUsec();
        WebPage.KeepFiles(delta);

        if (_console == null)
        {
            _dev.Tick(this);
            return;
        }

        var visible = GetViewport().GetVisibleRect().Size;
        var width = Math.Max(256, (int)Math.Ceiling(visible.X));
        var free = Math.Max(0, (int)(visible.Y - 240));
        _origin = new Vector2(0, free / 2);

        if (ShowsEveryone)
        {
            _origin = new Vector2((width - 256) / 2, width - 256 < 80 ? Math.Min(free, TallTop) : free / 2);
        }

        _menu.Position = new Vector2((width - 256) / 2, _origin.Y);
        _menu.ViewSize = new Vector2(width, visible.Y);
        width = ShowsEveryone ? 256 : width;

        _extra = width - 256;
        PrepareSplit(new Vector2(width, 240));
        _wide.Centered = _settings["video/hud_size"] == 1;
        _console.Ppu.AllSprites = _settings["visuals/sprite_flicker"] == 0;
        Skins.BlueToad = _settings["visuals/toad"] == 1;
        Skins.Toadette = _settings["visuals/princess"] == 1;
        Skins.InNesLevel = _screen == GameScreen.Level && _settings["visuals/style"] == Styles.Classic;
        if (_renderer.SetColors(_settings["visuals/colours"]) && _titleFrame != null)
        {
            _menu.PrepareTitleArt(TitleImage());
        }


        _touch.HasPortals = HasPortals;
        _touch.HasMoves = _extras.Moveset.Allowed;
        _touch.AutoRuns = _extras.On("gameplay/auto_run");
        _touch.Update(new Touch.Scene(!(Editing && !_menu.IsOpen) && !_story && (_menu.IsOpen || _screen != GameScreen.Title), _menu.IsOpen, !_menu.IsOpen && !_story && _screen == GameScreen.Level,
            _menu.CanGoBack, _menu.NeedsPad, _menu.ShowsTouch, _menu.CanChat, _screen == GameScreen.CharacterSelect && _mode == PlayMode.Alone), delta);
        Touch.Player = _mode switch
        {
            PlayMode.Alone => 0,
            PlayMode.Turns => _devices[_turn] == GameSettings.Keyboard ? 0 : -1,
            _ => Array.IndexOf(_devices, GameSettings.Keyboard),
        };

        if (_mode is PlayMode.Coop or PlayMode.Versus && !_party.Active)
        {
            // The others have left, so the last one plays alone, with any device.
            _lastDevice = _devices.FirstOrDefault() ?? GameSettings.Keyboard;
            _mode = PlayMode.Alone;
        }

        if (Editing)
        {
            UpdateCursor(delta);
            _dev.Tick(this);
            QueueRedraw();
            return;
        }

        ReadInput();

        // The title screen keeps running behind its menu; levels are paused.
        var paused = _menu.IsOpen && _screen != GameScreen.Title;
        var racing = _race.Playing && _run.Plan?.Kind == RunKind.Race;
        _race.Tick(_dev.Turbo ? NesFrameTime : delta, racing && ShowsLevel, _menu.IsOpen);
        TickBattle(_dev.Turbo ? NesFrameTime : delta);
        var speed = racing || InBattle ? 1 : GameSettings.FastForwardMultipliers[_settings["gameplay/fast_forward"]] * (_screen == GameScreen.Level ? _extras.Modifiers.Speed * (_extras.Portals.Panning ? 3 : 1) : 1);

        if (_dev.Turbo)
        {
            _accumulator = Math.Max(0, _accumulator % NesFrameTime) + (NesFrameTime * speed);
        }
        else
        {
            // After a hitch, carry on instead of rushing to catch up.
            _accumulator = Math.Min(_accumulator + (delta * speed), NesFrameTime * 4 * Math.Max(1, speed));
        }

        if (racing && _race.Waits && ShowsLevel)
        {
            _accumulator = 0; // for the start
        }

        if (paused)
        {
            _accumulator = 0;
            _run.CountPause(delta);
            PlayWhilePaused(delta);
        }

        var ran = false;

        while (_accumulator >= NesFrameTime)
        {
            _accumulator -= NesFrameTime;

            // The game's own picture is not needed where another style draws the level, or when the next one comes right after it.
            _console.Ppu.Unseen = !_menu.IsOpen && ShowsLevel && (_renderer.HasOwnPicture || _accumulator >= NesFrameTime);
            RunFrame(speed);
            _console.Ppu.Unseen &= !Loading;
            SkipLoading();
            ran = true;

            if (_run.Finished)
            {
                ShowResults();
                break;
            }
        }

        if (ran && speed == 1)
        {
            KeepSoundGoing();
        }

        WatchStory();
        _accounts.Tick(delta);

        if (ran)
        {
            Array.Clear(_pressed);
            Array.Clear(_taps);
            Array.Clear(_moveTaps);
            _mouseLeftTap = _mouseRightTap = false;
        }

        if (_screen != GameScreen.Level)
        {
            _online.Own = null;
        }

        _renderer.Style = _styles.Renderer(_console, _settings["visuals/style"]);
        _renderer.Intro = ShowsIntro ? _intro : null;
        _renderer.IntroStyle = _settings["visuals/style"];
        _menu.HasIntro = ShowsIntro;
        _menu.HasWholeTitle = _intro != null && _titleFrame != null;
        var whole = _menu.ShowsWholeTitle;
        _renderer.WholeTitle = whole ? _titleFrame : null;
        _renderer.Logos = whole || !(_menu.IsOpen || _story) ? _intro : null;

        if (_intro != null)
        {
            _intro.Logo = _settings["visuals/logo"];
            _intro.SubTitled = _settings["visuals/subtitle"] == 1;
            _intro.BesideMenu = whole;
            _intro.Aside = whole && TitleStays ? (int)_menu.PageShift : 0;
            _menu.SmallLogo = _intro.SmallLogo(_settings["visuals/style"], _renderer.GetColor);
        }

        _menu.HasFrame = !ShowsIntro && _renderer.Style is { HasPictures: true } && _console.Ppu.FrameHasBackground;

        ShowBackgrounds(_renderer, _settings["visuals/style"]);

        if (_renderer.Style != null)
        {
            _renderer.Style.Placed = _extras.Layout.Placed;
            _renderer.Style.WholeTitle = whole;
            _renderer.Style.ForMenu = _menu.HasFrame && _menu.IsOpen && _menu.AtTitle;
        }

        if (_dev.ReportArt && _renderer.Style != null)
        {
            _renderer.Style.Report = text => GD.Print(text);
        }

        BlackFrames += Loading ? 1 : 0;
        MoveCurtain(delta, width);

        // Screens can be faster than the game.
        var same = !ran && _shown == (_renderer, _renderer.Style, width) && _screen == GameScreen.Level && !_menu.IsOpen;

        if (!HoldsPicture && !same)
        {
            _renderer.Render(width, _screen);
        }

        _shown = HoldsPicture || _menu.IsOpen ? default : (_renderer, _renderer.Style, width);

        _look.Show(_origin, new Vector2(width, 240));
        QueueRedraw();
        UpdateCursor(delta);
        WorkTime = (Time.GetTicksUsec() - began) / 1000.0;
        _dev.Tick(this);
    }

    private (WideRenderer, StyleRenderer, int) _shown; // what the picture was drawn with, while a level is played

    /// <summary>Whether the intro of Super Mario Advance is in the place of the title screen.</summary>
    private bool ShowsIntro => _intro != null && _settings["visuals/title_screen"] == 1 && _screen == GameScreen.Title && !_story;

    // The title screen of Advance has a landscape that fills the picture. Only its logo moves aside for the big buttons.
    private bool TitleStays => _menu.HasIntro || (_menu.ShowsWholeTitle && _settings["visuals/style"] == Styles.Advance);

    private void RunIntro()
    {
        if (!ShowsIntro)
        {
            _intro?.Wait();
            return;
        }

        var ram = _console.CpuMemory;

        // The title screen itself waits, instead of telling its story and starting over.
        if (ram.Read(StoryPlace) == StoryReady && ram.Read(StoryWait) is > 6 and < 0x10)
        {
            ram.Write(StoryWait, 0x25);
        }

        _sound.PlayIntro(_intro.Tick(_menu.IsOpen));
    }

    /// <summary>Whether the game has turned its picture off to draw the next screen.</summary>
    private bool Loading => _screen != GameScreen.Title && !_console.Ppu.FrameHasBackground;

    /// <summary>
    /// The NES needs many frames to draw a new screen, and shows nothing
    /// meanwhile. This goes through them as fast as the computer can.
    /// </summary>
    private void SkipLoading()
    {
        if (_settings["gameplay/fast_loading"] == 0)
        {
            return;
        }

        // Nobody hears these frames, so the music waits and then goes on where it was.
        _console.Apu.StandsStill = true;
        var start = Time.GetTicksUsec();
        var longest = 0ul;

        for (var i = 0; i < 30 && Loading; i++)
        {
            var before = Time.GetTicksUsec();

            if (_dev.Turbo ? i >= 6 : before - start + longest > LoadingTime)
            {
                break;
            }

            RunFrame(0);
            longest = Math.Max(longest, Time.GetTicksUsec() - before);
        }

        _console.Apu.StandsStill = false;
    }

    // --- Between two screens -------------------------------------------------

    private const float CurtainFalls = 0.05f, CurtainRises = 0.15f; // seconds
    private readonly ColorRect _curtain = new() { Color = Colors.Black, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private float _dark;
    private bool _loaded = true;
    private int _leaves; // for how many frames the game has been in another area than the one that is shown
    private (byte, byte) _shownPlace;
    private const ushort CurrentLevel = 0x0531, CurrentArea = 0x0532;

    /// <summary>Whether the last picture stays, because the game shows nothing while it draws the next one.</summary>
    public bool HoldsPicture { get; private set; }

    /// <summary>The old screen gets dark while the next one loads, which then appears from the dark.</summary>
    private void MoveCurtain(double delta, int width)
    {
        var time = (float)(_dev.Turbo ? NesFrameTime : Math.Min(delta, 1 / 30.0));

        // The game already is in the next area for a frame or two that still show the old one.
        var place = (_console.CpuMemory.Read(CurrentLevel), _console.CpuMemory.Read(CurrentArea));
        _leaves = !Loading && _loaded && _screen == GameScreen.Level && place != _shownPlace && _leaves < 4 ? _leaves + 1 : 0;
        var waits = Loading || _leaves > 0;

        if (!waits)
        {
            _shownPlace = place;
        }

        if (waits)
        {
            _dark = Math.Min(1, _dark + (time / CurtainFalls));
        }
        else
        {
            _dark = Math.Max(0, (_loaded ? _dark : 1) - (time / CurtainRises));
        }

        _loaded = !Loading;
        HoldsPicture = waits && _renderer.Texture != null && _renderer.Texture.GetWidth() == width;
        _curtain.Visible = _dark > 0;
        _curtain.Color = new Color(0, 0, 0, _dark);
        _curtain.Position = _origin;
        _curtain.Size = new Vector2(width, 240);
        _menu.SelfModulate = new Color(1, 1, 1, _menu.IsOpen ? 1 : 1 - _dark);
    }

    /// <summary>One frame of the game, with this many of them in the time of one. With 0 it makes no sound.</summary>
    private void RunFrame(double speed)
    {
        ApplyButtons();

        try
        {
            _console.GoUntilFrame();
        }
        catch (Exception e)
        {
            GD.PushError("The game crashed: " + e);
            StartConsole(_rom);
            _menu.ShowMessage("GAME CRASHED - RESTARTED");
            return;
        }

        UpdateScreen();
        SetChannelVolumes();
        RunIntro();

        if (ShowsLevel)
        {
            _field.Tick();
            _run.Count();
        }

        if (speed > 0)
        {
            _race.Pass(NesFrameTime);
        }

        if (_settings["difficulty/inf_lives"] == 1 && !_games[_turn].Comfort.Fair && _screen == GameScreen.Level)
        {
            _console.CpuMemory.Write(ExtraLives, 100); // shown as 99
        }

        _extras.Tick(_screen == GameScreen.Level, ShowsLevel);
        var samples = _console.Apu.TakeSamples();
        _extras.Score.Mix(samples, _settings["audio/sfx"] / 10f);
        _sound.Tick(ShowsLevel);

        if (speed > 0)
        {
            _sound.Mix(samples, MusicVolume, _settings["audio/sfx"] / 10f, _extras.Music.Rate);
            PushAudio(samples, speed);
        }

        ChangeTurn();
    }

    private void UpdateScreen()
    {
        var ram = _console.CpuMemory;
        var kind = ram.Read(ScreenKind);

        if (ram.Read(Milestone) == 0)
        {
            _screen = kind == ScreenMenu ? GameScreen.Title : GameScreen.Other;
        }
        else if (ScreenHas(TextRetry))
        {
            _screen = GameScreen.GameOver; // still counts as part of the level
        }
        else if (kind >= ScreenArea && ScreenHas(TextWarp))
        {
            _screen = GameScreen.Other; // the area is still in memory, but only the text is shown
        }
        else if (kind >= ScreenArea)
        {
            _screen = GameScreen.Level;
        }
        else
        {
            _screen = kind == ScreenMenu && ScreenHas(TextPlease) ? GameScreen.CharacterSelect : GameScreen.Other;
        }

        if (_screen == GameScreen.CharacterSelect)
        {
            _playing = true;
        }
        else if (_screen == GameScreen.Title && _playing)
        {
            _playing = false;
            _online.BackInLobby();

            if (_mode != PlayMode.Alone)
            {
                EndTogether();
            }
        }

        if (_screen == GameScreen.Title)
        {
            _run.Cancel();
        }

        if (_screen != GameScreen.Title)
        {
            _titleFrames = 0;
        }
        else if (++_titleFrames == 30)
        {
            // Keep a picture of the title for the menu's frame and logo.
            _titleFrame = (byte[])_console.Ppu.BitmapData.Clone();
        }
    }

    private bool ScreenHas(byte[] text)
    {
        var memory = _console.PpuMemory;

        for (var i = 0; i <= 0x3C0 - text.Length; i++)
        {
            var j = 0;

            while (j < text.Length && memory.Read((ushort)(0x2000 + i + j)) == text[j])
            {
                j++;
            }

            if (j == text.Length)
            {
                return true;
            }
        }

        return false;
    }

    private Image TitleImage()
    {
        var image = Image.CreateEmpty(256, 240, false, Image.Format.Rgba8);
        var data = _titleFrame ?? _console.Ppu.BitmapData;

        for (var i = 0; i < data.Length; i++)
        {
            image.SetPixel(i % 256, i / 256, _renderer.GetColor(data[i] & 0x3F));
        }

        return image;
    }

    public override void _Draw()
    {
        if (_renderer?.Texture == null)
        {
            return;
        }

        UpdateScreenLook();
        var shift = _menu.AtTitle && !TitleStays ? _menu.PageShift : 0;
        DrawTextureRect(_renderer.Texture, new Rect2(_origin + new Vector2(shift, 0), Parts?.Size ?? _renderer.Texture.GetSize()), false);

        if (shift != 0)
        {
            // The title screen moves aside for the big buttons. Its edge fills the rest.
            var size = _renderer.Texture.GetSize();
            var edge = new Rect2(shift < 0 ? size.X - 1 : 0, 0, 1, size.Y);
            DrawTextureRectRegion(_renderer.Texture, new Rect2(_origin + new Vector2(shift < 0 ? size.X + shift : 0, 0), new Vector2(Math.Abs(shift), size.Y)), edge);
        }
    }

    /// <summary>Where something in the level is seen, from the corner of the picture. A flipped level turns it around.</summary>
    public Vector2 SeenAt(Vector2 place)
    {
        var modifiers = _extras.Modifiers;
        return new Vector2(modifiers.Mirrored ? _menu.ViewSize.X - place.X : place.X, modifiers.UpsideDown ? 240 - place.Y : place.Y);
    }

    // Smooth keeps every pixel sharp and only softens the edges between them,
    // so that pixels of uneven size do not show. Plain smoothing blurs it all.
    private const string ScreenShader = """
        shader_type canvas_item;
        uniform float lines = 0.0;

        void fragment() {
            vec2 pixel = UV / TEXTURE_PIXEL_SIZE;
            vec2 size = max(fwidth(pixel), vec2(0.0001));
            vec2 seam = floor(pixel + 0.5);
            vec2 at = seam + clamp((pixel - seam) / size, -0.5, 0.5);
            COLOR = texture(TEXTURE, at * TEXTURE_PIXEL_SIZE);
            COLOR.rgb *= 1.0 - lines * (0.5 + 0.5 * cos(pixel.y * 6.2831853));
        }
        """;

    private ShaderMaterial _screenLook;

    private void UpdateScreenLook()
    {
        var smooth = _settings["video/visuals"] == 1;
        var lines = _settings["visuals/scanlines"];
        TextureFilter = smooth ? TextureFilterEnum.Linear : TextureFilterEnum.Nearest;

        if (!smooth && lines == 0)
        {
            Material = null;
            return;
        }

        _screenLook ??= new ShaderMaterial { Shader = new Shader { Code = ScreenShader } };
        _screenLook.SetShaderParameter("lines", lines * 0.25f);
        Material = _screenLook;
    }

    // --- Input ---------------------------------------------------------------

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_console == null)
        {
            return;
        }

        if (@event is InputEventMouse finger && _touch.Takes(finger))
        {
            return;
        }

        if (@event is InputEventMouse moved)
        {
            _mousePlace = ((InputEventMouse)MakeInputLocal(moved)).Position;
            _mouseIdle = 0;
        }

        if (ShowsChatButton && @event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }
            && new Rect2(ChatButton, ChatButtonSize).Grow(2).HasPoint(((InputEventMouse)MakeInputLocal(@event)).Position))
        {
            _menu.OpenChat(true);
            BlockHeldButtons();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false } key && HandleShortcut(key))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightStick } stick && _menu.CanChat
            && !Array.Exists(GameSettings.Actions, a => _settings.Matches(a.Action, stick)))
        {
            _menu.OpenChat(true);
            BlockHeldButtons();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (UseBattle(@event))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (JoinInLevel(@event))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (Editing && !_menu.IsOpen)
        {
            _editor.HandleInput(MakeInputLocal(@event));
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_story)
        {
            if (EndsStory(@event))
            {
                EndStory();
                GetViewport().SetInputAsHandled();
            }

            return;
        }

        if (_menu.IsOpen)
        {
            _menu.HandleInput(_menu.MakeInputLocal(@event));
            BlockHeldButtons();
            GetViewport().SetInputAsHandled();
            return;
        }

        switch (@event)
        {
            case InputEventMouse swipe when SwipeCharacters(swipe):
                break;

            case InputEventMouseButton mouse:
                HandleMouse(mouse);
                break;

            case InputEventKey { Pressed: true, Echo: false }:
            case InputEventJoypadButton { Pressed: true }:
                _mouseActive = false;
                _characterTarget = -1;

                if (_settings.Matches("pause", @event)
                    || (_screen == GameScreen.Title && _settings.Matches("ui_accept", @event)))
                {
                    TryOpenMenu();
                }

                break;

            case InputEventJoypadMotion motion when Math.Abs(motion.AxisValue) > 0.5f:
                _mouseActive = false;
                break;
        }
    }

    public override void _Notification(int what)
    {
        if (_console == null)
        {
            return;
        }

        if (what == NotificationApplicationFocusOut)
        {
            AudioServer.SetBusMute(0, _settings["audio/when_not_focused"] == 0);

            // Others online go on, so there it would only leave this player standing.
            if ((_settings["gameplay/pause_unfocused"] == 1 || Touch.Phone) && !_menu.IsOpen && _screen == GameScreen.Level && !_online.Connected)
            {
                TryOpenMenu();
            }
        }
        else if (what == NotificationApplicationFocusIn)
        {
            AudioServer.SetBusMute(0, false);
        }
        else if (what == NotificationWMGoBackRequest)
        {
            if (_touch.Editing)
            {
                _touch.StopEditing();
            }
            else if (_settings["touch/back_button"] == 0)
            {
                return;
            }
            else if (_menu.IsOpen)
            {
                _menu.GoBack();
            }
            else
            {
                TryOpenMenu();
            }
        }
    }

    /// <summary>Where the game has no menu of ours, the pause button is Start.</summary>
    private void PauseByTouch()
    {
        if (_screen is GameScreen.Title or GameScreen.Level or GameScreen.CharacterSelect)
        {
            TryOpenMenu();
        }
        else
        {
            _mouseTapStart = 4;
        }
    }

    private bool HandleShortcut(InputEventKey key)
    {
        // The same shortcuts as Super Mario Bros. Definitive Edition.
        switch (key.Keycode)
        {
            case Key.F2:
                SaveScreenshot();
                return true;

            case Key.F4 when !key.AltPressed:
                _settings["video/show_fps"] ^= 1;
                _settings.Save();
                return true;

            case Key.T when _menu.CanChat && !Array.Exists(GameSettings.Actions, a => _settings.Matches(a.Action, key)):
                _menu.OpenChat(false);
                BlockHeldButtons();
                return true;

            case Key.F11:
            case Key.Enter when key.AltPressed:
                _settings.ToggleFullscreen();
                BlockHeldButtons();
                return true;

            default:
                return false;
        }
    }

    private void TryOpenMenu()
    {
        if (_startFrames > 0)
        {
            return;
        }

        if (_screen == GameScreen.Title)
        {
            _menu.OpenTitle(TitleImage(), _online.InRoom ? MenuOverlay.Page.Online : MenuOverlay.Page.Title);
            BlockHeldButtons();
        }
        else if (_screen is GameScreen.Level or GameScreen.CharacterSelect)
        {
            _menu.OpenPause(_screen == GameScreen.Level);
            BlockHeldButtons();
        }
    }

    private readonly HashSet<string> _blocked = new();

    /// <summary>
    /// Ignores buttons that are down now until they are let go, so the press
    /// that closes a menu does not also make the player jump.
    /// </summary>
    private void BlockHeldButtons()
    {
        foreach (var (action, _) in GameSettings.Actions)
        {
            if (_settings.IsPressed(action))
            {
                _blocked.Add(action);
            }
        }

        Array.Fill(_blockedPads, (byte)0xFF);
        StopMouse();
        Array.Clear(_pressed);
        Array.Clear(_taps);
    }

    private bool Held(string action)
    {
        if (!_settings.IsPressed(action))
        {
            _blocked.Remove(action);
            return false;
        }

        return !_blocked.Contains(action);
    }

    private void SaveScreenshot()
    {
        var folder = DataFolder.Full("screenshots");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") + ".png");
        _menu.ShowMessage(GetViewport().GetTexture().GetImage().SavePng(file) == Error.Ok ? "SCREENSHOT SAVED" : "SCREENSHOT FAILED");
    }

    private void ReadInput()
    {
        Array.Clear(_buttons);
        ReadPlayers();

        if (_menu.IsOpen || (_mode != PlayMode.Alone && _screen is GameScreen.Level or GameScreen.CharacterSelect))
        {
            return;
        }

        var gameOver = _screen == GameScreen.GameOver;
        var up = Held("move_up");
        var down = Held("move_down");
        var jump = Held("jump");

        Set(Controller.Button.A, jump);
        Set(Controller.Button.B, Held("run") | Held("action"));
        Set(Controller.Button.Up, up);
        Set(Controller.Button.Down, down);
        Set(Controller.Button.Left, Held("move_left"));
        Set(Controller.Button.Right, Held("move_right"));

        // Pause opens our menu wherever there is one; elsewhere it is Start.
        var ownMenu = _screen is GameScreen.Title or GameScreen.Level or GameScreen.CharacterSelect;
        var accept = Held("ui_accept") || Input.IsKeyPressed(Key.Enter) && !Input.IsKeyPressed(Key.Alt);
        Set(Controller.Button.Start, !ownMenu && (Held("pause") || (gameOver && (jump || accept))));

        // The game over screen only listens to Select, so let Up and Down work too.
        Set(Controller.Button.Select, Input.IsKeyPressed(Key.Backspace) || (gameOver && (up || down)));

        _moveTaps[0] |= _settings.ReadMoves();
        _extras.Moveset.Buttons[0] = _moveTaps[0];
        AimPortals();

        if (MousePlays && _screen == GameScreen.Level)
        {
            var mouse = ReadMouse(0, _party.OnScreen(0).X, _console.CpuMemory.Read(PlayerScreenY));

            foreach (var (button, bit) in ButtonBits)
            {
                Set(button, (mouse & bit) != 0);
            }
        }
    }

    private static readonly (Controller.Button Button, int Bit)[] ButtonBits =
    {
        (Controller.Button.A, 0x80), (Controller.Button.B, 0x40), (Controller.Button.Up, 8),
        (Controller.Button.Down, 4), (Controller.Button.Left, 2), (Controller.Button.Right, 1),
    };

    /// <summary>Playing together: what each player holds on their own device.</summary>
    private void ReadPlayers()
    {
        if (_mode == PlayMode.Alone)
        {
            return;
        }

        var shared = Array.IndexOf(_devices, GameSettings.SecondKeyboard) >= 0;
        var mouse = Array.IndexOf(_devices, GameSettings.Keyboard);

        for (var i = 0; i < _devices.Length; i++)
        {
            var held = _menu.IsOpen ? (byte)0 : _settings.ReadDevice(_devices[i], shared);
            _blockedPads[i] &= held;
            held = (byte)(held & ~_blockedPads[i]);

            // The mouse belongs to whoever has the keyboard.
            var hasMouse = _mode == PlayMode.Turns ? i == _turn && _devices[i] == GameSettings.Keyboard : i == mouse;

            if (hasMouse && !_menu.IsOpen && MousePlays && _screen == GameScreen.Level)
            {
                var (x, y) = _party.OnScreen(i);
                held = GameSettings.CleanDirections(held | ReadMouse(i, x, y));
            }

            _moveTaps[i] |= _menu.IsOpen ? 0 : _settings.ReadMoves(_devices[i], shared);

            // Taking turns, everybody plays a game of their own.
            if (_mode != PlayMode.Turns || i == _turn)
            {
                _extras.Moveset.Buttons[_mode == PlayMode.Turns ? 0 : i] = _moveTaps[i];
            }

            _taps[i] |= held; // remember taps shorter than a frame
            _party.Pads[i] = GameSettings.CleanDirections(_taps[i]);
        }
    }

    private void Set(Controller.Button button, bool down)
    {
        _buttons[(int)button] |= down;
        _pressed[(int)button] |= down; // remember taps shorter than a frame
    }

    private void ApplyButtons()
    {
        var together = PlayersHold();
        var pressed = _mode == PlayMode.Alone || _screen is not (GameScreen.Level or GameScreen.CharacterSelect);

        bool Down(Controller.Button button)
        {
            return _buttons[(int)button] || (pressed && _pressed[(int)button])
                || Array.Exists(ButtonBits, b => b.Button == button && (together & b.Bit) != 0);
        }

        var a = Down(Controller.Button.A);
        var start = Down(Controller.Button.Start);
        var select = Down(Controller.Button.Select);
        var left = Down(Controller.Button.Left);
        var right = Down(Controller.Button.Right);
        var up = Down(Controller.Button.Up);
        var down = Down(Controller.Button.Down);

        if (_startFrames > 0)
        {
            // Play Game: hold Start until the title screen is left.
            _startFrames = _screen == GameScreen.Title ? _startFrames - 1 : 0;
            start |= _startFrames % 8 >= 4;
        }

        if (_swipes != 0)
        {
            // One press for each step, with a pause between them
            var step = _swipeTimer++ % 8 < 4;
            left |= step && _swipes < 0;
            right |= step && _swipes > 0;
            _swipes -= _swipeTimer % 8 == 0 ? Math.Sign(_swipes) : 0;
        }

        if (_mouseTapA > 0) { _mouseTapA--; a = true; }
        if (_mouseTapStart > 0) { _mouseTapStart--; start = true; }
        if (_mouseTapSelect > 0) { _mouseTapSelect--; select = true; }

        if (_characterTarget >= 0)
        {
            StepToCharacter(ref a, ref left, ref right);
        }

        // A real NES pad cannot press opposite directions, and SMB2 glitches if it does.
        var controller = _console.Controller;
        controller.setButtonState(Controller.Button.A, a);
        controller.setButtonState(Controller.Button.B, Down(Controller.Button.B));
        controller.setButtonState(Controller.Button.Start, start);
        controller.setButtonState(Controller.Button.Select, select);
        controller.setButtonState(Controller.Button.Up, up && !down);
        controller.setButtonState(Controller.Button.Down, down && !up);
        controller.setButtonState(Controller.Button.Left, left && !right);
        controller.setButtonState(Controller.Button.Right, right && !left);
    }

    /// <summary>What goes to the game's own controller when playing together.</summary>
    private int PlayersHold()
    {
        if (_mode == PlayMode.Alone)
        {
            return 0;
        }

        if (_screen is GameScreen.Level or GameScreen.CharacterSelect || _mode == PlayMode.Turns)
        {
            return _party.Pads[InCharge];
        }

        var all = 0;

        for (var i = 0; i < _devices.Length; i++)
        {
            all |= _party.Pads[i];
        }

        return GameSettings.CleanDirections(all);
    }

    /// <summary>Walks the arrow to the clicked character, then picks it.</summary>
    private void StepToCharacter(ref bool a, ref bool left, ref bool right)
    {
        if (_screen != GameScreen.CharacterSelect || _characterTimer > 80)
        {
            _characterTarget = -1;
            return;
        }

        if (_characterTimer++ % 8 >= 4)
        {
            return; // let go between presses
        }

        var from = Array.IndexOf(CharacterOrder, _console.CpuMemory.Read(CurrentCharacter) & 3);
        var to = Array.IndexOf(CharacterOrder, _characterTarget);

        if (_characterTimer % 8 != 1)
        {
            // Keep holding what this press started with.
            a = _console.Controller.IsPressed(Controller.Button.A);
            left = _console.Controller.IsPressed(Controller.Button.Left);
            right = _console.Controller.IsPressed(Controller.Button.Right);
            return;
        }

        left = to < from;
        right = to > from;
        a = to == from;
    }

    // --- Sound ---------------------------------------------------------------

    private void SetupAudio()
    {
        if (DisplayServer.GetName() == "headless")
        {
            return;
        }

        _audioPlayer = new AudioStreamPlayer
        {
            Stream = new AudioStreamGenerator { MixRate = Apu.SampleRate, BufferLength = 0.25f },
        };

        AddChild(_audioPlayer);
        _audioPlayer.Play();
        _playback = _audioPlayer.GetStreamPlayback() as AudioStreamGeneratorPlayback;

        if (_playback == null)
        {
            GD.PushWarning("Could not open the audio output.");
            return;
        }

        _audioCapacity = _playback.GetFramesAvailable();
    }

    /// <summary>
    /// SMB2 plays music and sound effects on the same channels. An effect takes
    /// a channel over while it sounds, so each channel follows whichever volume
    /// belongs to what it is playing.
    /// </summary>
    private float MusicVolume => _menu.IsOpen && _screen == GameScreen.Title && _settings["audio/menu_bgm"] == 0 ? 0 : _settings["audio/music"] / 10f;

    private void SetChannelVolumes()
    {
        var ram = _console.CpuMemory;
        var music = _sound.HasMusic ? 0 : MusicVolume;
        var effects = _sound.HasEffects ? 0 : _settings["audio/sfx"] / 10f;

        var volume = _console.Apu.ChannelVolume;
        var drums = (ram.Read(MusicPlaying) & MusicWithSamples) != 0;
        void Pitch(int channel, bool effect) => _console.Apu.SetPitch(channel, effect ? 1 : _extras.Music.Rate);
        Pitch(0, ram.Read(SoundEffect2) != 0);
        Pitch(1, ram.Read(SoundEffect1) != 0);
        Pitch(2, false);

        volume[0] = ram.Read(SoundEffect2) != 0 ? effects : music;
        volume[1] = ram.Read(SoundEffect1) != 0 ? effects : music;
        volume[2] = music;
        volume[3] = ram.Read(SoundEffect3) != 0 ? effects : music;
        volume[4] = ram.Read(Sample) != 0 && !drums ? effects : music;
    }

    private double _pausedTime;

    /// <summary>The game stands still while the menu is open, but for its sound program.</summary>
    private void PlayWhilePaused(double delta)
    {
        var how = _settings["audio/pause_bgm"];

        if (how == 0 || !_extras.Code.Has("SoundFrame"))
        {
            return;
        }

        for (_pausedTime = _dev.Turbo ? NesFrameTime : Math.Min(_pausedTime + delta, NesFrameTime * 4); _pausedTime >= NesFrameTime; _pausedTime -= NesFrameTime)
        {
            var samples = PlaySoundFrame(false);

            if (how == 1)
            {
                _sound.Muffle(samples);
            }

            PushAudio(samples, 1);
        }
    }

    /// <summary>Only the sound of a frame, while the game itself stands still.</summary>
    private float[] PlaySoundFrame(bool inLevel)
    {
        const int cycles = 29781; // of the CPU in a frame
        _console.Cpu.FinishInterrupt();
        _console.Cpu.CallAside(_extras.Code.Address("SoundFrame"));
        SetChannelVolumes();

        for (var i = 0; i < cycles; i += 4)
        {
            _console.Apu.Step(4);
        }

        var samples = _console.Apu.TakeSamples();
        _sound.Tick(inLevel);
        _sound.Mix(samples, MusicVolume, _settings["audio/sfx"] / 10f, _extras.Music.Rate);
        return samples;
    }

    /// <summary>
    /// When the device was busy for a moment, less sound is waiting to be
    /// played. The music then goes on a bit ahead of the game, so that it
    /// never stops.
    /// </summary>
    private void KeepSoundGoing()
    {
        if (_playback == null || _dev.Turbo || !_extras.Code.Has("SoundFrame"))
        {
            return;
        }

        for (var i = 0; i < 4 && SoundWaiting < _cushion * 0.6; i++)
        {
            PushAudio(PlaySoundFrame(ShowsLevel), 1);
            SoundAhead++;
        }
    }

    // Seconds of sound that wait to be played. Phones and browsers stutter more easily than computers.
    private const double MostCushion = 0.14;
    private double _cushion = OS.HasFeature("mobile") || OS.HasFeature("web") ? 0.08 : 0.05;
    private ulong _soundSettles = 5000; // milliseconds
    private int _gapsBefore;
    private double _soundAt;

    private readonly List<Vector2> _pushed = new();

    private void PushAudio(float[] samples, double speed)
    {
        _dev.Record(samples);

        if (_playback == null)
        {
            return;
        }

        var free = _playback.GetFramesAvailable();

        var gaps = _playback.GetSkips();

        // Starting up always leaves some gaps. Later ones mean that it was not enough.
        if (gaps > _gapsBefore && Time.GetTicksMsec() > _soundSettles)
        {
            _cushion = Math.Min(MostCushion, _cushion + 0.03);
            _soundSettles = Time.GetTicksMsec() + 500;
        }

        _gapsBefore = gaps;

        var target = (int)(Apu.SampleRate * _cushion);

        if (free >= _audioCapacity)
        {
            // Starting, or it ran dry: build up a cushion first.
            for (var i = 0; i < target; i++)
            {
                _pushed.Add(new Vector2(_lastSample, _lastSample));
            }

            free -= target;
        }

        // Fast forward squeezes several samples into one.
        for (; _soundAt < samples.Length && free > 0; _soundAt += speed, free--)
        {
            var sum = 0f;
            var side = 0f;
            var first = (int)_soundAt;
            var last = Math.Clamp((int)(_soundAt + speed), first + 1, samples.Length);

            for (var j = first; j < last; j++)
            {
                sum += samples[j];
                side += _sound.Side[j];
            }

            _lastSample = sum / (last - first);
            side /= last - first;
            _pushed.Add(new Vector2(_lastSample + side, _lastSample - side));
        }

        if (_pushed.Count > 0)
        {
            _playback.PushBuffer(CollectionsMarshal.AsSpan(_pushed));
            _pushed.Clear();
        }

        SoundLost += Math.Max(0, samples.Length - _soundAt);
        _soundAt = Math.Max(0, _soundAt - samples.Length);

        // Nudge the playback speed (inaudibly) so the cushion keeps its size.
        var fill = (float)(_audioCapacity - free - target) / target;
        _audioPlayer.PitchScale = 1f + (Math.Clamp(fill, -1f, 1f) * 0.005f);
    }

    // --- Used by the developer tools -----------------------------------------

    public void StartRunNow(RunPlan plan) => StartRun(plan);
    public void PlayTogetherNow(PlayMode mode, string[] devices) => PlayTogether(mode, devices, null);
    public Nescafe.Console Console => _console;
    public GameScreen CurrentScreen => _screen;
    public MenuOverlay Menu => _menu;
    public Party Party => _party;
    public Extras Extras => _extras;
    public YoshiHunt Hunt => _hunt;
    public int NesLeft => _renderer.NesLeft;

    /// <summary>Where the game's picture begins, if there is something beside it.</summary>
    public float PictureLeft => _origin.X;
    public GameSettings Settings => _settings;
    public int BlackFrames { get; private set; }
    public bool IsLoading => Loading;
    public double SoundWaiting => _playback == null ? 0 : (_audioCapacity - _playback.GetFramesAvailable()) / (double)Apu.SampleRate;
    public double WorkTime { get; private set; }
    public double SoundLost { get; private set; }
    public double Cushion => _cushion;
    public int SoundAhead { get; private set; }
    public int AudioGaps => _playback?.GetSkips() ?? 0;
}
