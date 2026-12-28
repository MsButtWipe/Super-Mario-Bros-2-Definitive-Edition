using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Smb2Godot;

/// <summary>
/// Lets the games that are hosted on a network, over Wi-Fi or a cable, show up
/// on the other devices there, without any code. The device that looks asks every
/// address, because asking everyone at once isn't allowed on all phones, and
/// every host answers it: find {game}, here {game, id, name, port, n}. Nothing
/// leaves the network. The same as WifiGames.gd in Super Mario Bros. Definitive
/// Edition, but each game only sees its own.
/// </summary>
public partial class WifiGames : Node
{
    public const int Port = 25567;
    private const string Game = "smb2";
    private const int MaxPacket = 500, MaxGames = 6, AddressesPerFrame = 16, PacketsPerFrame = 32;
    private const double LookEvery = 2;
    private const ulong ForgetAfter = 7000; // milliseconds

    public sealed record Found(string Id, string Name, int Players, int Room, string Address, int Port);

    private sealed class Answer
    {
        public Found Game;
        public ulong Seen;
    }

    private readonly Dictionary<string, Answer> _games = new();
    private readonly PacketPeerUdp _socket = new();
    private readonly Stack<string> _toAsk = new();
    private Func<(string Name, int Port, int Players, int Room)> _about;
    private string _id = "";
    private double _lookWait;

    /// <summary>For tests: nothing outside of this computer is asked, so the firewall has nothing to ask either.</summary>
    public bool Loopback { get; init; }

    /// <summary>Whether this is the host, which answers.</summary>
    public bool Answering { get; private set; }
    public bool Looking => _socket.IsBound() && !Answering;
    public IEnumerable<Found> Games => _games.Values.Select(g => g.Game);

    /// <summary>Whether there was anywhere to look.</summary>
    public bool HasNetwork { get; private set; } = true;

    public event Action Changed;

    private string Here => Loopback ? "127.0.0.1" : "*";

    /// <summary>The host can be found from now on. If another host on this device is in the way, only the code is left.</summary>
    public void StartAnswering(Func<(string Name, int Port, int Players, int Room)> about)
    {
        Stop();
        _about = about;
        _id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        Answering = _socket.Bind(Port, Here) == Error.Ok;
    }

    public void Look()
    {
        Stop();
        _socket.Bind(0, Here);
        _socket.SetBroadcastEnabled(!Loopback);
    }

    public void Stop()
    {
        _socket.Close();
        Answering = false;
        _games.Clear();
        _toAsk.Clear();
        _lookWait = 0;
    }

    public override void _ExitTree() => Stop();

    /// <summary>Every address of the networks this device is on. None without a network.</summary>
    private string[] PlacesToAsk() => Loopback ? new[] { "127.0.0.1" } : PlacesNearby();

    /// <summary>Every address that shares its first three numbers with one of ours, on private networks only.</summary>
    public static string[] Nearby()
    {
        return IP.GetLocalAddresses().Where(HostCode.IsLocal).Select(a => a[..a.LastIndexOf('.')]).Distinct()
            .SelectMany(network => Enumerable.Range(1, 254).Select(i => $"{network}.{i}")).ToArray();
    }

    /// <summary>
    /// All of these, and then everyone at once in a network of each possible
    /// size, which reaches larger networks and two computers on one cable
    /// without a router.
    /// </summary>
    public static string[] PlacesNearby()
    {
        var everyone = new List<string>();

        if (OS.HasFeature("ios"))
        {
            return Nearby();
        }

        foreach (var address in IP.GetLocalAddresses())
        {
            // Computers without a router make up an address that starts like this.
            var noRouter = address.StartsWith("169.254.") && System.Net.IPAddress.TryParse(address, out _);

            if (!noRouter && !HostCode.IsLocal(address))
            {
                continue;
            }

            var number = address.Split('.').Aggregate(0u, (all, part) => (all << 8) | uint.Parse(part));

            for (var bits = noRouter ? 16 : 8; bits <= (address.StartsWith("10.") ? 24 : address.StartsWith("172.") ? 20 : 16); bits++)
            {
                var all = number | ((1u << bits) - 1);
                everyone.Add($"{all >> 24}.{(all >> 16) & 255}.{(all >> 8) & 255}.{all & 255}");
            }
        }

        if (everyone.Count > 0)
        {
            everyone.Add("255.255.255.255");
        }

        return Nearby().Concat(everyone.Distinct()).ToArray();
    }

