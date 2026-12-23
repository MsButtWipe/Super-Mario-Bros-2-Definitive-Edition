using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>How a run ended.</summary>
public sealed record RunResult(RunPlan Plan, int Frames, int Previous, bool Warped, int Score = 0, int Coins = 0)
{
    public bool NewBest => Frames > 0 && (Previous <= 0 || Frames < Previous);
}

/// <summary>The menu's pages for save files, the story, Challenges and Marathon.</summary>
public partial class MenuOverlay
{
    private const int GridX = 26, GridY = 52, GridAcross = 38, GridDown = 20;
    private static readonly Color[] MedalColors = { new("c6691d"), new("bcbcbc"), new("ffc94f") };

    private RunKind _choosing;       // what the page with all levels is for
    private int? _runLevel;          // what the page about warps is for; null is the full Marathon
    private bool _erasing;
    private bool _pickingSave;       // choosing a file for the online game
    private int _sure = -1;          // the row that has to be chosen a second time
    private bool _surer;             // and even a third time
    private RunResult _result;

    /// <summary>Play Game, up to what was chosen.</summary>
    public event Action<RunPlan> PlayRun;
    public event Action ShowStory;

    /// <summary>Leaves the game for a page of the title menu.</summary>
    public event Action<Page> Leave;

    private Progress Saves => _main.Progress;

    /// <summary>A row that has to be chosen twice, or three times.</summary>
    private MenuItem Careful(string label, Action action, string help = "", bool extra = false)
    {
        MenuItem item = null;
        item = new MenuItem
        {
            Label = label,
            Help = help,
            Activate = () =>
            {
                var row = _items.IndexOf(item);

                if (_sure != row)
                {
                    _sure = row;
                    _surer = false;
                    return;
                }

                if (extra && !_surer)
                {
                    _surer = true;
                    return;
                }

                _sure = -1;
                action();
            },
        };
        item.Value = () => _sure >= 0 && _items.IndexOf(item) == _sure ? _surer ? "YOU SURE?" : "CONFIRM?" : "";
        return item;
    }

