using Godot;
using System;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// The menus on phones and tablets, as in Super Mario Bros. Definitive
/// Edition: what a page says on one side, and its entries as big buttons on
/// the other. Which side is chosen in the Touch settings.
/// </summary>
public partial class MenuOverlay
{
    private const int ButtonHeight = 30, PauseButtonHeight = 24, ButtonGap = 5, LeastButtonHeight = 20;
    private const int ButtonsTop = 36, ButtonsMargin = 14;
    private const int LeastWidth = 112, MostWidth = 190;
    private const int PageWidth = 248; // the title screen, of which the outermost pixels are only its edge
    private const int Right = 1, Left = 2;

    /// <summary>The Touch settings want the player to drag the buttons.</summary>
    public event Action MoveButtons;

    /// <summary>Whether the Touch settings are open, so that every change shows right away.</summary>
    public bool ShowsTouch => IsOpen && _page == Page.Settings && Tabs[_tab] == "TOUCH";

    /// <summary>The settings are long to go through by tapping, so they get a D-pad.</summary>
    public bool NeedsPad => IsOpen && InTabs;

    /// <summary>Whether the entries of this page are buttons that are easy to tap.</summary>
    public bool HasBigButtons => IsOpen && (ShownPage is Page.Pause or Page.Character ? Touch.Wanted && _settings["touch/menu_side"] != 0 : ButtonsAt != 0);

    /// <summary>Whether the title menu has its buttons beside it, so that the whole title screen can be seen.</summary>
    public bool ShowsWholeTitle => IsOpen && AtTitle && ShownPage == Page.Title && HasWholeTitle && ButtonsAt != 0;

    private Vector2 Insets => _main.TouchControls.PictureInsets;

    private float ButtonsWidth
    {
        get
        {
            var room = ViewSize.X - PageWidth - ButtonsMargin - Insets.X - Insets.Y;
            return MathF.Floor(Math.Min(Math.Clamp(ViewSize.X * 0.36f, LeastWidth, MostWidth), room));
        }
    }

    /// <summary>The side with the buttons, or 0 for the normal list. On a narrow picture there is no room beside the page.</summary>
    private int ButtonsAt => Touch.Wanted && ButtonsWidth >= LeastWidth
        && ShownPage is not (Page.Pause or Page.Character or Page.Settings or Page.Modifiers or Page.Achievements or Page.Levels or Page.Text or Page.Credits or Page.Counts or Page.Players or Page.RaceDrawn or Page.BattleHow) ? _settings["touch/menu_side"] : 0;

    /// <summary>How far the rest of the page moves aside for the buttons.</summary>
    public float PageShift
    {
        get
        {
            var taken = ButtonsWidth + ButtonsMargin;
            var middle = ButtonsAt switch
            {
                Right => (Insets.X + ViewSize.X - taken - Insets.Y) / 2,
                Left => (Insets.X + taken + ViewSize.X - Insets.Y) / 2,
                _ => ViewSize.X / 2,
            };
            return !IsOpen || ButtonsAt == 0 ? 0 : MathF.Round(middle - Position.X - 128);
        }
    }

    private Rect2 BigButton(int index)
    {
        if (ShownPage is Page.Pause or Page.Character)
        {
            var all = (_items.Count * (PauseButtonHeight + ButtonGap)) - ButtonGap;
            return new Rect2(58, 128 - (all / 2) + (index * (PauseButtonHeight + ButtonGap)), 140, PauseButtonHeight);
        }

        var room = 240 - ButtonsTop - ButtonsMargin;
        var height = Math.Clamp(((room + ButtonGap) / Math.Max(1, _items.Count)) - ButtonGap, LeastButtonHeight, ButtonHeight);
        var top = ButtonsTop + ((room - (_items.Count * (height + ButtonGap)) + ButtonGap) / 2);
        var x = ButtonsAt == Right ? ViewSize.X - ButtonsMargin - Insets.Y - ButtonsWidth : ButtonsMargin + Insets.X;
        return new Rect2(x - Position.X, top + (index * (height + ButtonGap)), ButtonsWidth, height);
    }

    private void DrawBigButton(int index, string label)
    {
        var area = BigButton(index);
        var color = index == _selected ? SelectedColor : TextColor;
        var letters = (int)(area.Size.X - 4) / 8;
        DrawSetTransform(Vector2.Zero);
        DrawRect(area, color);
        DrawRect(area.Grow(-1), new Color(0.06f, 0.04f, 0.12f));

        // What doesn't fit on one line goes on two: a name, and what it is set to.
        var cut = label.Length > letters ? label.LastIndexOf(' ', letters) : -1;
        var lines = cut > 0 ? new[] { label[..cut].TrimEnd(), label[(cut + 1)..].TrimStart() } : new[] { label };
        var y = area.GetCenter().Y - (lines.Length * 5) + 1;

        foreach (var line in lines.Select(l => Fit(l, letters, index == _selected)))
        {
            DrawText(line, new Vector2(MathF.Round(area.GetCenter().X - (_font.TextWidth(line) / 2f)), MathF.Round(y)), color);
            y += 10;
        }

        DrawSetTransform(new Vector2(PageShift, 0));
    }

    /// <summary>A or B on the screen.</summary>
    public void ChooseByTouch(bool accept)
    {
        if (!IsOpen || _waiting)
        {
            return;
        }

        if (_rebinding)
        {
            _rebinding = accept;
        }
        else if (_page != Page.Text)
        {
            Run(accept ? "accept" : _page == Page.Title ? "" : "back");
        }
        else if (!accept)
        {
            DeleteCharacter();
        }
        else if (_letters)
        {
            Blip();
            PressLetter();
        }

        _letters |= _page == Page.Text;
    }
}