    public override void _Process(double delta)
    {
        if (!_socket.IsBound())
        {
            return;
        }

        if (!Answering)
        {
            LookAround(delta);
        }

        for (var i = 0; i < PacketsPerFrame && _socket.GetAvailablePacketCount() > 0; i++)
        {
            var packet = _socket.GetPacket();
            var (address, port) = (_socket.GetPacketIP(), _socket.GetPacketPort());

            if (packet.Length > MaxPacket)
            {
                continue;
            }

            try
            {
                using var json = JsonDocument.Parse(packet);

                if (json.RootElement.ValueKind == JsonValueKind.Object && Text(json.RootElement, "game") == Game)
                {
                    Receive(json.RootElement, address, port);
                }
            }
            catch (JsonException)
            {
                // Not something this game sent.
            }
        }
    }

    private void LookAround(double delta)
    {
        _lookWait -= delta;

        if (_lookWait <= 0 && _toAsk.Count == 0)
        {
            _lookWait = LookEvery;

            foreach (var place in PlacesToAsk())
            {
                _toAsk.Push(place);
            }

            HasNetwork = _toAsk.Count > 0;

            var gone = _games.Where(g => Time.GetTicksMsec() - g.Value.Seen > ForgetAfter).Select(g => g.Key).ToList();
            gone.ForEach(id => _games.Remove(id));

            if (gone.Count > 0)
            {
                Changed?.Invoke();
            }
        }

        for (var i = 0; i < AddressesPerFrame && _toAsk.Count > 0; i++)
        {
            Send(new() { ["t"] = "find" }, _toAsk.Pop(), Port);
        }
    }

    private void Send(Dictionary<string, object> message, string address, int port)
    {
        message["game"] = Game;

        if (_socket.SetDestAddress(address, port) == Error.Ok)
        {
            _socket.PutPacket(JsonSerializer.SerializeToUtf8Bytes(message, SaveJson.Default.DictionaryStringObject));
        }
    }

    private static string Text(JsonElement from, string key) =>
        from.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : "";

    private static int Number(JsonElement from, string key) =>
        from.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : 0;

    private void Receive(JsonElement message, string address, int port)
    {
        var kind = Text(message, "t");

        if (Answering)
        {
            if (kind == "find")
            {
                var about = _about();
                Send(new() { ["t"] = "here", ["id"] = _id, ["name"] = about.Name, ["port"] = about.Port, ["n"] = about.Players, ["room"] = about.Room }, address, port);
            }

            return;
        }

        var (id, at) = (Text(message, "id"), Number(message, "port"));

        if (kind != "here" || id.Length != 16 || at is < 1024 or > 65535 || (!_games.ContainsKey(id) && _games.Count >= MaxGames))
        {
            return;
        }

        // A device can have several addresses. The first one that answered works.
        var known = _games.GetValueOrDefault(id);

        if (known != null && known.Game.Address != address)
        {
            return;
        }

        var name = Online.Clean(Text(message, "name"), Online.NameLength);
        var game = new Found(id, name == "" ? "HOST" : name, Math.Clamp(Number(message, "n"), 1, Battle.Places), Math.Clamp(Number(message, "room"), Online.MaxPlayers, Battle.Places), address, at);
        _games[id] = new Answer { Game = game, Seen = Time.GetTicksMsec() };

        if (known?.Game != game)
        {
            Changed?.Invoke();
        }
    }
}
