using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Smb2Godot;

/// <summary>
/// Everything the player has reached, in one of three save files. Each value
/// has a name such as "marathon/1-1": the part before the slash is the file
/// it is kept in. Settings are not part of it.
/// </summary>
public sealed class Progress
{
    public const int Slots = 3;
    public const string Recordings = "marathon_recordings";
    private static string Root => Profiles.At("saves");

    /// <summary>What the three save files of a profile have in common.</summary>
    public static readonly string[] ForAll = { Accounts.SessionFile, CloudSaves.ChoicesFile, CloudSaves.SettingsFile, CloudSaves.ModsFile };

    private static readonly string[] Kinds = { "story", "challenge", "egg_hunt", "marathon", "achievements", "battle" };

    private readonly Dictionary<string, Dictionary<string, int>> _files = new();

    /// <summary>The progress in use, for parts of the game that have no other way to it.</summary>
    public static Progress Current { get; private set; }

    public int Slot { get; private set; } = 1;

    /// <summary>Something was saved.</summary>
    public event Action Saved;

    /// <summary>Another save file is in use, or this one was replaced.</summary>
    public event Action Changed;

    public Progress(int slot)
    {
        Slot = slot;
        Current = this;
    }

    public static string FolderOf(int slot) => Path.Combine(ProjectSettings.GlobalizePath(Root), "slot_" + slot);
    private string Folder => FolderOf(Slot);

    /// <summary>The folder with all save files of the profile in use.</summary>
    public static string AllFolder => ProjectSettings.GlobalizePath(Root);

    private string PathOf(string name) => Path.Combine(ForAll.Contains(name) ? AllFolder : Folder, name);

    public void Select(int slot)
    {
        Slot = slot;
        Reload();
    }

    /// <summary>Reads the files again after they were replaced.</summary>
    public void Reload()
    {
        _files.Clear();
        Changed?.Invoke();
    }

    public int Get(string name, int missing = 0)
    {
        var (file, key) = Split(name);
        return Values(file).GetValueOrDefault(key, missing);
    }

    public void Set(string name, int value) => Set((name, value));

    /// <summary>Saves several values at once.</summary>
    public void Set(params (string Name, int Value)[] values)
    {
        foreach (var (name, value) in values)
        {
            var (file, key) = Split(name);
            Values(file)[key] = value;
        }

        foreach (var file in values.Select(v => Split(v.Name).File).Distinct())
        {
            WriteFile(file + ".sav", JsonSerializer.Serialize(Values(file), SaveJson.Default.DictionaryStringInt32));
        }

        Saved?.Invoke();
    }

    /// <summary>Says that something was saved that isn't a value.</summary>
    public void Announce() => Saved?.Invoke();

    /// <summary>Writes a file so that a crash halfway never leaves a broken one.</summary>
    public void WriteFile(string name, string text)
    {
        try
        {
            var path = PathOf(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".new", text);
            File.Move(path + ".new", path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("Could not save the progress: " + e.Message);
        }
    }

    public string ReadFile(string name)
    {
        try
        {
            var path = PathOf(name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static (string File, string Key) Split(string name)
    {
        var parts = name.Split('/', 2);
        return (parts[0], parts[1]);
    }

    private Dictionary<string, int> Values(string file)
    {
        if (!_files.TryGetValue(file, out var values))
        {
            _files[file] = values = Parse(ReadFile(file + ".sav"));
        }

        return values;
    }

    private static Dictionary<string, int> Parse(string text)
    {
        try
        {
            return text == null ? new() : JsonSerializer.Deserialize(text, SaveJson.Default.DictionaryStringInt32) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    // --- Looking at and deleting save files ----------------------------------

    public static bool IsEmpty(int slot) => !Directory.Exists(FolderOf(slot)) || Directory.GetFiles(FolderOf(slot), "*.sav").Length == 0;

    /// <summary>What to show for a file where one is chosen.</summary>
    public static string Describe(int slot)
    {
        if (IsEmpty(slot))
        {
            return "NEW";
        }

        var path = Path.Combine(FolderOf(slot), "story.sav");
        var story = Parse(File.Exists(path) ? File.ReadAllText(path) : null);
        var star = story.GetValueOrDefault("cleared") > 0 ? " CLEAR" : "";
        return (story.TryGetValue("level", out var level) ? Levels.Name(Math.Clamp(level, 0, Levels.Last)) : "1-1") + star;
    }

    /// <summary>Deletes one kind of progress from this file, or with null all of it. The account stays signed in.</summary>
    public void Delete(string kind)
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }

        foreach (var file in kind == null ? Kinds : kind == "challenge" ? new[] { "challenge", "egg_hunt" } : new[] { kind })
        {
            File.Delete(Path.Combine(Folder, file + ".sav"));
        }

        var recordings = Path.Combine(Folder, Recordings);

        if (kind is null or "marathon" && Directory.Exists(recordings))
        {
            foreach (var file in Directory.GetFiles(recordings, "*.json"))
            {
                File.Delete(file);
            }
        }

        Reload();
        Saved?.Invoke();
    }

    /// <summary>Copies all save files to a new folder beside them, without the account's sign-in.</summary>
    public static bool BackUp()
    {
        try
        {
            var from = AllFolder;
            var to = Path.Combine(DataFolder.Full("backups"), "saves-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(to);

            foreach (var file in Directory.Exists(from) ? Directory.GetFiles(from, "*", SearchOption.AllDirectories) : Array.Empty<string>())
            {
                if (Path.GetFileName(file) != Accounts.SessionFile)
                {
                    var copy = Path.Combine(to, Path.GetRelativePath(from, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(file, copy);
                }
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // --- The story -----------------------------------------------------------

    public bool HasStory => Get("story/level", -1) >= 0;

    /// <summary>Levels reached at least once can be chosen in Marathon.</summary>
    public bool Visited(int level) => level == 0 || (Get("story/visited") >> level & 1) != 0;

    public void Visit(int level)
    {
        if (!Visited(level))
        {
            Set("story/visited", Get("story/visited") | 1 << level);
        }
    }

    // --- Marathon ------------------------------------------------------------

    public static string TimeName(int? level, bool warp) => $"marathon/{(level is { } l ? Levels.Name(l) : "full")}{(warp ? "w" : "")}";

    public int BestTime(int? level, bool warp) => Get(TimeName(level, warp));
}
