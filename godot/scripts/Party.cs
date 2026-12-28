using Nescafe;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

public enum PlayMode { Alone, Turns, Coop, Versus }

public enum MarkKind { Name, Bubble }

/// <summary>What is drawn around a player: where, from the corner of the NES screen.</summary>
public readonly record struct Mark(int Player, int X, int Y, MarkKind Kind, string Name = null);

/// <summary>
/// Several players in one level. The game only knows one player, whose state
/// is spread over its work RAM. Each player's share of that is kept here and
/// put in place while the game deals with them: when moving and drawing them,
/// and for each enemy the player it is closest to. The rest of the time it is
/// the leader's, whom the camera follows.
/// </summary>
public sealed class Party
{
    public const int MaxPlayers = 8;

    // SMB2 work RAM that belongs to the player
    private const ushort XHi = 0x14, YHi = 0x1E, XLo = 0x28, YLo = 0x32;
    private const ushort XVelocity = 0x3C, YVelocity = 0x46, State = 0x50;
    private const ushort StateTimer = 0x82, WalkTimer = 0x84, HurtTimer = 0x85;
    private const ushort Character = 0x8F, InAir = 0x99, Ducking = 0x9A, Holding = 0x9C;
    private const ushort Pressed = 0xF5, Held = 0xF7;
    private const ushort Frame = 0xC7;
    private const ushort ScreenX = 0x0428, ScreenYHi = 0x042A, ScreenYLo = 0x042B;
    private const ushort CarriedSlot = 0x042D;
    private const ushort Health = 0x04C2, Size = 0x06F6, Graphics = 0x06F9;
    private const ushort Stats = 0x0546, Palette = 0x0637;
    private const int StatCount = 23;

    // The rest of its work RAM
    private const ushort ObjectXHi = 0x15, ObjectYHi = 0x1F, ObjectXLo = 0x29, ObjectYLo = 0x33;
    private const ushort MovingDirection = 0x6E;
    private const ushort ObjectState = 0x51, ObjectType = 0x90, CarriedTimer = 0xA8;
    private const ushort CurrentObject = 0x12;
    private const ushort CameraYHi = 0xCA, CameraYLo = 0xCB, IsHorizontal = 0xEC;
    private const ushort PpuBufferEnd = 0x0300, PpuBuffer = 0x0301;
    private const ushort PlayerLock = 0x041B;
    private const ushort ScrollDirection = 0x0425;
    private const ushort AreaInitialized = 0x04AE;
    private const ushort SkyColor = 0x04BC, CameraHi = 0x04BE, CameraLo = 0x04C0;
    private const ushort HeartCount = 0x04C3, InRocket = 0x04C7;
    private const ushort Star = 0x04E0, GameMode = 0x04EC, Lives = 0x04ED, JarType = 0x04EE, ScrollLock = 0x04FA;
    private const ushort LastPage = 0x053F;
    private const ushort Effect1 = 0x0602, MusicPlaying2 = 0x0606;
    private const ushort AreaTransition = 0x0627, InSubspaceOrJar = 0x0628;
    private const ushort SpritePage = 0x0200;
    private const ushort NeedsScroll = 0xD8, ScreenShake = 0x04C5;

    private const int Normal = 0, Climbing = 1, Lifting = 2, LeavingByVine = 3, EnteringJar = 4, BeingEaten = 6, Dying = 7;

    private const int Phanto = 0x17, Rocket = 0x38, Key = 0x3D;
    private const int BossFanfare = 2;
    private const int EnemyHitSound = 0x20, PickSound = 4;

    private const int ReturnTime = 180;   // frames until a lost player is back
    private const int AwayTime = 45;      // frames a player may be out of the picture
    private const int BubbleTime = 180;   // the same in co-op, where a bubble comes for them
    private const int LivesEach = 5;      // to start with, in co-op
    private const double BubbleSpeed = 0.6;
    private const double BubbleBoost = 3; // extra speed by pressing jump
    private const int BoostWait = 30;
    private const int LeadDistance = 80;  // this far ahead, a player takes the camera
    private const int LeaderRoom = 88;    // from the middle of the screen
    private const int CameraSpeed = 6;    // the most the game can scroll in a frame
    private const int ArrivalTime = 90;   // frames before players can stomp each other in a new area
    private const int NoReturn = -1;
    private const byte White = 0x30, ToadBlue = 0x11;

    private static readonly int[] BigGraphics = { 0, 2, 3, 1 }; // by character; small ones are 4 further
    private static readonly byte[] SpareColors = { 0x12, 0x28, 0x24, 0x2C, 0x17, 0x2A, 0x16, 0x30 };

    private static readonly ushort[] Shared = BuildList();
    private static readonly int[] IndexOf = BuildIndex();

    private readonly CpuMemory _ram;
    private readonly Cpu _cpu;
    private readonly Smb2Code _code;
    private readonly WideLevel _wide;

    private readonly byte[][] _state = new byte[MaxPlayers][];
    private readonly byte[] _held = new byte[MaxPlayers];
    private readonly bool[] _out = new bool[MaxPlayers];
    private readonly int[] _return = new int[MaxPlayers];
    private readonly int[] _away = new int[MaxPlayers];

    // Lost players come back in a bubble that somebody has to touch
    private readonly bool[] _bubble = new bool[MaxPlayers];
    private readonly double[] _bubbleX = new double[MaxPlayers];
    private readonly double[] _bubbleY = new double[MaxPlayers];
    private readonly double[] _boost = new double[MaxPlayers];
    private readonly int[] _boostWait = new int[MaxPlayers];

    private readonly bool[] _ready = new bool[MaxPlayers];

    private int _current;          // whose state is in the game's RAM
    private int _leadTime;         // frames until the camera may change again
    private int _arriving;
    private bool _inObjects;       // the game is moving its enemies and items
    private bool _leaving;         // somebody is going out through a door
    private bool _newLevel;
    private byte _star;
    private int _collisionHome = -1;
    private int _collisionDone;

    // The camera of a vertical area while an enemy or item is handled as if it was near it
    private int? _homeCamera;

    /// <summary>Everybody's own view of the level.</summary>
    public SplitScreen Split { get; } = new();

    public PlayMode Mode { get; private set; }
    public int Count { get; private set; }

    /// <summary>What each player holds down now, as the game stores it.</summary>
    public byte[] Pads { get; } = new byte[MaxPlayers];

    public int[] Characters { get; } = { 0, 3, 2, 1, 0, 3, 2, 1 };
    public int[] Wins { get; } = new int[MaxPlayers];

    /// <summary>The player the camera follows.</summary>
    public int Leader { get; private set; }

    /// <summary>Whether characters are being chosen.</summary>
    public bool Choosing { get; private set; }

    /// <summary>Whether a player has decided on the character select screen.</summary>
    public bool Ready(int player) => _ready[player];

    public bool Active => Mode is PlayMode.Coop or PlayMode.Versus;

    /// <summary>Whether what happens is the story's. Races are games of their own.</summary>
    public bool KeepsStory => Mode is PlayMode.Alone or PlayMode.Coop;

    /// <summary>Whether the player moving now runs without holding the button, from Auto Run or the Touch settings.</summary>
    public bool RunsAlone(bool autoRun) => Touch.Player == (Active ? _current : 0) ? Touch.Runs || (autoRun && !Touch.Walks) : autoRun;

