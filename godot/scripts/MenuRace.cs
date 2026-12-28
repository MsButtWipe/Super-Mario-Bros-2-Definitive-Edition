using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>The menu of a race: how the level is chosen, voting, and how it ended.</summary>
public partial class MenuOverlay
{
    private static readonly string[] RaceChoices = { "HOST PICKS", "VOTE BETWEEN 4", "EVERYONE PICKS" };
    private static readonly string[] Strengths = { "EASY", "NORMAL", "HARD" };

    // As the game counts them
    private static string[] Characters => new[] { Skins.Name(0), Skins.Name(1), Skins.Name(2), Skins.Name(3) };

    private bool _joiningRace; // the page where players join leads to a race
    private bool _picking;     // the page with the levels is for everyone's choice, not for the host's setting

    private Race Race => _main.Race;

    /// <summary>Whether a race can begin for this player now.</summary>
    public bool WaitsForRace => IsOpen && Net.InRoom && AtTitle && ShownPage is Page.Online or Page.Race;

    private void OpenRace(string[] devices = null)
    {
        if (_main.CanPlayTogether)
        {
            Race.Devices = devices;
            GoTo(Page.Race);
        }
        else
        {
            ShowMessage("NOT WITH THIS RESOURCE PACK");
        }
    }

    private MenuItem RaceSetting(string label, string key, string[] values) => Choice(label, "race/" + key, "", values);

    private List<MenuItem> RaceItems()
    {
        var items = new List<MenuItem> { Item("START THE RACE", Race.Begin), RaceSetting("LEVEL", "choice", RaceChoices) };

        // The row below depends on this one.
        var choice = items[1];
        var (adjust, activate) = (choice.Adjust, choice.Activate);
        choice.Adjust = d => { adjust(d); Again(); };
        choice.Activate = () => { activate(); Again(); };

        void Again()
        {
            _items = RaceItems();
            _selected = 1;
        }

        if (_settings["race/choice"] == Race.HostPicks)
        {
            items.Add(new() { Label = "HOST'S LEVEL", Value = () => Levels.Name(_settings["race/level"]), Activate = () => { _picking = false; OpenLevels(RunKind.Race); _selected = _settings["race/level"]; } });
        }

        var most = Race.Most - Race.People;

        void Bots(int step)
        {
            _settings["race/bots"] = Wrap(Race.Bots + step, most + 1);
            _settings.Save();
        }

        items.Add(new() { Label = "COMPUTER PLAYERS", Value = () => $"{Race.Bots}", Activate = () => Bots(1), Adjust = Bots });
        items.Add(RaceSetting("COMPUTER", "strength", Strengths));
        items.Add(Race.Shared ? Item("CHARACTERS", () => GoTo(Page.RaceCast)) : RaceSetting("CHARACTER", "character", Characters));
        items.Add(Item("BACK", Back));
        return items;
    }

