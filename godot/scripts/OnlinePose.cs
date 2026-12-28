using System;
using System.Collections.Generic;
using Nescafe;

namespace Smb2Godot;

/// <summary>Players from another computer come as sprites of the NES. This finds out who they are, and their pose.</summary>
public static class OnlinePose
{
    private const int Count = 11;
    private static readonly int[] CharacterBanks = { 0, 2, 3, 1 };
    private static readonly byte[] PoseTiles = new byte[Count * 4];
    private static Cartridge _known;

    /// <summary>Reads the four tiles of each pose, from the code that draws the player.</summary>
    public static void Learn(Nescafe.Console console)
    {
        if (_known == console.Cartridge)
        {
            return;
        }

        _known = console.Cartridge;
        Array.Clear(PoseTiles);

        for (var i = 0; i < (_known.PrgRomBanks * 0x4000) - 6; i++)
        {
            // LDA table,X / STA $0221
            if (_known.ReadPrgRom(i) == 0xBD && _known.ReadPrgRom(i + 3) == 0x8D && _known.ReadPrgRom(i + 4) == 0x21 && _known.ReadPrgRom(i + 5) == 0x02)
            {
                var table = _known.ReadPrgRom(i + 1) | (_known.ReadPrgRom(i + 2) << 8);

                for (var j = 0; j < PoseTiles.Length; j++)
                {
                    PoseTiles[j] = console.CpuMemory.Read((ushort)(table + j));
                }

                return;
            }
        }
    }

    public static bool Starts(in ExtraSprite sprite) => sprite.Tag == 0 && sprite.Art == null && sprite.Bank >= 0 && sprite.Tile < 0x40 && (sprite.Tile & 1) == 0;

    /// <summary>
    /// The tag these sprites would have in the game, their corner, and the last
    /// one that belongs to the player. Returns false if it is no pose.
    /// </summary>
    public static bool Find(List<ExtraSprite> sprites, int first, out ushort tag, out int left, out int top, out int last)
    {
        var count = 1;
        var body = sprites[first];

        while (count < 5 && first + count < sprites.Count && sprites[first + count] is { Note: null, Tag: 0 } next && Math.Abs(next.X - body.X) <= 8)
        {
            count++;
        }

        // From left to right, or from right to left if turned around
        var turned = (body.Flags & 0x40) != 0;
        Span<int> tiles = stackalloc int[4];
        left = int.MaxValue;
        top = int.MaxValue;
        last = first + count - 1;
        tag = 0;

        for (var i = 0; i < count; i++)
        {
            var part = sprites[first + i];

            if ((part.Tile & 1) == 0)
            {
                left = Math.Min(left, part.X);
                top = Math.Min(top, part.Y);
            }
        }

        for (var i = 0; i < count; i++)
        {
            var part = sprites[first + i];

            if ((part.Tile & 1) == 0)
            {
                var column = part.X > left != turned ? 1 : 0;
                tiles[(part.Y > top ? 2 : 0) + column] = part.Tile;
            }
        }

        for (var i = 0; i < Count; i++)
        {
            var same = true;

            for (var j = 0; j < 4; j++)
            {
                same &= PoseTiles[(i * 4) + j] == tiles[j];
            }

            if (same)
            {
                var character = Array.IndexOf(CharacterBanks, body.Bank & 3);
                var holding = i < 6 && (i & 1) != 0;
                tag = (ushort)(0x8000 | (i < 6 ? i & 6 : i) | (holding ? 0x10 : 0) | ((body.Bank & 4) << 3) | (character << 6));
                return true;
            }
        }

        return false;
    }
}
