using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// Five red coins in each level, as in Super Mario Advance. All five are worth an extra life.
/// </summary>
public sealed class AceCoins
{
    public const int PerLevel = 5;

    private const ushort SoundEffect2 = 0x0604;
    private const byte CoinSound = 0x04;
    private const int Height = 24;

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

    // In which order one comes to them, where that is another one. Their numbers stay, because saves have them.
    private static readonly Dictionary<int, string> Route = new()
    {
        [0] = "12340", [5] = "01324", [8] = "01324", [11] = "03214", [14] = "01324", [18] = "12304", [19] = "01423",
    };

    private readonly Extras _game;

    public AceCoins(Extras game) => _game = game;

    /// <summary>The coins found in this level, a bit for each.</summary>
    public int Found { get; private set; }

    /// <summary>The same, but the first bit is for the coin one comes to first.</summary>
    public int FoundOnTheWay
    {
        get
        {
            if (_game.Layout.Rom != null || !Route.TryGetValue(_game.Level, out var route))
            {
                return Found; // those of Advance are in order
            }

            var found = 0;

            for (var i = 0; i < route.Length; i++)
            {
                found |= ((Found >> (route[i] - '0')) & 1) << i;
            }

            return found;
        }
    }

    public bool Active => _game.On("gameplay/ace_coins") && _game.Level < Classic.Length;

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

    /// <summary>They are taller than a tile, so they stand on the ground, hang below a ceiling or are in the middle.</summary>
    private int Top(int x, int y)
    {
        const int Rest = Height - 16;
        return SolidAt(x, y + 16) ? y - Rest : SolidAt(x, y - 16) ? y : y - (Rest / 2);
    }

    private bool SolidAt(int x, int y)
    {
        if (_game.InJar)
        {
            return false;
        }

        var (column, row) = ((x + _game.CameraX) >> 4, (y + _game.CameraY) >> 4);
        var (page, line) = _game.Horizontal ? (column >> 4, row) : (row / 15, row % 15);
        return row >= 0 && column >= 0 && line < 15 && page < 10 && PortalGun.IsFloor(TallLevel.Tile(_game.Ram, page, line, column & 15));
    }

    public void Tick()
    {
        foreach (var (number, x, place) in new List<(int, int, int)>(Coins()))
        {
            var y = Top(x, place);

            foreach (var (playerX, playerY) in _game.Players())
            {
                if (Math.Abs(playerX - x) < 13 && playerY + 30 > y && playerY + 6 < y + Height)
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
        _game.KeepCoins(Found);

        if (Found == (1 << PerLevel) - 1)
        {
            _game.OneUp();
        }
    }

    public void Draw()
    {
        foreach (var (_, x, y) in Coins())
        {
            _game.Show(new Picture("ace_coin", x, Top(x, y)));
        }
    }
}
