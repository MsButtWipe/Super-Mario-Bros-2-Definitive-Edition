using Godot;
using System;
using System.IO;

namespace Smb2Godot;

/// <summary>
/// Where saves, settings and mods are kept: Godot's folder for this player,
/// or the "config" folder beside a portable copy of the game. A copy is
/// portable while portable.txt is beside it.
/// </summary>
public static class DataFolder
{
    private const string Mark = "portable.txt", Portable = "config";

    /// <summary>The folder the game itself is in. For a Mac app, the one that shows it in Finder.</summary>
    public static string Beside { get; } = FindBeside();

    /// <summary>With a slash at its end.</summary>
    public static string Root { get; } = FindRoot();

    /// <summary>Something in the data folder, such as "saves".</summary>
    public static string At(string name) => Root + name;

    /// <summary>The same as a path that other programs know.</summary>
    public static string Full(string name) => ProjectSettings.GlobalizePath(At(name));

    private static string FindBeside()
    {
        var folder = Path.GetDirectoryName(OS.GetExecutablePath()) ?? "";
        return OS.GetName() == "macOS" && folder.EndsWith(".app/Contents/MacOS", StringComparison.Ordinal) ? Path.GetFullPath(Path.Combine(folder, "../../..")) : folder;
    }

    private static string FindRoot()
    {
        const string usual = "user://";

        if (OS.HasFeature("editor") || OS.GetName() is not ("Windows" or "Linux" or "macOS") || !File.Exists(Path.Combine(Beside, Mark)))
        {
            return usual;
        }

        var folder = Path.Combine(Beside, Portable);

        try
        {
            // A folder that can't be written to would lose everything.
            Directory.CreateDirectory(folder);
            var attempt = Path.Combine(folder, ".try");
            File.WriteAllText(attempt, "");
            File.Delete(attempt);
            return folder.Replace('\\', '/') + "/";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("This folder can't be written to, so saves go in the usual one.");
            return usual;
        }
    }
}