    /// <summary>A player reached the end of a level first.</summary>
    public event Action<int> Won;

    public Party(Nescafe.Console console, Smb2Code code, WideLevel wide)
    {
        _ram = console.CpuMemory;
        _cpu = console.Cpu;
        _code = code;
        _wide = wide;

        for (var i = 0; i < MaxPlayers; i++)
        {
            _state[i] = new byte[Shared.Length];
        }

        if (!code.Complete)
        {
            return;
        }

        foreach (var name in new[] { "AfterPlayerWide", "AfterPlayerTall", "AfterPlayerSub" })
        {
            _cpu.SetHook(code.Offset(name), () =>
            {
                ChangePlayers();

                if (Active)
                {
                    MovePlayers();
                }
            });
        }

        Hook("CameraSpeed", LimitCamera);
        _cpu.SetHook(code.Offset("AreaEdges"), () =>
        {
            if (Active || _wide.InSubspace)
            {
                CheckAreaEdges();
            }
        });
        Hook("PitCheck", CheckPit);
        Hook("DrawPlayer", () => { if (_current == Leader) _ram.SpriteBase = PlayerX(Leader) - CameraX; });
        Hook("FrameCommon", DrawPlayers);
        Hook("HideSprites", () => _ram.ExtraSprites.Clear());
        Hook("HealthBar", DrawHealth);
        Hook("ObjectStart", () => { ReturnCamera(); FollowOut(); _inObjects = true; Switch(PlayerFor(_cpu.X)); LendCamera(_cpu.X); });
        Hook("ObjectsDone", () => { ReturnCamera(); FollowOut(); _inObjects = false; Switch(Leader); });
        Hook("CollisionNext", CollideWithNext);
        Hook("KillPlayer", () => _star = _ram.Read(Star));
        Hook("DyingBelow", () => { if (_cpu.A is > 2 and < 0x80) _cpu.A = 2; }); // can be further below than the game expects
        Hook("VerticalScroll", ScrollTall);
        Hook("DeathSound", KeepMusic);
        Hook("LoseLife", LosePlayer);
        Hook("AreaReset", DropItems);
        Hook("LevelCard", ShowCard);
        Hook("StartLevel", StartLevel);
        Hook("EndOfLevel", EndLevel);
        Hook("CharacterMenu", StartChoosing);
        Hook("CharacterLoop", Choose);
        Hook("FirstLives", () => { if (Mode == PlayMode.Coop) _cpu.A = (byte)(LivesEach * Count); });
    }

    /// <summary>Whose state is in the game's RAM.</summary>
    public int Current => _current;

    /// <summary>Called for each player who was drawn. Returns whether their sprites are replaced.</summary>
    public Func<bool> Drawn { get; set; }

    /// <summary>The left and right edge of the picture in the area.</summary>
    public (int Left, int Right) View => _wide.View();

    private void Hook(string name, Action action)
    {
        _cpu.SetHook(_code.Offset(name), () =>
        {
            if (Active)
            {
                action();
            }
        });
    }

    /// <summary>Starts playing together, from the title screen.</summary>
    public void Begin(PlayMode mode, int count)
    {
        Mode = mode;
        Count = count;
        Leader = _current = 0;
        Array.Clear(Wins);
        Array.Clear(_out);
        Array.Clear(_bubble);
        Array.Clear(Pads);
        _wanted = null;
    }

    public void End()
    {
        Mode = PlayMode.Alone;
        _wanted = null;
        Choosing = false;
        StopSplit();
        _ram.SpriteBase = null;
        _ram.ExtraSprites.Clear();
    }

    // --- Coming and going in the middle of a level ----------------------------

    private int[] _wanted; // which player each one was before, or -1 for someone new

    /// <summary>Called when players came or went, with who each of them was before, or -1.</summary>
    public event Action<int[]> Changed;

    /// <summary>Whether players are still about to come or go.</summary>
    public bool Changing => _wanted != null;

    /// <summary>
    /// Adds and removes players as soon as the level lets them: for each one who
    /// is to play, who they are now, or -1. The first always stays.
    /// </summary>
    public void Change(int[] wanted) => _wanted = wanted;

    /// <summary>Whether the level goes on as usual for the player in the game's RAM.</summary>
    private bool Quiet => _ram.Read(State) == Normal && _ram.Read(PlayerLock) == 0 && _ram.Read(GameMode) == 0 && _ram.Read(AreaTransition) == 0
        && _ram.Read(AreaInitialized) != 0 && _ram.Read(InRocket) == 0 && _ram.Read(MusicPlaying2) != BossFanfare;

    private void ChangePlayers()
    {
        if (_wanted == null)
        {
            if (Active && Count == 1)
            {
                LeaveAlone();
            }

            return;
        }

        var before = Active ? Count : 1;
        Switch(Active ? Leader : _current);

        // Somebody who stays has to be there for the new ones to appear next to.
        var host = !Active ? 0 : Array.IndexOf(_wanted, Leader) >= 0 ? Leader : Array.Find(_wanted, i => i >= 0 && Alive(i) && Get(i, State) == Normal);

        if (!Quiet || !Array.Exists(_wanted, i => i == host) || (Active && !Alive(host)))
        {
            return;
        }

        if (!Active)
        {
            Mode = PlayMode.Coop;
            Leader = _current = 0;
            Characters[0] = _ram.Read(Character) & 3;
            Array.Clear(Wins);
            Array.Clear(_out);
            Array.Clear(_bubble);
            _collisionHome = -1;
        }

        for (var i = 0; i < before; i++)
        {
            if (Array.IndexOf(_wanted, i) < 0)
            {
                DropItem(i);
            }
        }

        Lead(host);
        Store(_current);
        var order = (int[])_wanted.Clone();
        _wanted = null;
        Count = order.Length;

        // Everyone keeps what is theirs, and whoever left makes room behind them.
        var from = new int[MaxPlayers];
        var free = 0;

        for (var i = 0; i < MaxPlayers; i++)
        {
            while (i >= Count || order[i] < 0)
            {
                if (Array.IndexOf(order, free) < 0)
                {
                    break;
                }

                free++;
            }

            from[i] = i < Count && order[i] >= 0 ? order[i] : free++;
        }

        Arrange(_state, from);
        Arrange(_held, from);
        Arrange(_out, from);
        Arrange(_return, from);
        Arrange(_bubble, from);
        Arrange(_bubbleX, from);
        Arrange(_bubbleY, from);
        Arrange(_boost, from);
        Arrange(_boostWait, from);
        Arrange(Characters, from);
        Arrange(Wins, from);
        Array.Clear(_away);
        Leader = _current = Array.IndexOf(from, host);
        Changed?.Invoke(Array.ConvertAll(from, i => i < before && Array.IndexOf(order, i) >= 0 ? i : -1));

        for (var i = 0; i < Count; i++)
        {
            if (order[i] < 0)
            {
                Arrive(i);
            }
        }

        Switch(Leader);
        Split.Restart();
        _ram.Write(Effect1, PickSound);
        _cpu.A = 0;
        _cpu.Call(_code.Address("SwitchBank"));
    }

    private static void Arrange<T>(T[] of, int[] from)
    {
        var old = (T[])of.Clone();

        for (var i = 0; i < of.Length; i++)
        {
            of[i] = old[from[i]];
        }
    }

