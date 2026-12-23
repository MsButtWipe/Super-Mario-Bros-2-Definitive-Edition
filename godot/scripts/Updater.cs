using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// Looks for a newer version of the game on its GitHub page, downloads it and
/// puts it in the place of this one. A download only counts when it matches
/// the checksum GitHub lists for it.
/// </summary>
public sealed class Updater
{
    /// <summary>The GitHub page with the releases, as owner/name.</summary>
    public const string Repository = "MsButtWipe/Super-Mario-Bros-2-Definitive-Edition";

    /// <summary>This version. A release is newer when its tag has a higher number.</summary>
    public const string Version = "1.0.0";

    /// <summary>How the name of the file to download ends.</summary>
    private string FileEnding => _system switch
    {
        "Windows" => "Windows.exe",
        "macOS" => "macOS.zip",
        "Android" => "Android.apk",
        "iOS" => "iOS.ipa",
        _ => "Linux.x86_64",
    };

    private const string GitHub = "https://api.github.com", Page = "https://github.com/" + Repository + "/releases";
    private const string OldEnding = ".old", NewEnding = ".update";
    private const long MostBytes = 2_000_000_000;

    public enum State { Unknown, Checking, Latest, Available, None, Limit, Offline }

    private sealed record Release(string Version, string File = "", string Url = "", string Checksum = "", long Size = 0);

    // GitHub sends downloads on to another address.
    private static readonly System.Net.Http.HttpClient Http = MakeClient();

    private readonly string _server;
    private readonly string _system;
    private readonly string _program = OS.GetExecutablePath();
    private Release _release = new("");
    private long _received;

    public State Now { get; private set; }
    public bool Available => Now == State.Available;
    public bool Downloading { get; private set; }
    public string NewVersion => _release.Version;
    public string LastError { get; private set; } = "";
    public int Percent => _release.Size > 0 ? (int)Math.Min(_received * 100 / _release.Size, 100) : 0;

    /// <summary>Whether this copy can put the update in place itself.</summary>
    public bool CanInstall => _release.Url != "" && _system is "Windows" or "Linux" && !OS.HasFeature("editor");

    /// <summary>Whether this copy can download the update, and the player finishes it: Android asks, and Finder shows it.</summary>
    public bool CanDownload => _release.Url != "" && _system is "Android" or "macOS";
    public bool OnMac => _system == "macOS";

    private static string Folder => ProjectSettings.GlobalizePath("user://update");
    private string Kept => Path.Combine(Folder, _release.File);

    public event Action Changed;

    public Updater(string server, string system)
    {
        _system = system ?? OS.GetName();
        _server = (server ?? GitHub).TrimEnd('/');
        _ = RemoveOld();
    }

    private static System.Net.Http.HttpClient MakeClient()
    {
        var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 4_000_000 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Updater/1.0"); // GitHub asks for one
        return client;
    }

    // --- Checking ------------------------------------------------------------

    /// <summary>Looks once each time the game runs, unless the player asks again.</summary>
    public async Task Check(bool again = false)
    {
        if (Now == State.Checking || Downloading || (Now != State.Unknown && !again))
        {
            return;
        }

        LastError = "";
        Set(State.Checking);
        var (code, text) = (0, "");

        try
        {
            using var response = await Http.GetAsync($"{_server}/repos/{Repository}/releases/latest");
            code = (int)response.StatusCode;
            text = await response.Content.ReadAsStringAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            code = 0;
        }

        Set(Read(code, text));
    }

    private void Set(State state)
    {
        Now = state;
        Changed?.Invoke();
    }

    private State Read(int code, string text)
    {
        _release = new Release("");

        // The same answer for a private page, a missing one and one without releases.
        if (code == (int)HttpStatusCode.NotFound)
        {
            return State.None;
        }

        if (code is 403 or 429)
        {
            return State.Limit;
        }

        if (code != 200)
        {
            return State.Offline;
        }

        try
        {
            using var json = JsonDocument.Parse(text);
            var tag = Text(json.RootElement, "tag_name").TrimStart('v');

            if (Numbers(tag) == null)
            {
                return State.Offline;
            }

            _release = new Release(tag);

            if (json.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var (name, url, checksum) = (Text(asset, "name"), Text(asset, "browser_download_url"), Text(asset, "digest"));

                    if (name.EndsWith(FileEnding, StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                        && checksum.StartsWith("sha256:") && IsOwn(url)
                        && asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) && bytes is > 0 and < MostBytes)
                    {
                        _release = new Release(tag, name, url, checksum["sha256:".Length..].ToLowerInvariant(), bytes);
                        break;
                    }
                }
            }
        }
        catch (JsonException)
        {
            return State.Offline;
        }

