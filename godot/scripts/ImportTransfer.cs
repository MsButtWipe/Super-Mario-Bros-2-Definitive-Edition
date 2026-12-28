using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// Brings the player's own copy of the original game to their other devices:
/// through the Google Drive they linked to their Butt Wipe Account, or over
/// the same Wi-Fi (see NearbyCopy). Their mods can go through the drive too.
/// The account server only knows that the player has a copy. The files go
/// straight to and from the drive.
/// </summary>
public sealed class ImportTransfer
{
    private const string Kind = "smb2", ModsKind = "smb2mods";
    private const string CopyName = "Super Mario Bros. 2 Definitive Edition import.nes", ModsName = "Super Mario Bros. 2 Definitive Edition mods.zip";
    private const int ModsLimit = 50_000_000, LinkSeconds = 600, AskEvery = 3000;

    private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = ModsLimit };

    private readonly Accounts _accounts;
    private readonly byte[] _copy;
    private readonly string _drive;
    private readonly Func<string> _mods;
    private string ModFolder => _mods();
    private readonly bool _test;
    private int _linkWait;
    private bool _working;

    /// <summary>Something is on its way from or to the player's Google Drive.</summary>
    public bool Busy => _working;

    /// <summary>What is wrong with a file that should be the game, or null.</summary>
    public static Func<byte[], bool> IsPlayable { get; set; } = _ => false;

    public ImportTransfer(Accounts accounts, byte[] copy, Func<string> mods, string driveServer, bool test)
    {
        _accounts = accounts;
        _copy = copy;
        _mods = mods;
        _drive = (driveServer ?? "https://www.googleapis.com").TrimEnd('/');
        _test = test;
    }

    public byte[] Copy => _copy;
    public bool Linked => _accounts.Current.DriveLinked;
    public bool CanLink => _accounts.Current.DriveAvailable;
    public bool Imported => _accounts.Current.Imported;
    public bool InDrive => _accounts.Current.InDrive;
    public byte[] PairKey => ReadKey(_accounts.Current.PairKey);

    private static byte[] ReadKey(string text) => text.Length == 64 && text.All(char.IsAsciiHexDigit) ? Convert.FromHexString(text) : Array.Empty<byte>();

    /// <summary>The keys of every account that a profile on this device is signed in to.</summary>
    public static List<byte[]> AllKeys()
    {
        var keys = new List<byte[]>();

        foreach (var id in Profiles.All)
        {
            var path = Path.Combine(Profiles.Full(id, "saves"), Accounts.SessionFile);
            var key = File.Exists(path) ? ReadKey(Accounts.SessionIn(File.ReadAllText(path))) : Array.Empty<byte>();

            if (key.Length > 0 && !keys.Any(k => k.SequenceEqual(key)))
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    private static bool Yes(JsonElement answer, string name) => answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string Text(JsonElement answer, string name) =>
        answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : "";

    /// <summary>Asks the server, and tells it if this device has the game. Returns "" or an error.</summary>
    public async Task<string> Refresh()
    {
        if (!_accounts.SignedIn)
        {
            return "signed_out";
        }

        var session = _accounts.Current;
        var (answer, error) = await _accounts.Ask(_copy != null ? HttpMethod.Post : HttpMethod.Get, $"/games/{Kind}/import");

        if (error == "")
        {
            _accounts.Keep(session, s =>
            {
                s.Imported = Yes(answer, "imported");
                s.DriveAvailable = Yes(answer, "drive_available");
                s.DriveLinked = Yes(answer, "drive_linked");
                s.PairKey = Text(answer, "pair_key");
            });
        }

        return error;
    }

    /// <summary>Brings the note up to date, and saves a copy to a linked drive that doesn't have one yet.</summary>
    public async Task KeepUp()
    {
        if (_working || _copy == null || !_accounts.SignedIn)
        {
            return;
        }

        _working = true;

        try
        {
            if (await Refresh() == "" && Linked && !InDrive)
            {
                await SaveCopy();
            }
        }
        finally
        {
            _working = false;
        }
    }

    // --- Linking Google Drive ------------------------------------------------

    /// <summary>Opens the browser, and waits until the drive is linked there. Returns "" or an error.</summary>
    public async Task<string> Link()
    {
        var wait = ++_linkWait;
        var session = _accounts.Current;
        var (answer, error) = await _accounts.Ask(HttpMethod.Post, "/drive/link");

        if (error != "")
        {
            return error;
        }

        var url = Text(answer, "url");

        if (!_accounts.IsOwnAddress(url))
        {
            return "server_error";
        }

        if (wait != _linkWait)
        {
            return "cancelled";
        }

        if (_test)
        {
            // What a player does there: press the button, and agree at the pretend Google.
            var page = await Http.GetStringAsync(url);
            await Http.GetStringAsync(page.Split("href=\"")[1].Split('"')[0].Replace("&#38;", "&"));
        }
        else
        {
            OS.ShellOpen(url);
        }

        for (var i = 0; i < LinkSeconds * 1000 / AskEvery; i++)
        {
            await Task.Delay(_test ? 200 : AskEvery);

            if (wait != _linkWait || session != _accounts.Current)
            {
                return "cancelled";
            }

            if (Yes((await _accounts.Ask(HttpMethod.Get, "/drive")).Answer, "linked"))
            {
                if (wait != _linkWait)
                {
                    return "cancelled";
                }

                _accounts.Keep(session, s => s.InDrive = false);
                return await Refresh();
            }
        }

        return "link_expired";
    }

    public void StopLinking() => _linkWait++;

    public async Task<string> Unlink()
    {
        var session = _accounts.Current;
        var (_, error) = await _accounts.Ask(HttpMethod.Post, "/drive/unlink");

        if (error == "")
        {
            _accounts.Keep(session, s => s.DriveLinked = s.InDrive = false);
        }

        return error;
    }

    // --- Using Google Drive --------------------------------------------------

    private sealed record Found(string Error, byte[] Bytes = null, string Id = null, string Pass = null);

    /// <summary>Saves this device's copy, unless the drive already has a good one. Returns "" or an error.</summary>
    public async Task<string> SaveCopy()
    {
        var session = _accounts.Current;
        var found = await Find(Kind, IsPlayable, NearbyCopy.MaxSize);
        var error = found.Error == "not_in_drive" ? await Upload(found.Pass, _copy, CopyName, Kind) : found.Error;

        if (error == "")
        {
            _accounts.Keep(session, s => s.InDrive = true);
        }

        return error;
    }

    public async Task<(byte[] Copy, string Error)> GetCopy()
    {
        var found = await Find(Kind, IsPlayable, NearbyCopy.MaxSize);
        return (found.Bytes, found.Error);
    }

    private async Task<Found> Find(string kind, Func<byte[], bool> isGood, int limit)
    {
        var (answer, error) = await _accounts.Ask(HttpMethod.Post, "/drive/token");

        if (error != "")
        {
            return new Found(error);
        }

        var pass = Text(answer, "access_token");
        var query = Uri.EscapeDataString($"appProperties has {{ key='game' and value='{kind}' }} and trashed=false");
        var (list, problem) = await AskDrive(pass, HttpMethod.Get, "/drive/v3/files?orderBy=modifiedTime%20desc&fields=files(id)&q=" + query, null, limit);

        if (problem != "")
        {
            return new Found(problem);
        }

        var ids = new List<string>();

        try
        {
            using var json = JsonDocument.Parse(list);
            ids.AddRange(json.RootElement.GetProperty("files").EnumerateArray().Select(f => Text(f, "id")));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new Found("drive_offline");
        }

        foreach (var id in ids)
        {
            var (bytes, wrong) = await AskDrive(pass, HttpMethod.Get, $"/drive/v3/files/{Uri.EscapeDataString(id)}?alt=media", null, limit);

            if (wrong == "" && isGood(bytes))
            {
                return new Found("", bytes, id, pass);
            }

            // A file that is gone or damaged doesn't matter if there is a better one, but a lost connection does.
            if (wrong == "drive_offline")
            {
                return new Found(wrong);
            }
        }

        return new Found("not_in_drive", Pass: pass);
    }

    private async Task<string> Upload(string pass, byte[] bytes, string name, string kind)
    {
        var about = new StringContent($"{{\"name\":\"{name}\",\"appProperties\":{{\"game\":\"{kind}\"}}}}", System.Text.Encoding.UTF8, "application/json");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        var border = "part-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var both = new MultipartContent("related", border) { about, file };
        both.Headers.Remove("Content-Type");
        both.Headers.TryAddWithoutValidation("Content-Type", "multipart/related; boundary=" + border); // without the quotes that not everything understands
        return (await AskDrive(pass, HttpMethod.Post, "/upload/drive/v3/files?uploadType=multipart&fields=id", both)).Error;
    }

    private async Task<string> Replace(string pass, string id, byte[] bytes)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return (await AskDrive(pass, HttpMethod.Patch, $"/upload/drive/v3/files/{Uri.EscapeDataString(id)}?uploadType=media&fields=id", file)).Error;
    }

    /// <summary>Talks to Google directly.</summary>
    private async Task<(byte[] Bytes, string Error)> AskDrive(string pass, HttpMethod method, string path, HttpContent body, int limit = ModsLimit)
    {
        try
        {
            using var request = new HttpRequestMessage(method, _drive + path) { Content = body };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pass);
            using var response = await Http.SendAsync(request);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            return (int)response.StatusCode switch
            {
                200 when bytes.Length <= limit => (bytes, ""),
                200 or 404 => (null, "not_in_drive"),
                403 => (null, "drive_refused"), // full, or blocked by whoever manages the player's Google account
                _ => (null, "drive_offline"),
            };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return (null, "drive_offline");
        }
    }

    // --- Mods ----------------------------------------------------------------

    // An .ips or .bps, or something in the folder of a pack
    private static readonly System.Text.RegularExpressions.Regex Mod = new(@"\A(?!\.)[^/\\:*?""<>|\x00-\x1f]{1,80}(\.(ips|bps)|(?<![ .])/(?!\.)[^/\\:*?""<>|\x00-\x1f]{1,80}\.(png|json|txt))\z",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private IEnumerable<string> ModFiles() => FolderPack.List(ModFolder)
        .SelectMany(m => Directory.Exists(Path.Combine(ModFolder, m)) ? Directory.GetFiles(Path.Combine(ModFolder, m)).Select(f => m + "/" + Path.GetFileName(f)) : new[] { m })
        .Where(f => Mod.IsMatch(f));

    private byte[] PackMods()
    {
        var data = new MemoryStream();

        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
        {
            foreach (var file in ModFiles())
            {
                zip.CreateEntryFromFile(Path.Combine(ModFolder, file), file);
            }
        }

        return data.ToArray();
    }

    /// <summary>Puts back what isn't here, and returns how many that were. Nothing is ever replaced.</summary>
    private int UnpackMods(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var (added, here, size) = (new HashSet<string>(), new HashSet<string>(), 0L);

        foreach (var entry in zip.Entries)
        {
            if (!Mod.IsMatch(entry.FullName) || (size += entry.Length) > ModsLimit)
            {
                continue;
            }

            var mod = entry.FullName.Split('/')[0];
            var place = Path.Combine(ModFolder, mod);

            if (!added.Contains(mod) && !here.Contains(mod))
            {
                (File.Exists(place) || Directory.Exists(place) ? here : added).Add(mod);
            }

            if (added.Contains(mod))
            {
                var path = Path.Combine(ModFolder, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path, true);
            }
        }

        return added.Count;
    }

    private static bool IsZip(byte[] bytes) => bytes.Length >= 22 && bytes[0] == 'P' && bytes[1] == 'K';

    /// <summary>
    /// Brings the mods from the drive here, and then saves all of them
    /// together, so that no device overwrites another one's.
    /// </summary>
    public async Task<(string Error, int Got)> SyncMods()
    {
        var found = await Find(ModsKind, IsZip, ModsLimit);
        var got = 0;

        try
        {
            if (found.Error == "")
            {
                got = UnpackMods(found.Bytes);
            }
            else if (found.Error != "not_in_drive")
            {
                return (found.Error, 0);
            }

            if (!ModFiles().Any())
            {
                return ("no_mods", 0);
            }

            var bytes = PackMods();

            if (bytes.Length > ModsLimit)
            {
                return ("mods_too_large", got);
            }

            return (found.Error == "" ? await Replace(found.Pass, found.Id, bytes) : await Upload(found.Pass, bytes, ModsName, ModsKind), got);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return ("mods_unreadable", got);
        }
    }
}
