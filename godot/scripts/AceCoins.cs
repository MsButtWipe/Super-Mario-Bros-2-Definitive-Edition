using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>Five red coins in each level, as in Super Mario Advance. All five are worth an extra life.</summary>
public sealed class AceCoins
{
    public const int PerLevel = 5;

    private const ushort SoundEffect2 = 0x0604;
    private const byte CoinSound = 0x04;

    // Places in the NES levels: area, page, row and column of each
    private static readonly string[] Classic =
    {
        "125b 212c 252f 2720 3029", "031f 0493 109a 1197 1222", "0222 0652 0716 0971 3423",
        "0254 042c 087f 13a5 217a", "1243 1368 205d 2171 2265", "104b 1265 1728 2162 3248",
        "216a 2261 349d 3591 4329", "033f 0930 106b 1228 1720", "1177 2395 3174 32ad 709e",
        "027b 0639 1058 1486 1896", "206a 234b 2412 2938 316d", "1144 31b9 3228 3392 4271",
        "0049 0245 1192 1456 1898", "105b 1278 159c 171c 1836", "1199 154b 213a 239a 4141",
        "03a4 077d 103d 1375 217b", "0173 11a1 1541 203b 2235", "116a 136f 249c 252a 2627",
        "1064 1478 1559 1617 2341", "1177 24a0 40ac 527a 7372",
    };

    private readonly Extras _game;

    public AceCoins(Extras game) => _game = game;

    /// <summary>The coins found in this level, a bit for each.</summary>
    public int Found { get; private set; }

    public bool Active => (_game.Kind == RunKind.ChallengeHunt || _game.On("gameplay/ace_coins")) && _game.Level < Classic.Length;

    public void NewLevel() => Found = 0;

    /// <summary>The coins of this area that are still there, from the corner of the NES screen.</summary>
    private IEnumerable<(int Number, int X, int Y)> Coins()
    {
        if (!Active || _game.InSubspace)
        {
            yield break;
        }

        if (_game.Layout.Rom is { } rom)
        {
            if (rom.Area(_game.Level, _game.Area) is not { } area)
            {
                yield break;
            }

            foreach (var (type, x, y) in area.Objects)
            {
                var number = type - AdvanceRom.FirstAceCoin;

                if (number is >= 0 and < PerLevel && (Found & (1 << number)) == 0)
                {
                    var (atX, atY) = _game.Horizontal ? _game.TilePlace(x >> 4, y, x & 15) : _game.TilePlace(y >> 4, y & 15, x);
                    yield return (number, atX, atY);
                }
            }

            yield break;
        }

        var places = Classic[_game.Level].Split(' ');

        for (var i = 0; i < places.Length; i++)
        {
            var place = Convert.ToInt32(places[i], 16);

            if (place >> 12 == _game.Area && (Found & (1 << i)) == 0)
            {
                var (x, y) = _game.TilePlace((place >> 8) & 15, (place >> 4) & 15, place & 15);
                yield return (i, x, y);
            }
        }
    }

    public void Tick()
    {
        foreach (var (number, x, y) in new List<(int, int, int)>(Coins()))
        {
            foreach (var (playerX, playerY) in _game.Players())
            {
                if (Math.Abs(playerX - x) < 13 && playerY + 30 > y && playerY + 6 < y + 16)
                {
                    Take(number, x, y);
                    break;
                }
            }
        }
    }

    private void Take(int number, int x, int y)
    {
        Found |= 1 << number;
        _game.Ram.Write(SoundEffect2, CoinSound);
        _game.Score.Add(1000, x, y);

        if (Found == (1 << PerLevel) - 1)
        {
            _game.OneUp();
        }
    }

    public void Draw()
    {
        // They bob a little, so they stand out from the level.
        var bob = (_game.Frame / 16 % 4) switch { 1 => 1, 3 => -1, _ => 0 };

        foreach (var (_, x, y) in Coins())
        {
            _game.Show(new Picture("coin", x + 1, y + bob));
        }
    }
}
