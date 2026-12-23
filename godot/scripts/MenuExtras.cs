using Godot;
using System.Linq;

namespace Smb2Godot;

/// <summary>What the features from Super Mario Advance show over the game.</summary>
public partial class MenuOverlay
{
    private const int CoinSpacing = 15;

    /// <summary>A choice between the versions of the game.</summary>
    private MenuItem StyleChoice(string label, string key, string help)
    {
        return Choice(label, key, help, Styles.Names);
    }

    private void DrawExtras()
    {
        if (_main.Extras is not { } extras)
        {
            return;
        }

        foreach (var points in _main.Notes.OfType<Points>())
        {
            foreach (var (place, _) in _main.Places(points.X + 8, points.Y - 4))
            {
                DrawText(points.Text, SeenAt(place - new Vector2(Position.X, 0)) - new Vector2(_font.TextWidth(points.Text) / 2, 4), Colors.White);
            }
        }

        if (extras.Betting is var (bet, coins))
        {
            DrawCentered($"BET {bet} OF {coins}", 154, SelectedColor);
            DrawCentered("UP OR DOWN", 166, TextColor);
        }
    }

    /// <summary>Where something in the level is seen when a modifier turns it around.</summary>
    private Vector2 SeenAt(Vector2 place)
    {
        var across = new Vector2(Position.X, 0);
        return _main.SeenAt(place + across) - across;
    }

    private void DrawCounters(Extras extras, Rect2 view, float y)
    {
        var right = view.End.X - 8;

        if (extras.Hunt.Active)
        {
            var time = Levels.Time(extras.Hunt.Frames);
            DrawText(time, new Vector2(right - _font.TextWidth(time), y), TextColor);
            y += 12;
            DrawRow("egg", 2, extras.Hunt.Eggs, right, y);
            y += 20;
        }

        if (extras.Score.Active)
        {
            var score = (extras.InChallenge ? extras.Score.Current : extras.Score.Total).ToString(ModernHud ? "000000000" : "0000000");
            DrawText(score, new Vector2(right - _font.TextWidth(score), y), TextColor);
            y += 12;
        }

        if (extras.AceCoins.Active)
        {
            DrawRow("coin", AceCoins.PerLevel, extras.AceCoins.Found, right, y);
            y += 18;
        }

        if (extras.Score.Active && extras.Score.Combo > 1)
        {
            var combo = $"COMBO {extras.Score.Combo}";
            DrawText(combo, new Vector2(right - _font.TextWidth(combo), y), SelectedColor);
        }
    }

    /// <summary>Things to find: those still missing are faint.</summary>
    private void DrawRow(string name, int count, int found, float right, float y)
    {
        for (var i = 0; i < count; i++)
        {
            var at = new Vector2(right - ((count - i) * CoinSpacing), y);
            DrawTexture(PixelArt.Get(name, _settings.VisualStyle), at, new Color(1, 1, 1, (found & (1 << i)) != 0 ? 1 : 0.3f));
        }
    }
}
