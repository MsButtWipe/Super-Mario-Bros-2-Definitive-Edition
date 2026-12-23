using Godot;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>What there is to get: achievements, and the modifiers for seeing every level.</summary>
public partial class MenuOverlay
{
    private const double NoticeLength = 4.5, NoticeSlide = 0.3;
    private const int NoticeLetters = 24;

    private readonly Queue<(string Title, string Text)> _notices = new();
    private double _noticeTime;

    private List<MenuItem> ModifierItems()
    {
        var items = Modifiers.Groups[_tab].Modifiers.Select(m => Choice(m.Label, "modifiers/" + m.Key, m.Help, m.Choices)).ToList();
        items.Add(Item("TURN EVERYTHING OFF", () =>
        {
            foreach (var modifier in Modifiers.Groups.SelectMany(g => g.Modifiers))
            {
                _settings["modifiers/" + modifier.Key] = 0;
            }

            _settings.Save();
            ShowMessage("EVERYTHING IS NORMAL AGAIN");
        }));
        return items;
    }

    private List<MenuItem> AchievementItems()
    {
        var all = _main.Achievements;

        return Achievements.All.Where(a => !a.Hidden || all.Has(a)).Select(a => new MenuItem
        {
            Label = all.Has(a) ? a.Title : "LOCKED",
            Value = () => all.Has(a) ? "GOT IT" : a.Needed > 1 ? $"{all.CountOf(a)}/{a.Needed}" : "",
            Help = a.Text,
        }).ToList();
    }

    public void ShowAchievements(Achievements.Achievement[] fresh)
    {
        // An old save file can have many at once.
        _notices.Enqueue(fresh.Length == 1 ? ("NEW ACHIEVEMENT!", fresh[0].Title) : ("NEW ACHIEVEMENTS!", $"{fresh.Length} MORE IN EXTRAS"));
    }

    public void ShowNotice(string title, string text) => _notices.Enqueue((title, text));

    /// <summary>Slides in at the top, and out again.</summary>
    private void DrawNotice(Rect2 view)
    {
        if (_noticeTime <= 0)
        {
            if (_notices.Count == 0)
            {
                return;
            }

            _noticeTime = NoticeLength;
            _shownNotice = _notices.Dequeue();
        }

        var lines = Wrapped(_shownNotice.Text, NoticeLetters);
        var height = 24 + (lines.Count * 10);
        var out_ = Mathf.Max(0, Mathf.Max(NoticeSlide - _noticeTime, NoticeSlide - (NoticeLength - _noticeTime))) / NoticeSlide;
        var top = Mathf.Round(view.Position.Y + 6 - (float)(out_ * (height + 8)));
        DrawPanel(new Rect2(24, top, 208, height));
        DrawCentered(_shownNotice.Title, (int)top + 7, SelectedColor);

        for (var i = 0; i < lines.Count; i++)
        {
            DrawCentered(lines[i], (int)top + 19 + (i * 10), TextColor);
        }
    }

    private (string Title, string Text) _shownNotice;
}
