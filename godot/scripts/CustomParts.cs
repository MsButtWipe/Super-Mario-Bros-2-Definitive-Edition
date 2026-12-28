using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>What a level in the editor can be made of, by the numbers the game has for it.</summary>
public static class CustomParts
{
    public const int CrystalBall = 0x44, HawkmouthRight = 0x42, HawkmouthLeft = 0x43;
    public const byte JarWall = 0x9E;

    /// <summary>
    /// How an area can look in a world: the colors for the level and the enemies, and
    /// the area of the game whose scenery it gets in the other Game Styles.
    /// </summary>
    public sealed record Look(string Name, int Background, int Sprites, int Level, int Area);

    public static readonly Look[][] Looks =
    {
        new Look[] { new("OUTSIDE", 0, 0, 0, 2), new("CAVE", 2, 1, 0, 3), new("DARK CAVE", 1, 1, 1, 1), new("TOWER", 4, 0, 2, 3), new("BOSS ROOM", 5, 2, 2, 4), new("JAR", 3, 0, 1, 3) },
        new Look[] { new("OUTSIDE", 0, 0, 3, 0), new("CAVE", 2, 1, 3, 2), new("DARK CAVE", 1, 1, 5, 0), new("BOSS ROOM", 5, 2, 5, 6), new("JAR", 3, 0, 3, 4) },
        new Look[] { new("OUTSIDE", 0, 0, 6, 0), new("CAVE", 2, 1, 7, 1), new("DARK CAVE", 1, 1, 6, 2), new("TOWER", 4, 0, 8, 2), new("BOSS ROOM", 5, 2, 8, 8) },
        new Look[] { new("OUTSIDE", 0, 0, 9, 0), new("CAVE", 2, 1, 10, 4), new("TOWER", 4, 0, 11, 2), new("BOSS ROOM", 5, 2, 11, 7) },
        new Look[] { new("OUTSIDE", 0, 1, 12, 0), new("CAVE", 2, 1, 12, 1), new("BOSS ROOM", 5, 2, 14, 5), new("JAR", 3, 0, 13, 4) },
        new Look[] { new("OUTSIDE", 0, 0, 15, 0), new("CAVE", 2, 1, 17, 2), new("DARK CAVE", 1, 1, 15, 1), new("TOWER", 4, 0, 17, 5), new("BOSS ROOM", 5, 2, 17, 6), new("JAR", 3, 0, 15, 3) },
        new Look[] { new("OUTSIDE", 0, 0, 18, 1), new("TOWER", 4, 1, 19, 1), new("BOSS ROOM", 5, 2, 19, 5) },
    };

    public static readonly string[] Music = { "OVERWORLD", "INSIDE", "BOSS", "WART" };

    /// <summary>Something to place: tiles, some of them together, or an enemy.</summary>
    public sealed record Part(string Name, int Across, byte[] Tiles, int Enemy = -1)
    {
        public int Down => Tiles == null ? 1 : Tiles.Length / Across;
        public bool IsEnemy => Enemy >= 0;
    }

    public sealed record Group(string Name, Part[] Parts);

    private static Part T(string name, params byte[] tiles) => new(name, 1, tiles);
    private static Part Wide(string name, params byte[] tiles) => new(name, tiles.Length, tiles);
    private static Part E(int type, string name) => new(name, 1, null, type);

