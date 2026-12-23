using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Smb2Godot;

/// <summary>
/// Writes an address and port as a code like K7QM-2XRP-9DFH, so that an IP
/// isn't in plain sight in a chat or on a stream. It is no secret: the game
/// has to turn it back to connect. The same codes as in Super Mario Bros.
/// Definitive Edition (HostCode.gd), so change both together: 60 bits, 5 per
/// character: 32 for the address, 16 for the port, and 12 to notice mistakes
/// and mix up the rest.
/// </summary>
public static class HostCode
{
    // Without I, L, O and U, which are easy to mistake for others
    private const string Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 12, PlaceBits = 48, CheckBits = 12;

    /// <summary>The code, or nothing if there can't be one.</summary>
    public static string Make(string address, int port)
    {
        if (!IsIp(address) || port is < 1 or > 65535)
        {
            return "";
        }

        var place = address.Split('.').Aggregate(0L, (all, part) => (all << 8) | long.Parse(part));
        place = (place << 16) | (uint)port;
        var check = Digest($"check{place}", CheckBits);
        var bits = (check << PlaceBits) | (place ^ Digest($"mix{check}", PlaceBits));
        var code = new string(Enumerable.Range(0, Length).Select(i => Letters[(int)(bits >> ((Length - 1 - i) * 5)) & 31]).ToArray());
        return $"{code[..4]}-{code[4..8]}-{code[8..]}";
    }

    /// <summary>The address and port, or null if this isn't a code, or has a mistake in it.</summary>
    public static (string Address, int Port)? Read(string text)
    {
        if (!LooksLikeOne(text))
        {
            return null;
        }

        var bits = Tidy(text).Aggregate(0L, (all, letter) => (all << 5) | (long)Letters.IndexOf(letter));
        var check = bits >> PlaceBits;
        var place = (bits & ((1L << PlaceBits) - 1)) ^ Digest($"mix{check}", PlaceBits);

        if (Digest($"check{place}", CheckBits) != check || (place & 0xFFFF) == 0)
        {
            return null;
        }

        return ($"{(place >> 40) & 255}.{(place >> 32) & 255}.{(place >> 24) & 255}.{(place >> 16) & 255}", (int)(place & 0xFFFF));
    }

    public static bool LooksLikeOne(string text)
    {
        var code = Tidy(text);
        return code.Length == Length && code.All(c => Letters.Contains(c));
    }

    private static string Tidy(string text)
    {
        return text.ToUpperInvariant().Replace("-", "").Replace(" ", "").Replace('O', '0').Replace('I', '1').Replace('L', '1');
    }

    private static bool IsIp(string text)
    {
        return text.Count(c => c == '.') == 3 && IPAddress.TryParse(text, out var address)
            && address.AddressFamily == AddressFamily.InterNetwork && address.ToString() == text;
    }

    /// <summary>Whether others can reach this address over the internet.</summary>
    public static bool IsPublic(string address)
    {
        if (!IsIp(address))
        {
            return false;
        }

        var parts = address.Split('.').Select(int.Parse).ToArray();
        return (parts[0], parts[1]) is not ((0 or 10 or 127 or >= 224, _) or (100, >= 64 and < 128) or (169, 254) or (172, >= 16 and < 32) or (192, 168));
    }

    /// <summary>An address on a network at home, where every device can be asked.</summary>
    public static bool IsLocal(string address) => IsIp(address) && !IsPublic(address) && !address.StartsWith("127.") && !address.StartsWith("169.254.");

    private static long Digest(string text, int bits)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return Convert.ToInt64(hash[..15], 16) & ((1L << bits) - 1);
    }
}
