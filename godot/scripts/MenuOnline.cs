using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>The menu's pages for playing online, and for entering text with any device.</summary>
public partial class MenuOverlay
{
    private static readonly string[] LetterRows = { "ABCDEFGHIJ", "KLMNOPQRST", "UVWXYZ0123", "456789.-!?" };
    private static readonly string[] CodeRows = { "ABCDEFGHIJ", "KLMNOPQRST", "UVWXYZ0123", "456789.-:_" };
    private static readonly string[] SmallLetterRows = { "abcdefghij", "klmnopqrst", "uvwxyz0123", "456789.-_@" };
    private static readonly string[] SymbolRows = { "!\"#$%&'()*", "+,-./:;<=>", "?@[\\]^_`{|", "}~ 0123456" };
    private static readonly string[] LastRow = { "SPACE", "DELETE", "DONE" };
    private static readonly string[] ExactLastRow = { "SHIFT", "DELETE", "DONE" };
    private const int LetterX = 48, LetterY = 92, LetterStep = 16;

    private string _typed = "";
    private string _typingTitle = "";
    private int _typingLength;
    private Action<string> _typingDone;
    private Page _typingPage;
    private bool _typingExact;  // capitals and small letters are different, as in a password
    private bool _typingHidden;
    private int _letterSet;
    private int _letterRow;
    private int _letterColumn;
    private bool _letters;
    private string _netError = "";
    private bool _overWifi; // the menu is about the own network, not about the internet

    /// <summary>Writing a message. This player's own game waits meanwhile, and so does any menu underneath.</summary>
    public bool Chatting => IsOpen && _root == Page.Text;

    /// <summary>Anywhere, except while typing or rebinding something.</summary>
    public bool CanChat => Net.CanChat && !_waiting && (!IsOpen || (_page != Page.Text && !_rebinding));

    private Online Net => _main.Online;

    private List<MenuItem> OnlineItems()
    {
        if (Net.InRoom)
        {
            return RoomItems();
        }

        if (Net.Active)
        {
            return new List<MenuItem> { Item("CANCEL", () => { Net.Leave(); GoTo(StartPage); }) };
        }

        return new List<MenuItem>
        {
            TextItem("NAME", () => _settings.OnlineName, Online.NameLength, t => _settings.OnlineName = Online.Clean(t, Online.NameLength)),
            Item("HOST GAME", () => { Net.Host(); RefreshOnline(); }),
            Item("JOIN GAME", () => GoTo(Page.Code)),
            Item("BACK", Back),
        };
    }