    public static readonly Group[] Groups =
    {
        new("GROUND", new[]
        {
            T("GRASS GROUND", 0xD5), T("GROUND", 0xD6), T("BRICKS", 0xD7), T("SAND", 0x99), T("SAND TO DIG", 0x93), T("QUICKSAND", 0x8A), T("FAST QUICKSAND", 0x8B),
            T("BRICKS", 0x18), T("BRICKS", 0x19), T("BRICKS", 0x6E), T("BRICKS", 0x9B), T("BRICKS", 0x9C), T("BRICKS TO BLOW UP", 0x9D), T("ROUND BRICKS", 0x1B), T("ROUND BRICKS", 0xA2),
            T("BLOCK", 0x1C), T("WOOD", 0xA4), T("ROCK", 0xA0), T("ROCK", 0xA1), T("ROCK", 0x9F), T("ICE ROCK", 0x1F), T("JAR WALL", JarWall), T("SPIKES", 0x1A),
            T("CONVEYOR LEFT", 0x67), T("CONVEYOR RIGHT", 0x68), T("WHALE", 0x59), Wide("WHALE", 0x60, 0x61, 0x62), T("WHALE TAIL", 0x63),
        }),
        new("PLATFORMS", new[]
        {
            T("BLOCK", 0x12), T("ICE", 0x16), T("MACHINE BLOCK", 0x64), T("BRIDGE", 0x65), T("SAND", 0x91), T("WOOD", 0x92), T("SAND BLOCK", 0x96), T("BRICKS", 0x97),
            Wide("CLOUD", 0x13, 0x14, 0x15), T("CLOUD", 0x14), Wide("LOG", 0x75, 0x76, 0x77), T("LOG", 0x76), Wide("HILL", 0xCA, 0xCC, 0xCE), Wide("HILL", 0xC7, 0xC8, 0xC9), T("HILL", 0xCC), T("HILL", 0xC8),
            Wide("MUSHROOM", 0xCB, 0xCD, 0xCF), T("MUSHROOM BLOCK", 0x69), T("POW BLOCK", 0x6C),
            T("LADDER", 0x80), T("LADDER TOP", 0x94), T("VINE TOP", 0xC1), T("VINE", 0xC2), T("VINE END", 0xC3), T("VINE TO STAND ON", 0xD4), T("CHAIN", 0x07), T("CHAIN TO STAND ON", 0x17),
        }),
        new("GRASS", new[]
        {
            T("VEGETABLE", 0x45), T("BIG VEGETABLE", 0x44), T("COIN", 0x43), T("POTION", 0x49), T("1 UP", 0x4A), T("SHELL", 0x47), T("BOMB", 0x48), T("BOB-OMB", 0x4C), T("POW BLOCK", 0x4B), T("ROCKET", 0x46),
            T("NOTHING", 0x4D), T("CHERRY", 0x4E), T("MUSHROOM IN SUBSPACE", 0x41), T("SECOND MUSHROOM IN SUBSPACE", 0x42),
        }),
        new("DOORS", new[]
        {
            T("DOOR", 0x4F, 0x51), T("LOCKED DOOR", 0x4F, 0x50), T("OPENING", 0x83, 0x83), T("LIGHT DOOR", 0x52, 0x52), T("WAY OUT OF THE LEVEL", 0x56, 0x56),
            T("JAR", 0x73, 0x70, 0x71), T("JAR TO ANOTHER AREA", 0x6F, 0x70, 0x71), T("CLOSED JAR", 0x74, 0x70, 0x71), T("SMALL JAR", 0x72), T("JAR", 0x70), T("PHANTO", 0x5B),
        }),
        new("SCENERY", new[]
        {
            T("BLACK", 0x00), Wide("CLOUD", 0x01, 0x02), T("CLOUD", 0x03), T("STARS", 0x88), T("STARS", 0x89), T("WATERFALL", 0x04), T("WATERFALL", 0x05), T("WATERFALL", 0x06), T("WATER", 0x08), T("WATER", 0x0A),
            T("PALM TREE", 0xC0, 0x82), T("PALM TREE", 0x82), Wide("TREE", 0x5C, 0x5E), Wide("TREE", 0x5D, 0x5F), T("CACTUS", 0x1D, 0x1E), T("CACTUS", 0x1E),
            Wide("PYRAMID", 0x84, 0x87), Wide("PYRAMID", 0x85, 0x86), Wide("HOUSE", 0x09, 0x0B, 0x0D), T("WINDOW", 0xA8), T("DOORWAY", 0xA9), T("WALL", 0x90),
            T("PILLAR", 0x20, 0x21), T("PILLAR", 0x79, 0x7A), T("PILLAR", 0xAA, 0xAB), T("PILLAR", 0x21), T("PILLAR", 0x7A), T("PILLAR", 0xAB), new("HORNS", 2, new byte[] { 0x8C, 0x8D, 0x8E, 0x8F }),
        }),
        new("ENEMIES", new[]
        {
            E(0x01, "SHY GUY"), E(0x03, "PINK SHY GUY"), E(0x02, "TWEETER"), E(0x04, "PORCUPO"), E(0x05, "SNIFIT"), E(0x07, "PINK SNIFIT"), E(0x06, "GREY SNIFIT"), E(0x08, "OSTRO"), E(0x09, "BOB-OMB"),
            E(0x0D, "NINJI"), E(0x0E, "JUMPING NINJI"), E(0x10, "BEEZO"), E(0x0F, "DIVING BEEZO"), E(0x0B, "ALBATOSS TO THE RIGHT"), E(0x0C, "ALBATOSS TO THE LEFT"), E(0x0A, "ALBATOSS WITH BOB-OMB"),
            E(0x12, "PIDGIT"), E(0x13, "TROUTER"), E(0x14, "HOOPSTAR"), E(0x15, "JAR WITH SHY GUYS"), E(0x16, "JAR WITH BOB-OMBS"), E(0x17, "PHANTO"), E(0x18, "COBRAT IN A JAR"), E(0x19, "COBRAT"),
            E(0x1A, "POKEY"), E(0x23, "PANSER"), E(0x24, "WALKING PANSER"), E(0x25, "PANSER UPWARDS"), E(0x26, "AUTOBOMB"), E(0x28, "WHALE SPOUT"), E(0x29, "FLURRY"), E(0x2E, "SPARK"), E(0x30, "FAST SPARK"),
            E(0x47, "ALBATOSSES FROM HERE ON"), E(0x48, "BEEZOS FROM HERE ON"), E(0x49, "NO MORE OF THEM"),
        }),
        new("THINGS", new[]
        {
            E(CrystalBall, "CRYSTAL BALL"), E(HawkmouthRight, "HAWKMOUTH TO THE RIGHT"), E(HawkmouthLeft, "HAWKMOUTH TO THE LEFT"), E(0x3D, "KEY"), E(0x00, "HEART"), E(0x3F, "MUSHROOM"), E(0x45, "STAR"), E(0x46, "STOPWATCH"),
            E(0x36, "COIN"), E(0x37, "BOMB"), E(0x35, "SHELL"), E(0x40, "1 UP"), E(0x3B, "FALLING LOGS"),
        }),
        new("BOSSES", new[]
        {
            E(0x5C, "BIRDO"), E(0x5D, "MOUSER"), E(0x5F, "TRYCLYDE"), E(0x6A, "FRYGUY"), E(0x61, "CLAWGRIP"), E(0x6D, "HAWKMOUTH"), E(0x6C, "WART"),
        }),
    };

