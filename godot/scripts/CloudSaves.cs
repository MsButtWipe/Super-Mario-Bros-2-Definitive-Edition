using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Smb2Godot;

/// <summary>
/// What a save file keeps in its account. The choice travels with the account,
/// so every device follows the same one, and what isn't chosen stays on each
/// device as it is.
/// </summary>
public static class CloudSaves
{
    public const string ChoicesFile = "cloud.sav", SettingsFile = "settings.sav", ModsFile = "mods.sav";

    public static readonly (string Kind, string Label, bool Default)[] Kinds =
    {
        ("progress", "PROGRESS", true), ("achievements", "ACHIEVEMENTS", true), ("recordings", "BEST RUNS", true),
        ("mods", "LIST OF MODS", true), ("settings", "SETTINGS", false),
    };

    /// <summary>These say nothing about how far someone got, so two different ones never need a decision.</summary>
    public static bool IsMinor(string file) => file is ChoicesFile or SettingsFile or ModsFile;

    private static string KindOf(string file) => file switch
    {
        "achievements.sav" => "achievements",
        ModsFile => "mods",
        SettingsFile => "settings",
        _ => file.StartsWith(Progress.Recordings + "/") ? "recordings" : "progress",
    };

    /// <summary>Whether a file goes in the account, with the choices as they are saved.</summary>
    public static bool IsKept(string file, string choices) => file == ChoicesFile || IsOn(KindOf(file), Read(choices));

    private static bool IsOn(string kind, Dictionary<string, int> choices) =>
        choices.GetValueOrDefault(kind, Kinds.First(k => k.Kind == kind).Default ? 1 : 0) != 0;

    public static bool IsOn(Progress progress, string kind) => IsOn(kind, Read(progress.ReadFile(ChoicesFile)));

    public static void Choose(Progress progress, GameSettings settings, string kind, bool on)
    {
        var choices = Read(progress.ReadFile(ChoicesFile));
        choices[kind] = on ? 1 : 0;
        progress.WriteFile(ChoicesFile, JsonSerializer.Serialize(choices, SaveJson.Default.DictionaryStringInt32));
        KeepSettings(progress, settings);
        progress.Announce();
    }

    private static Dictionary<string, int> Read(string text)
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

    // --- Settings ------------------------------------------------------------

    private static Dictionary<string, string> ReadSettings(Progress progress)
    {
        try
        {
            return progress.ReadFile(SettingsFile) is { } text ? JsonSerializer.Deserialize(text, SaveJson.Default.DictionaryStringString) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    /// <summary>Puts the settings beside the progress. Returns whether they are different from before.</summary>
    public static bool KeepSettings(Progress progress, GameSettings settings)
    {
        if (!IsOn(progress, "settings"))
        {
            return false;
        }

        // Another version of the game can have more settings than this one, so those stay in.
        var kept = ReadSettings(progress);
        var changed = false;

        foreach (var (name, value) in settings.Shared())
        {
            changed |= !kept.TryGetValue(name, out var before) || before != value;
            kept[name] = value;
        }

        if (changed)
        {
            progress.WriteFile(SettingsFile, JsonSerializer.Serialize(kept, SaveJson.Default.DictionaryStringString));
        }

        return changed;
    }

    /// <summary>Uses the settings that came from the account.</summary>
    public static void UseSettings(Progress progress, GameSettings settings)
    {
        if (IsOn(progress, "settings") && ReadSettings(progress) is { Count: > 0 } kept)
        {
            settings.UseShared(kept);
        }
    }

    // --- The names of the mods -----------------------------------------------

    public static List<string> Mods(Progress progress) => Read(progress.ReadFile(ModsFile)).Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Adds what is on this device to the list.</summary>
    public static void KeepMods(Progress progress, IEnumerable<string> here)
    {
        var list = Read(progress.ReadFile(ModsFile));
        var count = list.Count;

        foreach (var name in here)
        {
            list[name] = 1;
        }

        if (list.Count != count)
        {
            SaveMods(progress, list);
        }
    }

    public static void ForgetMod(Progress progress, string name)
    {
        var list = Read(progress.ReadFile(ModsFile));

        if (list.Remove(name))
        {
            SaveMods(progress, list);
        }
    }

    private static void SaveMods(Progress progress, Dictionary<string, int> list)
    {
        progress.WriteFile(ModsFile, JsonSerializer.Serialize(list, SaveJson.Default.DictionaryStringInt32));
        progress.Announce();
    }

    /// <summary>One list of mods with what is in either.</summary>
    public static string JoinMods(string one, string other)
    {
        var list = Read(one);

        foreach (var name in Read(other).Keys)
        {
            list[name] = 1;
        }

        return JsonSerializer.Serialize(list, SaveJson.Default.DictionaryStringInt32);
    }
}
