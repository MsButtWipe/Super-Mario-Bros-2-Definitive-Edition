using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// What Play leads to, as in Super Mario Bros. Definitive Edition: Solo, Local
/// or Online. Local goes on with how many players there are, on a screen like
/// the one where characters are chosen. From the pause menu, players can come
/// and go in the middle of a level.
/// </summary>
public partial class MenuOverlay
{
    private const int LeastPlayers = 2, CardGap = 8, CardHeight = 68, CardFloor = 48, CardRowLeft = 34, CardRowWidth = 188, CardTop = 78;
    private const float CardGlide = 14;
    private static readonly Color LightColor = new("f73910");
    private static readonly Color Unlit = new(0.35f, 0.35f, 0.35f);

    // The colors of each character on the NES: Mario, the princess, Toad and Luigi
    private static readonly int[][] NesColors = { new[] { 0x01, 0x16, 0x27 }, new[] { 0x06, 0x25, 0x36 }, new[] { 0x01, 0x30, 0x27 }, new[] { 0x01, 0x2A, 0x36 } };
    private static readonly int[] CardCharacters = { 0, 3, 2, 1 };

    private readonly Dictionary<(int, int), Texture2D> _people = new();
    private bool _local;              // the pages are about a game with friends on this device
    private RunPlan _together;        // the story they go on with, or null
    private int _playerCount = LeastPlayers;
    private float _cardScroll, _cardGoal;
    private List<(string Device, int Id)> _players = new(); // who plays on, in the pause menu

    // --- Solo, Local or Online -------------------------------------------------

    private List<MenuItem> PlaceItems() => new()
    {
        Item("SOLO", () => { _local = false; GoTo(Page.Files); }, "PLAY ON YOUR OWN"),
        Item("LOCAL", OpenLocal, "PLAY TOGETHER\nON THIS DEVICE"),
        Item("ONLINE", OpenConnect, "PLAY WITH FRIENDS\nON OTHER DEVICES"),
        Item("CUSTOM LEVELS", () => OpenCustom(false), "MAKE AND PLAY YOUR\nOWN LEVELS"),
        Item("BACK", Back),
    };

    private List<MenuItem> ConnectItems()
    {
        var items = new List<MenuItem> { Item("CODE", () => OpenOnline(false), "PLAY OVER THE INTERNET"), Item("BACK", Back) };

        if (!WebPage.Is)
        {
            items.Insert(1, Item("WI-FI/LAN", () => OpenOnline(true), "PLAY WITH PEOPLE ON\nTHE SAME NETWORK"));
        }

        return items;
    }

    private void OpenPlay()
    {
        _erasing = _pickingSave = _local = false;
        GoTo(Net.InRoom ? Page.Online : Page.Place);
    }

    private void OpenConnect() => GoTo(Net.Active ? Page.Online : Page.Connect);

    private void OpenLocal()
    {
        if (Net.Active)
        {
            ShowMessage("LEAVE THE ONLINE GAME FIRST");
        }
        else if (_main.CanPlayTogether)
        {
            _local = true;
            GoTo(Page.Counts);
        }
        else
        {
            ShowMessage("NOT WITH THIS RESOURCE PACK");
        }
    }

    private List<MenuItem> LocalItems() => new()
    {
        Item("TAKE TURNS", () => OpenJoin(PlayMode.Turns), "PLAY ONE AT A TIME,\nEACH IN YOUR OWN GAME"),
        Item("CO-OP", OpenCoop, "PLAY TOGETHER AND\nSHARE YOUR LIVES"),
        Item("VS", () => OpenJoin(PlayMode.Versus), "RACE TO THE END OF\nEACH LEVEL"),
        Item("RACE", () => { OpenJoin(PlayMode.Versus); _joiningRace = true; }, "THROUGH ANY LEVEL"),
        Item("CUSTOM LEVELS", () => OpenCustom(true), "THE ONES YOU\nMADE OR ADDED"),
        SplitChoice(),
        Item("BACK", Back),
    };

    /// <summary>Co-op goes through the story of the chosen file.</summary>
    private void OpenCoop()
    {
        if (Saves.HasStory)
        {
            GoTo(Page.StoryMode);
        }
        else
        {
            PlayStory(false);
        }
    }

    private void PlayStory(bool goOn)
    {
        var plan = new RunPlan(RunKind.Story, Continue: goOn);

        if (_local)
        {
            OpenJoin(PlayMode.Coop, plan);
        }
        else
        {
            PlayRun?.Invoke(plan);
        }
    }

    // --- How many players ------------------------------------------------------

    private static int CardWidth(int count) => Math.Max(48, (count * 16) + 12);

    private static int CardPlace(int card)
    {
        var place = 0;

        for (var i = 0; i < card; i++)
        {
            place += CardWidth(LeastPlayers + i) + CardGap;
        }

        return place;
    }