    /// <summary>Somebody new appears next to the leader, with a character nobody has yet if there is one.</summary>
    private void Arrive(int player)
    {
        for (var place = 0; place < 4; place++)
        {
            var character = (4 - place) & 3;

            if (Array.IndexOf(Characters, character, 0, player) < 0)
            {
                Characters[player] = character;
                break;
            }
        }

        Switch(Leader);
        Store(Leader);
        _state[Leader].CopyTo(_state[player], 0);
        _current = player; // the game's RAM is a copy of the leader's now
        _out[player] = _bubble[player] = false;
        _held[player] = Pads[player];
        Wins[player] = 0;
        _ram.Write(Size, 0);
        Become(Characters[player]);
        _ram.Write(Palette + 2, MainColor(player));
        _ram.Write(Health, 0x1F);
        Store(player);
        Join(player, Leader);
        Put(player, HurtTimer, 0x60);
        _arriving = Math.Max(_arriving, 30);
    }

    /// <summary>The last one goes on alone, once the game's own camera is where it would be then.</summary>
    private void LeaveAlone()
    {
        Switch(Leader);
        var middle = Math.Clamp(PlayerX(Leader) - 0x78, 0, Math.Max(0, WideLevel.LevelWidth(_ram) - 256));

        if (_out[Leader] || Split.Active || !Quiet || (Wide && _ram.Read(InSubspaceOrJar) == 0 && _ram.Read(ScrollLock) == 0 && CameraX != middle))
        {
            return;
        }

        PlaceOnScreen();
        End();
    }

    // --- Each player's part of the RAM ---------------------------------------

    private static ushort[] BuildList()
    {
        var list = new List<ushort>
        {
            XHi, YHi, XLo, YLo, XVelocity, YVelocity, State, 0x5A, 0x64, MovingDirection,
            StateTimer, WalkTimer, HurtTimer, Character, InAir, Ducking, 0x9B, Holding, 0x9D, 0x9E,
            Frame, Pressed, Held, 0x0407, 0x0411, ScreenX, ScreenYHi, ScreenYLo, CarriedSlot,
            0x04B2, Health, 0x04C9, 0x04CA, 0x04CB, 0x04D5, 0x04DF, 0x0624, Size, Graphics,
            0x7F00, 0x7F07, 0x7F0E, 0x7F15, // how high things are carried
        };

        for (var i = 0; i < StatCount; i++)
        {
            list.Add((ushort)(Stats + i));
        }

        for (var i = 0; i < 4; i++)
        {
            list.Add((ushort)(Palette + i));
        }

        return list.ToArray();
    }

    private static int[] BuildIndex()
    {
        var index = new int[0x800];

        for (var i = 0; i < Shared.Length; i++)
        {
            if (Shared[i] < index.Length)
            {
                index[Shared[i]] = i;
            }
        }

        return index;
    }

    private void Store(int player)
    {
        for (var i = 0; i < Shared.Length; i++)
        {
            _state[player][i] = _ram.Read(Shared[i]);
        }
    }

    /// <summary>Puts another player in the place of the one the game knows.</summary>
    private void Switch(int player)
    {
        if (player == _current)
        {
            return;
        }

        Store(_current);
        _current = player;

        for (var i = 0; i < Shared.Length; i++)
        {
            _ram.Write(Shared[i], _state[player][i]);
        }
    }

    private byte Get(int player, ushort address)
    {
        return player == _current ? _ram.Read(address) : _state[player][IndexOf[address]];
    }

    private void Put(int player, ushort address, int value)
    {
        if (player == _current)
        {
            _ram.Write(address, (byte)value);
        }
        else
        {
            _state[player][IndexOf[address]] = (byte)value;
        }
    }

    /// <summary>The same, with who each of them is.</summary>
    public IEnumerable<(int Player, int X, int Y)> Standing => Enumerable.Range(0, Count).Where(i => Alive(i) && !_bubble[i]).Select(i => (i, PlayerX(i), PlayerY(i)));

    /// <summary>Where the players who are in the game stand.</summary>
    public IEnumerable<(int X, int Y)> Places
    {
        get
        {
            for (var i = 0; i < Count; i++)
            {
                if (Alive(i) && !_bubble[i])
                {
                    yield return (PlayerX(i), PlayerY(i));
                }
            }
        }
    }

    private int PlayerX(int player) => (short)((Get(player, XHi) << 8) | Get(player, XLo));
    private int PlayerY(int player) => (short)((Get(player, YHi) << 8) | Get(player, YLo));
    private int CameraX => (_ram.Read(CameraHi) << 8) | _ram.Read(CameraLo);
    private int CameraY => (short)((_ram.Read(CameraYHi) << 8) | _ram.Read(CameraYLo));
    private bool Wide => _ram.Read(IsHorizontal) != 0;

    /// <summary>Where a player is, seen from the corner of the NES screen.</summary>
    public (int X, int Y) OnScreen(int player)
    {
        return Active || !Wide || _wide.InSubspace ? (PlayerX(player) - CameraX, PlayerY(player) - CameraY - 1) : (_ram.Read(ScreenX), _ram.Read(ScreenYLo));
    }

    /// <summary>For the developer tools.</summary>
    public string Describe()
    {
        var text = $"lives {_ram.Read(Lives)} leader {Leader + 1}";

        for (var i = 0; i < Count; i++)
        {
            text += $" | {(_out[i] ? $"out {_return[i]}" : $"x {PlayerX(i)} y {PlayerY(i)}")} state {Get(i, State)} health {Get(i, Health):X2} holds {Get(i, Holding)}";
        }

        return text;
    }

    private bool Alive(int player) => !_out[player] && Get(player, State) != Dying;
    private bool Leaving(int player) => Get(player, State) is >= LeavingByVine and <= BeingEaten;

    private bool OthersAlive(int player)
    {
        for (var i = 0; i < Count; i++)
        {
            if (i != player && Alive(i))
            {
                return true;
            }
        }

        return false;
    }

    // --- Moving --------------------------------------------------------------

    /// <summary>The game has moved the leader; the others follow.</summary>
    private void MovePlayers()
    {
        Switch(Leader);

        if (_ram.Read(GameMode) != 0 || _ram.Read(AreaTransition) != 0)
        {
            return;
        }

        if (_ram.Read(AreaInitialized) == 0)
        {
            Gather();
        }

        var free = _ram.Read(PlayerLock) == 0 && _ram.Read(MusicPlaying2) != BossFanfare && !Leaving(Leader);

        for (var i = 0; i < Count; i++)
        {
            var before = _held[i];
            _held[i] = Pads[i];

            if (_bubble[i])
            {
                if (free)
                {
                    MoveBubble(i, (Pads[i] & ~before & 0x80) != 0);
                }

                continue;
            }

            if (i == Leader || _out[i] || !free)
            {
                continue;
            }

            Switch(i);
            _ram.Write(Held, Pads[i]);
            _ram.Write(Pressed, (byte)(Pads[i] & ~before));

            if (MoveOther())
            {
                // Going somewhere else: the game has to see that happen.
                Lead(i);
                free = false;
            }
        }

        if (free)
        {
            ReturnPlayers();
            Stomp();
            ChooseLeader();
            BringBack();
        }

        Switch(Leader);
        _cpu.A = 0;
        _cpu.Call(_code.Address("SwitchBank"));
    }

