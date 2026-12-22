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

        var corner = new Vector2(_main.NesLeft - Position.X, 0);

        foreach (var picture in _main.Notes.OfType<Picture>())
        {
            DrawPicture(picture, corner);
        }

        foreach (var points in _main.Notes.OfType<Points>())
        {
            DrawText(points.Text, corner + new Vector2(points.X + 8 - (_font.TextWidth(points.Text) / 2), points.Y - 8), Colors.White);
        }

        if (extras.Betting is var (bet, coins))
        {
            DrawCentered($"BET {bet} OF {coins}", 154, SelectedColor);
            DrawCentered("UP OR DOWN", 166, TextColor);
        }
    }

    private void DrawPicture(Picture picture, Vector2 corner)
    {
        var texture = PixelArt.Get(picture.Name, _settings.VisualStyle);
        var size = texture.GetSize();
        var color = picture.Flash && Engine.GetFramesDrawn() / 3 % 2 == 0 ? new Color(1, 0.4f, 0.4f) : Colors.White;

        // A size below zero turns the picture around.
        var place = new Rect2(corner + new Vector2(picture.X, picture.Y), new Vector2(picture.Flip ? -size.X : size.X, picture.Down ? -size.Y : size.Y));
        DrawTextureRect(texture, place, false, color);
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
            var score = (extras.InChallenge ? extras.Score.Current : extras.Score.Total).ToString("0000000");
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
