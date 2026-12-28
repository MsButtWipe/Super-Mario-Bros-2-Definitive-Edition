using Nescafe;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>A picture the port adds, from the corner of the NES screen.</summary>
public sealed record Picture(string Name, int X, int Y, bool Flip = false, bool Down = false, bool Flash = false);

/// <summary>Words that rise from where points were made.</summary>
public sealed record Points(string Text, int X, int Y);

/// <summary>
/// The features from Super Mario Advance, and what they share. One for each
/// running game. Each is off unless its setting is on, and works on the game
/// the NES runs, so mods that keep a routine keep the feature.
/// </summary>
public sealed class Extras
{
    private const int ObjectSlots = 9;

    private const ushort ObjectXHi = 0x15, ObjectYHi = 0x1F, ObjectXLo = 0x29, ObjectYLo = 0x33;
    private const ushort PlayerXHi = 0x14, PlayerYHi = 0x1E, PlayerXLo = 0x28, PlayerYLo = 0x32;
    private const ushort CameraYHi = 0xCA, CameraYLo = 0xCB, CameraHi = 0x04BE, CameraLo = 0x04C0;
    private const ushort CurrentLevel = 0x0531, CurrentArea = 0x0532, InSubspaceOrJar = 0x0628, IsHorizontal = 0xEC;
    private const ushort ExtraLives = 0x04ED, SoundEffect1 = 0x0602;
    private const byte OneUpSound = 0x10;

    private readonly GameSettings _settings;
    private readonly Party _party;
    private readonly Progress _progress;
    private int _level = -1;
    private bool _own; // the story of this player's own save

    public ExtraMusic Music { get; }

    public bool RunsAlone => _party.RunsAlone(On("gameplay/auto_run"));

    public Extras(Nescafe.Console console, Smb2Code code, Party party, GameSettings settings, Progress progress, YoshiHunt hunt)
    {
        Ram = console.CpuMemory;
        Cpu = console.Cpu;
        Code = code;
        Hunt = hunt;
        _party = party;
        _progress = progress;
        _settings = settings;

        Layout = new AdvanceLayout(console, code) { KeepBossRooms = () => !On("gameplay/robirdo"), Choice = () => On("gameplay/layout") ? AdvanceRom : null };
        Score = new Score(this);
        AceCoins = new AceCoins(this);
        Robirdo = new Robirdo(this);
        _ = new Moves(this);
        _ = new Physics(this);
        _ = new Bets(this);
        _ = new MoreHearts(this);
        hunt.Attach(this);
        Modifiers = new Modifiers(this, party, settings, progress);
        Portals = new PortalGun(this, party);
        Moveset = new Moveset(this, party);
        Rules = new Rules(this, party);
        Music = new ExtraMusic(this, settings);

        if (code.Complete)
        {
            Hook("CharacterMenu", SaveScore);
        }

        if (!code.Complete && code.Has("HideSprites"))
        {
            Hook("HideSprites", Ram.ExtraSprites.Clear);
        }

        if (code.Has("FrameCommon"))
        {
            Hook("FrameCommon", () => { AceCoins.Draw(); Score.Draw(); });
        }
    }

    /// <summary>The player's Super Mario Advance ROM, or null without one.</summary>
    public static AdvanceRom AdvanceRom { get; set; }

    public CpuMemory Ram { get; }
    public Cpu Cpu { get; }
    public Smb2Code Code { get; }
    public AdvanceLayout Layout { get; }
    public Score Score { get; }
    public AceCoins AceCoins { get; }
    public Robirdo Robirdo { get; }
    public YoshiHunt Hunt { get; }
    public Rules Rules { get; }
    public Modifiers Modifiers { get; }
    public PortalGun Portals { get; }
    public Moveset Moveset { get; }

    /// <summary>Something happened that may be an achievement.</summary>
    public event Action<string> Reached;

    /// <summary>Nothing counts with changed rules.</summary>
    public void Reach(string what)
    {
        if (!Modifiers.AnyOn)
        {
            Reached?.Invoke(what);
        }
    }

    /// <summary>The Ace Coins ever found in this level, for the achievements.</summary>
    public void KeepCoins(int found)
    {
        if (_own && _party.KeepsStory && !Modifiers.AnyOn)
        {
            var name = $"challenge/{Levels.Name(Level)}.coins";
            _progress.Set(name, _progress.Get(name) | found);
        }
    }

    /// <summary>The number of coins bet in Bonus Chance while it is being chosen.</summary>
    public (int Bet, int Coins)? Betting { get; set; }

    /// <summary>Steps up or down the mouse wheel made since the last look.</summary>
    public int BetSteps { get; set; }

    /// <summary>Frames of play so far.</summary>
    public int Frame { get; private set; }