    /// <summary>
    /// Moves the player in place, who is not the leader. Returns whether they
    /// are on their way out of the area.
    /// </summary>
    private bool MoveOther()
    {
        _cpu.A = 0;
        _cpu.Call(_code.Address("SwitchBank"));
        _cpu.Call(_code.Address("PlayerStateRoutine"));

        if (_out[_current])
        {
            return false;
        }

        foreach (var timer in new[] { StateTimer, WalkTimer, HurtTimer })
        {
            var time = _ram.Read(timer);

            if (time > 0)
            {
                _ram.Write(timer, (byte)(time - 1));
            }
        }

        DropLostItem();

        if (_ram.Read(GameMode) != 0 || _ram.Read(AreaTransition) != 0 || _ram.Read(PlayerLock) != 0 || Leaving(_current))
        {
            return true;
        }

        PlaceOnScreen();
        var state = _ram.Read(State);
        var y = PlayerY(_current);
        var onScreen = y - CameraY - 1;

        if (state > Climbing)
        {
            return false;
        }

        if (onScreen >= 256 && (Wide || y >= AreaHeight))
        {
            _ram.Write(StateTimer, 0);
            _cpu.Call(_code.Address("KillPlayer"));
            return false;
        }

        // Out of the top of a jar
        if (y < -16 && _ram.Read(JarType) != 0)
        {
            return true;
        }

        // Up or down a vine to another area
        return state == Climbing && _ram.Read(InSubspaceOrJar) != 2 && (y < 0 || (Wide && onScreen >= 0xB8));
    }

    private int AreaHeight => (_ram.Read(LastPage) + 1) * 240;

    private void PlaceOnScreen()
    {
        var y = PlayerY(_current) - CameraY - 1;
        _ram.Write(ScreenX, (byte)(PlayerX(_current) - CameraX));
        _ram.Write(ScreenYLo, (byte)y);
        _ram.Write(ScreenYHi, (byte)(y >> 8));
    }

    /// <summary>What a player held can be gone, by an explosion for example.</summary>
    private void DropLostItem()
    {
        if (_ram.Read(Holding) != 0 && _ram.Read(State) != Lifting)
        {
            var slot = _ram.Read(CarriedSlot);

            if (slot > 8 || _ram.Read((ushort)(ObjectState + slot)) == 0 || _ram.Read((ushort)(CarriedTimer + slot)) == 0)
            {
                _ram.Write(Holding, 0);
            }
        }
    }

    /// <summary>Some doors are objects. Whoever went into one takes the camera along.</summary>
    private void FollowOut()
    {
        var leaving = _ram.Read(PlayerLock) != 0 || _ram.Read(AreaTransition) != 0 || _ram.Read(GameMode) != 0;

        if (leaving && !_leaving)
        {
            Lead(_current);
        }

        _leaving = leaving;
    }

    /// <summary>In a new area everybody starts where the leader is.</summary>
    private void Gather()
    {
        _arriving = ArrivalTime;
        Split.Restart();

        for (var i = 0; i < Count; i++)
        {
            if (_bubble[i])
            {
                StartBubble(i, PlayerX(Leader), CameraY + 40);
            }
            else if (i != Leader && !_out[i])
            {
                JoinLeader(i);
                Put(i, State, Get(Leader, State));
                Put(i, StateTimer, Get(Leader, StateTimer));
                Put(i, YVelocity, Get(Leader, YVelocity));
                Put(i, HurtTimer, 0);
            }
        }
    }

    private void JoinLeader(int player) => Join(player, Leader);

    /// <summary>Puts a player where another one is.</summary>
    private void Join(int player, int other)
    {
        foreach (var address in new ushort[] { XHi, YHi, XLo, YLo, 0x0407, 0x0411, InAir, 0x9D, Frame, ScreenX, ScreenYHi, ScreenYLo, MovingDirection })
        {
            Put(player, address, Get(other, address));
        }

        foreach (var address in new ushort[] { XVelocity, YVelocity, StateTimer, Ducking, Holding, 0x9E, 0x04B2, 0x04C9, 0x04CA, 0x04CB, 0x04D5, 0x04DF })
        {
            Put(player, address, 0);
        }

        Put(player, State, Get(other, State) == Climbing ? Climbing : Normal);
        _away[player] = 0;
    }

    private void ReturnPlayers()
    {
        for (var i = 0; i < Count; i++)
        {
            if (!_out[i] || _bubble[i])
            {
                continue;
            }

            // An extra life found later lets them come back after all.
            if (_return[i] == NoReturn && _ram.Read(Lives) > 1)
            {
                _ram.Write(Lives, (byte)(_ram.Read(Lives) - 1));
                _return[i] = ReturnTime;
            }

            if (_return[i] > 1)
            {
                _return[i]--;
            }
            else if (_return[i] == 1 && Get(Leader, State) <= Climbing)
            {
                JoinLeader(i);
                Put(i, Health, 0x0F);
                Put(i, Size, 1);
                Put(i, Graphics, BigGraphics[Characters[i]] + 4);

                if (Mode == PlayMode.Coop)
                {
                    var (left, right) = _wide.View();
                    StartBubble(i, Split.Free ? PlayerX(Leader) - 48 : (left + right) / 2, (Split.Active ? PlayerY(Leader) - 80 : CameraY) + 32);
                }
                else
                {
                    _out[i] = false;
                    Put(i, HurtTimer, 0x7F);
                }
            }
        }
    }

    // --- Bubbles -------------------------------------------------------------

    private void StartBubble(int player, int x, int y)
    {
        Join(player, Leader);
        _out[player] = _bubble[player] = true;
        _boost[player] = 0;
        _boostWait[player] = 0;
        Put(player, State, Normal);
        Put(player, HurtTimer, 0);
        Put(player, InAir, 1);
        Put(player, Frame, 2);
        PlaceBubble(player, x, y);
    }

    /// <summary>A bubble always stays in the picture.</summary>
    private void PlaceBubble(int player, double x, double y)
    {
        // With a view of its own it only has to stay in the area.
        var (left, right) = Split.Free ? (Bounds.Position.X, Bounds.End.X) : _wide.View();
        var (top, bottom) = Split.Active ? (Bounds.Position.Y, Bounds.End.Y) : (CameraY, CameraY + 240);
        _bubbleX[player] = Math.Clamp(x, left + 12, right - 28);
        _bubbleY[player] = Math.Clamp(y, top + 12, bottom - 44);
        SetPlace(player, (int)_bubbleX[player], (int)_bubbleY[player]);
    }

    private void SetPlace(int player, int x, int y)
    {
        Put(player, XHi, x >> 8);
        Put(player, XLo, x);
        Put(player, YHi, y >> 8);
        Put(player, YLo, y);
    }

