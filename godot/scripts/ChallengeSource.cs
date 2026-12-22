using System;

namespace Smb2Godot;

/// <summary>
/// Where the Challenges section gets what it needs from other parts of the
/// game. Each part fills in its own delegates when the game starts; until
/// then its entry in the menu says that it is not there yet.
/// </summary>
public static class ChallengeSource
{
    // --- Challenge Hunt: scores and Ace Coins --------------------------------

    /// <summary>The score of this run.</summary>
    public static Func<int> Score { get; set; }

    /// <summary>The Ace Coins found in this run, bits 0 to 4.</summary>
    public static Func<int> Coins { get; set; }

    public static bool HasHunt => Score != null && Coins != null;

    /// <summary>
    /// The score for a medal: about all Ace Coins, both mushrooms, Birdo and
    /// some combos, and the boss where there is one.
    /// </summary>
    public static int Target(int level) => 12000 + (Levels.InWorld(level) == 2 || level == Levels.Last ? 6000 : 0);

    // --- Yoshi Egg hunt ------------------------------------------------------

    /// <summary>Whether a level of the Yoshi Egg hunt can be chosen.</summary>
    public static Func<int, bool> EggUnlocked { get; set; }

    /// <summary>The best time of a level in frames, 0 if there is none.</summary>
    public static Func<int, int> EggBest { get; set; }

    public static bool HasEggHunt => EggUnlocked != null && EggBest != null;
}
