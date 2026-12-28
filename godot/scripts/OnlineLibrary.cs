using Godot;
using System;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// The library that rooms with a code need. The game is a single file on
/// Windows and Linux, and a library can only be loaded from a file of its
/// own. So it is packed into the game, and put in the data folder the first
/// time it is needed. Elsewhere, it comes as a part of the app.
/// </summary>
public static class OnlineLibrary
{
    private const string Packed = "res://addons/webrtc_native/lib/";

    /// <summary>Whether it is there now.</summary>
    public static bool Load()
    {
        // Browsers have it themselves.
        if (WebPage.Is || GDExtensionManager.GetLoadedExtensions().Any(path => path.Contains("webrtc")))
        {
            return true;
        }

        var (file, system) = OS.GetName() switch
        {
            "Windows" => ("libwebrtc_native.windows.template_release.x86_64.dll", "windows"),
            "Linux" => ("libwebrtc_native.linux.template_release.x86_64.so", "linux"),
            _ => ("", ""),
        };

        if (file == "" || FileAccess.GetFileAsBytes(Packed + file) is not { Length: > 0 } library)
        {
            GD.PushWarning("The library for online rooms is missing.");
            return false;
        }

        // Named after what is in it, so a new version of the game never uses an old one.
        var folder = DataFolder.At("online/" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(library))[..12].ToLowerInvariant() + "/");
        var about = folder + "webrtc.gdextension";

        if (!Write(folder + file, library) || !Write(about, System.Text.Encoding.UTF8.GetBytes(
            $"[configuration]\n\nentry_symbol = \"webrtc_extension_init\"\ncompatibility_minimum = 4.3\n\n[libraries]\n\n{system}.x86_64 = \"{file}\"\n")))
        {
            GD.PushWarning("The library for online rooms could not be written: " + FileAccess.GetOpenError());
            return false;
        }

        var result = GDExtensionManager.LoadExtension(about);

        if (result is not (GDExtensionManager.LoadStatus.Ok or GDExtensionManager.LoadStatus.AlreadyLoaded))
        {
            GD.PushWarning("The library for online rooms could not be loaded: " + result);
            return false;
        }

        return true;
    }

    private static bool Write(string path, byte[] data)
    {
        if (FileAccess.FileExists(path) && FileAccess.GetFileAsBytes(path).AsSpan().SequenceEqual(data))
        {
            return true;
        }

        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        return file != null && file.StoreBuffer(data);
    }
}