    /// <summary>Floats to the closest player, faster by jumping. Their touch pops it.</summary>
    private void MoveBubble(int player, bool jump)
    {
        var closest = -1;

        for (var i = 0; i < Count; i++)
        {
            if (Alive(i) && (closest < 0 || Distance(i, PlayerX(player), PlayerY(player)) < Distance(closest, PlayerX(player), PlayerY(player))))
            {
                closest = i;
            }
        }

        if (closest < 0)
        {
            return;
        }

        _boostWait[player] = Math.Max(0, _boostWait[player] - 1);
        _boost[player] *= 0.93;

        if (jump && _boostWait[player] == 0)
        {
            _boost[player] = BubbleBoost;
            _boostWait[player] = BoostWait;
        }

        var x = PlayerX(closest) - _bubbleX[player];
        var y = PlayerY(closest) - _bubbleY[player];
        var distance = Math.Sqrt((x * x) + (y * y));

        if (Math.Abs(x) < 20 && Math.Abs(y) < 26 && Get(closest, State) <= Lifting)
        {
            _out[player] = _bubble[player] = false;
            Join(player, closest);
            Put(player, YVelocity, 0xD0);
            Put(player, InAir, 1);
            Put(player, State, Normal);
            Put(player, HurtTimer, 0x60);
            _arriving = Math.Max(_arriving, 30);
            _ram.Write(Effect1, PickSound);
            return;
        }

        var speed = Math.Min(BubbleSpeed + _boost[player], distance);
        PlaceBubble(player, _bubbleX[player] + (x / distance * speed), _bubbleY[player] + (y / distance * speed));
    }

    /// <summary>Jumping on another player's head.</summary>
    private void Stomp()
    {
        // Everybody arrives in the same place, which should not count.
        if (_arriving > 0)
        {
            _arriving--;
            return;
        }

        for (var a = 0; a < Count; a++)
        {
            for (var b = 0; b < Count; b++)
            {
                if (a == b || _out[a] || _out[b] || Get(a, State) != Normal || Get(b, State) != Normal)
                {
                    continue;
                }

                var low = Get(b, Size) != 0 || Get(b, Ducking) != 0;
                var into = PlayerY(a) + 32 - (PlayerY(b) + (low ? 14 : 5));

                if ((sbyte)Get(a, YVelocity) <= 0 || Get(a, InAir) == 0 || into < 0 || into > 10
                    || Math.Abs(PlayerX(a) - PlayerX(b)) >= 12)
                {
                    continue;
                }

                Put(a, YVelocity, (Get(a, Held) & 0x80) != 0 ? 0xB8 : 0xD0);
                _ram.Write(Effect1, EnemyHitSound);

                if (Mode == PlayMode.Versus)
                {
                    // Pressed down and stunned, as when something lands on you.
                    Put(b, Ducking, 1);
                    Put(b, Frame, 4);
                    Put(b, StateTimer, 0x30);
                    Put(b, XVelocity, 0);
                }
            }
        }
    }

    // --- The camera ----------------------------------------------------------

    private void ChooseLeader()
    {
        _leadTime = Math.Max(0, _leadTime - 1);

        if (!Alive(Leader))
        {
            var closest = -1;

            for (var i = 0; i < Count; i++)
            {
                if (Alive(i) && (closest < 0 || Distance(i, PlayerX(Leader), PlayerY(Leader)) < Distance(closest, PlayerX(Leader), PlayerY(Leader))))
                {
                    closest = i;
                }
            }

            for (var i = 0; i < Count && closest < 0 && _out[Leader]; i++)
            {
                closest = _out[i] ? -1 : i; // falling as well, but not gone yet
            }

            if (closest >= 0)
            {
                Lead(closest);
            }

            return;
        }

        if (Split.Free || _leadTime > 0 || Get(Leader, State) > Lifting)
        {
            return;
        }

        for (var i = 0; i < Count; i++)
        {
            if (i != Leader && Alive(i) && Get(i, State) <= Lifting && (Wide ? GoesAhead(i) : ClimbsAhead(i)))
            {
                Lead(i);
                return;
            }
        }
    }

    /// <summary>Well away from the leader and going further, while the leader is not going the other way.</summary>
    private bool GoesAhead(int player)
    {
        var distance = PlayerX(player) - PlayerX(Leader);
        var side = Math.Sign(distance);

        return _ram.Read(ScrollLock) == 0 && Math.Abs(distance) >= LeadDistance
            && (sbyte)Get(player, XVelocity) * side >= 8 && (sbyte)Get(Leader, XVelocity) * side > -8;
    }

    /// <summary>
    /// At the top or bottom of the picture, but not out of it: two players far
    /// apart would otherwise keep taking the camera from each other.
    /// </summary>
    private bool ClimbsAhead(int player)
    {
        var y = PlayerY(player) - CameraY;
        return y is > -16 and < 240 && AtScreenEdge(player) && !AtScreenEdge(Leader);
    }

    // Where the game scrolls a vertical area for its player
    private bool AtScreenEdge(int player)
    {
        var y = PlayerY(player) - CameraY;
        return y >= 0xB0 || (y < 0x21 && Get(player, InAir) == 0);
    }

    /// <summary>
    /// A vertical area scrolls once for each time its player gets to an edge.
    /// Another player who leads now can be further away than that.
    /// </summary>
    private void FindLeader()
    {
        if (_ram.Read(ScreenYHi) != 0)
        {
            _ram.Write(ScrollDirection, 0);
        }
    }

    private void Lead(int player)
    {
        if (player == Leader)
        {
            return;
        }

        Leader = player;
        Switch(player);
        FindFarLeader();
        _leadTime = Wide ? 30 : 90;

        // The leader is drawn with the game's own palette.
        var end = _ram.Read(PpuBufferEnd);
        var colors = new byte[] { 0x3F, 0x10, 4, _ram.Read(SkyColor), Get(player, Palette + 1), Get(player, Palette + 2), Get(player, Palette + 3), 0 };

        for (var i = 0; i < colors.Length; i++)
        {
            _ram.Write((ushort)(PpuBuffer + end + i), colors[i]);
        }

        _ram.Write(PpuBufferEnd, (byte)(end + 7));
    }

    /// <summary>Brings players who fell behind back to the leader.</summary>
    private void BringBack()
    {
        if (Split.Free)
        {
            Array.Clear(_away);
            return;
        }

        var (left, right) = _wide.View();
        var top = Split.Frame?.Views[0].Area.Position.Y ?? CameraY;

        for (var i = 0; i < Count; i++)
        {
            var x = PlayerX(i);
            var y = PlayerY(i) - top;
            var inside = x > left - 16 && x < right && (Wide || (y > -32 && y < 240));

            if (i == Leader || !Alive(i) || inside)
            {
                _away[i] = 0;
            }
            else if (++_away[i] >= (Mode == PlayMode.Coop ? BubbleTime : AwayTime) && Get(Leader, State) <= Climbing)
            {
                if (Mode == PlayMode.Coop)
                {
                    DropItem(i);
                    StartBubble(i, x, PlayerY(i));
                    _away[i] = 0;
                    continue;
                }

                JoinLeader(i);
                Put(i, HurtTimer, 0x40);
            }
        }
    }

    /// <summary>Lets go of what a player who is taken away held.</summary>
    private void DropItem(int player)
    {
        var slot = Get(player, CarriedSlot);

        if (Get(player, Holding) != 0 && slot < 9)
        {
            _ram.Write((ushort)(CarriedTimer + slot), 0);
        }
    }

