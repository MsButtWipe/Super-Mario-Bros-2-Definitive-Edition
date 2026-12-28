using Nescafe;
using System;

namespace Smb2Godot;

public enum RunKind { Story, FullMarathon, LevelMarathon, EggHunt, Race, Battle, Custom }

/// <summary>What the player chose to play in the menu.</summary>
public sealed record RunPlan(RunKind Kind, int Level = 0, bool Warp = false, bool Continue = false, SharedGame Along = null, int? Character = null, CustomLevel Custom = null, bool Trying = false)
{
    /// <summary>The story of this player's own save, and not one that somebody else picked online.</summary>
    public bool OwnStory => Kind == RunKind.Story && Along == null;

    /// <summary>One level that starts over until it is finished.</summary>
    public bool OneLevel => Kind is not (RunKind.Story or RunKind.FullMarathon);
}

/// <summary>
/// The game's side of the story's save file, Marathon and the Yoshi Egg hunt: starts
/// the game at a level, keeps the time and notices when a level is finished.
/// </summary>
public sealed class LevelRun
{
    private const ushort PlayerCharacter = 0x8F;
    private const ushort Lives = 0x04ED, Level = 0x0531, LevelInit = 0x04E7, World = 0x0635;
    private const ushort Continues = 0x05C5;
    private const ushort Contributions = 0x062D;
    public const byte SafeLives = 4; // shown as 3, and never runs out

    public static readonly string[] ContributionNames = { "mario", "princess", "toad", "luigi" };

    private readonly Nescafe.Console _console;
    private readonly CpuMemory _ram;
    private readonly Smb2Code _code;
    private readonly Progress _progress;
    private readonly Party _party;
    private bool _begin;
    private double _frames;

    /// <summary>What is being played, or null before the title menu is left.</summary>
    public RunPlan Plan { get; private set; }

    /// <summary>The time in levels, without the black screens and cards between them.</summary>
    public int Frames => (int)_frames;

    /// <summary>The time since this level was begun or entered again.</summary>
    public int LevelFrames { get; private set; }

    /// <summary>Whether a level is on, from its first picture until it is finished.</summary>
    public bool InLevel { get; private set; }

    public bool Finished { get; private set; }
    public bool Warped { get; private set; }

    public Ghost Recording { get; private set; }
    public Ghost Best { get; set; }

    /// <summary>How the player looks now, for the recording.</summary>
    public Appearance Own { get; set; }

    /// <summary>A level begins, or begins again after losing a life.</summary>
    public event Action LevelBegun;

    public bool Records => Plan?.Kind == RunKind.LevelMarathon && !Finished;

    public LevelRun(Nescafe.Console console, Smb2Code code, Progress progress, Party party)
    {
        _console = console;
        _ram = console.CpuMemory;
        _code = code;
        _progress = progress;
        _party = party;

        if (!code.Complete)
        {
            return;
        }

        var cpu = console.Cpu;
        void Hook(string name, Action action) => cpu.SetHook(code.Offset(name), action);

        Hook("FirstLives", () =>
        {
            if (_begin && Plan.Continue)
            {
                cpu.A = (byte)Math.Clamp(Plan.Along?.Lives ?? progress.Get("story/lives", 3), 1, 255);
            }
        });

        Hook("WorldStart", Begin);
        Hook("CharacterMenu", OnCharacterMenu);

        Hook("LevelCard", () =>
        {
            InLevel = false;
            LevelFrames = 0;

            if (Plan?.OneLevel == true)
            {
                _frames = 0;
                Recording = Records ? new Ghost() : null;
            }

            LevelBegun?.Invoke();
        });

        Hook("StartLevel", () => InLevel = Plan != null);
        Hook("EndOfLevel", () => OnEnd(false));
        Hook("WarpZone", () => OnEnd(true));
        Hook("Ending", () =>
        {
            if (Plan?.OwnStory == true && _party.KeepsStory)
            {
                // Nothing is left to continue.
                progress.Set(("story/cleared", 1), ("story/level", -1));
            }
        });
    }

