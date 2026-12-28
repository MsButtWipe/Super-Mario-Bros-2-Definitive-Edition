using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// Butt Wipe Accounts, shared by every Definitive Edition game. Each profile
/// can be signed in to an account of its own, which keeps a copy of all its
/// save files. See BUTT_WIPE_ACCOUNTS.md for the rules.
/// </summary>
public sealed class Accounts
{
    public const string SessionFile = "account.json";
    private const string Server = "https://msbuttwipe.pages.dev";
    private const string SavePath = "/games/smb2/save";
    private const int KeyIterations = 100_000;
    private const int MaxUnpacked = 8_000_000;
    private const double SyncDelay = 5;

    internal sealed class Session
    {
        public string Username { get; set; } = "";
        public string Token { get; set; } = "";
        public int Revision { get; set; }
        public string Synced { get; set; } = ""; // the hash of what was last synced
        public long SyncedAt { get; set; }
        public string SyncedMajor { get; set; } = ""; // the same without what never needs a decision

        // What the account knows about the player's own copy of the game, see ImportTransfer
        public bool Imported { get; set; }
        public bool DriveAvailable { get; set; }
        public bool DriveLinked { get; set; }
        public bool InDrive { get; set; }
        public string PairKey { get; set; } = "";
    }

    private static readonly HttpClient Http = new(WebPage.Is ? new HttpClientHandler() : new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 4_000_000,
    };

    // Only files this game writes, and only inside the folder of the save files.
    private static readonly Regex SafeName = new(@"\A(cloud\.sav|settings\.sav|mods\.sav|slot_[1-3]/([a-z_]{1,32}\.sav|" + Progress.Recordings + @"/[1-7]-[1-3]w?\.json))\z");
    private const int OldFormat = 1, Format = 3; // the first one had a single save file, as if it was the only one

    private readonly Progress _progress;
    private readonly string _server;
    private Session _session = new();
    private (int Revision, string Data)? _conflict;
    private double _syncIn;

    public bool SignedIn => _session.Token != "";
    public string Username => _session.Username;
    public DateTime? SyncedAt => _session.SyncedAt == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(_session.SyncedAt).LocalDateTime;

    /// <summary>This device and the account both have progress the other one lacks.</summary>
    public bool Conflict => _conflict != null;

    public string LastError { get; private set; } = "";
    public bool Busy { get; private set; }

    /// <summary>Whether progress may be replaced now: never in the middle of a game.</summary>
    public Func<bool> CanReplace { get; set; } = () => false;

    public event Action Changed;

    /// <summary>The save file was replaced with that of the account.</summary>
    public event Action Received;

    internal Session Current => _session;

    /// <summary>Changes something in the sign-in, unless it is another one by now.</summary>
    internal void Keep(Session session, Action<Session> change)
    {
        if (session == _session && SignedIn)
        {
            change(_session);
            SaveSession();
            Changed?.Invoke();
        }
    }