    private static readonly int Cards = Party.MaxPlayers - LeastPlayers + 1;
    private static readonly int CardsWidth = CardPlace(Cards);

    private List<MenuItem> CountItems()
    {
        var items = Enumerable.Range(LeastPlayers, Cards).Select(count => Item(count.ToString(), () => { _playerCount = count; GoTo(Page.Files); })).ToList();
        items.Add(Item("BACK", Back));
        return items;
    }

    /// <summary>Goes to a card, and moves the row only as far as it takes to show it, the shorter way around.</summary>
    private void ShowCard(int card, bool atOnce = false)
    {
        _selected = card;

        if (card < Cards)
        {
            _playerCount = LeastPlayers + card;
            var left = Mathf.PosMod(CardPlace(card) - _cardGoal, CardsWidth);
            var room = CardRowWidth - CardWidth(_playerCount);

            if (left > room)
            {
                var (forward, back) = (left - room, CardsWidth - left);
                _cardGoal += forward <= back ? forward : -back;
            }
        }

        _cardScroll = atOnce ? _cardGoal : _cardScroll;
    }

    private void StepCards(int across, int down)
    {
        if (across != 0)
        {
            ShowCard(_selected < Cards ? Wrap(_selected + across, Cards) : _playerCount - LeastPlayers);
        }
        else if (down != 0)
        {
            ShowCard(_selected < Cards ? Cards : _playerCount - LeastPlayers);
        }
    }

    private void GlideCards(double delta)
    {
        if (IsOpen && _page == Page.Counts && _cardScroll != _cardGoal)
        {
            _cardScroll = Math.Abs(_cardGoal - _cardScroll) > 0.5f ? Mathf.Lerp(_cardScroll, _cardGoal, 1 - (float)Math.Exp(-CardGlide * delta)) : _cardGoal;
        }
    }

    private Rect2 CardRect(int card)
    {
        var at = Mathf.PosMod(CardPlace(card) - _cardScroll, CardsWidth);
        var width = CardWidth(LeastPlayers + card);
        return new Rect2(CardRowLeft + MathF.Round(at + width > CardsWidth ? at - CardsWidth : at), CardTop, width, CardHeight);
    }

    /// <summary>What can be clicked: a card that is cut off is not meant.</summary>
    private Rect2 CountRow(int index)
    {
        if (index >= Cards)
        {
            return new Rect2(96, 170, 64, 14);
        }

        var card = CardRect(index);
        var row = new Rect2(CardRowLeft, CardTop, CardRowWidth, CardHeight);
        return Math.Abs(_cardGoal - _cardScroll) < 1 && row.Grow(1).Encloses(card) ? card : new Rect2(-999, -999, 0, 0);
    }

    /// <summary>The arrows beside the cards. Returns whether one was there.</summary>
    private bool ClickCardArrow(Vector2 point)
    {
        if (_page != Page.Counts || point.Y < CardTop || point.Y > CardTop + CardHeight || (point.X > CardRowLeft && point.X < CardRowLeft + CardRowWidth))
        {
            return false;
        }

        Blip();
        StepCards(point.X < 128 ? -1 : 1, 0);
        return true;
    }

    private void DrawCounts()
    {
        DrawPanel(Panel);
        DrawCentered("HOW MANY PLAYERS?", 40, SelectedColor);

        for (var i = 0; i < Cards; i++)
        {
            DrawCard(i, CardRect(i));
        }

        // The row goes on behind the edges.
        DrawRect(new Rect2(Panel.Position.X + 2, CardTop - 6, CardRowLeft - Panel.Position.X - 2, CardHeight + 12), PanelColor);
        DrawRect(new Rect2(CardRowLeft + CardRowWidth, CardTop - 6, Panel.End.X - 2 - CardRowLeft - CardRowWidth, CardHeight + 12), PanelColor);
        DrawText("<", new Vector2(20, CardTop + 28), TextColor);
        DrawText(">", new Vector2(228, CardTop + 28), TextColor);

        var back = Language.T("BACK");
        DrawCentered(back, 173, _selected >= Cards ? SelectedColor : TextColor);

        if (_selected >= Cards)
        {
            DrawText(">", new Vector2(CenterX(back) - 14, 173), SelectedColor);
        }
    }

