using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>The menu's pages for playing online, and for entering text with any device.</summary>
public partial class MenuOverlay
{
    private static readonly string[] LetterRows = { "ABCDEFGHIJ", "KLMNOPQRST", "UVWXYZ0123", "456789.-!?" };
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
    private string _localAddress;

    /// <summary>Writing a message: the game goes on meanwhile.</summary>
    public bool Chatting => IsOpen && _root == Page.Text;

    private Online Net => _main.Online;

    private List<MenuItem> OnlineItems()
    {
        if (Net.Connected)
        {
            return new List<MenuItem>
            {
                Item("PLAY GAME", () => { _erasing = false; GoTo(Page.Files); }),
                Item("DISCONNECT", () => { Net.Leave(); GoTo(Page.Online); }),
                Item("BACK", Back),
            };
        }

        if (Net.Active)
        {
            return new List<MenuItem> { Item("CANCEL", () => { Net.Leave(); GoTo(Page.Online); }) };
        }

        return new List<MenuItem>
        {
            Item("HOST GAME", () => { _localAddress = null; Net.Host(); }, "OTHERS JOIN YOU"),
            Item("JOIN GAME", JoinOnline, "PLAY WITH A HOST"),
            TextItem("NAME", () => _settings.OnlineName, Online.NameLength, t => _settings.OnlineName = Online.Clean(t, Online.NameLength)),
            TextItem("IP", () => _settings.OnlineAddress, 40, t => _settings.OnlineAddress = t.Trim().ToLowerInvariant(), "THE HOST'S ADDRESS"),
            TextItem("PORT", () => _settings.OnlinePort.ToString(), 5, SetPort, "THE SAME FOR EVERYBODY"),
            Item("BACK", Back),
        };
    }

    private MenuItem TextItem(string label, Func<string> value, int length, Action<string> set, string help = "")
    {
        return new MenuItem
        {
            Label = label,
            Help = help,
            Value = value,
            Field = true,
            Activate = () => Type(label, value(), length, text => { set(text); _settings.Save(); }),
        };
    }

    private void SetPort(string text)
    {
        if (int.TryParse(text, out var port) && port is >= 1024 and <= 65535)
        {
            _settings.OnlinePort = port;
        }
        else
        {
            ShowMessage("PORTS ARE 1024 TO 65535");
        }
    }

    private void JoinOnline()
    {
        if (_settings.OnlineAddress == "")
        {
            ShowMessage("ENTER THE HOST'S IP FIRST");
            return;
        }

        Net.Join();

        if (Net.Active)
        {
            GoTo(Page.Online);
        }
    }

    /// <summary>The connection was made or lost while its page is open.</summary>
    public void RefreshOnline()
    {
        if (IsOpen && _page == Page.Online)
        {
            GoTo(Page.Online);
        }
    }

    private void DrawOnline()
    {
        DrawCentered("ONLINE", 54, SelectedColor);
        DrawList();

        if (Net.Connected)
        {
            var names = Net.Others.Select(o => o.Name).ToList();
            DrawCentered(names.Count == 0 ? "NOBODY ELSE YET" : "WITH " + Shorten(string.Join(", ", names), 15), 124, DimColor);
            DrawCentered(Net.Hosting ? "YOUR LOCAL IP" : "", 138, DimColor);
            DrawCentered(Net.Hosting ? _localAddress ??= Online.LocalAddress() : "", 148, TextColor);
        }
        else if (Net.Active)
        {
            DrawCentered("CONNECTING...", 100, DimColor);
        }
    }

    // --- Entering text -------------------------------------------------------

    private void Type(string title, string text, int length, Action<string> done)
    {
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
        Open(Page.Text);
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
    }

    private void LeaveTyping()
    {
        if (_root == Page.Text)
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

    private string[] Rows => _letterSet switch { 1 => SmallLetterRows, 2 => SymbolRows, _ => LetterRows };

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

    private void DrawTyping(Rect2 view)
    {
        var cursor = Time.GetTicksMsec() / 400 % 2 == 0 ? "_" : " ";

        if (Chatting)
        {
            // A line at the bottom, so the game can still be seen
            DrawRect(new Rect2(view.Position.X, 206, view.Size.X, 14), new Color(0, 0, 0, 0.75f));
            DrawText("SAY: " + _typed + cursor, new Vector2(view.Position.X + 8, 209), TextColor);
        }
        else
        {
            DrawPanel(Panel);
            DrawCentered(_typingTitle, 40, SelectedColor);
            var text = _typingHidden ? new string('*', _typed.Length) : _typed;
            text = (text.Length > 24 ? text[^24..] : text) + cursor;
            _font.Draw(this, text, new Vector2(CenterX(text), 64), TextColor, 1, true);
        }

        if (!_letters)
        {
            return;
        }

        if (Chatting)
        {
            DrawRect(new Rect2(LetterX - 8, LetterY - 10, 176, 92), new Color(0, 0, 0, 0.75f));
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
            DrawText((_typingExact ? ExactLastRow : LastRow)[i], new Vector2(LetterX + 4 + (i * 56), LetterY + (LetterRows.Length * LetterStep)), selected ? SelectedColor : TextColor);
        }

        if (!Chatting)
        {
            DrawCentered("TYPE, OR CHOOSE LETTERS", 206, DimColor);
        }
    }

    /// <summary>Who came and went, and what they said.</summary>
    private void DrawChat(Rect2 view)
    {
        var y = Chatting ? 194 : 208;

        for (var i = Net.Lines.Count - 1; i >= 0; i--)
        {
            var line = Net.Lines[i];

            if (!Chatting && !Net.Shown(line))
            {
                break;
            }

            if (!_letters || !Chatting)
            {
                var width = _font.TextWidth(line.Text);
                DrawRect(new Rect2(view.Position.X + 6, y - 2, width + 4, 12), new Color(0, 0, 0, 0.6f));
                DrawText(line.Text, new Vector2(view.Position.X + 8, y), line.Color);
                y -= 12;
            }
        }
    }
}
