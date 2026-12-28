using Godot;
using Nescafe;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Smb2Godot;

/// <summary>What a player looks like and where: sent to the others many times a second.</summary>
public sealed class Appearance
{
    public ulong Place;             // level, area and so on; 0 is not in a level
    public int X, Y;
    public byte Top;                // how much lower the head of a small player is
    public byte Graphics;
    public byte[] Colors = new byte[3];
    public byte[] Sprites = Array.Empty<byte>(); // across, down, tile and flags of each
}

/// <summary>
/// Playing online, the way Super Mario World Definitive Edition does it: one
/// player hosts and the others join with a short code (see OnlineRoom), or find
/// the game on their network (see WifiGames). The host picks the save that everybody
/// plays, and can let the others pick too. Everybody else plays along without
/// touching their own saves, sees the others who are in the same place, and can chat.
/// </summary>
public partial class Online : Node
{
    private const string Game = "SMB2DE";
    private const byte Version = 3;
    public const int MaxPlayers = 8;
    private int MaxOthers => RoomFor - 1;
    private const double QuietTime = 1; // between two packets that only say that this player is in no level
    private const int MaxSprites = 24;
    private const double ConnectTime = 6, HelloTime = 6;
    private const double GoodbyeTime = 0.4; // how long the others get to hear that the host stopped
    private const double RejoinWait = 3;
    private const int RejoinTries = 5;
    private const double SendTime = 1 / 30.0;
    private const double ShownTime = 8;
    private const double ChatTime = 3;  // no more than ChatLimit messages in this many seconds
    private const int ChatLimit = 5;

    public const int DefaultPort = 25565; // as in the other Definitive Edition games
    private const int PortsToTry = 4;     // over Wi-Fi
    public const int NameLength = 16;
    public const int ChatLength = 100;

    private const byte Hello = 1, State = 2, Chat = 3, Bye = 4, Full = 5, Room = 6, Pick = 7, Race = 8, Battle = 9, Level = 10;
    public const long HostId = 1;

    public sealed class Other
    {
        public string Name;
        public int Number;
        public double X, Y;
        public Appearance Look = new();
        public int? Level; // where they are, or were last, in the game that is being played
        public readonly Queue<double> Chats = new();
    }

    public sealed record Line(string Text, Color Color, double Until);

    private readonly GameSettings _settings;
    private readonly Dictionary<long, Other> _others = new();
    private readonly List<Line> _lines = new();
    private SceneMultiplayer _net;
    private OnlineRoom _room; // while hosting one, and until this player is in one
    private readonly Dictionary<long, double> _strangers = new(); // who still has to say hello, and until when
    private double _time;
    private double _connecting;
    private double _send;

    /// <summary>Only reachable from this computer, for testing.</summary>
    public bool Loopback { get; init; }

    public bool Active => _net != null || _room != null || Rejoining;
    public bool Connected { get; private set; }

    /// <summary>The connection was lost, and is tried again for a while.</summary>
    public bool Rejoining { get; private set; }

    /// <summary>In a room with others, or on the way back to it.</summary>
    public bool InRoom => Connected || Rejoining;
    public bool CanChat => Connected;

    /// <summary>The code of the room this player is in or wants to be in, or nothing without one.</summary>
    public string RoomCode { get; private set; } = "";

    /// <summary>The code for players on the same network.</summary>
    public string NetworkCode => HostCode.Make(_ownAddress, Port);
    public int Port { get; private set; }

    /// <summary>Whether this room is for the people on this Wi-Fi, so that nobody needs a code.</summary>
    public bool OverWifi { get; private set; }

    /// <summary>The list of games on this Wi-Fi, while it is on the screen.</summary>
    public WifiGames Finder { get; private set; }

    public bool Hosting { get; private set; }
    public IEnumerable<Other> Others => _others.Values;
    public IEnumerable<(long Id, Other Other)> People => _others.Select(o => (o.Key, o.Value));

    /// <summary>Something about a race, from whom, which Race reads.</summary>
    public event Action<long, BinaryReader> RaceHeard;