        return IsNewer(_release.Version, Version) ? State.Available : State.Latest;
    }

    /// <summary>Only this game's own releases may be downloaded.</summary>
    private bool IsOwn(string url) => url.StartsWith(Page + "/download/") || (_server != GitHub && url.StartsWith(_server + "/"));

    private static string Text(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : "";

    /// <summary>1, 2 and 0 for "1.2", or null when it isn't a version.</summary>
    private static int[] Numbers(string version)
    {
        var parts = version.Split('.');

        if (parts.Length > 3 || !parts.All(p => p.Length is > 0 and < 7 && p.All(char.IsAsciiDigit)))
        {
            return null;
        }

        return [.. parts.Select(int.Parse), .. new int[3 - parts.Length]];
    }

    private static bool IsNewer(string version, string than) =>
        Numbers(version).AsSpan().SequenceCompareTo(Numbers(than)) > 0;

    // --- Installing ----------------------------------------------------------

    public void OpenPage() => OS.ShellOpen(Page);

    public void OpenInBrowser() => OS.ShellOpen(_release.Url != "" ? _release.Url : Page);

    /// <summary>After <see cref="Install"/>: Android asks whether to update, or Finder shows the new version.</summary>
    public bool Offer()
    {
        if (_system != OS.GetName())
        {
            return true; // only a test
        }

        if (!OnMac)
        {
            return OS.ShellOpen(Kept) == Error.Ok;
        }

        // Unpacked by the Mac's own tool, which keeps the signature whole
        var unpacked = Path.Combine(Folder, "new");
        var show = OS.Execute("/usr/bin/ditto", new[] { "-x", "-k", Kept, unpacked }) == 0
            ? Directory.GetDirectories(unpacked, "*.app").FirstOrDefault() ?? Kept : Kept;
        return OS.ShellShowInFileManager(show) == Error.Ok;
    }

    /// <summary>
    /// Downloads the update, puts it in place and starts it. After that this
    /// game should close, unless the player finishes it (<see cref="CanDownload"/>). What went wrong is in <see cref="LastError"/>.
    /// </summary>
    public async Task<bool> Install()
    {
        if (Downloading || !(CanInstall || CanDownload))
        {
            return false;
        }

        Downloading = true;
        LastError = "";
        _received = 0;
        var target = _program;
        var place = CanInstall;
        var file = place ? target + NewEnding : Kept;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            LastError = await Task.Run(() => Fetch(file));

            if (LastError == "" && !place)
            {
                LastError = Offer() ? "" : "start";
            }
            else if (LastError == "")
            {
                LastError = Place(file, target);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            LastError = "download";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LastError = e.InnerException is System.Net.Sockets.SocketException ? "download" : "write";
        }
        finally
        {
            Downloading = false;

            if (LastError != "")
            {
                TryDelete(file);
            }
        }

        return LastError == "";
    }

    private async Task<string> Fetch(string file)
    {
        using var response = await Http.GetAsync(_release.Url, HttpCompletionOption.ResponseHeadersRead);

        if (!response.IsSuccessStatusCode)
        {
            return "download";
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        await using (var to = File.Create(file))
        {
            await using var from = await response.Content.ReadAsStreamAsync();
            var buffer = new byte[128 * 1024];

            while (true)
            {
                // Give up when nothing comes in anymore.
                using var patience = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
                int count;

                try
                {
                    count = await from.ReadAsync(buffer, patience.Token);
                }
                catch (IOException)
                {
                    return "download";
                }

                if (count == 0)
                {
                    break;
                }

                _received += count;

                if (_received > _release.Size)
                {
                    return "checksum";
                }

                hash.AppendData(buffer, 0, count);
                await to.WriteAsync(buffer.AsMemory(0, count));
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant() == _release.Checksum ? "" : "checksum";
    }

    /// <summary>A program that runs can't be written over, but it can get another name.</summary>
    private string Place(string file, string target)
    {
        var old = target + OldEnding;

        if (File.Exists(target))
        {
            File.Move(target, old, true);
        }

        try
        {
            File.Move(file, target);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(target, File.GetUnixFileMode(old)); // or it can't be started
            }

            if (StartAfterThis(target))
            {
                return "";
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            GD.PushWarning("Update: " + e.GetType().Name);
        }

        // Back to how it was
        if (File.Exists(old))
        {
            File.Move(old, target, true);
        }

        return "start";
    }

    /// <summary>
    /// Every copy of the game unpacks the same files when it starts, and can't
    /// while another one uses them. So the new one waits until this has closed.
    /// </summary>
    private static bool StartAfterThis(string program)
    {
        if (!OperatingSystem.IsWindows())
        {
            var shell = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program) };
            shell.ArgumentList.Add("-c");
            shell.ArgumentList.Add("while kill -0 \"$1\" 2>/dev/null && [ $((i=i+1)) -lt 120 ]; do sleep 0.5; done; exec \"$2\"");
            shell.ArgumentList.Add("update");
            shell.ArgumentList.Add(System.Environment.ProcessId.ToString());
            shell.ArgumentList.Add(program);
            return Process.Start(shell) != null;
        }

        var waiter = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        waiter.ArgumentList.Add("-NoProfile");
        waiter.ArgumentList.Add("-NonInteractive");
        waiter.ArgumentList.Add("-Command");
        waiter.ArgumentList.Add("Wait-Process -Id $env:UPDATE_WAIT -Timeout 60 -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 300; "
            + "Start-Process -FilePath $env:UPDATE_START -WorkingDirectory (Split-Path -LiteralPath $env:UPDATE_START)");
        waiter.Environment["UPDATE_WAIT"] = System.Environment.ProcessId.ToString();
        waiter.Environment["UPDATE_START"] = program;
        return Process.Start(waiter) != null;
    }

    /// <summary>What the last update left, once the game that made it has closed.</summary>
    private async Task RemoveOld()
    {
        try
        {
            if (Directory.Exists(Folder))
            {
                Directory.Delete(Folder, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another time
        }

        if (OS.HasFeature("editor"))
        {
            return;
        }

        for (var tries = 0; tries < 10 && File.Exists(_program + OldEnding); tries++)
        {
            await Task.Delay(1000);
            TryDelete(_program + OldEnding);
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It is in use: another time.
        }
    }
}
