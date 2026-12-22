using System;

namespace Smb2Godot;

/// <summary>The twenty levels, numbered from 0 as in the game, and the times to beat in Marathon.</summary>
public static class Levels
{
    public const int Count = 20;
    public const int Last = Count - 1;

    private static readonly int[] WorldStart = { 0, 3, 6, 9, 12, 15, 18 };

    // Seconds for a gold medal. Estimates, not records: adjust them freely.
    private static readonly int[] Gold =
    {
        50, 50, 75, 45, 50, 80, 60, 50, 100, 35, 50, 70, 45, 60, 90, 50, 50, 80, 55, 140,
    };

    private const int FullGold = 22 * 60;
    private const int FullWarpGold = 9 * 60;

    /// <summary>A silver medal is for up to 1.5 times the time for gold, bronze for twice.</summary>
    private static readonly double[] MedalFactors = { 2, 1.5, 1 };

    public static int World(int level) => Array.FindLastIndex(WorldStart, s => s <= level);
    public static int InWorld(int level) => level - WorldStart[World(level)];
    public static string Name(int level) => $"{World(level) + 1}-{InWorld(level) + 1}";
    public static int At(int world, int inWorld) => Math.Min(WorldStart[world] + inWorld, Last);

    /// <summary>Whether a warp to another world can be found in the level.</summary>
    public static bool HasWarp(int level) => WarpGold(level) > 0;

    private static int WarpGold(int level) => level switch { 2 => 45, 6 => 40, 10 => 40, 14 => 60, _ => 0 };

    /// <summary>The time for gold in frames; without a level, for the whole game.</summary>
    public static int GoldFrames(int? level, bool warp)
    {
        var seconds = level is { } l ? (warp ? WarpGold(l) : Gold[l]) : warp ? FullWarpGold : FullGold;
        return (int)Math.Ceiling(seconds * NesRate);
    }

    public const double NesRate = 60.0988;

    /// <summary>0 for no medal, then bronze, silver and gold.</summary>
    public static int Medal(int frames, int gold)
    {
        var medal = 0;

        while (frames > 0 && medal < 3 && frames <= gold * MedalFactors[medal])
        {
            medal++;
        }

        return medal;
    }

    public static string Time(int frames)
    {
        if (frames <= 0)
        {
            return "--:--:--";
        }

        var hundredths = (int)Math.Round(frames / NesRate * 100);
        return $"{hundredths / 6000:00}:{hundredths / 100 % 60:00}:{hundredths % 100:00}";
    }
}