    /// <summary>The host tells everybody, and the others tell the host.</summary>
    public void SendRace(Action<BinaryWriter> write)
    {
        if (Connected && _others.Count > 0)
        {
            Send(Race, Hosting ? 0 : HostId, write);
        }
    }

    /// <summary>Something about the battle of 35 players arrived. The first number is who sent it.</summary>
    public event Action<long, BinaryReader> BattleHeard;

    /// <summary>Says something about the battle to one player, or to everyone with 0.</summary>
    public void SendBattle(long to, Action<BinaryWriter> write, bool reliable)
    {
        if (Connected && (to == 0 ? _others.Count > 0 : _others.ContainsKey(to)))
        {
            Send(Battle, to, write, reliable);
        }
    }

    private int _roomFor = MaxPlayers;

    /// <summary>How many can be in the room. More only as long as the host is in the battle.</summary>
    public int RoomFor
    {
        get => _roomFor;
        set
        {
            _roomFor = value;

            if (_room != null)
            {
                _room.Room = MaxOthers;
            }
        }
    }

    /// <summary>In a battle nobody sees the others in the level itself, and so many would be a lot to send.</summary>
    public bool Quiet { get; set; }
    private bool _wasQuiet;

    public IReadOnlyList<Line> Lines => _lines;

    /// <summary>How this player looks now, or null when not in a level.</summary>
    public Appearance Own { get; set; }

    /// <summary>What went wrong, as one word: port, offline, full, lost, closed, rooms, no_room or no_way.</summary>
    public event Action<string> Problem;

    /// <summary>The connection was made, or something else about it is new.</summary>
    public event Action Changed;

    /// <summary>Whether the host lets the others pick the save.</summary>
    public bool OthersPick { get; private set; }

    /// <summary>The save everybody plays, or null while nobody has picked one.</summary>
    public SharedGame Picked { get; private set; }
    private long _pickedBy;

    /// <summary>Somebody else picked a save just now.</summary>
    public event Action GamePicked;

    private (string Address, int Port) _host;
    private int _tries;
    private string _ownAddress = "";
    private WifiGames _answers;
    private double _wait;
    private SceneMultiplayer _closing;
    private double _closingTime;

    public Online(GameSettings settings)
    {
        _settings = settings;
    }

    public string OwnName => Clean(_settings.OnlineName, NameLength) is { Length: > 0 } name ? name : "PLAYER";

    /// <summary>Only what the game's font can show.</summary>
    public static string Clean(string text, int length)
    {
        var clean = new string(text.ToUpperInvariant().Where(NesFont.Has).ToArray()).Trim();
        return clean.Length > length ? clean[..length] : clean;
    }

    // --- Connecting ----------------------------------------------------------

    public override void _Ready()
    {
        AddChild(Finder = new WifiGames { Loopback = Loopback });
        AddChild(_answers = new WifiGames { Loopback = Loopback });
        Finder.Changed += () => Changed?.Invoke();
    }

    /// <summary>Hosts for everyone who gets the code.</summary>
    public async void Host()
    {
        Leave();
        FinishGoodbye(true);
        var room = OpenRoom();
        Changed?.Invoke();
        var problem = await room.Host();

        if (_room != room)
        {
            return;
        }

        if (problem != "")
        {
            Leave();
            Problem?.Invoke(problem);
            return;
        }

        RoomCode = room.Code;
        Begin(room.Peer);
    }

    private OnlineRoom OpenRoom()
    {
        CloseRoom();
        AddChild(_room = new OnlineRoom { Room = MaxOthers });
        return _room;
    }

    private void CloseRoom()
    {
        var room = _room;
        _room = null;
        room?.Close();
    }

    /// <summary>Hosts for the people on this network, who find the game by themselves.</summary>
    public void HostOverWifi()
    {
        // Another game on this device, such as a server for something else, can be using a port already.
        if (!Enumerable.Range(DefaultPort, PortsToTry).Any(HostOverWifi))
        {
            Problem?.Invoke("port");
        }
    }

