using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Smb2Godot;

/// <summary>
/// A resource pack that is a folder of pictures and a list of colors, which
/// the player can change with any program. A new one starts with everything
/// from the player's own copy of the game. Files that are missing or can't be
/// read leave the game as it is.
/// </summary>
public static class FolderPack
{
    private const string Info = "pack_info.json", Colors = "colors.json";
    private const int SheetSize = 4096, Tiles = 256, Side = 128;

    // One picture for each 4 KB of graphics. The ones that aren't named here show Mario asleep.
    private static readonly string[] Names =
    {
        "characters", "characters small", "things and enemies", "enemies", "levels 1", "levels 2",
        "level tiles 1", "level tiles 2", "level tiles 3", "level tiles 4", "title", "ending", "ending characters",
        "title and story", "character select and bonus", "unused", "level cards 1", "level cards 2", "credits 1", "credits 2",
    };

    // Quarters of a picture where two tiles belong on top of each other, as the game draws things that move.
    private static readonly Dictionary<int, int> Tall = new()
    {
        [0] = 15, [1] = 15, [2] = 15, [3] = 15, [4] = 15, [5] = 15, [10] = 4, [12] = 1, [13] = 4, [14] = 5, [18] = 15, [19] = 15,
    };

    private static readonly string[] Areas = { "day", "night", "underground", "jar", "castle", "boss", "subspace" };
    private static readonly string[] ThingAreas = { "things outside", "things underground", "things with a boss" };
    private static readonly string[] Characters = { "Mario", "Princess", "Toad", "Luigi" };

    // How these colors begin in the game
    private static readonly byte[] WorldStart = { 0x21, 0x30, 0x12, 0x0F, 0x21, 0x30, 0x16, 0x0F, 0x21, 0x27, 0x17, 0x0F };
    private static readonly byte[] CharacterStart = { 0x0F, 0x01, 0x16, 0x27, 0x0F, 0x06, 0x25, 0x36 };

    public static bool IsPack(string path) => File.Exists(Path.Combine(path, Info));

