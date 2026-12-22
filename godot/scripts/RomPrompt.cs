using Godot;
using System;

namespace Smb2Godot;

/// <summary>
/// Asks the player for their own ROM when none is found. The game's font comes
/// from the ROM, so this screen uses Godot's.
/// </summary>
public partial class RomPrompt : CanvasLayer
{
    private Label _problem;
    private Button _button;

    public event Action<string> Chosen;
    public event Action Again;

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

        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(center);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 18);
        center.AddChild(box);

        box.AddChild(Text("Super Mario Bros. 2 Definitive Edition", 30));
        box.AddChild(Text(ByFolder
            ? "To play, put your own Super Mario Bros. 2 (USA) NES ROM in this game's folder.\nIt is in the Files app, under On My iPhone or On My iPad."
            : "To play, choose your own Super Mario Bros. 2 (USA) NES ROM." + (Touch.Phone ? "" : "\nYou can also drop the file onto this window."), 18));

        _button = new Button { Text = ByFolder ? "Look again" : "Choose ROM...", SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        _button.AddThemeFontSizeOverride("font_size", 20);
        _button.Pressed += ByFolder ? () => Again?.Invoke() : Browse;
        box.AddChild(_button);

        _problem = Text(" ", 18);
        box.AddChild(_problem);

        _button.GrabFocus();
        window.FilesDropped += OnFilesDropped;
    }

    public override void _ExitTree()
    {
        GetWindow().FilesDropped -= OnFilesDropped;
    }

    private static Label Text(string text, int size)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    public void ShowProblem(string text)
    {
        _problem.Text = text;
        _button.GrabFocus();
    }

    private void OnFilesDropped(string[] files)
    {
        Chosen?.Invoke(files[0]);
    }

    private void Browse()
    {
        var dialog = new FileDialog
        {
            Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenFile,
            UseNativeDialog = true,
            // Android doesn't know .nes files, and would show them grey.
            Filters = Touch.Phone ? Array.Empty<string>() : new[] { "*.nes ; NES ROM" },
            Title = "Choose your Super Mario Bros. 2 ROM",
        };

        dialog.FileSelected += path => { dialog.QueueFree(); Chosen?.Invoke(path); };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(700, 420));
    }
}