    private bool HostOverWifi(int port)
    {
        Leave();
        FinishGoodbye(true);
        var peer = new ENetMultiplayerPeer();

        if (Loopback)
        {
            peer.SetBindIP("127.0.0.1");
        }

        // One more than there is room for, to be told that the game is full
        if (peer.CreateServer(port, Smb2Godot.Battle.Places) != Error.Ok)
        {
            return false;
        }

        (Port, OverWifi) = (port, true);
        _ownAddress = LocalAddress();
        Begin(peer);
        _answers.StartAnswering(() => (OwnName, Port, _others.Count + 1, RoomFor));
        return true;
    }

    private void Begin(MultiplayerPeer peer)
    {
        Use(peer);
        Hosting = Connected = true;
        OthersPick = _settings["online/others_pick"] == 1;
        Changed?.Invoke();
    }

    public void JoinRoom(string code)
    {
        Leave();
        RoomCode = OnlineRoom.Tidy(code);
        Connect();
    }

    public void Join(string address, int port, bool overWifi = false)
    {
        Leave();
        OverWifi = overWifi;
        _host = (address, port);
        Connect();
    }

    private async void ConnectToRoom()
    {
        var room = OpenRoom();
        room.PeerMade += peer =>
        {
            Use(peer);
            _connecting = OnlineRoom.JoinTime * 2; // the room itself gives up before that
        };
        var problem = await room.Join(RoomCode);

        if (_room != room)
        {
            return;
        }

        if (problem != "")
        {
            Fail(problem);
        }
        else
        {
            CloseRoom(); // the way in is no longer needed
        }
    }

    private void Connect()
    {
        if (RoomCode != "")
        {
            ConnectToRoom();
            return;
        }

        var peer = new ENetMultiplayerPeer();

        if (peer.CreateClient(_host.Address, _host.Port) != Error.Ok)
        {
            Fail("offline");
            return;
        }

        Use(peer);
        _connecting = ConnectTime;
    }

    /// <summary>It could not connect: the next try, or the end of it.</summary>
    private void Fail(string reason)
    {
        Close();

        if (Rejoining && _tries > 0 && reason != "full")
        {
            _wait = RejoinWait;
            return;
        }

        reason = Rejoining && reason != "full" ? "lost" : reason;
        Rejoining = false;
        Problem?.Invoke(reason);
    }

    private void Use(MultiplayerPeer peer)
    {
        var net = _net = new SceneMultiplayer { RootPath = GetPath(), MultiplayerPeer = peer };
        _net.PeerConnected += id =>
        {
            if (_net != net)
            {
                return;
            }

            if (Hosting && _others.Count >= MaxOthers)
            {
                Send(Full, id, _ => { });
                _strangers[id] = _time + 1;
                return;
            }

            if (Hosting)
            {
                _strangers[id] = _time + HelloTime;
            }

            if (peer is ENetMultiplayerPeer direct && (Hosting || id == 1))
            {
                // Notices a lost connection after 5 to 12 seconds, instead of up to 30
                direct.GetPeer((int)id)?.SetTimeout(32, 5000, 12000);
            }

            Send(Hello, id, w =>
            {
                w.Write(Game);
                w.Write(Version);
                w.Write(OwnName);
            });
        };
        _net.PeerDisconnected += OnGone;
        _net.PeerPacket += (id, packet) =>
        {
            if (_net == net) // and not one that is saying goodbye
            {
                OnPacket(id, packet);
            }
        };
        _net.ConnectedToServer += () =>
        {
            Connected = true;

            if (Rejoining)
            {
                Rejoining = false;
                AddLine(Language.T("BACK ONLINE"), NoticeColor);
            }

            Changed?.Invoke();
        };
        _net.ConnectionFailed += () => Later(net, () => Fail(RoomCode != "" ? "no_way" : "offline"));
        _net.ServerDisconnected += () => Later(net, Rejoin);
    }

    /// <summary>Not from inside the connection's own signal, and only if it is still the same one.</summary>
    private void Later(SceneMultiplayer net, Action action)
    {
        Callable.From(() =>
        {
            if (_net == net)
            {
                action();
            }
        }).CallDeferred();
    }

