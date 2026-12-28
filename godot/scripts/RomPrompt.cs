using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// Asks the player for their own ROM when none is found, or brings it from
/// another device of theirs. The game's font comes from the ROM, so this
/// screen uses Godot's.
/// </summary>
public partial class RomPrompt : CanvasLayer
{
    private CenterContainer _center;
    private VBoxContainer _box;
    private Label _problem;
    private LineEdit _name, _password;
    private bool _looking;
    private int _step; // an answer that comes after the page was left doesn't count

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
        window.ContentScaleSize = new Vector2I(852, 480);

        var background = new ColorRect { Color = new Color("c61a00") };
        background.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(background);

        _center = new CenterContainer();
        _center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_center);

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
        if (_looking)
        {
            _problem.Text = Nearby.Size > 0 ? Language.T("Copying... {0}%").Replace("{0}", Nearby.Percent.ToString()) : " ";
        }

        // Up, so that a phone's keyboard doesn't cover what is typed
        var scale = GetWindow().GetFinalTransform().Scale.Y;
        _center.OffsetBottom = Touch.Phone ? -DisplayServer.VirtualKeyboardGetHeight() / Math.Max(scale, 0.01f) : 0;
    }

    // --- Pages ---------------------------------------------------------------

    private void StartPage(string text)
    {
        _step++;
        _looking = false;
        Nearby.Stop();
        _box?.QueueFree();

        _box = new VBoxContainer();
        _box.AddThemeConstantOverride("separation", 12);
        _center.AddChild(_box);
        _box.AddChild(Text("Super Mario Bros. 2 Definitive Edition", 30));
        _box.AddChild(Text(Paragraphs(text), 18));
    }

    private void EndPage()
    {
        _problem = Text(" ", 18);
        _box.AddChild(_problem);

        if (!Touch.Phone)
        {
            Focus();
        }
    }

    private void Focus()
    {
        foreach (var child in _box.GetChildren())
        {
            if (child is Button or LineEdit)
            {
                ((Control)child).GrabFocus();
                return;
            }
        }
    }

    private void AddButton(string text, Action action)
    {
        var button = new Button { Text = Language.T(text), CustomMinimumSize = new Vector2(300, 0), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        button.AddThemeFontSizeOverride("font_size", 20);
        button.Pressed += action;
        _box.AddChild(button);
    }

    private void AddLanguages()
    {
        var list = new OptionButton { CustomMinimumSize = new Vector2(300, 0), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, Alignment = HorizontalAlignment.Center };
        list.AddThemeFontSizeOverride("font_size", 20);

        foreach (var name in Language.Names)
        {
            list.AddItem(name);
        }

        list.Selected = Language.Now;
        list.ItemSelected += chosen =>
        {
            Settings["game/lang"] = (int)chosen;
            Settings.Save();
            Language.Use((int)chosen);
            ShowStart();
        };
        _box.AddChild(list);
    }

    private LineEdit AddField(string text, int length, bool secret)
    {
        var field = new LineEdit
        {
            PlaceholderText = Language.T(text), MaxLength = length, Secret = secret, CustomMinimumSize = new Vector2(300, 0), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            VirtualKeyboardType = secret ? LineEdit.VirtualKeyboardTypeEnum.Password : LineEdit.VirtualKeyboardTypeEnum.Default,
        };
        field.AddThemeFontSizeOverride("font_size", 20);
        _box.AddChild(field);
        return field;
    }

    /// <summary>In the chosen language, and in lines that fit.</summary>
    private static string Paragraphs(string text)
    {
        return string.Join('\n', text.Split('\n').SelectMany(line => Language.Wrapped(Language.T(line), Language.Now != 0 && line.Length > 0 && Language.T(line)[0] >= 0x3000 ? 40 : 70)));
    }

    private static Label Text(string text, int size)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    private void ShowStart()
    {
        StartPage(ByFolder
            ? "To play, put your own Super Mario Bros. 2 (USA) NES ROM in this game's folder. It is in the Files app, under On My iPhone or On My iPad."
            : "To play, choose your own Super Mario Bros. 2 (USA) NES ROM." + (Touch.Phone ? "" : "\nYou can also drop the file onto this window."));
        AddButton(ByFolder ? "Look again" : "Choose ROM...", ByFolder ? () => Again?.Invoke() : Browse);
        AddButton("Other devices", ShowDevices);
        AddLanguages();
        EndPage();
    }

    private void ShowDevices()
    {
        if (!Accounts.SignedIn)
        {
            StartPage("Do you already play on another device? Log in to the Butt Wipe Account you use there to bring your ROM here.");
            _name = AddField("Name", 16, false);
            _password = AddField("Password", 64, true);
            _name.TextSubmitted += _ => _password.GrabFocus();
            _password.TextSubmitted += _ => LogIn();
            AddButton("Log in", LogIn);
            AddButton("Back", ShowStart);
            EndPage();
            return;
        }

        StartPage(Transfer.Imported
            ? "Your other device has the ROM. Get it over the same Wi-Fi, or from the Google Drive you linked there."
            : "This account has no ROM on another device yet. If your other device has it, log in there too.");

        if (Transfer.Linked)
        {
            AddButton("From Google Drive", FromDrive);
        }

        AddButton("Same Wi-Fi", FromWifi);
        AddButton("Log out", () => Do(async () => { await Accounts.LogOut(); return ""; }, ShowDevices));
        AddButton("Back", ShowStart);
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
        _problem.Text = waiting ? Language.T("Please wait...") : " ";

        foreach (var child in _box.GetChildren())
        {
            if (child is Button button)
            {
                button.Disabled = waiting && button.Text != Language.T("Back");
            }
        }
    }

    private void LogIn()
    {
        var (name, password) = (_name.Text.Trim(), _password.Text);

        if (name == "" || password == "")
        {
            ShowProblem("Enter your name and password.");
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
        StartPage("Looking for your other device... Open the game there and choose Extras, Account, Other Devices, Send Over Wi-Fi.");
        AddButton("Cancel", ShowDevices);
        EndPage();

        if (Nearby.LookFor(Transfer.PairKey))
        {
            _looking = true;
        }
        else
        {
            ShowDevices();
            ShowProblem("This network can't be used. Check your Wi-Fi, then try again.");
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
            ShowProblem("The copy arrived damaged. Try again.");
        }
    }

    private static string ErrorText(string error) => error switch
    {
        "offline" => "Can't reach the server. Check your connection.",
        "wrong_login" or "bad_username" => "Wrong name or password.",
        "signed_out" => "You were signed out. Log in again.",
        "too_many_attempts" => "Too many tries. Wait a while, then try again.",
        "not_in_drive" => "There is no copy in your Google Drive. Use the same Wi-Fi or your own file.",
        "drive_not_linked" => "Google Drive isn't linked anymore. Use the same Wi-Fi or your own file.",
        "drive_offline" => "Can't reach Google Drive. Try again later.",
        "drive_refused" => "Google Drive refused.",
        _ => "Something went wrong on the server. Try again later.",
    };

    public void ShowProblem(string text)
    {
        _problem.Text = Paragraphs(text);

        if (!Touch.Phone)
        {
            Focus();
        }
    }

    // --- The player's own file -----------------------------------------------

    private void OnFilesDropped(string[] files)
    {
        Chosen?.Invoke(files[0]);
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

        dialog.FileSelected += path => { dialog.QueueFree(); Chosen?.Invoke(path); };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(700, 420));
    }
}
