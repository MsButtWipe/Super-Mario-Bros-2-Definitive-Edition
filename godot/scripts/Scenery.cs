using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Smb2Godot;

/// <summary>
/// The scenery behind the levels: where its pieces are on the screen, and that
/// of All-Stars in the colors of the NES game, for the Classic style.
/// </summary>
public sealed class Scenery
{
    /// <summary>How the scenery moves: with the level, at one speed, or each part at its own.</summary>
    public const int Fixed = 0, Basic = 1, Detailed = 2;

    // Instead of a color: see-through, one that is lighter or darker than what
    // is behind the level, and that color itself
    private const byte Nothing = 0xFF, Lighter = 0x40, Darker = 0x41, Behind = 0x42;

    // A light and a darker blue on black, but lighter and darker as above on other colors
    private const byte Ice = 0x43, IceShade = 0x44;

    private const byte Black = 0x0F, NightBlue = 0x01, LightBlue = 0x1C, DarkBlue = 0x0C;

    private readonly StylePack _pack;
    private readonly byte[][] _tiles;
    private readonly Dictionary<int, Dictionary<uint, ushort>> _cells = new();

    public Scenery(StylePack pack, byte[] file)
    {
        _pack = pack;
        using var reader = new BinaryReader(new ZLibStream(new MemoryStream(file), CompressionMode.Decompress));
        _tiles = new byte[reader.ReadUInt16()][];

        for (var i = 0; i < _tiles.Length; i++)
        {
            _tiles[i] = reader.ReadBytes(64);
        }

        for (var areas = reader.ReadUInt16(); areas > 0; areas--)
        {
            var cells = _cells[reader.ReadUInt16()] = new Dictionary<uint, ushort>();

            for (var count = reader.ReadUInt16(); count > 0; count--)
            {
                var cell = reader.ReadUInt32();
                cells[cell] = reader.ReadUInt16();
            }
        }
    }

    /// <summary>
    /// Fills a picture with the scenery in NES colors, or returns false if
    /// there is none here, as in jars, which are closed on the NES. The place is that of the level at the upper left corner.
    /// </summary>
    public bool Draw(byte[] picture, int width, int number, int left, int top, int parallax, byte behind)
    {
        if (!_pack.Areas.TryGetValue(number, out var area) || !_cells.TryGetValue(number, out var cells) || cells.Count == 0 || area.Shade > 0)
        {
            return false;
        }

        Array.Fill(picture, behind);
        var night = (behind & 0x0F) >= 0x0D;
        var lighter = night ? NightBlue : (byte)Math.Min(behind + 0x10, 0x3C);
        var darker = behind < 0x10 || night ? Black : (byte)(behind - 0x10);

        for (var layer = 1; layer >= 0; layer--)
        {
            // Light from a door is a part of the level in the NES game.
            if (area.Dark && layer == 1)
            {
                continue;
            }

            foreach (var (cell, x, y) in Pieces(area, layer, left, top, width, parallax))
            {
                if (!cells.TryGetValue(cell.Key, out var tile))
                {
                    continue;
                }

                var pixels = _tiles[tile];

                for (var line = Math.Max(0, -y); line < 8 && y + line < 240; line++)
                {
                    var row = (cell.FlipY ? 7 - line : line) * 8;
                    var at = ((y + line) * width) + x;

                    for (var across = Math.Max(0, -x); across < 8 && x + across < width; across++)
                    {
                        var color = pixels[row + (cell.FlipX ? 7 - across : across)];

                        if (color != Nothing)
                        {
                            picture[at + across] = color switch
                            {
                                Lighter => lighter,
                                Darker => darker,
                                Behind => behind,
                                Ice => night ? LightBlue : lighter,
                                IceShade => night ? DarkBlue : darker,
                                _ => color,
                            };
                        }
                    }
                }
            }
        }

        return true;
    }

    /// <summary>The cells of a layer that are on the screen, and where.</summary>
    public static IEnumerable<(StylePack.Cell Cell, int X, int Y)> Pieces(StylePack.Area area, int number, int left, int top, int width, int parallax)
    {
        var layer = area.Layers[number];
        var ratio = Ratio(area, layer.Ratio, parallax);
        var startX = area.Horizontal ? (int)MathF.Floor(left * ratio) + (int)layer.Start : left;
        var startY = area.Horizontal || area.Still ? 0 : (int)MathF.Floor((top * ratio) + layer.Start);

        for (var y = -(startY & 7); y < 240; y += 8)
        {
            var row = Within((startY + y) >> 3, layer.Height, 30);

            for (var x = -(startX & 7); x < width; x += 8)
            {
                var column = (startX + x) >> 3;
                var mirrored = false;

                if (area.Horizontal || area.Still)
                {
                    (column, mirrored) = layer.At(column);
                }
                else
                {
                    // Light falls in only once.
                    if (area.Dark && number == 1 && column is < 0 or >= 32)
                    {
                        continue;
                    }

                    // One screen wide: beside it is the same in a mirror.
                    var turn = ((column % 64) + 64) % 64;
                    mirrored = turn >= 32;
                    column = Math.Min(mirrored ? 63 - turn : turn, layer.Width - 1);
                }

                var cell = layer.Cells[(row * layer.Width) + column];

                if (!cell.IsEmpty)
                {
                    yield return (mirrored ? cell.Mirrored : cell, x, y);
                }
            }
        }
    }

    // What stands still or moves with the level does so in every case.
    private static float Ratio(StylePack.Area area, float ratio, int parallax)
    {
        if (ratio is <= 0 or >= 1)
        {
            return ratio;
        }

        return parallax switch { Fixed => 1, Basic => area.Horizontal ? 0.5f : ratio, _ => ratio };
    }

    // Beyond its ends a layer repeats its last screens.
    private static int Within(int cell, int size, int repeat)
    {
        repeat = Math.Min(repeat, size);

        if (cell < 0)
        {
            return ((cell % repeat) + repeat) % repeat;
        }

        return cell < size ? cell : size - repeat + ((cell - size) % repeat);
    }
}