    /// <summary>Tries to get back in for a while.</summary>
    private void Rejoin()
    {
        Close();
        Rejoining = true;
        _tries = RejoinTries;
        _wait = RejoinWait;
        AddLine(Language.T("CONNECTION LOST. TRYING AGAIN..."), NoticeColor);
        Changed?.Invoke();
    }

    private void Close()
    {
        CloseRoom();
        _net?.MultiplayerPeer?.Close();
        _net = null;
        _strangers.Clear();
        Connected = Hosting = OthersPick = false;
        Picked = null;
        SharedLevel = null;
        _others.Clear();
    }

    public void Leave()
    {
        if (Hosting && _others.Count > 0)
        {
            // Tells the others that this is on purpose, so that they don't wait for the host to come back.
            FinishGoodbye(true);
            Send(Bye, 0, _ => { });
            _closing = _net;
            _closingTime = GoodbyeTime;
            _net = null;
        }

        Rejoining = OverWifi = false;
        RoomCode = "";
        _answers?.Stop();
        Close();
    }

    private void FinishGoodbye(bool now)
    {
        if (_closing != null && (now || _closingTime <= 0 || _closing.GetPeers().Length == 0))
        {
            _closing.MultiplayerPeer?.Close();
            _closing = null;
        }
    }

    public override void _ExitTree()
    {
        Leave();

        // The game is closing, so this is the last chance for the goodbye to arrive.
        for (var i = 0; _closing != null && i < GoodbyeTime * 200; i++)
        {
            _closing.Poll();
            FinishGoodbye(false);
            OS.DelayMsec(5);
        }

        FinishGoodbye(true);
    }

    /// <summary>What others on the same network have to enter.</summary>
    public static string LocalAddress()
    {
        try
        {
            // The address this computer would use for the internet. This only
            // asks the system which one that is; nothing is sent.
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("192.0.2.1", 9);
            return ((IPEndPoint)socket.LocalEndPoint).Address.ToString();
        }
        catch (SocketException)
        {
            return ""; // not on a network
        }
    }

    // --- Every frame ---------------------------------------------------------

    public override void _Process(double delta)
    {
        _time += delta;
        _net?.Poll();

        if (_closing != null)
        {
            _closingTime -= delta;
            _closing.Poll();
            FinishGoodbye(false);
        }

        if (_net == null)
        {
            _wait -= delta;

            if (Rejoining && _room == null && _wait <= 0)
            {
                _tries--;
                Connect();
            }

            return;
        }

        if (!Connected)
        {
            _connecting -= delta;

            if (_connecting <= 0)
            {
                Fail("offline");
            }

            return;
        }

        foreach (var other in _others.Values)
        {
            // Move smoothly to the latest place, or at once if it is far away.
            var part = Math.Abs(other.Look.X - other.X) + Math.Abs(other.Look.Y - other.Y) > 80 ? 1 : 1 - Math.Exp(-delta * 25);
            other.X += (other.Look.X - other.X) * part;
            other.Y += (other.Look.Y - other.Y) * part;
        }

        foreach (var id in _strangers.Where(s => s.Value < _time).Select(s => s.Key).ToArray())
        {
            _strangers.Remove(id);
            _net.DisconnectPeer((int)id);
        }

        _send -= delta;

        var quiet = Quiet || Own == null;

        if (_others.Count > 0 && (_send <= 0 || quiet != _wasQuiet))
        {
            _send = quiet ? QuietTime : SendTime;
            _wasQuiet = quiet;
            SendOwn();
        }
    }

    public bool Shown(Line line) => line.Until > _time;

    private static readonly Color NoticeColor = new("ffe27a");

    public void AddLine(string text, Color color)
    {
        _lines.Add(new Line(text, color, _time + ShownTime));

        if (_lines.Count > 5)
        {
            _lines.RemoveAt(0);
        }
    }

    // --- Sending -------------------------------------------------------------

    private void Send(byte kind, long to, Action<BinaryWriter> write, bool reliable = true)
    {
        var data = new MemoryStream();
        var writer = new BinaryWriter(data);
        writer.Write(kind);
        write(writer);
        _net.SendBytes(data.ToArray(), (int)to,
            reliable ? MultiplayerPeer.TransferModeEnum.Reliable : MultiplayerPeer.TransferModeEnum.UnreliableOrdered);
    }

