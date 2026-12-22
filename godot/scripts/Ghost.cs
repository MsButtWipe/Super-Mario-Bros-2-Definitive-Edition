using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace Smb2Godot;

/// <summary>A recorded run through a level: how the player looked in every second frame.</summary>
public sealed class Ghost
{
    public const int Step = 2;          // frames between two looks
    private const byte Format = 1;
    private const int MaxLooks = 20000; // over ten minutes
    private const int MaxPoses = 4000;

    private readonly List<Appearance> _looks = new();

    public int Count => _looks.Count;
    public Appearance At(int frame) => frame / Step is var i && i >= 0 && i < _looks.Count ? _looks[i] : null;

    /// <summary>Remembers the look at a frame. Every frame may be offered.</summary>
    public void Record(int frame, Appearance look)
    {
        if (frame / Step == _looks.Count && _looks.Count < MaxLooks)
        {
            _looks.Add(look ?? new Appearance());
        }
    }

    // The same few poses come back all the time, so each is written only once.
    private static string PoseKey(Appearance a) => $"{a.Top}.{a.Graphics}.{Convert.ToHexString(a.Colors)}.{Convert.ToHexString(a.Sprites)}";

    public string Save()
    {
        var poses = new Dictionary<string, int>();
        var list = new List<Appearance>();

        foreach (var look in _looks)
        {
            if (poses.TryAdd(PoseKey(look), list.Count))
            {
                list.Add(look);
            }
        }

        var data = new MemoryStream();

        using (var writer = new BinaryWriter(new GZipStream(data, CompressionLevel.SmallestSize)))
        {
            writer.Write(list.Count);

            foreach (var pose in list)
            {
                writer.Write(pose.Top);
                writer.Write(pose.Graphics);
                writer.Write(pose.Colors);
                writer.Write((byte)(pose.Sprites.Length / 4));
                writer.Write(pose.Sprites);
            }

            writer.Write(_looks.Count);

            foreach (var look in _looks)
            {
                writer.Write((ushort)poses[PoseKey(look)]);
                writer.Write(look.Place);
                writer.Write((short)look.X);
                writer.Write((short)look.Y);
            }
        }

        return JsonSerializer.Serialize(new PackedGhost(Format, Convert.ToBase64String(data.ToArray())), SaveJson.Default.PackedGhost);
    }

    /// <summary>Reads a recording, or returns null if there is none that can be used. It may come from an account, so nothing in it is trusted.</summary>
    public static Ghost Load(string text)
    {
        if (text == null)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(text);

            if (json.RootElement.GetProperty("format").GetInt32() != Format)
            {
                return null;
            }

            using var reader = new BinaryReader(new GZipStream(new MemoryStream(json.RootElement.GetProperty("data").GetBytesFromBase64()), CompressionMode.Decompress));
            var poses = new Appearance[Limit(reader.ReadInt32(), MaxPoses)];

            for (var i = 0; i < poses.Length; i++)
            {
                poses[i] = new Appearance { Top = Math.Min(reader.ReadByte(), (byte)32), Graphics = reader.ReadByte(), Colors = Bytes(reader, 3) };
                poses[i].Sprites = Bytes(reader, reader.ReadByte() * 4);
            }

            var ghost = new Ghost();
            var count = Limit(reader.ReadInt32(), MaxLooks);

            for (var i = 0; i < count; i++)
            {
                var pose = poses[reader.ReadUInt16()];
                ghost._looks.Add(new Appearance
                {
                    Top = pose.Top, Graphics = pose.Graphics, Colors = pose.Colors, Sprites = pose.Sprites,
                    Place = reader.ReadUInt64(), X = reader.ReadInt16(), Y = reader.ReadInt16(),
                });
            }

            return ghost;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or IOException or InvalidDataException or FormatException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static int Limit(int count, int most) => count >= 0 && count <= most ? count : throw new InvalidDataException();

    private static byte[] Bytes(BinaryReader reader, int count) => reader.ReadBytes(count) is var bytes && bytes.Length == count ? bytes : throw new InvalidDataException();
}
