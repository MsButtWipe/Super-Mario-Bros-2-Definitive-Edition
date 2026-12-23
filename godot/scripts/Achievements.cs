using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// What there is to reach in all of the game. Most of it can be told from the
/// save file; the rest is noticed while playing.
/// </summary>
public sealed class Achievements
{
    /// <summary>One of them. Without a count it has to be given.</summary>
    public sealed record Achievement(string Id, string Title, string Text, int Needed = 1, Func<Progress, int> Count = null, bool Hidden = false);

    private const string File = "achievements/";

    private static int LevelsWith(Func<int, bool> done) => Enumerable.Range(0, Levels.Count).Count(done);
    private static int BestMedal(Progress p, int level) => Levels.Medal(p.BestTime(level, false), Levels.GoldFrames(level, false));
    private static int Medals(Progress p, int medal) => LevelsWith(level => BestMedal(p, level) >= medal);
    private static int AceCoinLevels(Progress p) => LevelsWith(level => p.Get($"challenge/{Levels.Name(level)}.coins") == (1 << AceCoins.PerLevel) - 1);
    private static int HighScores(Progress p) => LevelsWith(level => p.Get($"challenge/{Levels.Name(level)}.score") >= ChallengeSource.Target(level));
    private static int EggLevels(Progress p) => LevelsWith(level => p.Get("egg_hunt/" + Levels.Name(level)) > 0);
    private static int Visited(Progress p) => LevelsWith(p.Visited);
    private static int Full(Progress p, bool warp) => p.BestTime(null, warp) > 0 ? 1 : 0;

    public static readonly Achievement[] All =
    {
        new("story", "SWEET DREAMS!", "FINISH THE STORY", 1, p => p.Get("story/cleared")),
        new("visited", "NO STONE UNTURNED", "SEE EVERY LEVEL", Levels.Count, Visited),
        new("warp", "A SMASHING SHORTCUT", "WARP TO ANOTHER WORLD"),
        new("perfect", "NOT A SCRATCH", "FINISH A LEVEL WITH ALL HEARTS"),
        new("combo", "ON A ROLL", "EARN A LIFE WITH A COMBO"),
        new("slots", "LUCKY PULL", "WIN IN BONUS CHANCE"),
        new("score", "SIX FIGURES", "SCORE 100000 IN THE STORY"),
        new("together", "BETTER TOGETHER", "FINISH A LEVEL WITH OTHERS"),
        new("coins", "RED GOLD", "GET ALL ACE COINS OF A LEVEL", 1, p => Math.Min(1, AceCoinLevels(p))),
        new("coins_all", "ACE COLLECTOR", "GET EVERY ACE COIN", Levels.Count, AceCoinLevels),
        new("hunt", "HEAD HUNTER", "GET A HIGH SCORE MEDAL", 1, p => Math.Min(1, HighScores(p))),
        new("hunt_all", "TOP OF THE LIST", "GET EVERY HIGH SCORE MEDAL", Levels.Count, HighScores),
        new("eggs", "WHO LAID THESE?", "FIND BOTH EGGS IN A LEVEL", 1, p => Math.Min(1, EggLevels(p))),
        new("eggs_all", "EGG-CELLENT!", "FIND EVERY YOSHI EGG", Levels.Count, EggLevels),
        new("bronze", "A GOOD WARM-UP", "BRONZE TIME IN EVERY LEVEL", Levels.Count, p => Medals(p, 1)),
        new("silver", "RISE AND SHINE", "SILVER TIME IN EVERY LEVEL", Levels.Count, p => Medals(p, 2)),
        new("gold_one", "BLINK AND MISS IT", "GOLD TIME IN ONE LEVEL", 1, p => Math.Min(1, Medals(p, 3))),
        new("gold", "FASTER THAN A PHANTO", "GOLD TIME IN EVERY LEVEL", Levels.Count, p => Medals(p, 3)),
        new("run_warp", "POWER NAP", "FINISH AN ANY% MARATHON", 1, p => Full(p, true)),
        new("run", "IN IT FOR THE LONG HAUL", "FINISH A WARPLESS MARATHON", 1, p => Full(p, false)),
        new("run_gold", "WIDE AWAKE", "GOLD IN A FULL MARATHON", 1,
            p => new[] { false, true }.Any(warp => Levels.Medal(p.BestTime(null, warp), Levels.GoldFrames(null, warp)) == 3) ? 1 : 0),
        new("all", "COMPLETIONIST", "GET EVERY OTHER ACHIEVEMENT", Hidden: true),
    };

    private readonly Progress _progress;
    private bool _looking;

    /// <summary>New ones, to show.</summary>
    public event Action<Achievement[]> Unlocked;

    public Achievements(Progress progress)
    {
        _progress = progress;
        progress.Saved += Look;
        progress.Changed += Look;
        // Not Look here: nobody could be told yet.
    }

    public bool Has(Achievement one) => _progress.Get(File + one.Id) != 0;

    public int Percent => All.Count(Has) * 100 / All.Length;

    public int CountOf(Achievement one) => Math.Min(one.Count?.Invoke(_progress) ?? 0, one.Needed);

    /// <summary>Something happened that can't be told from the save file.</summary>
    public void Give(string id) => Add(All.Where(a => a.Id == id));

    /// <summary>Finds what was reached since the last look.</summary>
    public void Look() => Add(All.Where(a => a.Count != null && CountOf(a) >= a.Needed));

    private void Add(IEnumerable<Achievement> reached)
    {
        if (_looking)
        {
            return; // saving them calls this again
        }

        var fresh = reached.Where(a => !Has(a)).ToList();

        if (fresh.Count == 0)
        {
            return;
        }

        var last = All.First(a => a.Id == "all");

        if (!Has(last) && All.All(a => a == last || Has(a) || fresh.Contains(a)))
        {
            fresh.Add(last);
        }

        _looking = true;
        _progress.Set(fresh.Select(a => (File + a.Id, 1)).ToArray());
        _looking = false;
        Unlocked?.Invoke(fresh.ToArray());
    }
}