    private void SendOwn()
    {
        var look = Quiet || Own == null ? new Appearance() : Own;

        Send(State, 0, w =>
        {
            w.Write(look.Place);
            w.Write((short)look.X);
            w.Write((short)look.Y);
            w.Write(look.Top);
            w.Write(look.Graphics);
            w.Write(look.Colors);
            var count = Math.Min(look.Sprites.Length / 4, MaxSprites);
            w.Write((byte)count);
            w.Write(look.Sprites, 0, count * 4);
        }, false);
    }

    public void Say(string text)
    {
        text = Clean(text, ChatLength);

        if (text == "" || !Connected)
        {
            return;
        }

        AddLine($"{OwnName}: {text}", Colors.White);

        if (_others.Count > 0)
        {
            Send(Chat, 0, w => w.Write(text));
        }
    }

    // --- Which save is played ------------------------------------------------

    public bool MayPick => Connected && (Hosting || OthersPick);

    /// <summary>Whether somebody else's save is being played, which this player can play along with.</summary>
    public bool CanJoinIn => Connected && Picked != null && _pickedBy != OwnId;

    public long OwnId => _net?.GetUniqueId() ?? 0;

    public void SetOthersPick(bool allowed)
    {
        OthersPick = allowed;
        _settings["online/others_pick"] = allowed ? 1 : 0;
        _settings.Save();
        SendRoom(0, true);
        Changed?.Invoke();
    }

    /// <summary>The save this player picked is the one everybody plays now, or with null it is over.</summary>
    public void PickGame(SharedGame game)
    {
        if (Hosting)
        {
            ShareGame(HostId, game);
        }
        else if (Connected)
        {
            Send(Pick, HostId, w => WriteGame(w, game));
        }
    }

    // --- Levels from the editor ------------------------------------------------

    /// <summary>The level somebody made that the host plays now, or null.</summary>
    public CustomLevel SharedLevel { get; private set; }

    /// <summary>The host started one.</summary>
    public event Action LevelShared;

    /// <summary>The host gives everybody a level, or with null says that it is over.</summary>
    public void ShareLevel(CustomLevel level)
    {
        SharedLevel = level;

        if (_others.Count > 0)
        {
            SendLevel(0, false);
        }
    }

    private void SendLevel(long to, bool late)
    {
        var packed = SharedLevel?.Pack() ?? Array.Empty<byte>();
        Send(Level, to, w =>
        {
            w.Write(late);
            w.Write(packed.Length);
            w.Write(packed);
        });
    }

    private void HearLevel(BinaryReader reader)
    {
        var late = reader.ReadBoolean();
        var packed = reader.ReadBytes(Math.Clamp(reader.ReadInt32(), 0, 1 << 18));
        SharedLevel = packed.Length > 0 ? CustomLevel.Unpack(packed) : null;
        Changed?.Invoke();

        if (SharedLevel != null && !late)
        {
            LevelShared?.Invoke();
        }
    }

    /// <summary>Back on the title screen. The room stays as it is.</summary>
    public void BackInLobby()
    {
        if (Hosting && Connected && SharedLevel != null)
        {
            ShareLevel(null);
        }

        if (Connected && Picked != null && _pickedBy == OwnId)
        {
            PickGame(null);
        }
    }

    /// <summary>The save to play along with, at the level where whoever picked it is by now.</summary>
    public SharedGame GameNow => Picked is { } game && _others.TryGetValue(_pickedBy, out var other) && other.Level is { } level ? game with { Level = level } : Picked;

    private static void WriteGame(BinaryWriter to, SharedGame game)
    {
        to.Write(game != null);
        game?.Write(to);
    }

    /// <summary>The host tells everybody, or one who is new.</summary>
    private void SendRoom(long to, bool late)
    {
        if (_others.Count > 0)
        {
            Send(Room, to, w =>
            {
                w.Write(OthersPick);
                w.Write(late);
                w.Write(_pickedBy);
                WriteGame(w, Picked);
            });
        }
    }

