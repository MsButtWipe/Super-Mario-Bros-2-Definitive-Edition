using System;
using System.Collections.Generic;
using System.IO;

namespace Smb2Godot;

/// <summary>Applies IPS and BPS patches, the formats SMB2 mods come in.</summary>
public static class RomPatcher
{
    public static byte[] Apply(byte[] rom, byte[] patch)
    {
        if (StartsWith(patch, "PATCH"))
        {
            return ApplyIps(rom, patch);
        }

        if (StartsWith(patch, "BPS1"))
        {
            return ApplyBps(rom, patch);
        }

        throw new InvalidDataException("Not an IPS or BPS patch.");
    }

    private static bool StartsWith(byte[] data, string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (i >= data.Length || data[i] != text[i])
            {
                return false;
            }
        }

        return true;
    }

    private static byte[] ApplyIps(byte[] rom, byte[] patch)
    {
        var output = new List<byte>(rom);
        var position = 5;

        int Read(int count)
        {
            var value = 0;

            for (var i = 0; i < count; i++)
            {
                value = (value << 8) | patch[position++];
            }

            return value;
        }

        while (true)
        {
            var offset = Read(3);

            if (offset == 0x454F46) // "EOF"
            {
                if (patch.Length - position >= 3)
                {
                    var length = Read(3);

                    if (length < output.Count)
                    {
                        output.RemoveRange(length, output.Count - length);
                    }
                }

                return output.ToArray();
            }

            var size = Read(2);
            var run = size == 0;

            if (run)
            {
                size = Read(2);
            }

            var fill = run ? (byte)Read(1) : (byte)0;

            while (output.Count < offset + size)
            {
                output.Add(0);
            }

            for (var i = 0; i < size; i++)
            {
                output[offset + i] = run ? fill : patch[position++];
            }
        }
    }

    private static byte[] ApplyBps(byte[] rom, byte[] patch)
    {
        if (patch.Length < 19)
        {
            throw new InvalidDataException("The patch is incomplete.");
        }

        var position = 4;
        var end = patch.Length - 12;

        long Number()
        {
            long data = 0, shift = 1;

            while (true)
            {
                var x = patch[position++];
                data += (x & 0x7F) * shift;

                if ((x & 0x80) != 0)
                {
                    return data;
                }

                shift <<= 7;
                data += shift;
            }
        }

        long Offset()
        {
            var data = Number();
            return (data & 1) != 0 ? -(data >> 1) : data >> 1;
        }

        if (Crc32(rom) != BitConverter.ToUInt32(patch, end))
        {
            throw new InvalidDataException("The patch is for a different ROM.");
        }

        Number(); // source size, already covered by the checksum
        var targetSize = Number();

        if (targetSize > 16 * 1024 * 1024)
        {
            throw new InvalidDataException("The patched ROM is too large.");
        }

        var output = new byte[targetSize];
        var metadata = (int)Number(); // read first: Number() moves position too
        position += metadata;

        long written = 0, sourceOffset = 0, targetOffset = 0;

        while (position < end)
        {
            var command = Number();
            var length = (command >> 2) + 1;

            switch (command & 3)
            {
                case 0:
                    for (; length > 0; length--, written++) output[written] = rom[written];
                    break;

                case 1:
                    for (; length > 0; length--) output[written++] = patch[position++];
                    break;

                case 2:
                    sourceOffset += Offset();
                    for (; length > 0; length--) output[written++] = rom[sourceOffset++];
                    break;

                case 3:
                    targetOffset += Offset();
                    for (; length > 0; length--) output[written++] = output[targetOffset++];
                    break;
            }
        }

        if (Crc32(output) != BitConverter.ToUInt32(patch, end + 4))
        {
            throw new InvalidDataException("The patched ROM is damaged.");
        }

        return output;
    }

    public static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;

        foreach (var b in data)
        {
            crc ^= b;

            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
