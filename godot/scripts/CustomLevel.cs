using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Smb2Godot;

/// <summary>An enemy or a thing in an area. Rows go on over all pages of an area that goes up.</summary>
public sealed record CustomEnemy(
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("x")] int Column,
    [property: JsonPropertyName("y")] int Row);

/// <summary>One area of a level someone made. Tiles go page by page, 16 across and 15 down.</summary>
public sealed class CustomArea
{
    public const int Across = 16, Down = 15, PageSize = Across * Down, MostPages = 10;
    public const byte Sky = 0x40;

    /// <summary>The game copies 255 bytes: two for each enemy, one for each page and the end.</summary>
    public const int MostEnemies = 120;

    [JsonPropertyName("look")] public int Look { get; set; }
    [JsonPropertyName("music")] public int Music { get; set; }
    [JsonPropertyName("tall")] public bool Tall { get; set; }
    [JsonPropertyName("tiles")] public byte[] Tiles { get; set; } = Empty(1);
    [JsonPropertyName("enemies")] public List<CustomEnemy> Enemies { get; set; } = new();

    /// <summary>Where the doors and jars of each page lead: ten times the area, and the page.</summary>
    [JsonPropertyName("exits")] public int[] Exits { get; set; } = new int[MostPages];

    [JsonIgnore] public int Pages => Tiles.Length / PageSize;
    [JsonIgnore] public int Columns => Tall ? Across : Pages * Across;
    [JsonIgnore] public int Rows => Tall ? Pages * Down : Down;

    public static byte[] Empty(int pages)
    {
        var tiles = new byte[pages * PageSize];
        Array.Fill(tiles, Sky);
        return tiles;
    }

    /// <summary>The place of a tile in the list, or -1 outside of the area.</summary>
    public int Index(int column, int row)
    {
        if (column < 0 || row < 0 || column >= Columns || row >= Rows)
        {
            return -1;
        }

        return Tall ? (row * Across) + column : (column / Across * PageSize) + (row * Across) + (column % Across);
    }

    public int PageAt(int column, int row) => Math.Clamp(Tall ? row / Down : column / Across, 0, Pages - 1);

    public void Resize(int pages)
    {
        var tiles = Empty(pages);
        Array.Copy(Tiles, tiles, Math.Min(Tiles.Length, tiles.Length));
        Tiles = tiles;
        Enemies.RemoveAll(e => Index(e.Column, e.Row) < 0);
    }

    /// <summary>Turns an area that goes across into one that goes up, or back. Each page stays as it is.</summary>
    public void Turn()
    {
        Tall = !Tall;
        Enemies = Enemies.Select(e => Tall
            ? new CustomEnemy(e.Type, e.Column % Across, e.Row + (e.Column / Across * Down))
            : new CustomEnemy(e.Type, e.Column + (e.Row / Down * Across), e.Row % Down)).ToList();
    }

    public CustomArea Copy() => new()
    {
        Look = Look, Music = Music, Tall = Tall, Tiles = (byte[])Tiles.Clone(), Enemies = new List<CustomEnemy>(Enemies), Exits = (int[])Exits.Clone(),
    };
}

/// <summary>
/// A level made in the editor, as it is kept in a file: only what the player
/// made, and nothing out of the ROM.
/// </summary>
public sealed class CustomLevel
{
    public const string Ending = ".smb2level";
    public const int MostAreas = 10, NameLength = 24, AuthorLength = 16, TextLength = 100, Worlds = 7;
    private const int Newest = 1, MostBytes = 1 << 20;