    private void ShareGame(long by, SharedGame game)
    {
        UseGame(by, game, false);
        SendRoom(0, false);
    }

    private void UseGame(long by, SharedGame game, bool late)
    {
        var isNew = game != null && !late;
        (Picked, _pickedBy) = (game, by);

        if (isNew && _others.TryGetValue(by, out var other))
        {
            other.Level = null;
            AddLine(Language.T($"{other.Name} STARTED {Levels.Name(game.Level)}"), NoticeColor);
        }

        Changed?.Invoke();

        // Whoever just came decides for themselves.
        if (isNew && by != OwnId)
        {
            GamePicked?.Invoke();
        }
    }

    // --- Receiving -----------------------------------------------------------

    private void OnGone(long id)
    {
        _strangers.Remove(id);

        if (_others.Remove(id, out var other))
        {
            AddLine(Language.T(other.Name + " LEFT"), NoticeColor);

            if (Hosting && Picked != null && id == _pickedBy)
            {
                ShareGame(HostId, null);
            }

            Changed?.Invoke();
        }
    }

    /// <summary>Whatever arrives was written by somebody else's program, so nothing in it is trusted.</summary>
    private void OnPacket(long id, byte[] packet)
    {
        try
        {
            var reader = new BinaryReader(new MemoryStream(packet), Encoding.UTF8);
            var kind = reader.ReadByte();

            if (kind is Bye or Full)
            {
                if (id == 1 && !Hosting)
                {
                    Later(_net, () =>
                    {
                        Leave();
                        Problem?.Invoke(kind == Full ? "full" : "closed");
                    });
                }
            }
            else if (kind == Hello)
            {
                if (packet.Length > 200 || _others.ContainsKey(id) || _others.Count >= MaxOthers || reader.ReadString() != Game)
                {
                    return;
                }

                var version = reader.ReadByte();
                var name = Clean(reader.ReadString(), NameLength);
                name = name == "" ? "PLAYER" : name;

                if (version != Version)
                {
                    AddLine(Language.T(name + " HAS ANOTHER VERSION"), Colors.White);
                    return;
                }

                var number = 1;

                while (_others.Values.Any(o => o.Number == number))
                {
                    number++;
                }

                _others[id] = new Other { Name = name, Number = number };
                _strangers.Remove(id);
                AddLine(Language.T(name + " JOINED"), NoticeColor);

                if (Hosting)
                {
                    SendRoom(id, true);

                    if (SharedLevel != null)
                    {
                        SendLevel(id, true);
                    }
                }

                Changed?.Invoke();
            }
            else if (!_others.TryGetValue(id, out var other))
            {
                return;
            }
            else if (kind == Room)
            {
                if (id == HostId && !Hosting)
                {
                    OthersPick = reader.ReadBoolean();
                    var late = reader.ReadBoolean();
                    var by = reader.ReadInt64();
                    UseGame(by, reader.ReadBoolean() ? SharedGame.Read(reader) : null, late);
                }
            }
            else if (kind == Pick)
            {
                var game = reader.ReadBoolean() ? SharedGame.Read(reader) : null;

                if (Hosting && (game == null ? _pickedBy == id : OthersPick))
                {
                    ShareGame(id, game);
                }
            }
            else if (kind == Race)
            {
                RaceHeard?.Invoke(id, reader);
            }
            else if (kind == Level)
            {
                if (id == HostId)
                {
                    HearLevel(reader);
                }
            }
            else if (kind == Battle)
            {
                BattleHeard?.Invoke(id, reader);
            }
            else if (kind == State)
            {
                var look = new Appearance
                {
                    Place = reader.ReadUInt64(),
                    X = reader.ReadInt16(),
                    Y = reader.ReadInt16(),
                    Top = Math.Min(reader.ReadByte(), (byte)32),
                    Graphics = reader.ReadByte(),
                    Colors = reader.ReadBytes(3),
                };

                var count = reader.ReadByte();
                look.Sprites = reader.ReadBytes(count * 4);

                if (look.Colors.Length != 3 || count > MaxSprites || look.Sprites.Length != count * 4)
                {
                    return;
                }

                if (look.Place != other.Look.Place)
                {
                    (other.X, other.Y) = (look.X, look.Y);
                }

                other.Look = look;

                if (look.Place != 0)
                {
                    other.Level = Math.Min((int)(byte)(look.Place >> 8), Levels.Last);
                }
            }
            else if (kind == Chat && packet.Length <= 400)
            {
                while (other.Chats.Count > 0 && other.Chats.Peek() < _time - ChatTime)
                {
                    other.Chats.Dequeue();
                }

                var text = Clean(reader.ReadString(), ChatLength);

                if (text != "" && other.Chats.Count < ChatLimit)
                {
                    other.Chats.Enqueue(_time);
                    AddLine($"{other.Name}: {text}", Main.PlayerColor(other.Number));
                }
            }
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            // Not something this game sent.
        }
    }
}

