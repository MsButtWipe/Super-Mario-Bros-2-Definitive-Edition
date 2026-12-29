using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// Asks the player for their own ROM when none is found, or brings it from
/// another device of theirs. The game's own pictures and letters come from the
/// ROM, so this screen has the stage of All-Stars and letters made for it.
/// </summary>
public partial class RomPrompt : CanvasLayer
{
    // Of the stage, in its pixels
    private const int HeadingTop = 52, LineTop = 63, TextTop = 70, LineHeight = 10, RowsBottom = 216, MostRow = 24, Gap = 4;
    private const int TextLetters = 30, RowWide = 148;
    private const double Thanks = 2; // seconds

    private static readonly Color Gold = new("ffd84a"), Red = new("ff5a4a"), Green = new("5aff6a");

    private readonly List<Control> _rows = new();
    private RomStage _stage;
    private RomPromptSound _sound;
    private Control _page;
    private Label _heading, _text;
    private string _said;
    private LineEdit _name, _password;
    private bool _looking, _done, _quiet;
    private int _step; // an answer that comes after the page was left doesn't count

    public Styles Looks { get; init; }
    public Action<float[]> Heard { get; init; }
    public GameSettings Settings { get; init; }
    public Accounts Accounts { get; init; }
    public ImportTransfer Transfer { get; init; }
    public NearbyCopy Nearby { get; init; }

    public event Action<string> Chosen;
    public event Action Again;

    /// <summary>A copy came from another device.</summary>
    public event Action<byte[]> Got;

    // iPhones have no window for choosing a file that games can use.
    private static readonly bool ByFolder = OS.GetName() == "iOS";

    public override void _Ready()
    {
        var window = GetWindow();
        window.ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems;
        window.ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
        window.ContentScaleStretch = Window.ContentScaleStretchEnum.Fractional;
        window.ContentScaleSize = new Vector2I(320, RomStage.Tall);

        var background = new ColorRect { Color = Colors.Black };
        background.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(background);

        _stage = new RomStage(Looks.Pack(Styles.AllStars)) { Theme = MakeTheme() };
        AddChild(_stage);

        if (Looks.Rom(Styles.AllStars) is { } sounds)
        {
            _sound = new RomPromptSound(sounds, Settings) { Heard = Heard };
            AddChild(_sound);
        }

        window.FilesDropped += OnFilesDropped;
        Nearby.Arrived += OnArrived;
        ShowStart();
    }

    public override void _ExitTree()
    {
        GetWindow().FilesDropped -= OnFilesDropped;
        Nearby.Arrived -= OnArrived;
        Nearby.Stop();
    }

    public override void _Process(double delta)
    {
        if (_looking && Nearby.Size > 0)
        {
            Say(Language.T("COPYING... {0}%").Replace("{0}", Nearby.Percent.ToString()), Colors.White);
        }

        var window = GetWindow();
        var view = window.GetVisibleRect().Size;
        var focused = window.GuiGetFocusOwner();
        _stage.Chosen = focused is Button ? focused : null;
        _stage.Lit = _done ? 4 : Math.Max(0, _rows.IndexOf(focused));

        // Up, so that a phone's keyboard doesn't cover what is typed
        var top = Math.Max(0, (view.Y - RomStage.Tall) / 2);

        if (Touch.Phone && focused is LineEdit)
        {
            var keyboard = DisplayServer.VirtualKeyboardGetHeight() / Math.Max(window.GetFinalTransform().Scale.Y, 0.01f);
            top = Math.Min(top, view.Y - keyboard - Gap - _page.Position.Y - focused.Position.Y - focused.Size.Y);
        }

        _stage.Position = new Vector2(0, MathF.Round(top));
        _stage.Size = new Vector2(view.X, RomStage.Tall);
        _page.Position = new Vector2(MathF.Round((view.X - RomStage.Opening) / 2), 0);
    }

    // --- Pages ---------------------------------------------------------------

    private static Theme MakeTheme()
    {
        static StyleBoxFlat Box(Color border, bool filled)
        {
            var box = new StyleBoxFlat { BgColor = Colors.Black, DrawCenter = filled, BorderColor = border, AntiAliasing = false };
            box.SetBorderWidthAll(1);
            box.SetContentMarginAll(1);
            return box;
        }

        var theme = new Theme { DefaultFont = new NesFont(null).ForControls(), DefaultFontSize = 8 };

        foreach (var kind in new[] { "Button", "LineEdit" })
        {
            foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "read_only" })
            {
                theme.SetStylebox(state, kind, Box(state is "disabled" or "read_only" ? Colors.DimGray : Colors.White, true));
            }

