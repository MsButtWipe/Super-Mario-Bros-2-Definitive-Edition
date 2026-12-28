using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace Smb2Godot;

/// <summary>
/// Copies one file straight between two devices of the same player on the same
/// network. Nothing in between sees it. Both sides look for each other, asking
/// every address of the network, because that opens the way back through most
/// firewalls and works on phones. Every message is encrypted and signed with
/// the key that only this account's devices know. Anything else is ignored.
/// To the device with the file: find, want {n}, thanks. From it: here {size},
/// piece {n, d}. The same as NearbyCopy.gd in Super Mario Bros. Definitive Edition.
/// </summary>
public partial class NearbyCopy : Node
{
    public const int MaxSize = 1_000_000;
    private const int Port = 25566, Piece = 800, MaxPacket = 2000, PiecesAtOnce = 16, AddressesPerFrame = 16, PacketsPerFrame = 64;
    private const double LookEvery = 2, AskEvery = 0.2, GiveUpAfter = 5;
    private const string Game = "smb2";

    private readonly PacketPeerUdp _socket = new();
    private readonly Stack<string> _toAsk = new();
    private readonly Dictionary<int, byte[]> _pieces = new();
    private List<byte[]> _keys = new();
    private byte[] _file;
    private (string Address, int Port)? _other;
    private double _lookWait, _askWait, _silence;

    /// <summary>For tests: nothing outside of this computer is asked.</summary>
    public bool Loopback { get; init; }

    /// <summary>How large the file is that is on its way, or 0.</summary>
    public int Size { get; private set; }
    public bool Delivered { get; private set; }
    public bool Active => _socket.IsBound();
    public int Percent => Size > 0 ? _pieces.Count * 100 / Count(Size) : 0;

    public event Action<byte[]> Arrived;
    public event Action Sent;

    /// <summary>Gives a file to any device that has one of these keys.</summary>
    public bool Give(byte[] file, IEnumerable<byte[]> keys) => Start(file, keys);

    public bool LookFor(byte[] key) => Start(null, new[] { key });

    private bool Start(byte[] file, IEnumerable<byte[]> keys)
    {
        Stop();
        _file = file;
        _keys = keys.Where(k => k.Length == 32).ToList();
        var here = Loopback ? "127.0.0.1" : "*";

        // A second copy of the game on this device gets another port, and finds the first one through the usual port.
        _socket.SetBroadcastEnabled(!Loopback);
        return _keys.Count > 0 && (_socket.Bind(Port, here) == Error.Ok || _socket.Bind(0, here) == Error.Ok);
    }

    public void Stop()
    {
        _socket.Close();
        _pieces.Clear();
        _toAsk.Clear();
        _other = null;
        Size = 0;
        _lookWait = 0;
        Delivered = false;
    }

    public override void _ExitTree() => Stop();

    private static int Count(int size) => (size + Piece - 1) / Piece;

    public override void _Process(double delta)
    {
        if (!Active)
        {
            return;
        }

        LookAround(delta);

        for (var i = 0; i < PacketsPerFrame && Active && _socket.GetAvailablePacketCount() > 0; i++)
        {
            var packet = _socket.GetPacket();
            var from = (_socket.GetPacketIP(), _socket.GetPacketPort());

            foreach (var key in _keys)
            {
                if (Open(key, packet) is { } message)
                {
                    using (message)
                    {
                        if (message.RootElement.ValueKind == JsonValueKind.Object && Text(message.RootElement, "game") == Game)
                        {
                            Receive(message.RootElement, key, from);
                            break;
                        }
                    }
                }
            }
        }

        if (_other != null)
        {
            _silence += delta;
            _askWait -= delta;

            if (_silence > GiveUpAfter)
            {
                _other = null;
                _lookWait = 0;
            }
            else if (_askWait <= 0)
            {
                AskForPieces();
            }
        }
    }

    // --- Finding each other --------------------------------------------------

    private void LookAround(double delta)
    {
        if (_other != null || Delivered)
        {
            return;
        }

        _lookWait -= delta;

        if (_lookWait <= 0 && _toAsk.Count == 0)
        {
            _lookWait = LookEvery;

            foreach (var place in Loopback ? new[] { "127.0.0.1" } : WifiGames.PlacesNearby())
            {
                _toAsk.Push(place);
            }
        }

        for (var i = 0; i < AddressesPerFrame && _toAsk.Count > 0; i++)
        {
            var address = _toAsk.Pop();
            _keys.ForEach(key => Greet(key, (address, Port)));
        }
    }