/// <summary>
/// The game's side of playing online: finds out how the player looks, and
/// draws the others who are in the same place. They cannot touch anything.
/// The ghost of the best run in Marathon is one of them.
/// </summary>
public sealed class OnlinePlayers
{
    private const ushort SpritePage = 0x0200;
    private const ushort XHi = 0x14, YHi = 0x1E, XLo = 0x28, YLo = 0x32, Ducking = 0x9A;
    private const ushort Size = 0x06F6, Graphics = 0x06F9, Palette = 0x0637;
    private const ushort CameraYHi = 0xCA, CameraYLo = 0xCB, CameraHi = 0x04BE, CameraLo = 0x04C0;
    private const ushort MainLeftHi = 0x0514, MainLeftLo = 0x050A;
    private const ushort Level = 0x0531, Area = 0x0532, InSubspaceOrJar = 0x0628;

    private readonly Nescafe.Console _console;
    private readonly CpuMemory _ram;
    private readonly Cpu _cpu;
    private readonly Smb2Code _code;
    private readonly Online _online;
    private readonly LevelRun _run;
    private bool _drawing;

    /// <summary>Which picture of the added moves shows the player now, or 0.</summary>
    public Func<int> Look { get; set; }

    public OnlinePlayers(Nescafe.Console console, Smb2Code code, Party party, Online online, LevelRun run)
    {
        _console = console;
        _ram = console.CpuMemory;
        _cpu = console.Cpu;
        _code = code;
        _online = online;
        _run = run;

        if (!code.Complete)
        {
            return;
        }

        void Hook(string name, Action action) => _cpu.SetHook(code.Offset(name), () =>
        {
            if (!party.Active)
            {
                action();
            }
        });

        Hook("HideSprites", () => _ram.ExtraSprites.Clear());
        Hook("DrawPlayer", DrawOwn);
        Hook("FrameCommon", DrawOthers);
    }

    private int X => (short)((_ram.Read(XHi) << 8) | _ram.Read(XLo));
    private int Y => (short)((_ram.Read(YHi) << 8) | _ram.Read(YLo));
    private int CameraX => (_ram.Read(CameraHi) << 8) | _ram.Read(CameraLo);
    private int CameraY => (short)((_ram.Read(CameraYHi) << 8) | _ram.Read(CameraYLo));

    /// <summary>A number that is the same for everybody in the same place, and never 0.</summary>
    private ulong Place
    {
        get
        {
            var sub = _ram.Read(InSubspaceOrJar);
            var column = sub == 2 ? ((_ram.Read(MainLeftHi) << 8) + _ram.Read(MainLeftLo) + 8) >> 4 : 0; // Subspace is a part of the level
            return 1UL | ((ulong)_ram.Read(Level) << 8) | ((ulong)_ram.Read(Area) << 16) | ((ulong)sub << 24) | ((ulong)(ushort)column << 32);
        }
    }