    internal static string SessionIn(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, SaveJson.Default.Session)?.PairKey ?? "";
        }
        catch (JsonException)
        {
            return "";
        }
    }

    /// <summary>The name of the account that a sign-in belongs to.</summary>
    internal static string NameIn(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, SaveJson.Default.Session) is { Token.Length: > 0 } session ? session.Username : "";
        }
        catch (JsonException)
        {
            return "";
        }
    }

    internal bool IsOwnAddress(string url) => url.StartsWith(_server + "/", StringComparison.Ordinal);

    internal Task<(JsonElement Answer, string Error)> Ask(HttpMethod method, string path) => Request(method, path, method == HttpMethod.Get ? null : new(), false);

    public Accounts(Progress progress, string server)
    {
        _progress = progress;
        _server = (server ?? Server).TrimEnd('/');
        progress.Saved += QueueSync;
        LoadSession();
    }

    public void Tick(double delta)
    {
        if (_syncIn > 0 && (_syncIn -= delta) <= 0)
        {
            _ = Sync();
        }
    }

    // --- The sign-in, kept with the save files -------------------------------

    /// <summary>Another profile was chosen, with a sign-in of its own.</summary>
    public void LoadSession()
    {
        try
        {
            _session = _progress.ReadFile(SessionFile) is { } text ? JsonSerializer.Deserialize(text, SaveJson.Default.Session) ?? new() : new();
        }
        catch (JsonException)
        {
            _session = new();
        }

        _conflict = null;
        _syncIn = 0;
        LastError = "";
        Changed?.Invoke();
    }

    private void SaveSession() => _progress.WriteFile(SessionFile, JsonSerializer.Serialize(_session, SaveJson.Default.Session));

    private void ForgetSession()
    {
        _session = new();
        _conflict = null;
        var file = Path.Combine(Progress.AllFolder, SessionFile);

        if (File.Exists(file))
        {
            File.Delete(file);
        }
    }

    // --- Signing in and out. Each returns "" or what went wrong. --------------

    /// <summary>The recovery code of a new account or password, to be shown once.</summary>
    public string RecoveryCode { get; private set; } = "";

    public void ForgetCode() => RecoveryCode = "";

    public async Task<string> SignUp(string name, string password) => await Start("/signup", new() { ["username"] = name, ["key"] = await MakeKey(name, password) });

    public async Task<string> LogIn(string name, string password) => await Start("/login", new() { ["username"] = name, ["key"] = await MakeKey(name, password) });

    public async Task<string> Recover(string name, string code, string password) =>
        await Start("/recover", new() { ["username"] = name, ["recovery_code"] = code, ["new_key"] = await MakeKey(name, password) });

    private async Task<string> Start(string path, Dictionary<string, object> body)
    {
        var (answer, error) = await Request(HttpMethod.Post, path, body);

        if (error == "" && Text(answer, "token") is { Length: > 0 } token)
        {
            _session = new Session { Username = Text(answer, "username"), Token = token };
            SaveSession();
            RecoveryCode = Text(answer, "recovery_code");
        }
        else if (error == "")
        {
            error = "server_error";
        }

        Changed?.Invoke();
        return error;
    }

    public async Task LogOut()
    {
        await Request(HttpMethod.Post, "/logout", new());
        ForgetSession();
        LastError = "";
        Changed?.Invoke();
    }

    public async Task<string> Delete(string password)
    {
        var (_, error) = await Request(HttpMethod.Post, "/delete-account", new() { ["key"] = await MakeKey(Username, password) });

        if (error == "")
        {
            ForgetSession();
            Changed?.Invoke();
        }

        return error;
    }

    // --- Syncing -------------------------------------------------------------

    private void QueueSync()
    {
        if (SignedIn && !Conflict)
        {
            _syncIn = SyncDelay;
        }
    }

    /// <summary>
    /// Brings the save file and the account together. If both have something
    /// new, both are left alone until the player chooses.
    /// </summary>
    public async Task Sync()
    {
        if (Busy || !SignedIn || Conflict)
        {
            return;
        }

        Busy = true;
        var session = _session;

        try
        {
            var (remote, error) = await Request(HttpMethod.Get, SavePath);

            if (error != "" || session != _session)
            {
                return;
            }

            var revision = Number(remote, "revision");
            var data = Text(remote, "data");
            var (localData, localHash) = Pack();
            var localIsNew = localHash != _session.Synced && (Enumerable.Range(1, Progress.Slots).Any(slot => !Progress.IsEmpty(slot)) || _session.Revision > 0);
            var remoteIsNew = revision > 0 && revision != _session.Revision;

            var (ours, theirs) = (MajorOf(localData), MajorOf(data));
            var both = remoteIsNew && localIsNew && HashOf(data) != localHash;

            if (both && ours != theirs && (theirs == "" || (ours != _session.SyncedMajor && theirs != _session.SyncedMajor)))
            {
                _conflict = (revision, data);
            }
            else if (both && ours != theirs && theirs == _session.SyncedMajor)
            {
                await Upload(localData, localHash, revision); // only something like the settings is new there
            }
            else if (remoteIsNew)
            {
                if (CanReplace())
                {
                    UseRemote(revision, data);
                }
            }
            else if (localIsNew || revision == 0)
            {
                await Upload(localData, localHash, revision);
            }
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    private async Task Upload(string data, string hash, int baseRevision)
    {
        var session = _session;
        var (answer, error) = await Request(HttpMethod.Put, SavePath, new() { ["base_revision"] = baseRevision, ["data"] = data });

        if (session != _session)
        {
            return;
        }

        if (error == "")
        {
            _session.Revision = Number(answer, "revision");
            _session.Synced = hash;
            _session.SyncedMajor = MajorOf(data);
            _session.SyncedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveSession();
        }
        else if (error == "newer_save")
        {
            QueueSync();
        }
    }

    private void UseRemote(int revision, string data)
    {
        _conflict = null;

        if (!Unpack(data))
        {
            LastError = "damaged_save";
            return;
        }

        _session.Revision = revision;
        _session.Synced = HashOf(data);
        _session.SyncedMajor = MajorOf(data);
        _session.SyncedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        SaveSession();
        _progress.Reload();
        Received?.Invoke();
    }

    /// <summary>The player chose which of two saves to keep.</summary>
    public async Task Resolve(bool keepThisDevice)
    {
        if (_conflict is not var (revision, data) || Busy)
        {
            return;
        }

        if (!keepThisDevice)
        {
            UseRemote(revision, data);
            Changed?.Invoke();
            return;
        }

        _conflict = null;
        Busy = true;

        try
        {
            var (localData, localHash) = Pack();
            await Upload(localData, localHash, revision);
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    // --- Packing a save file into one piece of text --------------------------

    private (string Data, string Hash) Pack()
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var choices = _progress.ReadFile(CloudSaves.ChoicesFile);

        if (Directory.Exists(Progress.AllFolder))
        {
            foreach (var file in Directory.GetFiles(Progress.AllFolder, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(Progress.AllFolder, file).Replace('\\', '/');

                if (SafeName.IsMatch(name) && CloudSaves.IsKept(InSlot(name), choices))
                {
                    files[name] = File.ReadAllText(file);
                }
            }
        }

        var text = JsonSerializer.Serialize(new PackedFiles(Format, files), SaveJson.Default.PackedFiles);
        var data = new MemoryStream();

        using (var zip = new GZipStream(data, CompressionLevel.SmallestSize))
        {
            zip.Write(Encoding.UTF8.GetBytes(text));
        }

        return (Convert.ToBase64String(data.ToArray()), Hash(text));
    }

    /// <summary>What a file is called inside the folder of its save file.</summary>
    private static string InSlot(string name) => name.StartsWith("slot_", StringComparison.Ordinal) ? name[(name.IndexOf('/') + 1)..] : name;

    /// <summary>What was packed, or null if it can't be read.</summary>
    private Dictionary<string, string> FilesIn(string data)
    {
        try
        {
            using var json = JsonDocument.Parse(UnpackText(data) ?? "");
            var format = json.RootElement.GetProperty("format").GetInt32();

            if (format is not (OldFormat or Format))
            {
                return null;
            }

            var files = json.RootElement.GetProperty("files").EnumerateObject()
                .ToDictionary(f => format == Format || CloudSaves.IsMinor(f.Name) ? f.Name : $"slot_{_progress.Slot}/{f.Name}", f => f.Value.GetString());
            return files.Count > 0 && files.Keys.All(name => SafeName.IsMatch(name)) ? files : null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string HashOf(string data) => Hash(UnpackText(data) ?? "");

    // What says how far someone got
    private string MajorOf(string data) => FilesIn(data) is { } files
        ? Hash(string.Join('\n', files.Where(f => !CloudSaves.IsMinor(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "\n" + f.Value))) : "";

    private static string UnpackText(string data)
    {
        try
        {
            using var zip = new GZipStream(new MemoryStream(Convert.FromBase64String(data)), CompressionMode.Decompress);
            var buffer = new byte[MaxUnpacked + 1];
            var length = zip.ReadAtLeast(buffer, buffer.Length, false);
            return length > MaxUnpacked ? null : Encoding.UTF8.GetString(buffer, 0, length);
        }
        catch (Exception e) when (e is FormatException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Replaces the save files. What was there is kept in "backup_saves" until the next time.</summary>
    private bool Unpack(string data)
    {
        if (FilesIn(data) is not { } files)
        {
            return false;
        }

        try
        {
            var folder = Progress.AllFolder;
            var backup = Path.Combine(Path.GetDirectoryName(folder)!, "backup_" + Path.GetFileName(folder));

            if (Directory.Exists(folder))
            {
                if (Directory.Exists(backup))
                {
                    Directory.Delete(backup, true);
                }

                Directory.Move(folder, backup);
                File.Delete(Path.Combine(backup, SessionFile));

                // What the account doesn't keep stays as it was here.
                var choices = files.GetValueOrDefault(CloudSaves.ChoicesFile);

                foreach (var file in Directory.GetFiles(backup, "*", SearchOption.AllDirectories))
                {
                    var name = Path.GetRelativePath(backup, file).Replace('\\', '/');

                    if (SafeName.IsMatch(name) && !files.ContainsKey(name) && !CloudSaves.IsKept(InSlot(name), choices))
                    {
                        files[name] = File.ReadAllText(file);
                    }
                    else if (name == CloudSaves.ModsFile && files.TryGetValue(name, out var theirs))
                    {
                        files[name] = CloudSaves.JoinMods(theirs, File.ReadAllText(file));
                    }
                }
            }

            foreach (var (name, text) in files)
            {
                var path = Path.Combine(folder, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // --- Talking to the server -----------------------------------------------

    /// <summary>Turns a password into a key slowly, so the password itself never leaves the device. Every game has to do exactly this.</summary>
    private static Task<string> MakeKey(string name, string password) => WebPage.Is ? WebPage.MakeKey(password, "smbde:" + name.ToLowerInvariant(), KeyIterations) : Task.Run(() => Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2(
        Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes("smbde:" + name.ToLowerInvariant()), KeyIterations, HashAlgorithmName.SHA256, 32)).ToLowerInvariant());

    private async Task<(JsonElement Answer, string Error)> Request(HttpMethod method, string path, Dictionary<string, object> body = null, bool remember = true)
    {
        var session = _session;
        var (answer, error) = await Send(method, path, body);

        if (session == _session)
        {
            LastError = remember || error == "signed_out" ? error : LastError;

            if (error == "signed_out" && SignedIn)
            {
                ForgetSession();
                Changed?.Invoke();
            }
        }

        return (answer, error);
    }

    private async Task<(JsonElement Answer, string Error)> Send(HttpMethod method, string path, Dictionary<string, object> body)
    {
        try
        {
            using var request = new HttpRequestMessage(method, _server + "/v1" + path);

            if (body != null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(body, SaveJson.Default.DictionaryStringObject), Encoding.UTF8, "application/json");
            }

            if (SignedIn)
            {
                request.Headers.Authorization = new("Bearer", _session.Token);
            }

            using var response = await Http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode && text == "")
            {
                return (default, "");
            }

            using var json = JsonDocument.Parse(text);
            var answer = json.RootElement.Clone();
            var error = Text(answer, "error");
            return (answer, error != "" ? error : response.IsSuccessStatusCode ? "" : "server_error");
        }
        catch (JsonException)
        {
            return (default, "server_error");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return (default, "offline");
        }
    }

    private static string Text(JsonElement answer, string name) =>
        answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : "";

    private static int Number(JsonElement answer, string name) =>
        answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;
}