    /// <summary>The games on this Wi-Fi, which show up by themselves.</summary>
    private List<MenuItem> WifiItems()
    {
        var items = new List<MenuItem>
        {
            TextItem("NAME", () => _settings.OnlineName, Online.NameLength, t => _settings.OnlineName = Online.Clean(t, Online.NameLength)),
            Item("HOST GAME", () =>
            {
                Net.HostOverWifi();

                if (Net.Hosting)
                {
                    GoTo(Page.Online);
                }
            }),
        };

        foreach (var game in Net.Finder.Games)
        {
            items.Add(new MenuItem { Id = game.Id, Label = "JOIN", Value = () => $"{game.Name} {game.Players}/{game.Room}", Letters = 21, Activate = () => Join(game.Address, game.Port) });
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    private Page StartPage => _overWifi ? Page.Wifi : Page.Online;

    private void Join(string address, int port)
    {
        GoTo(Page.Online);
        Net.Join(address, port, _overWifi);
        RefreshOnline();
    }

    private List<MenuItem> RoomItems()
    {
        _overWifi = Net.OverWifi;
        var items = new List<MenuItem>();

        if (Net.CanJoinIn || (Net.SharedLevel != null && !Net.Hosting))
        {
            items.Add(Item("JOIN IN", JoinIn));
        }

        if (Net.MayPick)
        {
            items.Add(Item("PLAY", OpenStory));
            items.Add(new() { Label = "SAVE", Value = () => $"FILE {Saves.Slot} - {Progress.Describe(Saves.Slot)}", Activate = () => { _erasing = false; _pickingSave = true; GoTo(Page.Files); } });
        }

        items.Add(Item("CHAT", () => { if (Net.CanChat) OpenChat(true); }));

        if (Net.Hosting)
        {
            items.Add(Item("RACE", () => OpenRace()));
            items.Add(Item("35 PLAYER BATTLE", OpenBattle));
            items.Add(Item("CUSTOM LEVELS", () => OpenCustom(false)));
            void Change() => Net.SetOthersPick(!Net.OthersPick);
            items.Add(new() { Label = "OTHERS PICK SAVE", Value = () => OnOff[Net.OthersPick ? 1 : 0], Activate = Change, Adjust = _ => Change() });

            // On the own network the code stands for this device's address, for when the list doesn't show the game.
            string Code() => _overWifi ? Net.NetworkCode : OnlineRoom.Shown(Net.RoomCode);
            items.Add(new() { Label = _overWifi ? "AT HOME" : "ROOM CODE", Value = () => Code() is { Length: > 0 } code ? code : "?", Activate = () => CopyCode(Code()) });
        }

        items.Add(Item(Net.Hosting ? "STOP HOSTING" : "LEAVE GAME", () => { Net.Leave(); GoTo(StartPage); }));
        items.Add(Item("BACK", Back));
        return items;
    }

    /// <summary>Plays the save that somebody else picked. This player's own stays as it is.</summary>
    private void JoinIn()
    {
        if (Net.SharedLevel is { } level && !Net.Hosting)
        {
            PlayMade?.Invoke(level, null);
        }
        else if (Net.CanJoinIn)
        {
            PlayRun?.Invoke(new RunPlan(RunKind.Story, Continue: true, Along: Net.GameNow));
        }
    }

    /// <summary>Everybody who waits in the room starts together. Whoever does something else finds JOIN IN there later.</summary>
    public void OnGamePicked()
    {
        if (IsOpen && _page == Page.Online)
        {
            JoinIn();
        }
    }

    private void CopyCode(string code)
    {
        if (code != "")
        {
            DisplayServer.ClipboardSet(code);
            ShowMessage("COPIED. PASTE IT SOMEWHERE.");
        }
        else
        {
            _netError = "no_network";
        }
    }

    private List<MenuItem> CodeEntryItems() => new()
    {
        TextItem("CODE", () => _settings.OnlineAddress, 64, t => _settings.OnlineAddress = t.Trim()),
        Item("JOIN GAME", JoinOnline),
        Item("BACK", Back),
    };

    private MenuItem TextItem(string label, Func<string> value, int length, Action<string> set)
    {
        return new MenuItem
        {
            Label = label,
            Value = value,
            Field = true,
            Activate = () => Type(label, value().Replace("*", ""), length, text => { set(text); _settings.Save(); }),
        };
    }

    private void JoinOnline()
    {
        var typed = _settings.OnlineAddress;
        var place = HostCode.Read(typed);

        if (typed == "")
        {
            _netError = "address";
            return;
        }

        if (OnlineRoom.IsCode(typed))
        {
            GoTo(Page.Online);
            Net.JoinRoom(typed);
            RefreshOnline();
            return;
        }

        // The longer codes of games on the own network, which stand for an address.
        if (place == null && HostCode.LooksLikeOne(typed))
        {
            _netError = "code";
            return;
        }

        if (place == null)
        {
            // An IP works as well, with its port behind it if that isn't the usual one.
            var parts = typed.Split(':');
            var port = Online.DefaultPort;

            if (parts.Length > 2 || (parts.Length == 2 && !(int.TryParse(parts[1], out port) && port is >= 1 and <= 65535)))
            {
                _netError = "port";
                return;
            }

            place = (parts[0], port);
        }

        Join(place.Value.Address, place.Value.Port);
    }

    /// <summary>Something about the connection is new, maybe while its page is open.</summary>
    public void RefreshOnline()
    {
        if (IsOpen && _page is Page.Online or Page.Wifi)
        {
            var (item, error) = (_items.ElementAtOrDefault(_selected), _netError);
            var couldJoin = _items.Exists(i => i.Label == "JOIN IN");
            GoTo(_page);
            _selected = Math.Max(0, _items.FindIndex(i => i.Label == item?.Label && i.Id == item.Id));

            if (_page == Page.Online && Net.CanJoinIn && !couldJoin)
            {
                _selected = 0; // what everybody waited for
            }

            _netError = error;
        }
    }

    public void ShowOnlineProblem(string problem)
    {
        if (!IsOpen || _page is not (Page.Online or Page.Wifi or Page.Code))
        {
            ShowMessage(problem == "closed" ? "THE HOST STOPPED THE GAME" : "LOST THE CONNECTION");
            return;
        }

        if (_page == Page.Online)
        {
            GoTo(!_overWifi && (problem is "offline" or "full" or "no_room" or "no_way" || (problem == "rooms" && Net.RoomCode != "")) ? Page.Code : StartPage);
        }

        _netError = problem;
    }

    private string OnlineErrorText(string error) => error switch
    {
        "offline" when _overWifi => "COULD NOT CONNECT. CHECK THAT BOTH DEVICES ARE ON THE SAME NETWORK.",
        "" => "",
        "full" => "THAT GAME IS FULL.",
        "port" => "THAT PORT CAN'T BE USED.",
        "address" => "TYPE A CODE FIRST.",
        "code" => "THERE IS A MISTAKE IN THAT CODE.",
        "rooms" => "ONLINE ROOMS CAN'T BE REACHED RIGHT NOW. TRY AGAIN LATER.",
        "no_room" => "NO ROOM HAS THAT CODE. CHECK IT, AND THAT THE GAME IS BEING HOSTED.",
        "no_way" => "FOUND THE ROOM, BUT COULD NOT CONNECT. TRY AGAIN, OR ANOTHER NETWORK.",
        "no_network" => "THIS DEVICE ISN'T ON A NETWORK.",
        "lost" => "LOST THE CONNECTION TO THE HOST.",
        "closed" => "THE HOST STOPPED THE GAME.",
        _ => "COULD NOT CONNECT. CHECK THE CODE, AND THAT THE GAME IS BEING HOSTED.",
    };

    private void DrawOnline()
    {
        DrawPanel(Panel);
        DrawCentered(_page switch { Page.Code => "JOIN GAME", _ => Net.Hosting ? "HOSTING" : _overWifi ? "WI-FI/LAN" : "CODE" }, 30, SelectedColor);
        DrawList();

        var note = _page switch
        {
            Page.Code => "TYPE OR PASTE THE CODE FROM THE PLAYER WHO HOSTS.",
            Page.Wifi when !Net.Finder.HasNetwork => OnlineErrorText("no_network"),
            Page.Wifi => Net.Finder.Games.Any() ? "CHOOSE A GAME TO JOIN IT."
                : "LOOKING FOR GAMES ON THIS NETWORK... ONE PLAYER HOSTS, AND THE GAME SHOWS UP HERE FOR THE OTHERS.",
            _ => Net.Rejoining ? "CONNECTION LOST. TRYING AGAIN..." : Net.Connected ? RoomNote() : Net.Active ? "PLEASE WAIT..."
                : "THE HOST PICKS THE SAVE, AND EVERYONE SEES THE OTHERS IN THE SAME LEVEL.",
        };
        var y = HasBigButtons ? 60 : _page == Page.Wifi || (_page == Page.Online && Net.InRoom) ? ListY + (_items.Count * ListSpacing) + 4 : 112;
        DrawNote(_netError != "" ? OnlineErrorText(_netError) : note, y, _netError != "" ? WarningColor : DimColor);
    }

    private const int NamesShown = 8;

    private string RoomNote()
    {
        var names = Net.Others.Select(o => Net.SharedLevel == null && o.Look.Place != 0 && o.Level is { } level ? $"{o.Name} {Levels.Name(level)}" : o.Name).Prepend(Net.OwnName).ToList();
        var players = $"PLAYERS {names.Count} OF {Math.Max(names.Count, Net.RoomFor)}: {string.Join(", ", names.Take(NamesShown))}{(names.Count > NamesShown ? $" +{names.Count - NamesShown}" : "")}";

        if (Net.Hosting && Net.OverWifi && names.Count == 1)
        {
            return "THE OTHERS FIND THIS GAME UNDER ONLINE, WI-FI/LAN. IF NOT, THIS CODE WORKS UNDER CODE.";
        }

        if (!Net.MayPick && !Net.CanJoinIn)
        {
            return "WAITING FOR THE HOST TO START\n" + players;
        }

        return Net.Hosting && names.Count == 1 ? "GIVE THIS CODE TO THE OTHERS. CHOOSE IT TO COPY IT. THE GAMES CONNECT DIRECTLY, SO SOMEONE DETERMINED COULD FIND YOUR IP.\n" + players : players;
    }

    // --- Entering text -------------------------------------------------------

    private string _typingError = "";

    private void Type(string title, string text, int length, Action<string> done)
    {
        _typingError = "";
        _typingTitle = title;
        _typed = text.ToUpperInvariant();
        _typingLength = length;
        _typingDone = done;
        _typingPage = _page;
        _typingExact = _typingHidden = false;
        _letterSet = 0;
        _letterRow = _letterColumn = 0;
        _letters = true;
        GoTo(Page.Text);
    }

    /// <summary>Letters to choose from are only shown for a controller or the mouse.</summary>
    public void OpenChat(bool letters)
    {
        if (!CanChat)
        {
            return;
        }

        var under = IsOpen ? new Behind(_root, _page, _items, _selected, _scroll) : null;
        ForgetSure();
        Open(Page.Text);
        _behind = under;
        Type("CHAT", "", Online.ChatLength, Net.Say);
        _letters = letters;
    }

    private void TypeCharacter(char c)
    {
        c = _typingExact ? c : char.ToUpperInvariant(c);

        if (_typed.Length < _typingLength && NesFont.Has(c))
        {
            _typed += c;
        }
    }

    private void FinishTyping()
    {
        _typingDone(_typed);
        LeaveTyping();
        _netError = _typingError;
    }

    private void LeaveTyping()
    {
        if (_root == Page.Text && _behind is { } menu)
        {
            (_root, _page, _items, _selected, _scroll) = menu;
            _behind = null;
            RefreshOnline();
        }
        else if (_root == Page.Text)
        {
            Close();
        }
        else
        {
            var title = _typingTitle;
            GoTo(_typingPage);
            _selected = Math.Max(0, _items.FindIndex(i => i.Label == title));
        }
    }

    private void PressLetter()
    {
        if (_letterRow < LetterRows.Length)
        {
            TypeCharacter(Rows[_letterRow][_letterColumn]);
            return;
        }

        switch (LastRowIndex)
        {
            case 0 when _typingExact: _letterSet = (_letterSet + 1) % 3; break;
            case 0: TypeCharacter(' '); break;
            case 1: DeleteCharacter(); break;
            case 2: FinishTyping(); break;
        }
    }

    private void DeleteCharacter()
    {
        _typed = _typed.Length > 0 ? _typed[..^1] : "";
    }

    private string[] Rows => _letterSet switch { 1 => SmallLetterRows, 2 => SymbolRows, _ => _typingTitle is "CODE" or "INTERNET IP" ? CodeRows : LetterRows };

    private int LastRowIndex => Math.Min(_letterColumn / 4, 2);

    private void MoveLetter(int across, int down)
    {
        Blip();
        _letterRow = Wrap(_letterRow + down, LetterRows.Length + 1);
        _letterColumn = _letterRow < LetterRows.Length || across == 0
            ? Wrap(_letterColumn + across, 10)
            : Wrap(LastRowIndex + across, 3) * 4;
    }

    private bool PointAtLetter(Vector2 point)
    {
        var row = (int)Math.Floor((point.Y - LetterY + 4) / LetterStep);
        var column = (int)Math.Floor((point.X - LetterX) / LetterStep);

        if (!_letters || row < 0 || row > LetterRows.Length || column is < 0 or > 9)
        {
            return false;
        }

        if (row == LetterRows.Length)
        {
            column = Math.Min((int)(point.X - LetterX) * 3 / 160, 2) * 4;
        }

        (_letterRow, _letterColumn) = (row, column);
        return true;
    }

    private void HandleTyping(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventKey { Pressed: true } key:
                switch (key.Keycode)
                {
                    case Key.Escape: LeaveTyping(); break;
                    case Key.Enter or Key.KpEnter: FinishTyping(); break;
                    case Key.Backspace: DeleteCharacter(); break;
                    case Key.Up: MoveLetter(0, -1); break;
                    case Key.Down: MoveLetter(0, 1); break;
                    case Key.Left: MoveLetter(-1, 0); break;
                    case Key.Right: MoveLetter(1, 0); break;

                    case Key.V when key.CtrlPressed:
                        foreach (var c in DisplayServer.ClipboardGet().Trim())
                        {
                            TypeCharacter(c);
                        }

                        break;

                    default:
                        if (key.Unicode is > 31 and < 127)
                        {
                            TypeCharacter((char)key.Unicode);
                        }

                        break;
                }

                break;

            case InputEventJoypadButton { Pressed: true } button:
                if (ReadPadDirection() != "" && !_settings.Matches("ui_accept", button) && !_settings.Matches("ui_back", button))
                {
                    break;
                }

                if (button.ButtonIndex == JoyButton.Start) FinishTyping();
                else if (button.ButtonIndex == JoyButton.X) DeleteCharacter();
                else if (_settings.Matches("ui_accept", button)) PressLetter();
                else if (_settings.Matches("ui_back", button)) LeaveTyping();
                break;

            case InputEventMouseMotion motion:
                PointAtLetter(motion.Position);
                break;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click when PointAtLetter(click.Position):
                Blip();
                PressLetter();
                break;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }:
                LeaveTyping();
                break;
        }
    }

