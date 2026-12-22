using System;

namespace Smb2Godot;

/// <summary>
/// The Yoshi Challenge of Super Mario Advance: find the two Yoshi Eggs hidden in
/// Subspace, in the place of the mushrooms, as fast as possible. Each level
/// opens the next.
/// </summary>
public sealed class YoshiHunt
{
    private const ushort Type = 0x90, WhichMushroom = 0x79, CurrentObject = 0x12;
    private const ushort MushroomsPulled = 0x04FB, MusicQueue2 = 0x0603;
    private const ushort LevelMap = 0x6000;
    private const byte Mushroom = 0x3F, Sky = 0x40, FirstTile = 0x41, SecondTile = 0x42;
    private const byte FoundJingle = 0x01;

    // Egg and mushroom tiles of the Advance version
    private const int AdvanceFirst = 0x94, AdvanceSecond = 0x9E;
    private static readonly int[] AdvanceMushrooms = { 0x23, 0x24 };

    // Levels that only have one mushroom on the NES; the other egg takes a new place.
    private static readonly int[] OneMushroom = { 3, 16 };

    private bool _done;

    /// <summary>Whether a hunt is going on.</summary>
    public bool Active { get; private set; }

    /// <summary>Time so far, in frames.</summary>
    public int Frames { get; private set; }

    /// <summary>Which eggs were found, a bit for each.</summary>
    public int Eggs { get; private set; }

    /// <summary>Both eggs were found, after this many frames.</summary>
    public event Action<int> Finished;

    public static bool Unlocked(int level) => level == 0 || BestFrames(level - 1) > 0;

    /// <summary>The best time in a level, or 0 if it was never finished.</summary>
    public static int BestFrames(int level) => Progress.Current.Get("egg_hunt/" + Levels.Name(level));

    /// <summary>Begins, or begins again, as a level starts.</summary>
    public void Start() => (_done, Active, Frames, Eggs) = (false, true, 0, 0);

    public void Stop() => Active = false;

    /// <summary>Hides the eggs in a game, for when there is a hunt.</summary>
    public void Attach(Extras game)
    {
        if (!game.Code.Has("LevelLoaded", "MushroomTaken", "RenderPlain"))
        {
            return;
        }

        var ram = game.Ram;

        game.Hook("LevelLoaded", () => HideEggs(game));

        game.Hook("MushroomTaken", () =>
        {
            if (Active)
            {
                var egg = ram.Read(WhichMushroom) & 1;
                ram.Write((ushort)(MushroomsPulled + egg), 1);
                ram.Write(MusicQueue2, FoundJingle);
                Eggs |= 1 << egg;
                game.Cpu.X = ram.Read(CurrentObject);
                game.Cpu.Return();
            }
        });

        game.Hook("RenderPlain", () =>
        {
            if (Active && game.Get(Type, game.Cpu.X) == Mushroom)
            {
                var (x, y) = game.ObjectPlace(game.Cpu.X);
                game.Show(new Picture("egg", x + 1, y));
                game.Cpu.Return();
            }
        });
    }

    private void HideEggs(Extras game)
    {
        if (!Active)
        {
            return;
        }

        if (game.Layout.Rom != null)
        {
            foreach (var tile in AdvanceMushrooms)
            {
                Put(game, game.Layout.Find(tile), Sky);
            }

            Put(game, game.Layout.Find(AdvanceFirst), FirstTile);
            Put(game, game.Layout.Find(AdvanceSecond), SecondTile);
        }
        else if (Array.IndexOf(OneMushroom, game.Level) >= 0 && MoreHearts.FindThird(game) is { } at)
        {
            game.Ram.Write((ushort)at, SecondTile);
        }
    }

    private static void Put(Extras game, int? place, byte tile)
    {
        if (place is { } at)
        {
            game.Ram.Write((ushort)(LevelMap + at), tile);
        }
    }

    public void Tick(Extras game)
    {
        if (!Active || _done)
        {
            return;
        }

        Frames++;

        if (Eggs == 3)
        {
            _done = true;
            Finished?.Invoke(Frames);
        }
    }
}