    /// <summary>
    /// In co-op the camera looks at the middle of everybody, as long as the
    /// leader stays on the NES screen, where the game needs its player.
    /// </summary>
    private int Middle()
    {
        var sum = 0;
        var players = 0;

        for (var i = 0; i < Count; i++)
        {
            if (Alive(i))
            {
                sum += PlayerX(i);
                players++;
            }
        }

        var x = PlayerX(Leader);
        return Mode != PlayMode.Coop || players == 0 || Split.Free ? x : Math.Clamp(sum / players, x - LeaderRoom, x + LeaderRoom);
    }

    /// <summary>
    /// The camera normally moves exactly with the player. When it goes to
    /// another one, it must not go faster than the game can draw the level.
    /// </summary>
    private void LimitCamera()
    {
        if (_ram.Read(ScrollLock) == 0)
        {
            FindFarLeader();
            _cpu.A = (byte)Math.Clamp(Middle() - 0x78 - CameraX, -CameraSpeed, CameraSpeed);
        }
    }

    /// <summary>
    /// The game stops its player at the edges of the screen, where the area
    /// ends. Others can be anywhere, and so can one player in a wide Subspace,
    /// so this looks for the end of the area.
    /// </summary>
    private void CheckAreaEdges()
    {
        var direction = _ram.Read(MovingDirection);
        var x = PlayerX(_current);
        var screen = _ram.Read(ScrollLock) != 0 || _ram.Read(InSubspaceOrJar) != 0;
        var (left, right) = _wide.InSubspace ? _wide.SubspaceEdges()
            : screen ? (CameraX, CameraX + 256)
            : (0, WideLevel.LevelWidth(_ram));

        if (Wide && (direction == 1 ? x >= right - 0x18 : x < left + 8))
        {
            _cpu.Y = direction;
            _cpu.Jump(_code.Address("AreaEdgeHit"));
        }
        else
        {
            _cpu.Return();
        }
    }

    /// <summary>The new leader can be below the screen of a vertical area without falling into a pit.</summary>
    private void CheckPit()
    {
        if (!Wide && PlayerY(_current) < AreaHeight)
        {
            _cpu.Return();
        }
    }

    // --- Everyone's own view -------------------------------------------------

    /// <summary>The part of the area that can be shown.</summary>
    private Godot.Rect2I Bounds
    {
        get
        {
            var extra = Math.Max(0, _wide.Extra);

            if (_wide.InSubspace)
            {
                var (left, right) = _wide.View();
                return new Godot.Rect2I(left, 0, right - left, 240);
            }

            if (Wide && _ram.Read(InSubspaceOrJar) == 0)
            {
                return new Godot.Rect2I(0, 0, WideLevel.LevelWidth(_ram), 240);
            }

            var jar = _ram.Read(InSubspaceOrJar) != 0;
            var side = Math.Min(extra / 2, TallLevel.Furthest);
            return new Godot.Rect2I(CameraX - side, 0, 256 + (side * 2), jar ? 240 : AreaHeight);
        }
    }

    /// <summary>Works out what each view shows, and passes it on with the sprites of this frame.</summary>
    private void MoveViews()
    {
        // The game finishes its own scrolling first.
        if (!Split.Active && !Wide && _ram.Read(NeedsScroll) != 0)
        {
            return;
        }

        var seats = new Seat[Count];
        var rocket = _ram.Read(InRocket) != 0;

        for (var i = 0; i < Count; i++)
        {
            var who = rocket || Leaving(Leader) ? Leader : i;
            var lost = who != Leader && !_bubble[who] && (_out[who] || Get(who, State) == Dying);
            seats[i] = new Seat(PlayerX(who) + 8, PlayerY(who) + 8, lost, Get(who, InAir) == 0);
        }

        var sub = _ram.Read(InSubspaceOrJar);
        var kind = sub == 2 && Wide ? SplitScreen.Subspace : Wide && sub == 0 ? SplitScreen.Wide : SplitScreen.Tall;
        var frame = Split.Step(seats, Leader, Bounds, kind, CameraX, CameraY, (sbyte)_ram.Read(ScreenShake));
        _wide.Views = frame?.Views;

        if (frame != null)
        {
            _ram.ExtraSprites.Add(new ExtraSprite { Note = frame });
        }
    }

    private void StopSplit()
    {
        Split.Stop();
        _wide.Views = null;
        _homeCamera = null;
    }

    private void SetCameraY(int y)
    {
        _ram.Write(CameraYHi, (byte)(y >> 8));
        _ram.Write(CameraYLo, (byte)y);
    }

    /// <summary>
    /// The game's own camera only has to be near the leader while everyone has their
    /// own view. It scrolls a few pixels at a time, but whole screens can be skipped:
    /// the level is drawn from its map then, and not from what was scrolled in.
    /// </summary>
    private void FindFarLeader()
    {
        if (!Split.Active || !Wide || _ram.Read(InSubspaceOrJar) != 0 || _ram.Read(ScrollLock) != 0)
        {
            return;
        }

        var pages = (int)Math.Round((PlayerX(Leader) - 0x78 - CameraX) / 256.0);
        var page = Math.Clamp(_ram.Read(CameraHi) + pages, 0, Math.Min((int)_ram.Read(LastPage), 9));
        _ram.Write(CameraHi, (byte)(page == Math.Min((int)_ram.Read(LastPage), 9) && _ram.Read(CameraLo) != 0 ? Math.Max(0, page - 1) : page));
    }

    /// <summary>In a vertical area the camera goes along with the leader, instead of from screen to screen.</summary>
    private void ScrollTall()
    {
        if (Split.Active && _ram.Read(NeedsScroll) == 0)
        {
            SetCameraY(Math.Clamp(PlayerY(Leader) - 112, 0, Math.Max(0, Bounds.Size.Y - 240)));
            _cpu.Return();
        }
        else
        {
            FindLeader();
        }
    }

    /// <summary>
    /// Vertical areas: the game draws, moves and removes everything by where it is on
    /// its screen. For each enemy and item that is the closest view.
    /// </summary>
    private void LendCamera(int slot)
    {
        if (_wide.Views == null || Wide)
        {
            return;
        }

        var y = (short)((_ram.Read((ushort)(ObjectYHi + slot)) << 8) | _ram.Read((ushort)(ObjectYLo + slot)));
        var (best, bestAway) = (CameraY, int.MaxValue);

        foreach (var view in _wide.Views)
        {
            var top = Math.Clamp(view.Area.Position.Y, 0, Math.Max(0, Bounds.Size.Y - 240));
            var away = Math.Abs(y + 8 - (top + 120));

            if (away < bestAway)
            {
                (best, bestAway) = (top, away);
            }
        }

        _homeCamera = CameraY;
        SetCameraY(best);
        _ram.LiftNow = best - _homeCamera.Value;
    }

    private void ReturnCamera()
    {
        if (_homeCamera is { } y)
        {
            SetCameraY(y);
            _homeCamera = null;
        }

        _ram.LiftNow = 0;
    }

    // --- Drawing -------------------------------------------------------------