    public int Level => Ram.Read(CurrentLevel);
    public int Area => Ram.Read(CurrentArea);
    public bool InSubspace => Ram.Read(InSubspaceOrJar) == 2;
    public bool InJar => Ram.Read(InSubspaceOrJar) == 1;
    public bool Horizontal => Ram.Read(IsHorizontal) != 0;
    public int ScreenCenter => 120;
    public int CameraX => (short)((Ram.Read(CameraHi) << 8) | Ram.Read(CameraLo));
    public int CameraY => (short)((Ram.Read(CameraYHi) << 8) | Ram.Read(CameraYLo));

    public RunKind Kind { get; private set; }
    public bool InEggHunt => Kind == RunKind.EggHunt;

    /// <summary>
    /// Whether a setting is on. Marathon is always the game as it was, so that
    /// times can be compared. The Yoshi Egg hunt only follows what it is about.
    /// </summary>
    public bool On(string setting) => _settings[setting] != 0 && (Kind == RunKind.Story
        || (InEggHunt && setting is "gameplay/layout" or "gameplay/robirdo")
        || (Kind == RunKind.Custom && (setting.StartsWith("moveset/", StringComparison.Ordinal)
            || setting is "gameplay/physics" or "gameplay/auto_run" or "gameplay/shell_bounce" or "gameplay/vine_drop" or "difficulty/more_hearts")));

    /// <summary>What a setting with several choices is on, or 0 where extras do not count.</summary>
    public int Choice(string setting) => On(setting) ? _settings[setting] : 0;

    /// <summary>Runs an action when the game gets to a routine.</summary>
    public void Hook(string name, Action action) => Cpu.SetHook(Code.Offset(name), action);

    /// <summary>What was chosen in the menu begins.</summary>
    public void Begin(RunPlan plan)
    {
        Kind = plan.Kind;
        _own = plan.OwnStory;

        if (plan.Continue)
        {
            Score.Total = plan.Along?.Score ?? _progress.Get("story/score");
        }
    }

    /// <summary>The story is saved at every character select.</summary>
    private void SaveScore()
    {
        if (_own && _party.KeepsStory)
        {
            _progress.Set("story/score", Score.Total);
        }
    }

    /// <summary>After every frame: finds out what happened in it.</summary>
    public void Tick(bool playing, bool shown)
    {
        Frame++;
        Rules.Tick(shown);
        Modifiers.Tick(shown);

        if (!playing)
        {
            return;
        }

        if (Level != _level)
        {
            _level = Level;
            NewTry();
        }

        Score.Tick();
        AceCoins.Tick();
        Layout.Tick();
        Hunt.Tick(this);
    }

    /// <summary>The level starts over by choice, or another one starts.</summary>
    public void NewTry()
    {
        Score.NewLevel();
        AceCoins.NewLevel();
        Portals.NewTry();
        Moveset.NewTry();
    }

    /// <summary>Where the players are, from the corner of the NES screen.</summary>
    public IEnumerable<(int X, int Y)> Players()
    {
        var (left, top) = (CameraX, CameraY);

        if (_party.Active)
        {
            foreach (var (x, y) in _party.Places)
            {
                yield return (x - left, y - top);
            }
        }
        else
        {
            yield return ((short)((Ram.Read(PlayerXHi) << 8) | Ram.Read(PlayerXLo)) - left,
                (short)((Ram.Read(PlayerYHi) << 8) | Ram.Read(PlayerYLo)) - top);
        }
    }

    /// <summary>Where a tile of the area is, from the corner of the NES screen.</summary>
    public (int X, int Y) TilePlace(int page, int row, int column)
    {
        if (InJar)
        {
            return (column * 16, row * 16); // one screen
        }

        return Horizontal
            ? ((page * 256) + (column * 16) - CameraX, (row * 16) - CameraY)
            : ((column * 16) - CameraX, (page * 240) + (row * 16) - CameraY);
    }

    public (int X, int Y) ObjectPlace(int slot)
    {
        return ((short)((Get(ObjectXHi, slot) << 8) | Get(ObjectXLo, slot)) - CameraX,
            (short)((Get(ObjectYHi, slot) << 8) | Get(ObjectYLo, slot)) - CameraY);
    }

    public byte Get(ushort table, int slot) => Ram.Read((ushort)(table + slot));
    public void Set(ushort table, int slot, int value) => Ram.Write((ushort)(table + slot), (byte)value);

    /// <summary>Shows something with the frame the game is making now.</summary>
    public void Show(object note)
    {
        // Enemies in vertical areas are handled as if the camera was near them.
        note = note switch
        {
            Picture picture => picture with { Y = picture.Y + Ram.LiftNow },
            Points points => points with { Y = points.Y + Ram.LiftNow },
            _ => note,
        };
        Ram.ExtraSprites.Add(new ExtraSprite { Note = note });
    }

    public void OneUp()
    {
        Ram.Write(ExtraLives, (byte)Math.Min(Ram.Read(ExtraLives) + 1, 255));
        Ram.Write(SoundEffect1, OneUpSound);
    }

    public static int Slots => ObjectSlots;
}
