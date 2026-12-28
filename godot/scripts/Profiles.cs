using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Smb2Godot;

/// <summary>
/// The player profiles on this device. Each has its own saves, settings, mods
/// and account. The first one lies where everything was before there were
/// profiles, so nothing had to be moved. The game itself, screenshots, backups
/// and updates are for all of them.
/// </summary>
public static class Profiles
{
    public const int Limit = 6, First = 1, NameLength = 11;
    private const string ListFile = "profiles.json", FolderName = "profiles";

    private static readonly SortedDictionary<int, string> _names = new();
    private static int _active;

    /// <summary>The profile in use.</summary>
    public static int Active
    {
        get
        {
            Read();
            return _active;
        }
    }

    public static IReadOnlyCollection<int> All
    {
        get
        {
            Read();
            return _names.Keys;
        }
    }

    /// <summary>Something of the profile in use, such as "saves".</summary>
    public static string At(string name) => PlaceOf(Active, name);

    private static string PlaceOf(int id, string name) => DataFolder.At(id == First ? name : $"{FolderName}/{id}/{name}");

    /// <summary>The same as a path that other programs know.</summary>
    public static string Full(int id, string name) => ProjectSettings.GlobalizePath(PlaceOf(id, name));

    /// <summary>A folder that isn't on the list still counts, so that a damaged list never hides a profile.</summary>
    private static void Read()
    {
        if (_active != 0)
        {
            return;
        }

        _active = First;
        _names[First] = "";
        var folder = DataFolder.Full(FolderName);

        if (Directory.Exists(folder))
        {
            foreach (var name in Directory.GetDirectories(folder).Select(Path.GetFileName))
            {
                if (int.TryParse(name, out var id) && id > First && id.ToString() == name)
                {
                    _names[id] = "";
                }
            }
        }

        try
        {
            using var json = JsonDocument.Parse(File.Exists(DataFolder.Full(ListFile)) ? File.ReadAllText(DataFolder.Full(ListFile)) : "{}");

            foreach (var id in _names.Keys.ToArray())
            {
                if (json.RootElement.TryGetProperty("names", out var names) && names.TryGetProperty(id.ToString(), out var name))
                {
                    _names[id] = Online.Clean(name.GetString() ?? "", NameLength);
                }
            }

            if (json.RootElement.TryGetProperty("active", out var active) && active.TryGetInt32(out var chosen) && _names.ContainsKey(chosen))
            {
                _active = chosen;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("The list of profiles can't be read.");
        }
    }

    private static bool Write()
    {
        try
        {
            var path = DataFolder.Full(ListFile);
            var list = new Dictionary<string, object> { ["active"] = _active, ["names"] = _names.ToDictionary(n => n.Key.ToString(), n => n.Value) };
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(list, SaveJson.Default.DictionaryStringObject));
            File.Move(path + ".new", path, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The name the player gave it, or nothing.</summary>
    public static string GivenName(int id) => All.Contains(id) ? _names[id] : "";

    /// <summary>The name of the account it is signed in to, or nothing.</summary>
    public static string AccountOf(int id)
    {
        var path = Path.Combine(Full(id, "saves"), Accounts.SessionFile);

        try
        {
            return File.Exists(path) ? Accounts.NameIn(File.ReadAllText(path)) : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>Without a name of its own, a profile is called like its account.</summary>
    public static string NameOf(int id) => GivenName(id) is { Length: > 0 } name ? name
        : AccountOf(id) is { Length: > 0 } account ? account.ToUpperInvariant() : Language.T("PLAYER") + " " + id;

    public static bool Choose(int id)
    {
        if (!All.Contains(id))
        {
            return false;
        }

        var before = _active;
        _active = id;

        if (!Write())
        {
            _active = before;
            return false;
        }

        return true;
    }

    public static void Rename(int id, string name)
    {
        if (All.Contains(id))
        {
            _names[id] = Online.Clean(name, NameLength);
            Write();
        }
    }

    /// <summary>
    /// Makes a profile without saves, mods or an account, and returns which one
    /// it is, or 0. It starts with the settings of the one in use, so that the
    /// language, the screen and the buttons are right from the start.
    /// </summary>
    public static int Add(string name)
    {
        if (All.Count >= Limit)
        {
            return 0;
        }

        var id = _names.Keys.Max() + 1;

        try
        {
            Directory.CreateDirectory(Full(id, ""));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        var settings = new ConfigFile();
        settings.Load(At("settings.cfg"));
        settings.SetValue("game", "save_slot", 1);
        settings.SetValue("visuals", "resource_packs", Array.Empty<string>());

        if (settings.HasSection("modifiers"))
        {
            settings.EraseSection("modifiers");
        }

        _names[id] = Online.Clean(name, NameLength);
        return settings.Save(PlaceOf(id, "settings.cfg")) == Error.Ok && Write() ? id : 0;
    }

    public static bool CanDelete(int id) => id != First && id != Active && All.Contains(id);

    /// <summary>Into the recycle bin, where there is one.</summary>
    public static bool Delete(int id)
    {
        if (!CanDelete(id))
        {
            return false;
        }

        var folder = Full(id, "").TrimEnd('/', '\\');

        try
        {
            if (Directory.Exists(folder) && (Touch.Phone || OS.MoveToTrash(folder) != Error.Ok))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        _names.Remove(id);
        return Write();
    }

    // --- Before there were profiles ------------------------------------------

    /// <summary>
    /// Every save file used to have an account of its own. The account of the
    /// one in use becomes that of the profile, and a save file with another
    /// account becomes a profile of its own. Everything is copied first.
    /// </summary>
    public static void MoveOldAccounts(int slot)
    {
        var saves = Full(Active, "saves");
        string Old(int n, string file) => Path.Combine(saves, "slot_" + n, file);

        if (File.Exists(Path.Combine(saves, Accounts.SessionFile)) || !Enumerable.Range(1, Progress.Slots).Any(n => Progress.ForAll.Any(f => File.Exists(Old(n, f)))))
        {
            return;
        }

        if (!Progress.BackUp())
        {
            return;
        }

        try
        {
            var own = "";

            foreach (var n in Enumerable.Range(1, Progress.Slots).OrderBy(n => n == slot ? 0 : 1))
            {
                var account = File.Exists(Old(n, Accounts.SessionFile)) ? Accounts.NameIn(File.ReadAllText(Old(n, Accounts.SessionFile))) : "";
                var to = saves;

                if (n == slot)
                {
                    own = account;
                }
                else if (account != "" && account != own && Add("") is > 0 and var other)
                {
                    to = Full(other, "saves");
                    Directory.CreateDirectory(to);
                }

                foreach (var file in Progress.ForAll.Where(f => File.Exists(Old(n, f))))
                {
                    if (File.Exists(Path.Combine(to, file)))
                    {
                        File.Delete(Old(n, file)); // the profile's own is already there
                    }
                    else
                    {
                        File.Move(Old(n, file), Path.Combine(to, file));
                    }
                }

                if (to != saves)
                {
                    Directory.Move(Path.Combine(saves, "slot_" + n), Path.Combine(to, "slot_1"));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("Could not move the old accounts: " + e.Message);
        }
    }
}