    private void DrawPlayers()
    {
        ReturnCamera();
        Switch(Leader);
        _ram.SpriteBase = null;
        MoveViews();

        if (_ram.Read(InRocket) != 0)
        {
            return;
        }

        var sprites = new byte[256];
        var across = (short[])_ram.SpriteX.Clone();
        var lifts = (short[])_ram.SpriteLift.Clone();
        var eyes = _ram.EyeSprite;

        for (var i = 0; i < 256; i++)
        {
            sprites[i] = _ram.Read((ushort)(SpritePage + i));
        }

        for (var i = 0; i < Count; i++)
        {
            if (i != Leader && (!_out[i] || _bubble[i]))
            {
                Switch(i);
                var camera = CameraY;

                // As if the camera was there: the game can only draw on its own screen.
                if (Split.Active && !Wide)
                {
                    SetCameraY(PlayerY(i) - 100);
                    _ram.LiftNow = CameraY - camera;
                }

                PlaceOnScreen();
                DrawPlayer();
                SetCameraY(camera);
                _ram.LiftNow = 0;
            }

            AddMark(i);
        }

        Switch(Leader);
        _ram.SpriteBase = null;
        _ram.DrawingPlayer = false;

        for (var i = 0; i < 256; i++)
        {
            _ram.Write((ushort)(SpritePage + i), sprites[i]);
        }

        across.CopyTo(_ram.SpriteX, 0);
        lifts.CopyTo(_ram.SpriteLift, 0);
        _ram.EyeSprite = eyes;
    }

    private void AddMark(int player)
    {
        if (Count == 1 || (!Alive(player) && !_bubble[player]))
        {
            return;
        }

        var (x, y) = (PlayerX(player), PlayerY(player));
        var kind = _bubble[player] ? MarkKind.Bubble : MarkKind.Name;
        var top = kind == MarkKind.Name && (Get(player, Size) != 0 || Get(player, Ducking) != 0) ? 10 : 0;
        _ram.ExtraSprites.Add(new ExtraSprite { Note = new Mark(player, x - CameraX, y - CameraY - 1 + top, kind) });
    }

    /// <summary>Lets the game draw the player in place, and takes the sprites.</summary>
    private void DrawPlayer()
    {
        for (var i = 0; i < 256; i += 4)
        {
            _ram.Write((ushort)(SpritePage + i), 0xF8);
        }

        _ram.SpriteBase = PlayerX(_current) - CameraX;
        _cpu.Call(_code.Address("DrawPlayer"));

        if (Drawn?.Invoke() == true)
        {
            return;
        }

        var colors = new[] { _ram.Read(Palette + 1), _ram.Read(Palette + 2), _ram.Read(Palette + 3) };

        for (var i = 0; i < 64; i++)
        {
            var at = (ushort)(SpritePage + (i * 4));

            if (_ram.Read(at) >= 0xF0)
            {
                continue;
            }

            var tile = _ram.Read((ushort)(at + 1));
            var flags = _ram.Read((ushort)(at + 2));

            _ram.ExtraSprites.Add(new ExtraSprite
            {
                X = _ram.SpriteX[i],
                Y = _ram.Read(at),
                Lift = _ram.SpriteLift[i],
                Tile = tile,
                Flags = flags,
                Bank = tile < 0x40 && (tile & 1) == 0 ? _ram.Read(Graphics) : -1,
                Colors = (flags & 3) == 0 ? colors : null,
                Tag = _ram.PlayerTag(),
                Part = (byte)(i == 8 ? 0 : 1),
            });
        }
    }

    /// <summary>A health meter for everybody, in the color of their character.</summary>
    private void DrawHealth()
    {
        for (var i = 0; i < Count; i++)
        {
            var health = Get(i, Health);
            var full = _out[i] || health == 0 ? 0 : (health >> 4) + 1;
            var color = Get(i, Palette + 2);
            color = color == White ? ToadBlue : color; // empty hearts are white

            for (var heart = 0; heart < _ram.Read(HeartCount) + 2; heart++)
            {
                _ram.ExtraSprites.Add(new ExtraSprite
                {
                    X = _wide.HudLeft - CameraX + 16 + (i * 12),
                    Y = (byte)(0x30 + (heart * 16)),
                    Tile = (byte)(heart < full ? 0xB8 : 0xBA),
                    Bank = -1,
                    Hud = (byte)(i + 1),
                    Colors = new byte[] { White, color, 0x0F },
                });
            }
        }

        _cpu.Jump(_code.Address("HealthBarDone"));
    }

    // --- Enemies and items ---------------------------------------------------

    private int Distance(int player, int x, int y) => Math.Abs(PlayerX(player) - x) + Math.Abs(PlayerY(player) - y);

    /// <summary>The player an enemy or item has to do with.</summary>
    private int PlayerFor(int slot)
    {
        var type = _ram.Read((ushort)(ObjectType + slot));

        if (_ram.Read(InRocket) != 0 || type == Rocket || Leaving(Leader))
        {
            return Leader;
        }

        var carried = _ram.Read((ushort)(CarriedTimer + slot)) != 0;

        for (var i = 0; i < Count; i++)
        {
            if (_out[i] || Get(i, Holding) == 0)
            {
                continue;
            }

            var item = Get(i, CarriedSlot);

            if (carried ? item == slot : type == Phanto && item < 9 && _ram.Read((ushort)(ObjectType + item)) == Key)
            {
                return i;
            }
        }

        var x = (short)((_ram.Read((ushort)(ObjectXHi + slot)) << 8) | _ram.Read((ushort)(ObjectXLo + slot)));
        var y = (short)((_ram.Read((ushort)(ObjectYHi + slot)) << 8) | _ram.Read((ushort)(ObjectYLo + slot)));
        var closest = Leader;

        for (var i = 0; i < Count; i++)
        {
            if (Alive(i) && (!Alive(closest) || Distance(i, x, y) < Distance(closest, x, y)))
            {
                closest = i;
            }
        }

        return closest;
    }

    /// <summary>
    /// An enemy checks what it touches, ending with the player (number 0 in X):
    /// repeat that last one for everybody.
    /// </summary>
    private void CollideWithNext()
    {
        if (_cpu.X != 0 || _ram.Read(InRocket) != 0)
        {
            return;
        }

        if (_collisionHome < 0)
        {
            _collisionHome = _current;
            _collisionDone = 0;
        }

        _collisionDone |= 1 << _current;
        var slot = _ram.Read(CurrentObject);
        var gone = _ram.Read((ushort)(CarriedTimer + slot)) != 0 || _ram.Read((ushort)(ObjectState + slot)) == 0;

        for (var i = 0; i < Count && !gone; i++)
        {
            if ((_collisionDone & (1 << i)) == 0 && Alive(i))
            {
                Switch(i);
                _cpu.Jump(_code.Address("CollisionLoop"));
                return;
            }
        }

        // Whoever picked it up is the one it now belongs to.
        if (_ram.Read((ushort)(CarriedTimer + slot)) == 0)
        {
            Switch(_collisionHome);
        }

        _collisionHome = -1;
    }

    /// <summary>Only what the player who leaves the area holds goes along.</summary>
    private void DropItems()
    {
        ReturnCamera();

        // The door out of Subspace ends the round of objects early.
        if (_inObjects)
        {
            _inObjects = false;
            Switch(Leader);
        }
        else
        {
            Lead(_current);
        }

        if (_ram.Read(Holding) == 0)
        {
            return;
        }

        for (var slot = 0; slot < 9; slot++)
        {
            if (slot != _ram.Read(CarriedSlot))
            {
                _ram.Write((ushort)(CarriedTimer + slot), 0);
            }
        }
    }

    // --- Losing a player -----------------------------------------------------

