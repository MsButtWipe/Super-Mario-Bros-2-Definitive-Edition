using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Array = Godot.Collections.Array;
using Dictionary = Godot.Collections.Dictionary;

namespace Smb2Godot;

/// <summary>
/// How players find each other over the internet: the host gets a short code,
/// and whoever types it is connected to them. A free Supabase project passes on
/// the few messages that this takes (see Receive). After that, the games talk to
/// each other directly with WebRTC, or over a relay where a network doesn't
/// allow that. The same as OnlineRoom.gd in Super Mario Bros. Definitive
/// Edition, but each game only finds its own rooms. Nothing in here is secret:
/// these values are made for being part of a public game.
/// </summary>
public partial class OnlineRoom : Node
{
    private const string Project = "kzyiwwrirzlrorjekpsh.supabase.co";
    private const string Key = "sb_publishable_MvmRJaAbsURuFTjh-XKg6A_D_xOJXpR";
    private const string RelayUrl = "turn:free.expressturn.com:3478?transport=udp";
    private const string RelayName = "000000002113761023", RelayPassword = "u9AX8nJydVGFauaAOts2II5HjXM=";
    private static readonly string[] Stun = { "stun:stun.l.google.com:19302", "stun:stun.cloudflare.com:3478" };

    // Without 0, O, 1, I and L, which are easy to mistake for others
    private const string Letters = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
    public const int Length = 6;
    private const int HostId = 1;

    private const double Heartbeat = 20, LineTime = 8, InUseTime = 0.8, KnockAgain = 2.5, ReplaceAfter = 3;
    public const double JoinTime = 20;
    private const ulong GatherTime = 2000; // milliseconds
    private const int MaxWaiting = 8, MaxFrame = 65536, MaxSdp = 12000, MaxCandidates = 40;

    /// <summary>Somebody who isn't in yet. For a guest that is only the host.</summary>
    private sealed class Waiting
    {
        public int Id;
        public WebRtcPeerConnection Connection;
        public ulong Since = Time.GetTicksMsec();
        public string Sdp = "";
        public readonly Array Ice = new();
        public bool Told, Answered;
    }

    public string Code { get; private set; } = "";
    public WebRtcMultiplayerPeer Peer { get; private set; }

    /// <summary>The connection is being made: from now on whoever uses the peer looks after it.</summary>
    public event Action<WebRtcMultiplayerPeer> PeerMade;

    /// <summary>How many may be in the room, without the host.</summary>
    public int Room { get; set; } = 8;

    /// <summary>Another server for the first messages, for tests. "" is none at all.</summary>
    public static string OtherServer { get; set; }

    private bool _hosting, _closed, _inUse, _lineOpen;
    private WebSocketPeer _line;
    private string _joinedWith = "", _mark = "";
    private int _count;
    private double _beat, _again;
    private readonly Dictionary<string, Waiting> _waiting = new();
    private int _knocks;
    private ulong _knockTime;

    // --- Codes ---------------------------------------------------------------

    /// <summary>The code that every room gets, for tests.</summary>
    public static string OtherCode { get; set; }

    private static string MakeCode() => OtherCode ?? System.Security.Cryptography.RandomNumberGenerator.GetString(Letters, Length);

    public static string Tidy(string text) => text.ToUpperInvariant().Replace("-", "").Replace(" ", "");

    public static bool IsCode(string text) => Tidy(text) is { Length: Length } code && code.All(c => Letters.Contains(c));

    /// <summary>With a line in the middle, which is easier to read out.</summary>
    public static string Shown(string code) => code.Length == Length ? code[..3] + "-" + code[3..] : code;

    // --- Hosting and joining. Each returns nothing, or what went wrong. ------

    public async Task<string> Host()
    {
        if (!OnlineLibrary.Load())
        {
            return "rooms";
        }

        _hosting = true;

        for (var i = 0; i < 5; i++)
        {
            Code = MakeCode();
            _inUse = false;

            if (!await OpenLine())
            {
                return "rooms";
            }

            Say(new() { ["k"] = "ask" });
            await Wait(InUseTime);

            if (_closed || !_inUse)
            {
                break;
            }

            CloseLine();
        }

        if (_closed || _inUse)
        {
            return "rooms";
        }

        var peer = new WebRtcMultiplayerPeer();

        if (peer.CreateServer() != Error.Ok)
        {
            return "rooms";
        }

        Peer = peer;
        StayAwake();
        return "";
    }