    /// <summary>Everything in the folder of the mods that can be turned on.</summary>
    public static List<string> List(string folder)
    {
        return Directory.Exists(folder)
            ? Directory.GetFiles(folder).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".ips" or ".bps").Concat(Directory.GetDirectories(folder).Where(IsPack))
                .Select(Path.GetFileName).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
            : new();
    }

    private static string PictureName(int sheet) => $"{sheet:00} {(sheet < Names.Length ? Names[sheet] : "dream")}.png";

    private static int ChrStart(byte[] rom) => 16 + ((rom[6] & 4) != 0 ? 512 : 0) + (rom[4] * 16384);

    private static (int X, int Y) Place(int sheet, int tile)
    {
        var tall = (Tall.GetValueOrDefault(sheet) >> (tile / 64) & 1) != 0;
        return tall ? (tile % 32 / 2 * 8, ((tile / 32 * 2) + (tile & 1)) * 8) : (tile % 16 * 8, tile / 16 * 8);
    }

    /// <summary>Makes a new pack, and returns its name.</summary>
    public static string Create(string folder, byte[] rom)
    {
        var name = "new_pack";

        for (var i = 2; Directory.Exists(Path.Combine(folder, name)); i++)
        {
            name = "new_pack_" + i;
        }

        var place = Path.Combine(folder, name);
        Directory.CreateDirectory(place);
        var start = ChrStart(rom);

        for (var sheet = 0; start + ((sheet + 1) * SheetSize) <= rom.Length && sheet < rom[5] * 2; sheet++)
        {
            var bytes = rom.AsSpan(start + (sheet * SheetSize), SheetSize);

            if (bytes.IndexOfAnyExcept((byte)0) < 0)
            {
                continue;
            }

            var pixels = new byte[Side * Side];

            for (var tile = 0; tile < Tiles; tile++)
            {
                var (left, top) = Place(sheet, tile);

                for (var i = 0; i < 64; i++)
                {
                    var (x, y) = (i % 8, i / 8);
                    var low = bytes[(tile * 16) + y] >> (7 - x) & 1;
                    var high = bytes[(tile * 16) + y + 8] >> (7 - x) & 1;
                    pixels[((top + y) * Side) + left + x] = (byte)((low + (high * 2)) * 85);
                }
            }

            using var image = Image.CreateFromData(Side, Side, false, Image.Format.L8, pixels);

            if (image.SavePng(Path.Combine(place, PictureName(sheet))) != Error.Ok)
            {
                throw new IOException("A picture could not be saved.");
            }
        }

        if (ColorLists(rom) is { Count: > 0 } lists)
        {
            var text = lists.Select(l => $"  \"{l.Name}\": \"{string.Join(' ', rom.Skip(l.At).Take(l.Count).Select(b => b.ToString("X2")))}\"");
            File.WriteAllText(Path.Combine(place, Colors), "{\n" + string.Join(",\n", text) + "\n}\n");
        }

        File.WriteAllText(Path.Combine(place, "HOW TO.txt"), HowTo);

        // Last, because this is what makes it a pack.
        File.WriteAllText(Path.Combine(place, Info), "{\n  \"name\": \"New Pack\",\n  \"description\": \"Template, give me a description!\",\n  \"author\": \"Me, until you change it\",\n  \"version\": \"1.0\"\n}\n");
        return name;
    }

    private const string HowTo = """
        HOW TO MAKE A RESOURCE PACK

        Rename this folder. Its name is what you see in the game.

        THE PICTURES
        Change them with any drawing program, and keep their names and their size of 128 x 128.
        Every pixel is one of four shades, which the game turns into colors:
          black       the background, or see-through
          dark grey   the first color
          light grey  the second color
          white       the third color
        Other shades become the nearest of these. Delete the pictures you didn't change.
        They are used by the Classic Game Style. The other styles have their own art.

        THE COLORS
        colors.json has the colors of the levels and characters, as numbers of the NES palette
        from 00 to 3F. Each group of four numbers belongs together. FF stays as it is.

        IN THE GAME
        Turn your pack on under Settings, Resource Packs. After a change, turn it off,
        leave the settings, and turn it on again.

        Only share pictures that you drew yourself.

        """;

    // Where the lists of colors are
    private static List<(string Name, int At, int Count)> ColorLists(byte[] rom)
    {
        var lists = new List<(string, int, int)>();
        var prg = rom.AsSpan(0, Math.Min(rom.Length, ChrStart(rom)));
        var at = prg.IndexOf(WorldStart);

        for (var world = 1; at > 0 && world <= 7; world++)
        {
            foreach (var area in Areas)
            {
                lists.Add(($"World {world} {area}", at, 16));
                at += 16;
            }

            foreach (var area in ThingAreas)
            {
                lists.Add(($"World {world} {area}", at, 12));
                at += 12;
            }
        }

        at = prg.IndexOf(CharacterStart);

        for (var i = 0; at > 0 && i < Characters.Length; i++)
        {
            lists.Add((Characters[i], at + (i * 4), 4));
        }

        return lists;
    }

    /// <summary>Puts a pack on a game. The original says where things are, because another pack may have changed them.</summary>
    public static byte[] Apply(byte[] rom, byte[] original, string place)
    {
        var changed = (byte[])rom.Clone();
        var start = ChrStart(rom);

        for (var sheet = 0; start + ((sheet + 1) * SheetSize) <= rom.Length; sheet++)
        {
            var path = Path.Combine(place, PictureName(sheet));

            if (!File.Exists(path))
            {
                continue;
            }

            using var image = new Image();

            if (image.LoadPngFromBuffer(File.ReadAllBytes(path)) != Error.Ok || image.GetWidth() != Side || image.GetHeight() != Side)
            {
                throw new InvalidDataException(PictureName(sheet) + " is not a picture of 128 x 128");
            }

            image.Convert(Image.Format.Rgba8);
            Draw(image.GetData(), changed.AsSpan(start + (sheet * SheetSize), SheetSize), sheet);
        }

        var colors = Path.Combine(place, Colors);

        if (File.Exists(colors))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(colors));

            foreach (var (name, at, count) in ColorLists(original))
            {
                if (at + count <= start && json.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                {
                    var numbers = value.GetString().Split(' ', StringSplitOptions.RemoveEmptyEntries);

                    for (var i = 0; i < Math.Min(count, numbers.Length); i++)
                    {
                        if (original[at + i] != 0xFF && byte.TryParse(numbers[i], System.Globalization.NumberStyles.HexNumber, null, out var number) && number < 0x40)
                        {
                            changed[at + i] = number;
                        }
                    }
                }
            }
        }

        return changed;
    }

    private static void Draw(byte[] pixels, Span<byte> bytes, int sheet)
    {
        bytes.Clear();

        for (var tile = 0; tile < Tiles; tile++)
        {
            var (left, top) = Place(sheet, tile);

            for (var i = 0; i < 64; i++)
            {
                var (x, y) = (i % 8, i / 8);
                var at = (((top + y) * Side) + left + x) * 4;
                var light = pixels[at + 3] < 128 ? 0 : ((pixels[at] * 299) + (pixels[at + 1] * 587) + (pixels[at + 2] * 114)) / 1000;
                var shade = (light + 42) / 85;
                bytes[(tile * 16) + y] |= (byte)((shade & 1) << (7 - x));
                bytes[(tile * 16) + y + 8] |= (byte)((shade >> 1) << (7 - x));
            }
        }
    }
}