    /// <summary>The level's music goes on while somebody is still playing.</summary>
    private void KeepMusic()
    {
        if (OthersAlive(_current))
        {
            _ram.Write(Star, _star);
            _cpu.Jump((ushort)(_code.Address("DeathSound") + 5));
        }
    }

    /// <summary>The player in place is lost. The level only ends with the last one.</summary>
    private void LosePlayer()
    {
        var last = true;

        for (var i = 0; i < Count; i++)
        {
            last &= i == _current || _out[i];
        }

        var lives = _ram.Read(Lives);

        if (last)
        {
            if (Mode == PlayMode.Versus)
            {
                _ram.Write(Lives, (byte)(lives + 1)); // costs nothing
            }

            return;
        }

        _out[_current] = true;
        _return[_current] = ReturnTime;

        if (Mode == PlayMode.Coop)
        {
            if (lives > 1)
            {
                _ram.Write(Lives, (byte)(lives - 1));
            }
            else
            {
                _return[_current] = NoReturn;
            }
        }

        _cpu.Return();
    }

    // --- Between levels ------------------------------------------------------

    private void StartChoosing()
    {
        Leader = _current = 0;
        Choosing = true;
        Array.Clear(_ready);
        Pads.CopyTo(_held, 0);
        _ram.Write(Character, (byte)Characters[0]);
    }

    /// <summary>Everybody chooses at the same time; it goes on when all are done.</summary>
    private void Choose()
    {
        var changed = -1;
        var done = true;

        for (var i = 0; i < Count; i++)
        {
            var pressed = Pads[i] & ~_held[i];
            _held[i] = Pads[i];

            if (!_ready[i] && (pressed & 3) != 0)
            {
                // The game counts them from right to left.
                Characters[i] = (Characters[i] + ((pressed & 1) != 0 ? 3 : 1)) & 3;
                changed = i;
            }

            if ((pressed & 0xC0) != 0 && _ready[i] != ((pressed & 0x80) != 0))
            {
                _ready[i] = !_ready[i];
                changed = i;
            }

            done &= _ready[i];
        }

        if (changed >= 0)
        {
            Show(changed);
            _cpu.Jump(_code.Address("CharacterArrow"));
        }
        else if (done)
        {
            _ram.Write(Character, (byte)Characters[0]);
            _cpu.Jump(_code.Address("CharacterChosen"));
        }
        else
        {
            _cpu.Jump(_code.Address("CharacterWait"));
        }
    }

    /// <summary>With the mouse: chooses at once.</summary>
    public void Pick(int player, int character)
    {
        Characters[player] = character;
        _ready[player] = true;
        Show(player);
    }

    private void Show(int player)
    {
        _ram.Write(Character, (byte)Characters[player]);
        _ram.Write(Effect1, PickSound);
    }

    private void ShowCard()
    {
        Leader = _current = 0;
        Choosing = false;
        _ram.Write(Character, (byte)Characters[0]);
        _newLevel = true;
    }

    /// <summary>Gets everybody ready for a level, with what their character can do.</summary>
    private void StartLevel()
    {
        if (!_newLevel)
        {
            return;
        }

        _newLevel = false;
        Array.Clear(_out);
        Array.Clear(_bubble);
        Array.Clear(_away);
        _leadTime = 0;
        _collisionHome = -1;

        for (var i = Count - 1; i >= 0; i--)
        {
            Become(Characters[i]);
            _ram.Write(Palette + 2, MainColor(i));
            Store(i);
        }

        _current = Leader = 0;
    }

    /// <summary>Gives the player in RAM everything another character has. The bank for the player's routines is in place afterwards.</summary>
    public void Become(int character)
    {
        _ram.Write(Character, (byte)character);
        _cpu.A = 5;
        _cpu.Call(_code.Address("SwitchBank"));
        _cpu.Call(_code.Address("CopyStats"));
        _ram.Write(Graphics, (byte)(BigGraphics[character] + (_ram.Read(Size) * 4)));

        // The table of these is right before the routine that copies them:
        // low and high byte for big, then for small, each for 4 characters.
        _cpu.A = 1;
        _cpu.Call(_code.Address("SwitchBank"));
        var table = _code.Address("AreaRoutine") - 16;
        var order = new ushort[] { 0x7F00, 0x7F0E, 0x7F07, 0x7F15 };

        for (var j = 0; j < 4; j++)
        {
            _ram.Write(order[j], _ram.Read((ushort)(table + (j * 4) + character)));
        }
    }

    /// <summary>
    /// The color of a character's clothes, or another one if an earlier player
    /// has the same character. Everyone who needs another one gets their own.
    /// </summary>
    private byte MainColor(int player)
    {
        var own = _ram.Read(Palette + 2);
        var copies = 0;

        if (Array.IndexOf(Characters, Characters[player], 0, player) < 0)
        {
            return own;
        }

        for (var i = 1; i <= player; i++)
        {
            copies += Array.IndexOf(Characters, Characters[i], 0, i) >= 0 ? 1 : 0;
        }

        for (var i = 0; i < SpareColors.Length; i++)
        {
            if (SpareColors[i] != own && --copies == 0)
            {
                return SpareColors[i];
            }
        }

        return own;
    }

    private void EndLevel()
    {
        if (Mode == PlayMode.Versus)
        {
            Wins[Leader]++;
            Won?.Invoke(Leader);
        }
    }
}

/// <summary>What taking turns needs from the game of each player.</summary>
public sealed class TurnWatch
{
    private const ushort Continues = 0x05C5;

    private readonly Nescafe.Console _console;
    private byte? _continue;
    private bool _started;

    /// <summary>Whether the card before a level is shown.</summary>
    public bool OnCard { get; private set; }

    /// <summary>Called when a life is lost; true if it was the last one.</summary>
    public event Action<bool> LostLife;

    /// <summary>Called when CONTINUE is chosen, with the continues left.</summary>
    public event Action<byte> Continued;

    public TurnWatch(Nescafe.Console console, Smb2Code code)
    {
        _console = console;

        if (!code.Complete)
        {
            return;
        }

        var cpu = console.Cpu;
        cpu.SetHook(code.Offset("AfterLosingLife"), () => LostLife?.Invoke(cpu.Y == 2));

        cpu.SetHook(code.Offset("GameOver"), () =>
        {
            if (_continue is byte left)
            {
                _continue = null;
                console.CpuMemory.Write(Continues, left);
                cpu.Jump(code.Address("ContinueGame"));
            }
        });

        cpu.SetHook(code.Offset("LevelCard"), () => OnCard = true);
        cpu.SetHook(code.Offset("StartLevel"), () => OnCard = false);

        cpu.SetHook(code.Offset("ContinueGame"), () =>
        {
            _started = true;
            Continued?.Invoke(console.CpuMemory.Read(Continues));
        });
    }

    /// <summary>Goes past the title screen unseen: the first player has already done that.</summary>
    public void SkipTitle()
    {
        for (var frame = 0; frame < 600 && !_started; frame++)
        {
            _console.Controller.setButtonState(Controller.Button.Start, frame % 16 >= 8);
            _console.GoUntilFrame();
        }

        _console.Controller.setButtonState(Controller.Button.Start, false);
        _console.Apu.TakeSamples();
    }

    /// <summary>Goes on after a game over that somebody else continued.</summary>
    public void ContinueWith(byte continues)
    {
        _continue = continues;
    }
}