    [JsonPropertyName("format")] public int Format { get; set; } = Newest;
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("difficulty")] public int Difficulty { get; set; }

    /// <summary>From 0. It decides about the pictures and the bosses.</summary>
    [JsonPropertyName("world")] public int World { get; set; }

    [JsonPropertyName("start_x")] public int StartColumn { get; set; } = 3;
    [JsonPropertyName("start_y")] public int StartRow { get; set; } = 11;
    [JsonPropertyName("areas")] public List<CustomArea> Areas { get; set; } = new();

    /// <summary>What is inside every jar that does not lead to another area.</summary>
    [JsonPropertyName("jar")] public CustomArea Jar { get; set; } = new();

    // --- Making one ----------------------------------------------------------------

    /// <summary>A level that can be finished at once: ground to walk on, and the way out at the end.</summary>
    public static CustomLevel New()
    {
        var level = new CustomLevel { Jar = NewJar() };
        var area = NewArea(3);
        area.Enemies.Add(new CustomEnemy(0x01, 20, 11));
        area.Enemies.Add(new CustomEnemy(CustomParts.CrystalBall, 38, 11));
        area.Enemies.Add(new CustomEnemy(CustomParts.HawkmouthRight, 45, 9));
        level.Areas.Add(area);

        for (var row = 0; row < 12; row++)
        {
            area.Tiles[area.Index(46, row)] = area.Tiles[area.Index(47, row)] = 0x18;
        }

        area.Tiles[area.Index(46, 10)] = area.Tiles[area.Index(47, 10)] = CustomArea.Sky;
        area.Tiles[area.Index(46, 11)] = area.Tiles[area.Index(47, 11)] = CustomArea.Sky;
        return level;
    }

    public static CustomArea NewArea(int pages)
    {
        var area = new CustomArea { Tiles = CustomArea.Empty(pages) };

        for (var column = 0; column < area.Columns; column++)
        {
            area.Tiles[area.Index(column, 12)] = 0xD5;
            area.Tiles[area.Index(column, 13)] = area.Tiles[area.Index(column, 14)] = 0xD6;
        }

        return area;
    }

    private static CustomArea NewJar()
    {
        var jar = new CustomArea { Tall = true };

        for (var row = 0; row < CustomArea.Down; row++)
        {
            for (var column = 0; column < CustomArea.Across; column++)
            {
                if (column is < 2 or > 13 || row > 12)
                {
                    jar.Tiles[jar.Index(column, row)] = CustomParts.JarWall;
                }
            }
        }

        return jar;
    }

    // --- Files -----------------------------------------------------------------------

    public byte[] Save() => JsonSerializer.SerializeToUtf8Bytes(this, SaveJson.Default.CustomLevel);

    public CustomLevel Copy() => Read(Save());

    /// <summary>Reads a level, which can be from anybody: it only becomes what the game can play. Null if it is none.</summary>
    public static CustomLevel Read(byte[] data)
    {
        CustomLevel level;

        try
        {
            level = data.Length > MostBytes ? null : JsonSerializer.Deserialize(data, SaveJson.Default.CustomLevel);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return null;
        }

        if (level?.Areas == null || level.Format is < 1 or > Newest || level.Areas.Count is < 1 or > MostAreas || level.Jar == null)
        {
            return null;
        }

        level.Name = Clean(level.Name, NameLength);
        level.Author = Clean(level.Author, AuthorLength);
        level.Description = Clean(level.Description, TextLength);
        level.Difficulty = Math.Clamp(level.Difficulty, 0, 4);
        level.World = Math.Clamp(level.World, 0, Worlds - 1);

        foreach (var area in level.Areas.Append(level.Jar))
        {
            if (area?.Tiles == null || area.Enemies == null || area.Tiles.Length % CustomArea.PageSize != 0 || area.Pages is < 1 or > CustomArea.MostPages)
            {
                return null;
            }

            area.Look = Math.Clamp(area.Look, 0, CustomParts.Looks[level.World].Length - 1);
            area.Music = Math.Clamp(area.Music, 0, 3);
            area.Enemies = area.Enemies.Where(e => e != null && area.Index(e.Column, e.Row) >= 0 && CustomParts.IsEnemy(e.Type)).Take(CustomArea.MostEnemies).ToList();
            area.Exits = Enumerable.Range(0, CustomArea.MostPages).Select(i => level.Exit(i < area.Exits?.Length ? area.Exits[i] : 0)).ToArray();
        }

        if (level.Jar.Pages != 1 || !level.Jar.Tall)
        {
            level.Jar = NewJar();
        }

        level.StartColumn = Math.Clamp(level.StartColumn, 0, level.Areas[0].Columns - 1);
        level.StartRow = Math.Clamp(level.StartRow, 1, level.Areas[0].Rows - 1);
        return level;
    }

    /// <summary>The nearest exit that there is.</summary>
    public int Exit(int exit)
    {
        var area = Math.Clamp(exit / 10, 0, Areas.Count - 1);
        return (area * 10) + Math.Clamp(exit % 10, 0, Areas[area].Pages - 1);
    }

    /// <summary>Every exit leads somewhere again after an area became smaller or went away.</summary>
    public void FixExits(int gone = -1)
    {
        foreach (var area in Areas)
        {
            for (var i = 0; i < area.Exits.Length; i++)
            {
                var to = area.Exits[i] / 10;
                area.Exits[i] = Exit(to == gone ? 0 : gone >= 0 && to > gone ? area.Exits[i] - 10 : area.Exits[i]);
            }
        }

        StartColumn = Math.Clamp(StartColumn, 0, Areas[0].Columns - 1);
        StartRow = Math.Clamp(StartRow, 1, Areas[0].Rows - 1);
    }

    private static string Clean(string text, int length) =>
        new((text ?? "").ToUpperInvariant().Where(NesFont.Has).Take(length).ToArray());

    // --- For sending it to the others in a room ----------------------------------------

    public byte[] Pack()
    {
        using var packed = new MemoryStream();

        using (var zip = new DeflateStream(packed, CompressionLevel.SmallestSize))
        {
            zip.Write(Save());
        }

        return packed.ToArray();
    }

    public static CustomLevel Unpack(byte[] packed)
    {
        try
        {
            using var zip = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            var part = new byte[8192];

            // A small packet must not become a huge file.
            for (int count; (count = zip.Read(part)) > 0;)
            {
                plain.Write(part, 0, count);

                if (plain.Length > MostBytes)
                {
                    return null;
                }
            }

            return Read(plain.ToArray());
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}

/// <summary>The levels this player made or added, and the copies the editor keeps on its own.</summary>
public static class CustomLevels
{
    private const int KeptCopies = 5;

    public sealed record Entry(string Path, CustomLevel Level, DateTime Changed);

    public static string Folder => Godot.ProjectSettings.GlobalizePath(Profiles.At("custom_levels"));
    private static string Copies => Path.Combine(Folder, "autosaves");

    public static List<Entry> All() => In(Folder);
    public static List<Entry> Autosaves() => In(Copies);

    private static List<Entry> In(string folder)
    {
        var found = new List<Entry>();

        if (!Directory.Exists(folder))
        {
            return found;
        }

        foreach (var file in new DirectoryInfo(folder).GetFiles("*" + CustomLevel.Ending).OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (Load(file.FullName) is { } level)
            {
                found.Add(new Entry(file.FullName, level, file.LastWriteTime));
            }
        }

        return found;
    }

    public static CustomLevel Load(string path)
    {
        try
        {
            return CustomLevel.Read(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Saves to this file, or a new one named like the level. Returns where, or null if it didn't work.</summary>
    public static string Save(CustomLevel level, string path)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            path ??= Free(Folder, FileName(level));
            Write(path, level.Save());
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps the last few states of a level beside it.</summary>
    public static bool Autosave(CustomLevel level)
    {
        try
        {
            Directory.CreateDirectory(Copies);
            var name = FileName(level);
            Write(Path.Combine(Copies, $"{name} {DateTime.Now:yyyy-MM-dd HH-mm-ss}{CustomLevel.Ending}"), level.Save());

            foreach (var old in new DirectoryInfo(Copies).GetFiles($"{name} ????-??-?? ??-??-??{CustomLevel.Ending}").OrderByDescending(f => f.Name).Skip(KeptCopies))
            {
                old.Delete();
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool Delete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Not half a file, if the computer goes off meanwhile
    private static void Write(string path, byte[] data)
    {
        File.WriteAllBytes(path + ".new", data);
        File.Move(path + ".new", path, true);
    }

    private static string FileName(CustomLevel level)
    {
        var name = new string(level.Name.Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-').ToArray()).Trim().ToLowerInvariant();
        return name == "" ? "level" : name;
    }

    private static string Free(string folder, string name)
    {
        var path = Path.Combine(folder, name + CustomLevel.Ending);

        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{name} {i}{CustomLevel.Ending}");
        }

        return path;
    }
}