    /// <summary>These have little room, so longer words become signs.</summary>
    private static string LastRowText(string english)
    {
        return Language.T(english) is { Length: <= 6 } text ? text : english switch { "SPACE" => "_", "DELETE" => "←", "SHIFT" => "↑", _ => "OK" };
    }

    private void DrawTyping(Rect2 view)
    {
        var cursor = Time.GetTicksMsec() / 400 % 2 == 0 ? "_" : " ";

        if (Chatting)
        {
            // A line at the bottom, so the game can still be seen
            DrawRect(new Rect2(view.Position.X, 206, view.Size.X, 14), new Color(0, 0, 0, 0.75f));
            var say = Language.T("SAY: {0}").Replace("{0}", "");
            var room = (int)(view.Size.X - 16) / 8 - say.Length - 1;
            _font.Draw(this, say + (_typed.Length > room ? _typed[^room..] : _typed) + cursor, new Vector2(view.Position.X + 8, 209), TextColor, 1, true);
        }
        else
        {
            DrawPanel(Panel);
            DrawCentered(_typingTitle, 40, SelectedColor);
            var text = _typingHidden ? new string('*', _typed.Length) : _typed;
            text = (text.Length > 24 ? text[^24..] : text) + cursor;
            _font.Draw(this, text, new Vector2((256 - _font.TextWidth(text, 1, true)) / 2, 64), TextColor, 1, true);
        }

        if (!_letters)
        {
            return;
        }

        if (Chatting)
        {
            DrawRect(new Rect2(LetterX - 8, LetterY - 10, 176, 92), new Color(0, 0, 0, _behind == null ? 0.75f : 0.95f));
        }

        for (var row = 0; row < LetterRows.Length; row++)
        {
            for (var column = 0; column < 10; column++)
            {
                var selected = row == _letterRow && column == _letterColumn;
                _font.Draw(this, Rows[row][column].ToString(), new Vector2(LetterX + 4 + (column * LetterStep), LetterY + (row * LetterStep)), selected ? SelectedColor : TextColor, 1, true);
            }
        }

        for (var i = 0; i < 3; i++)
        {
            var selected = _letterRow == LetterRows.Length && LastRowIndex == i;
            DrawText(LastRowText((_typingExact ? ExactLastRow : LastRow)[i]), new Vector2(LetterX + 4 + (i * 56), LetterY + (LetterRows.Length * LetterStep)), selected ? SelectedColor : TextColor);
        }

        if (!Chatting)
        {
            DrawNote("TYPE, OR CHOOSE LETTERS", 201, DimColor);
        }
    }

    /// <summary>Who came and went, and what they said.</summary>
    private void DrawChat(Rect2 view)
    {
        var y = Chatting ? 194 : 208;
        var letters = (int)(view.Size.X - 20) / 8;
        var most = IsOpen ? 3 : 5; // more would cover a menu

        for (var i = Net.Lines.Count - 1; i >= Math.Max(0, Net.Lines.Count - most); i--)
        {
            var line = Net.Lines[i];

            if (!Chatting && !Net.Shown(line))
            {
                break;
            }

            if (!_letters || !Chatting)
            {
                foreach (var part in Language.Wrapped(line.Text, letters).AsEnumerable().Reverse())
                {
                    DrawRect(new Rect2(view.Position.X + 6, y - 2, _font.TextWidth(part, 1, true) + 4, 12), new Color(0, 0, 0, 0.6f));
                    _font.Draw(this, part, new Vector2(view.Position.X + 9, y + 1), ShadowColor, 1, true);
                    _font.Draw(this, part, new Vector2(view.Position.X + 8, y), line.Color, 1, true);
                    y -= 12;
                }
            }
        }
    }
}