    /// <summary>Runs the game's routine for drawing the player, and looks at what it draws.</summary>
    private void DrawOwn()
    {
        if (_drawing || (!_online.Connected && !_run.Records))
        {
            return;
        }

        var (x, y) = (X, Y);
        var sprites = Capture().ToList();

        // One of the pictures of the added moves goes as a single sprite with its number in unused bits.
        if (sprites.Count > 0 && Look?.Invoke() is { } look and not 0)
        {
            sprites = new List<byte> { 0, 0, 0, (byte)((_ram.Read(SpritePage + 34) & 0xE3) | (look << 2)) };
        }

        _online.Own = _run.Own = new Appearance
        {
            Place = Place,
            X = x,
            Y = y,
            Top = (byte)(_ram.Read(Size) != 0 || _ram.Read(Ducking) != 0 ? 10 : 0),
            Graphics = _ram.Read(Graphics),
            Colors = new[] { _ram.Read(Palette + 1), _ram.Read(Palette + 2), _ram.Read(Palette + 3) },
            Sprites = sprites.ToArray(),
        };

        _cpu.Return();
    }

    /// <summary>Lets the game draw the player as it is in memory, and returns the sprites: across, down, tile and flags of each.</summary>
    public byte[] Capture()
    {
        var before = new byte[256];

        for (var i = 0; i < 256; i++)
        {
            before[i] = _ram.Read((ushort)(SpritePage + i));
        }

        _drawing = true;
        _cpu.Call(_code.Address("DrawPlayer"));
        _drawing = false;

        var (x, y) = (X, Y);
        var sprites = new List<byte>();

        for (var i = 0; i < 64; i++)
        {
            var at = SpritePage + (i * 4);
            var spriteY = _ram.Read((ushort)at);
            var changed = false;

            for (var j = 0; j < 4; j++)
            {
                changed |= _ram.Read((ushort)(at + j)) != before[(i * 4) + j];
            }

            if (changed && spriteY < 0xF0)
            {
                sprites.Add((byte)(sbyte)Math.Clamp(_ram.SpriteX[i] - (x - CameraX), -128, 127));
                sprites.Add((byte)(sbyte)Math.Clamp(spriteY - (y - CameraY), -128, 127));
                sprites.Add(_ram.Read((ushort)(at + 1)));
                sprites.Add(_ram.Read((ushort)(at + 2)));
            }
        }

        return sprites.ToArray();
    }

    private void DrawOthers()
    {
        var place = Place;

        if (_run.Records && _run.InLevel && _run.Best?.At(_run.Frames) is { } ghost && ghost.Place == place)
        {
            Draw(ghost, ghost.X - CameraX, ghost.Y - CameraY, true);
        }

        foreach (var other in _online.Others)
        {
            if (other.Look.Place != place)
            {
                continue;
            }

            var x = (int)Math.Round(other.X) - CameraX;
            var y = (int)Math.Round(other.Y) - CameraY;
            Draw(other.Look, x, y, false);
            _ram.ExtraSprites.Add(new ExtraSprite { Note = new Mark(other.Number, x, y - 1 + other.Look.Top, MarkKind.Name, other.Name) });
        }
    }

    public void Draw(Appearance look, int x, int y, bool faint)
    {
        for (var i = 0; i < look.Sprites.Length; i += 4)
        {
            var top = y + (sbyte)look.Sprites[i + 1];
            var tile = look.Sprites[i + 2];
            var flags = look.Sprites[i + 3];

            if ((flags & 0x1C) != 0)
            {
                if (y is > -32 and < 240)
                {
                    var sprite = MoveArt.Sprite((flags >> 2) & 7, look.Graphics, x, y, flags, (flags & 3) == 0 ? look.Colors : null);
                    sprite.Faint = faint;
                    _ram.ExtraSprites.Add(sprite);
                }

                continue;
            }

            if (top is < 0 or >= 240)
            {
                continue;
            }

            _ram.ExtraSprites.Add(new ExtraSprite
            {
                X = x + (sbyte)look.Sprites[i],
                Y = (byte)top,
                Tile = tile,
                Flags = flags,
                Faint = faint,
                Bank = tile < 0x40 && (tile & 1) == 0 ? look.Graphics % (_console.Cartridge.ChrBanks * 8) : -1,
                Colors = (flags & 3) == 0 ? look.Colors : null,
            });
        }

    }
}
