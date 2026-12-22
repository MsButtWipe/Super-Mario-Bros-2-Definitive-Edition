namespace Smb2Godot;

/// <summary>
/// A third mushroom in most levels, for five hearts, and a heart for beating
/// two enemies in a row, as in Super Mario Advance.
/// </summary>
public sealed class MoreHearts
{
    private const ushort Health = 0x04C2, MostHearts = 0x04C3, EnemiesForHeart = 0x04AD;
    private const ushort MushroomsPulled = 0x04FB, LevelMap = 0x6000;
    private const byte MushroomTile = 0x41;
    private const byte FullHeart = 0xB8, EmptyHeart = 0xBA;
    private const int Third = 3; // $04FE, which the game does not use
    private const int AdvanceThird = 0x93;
    private const int ComboTime = 90;

    // Where the third mushroom is in the NES levels: area, page, row and column
    private static readonly int[] Places =
    {
        0x22CC, 0x11C1, 0x07AD, 0x0398, 0x12C6, 0x129B, 0x209F, 0x0869, 0x23CD, 0x0682,
        0x2454, 0x1159, 0x1096, 0x12A4, 0x23C3, 0x06CA, 0x147F, 0x2458, 0x1685, 0x2199,
    };

    private readonly Extras _game;
    private int _at = -1;
    private int _lastGone = -1000;

    public MoreHearts(Extras game)
    {
        _game = game;

        if (!game.Code.Has("AttemptOver", "LevelLoaded", "SubspaceMushroom", "HeartFill", "HeartPickup", "HeartDrawn", "EnemyGone"))
        {
            return;
        }

        var ram = game.Ram;
        var cpu = game.Cpu;

        game.Hook("AttemptOver", () => ram.Write(MushroomsPulled + Third, 0));
        game.Hook("LevelLoaded", PlaceMushroom);

        // Mushrooms go by their tile: the third one has the first's, at a place of its own.
        game.Hook("SubspaceMushroom", () =>
        {
            if (_at >= 0 && (ram.Read(1) | (ram.Read(2) << 8)) + ram.Read(8) == _at)
            {
                cpu.Y = Third;
            }
        });

        // The game's tables end at four hearts.
        game.Hook("HeartFill", () =>
        {
            if (ram.Read(MostHearts) > 2)
            {
                cpu.A = Full();
            }
        });

        game.Hook("HeartPickup", () =>
        {
            if (ram.Read(MostHearts) > 2)
            {
                cpu.C = cpu.A >= Full();
            }
        });

        game.Hook("HeartDrawn", () =>
        {
            if (ram.Read(MostHearts) > 2)
            {
                var health = ram.Read(Health);
                var heart = (byte)(ram.Read(3) - 0xFE);
                cpu.A = health != 0 && heart <= health >> 4 ? FullHeart : EmptyHeart;
            }
        });

        game.Hook("EnemyGone", () =>
        {
            if (On && game.Frame - _lastGone <= ComboTime)
            {
                ram.Write(EnemiesForHeart, 7); // this one is the eighth
            }

            _lastGone = game.Frame;
        });
    }

    private bool On => _game.On("difficulty/more_hearts");

    private byte Full() => (byte)(((_game.Ram.Read(MostHearts) + 1) << 4) | 0x0F);

    private void PlaceMushroom()
    {
        _at = -1;

        if (On && FindThird(_game) is { } at)
        {
            _at = at;
            _game.Ram.Write((ushort)at, MushroomTile);
        }
    }

    /// <summary>Where in the map of the area being loaded the third mushroom is, if in this one.</summary>
    public static int? FindThird(Extras game)
    {
        if (game.Layout.Rom != null)
        {
            return game.Layout.Find(AdvanceThird) is { } tile ? LevelMap + tile : null;
        }

        if (game.Level >= Places.Length || Places[game.Level] >> 12 != game.Area)
        {
            return null;
        }

        var place = Places[game.Level];
        return LevelMap + (((place >> 8) & 15) * 0xF0) + (place & 0xFF);
    }
}
