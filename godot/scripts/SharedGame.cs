using System;
using System.IO;
using System.Linq;

namespace Smb2Godot;

/// <summary>The save that everybody in an online room plays: where it is, and what it has.</summary>
public sealed record SharedGame(int Level, int Lives, int Continues, int Character, int[] Contributions, int Score)
{
    private const int Characters = 4;

    /// <summary>What a story starts with that was chosen in the menu.</summary>
    public static SharedGame Of(RunPlan plan, Progress saves, int startingLives)
    {
        return plan.Continue
            ? new SharedGame(Math.Clamp(saves.Get("story/level"), 0, Levels.Last), saves.Get("story/lives", 3), saves.Get("story/continues", 2), saves.Get("story/character"),
                LevelRun.ContributionNames.Select(name => saves.Get("story/" + name)).ToArray(), saves.Get("story/score"))
            : new SharedGame(0, startingLives, 2, 0, new int[Characters], 0);
    }

    public void Write(BinaryWriter to)
    {
        to.Write((byte)Level);
        to.Write((byte)Math.Clamp(Lives, 1, 255));
        to.Write((byte)Math.Clamp(Continues, 0, 2));
        to.Write((byte)Character);

        foreach (var count in Contributions)
        {
            to.Write((byte)Math.Clamp(count, 0, 99));
        }

        to.Write(Score);
    }

    /// <summary>Somebody else's program wrote this, so it only becomes what this game can play.</summary>
    public static SharedGame Read(BinaryReader from)
    {
        return new SharedGame(Math.Min(from.ReadByte(), (byte)Levels.Last), Math.Max(from.ReadByte(), (byte)1), Math.Min(from.ReadByte(), (byte)2), from.ReadByte() & 3,
            Enumerable.Range(0, Characters).Select(_ => (int)Math.Min(from.ReadByte(), (byte)99)).ToArray(), Math.Clamp(from.ReadInt32(), 0, 9_999_990));
    }
}