    private List<MenuItem> FileItems()
    {
        var items = new List<MenuItem>();

        for (var i = 1; i <= Progress.Slots; i++)
        {
            var slot = i;
            var text = $"FILE {slot} - {Progress.Describe(slot)}";
            var row = _erasing ? Careful(text, () => EraseFile(slot)) : Item(text, () => ChooseFile(slot));
            row.Value = null; // the title asks
            items.Add(row);
        }

        if (!_erasing)
        {
            items.Add(Item("ERASE FILE", () => { _erasing = true; GoTo(Page.Files); }));
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    private void ChooseFile(int slot)
    {
        _main.SelectSlot(slot);
        GoTo(_pickingSave ? Page.Online : Page.Modes);
    }

    private void EraseFile(int slot)
    {
        _main.SelectSlot(slot);
        Saves.Delete(null);
        _erasing = false;
        GoTo(Page.Files);
        ShowMessage($"FILE {slot} ERASED");
    }

    private List<MenuItem> ModeItems() => new()
    {
        Item("STORY", OpenStory, "SAVE THE DREAM WORLD"),
        Item("CHALLENGES", () => GoTo(Page.Challenges), "SOMETHING TO FIND\nIN EVERY LEVEL"),
        Item("MARATHON", () => OpenMarathon(), "RACE AGAINST\nTHE CLOCK"),
        Item("MULTIPLAYER", () => GoTo(Page.Multiplayer), "HERE OR ONLINE"),
        Item("BACK", Back),
    };

    private void OpenStory()
    {
        if (Saves.HasStory)
        {
            GoTo(Page.StoryMode);
        }
        else
        {
            PlayRun?.Invoke(new RunPlan(RunKind.Story));
        }
    }

    private List<MenuItem> StoryItems() => new()
    {
        Careful("NEW GAME", () => PlayRun?.Invoke(new RunPlan(RunKind.Story)), "STARTS THE STORY OVER"),
        Item("CONTINUE", () => PlayRun?.Invoke(new RunPlan(RunKind.Story, Continue: true)),
            $"LEVEL {Levels.Name(Math.Clamp(Saves.Get("story/level"), 0, Levels.Last))}\nLIVES {Math.Max(0, Saves.Get("story/lives") - 1)}"),
        Item("BACK", Back),
    };

    private List<MenuItem> ChallengeItems() => new()
    {
        Item("CHALLENGE HUNT", () => OpenLevels(RunKind.ChallengeHunt, ChallengeSource.HasHunt), "FIVE ACE COINS AND\nA HIGH SCORE"),
        Item("YOSHI EGG HUNT", () => OpenLevels(RunKind.EggHunt, ChallengeSource.HasEggHunt), "FIND BOTH HIDDEN EGGS"),
        Item("BACK", Back),
    };

    private void OpenMarathon()
    {
        if (_main.CanPlayTogether)
        {
            GoTo(Page.Marathon);
        }
        else
        {
            ShowMessage("NOT WITH THIS RESOURCE PACK");
        }
    }

    private List<MenuItem> MarathonItems() => new()
    {
        Item("FULL MARATHON", () => { _runLevel = null; GoTo(Page.RunType); }),
        Item("SINGLE LEVEL", () => OpenLevels(RunKind.LevelMarathon, true)),
        GhostRow(),
        Item("BACK", Back),
    };

    private MenuItem GhostRow() => new()
    {
        Label = "GHOST",
        Value = () => OnOff[_settings["marathon/ghost"]],
        Activate = ToggleGhost,
        Adjust = _ => ToggleGhost(),
    };

    private void ToggleGhost()
    {
        _settings["marathon/ghost"] ^= 1;
        _settings.Save();
    }

    private void OpenLevels(RunKind kind, bool there)
    {
        if (!there)
        {
            ShowMessage("NOT IN THIS VERSION YET");
            return;
        }

        _choosing = kind;
        GoTo(Page.Levels);
    }

    private List<MenuItem> LevelItems()
    {
        var items = new List<MenuItem>();

        for (var i = 0; i < Levels.Count; i++)
        {
            var level = i;
            items.Add(Item(Levels.Name(level), () => ChooseLevel(level)));
        }

        return items;
    }

    private bool Unlocked(int level) => _choosing == RunKind.EggHunt ? ChallengeSource.EggUnlocked(level) : Saves.Visited(level);

    private void ChooseLevel(int level)
    {
        if (!Unlocked(level))
        {
            ShowMessage(_choosing == RunKind.EggHunt ? "LOCKED" : "REACH IT IN THE STORY FIRST");
        }
        else if (_choosing == RunKind.LevelMarathon && Levels.HasWarp(level))
        {
            _runLevel = level;
            GoTo(Page.RunType);
        }
        else
        {
            PlayRun?.Invoke(new RunPlan(_choosing, level));
        }
    }

    private List<MenuItem> RunTypeItems()
    {
        void Play(bool warp) => PlayRun?.Invoke(new RunPlan(_runLevel == null ? RunKind.FullMarathon : RunKind.LevelMarathon, _runLevel ?? 0, warp));

        return new List<MenuItem>
        {
            Item("WARPLESS", () => Play(false), _runLevel == null ? "PLAY EVERY LEVEL" : "GO TO THE END"),
            Item("ANY%", () => Play(true), _runLevel == null ? "WARPS ARE ALLOWED" : "GO TO THE WARP"),
            Item("BACK", Back),
        };
    }

    // --- After a run ---------------------------------------------------------

    public void OpenResults(RunResult result)
    {
        _result = result;
        Open(Page.Results);
    }

    private List<MenuItem> ResultItems()
    {
        var items = new List<MenuItem> { Item("RESTART", () => PlayRun?.Invoke(_result.Plan)) };

        if (_result.Plan.OneLevel)
        {
            items.Add(Item("LEVEL SELECT", () => Leave?.Invoke(Page.Levels)));
        }

        items.Add(Item("RETURN TO MENU", LeaveRun));
        return items;
    }

    private void LeaveRun() => Leave?.Invoke(PageOf(_main.Run.Plan) is var page and not Page.Title ? page : Net.InRoom ? Page.Online : Page.Title);

    /// <summary>Where in the title menu a run was chosen.</summary>
    private static Page PageOf(RunPlan plan) => plan?.Kind switch
    {
        RunKind.FullMarathon or RunKind.LevelMarathon => Page.Marathon,
        RunKind.ChallengeHunt or RunKind.EggHunt => Page.Challenges,
        _ => Page.Title,
    };

    // --- Drawing -------------------------------------------------------------

    private void DrawMedals(Vector2 at, int medals)
    {
        for (var i = 0; i < 3; i++)
        {
            DrawMedal(at + new Vector2(i * 9, 0), i < medals ? MedalColors[i] : new Color(0, 0, 0, 0.45f));
        }
    }

    private void DrawMedal(Vector2 at, Color color)
    {
        DrawRect(new Rect2(at + new Vector2(2, 0), new Vector2(3, 7)), color);
        DrawRect(new Rect2(at + new Vector2(1, 1), new Vector2(1, 5)), color);
        DrawRect(new Rect2(at + new Vector2(5, 1), new Vector2(1, 5)), color);
        DrawRect(new Rect2(at + new Vector2(0, 2), new Vector2(1, 3)), color);
        DrawRect(new Rect2(at + new Vector2(6, 2), new Vector2(1, 3)), color);
    }

    private void DrawBestTime(int x, int y, string label, int? level, bool warp)
    {
        var best = Saves.BestTime(level, warp);
        DrawText(label, new Vector2(x, y), DimColor);
        DrawText(Levels.Time(best), new Vector2(x, y + 10), TextColor);
        DrawMedals(new Vector2(x + 68, y + 10), Levels.Medal(best, Levels.GoldFrames(level, warp)));
    }

    private void DrawMarathon()
    {
        DrawCentered("SELECT MARATHON", 54, SelectedColor);
        DrawList();

        foreach (var warp in new[] { false, true })
        {
            var best = Saves.BestTime(null, warp);
            var y = warp ? 158 : 146;
            DrawText(warp ? "ANY%" : "WARPLESS", new Vector2(46, y), DimColor);
            DrawText(Levels.Time(best), new Vector2(MathF.Max(118, 54 + _font.TextWidth("WARPLESS")), y), TextColor);
            DrawMedals(new Vector2(MathF.Max(185, 121 + _font.TextWidth("WARPLESS")), y), Levels.Medal(best, Levels.GoldFrames(null, warp)));
        }
    }

    private void DrawLevels()
    {
        DrawPanel(Panel);
        DrawCentered(_choosing switch { RunKind.LevelMarathon => "SINGLE LEVEL", RunKind.EggHunt => "YOSHI EGG HUNT", _ => "CHALLENGE HUNT" }, HeaderY, SelectedColor);

        for (var i = 0; i < Levels.Count; i++)
        {
            var at = RowRect(i).Position + new Vector2(3, 3);

            if (i == _selected)
            {
                DrawRect(RowRect(i), new Color(1, 1, 1, 0.16f));
            }

            DrawText(_items[i].Label, at, !Unlocked(i) ? new Color(DimColor, 0.4f) : i == _selected ? SelectedColor : TextColor);
            DrawLevelMarks(i, at + new Vector2(0, 9));
        }

        DrawText("BACK", RowRect(Levels.Count).Position + new Vector2(3, 3), _selected == Levels.Count ? SelectedColor : TextColor);

        const int left = 146;
        var level = Math.Clamp(_selected, 0, Levels.Last);
        DrawText("LEVEL " + _items[level].Label, new Vector2(left, 56), TextColor);

        if (!Unlocked(level))
        {
            DrawText("LOCKED", new Vector2(left, 72), DimColor);
        }
        else if (_choosing == RunKind.LevelMarathon)
        {
            DrawBestTime(left, 76, "BEST TIME", level, false);
            DrawText("GOLD " + Levels.Time(Levels.GoldFrames(level, false))[..5], new Vector2(left, 98), DimColor);

            if (Levels.HasWarp(level))
            {
                DrawBestTime(left, 122, "TO THE WARP", level, true);
                DrawText("GOLD " + Levels.Time(Levels.GoldFrames(level, true))[..5], new Vector2(left, 144), DimColor);
            }
        }
        else if (_choosing == RunKind.EggHunt)
        {
            DrawText("BEST TIME", new Vector2(left, 76), DimColor);
            DrawText(Levels.Time(Saves.Get("egg_hunt/" + Levels.Name(level))), new Vector2(left, 86), TextColor);
        }
        else
        {
            DrawText("SCORE", new Vector2(left, 76), DimColor);
            DrawText(Saves.Get($"challenge/{Levels.Name(level)}.score").ToString(), new Vector2(left, 86), TextColor);
            DrawText("GOAL " + ChallengeSource.Target(level), new Vector2(left, 98), DimColor);
            DrawText("ACE COINS", new Vector2(left, 118), DimColor);
            DrawCoins(new Vector2(left, 129), Saves.Get($"challenge/{Levels.Name(level)}.coins"));
        }
    }

    private void DrawLevelMarks(int level, Vector2 at)
    {
        switch (_choosing)
        {
            case RunKind.LevelMarathon:
                var medal = Levels.Medal(Saves.BestTime(level, false), Levels.GoldFrames(level, false));
                DrawRect(new Rect2(at, new Vector2(22, 2)), medal > 0 ? MedalColors[medal - 1] : new Color(0, 0, 0, 0.4f));
                break;

            case RunKind.EggHunt:
                DrawRect(new Rect2(at, new Vector2(22, 2)), Saves.Get("egg_hunt/" + Levels.Name(level)) > 0 ? MedalColors[2] : new Color(0, 0, 0, 0.4f));
                break;

            default:
                var coins = Saves.Get($"challenge/{Levels.Name(level)}.coins") == 31;
                var score = Saves.Get($"challenge/{Levels.Name(level)}.score") >= ChallengeSource.Target(level);
                DrawRect(new Rect2(at, new Vector2(10, 2)), coins ? MedalColors[2] : new Color(0, 0, 0, 0.4f));
                DrawRect(new Rect2(at + new Vector2(12, 0), new Vector2(10, 2)), score ? MedalColors[2] : new Color(0, 0, 0, 0.4f));
                break;
        }
    }

    private void DrawCoins(Vector2 at, int coins)
    {
        for (var i = 0; i < 5; i++)
        {
            DrawMedal(at + new Vector2(i * 10, 0), (coins >> i & 1) != 0 ? MedalColors[2] : new Color(0, 0, 0, 0.45f));
        }
    }

    private void DrawRunType()
    {
        DrawCentered(_runLevel is { } level ? "LEVEL " + Levels.Name(level) : "FULL MARATHON", 54, SelectedColor);
        DrawList();
        var warp = _selected == 1;

        if (_selected < 2)
        {
            var best = Saves.BestTime(_runLevel, warp);
            var gold = Levels.GoldFrames(_runLevel, warp);
            DrawCentered("BEST " + Levels.Time(best), 144, DimColor);
            DrawCentered("GOLD " + Levels.Time(gold)[..5], 154, DimColor);
        }
    }

    private void DrawResults()
    {
        DrawPanel(new Rect2(40, 34, 176, 170));
        var plan = _result.Plan;
        DrawCentered("YOUR RESULTS", 41, SelectedColor);
        DrawCentered(plan.OneLevel ? "LEVEL " + Levels.Name(plan.Level) : "FULL MARATHON", 51, DimColor);

        void Line(string label, string value, int y, Color color)
        {
            DrawText(label, new Vector2(56, y), DimColor);
            DrawText(value, new Vector2(200 - _font.TextWidth(value), y), color);
        }

        if (plan.Kind == RunKind.ChallengeHunt)
        {
            var name = Levels.Name(plan.Level);
            Line("SCORE", _result.Score.ToString(), 64, _result.Score >= ChallengeSource.Target(plan.Level) ? SelectedColor : TextColor);
            Line("GOAL", ChallengeSource.Target(plan.Level).ToString(), 78, TextColor);
            Line("BEST", Saves.Get($"challenge/{name}.score").ToString(), 92, TextColor);
            DrawText("ACE COINS", new Vector2(56, 110), DimColor);
            DrawCoins(new Vector2(150, _font.TextWidth("ACE COINS") > 88 ? 120 : 110), Saves.Get($"challenge/{name}.coins"));
        }
        else if (plan.Kind == RunKind.EggHunt)
        {
            Line("TIME", Levels.Time(_result.Frames), 64, TextColor);
            Line("BEST", Levels.Time(Saves.Get("egg_hunt/" + Levels.Name(plan.Level))), 78, TextColor);
            DrawCentered(_result.Frames <= 0 ? "FIND BOTH EGGS" : _result.NewBest ? "NEW BEST TIME" : "", 100, SelectedColor);
        }
        else
        {
            int? level = plan.OneLevel ? plan.Level : null;
            var gold = Levels.GoldFrames(level, _result.Warped);
            Line("TIME", Levels.Time(_result.Frames), 64, TextColor);
            Line("BEST", Levels.Time(_result.NewBest ? _result.Frames : _result.Previous), 78, TextColor);
            Line("GOLD", Levels.Time(gold)[..5], 92, TextColor);
            Line(_result.Warped ? "ANY%" : "WARPLESS", "", 108, TextColor);
            DrawMedals(new Vector2(174, 108), Levels.Medal(_result.Frames, gold));
            DrawCentered(_result.NewBest ? "NEW BEST TIME" : "", 126, SelectedColor);
        }

        DrawList();
    }
}
