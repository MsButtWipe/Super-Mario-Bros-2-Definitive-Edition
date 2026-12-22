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
/// player hosts and the others join by address. Everybody plays a game of
/// their own, sees the others who are in the same place, and can chat.
/// </summary>
public partial class Online : Node
{
    private const string Game = "SMB2DE";
    private const byte Version = 1;
    private const int MaxOthers = 7;
    private const int MaxSprites = 24;
    private const double ConnectTime = 5;
    private const double SendTime = 1 / 30.0;
    private const double ShownTime = 6;
    private const double ChatTime = 3;  // no more than ChatLimit messages in this many seconds
    private const int ChatLimit = 5;

    public const int NameLength = 12;
    public const int ChatLength = 40;

    private const byte Hello = 1, State = 2, Chat = 3;

    public sealed class Other
    {
        public string Name;
        public int Number;
        public double X, Y;
        public Appearance Look = new();
        public readonly Queue<double> Chats = new();
    }

    public sealed record Line(string Text, Color Color, double Until);

    private readonly GameSettings _settings;
    private readonly Dictionary<long, Other> _others = new();
    private readonly List<Line> _lines = new();
    private SceneMultiplayer _net;
    private double _time;
    private double _connecting;
    private double _send;

    /// <summary>Only reachable from this computer, for testing.</summary>
    public bool Loopback { get; init; }

    public bool Active => _net != null;
    public bool Connected { get; private set; }
    public bool Hosting { get; private set; }
    public IEnumerable<Other> Others => _others.Values;
    public IReadOnlyList<Line> Lines => _lines;

    /// <summary>How this player looks now, or null when not in a level.</summary>
    public Appearance Own { get; set; }

    public event Action<string> Problem;

    /// <summary>The connection was made.</summary>
    public event Action Ready;

    public Online(GameSettings settings)
    {
        _settings = settings;
    }

    private string OwnName => Clean(_settings.OnlineName, NameLength) is { Length: > 0 } name ? name : "PLAYER";

    /// <summary>Only what the game's font can show.</summary>
    public static string Clean(string text, int length)
    {
        var clean = new string(text.ToUpperInvariant().Where(NesFont.Has).ToArray()).Trim();
        return clean.Length > length ? clean[..length] : clean;
    }

    // --- Connecting ----------------------------------------------------------

    public void Host()
    {
        var peer = new ENetMultiplayerPeer();

        if (Loopback)
        {
            peer.SetBindIP("127.0.0.1");
        }

        if (peer.CreateServer(_settings.OnlinePort, MaxOthers) != Error.Ok)
        {
            Problem?.Invoke("COULD NOT USE THIS PORT");
            return;
        }

        Use(peer);
        Hosting = Connected = true;
        Ready?.Invoke();
    }

    public void Join()
    {
        var peer = new ENetMultiplayerPeer();

        if (peer.CreateClient(_settings.OnlineAddress, _settings.OnlinePort) != Error.Ok)
        {
            Problem?.Invoke("ADDRESS NOT FOUND");
            return;
        }

        Use(peer);
        _connecting = ConnectTime;
    }

    private void Use(ENetMultiplayerPeer peer)
    {
        Leave();
        _net = new SceneMultiplayer { RootPath = GetPath(), MultiplayerPeer = peer };
        _net.PeerConnected += id => Send(Hello, id, w =>
        {
            w.Write(Game);
            w.Write(Version);
            w.Write(OwnName);
        });
        _net.PeerDisconnected += OnGone;
        _net.PeerPacket += OnPacket;
        _net.ConnectedToServer += () => { Connected = true; Ready?.Invoke(); };
        _net.ConnectionFailed += () => End("COULD NOT CONNECT");
        _net.ServerDisconnected += () => End("SERVER CLOSED");
    }

    private void End(string reason)
    {
        // Not from inside the connection's own signal.
        Callable.From(() =>
        {
            Leave();
            Problem?.Invoke(reason);
        }).CallDeferred();
    }

    public void Leave()
    {
        _net?.MultiplayerPeer?.Close();
        _net = null;
        Connected = Hosting = false;
        _others.Clear();
    }

    public override void _ExitTree() => Leave();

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
            return "127.0.0.1";
        }
    }

    // --- Every frame ---------------------------------------------------------

    public override void _Process(double delta)
    {
        _time += delta;
        _net?.Poll();

        if (_net == null)
        {
            return;
        }

        if (!Connected)
        {
            _connecting -= delta;

            if (_connecting <= 0)
            {
                Leave();
                Problem?.Invoke("COULD NOT CONNECT");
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

        _send -= delta;

        if (_send <= 0 && _others.Count > 0)
        {
            _send = SendTime;
            SendOwn();
        }
    }

    public bool Shown(Line line) => line.Until > _time;

    private void AddLine(string text, Color color)
    {
        _lines.Add(new Line(text, color, _time + ShownTime));

        if (_lines.Count > 8)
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
            reliable ? MultiplayerPeer.TransferModeEnum.Reliable : MultiplayerPeer.TransferModeEnum.UnreliableOrdered, reliable ? 0 : 1);
    }

    private void SendOwn()
    {
        var look = Own ?? new Appearance();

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

    // --- Receiving -----------------------------------------------------------

    private void OnGone(long id)
    {
        if (_others.Remove(id, out var other))
        {
            AddLine(other.Name + " LEFT", Main.PlayerColor(other.Number));
        }
    }

    /// <summary>Whatever arrives was written by somebody else's program, so nothing in it is trusted.</summary>
    private void OnPacket(long id, byte[] packet)
    {
        try
        {
            var reader = new BinaryReader(new MemoryStream(packet), Encoding.UTF8);
            var kind = reader.ReadByte();

            if (kind == Hello)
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
                    AddLine(name + " HAS ANOTHER VERSION", Colors.White);
                    return;
                }

                var number = 1;

                while (_others.Values.Any(o => o.Number == number))
                {
                    number++;
                }

                _others[id] = new Other { Name = name, Number = number };
                AddLine(name + " JOINED", Main.PlayerColor(number));
            }
            else if (!_others.TryGetValue(id, out var other))
            {
                return;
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

    private void Draw(Appearance look, int x, int y, bool faint)
    {
        for (var i = 0; i < look.Sprites.Length; i += 4)
        {
            var top = y + (sbyte)look.Sprites[i + 1];
            var tile = look.Sprites[i + 2];
            var flags = look.Sprites[i + 3];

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