    // The pictures of the bosses are only there in some worlds.
    private static readonly Dictionary<int, int[]> Homes = new()
    {
        [0x5D] = new[] { 0, 2 }, [0x5F] = new[] { 1, 5 }, [0x6A] = new[] { 3 }, [0x61] = new[] { 4 }, [0x6D] = new[] { 6 }, [0x6C] = new[] { 6 },
    };

    private static readonly HashSet<int> Known = Groups.SelectMany(g => g.Parts).Where(p => p.IsEnemy).Select(p => p.Enemy).ToHashSet();

    public static bool IsEnemy(int type) => Known.Contains(type);

    /// <summary>Starts or ends a swarm when it is reached. It is nothing that can be seen itself.</summary>
    public static bool IsSwarm(int type) => type is >= 0x47 and <= 0x49;

    public static bool Fits(Part part, int world) => !part.IsEnemy || !Homes.TryGetValue(part.Enemy, out var worlds) || worlds.Contains(world);

    /// <summary>What is in the grass, in one letter, since it all looks the same.</summary>
    public static string Hint(byte tile) => tile switch
    {
        0x43 => "C", 0x44 => "V", 0x45 => "", 0x46 => "R", 0x47 => "S", 0x48 => "B", 0x49 => "P", 0x4A => "1", 0x4B => "W", 0x4C => "O", 0x4D => "-", 0x41 => "M", 0x42 => "M", 0x6F => ">", _ => "",
    };

    public static string NameOf(int enemy) => Groups.SelectMany(g => g.Parts).FirstOrDefault(p => p.Enemy == enemy)?.Name ?? "";
}