    /// <summary>Has to be called before the title screen is left.</summary>
    public void Choose(RunPlan plan)
    {
        Plan = plan;
        _begin = true;
    }

    /// <summary>Back on the title screen.</summary>
    public void Cancel()
    {
        Plan = null;
        InLevel = false;
    }

    private void Begin()
    {
        if (!_begin)
        {
            return;
        }

        _begin = false;

        if (!Plan.OneLevel && !Plan.Continue)
        {
            return;
        }

        var level = Plan.OneLevel ? Plan.Level : Plan.Along?.Level ?? Math.Clamp(_progress.Get("story/level"), 0, Levels.Last);
        _ram.Write(World, (byte)Levels.World(level));
        _ram.Write(Level, (byte)level);
        _ram.Write(LevelInit, (byte)level);

        if (Plan.Continue)
        {
            _ram.Write(Continues, (byte)Math.Clamp(Plan.Along?.Continues ?? _progress.Get("story/continues", 2), 0, 2));
            _ram.Write(PlayerCharacter, (byte)((Plan.Along?.Character ?? _progress.Get("story/character")) & 3));

            for (var i = 0; i < 4; i++)
            {
                _ram.Write((ushort)(Contributions + i), (byte)Math.Clamp(Plan.Along?.Contributions[i] ?? _progress.Get("story/" + ContributionNames[i]), 0, 99));
            }
        }

        if (Plan.Character is { } character)
        {
            // Chosen in the menu already
            _ram.Write(PlayerCharacter, (byte)character);
            _console.Cpu.Jump(_code.Address("ChooseEnd"));
            return;
        }

        _console.Cpu.Jump(_code.Address("ChooseForLevel"));
    }

    /// <summary>A character is chosen before every level, which is where the story is saved.</summary>
    private void OnCharacterMenu()
    {
        InLevel = false;
        var level = _ram.Read(Level);

        if (level > Levels.Last || Plan == null)
        {
            return;
        }

        if (Plan.OwnStory || Plan.Kind == RunKind.FullMarathon)
        {
            _progress.Visit(level);
        }

        if (Plan.OwnStory && _party.KeepsStory)
        {
            var values = new (string, int)[9];
            values[0] = ("story/level", level);
            values[1] = ("story/lives", _ram.Read(Lives));
            values[2] = ("story/continues", Math.Min((int)_ram.Read(Continues), 2));
            values[3] = ("story/character", _ram.Read(PlayerCharacter) & 3);
            values[4] = ("story/version", 1);

            for (var i = 0; i < 4; i++)
            {
                values[5 + i] = ("story/" + ContributionNames[i], _ram.Read((ushort)(Contributions + i)));
            }

            _progress.Set(values);
        }
    }

    private void OnEnd(bool warp)
    {
        Warped |= warp;
        InLevel = false;

        if (Plan != null && (Plan.OneLevel || (Plan.Kind == RunKind.FullMarathon && !warp && _ram.Read(Level) == Levels.Last)))
        {
            Finish();
        }
    }

    public void Finish()
    {
        InLevel = false;
        Finished = true;
        _console.StopNow = true;
    }

    /// <summary>Called after every frame of the game that shows a picture of the level.</summary>
    public void Count()
    {
        LevelFrames++;

        if (!InLevel || Finished)
        {
            return;
        }

        if (Records)
        {
            Recording?.Record(Frames, Own);
        }

        _frames++;

        if (Plan.OneLevel)
        {
            _ram.Write(Lives, SafeLives);
        }
    }

    /// <summary>In the full Marathon the clock goes on while the game is paused.</summary>
    public void CountPause(double seconds)
    {
        if (InLevel && !Finished && Plan.Kind == RunKind.FullMarathon)
        {
            _frames += seconds * Levels.NesRate;
        }
    }
}