    public async Task<string> Join(string code)
    {
        if (!OnlineLibrary.Load())
        {
            return "rooms";
        }

        Code = Tidy(code);
        _mark = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

        if (!await OpenLine())
        {
            return "rooms";
        }

        var began = Time.GetTicksMsec();
        ulong? knocked = null;

        while (!_closed)
        {
            var now = Time.GetTicksMsec();

            if (Peer != null)
            {
                switch (Peer.GetConnectionStatus())
                {
                    case MultiplayerPeer.ConnectionStatus.Connected:
                        CloseLine();
                        return "";

                    case MultiplayerPeer.ConnectionStatus.Disconnected:
                        return "no_way";
                }
            }
            else if (knocked == null || now - knocked > KnockAgain * 1000)
            {
                if (knocked != null && !_inUse && now - began > KnockAgain * 2000)
                {
                    return "no_room";
                }

                knocked = now;
                Say(new() { ["k"] = "ask" });
                Say(new() { ["k"] = "knock", ["from"] = _mark });
            }

            if (now - began > JoinTime * 1000)
            {
                break;
            }

            await Frame();
        }

        return _inUse ? "no_way" : "no_room";
    }

    public void Close()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _hosting = false;
        CloseLine();
        _waiting.Clear();
        QueueFree();
    }

    public override void _ExitTree()
    {
        _closed = true;
        CloseLine();
    }

    /// <summary>The next frame, or at once when this is over.</summary>
    private async Task Frame()
    {
        if (IsInsideTree())
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        else
        {
            _closed = true;
        }
    }

    private async Task Wait(double seconds)
    {
        for (var until = Time.GetTicksMsec() + (ulong)(seconds * 1000); !_closed && Time.GetTicksMsec() < until;)
        {
            await Frame();
        }
    }

    // --- The line to Supabase ------------------------------------------------

    private static string Address => OtherServer ?? $"wss://{Project}/realtime/v1/websocket?apikey={Key}&vsn=2.0.0";
    private string Topic => "realtime:smb2-" + Code;

    private async Task<bool> OpenLine()
    {
        CallLine();

        for (var until = Time.GetTicksMsec() + (ulong)(LineTime * 1000); !_closed && _line != null && !_lineOpen && Time.GetTicksMsec() < until;)
        {
            await Frame();
        }

        return _lineOpen && !_closed;
    }

    private void CallLine()
    {
        CloseLine();

        if (Address == "")
        {
            return;
        }

        _line = new WebSocketPeer { InboundBufferSize = MaxFrame * 2, OutboundBufferSize = MaxFrame * 2 };

        if (_line.ConnectToUrl(Address) != Error.Ok)
        {
            _line = null;
        }
    }

    private void CloseLine()
    {
        if (_line != null)
        {
            _line.Close();
            _line.Poll(); // a last look, so that it is really sent
        }

        LoseLine();
    }

    private void LoseLine()
    {
        _line = null;
        _lineOpen = false;
        _joinedWith = "";
        _again = ReplaceAfter;
    }

    private void SendFrame(string place, string kind, Dictionary payload)
    {
        _count++;
        Variant joined = place == "phoenix" ? default : _joinedWith;
        _line.SendText(Json.Stringify(new Array { joined, _count.ToString(), place, kind, payload }));
    }

    private void Say(Dictionary payload)
    {
        if (_lineOpen)
        {
            SendFrame(Topic, "broadcast", new() { ["type"] = "broadcast", ["event"] = "rtc", ["payload"] = payload });
        }
    }

    public override void _Process(double delta)
    {
        foreach (var (mark, guest) in _waiting.ToArray())
        {
            var age = Time.GetTicksMsec() - guest.Since;

            if (guest.Sdp != "" && !guest.Told && (guest.Connection.GetGatheringState() == WebRtcPeerConnection.GatheringState.Complete || age > GatherTime))
            {
                guest.Told = true;
                Say(_hosting ? new() { ["k"] = "offer", ["to"] = mark, ["id"] = guest.Id, ["sdp"] = guest.Sdp, ["ice"] = guest.Ice }
                    : new() { ["k"] = "answer", ["from"] = _mark, ["sdp"] = guest.Sdp, ["ice"] = guest.Ice });
            }

            if (!_hosting)
            {
                continue;
            }

            var known = Peer != null && Peer.HasPeer(guest.Id);
            var inside = known && Peer.GetPeer(guest.Id)["connected"].AsBool();

            if (!known || inside || age > JoinTime * 1000)
            {
                if (known && !inside)
                {
                    Peer.RemovePeer(guest.Id);
                }

                _waiting.Remove(mark);
            }
        }

        if (_line == null)
        {
            // The room stays open for others when the line breaks.
            _again -= delta;

            if (_hosting && Peer != null && _again <= 0)
            {
                CallLine();
                _again = ReplaceAfter;
            }

            return;
        }

        _line.Poll();

        switch (_line.GetReadyState())
        {
            case WebSocketPeer.State.Open:
                if (_joinedWith == "")
                {
                    _joinedWith = (_count + 1).ToString();
                    SendFrame(Topic, "phx_join", new()
                    {
                        ["config"] = new Dictionary
                        {
                            ["broadcast"] = new Dictionary { ["ack"] = false, ["self"] = false },
                            ["presence"] = new Dictionary { ["enabled"] = false },
                            ["private"] = false,
                        },
                    });
                    _beat = Heartbeat;
                }

                _beat -= delta;

                if (_beat <= 0)
                {
                    _beat = Heartbeat;
                    SendFrame("phoenix", "heartbeat", new());
                }

                while (_line != null && _line.GetAvailablePacketCount() > 0)
                {
                    Hear(_line.GetPacket());
                }

                break;

            case WebSocketPeer.State.Closed:
                LoseLine();
                break;
        }
    }

    private void Hear(byte[] packet)
    {
        using var parser = new Json();

        if (packet.Length > MaxFrame || parser.Parse(packet.GetStringFromUtf8()) != Error.Ok || parser.Data.VariantType != Variant.Type.Array)
        {
            return;
        }

        var frame = parser.Data.AsGodotArray();

        if (frame.Count != 5 || Text(frame[2]) != Topic || frame[4].VariantType != Variant.Type.Dictionary)
        {
            return;
        }

        var payload = frame[4].AsGodotDictionary();

        switch (Text(frame[3]))
        {
            case "phx_reply" when Text(frame[1]) == _joinedWith:
                _lineOpen = Text(Get(payload, "status")) == "ok";

                if (!_lineOpen)
                {
                    CloseLine();
                }

                break;

            case "phx_error" or "phx_close":
                CloseLine();
                break;

            case "broadcast" when Text(Get(payload, "event")) == "rtc" && Get(payload, "payload") is { VariantType: Variant.Type.Dictionary } message:
                Receive(message.AsGodotDictionary());
                break;
        }
    }

    private static Variant Get(Dictionary from, string key) => from.TryGetValue(key, out var value) ? value : default;
    private static string Text(Variant value) => value.VariantType == Variant.Type.String ? value.AsString() : "";
    private static double Number(Variant value) => value.VariantType is Variant.Type.Float or Variant.Type.Int && double.IsFinite(value.AsDouble()) ? value.AsDouble() : -1;

    /// <summary>
    /// Anyone may send anything in the channel of a code, so none of it is
    /// trusted. "k" says what it is: ask {} whether a room with this code is
    /// there and here {} that it is, knock {from} from a guest, offer {to, id,
    /// sdp, ice} from the host and answer {from, sdp, ice} from the guest.
    /// </summary>
    private void Receive(Dictionary message)
    {
        var from = Text(Get(message, "from"));

        switch (Text(Get(message, "k")))
        {
            case "ask" when _hosting && Peer != null:
                Say(new() { ["k"] = "here" });
                break;

            case "here":
                _inUse = true;
                break;

            case "knock" when _hosting && Peer != null && IsMark(from) && MayKnock():
                Welcome(from);
                break;

            case "offer" when !_hosting && Peer == null && Text(Get(message, "to")) == _mark && IsDescription(message)
                    && Number(Get(message, "id")) is > HostId and < int.MaxValue:
                _inUse = true;
                TakeOffer(message);
                break;

            case "answer" when _hosting && _waiting.TryGetValue(from, out var guest) && !guest.Answered && IsDescription(message):
                guest.Answered = true;
                UseDescription(guest.Connection, "answer", message);
                break;
        }
    }

    private bool MayKnock()
    {
        var time = Time.GetTicksMsec() / 5000;
        _knocks = time == _knockTime ? _knocks + 1 : 1;
        _knockTime = time;
        return _knocks <= MaxWaiting * 2 && _waiting.Count < MaxWaiting && Peer.GetPeers().Count <= Room;
    }

    private static bool IsMark(string text) => text.Length == 16 && text.All(char.IsAsciiHexDigit);

    private static bool IsDescription(Dictionary message)
    {
        return Text(Get(message, "sdp")) is { Length: > 0 and <= MaxSdp } && Get(message, "ice") is { VariantType: Variant.Type.Array } all
            && all.AsGodotArray() is { Count: <= MaxCandidates } list && list.All(one => one.VariantType == Variant.Type.Array
                && one.AsGodotArray() is { Count: 3 } ice && ice[0].VariantType == Variant.Type.String && ice[0].AsString().Length < 100
                && Number(ice[1]) is >= 0 and < 100 && Text(ice[2]).Length < 500);
    }

    // --- Connecting to one another -------------------------------------------

    private Waiting ConnectionFor(string mark, int id)
    {
        var servers = new Array();

        if (OtherServer == null)
        {
            servers.Add(new Dictionary { ["urls"] = new Array(Stun.Select(s => (Variant)s)) });
            servers.Add(new Dictionary { ["urls"] = new Array { RelayUrl }, ["username"] = RelayName, ["credential"] = RelayPassword });
        }

        var connection = new WebRtcPeerConnection();

        if (connection.Initialize(new() { ["iceServers"] = servers }) != Error.Ok)
        {
            return null;
        }

        var guest = _waiting[mark] = new Waiting { Id = id, Connection = connection };
        connection.SessionDescriptionCreated += (type, sdp) =>
        {
            guest.Sdp = sdp;
            guest.Since = Time.GetTicksMsec();
            connection.SetLocalDescription(type, sdp);
        };
        connection.IceCandidateCreated += (media, index, ice) =>
        {
            if (guest.Ice.Count < MaxCandidates)
            {
                guest.Ice.Add(new Array { media, index, ice });
            }
        };
        return guest;
    }

    /// <summary>Someone wants to come in.</summary>
    private void Welcome(string mark)
    {
        if (_waiting.ContainsKey(mark))
        {
            return;
        }

        int id;

        do
        {
            id = Random.Shared.Next(HostId + 1, int.MaxValue);
        }
        while (Peer.HasPeer(id));

        if (ConnectionFor(mark, id) is not { } guest || Peer.AddPeer(guest.Connection, id) != Error.Ok || guest.Connection.CreateOffer() != Error.Ok)
        {
            _waiting.Remove(mark);
        }
    }

    private void TakeOffer(Dictionary message)
    {
        var peer = new WebRtcMultiplayerPeer();

        if (ConnectionFor("host", HostId) is not { } host || peer.CreateClient((int)Number(Get(message, "id"))) != Error.Ok
            || peer.AddPeer(host.Connection, HostId) != Error.Ok)
        {
            return;
        }

        Peer = peer;
        PeerMade?.Invoke(peer);
        UseDescription(host.Connection, "offer", message);
    }

    private static void UseDescription(WebRtcPeerConnection connection, string type, Dictionary message)
    {
        if (connection.SetRemoteDescription(type, Text(Get(message, "sdp"))) != Error.Ok)
        {
            return;
        }

        foreach (var one in Get(message, "ice").AsGodotArray())
        {
            var ice = one.AsGodotArray();
            connection.AddIceCandidate(ice[0].AsString(), (int)Number(ice[1]), ice[2].AsString());
        }
    }

    /// <summary>Supabase puts a free project to sleep after a quiet week, unless someone reads something now and then.</summary>
    private void StayAwake()
    {
        if (OtherServer != null)
        {
            return;
        }

        var http = new HttpRequest { Timeout = 10 };
        AddChild(http);
        http.RequestCompleted += (_, _, _, _) => http.QueueFree();
        http.Request($"https://{Project}/rest/v1/keepalive?select=id", new[] { "apikey: " + Key });
    }
}
