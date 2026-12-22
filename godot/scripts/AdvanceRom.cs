using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>An enemy or thing of an area in Super Mario Advance; X and Y in tiles.</summary>
public readonly record struct AdvanceObject(int Type, int X, int Y);

/// <summary>An area of Super Mario Advance.</summary>
public sealed record AdvanceArea(int LastPage, int Look, ushort[] Tiles, ushort[] Pointers, AdvanceObject[] Objects);

/// <summary>
/// Reads the levels of Super Mario Advance (USA, Europe).
/// </summary>
public sealed class AdvanceRom
{
    private const int Levels = 20, AreasPerLevel = 11;
    private const int Headers = 0x36B278, Maps = 0x36B430, PagePointers = 0x3E647C, ObjectLists = 0x364D84;
    private const int NoArea = 0x20; // header of areas that are not there
    private const int EndOfObjects = 0xFF;

    /// <summary>The five Ace Coins of a level are the objects from this type on.</summary>
    public const int FirstAceCoin = 0x6F;

    private readonly byte[] _data;
    private readonly Dictionary<int, AdvanceArea> _areas = new();

    private AdvanceRom(byte[] data)
    {
        _data = data;
    }

    /// <summary>The levels in the parts of the ROM that come with the port, or null without those.</summary>
    public static AdvanceRom Open(byte[] data) => data != null ? new AdvanceRom(data) : null;

    private int Half(int at) => _data[at] | (_data[at + 1] << 8);
    private int Pointer(int at) => (Half(at) | (Half(at + 2) << 16)) - 0x8000000;

    /// <summary>An area, or null if the level has no such area.</summary>
    public AdvanceArea Area(int level, int area)
    {
        if (level is < 0 or >= Levels || area is < 0 or >= AreasPerLevel)
        {
            return null;
        }

        var index = (level * AreasPerLevel) + area;

        if (_areas.TryGetValue(index, out var known))
        {
            return known;
        }

        var header = Half(Headers + (index * 2));

        if (header == NoArea)
        {
            return _areas[index] = null;
        }

        var last = Math.Min(header >> 12, 9);
        var pointers = new ushort[10];

        for (var page = 0; page < 10; page++)
        {
            pointers[page] = (ushort)Half(PagePointers + (level * 200) + (area * 20) + (page * 2));
        }

        return _areas[index] = new AdvanceArea(last, header & 0xFFF, Tiles(index, (last + 1) * 240), pointers, Objects(index).ToArray());
    }

    // Runs of tiles: a count, a flag byte with more of the count, then the tiles.
    private ushort[] Tiles(int index, int size)
    {
        var tiles = new ushort[size];
        var at = Pointer(Maps + (index * 4));
        var done = 0;

        while (done < size)
        {
            var flags = _data[at + 1];
            var count = _data[at] | ((flags & 0x3F) << 8);
            var different = (flags & 0xC0) switch { 0x80 => 1, 0x40 => 2, _ => count };
            var total = (flags & 0xC0) == 0x40 ? count * 2 : count;
            at += 2;

            if (count == 0)
            {
                break;
            }

            for (var i = 0; i < total && done < size; i++)
            {
                tiles[done++] = (ushort)Half(at + (i % different * 2));
            }

            at += different * 2;
        }

        return tiles;
    }

    private List<AdvanceObject> Objects(int index)
    {
        var list = new List<AdvanceObject>();
        var at = Pointer(ObjectLists + (index * 4));

        while (at > 0 && Half(at) != EndOfObjects)
        {
            list.Add(new AdvanceObject(Half(at), Half(at + 2), Half(at + 4)));
            at += 6;
        }

        return list;
    }
}