    private List<MenuItem> RaceCastItems()
    {
        var items = new List<MenuItem>();

        for (var i = 0; i < Race.People; i++)
        {
            var player = i;
            void Next(int step) => Race.Cast[player] = Wrap(Race.Cast[player] + step, 4);
            items.Add(new() { Label = $"PLAYER {player + 1}", Value = () => Characters[Race.Cast[player]], Activate = () => Next(1), Adjust = Next });
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    // --- Choosing the level ----------------------------------------------------

    /// <summary>Everyone votes, or picks out of all the levels.</summary>
    public void OnVote()
    {
        LeaveChat();
        _picking = true;

        if (Race.Choices.Count > 0)
        {
            GoTo(Page.RaceVote);
        }
        else
        {
            OpenLevels(RunKind.Race);
        }
    }

    private void LeaveChat()
    {
        if (Chatting)
        {
            LeaveTyping();
        }
    }

    public void OnVoteStopped()
    {
        if (IsOpen && (_page == Page.RaceVote || (_page == Page.Levels && _picking)))
        {
            Leave?.Invoke(Net.InRoom ? Page.Online : Page.Race);
        }
    }

    private List<MenuItem> VoteItems()
    {
        var items = Race.Choices.Select(level => new MenuItem
        {
            Label = "LEVEL " + Levels.Name(level),
            Value = () => Race.Picks.Values.Count(l => l == level) is > 0 and var votes ? $"{votes}" : "",
            Activate = () => Race.Pick(level),
        }).ToList();
        items.Add(Item("BACK", Back));
        return items;
    }

    private void PickRaceLevel(int level)
    {
        if (_picking)
        {
            Race.Pick(level);
            return;
        }

        _settings["race/level"] = level;
        _settings.Save();
        GoTo(Page.Race);
        _selected = 2;
    }

    private void LeaveVote()
    {
        var inCharge = Race.InCharge;
        Race.Leave();

        // The level before is over, and nothing of it is left to go back to.
        if (_root != Page.Title)
        {
            Leave?.Invoke(inCharge ? Page.Race : Page.Online);
        }
        else
        {
            GoTo(inCharge ? Page.Race : Page.Online);
        }
    }

    /// <summary>Whose turn it is to choose, and how long there is.</summary>
    private string VoteNote()
    {
        var text = Race.Voters.Count == 0 ? "WAITING FOR THE OTHERS..." : Race.Shared ? $"{Race.NameOf(Race.Voters[0])} PICKS" : "";
        return Race.VoteLeft is { } left ? $"{Language.T(text)} {Math.Ceiling(left)}".Trim() : text;
    }

    public void OnDrawn()
    {
        LeaveChat();
        GoTo(Page.RaceDrawn);
    }

    // --- How it ended ------------------------------------------------------------

    public void OpenRaceResult()
    {
        _behind = null;
        Open(Page.RaceResult);
    }

    private bool CanRaceAgain => Race.InCharge && Race.Over;

    private List<MenuItem> RaceResultItems()
    {
        var items = new List<MenuItem>();

        if (CanRaceAgain)
        {
            items.Add(Item("RACE AGAIN", Race.Begin));
            items.Add(Item("CHANGE SOMETHING", () => Leave?.Invoke(Page.Race)));
        }

        if (Net.CanChat)
        {
            items.Add(Item("CHAT", () => OpenChat(true)));
        }

        items.Add(Item("RETURN TO MENU", LeaveRace));
        return items;
    }

    private void LeaveRace() => Leave?.Invoke(Net.InRoom ? Page.Online : Race.Shared ? Page.Local : Page.Modes);

    /// <summary>Someone is there, or gone.</summary>
    public void OnRaceChanged()
    {
        if (IsOpen && _page == Page.RaceResult && CanRaceAgain != _items.Exists(i => i.Label == "RACE AGAIN"))
        {
            GoTo(Page.RaceResult);
        }
    }

    // --- Drawing -----------------------------------------------------------------

    private void DrawRacePage()
    {
        DrawPanel(Panel);

        switch (_page)
        {
            case Page.Race:
                DrawCentered("RACE", 30, SelectedColor);
                DrawList();
                DrawNote(_selected >= 0 && _selected < _items.Count && _items[_selected].Label == "COMPUTER PLAYERS" ? $"{Race.People + Race.Bots} OF UP TO 8 RACERS." : _settings["race/choice"] switch
                {
                    Race.HostPicks => "WHOEVER STARTS THE RACE PICKS THE LEVEL.",
                    Race.Vote => "EVERYONE VOTES FOR ONE OF FOUR RANDOM LEVELS.",
                    _ => "EVERYONE PICKS ANY LEVEL, AND ONE OF THEM IS DRAWN.",
                }, 160, DimColor);
                break;

            case Page.RaceCast:
                DrawCentered("CHARACTERS", 30, SelectedColor);
                DrawList();
                break;

            case Page.RaceVote:
                DrawCentered("VOTE FOR A LEVEL", 30, SelectedColor);
                DrawList();
                DrawNote(VoteNote(), 140, DimColor);
                break;

            case Page.RaceDrawn:
                DrawCentered("LEVEL " + Levels.Name(Race.Level), 100, SelectedColor);
                DrawCentered(Race.ChosenBy >= Race.Most ? "THE MOST VOTES!" : $"PICKED BY {Race.NameOf(Race.ChosenBy)}!", 120, TextColor);
                break;

            case Page.RaceResult:
                DrawCentered("LEVEL " + Levels.Name(Race.Level), 26, SelectedColor);
                DrawPlaces();
                DrawNote(!Race.Over ? "SOME ARE STILL ON THEIR WAY." : Race.InCharge ? "" : "WAITING FOR THE HOST TO START", 140, DimColor);
                DrawList();
                break;
        }
    }

    private void DrawPlaces()
    {
        var place = 0;

        foreach (var who in Race.Order())
        {
            var racer = Race.Racers[who];
            var y = 44 + (place++ * 12);
            var color = who == Race.Me && !Race.Shared ? SelectedColor : Main.PlayerColor(who);
            var wins = Race.WinsOf(who);
            var time = Race.IsThere(racer) ? RaceTime(racer.Finish) : racer.Gone ? "-" : $"{(int)(racer.Progress * 100)}%";
            DrawText($"{place}", new Vector2(28, y), TextColor);
            DrawText(Fit(Race.NameOf(who), 12, false), new Vector2(44, y), color);
            DrawText(time, new Vector2(204 - _font.TextWidth(time), y), TextColor);

            if (wins > 0)
            {
                DrawMedal(new Vector2(212, y), MedalColors[2]);
                DrawText($"{wins}", new Vector2(222, y), TextColor);
            }
        }
    }

    private static string RaceTime(double seconds) => seconds <= 0 ? "00:00:00" : Levels.Time((int)Math.Round(seconds * Levels.NesRate));

    /// <summary>Who is where on the way, over the level.</summary>
    private void DrawRace(Rect2 view)
    {
        var left = view.GetCenter().X - 64;
        var y = view.Position.Y + 10;
        DrawRect(new Rect2(left - 1, y - 1, 130, 4), new Color(0, 0, 0, 0.7f));
        DrawRect(new Rect2(left, y, 128, 2), TextColor);
        DrawRect(new Rect2(left + 128, y - 6, 1, 8), TextColor);
        DrawRect(new Rect2(left + 129, y - 6, 5, 4), SelectedColor);
        var order = Race.Order();

        // The first ones are drawn last, and this player on top.
        foreach (var who in order.AsEnumerable().Reverse().OrderBy(i => i == Race.Me && !Race.Shared))
        {
            var racer = Race.Racers[who];

            if (racer.Gone)
            {
                continue;
            }

            var me = who == Race.Me && !Race.Shared;
            var at = new Vector2(MathF.Round(left + (float)(Math.Clamp(racer.Progress, 0, 1) * 126)), y);
            DrawRect(new Rect2(at - new Vector2(3, 3), new Vector2(7, 7)), me ? Colors.White : new Color(0, 0, 0));
            DrawRect(new Rect2(at - new Vector2(2, 2), new Vector2(5, 5)), Main.PlayerColor(who));
        }

        if (Race.Shared)
        {
            DrawCentered(RaceTime(Race.Clock), (int)y + 8, TextColor);
        }
        else
        {
            DrawCentered($"{order.IndexOf(Race.Me) + 1}/{order.Count}  {RaceTime(Race.Clock)}", (int)y + 8, TextColor);
        }

        if (Race.LastCall is { } call)
        {
            DrawCentered($"{Math.Ceiling(call)}", (int)y + 20, WarningColor);
        }

        if (Race.Note != "")
        {
            DrawCentered(Race.Note, (int)y + 32, SelectedColor);
        }

        if (Race.Count > 0 || (Race.Started && Race.Clock < 1))
        {
            var text = Race.Started ? Language.T("GO!") : $"{Math.Ceiling(Race.Count)}";
            DrawSetTransform(new Vector2(128, 100), 0, new Vector2(4, 4));
            DrawText(text, new Vector2(-_font.TextWidth(text) / 2, -4), SelectedColor);
            DrawSetTransform(Vector2.Zero);
        }
    }
}