    private void DrawCard(int card, Rect2 area)
    {
        if (area.End.X < CardRowLeft || area.Position.X > CardRowLeft + CardRowWidth)
        {
            return;
        }

        var count = LeastPlayers + card;
        var chosen = card == _selected;
        var middle = area.GetCenter().X;
        var floor = area.Position.Y + CardFloor;

        if (chosen)
        {
            // The spotlight, a little wider at the bottom, and its round end on the floor
            var half = area.Size.X / 2;
            DrawColoredPolygon(new[] { new Vector2(middle - (half * 0.7f), area.Position.Y - 4), new Vector2(middle + (half * 0.7f), area.Position.Y - 4), new Vector2(middle + half - 2, floor), new Vector2(middle - half + 2, floor) }, new Color(LightColor, 0.75f));

            for (var i = 0; i < 6; i++)
            {
                var wide = half * MathF.Sqrt(1 - (i * i / 36f)) - 2;
                DrawRect(new Rect2(MathF.Round(middle - wide), floor - 1 + i, MathF.Round(wide * 2), 1), LightColor);
            }
        }

        for (var i = 0; i < count; i++)
        {
            var hop = chosen ? MathF.Round(Math.Max(0, MathF.Sin((float)(_cardTime * 6) - (i * 0.9f))) * 3) : 0;
            var at = new Vector2(MathF.Round(middle + ((i - ((count - 1) / 2f)) * 16) - 16), floor + 2 - MoveArt.Size - hop);

            // The rest of a card that is cut off is covered by the edges.
            if (at.X > CardRowLeft + CardRowWidth || at.X + MoveArt.Size < CardRowLeft || at.X < Panel.Position.X + 2 || at.X + MoveArt.Size > Panel.End.X - 2)
            {
                continue;
            }

            DrawTexture(Person(CardCharacters[i % 4]), at, chosen ? Colors.White : Unlit);
        }

        var number = count.ToString();

        if (middle > CardRowLeft + 4 && middle < CardRowLeft + CardRowWidth - 4)
        {
            DrawText(number, new Vector2(MathF.Round(middle - (_font.TextWidth(number) / 2f)), area.End.Y - 9), chosen ? SelectedColor : DimColor);
        }
    }

    private double _cardTime;

    /// <summary>A character from the side, in the look that is chosen.</summary>
    private Texture2D Person(int character)
    {
        var style = _settings.VisualStyle;

        var key = (style, character + (4 * (Skins.Of(character) + 1)));

        if (!_people.TryGetValue(key, out var picture))
        {
            if (Skins.Of(character) >= 0)
            {
                return _people[key] = ImageTexture.CreateFromImage(Skins.Picture(style, character, _main.NesColor));
            }

            var colors = style == Styles.Classic ? Array.ConvertAll(NesColors[character], _main.NesColor) : null;
            _people[key] = picture = ImageTexture.CreateFromImage(MoveArt.Picture(style, character, MoveArt.Side, colors));
        }

        return picture;
    }

    // --- Players who come and go in a level --------------------------------------

    private void OpenPlayers()
    {
        _players = _main.PlayersWanted.ToList();
        GoTo(Page.Players);
    }

    private List<MenuItem> PlayerItems()
    {
        var items = _players.Select((player, i) => new MenuItem { Label = "", Value = () => $"{i + 1}: {Language.T(GameSettings.DeviceName(player.Device))}", Activate = () => RemovePlayer(i) }).ToList();
        items.Add(Item("BACK", Back));
        return items;
    }

    /// <summary>The first player always stays: the story belongs to them.</summary>
    private void RemovePlayer(int player)
    {
        if (player == 0)
        {
            return;
        }

        _players.RemoveAt(player);
        GoTo(Page.Players);
        _selected = _items.Count - 1;
    }

    /// <summary>A jump button nobody uses adds its player.</summary>
    private bool AddPlayer(InputEvent @event)
    {
        if (_players.Count >= Party.MaxPlayers || _settings.DeviceThatJumped(@event) is not { } device || _players.Exists(p => p.Device == device))
        {
            return false;
        }

        _players.Add((device, -1));
        Blip();
        GoTo(Page.Players);
        _selected = _items.Count - 1;
        return true;
    }

    private void LeavePlayers()
    {
        _main.WantPlayers(_players.ToArray());
        GoTo(Page.Pause);
    }

    private void DrawPlayerList()
    {
        DrawPanel(Panel);
        DrawCentered("ADD/REMOVE PLAYERS", 30, SelectedColor);
        DrawList();
        var note = _selected > 0 && _selected < _players.Count ? Language.T("CHOOSE TO REMOVE THIS PLAYER")
            : _players.Count >= Party.MaxPlayers ? Language.T("EVERYONE IS IN. CHOOSE A PLAYER TO REMOVE THEM")
            : Language.T("PRESS JUMP ON ANOTHER CONTROLLER TO ADD A PLAYER. ON THIS KEYBOARD: {KEY}").Replace("{KEY}", OS.GetKeycodeString(_settings.SecondJumpKey).ToUpperInvariant());
        DrawNote(note, ListY + (_items.Count * ListSpacing) + 8, DimColor);
    }
}