            theme.SetStylebox("focus", kind, Box(Gold, false));
        }

        foreach (var state in new[] { "font_focus_color", "font_pressed_color", "font_hover_pressed_color" })
        {
            theme.SetColor(state, "Button", Gold);
        }

        theme.SetColor("font_color", "Button", Colors.White);
        theme.SetColor("font_hover_color", "Button", Colors.White);
        theme.SetColor("font_disabled_color", "Button", Colors.DimGray);
        theme.SetColor("font_color", "LineEdit", Colors.White);
        theme.SetColor("font_placeholder_color", "LineEdit", Colors.Gray);
        theme.SetColor("caret_color", "LineEdit", Gold);
        theme.SetConstant("line_spacing", "Label", LineHeight - 8);
        return theme;
    }

    private void StartPage(string text)
    {
        _step++;
        _looking = false;
        Nearby.Stop();
        _page?.QueueFree();
        _rows.Clear();

        _page = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Size = new Vector2(RomStage.Opening, RomStage.Tall) };
        _stage.AddChild(_page);
        _page.AddChild(_heading = Text(Language.T("VERIFICATION REQUIRED!"), HeadingTop));
        _page.AddChild(new ColorRect { Position = new Vector2(4, LineTop), Size = new Vector2(RomStage.Opening - 8, 1) });
        _page.AddChild(_text = Text("", TextTop));
        _said = Paragraphs(text);
        Say(_said, Colors.White);
    }

    /// <summary>Puts the buttons below the text, as big as they can be.</summary>
    private void EndPage()
    {
        // An answer takes the place of the text, and can be longer.
        var lines = Math.Max(5, _said.Count(c => c == '\n') + 1);
        var top = TextTop + (lines * LineHeight) + 2;
        var high = Math.Min(MostRow, ((RowsBottom - top + Gap) / _rows.Count) - Gap);
        top += (RowsBottom - top - (_rows.Count * (high + Gap)) + Gap) / 2;

        foreach (var row in _rows)
        {
            row.Position = new Vector2((RomStage.Opening - RowWide) / 2, top);
            row.Size = new Vector2(RowWide, high);
            top += high + Gap;
        }

        // From the last on to the first, and only up and down
        for (var i = 0; i < _rows.Count; i++)
        {
            var (row, before, after) = (_rows[i], _rows[(i + _rows.Count - 1) % _rows.Count], _rows[(i + 1) % _rows.Count]);
            row.FocusNeighborTop = row.FocusPrevious = row.GetPathTo(before);
            row.FocusNeighborBottom = row.FocusNext = row.GetPathTo(after);
            row.FocusNeighborLeft = row.FocusNeighborRight = row.GetPathTo(row);
        }

        Focus();
    }

    private void Focus()
    {
        // A field would open a phone's keyboard.
        if (_rows.Find(row => !Touch.Phone || row is Button) is { } first)
        {
            _quiet = true;
            first.GrabFocus();
            _quiet = false;
        }
    }

    private void AddRow(Control row)
    {
        row.FocusEntered += () =>
        {
            if (!_quiet)
            {
                _sound?.Move();
            }
        };
        _rows.Add(row);
        _page.AddChild(row);
    }

    private Button AddButton(string text, Action action)
    {
        var button = new Button { Text = Language.T(text), ClipText = true };
        button.Pressed += action;
        button.MouseEntered += () =>
        {
            if (!button.Disabled)
            {
                button.GrabFocus();
            }
        };
        AddRow(button);
        return button;
    }

    private void AddLanguages()
    {
        var button = AddButton("", () => Change(1));
        button.Text = "< " + Language.Names[Language.Now] + " >";
        button.GuiInput += input =>
        {
            var by = input.IsActionPressed("ui_left") ? -1 : input.IsActionPressed("ui_right") ? 1 : 0;

            if (by != 0)
            {
                button.AcceptEvent();
                Change(by);
            }
        };

        void Change(int by)
        {
            var language = (Language.Now + by + Language.Names.Length) % Language.Names.Length;
            Settings["game/lang"] = language;
            Settings.Save();
            Language.Use(language);
            ShowStart();
            _rows[^1].GrabFocus();
        }
    }

    private LineEdit AddField(string text, int length, bool secret)
    {
        var field = new LineEdit
        {
            PlaceholderText = Language.T(text), MaxLength = length, Secret = secret, SecretCharacter = "*", Alignment = HorizontalAlignment.Center, ContextMenuEnabled = false,
            VirtualKeyboardType = secret ? LineEdit.VirtualKeyboardTypeEnum.Password : LineEdit.VirtualKeyboardTypeEnum.Default,
        };
        AddRow(field);

        // Up and down leave it even while something is typed.
        field.GuiInput += input =>
        {
            var next = input.IsActionPressed("ui_up") ? field.FocusNeighborTop : input.IsActionPressed("ui_down") ? field.FocusNeighborBottom : null;

            if (next != null)
            {
                field.AcceptEvent();
                field.GetNode<Control>(next).GrabFocus();
            }
        };

        if (!Touch.Phone)
        {
            field.FocusEntered += () => field.CallDeferred(LineEdit.MethodName.Edit, false); // ready to type in
        }

        return field;
    }

    /// <summary>In the chosen language, and in lines that fit.</summary>
    private static string Paragraphs(string text)
    {
        return string.Join('\n', text.Split('\n').SelectMany(line => Language.Wrapped(Language.T(line), TextLetters)));
    }

    private static Label Text(string text, int top)
    {
        return new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, Position = new Vector2(0, top), Size = new Vector2(RomStage.Opening, 8) };
    }

    private void Say(string text, Color color)
    {
        _text.Text = text;
        _text.AddThemeColorOverride("font_color", color);
    }

    /// <summary>The ROM is there. Goes on after a moment.</summary>
    public void Thank(Action then)
    {
        StartPage("");
        _heading.Text = Language.T("ROM VERIFIED! THANK YOU!");
        _heading.AddThemeColorOverride("font_color", Green);
        _done = true;
        _sound?.Accept();
        GetTree().CreateTimer(Thanks).Timeout += then;
    }

    private void ShowStart()
    {
        StartPage(ByFolder
            ? "TO PLAY, PUT YOUR OWN SUPER MARIO BROS. 2 (USA) NES ROM IN THIS GAME'S FOLDER. IT IS IN THE FILES APP, UNDER ON MY IPHONE OR ON MY IPAD."
            : "TO PLAY, CHOOSE YOUR OWN SUPER MARIO BROS. 2 (USA) NES ROM." + (Touch.Phone ? "" : "\nYOU CAN ALSO DROP THE FILE ONTO THIS WINDOW."));
        AddButton(ByFolder ? "LOOK AGAIN" : "CHOOSE ROM...", ByFolder ? () => Again?.Invoke() : Browse);
        AddButton("OTHER DEVICES", ShowDevices);
        AddLanguages();
        EndPage();
    }

    private void ShowDevices()
    {
        if (!Accounts.SignedIn)
        {
            StartPage("DO YOU ALREADY PLAY ON ANOTHER DEVICE? LOG IN TO THE BUTT WIPE ACCOUNT YOU USE THERE TO BRING YOUR ROM HERE.");
            _name = AddField("NAME", 16, false);
            _password = AddField("PASSWORD", 64, true);
            _name.TextSubmitted += _ => _password.GrabFocus();
            _password.TextSubmitted += _ => LogIn();
            AddButton("LOG IN", LogIn);
            AddButton("BACK", ShowStart);
            EndPage();
            return;
        }

        StartPage(Transfer.Imported
            ? "YOUR OTHER DEVICE HAS THE ROM. GET IT OVER THE SAME WI-FI, OR FROM THE GOOGLE DRIVE YOU LINKED THERE."
            : "THIS ACCOUNT HAS NO ROM ON ANOTHER DEVICE YET. IF YOUR OTHER DEVICE HAS IT, LOG IN THERE TOO.");

        if (Transfer.Linked)
        {
            AddButton("FROM GOOGLE DRIVE", FromDrive);
        }

        AddButton("SAME WI-FI", FromWifi);
        AddButton("LOG OUT", () => Do(async () => { await Accounts.LogOut(); return ""; }, ShowDevices));
        AddButton("BACK", ShowStart);
        EndPage();
    }

    /// <summary>Waits for something. Nothing else happens if the page is left before.</summary>
    private async void Do(Func<Task<string>> work, Action then)
    {
        var step = _step;
        SetWaiting(true);
        string error;

        try
        {
            error = await work();
        }
        catch (Exception e)
        {
            GD.PushWarning("Other devices: " + e.GetType().Name);
            error = "server_error";
        }

        if (!IsInstanceValid(this) || !IsInsideTree() || step != _step)
        {
            return;
        }

        SetWaiting(false);

        if (error == "")
        {
            then();
        }
        else
        {
            ShowProblem(ErrorText(error));
        }
    }

    private void SetWaiting(bool waiting)
    {
        Say(waiting ? Language.T("PLEASE WAIT...") : _said, Colors.White);

        foreach (var button in _rows.OfType<Button>())
        {
            button.Disabled = waiting && button.Text != Language.T("BACK");
        }
    }

    private void LogIn()
    {
        var (name, password) = (_name.Text.Trim(), _password.Text);

        if (name == "" || password == "")
        {
            ShowProblem("ENTER YOUR NAME AND PASSWORD.");
            return;
        }

        Do(async () =>
        {
            var error = await Accounts.LogIn(name, password);
            return error != "" ? error : await Transfer.Refresh();
        }, () =>
        {
            ShowDevices();

            if (Transfer.Linked)
            {
                FromDrive();
            }
        });
    }

    private void FromDrive()
    {
        byte[] copy = null;
        Do(async () =>
        {
            (copy, var error) = await Transfer.GetCopy();
            return error;
        }, () => Got?.Invoke(copy));
    }

    private void FromWifi() => Do(Transfer.Refresh, () =>
    {
        StartPage("LOOKING FOR YOUR OTHER DEVICE... OPEN THE GAME THERE AND CHOOSE EXTRAS, ACCOUNT, OTHER DEVICES, SEND OVER WI-FI.");
        AddButton("CANCEL", ShowDevices);
        EndPage();

        if (Nearby.LookFor(Transfer.PairKey))
        {
            _looking = true;
        }
        else
        {
            ShowDevices();
            ShowProblem("THIS NETWORK CAN'T BE USED. CHECK YOUR WI-FI, THEN TRY AGAIN.");
        }
    });

    private void OnArrived(byte[] copy)
    {
        ShowDevices();

        if (ImportTransfer.IsPlayable(copy))
        {
            Got?.Invoke(copy);
        }
        else
        {
            ShowProblem("THE COPY ARRIVED DAMAGED. TRY AGAIN.");
        }
    }

    private static string ErrorText(string error) => error switch
    {
        "offline" => "CAN'T REACH THE SERVER. CHECK YOUR CONNECTION.",
        "wrong_login" or "bad_username" => "WRONG NAME OR PASSWORD.",
        "signed_out" => "YOU WERE SIGNED OUT. LOG IN AGAIN.",
        "too_many_attempts" => "TOO MANY TRIES. WAIT A WHILE, THEN TRY AGAIN.",
        "not_in_drive" => "THERE IS NO COPY IN YOUR GOOGLE DRIVE. USE THE SAME WI-FI OR YOUR OWN FILE.",
        "drive_not_linked" => "GOOGLE DRIVE ISN'T LINKED ANYMORE. USE THE SAME WI-FI OR YOUR OWN FILE.",
        "drive_offline" => "CAN'T REACH GOOGLE DRIVE. TRY AGAIN LATER.",
        "drive_refused" => "GOOGLE DRIVE REFUSED.",
        _ => "SOMETHING WENT WRONG ON THE SERVER. TRY AGAIN LATER.",
    };

    public void ShowProblem(string text)
    {
        Say(Paragraphs(text), Red);
        _sound?.Refuse();

        if (GetWindow().GuiGetFocusOwner() == null)
        {
            Focus();
        }
    }

    // --- The player's own file -----------------------------------------------

    private void OnFilesDropped(string[] files)
    {
        if (!_done)
        {
            Choose(files[0]);
        }
    }

    private void Choose(string path)
    {
        if (path.GetExtension().ToLowerInvariant() is "zip" or "7Z" or "rar" or "gz")
        {
            ShowProblem("THAT FILE IS PACKED. UNPACK IT FIRST, THEN CHOOSE THE ROM.");
            return;
        }

        Chosen?.Invoke(path);
    }

    private void Browse()
    {
        if (WebPage.Is)
        {
            WebPage.Choose(".nes", (_, file) => Got?.Invoke(file));
            return;
        }

        var dialog = new FileDialog
        {
            Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenFile,
            UseNativeDialog = true,
            // Android doesn't know .nes files, and would show them grey.
            Filters = Touch.Phone ? Array.Empty<string>() : new[] { "*.nes ; NES ROM" },
            Title = Language.T("Choose your Super Mario Bros. 2 ROM"),
        };

        dialog.FileSelected += path => { dialog.QueueFree(); Choose(path); };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(700, 420));
    }
}