    private void Greet(byte[] key, (string, int) to) =>
        Send(_file == null ? new() { ["t"] = "find" } : new() { ["t"] = "here", ["size"] = _file.Length }, key, to);

    // --- Messages ------------------------------------------------------------

    private static string Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : "";

    private static int Number(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : -1;

    private void Receive(JsonElement message, byte[] key, (string, int) from)
    {
        var kind = Text(message, "t");

        if (_file == null)
        {
            if (kind == "here" && _other == null && Number(message, "size") is > 0 and <= MaxSize and var size)
            {
                if (size != Size)
                {
                    _pieces.Clear();
                }

                Size = size;
                _other = from;
                _silence = 0;
                AskForPieces();
            }
            else if (kind == "piece" && from == _other)
            {
                TakePiece(Number(message, "n"), Text(message, "d"));
            }

            return;
        }

        switch (kind)
        {
            case "find":
                Greet(key, from);
                break;

            case "want" when message.TryGetProperty("n", out var wanted) && wanted.ValueKind == JsonValueKind.Array:
                foreach (var item in wanted.EnumerateArray().Take(PiecesAtOnce))
                {
                    if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var n) && n >= 0 && n < Count(_file.Length))
                    {
                        var piece = _file.AsSpan(n * Piece, Math.Min(Piece, _file.Length - (n * Piece)));
                        Send(new() { ["t"] = "piece", ["n"] = n, ["d"] = Convert.ToBase64String(piece) }, key, from);
                    }
                }

                break;

            case "thanks" when !Delivered:
                Delivered = true;
                Sent?.Invoke();
                break;
        }
    }

    private void AskForPieces()
    {
        _askWait = AskEvery;
        var missing = Enumerable.Range(0, Count(Size)).Where(n => !_pieces.ContainsKey(n)).Take(PiecesAtOnce).ToArray();
        Send(new() { ["t"] = "want", ["n"] = missing }, _keys[0], _other.Value);
    }

    private void TakePiece(int n, string text)
    {
        var bytes = new byte[Piece];

        if (n < 0 || n >= Count(Size) || !Convert.TryFromBase64String(text, bytes, out var length) || length != Math.Min(Piece, Size - (n * Piece)))
        {
            return;
        }

        _silence = 0;
        _pieces[n] = bytes[..length];

        if (_pieces.Count == Count(Size))
        {
            var whole = _pieces.OrderBy(p => p.Key).SelectMany(p => p.Value).ToArray();

            // Said more than once, because a message can get lost.
            for (var i = 0; i < 3; i++)
            {
                Send(new() { ["t"] = "thanks" }, _keys[0], _other.Value);
            }

            Stop();
            Arrived?.Invoke(whole);
        }
        else if (_pieces.Count % PiecesAtOnce == 0)
        {
            AskForPieces();
        }
    }

    private void Send(Dictionary<string, object> message, byte[] key, (string Address, int Port) to)
    {
        message["game"] = Game;

        if (_socket.SetDestAddress(to.Address, to.Port) == Error.Ok)
        {
            _socket.PutPacket(Close(key, JsonSerializer.SerializeToUtf8Bytes(message, SaveJson.Default.DictionaryStringObject)));
        }
    }

    // --- Encryption: a random start, the text in AES-256-CBC, and an HMAC of both

    private static byte[] PartKey(byte[] key, string use) => HMACSHA256.HashData(key, System.Text.Encoding.UTF8.GetBytes(use));

    private static byte[] Close(byte[] key, byte[] text)
    {
        using var aes = Aes.Create();
        aes.Key = PartKey(key, "hide");
        var start = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        var packet = start.Concat(aes.EncryptCbc(text, start)).ToArray();
        return packet.Concat(HMACSHA256.HashData(PartKey(key, "sign"), packet)).ToArray();
    }

    private static JsonDocument Open(byte[] key, byte[] packet)
    {
        if (packet.Length is < 64 or > MaxPacket || packet.Length % 16 != 0
            || !CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(PartKey(key, "sign"), packet.AsSpan(..^32)), packet.AsSpan(^32..)))
        {
            return null;
        }

        try
        {
            using var aes = Aes.Create();
            aes.Key = PartKey(key, "hide");
            return JsonDocument.Parse(aes.DecryptCbc(packet.AsSpan(16..^32), packet.AsSpan(..16)));
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            return null;
        }
    }
}
