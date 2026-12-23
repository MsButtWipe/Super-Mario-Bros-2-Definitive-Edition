using Godot;
using System;

namespace Smb2Godot;

/// <summary>
/// Lets the touch buttons use the whole screen when the game's picture is
/// narrower. Nothing in the game itself can draw on the black bars, and phones
/// can only show one picture per frame. So the game's picture, unchanged, and
/// the buttons on top of it are put into one picture as large as the screen,
/// and that is shown instead. The same as ScreenEdges.gd in Super Mario Bros.
/// Definitive Edition, so change both together.
/// </summary>
public partial class ScreenEdges : SubViewport
{
    private readonly CanvasItemMaterial _blend = new() { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha }; // see-through was already darkened once
    private Rid _screen, _canvas, _picture, _buttons;

    public bool Active { get; private set; }

    /// <summary>The whole screen, in the game's own units. The game's picture starts at 0, 0.</summary>
    public Rect2 Area { get; private set; }

    public ScreenEdges()
    {
        Name = "ScreenEdges";
        TransparentBg = true;
        Disable3D = true;
        GuiDisableInput = true;
        Size2DOverrideStretch = true;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        CanvasItemDefaultTextureFilter = DefaultCanvasItemTextureFilter.Nearest;
    }

    /// <summary>Whether the screen has black bars, and how large it is in the game's units.</summary>
    public bool Measure(Window window)
    {
        var toScreen = window.GetFinalTransform();
        var unit = toScreen.Scale;

        if (unit.X <= 0 || unit.Y <= 0)
        {
            return false;
        }

        Area = new Rect2(-toScreen.Origin / unit, (Vector2)window.Size / unit);
        var bars = Area.Size - window.GetVisibleRect().Size;
        return bars.X > 2 || bars.Y > 2;
    }

    public void Start(Window window)
    {
        Active = true;
        _screen = RenderingServer.ViewportCreate();
        _canvas = RenderingServer.CanvasCreate();
        _picture = RenderingServer.CanvasItemCreate();
        _buttons = RenderingServer.CanvasItemCreate();
        RenderingServer.ViewportSetDisable3D(_screen, true);
        RenderingServer.ViewportAttachCanvas(_screen, _canvas);
        RenderingServer.ViewportSetUpdateMode(_screen, RenderingServer.ViewportUpdateMode.Always);

        foreach (var item in new[] { _picture, _buttons })
        {
            RenderingServer.CanvasItemSetParent(item, _canvas);
            RenderingServer.CanvasItemSetDefaultTextureFilter(item, RenderingServer.CanvasItemTextureFilter.Nearest);
        }

        RenderingServer.CanvasItemSetMaterial(_buttons, _blend.GetRid());

        // Drawn after the game, or it would show the frame before.
        RenderingServer.ViewportSetParentViewport(window.GetViewportRid(), _screen);
        RenderingServer.ViewportSetActive(_screen, true);
        RenderTargetUpdateMode = UpdateMode.Always;
        RenderingServer.FramePreDraw += ShowFrame;
    }

    public void Stop(Window window)
    {
        Active = false;
        RenderingServer.FramePreDraw -= ShowFrame;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        RenderingServer.ViewportSetParentViewport(window.GetViewportRid(), new Rid());

        foreach (var part in new[] { _picture, _buttons, _canvas, _screen })
        {
            RenderingServer.FreeRid(part);
        }

        RenderingServer.ViewportAttachToScreen(window.GetViewportRid(), PlaceOfGame(window), (int)DisplayServer.MainWindowId);
    }

    private static Rect2 PlaceOfGame(Window window) => window.GetFinalTransform() * new Rect2(Vector2.Zero, window.GetVisibleRect().Size);

    /// <summary>
    /// Follows every change of the window. The engine shows the game by itself
    /// again after each one, so that is taken back every time.
    /// </summary>
    private void ShowFrame()
    {
        var window = GetTree().Root;
        var game = window.GetViewportRid();
        var whole = new Rect2(Vector2.Zero, window.Size);

        if (whole.Size.X < 2 || whole.Size.Y < 2)
        {
            return;
        }

        RenderingServer.ViewportAttachToScreen(game, new Rect2(), (int)DisplayServer.InvalidWindowId);
        RenderingServer.ViewportSetSize(_screen, window.Size.X, window.Size.Y);
        RenderingServer.ViewportAttachToScreen(_screen, whole, (int)DisplayServer.MainWindowId);
        RenderingServer.CanvasItemClear(_picture);
        RenderingServer.CanvasItemAddRect(_picture, whole, Colors.Black);
        RenderingServer.CanvasItemAddTextureRect(_picture, PlaceOfGame(window), RenderingServer.ViewportGetTexture(game));
        RenderingServer.CanvasItemClear(_buttons);
        RenderingServer.CanvasItemAddTextureRect(_buttons, whole, RenderingServer.ViewportGetTexture(GetViewportRid()));
    }

    /// <summary>The buttons are as fine as the rest of the picture.</summary>
    public void Fit(Window window)
    {
        var units = (Vector2I)Area.Size.Round();
        var wanted = window.ContentScaleMode == Window.ContentScaleModeEnum.CanvasItems ? window.Size : units;

        if (Size != wanted)
        {
            Size = wanted;
        }

        if (Size2DOverride != units)
        {
            Size2DOverride = units;
        }
    }

    /// <summary>What is on the screen, for test pictures.</summary>
    public Image Picture() => RenderingServer.Texture2DGet(RenderingServer.ViewportGetTexture(_screen));
}
