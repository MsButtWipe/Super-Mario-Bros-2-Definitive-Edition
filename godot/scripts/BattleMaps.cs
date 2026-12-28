using Godot;
using Nescafe;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// Small pictures of every area, to show where the others in a battle are, and of
/// the enemies. They are made on this device out of the player's own ROM the first
/// time someone opens the battle, in the background, and kept beside the settings.
/// </summary>
public static class BattleMaps
{
    private static string Folder => DataFolder.At("battle_maps/1");

    /// <summary>How many pixels of the level are one of the picture.</summary>
    public const int Scale = 4;

    /// <summary>Vertical areas come with their added sides, so their pictures begin further left.</summary>
    public const int TallLeft = -96;

    private const ushort ScreenKind = 0x0100, World = 0x0635, Level = 0x0531, Area = 0x0532, TransitionType = 0x0534, Pointers = 0x051D;
    private const ushort AreaTransition = 0x0627, Horizontal = 0xEC, LevelInit = 0x04E7;
    private const byte InLevel = 0xC0;

    // The two halves of each enemy, in the order of BattleField.Kinds
    private static readonly byte[][] Tiles =
    {
        new byte[] { 0xD0, 0xD2 }, new byte[] { 0xD0, 0xD2 }, new byte[] { 0xCC, 0xCE }, new byte[] { 0xC8, 0xCA }, new byte[] { 0x70, 0x72 }, new byte[] { 0x70, 0x72 }, new byte[] { 0x70, 0x72 },
        new byte[] { 0x78, 0x7A }, new byte[] { 0x78, 0x7A }, new byte[] { 0xC0, 0xC2 }, new byte[] { 0xDC, 0xDA }, new byte[] { 0xDC, 0xDA }, new byte[] { 0xA0, 0xA2 }, new byte[] { 0x80, 0x82 },
    };

    private static readonly ConcurrentDictionary<(int, int), Image> Images = new();
    private static readonly Dictionary<(int, int), (Texture2D Picture, Color Sky, bool Tall)> Shown = new();
    private static readonly Texture2D[] Enemies = new Texture2D[Tiles.Length];
    private static Task _work;

    /// <summary>Makes sure that the pictures are there, or will be soon.</summary>
    public static void Prepare(byte[] rom, Color[] palette)
    {
        if (_work != null)
        {
            return;
        }

        var folder = ProjectSettings.GlobalizePath(Folder);
        _work = Backstage.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(folder);

                if (WebPage.Is)
                {
                    for (var level = 0; level < Levels.Count; level++)
                    {
                        await Get(rom, palette, level, folder);
                    }
                }
                else
                {
                    Parallel.For(0, Levels.Count, new ParallelOptions { CancellationToken = Backstage.Token, MaxDegreeOfParallelism = Math.Clamp(System.Environment.ProcessorCount / 2, 1, 4) }, level =>
                    {
                        Thread.CurrentThread.Priority = System.Threading.ThreadPriority.BelowNormal;
                        Get(rom, palette, level, folder).GetAwaiter().GetResult(); // never waits outside of a browser
                        Thread.CurrentThread.Priority = System.Threading.ThreadPriority.Normal;
                    });
                }
            }
            catch (Exception e) when (!Backstage.Token.IsCancellationRequested)
            {
                // The battle works without them, only the others are then on a black screen.
                GD.PushWarning("No small pictures of the levels: " + e.Message);
            }

            return true;
        });
    }

    private static async Task Get(byte[] rom, Color[] palette, int level, string folder)
    {
        var done = Path.Combine(folder, $"{level}.done");

        if (File.Exists(done))
        {
            Load(folder, level);
            return;
        }

        await Make(rom, palette, level, folder);
        File.WriteAllText(done, "");
    }

    private static void Load(string folder, int level)
    {
        foreach (var file in Directory.GetFiles(folder, $"{level}_*.png"))
        {
            var image = new Image();

            if (int.TryParse(Path.GetFileNameWithoutExtension(file).Split('_')[1], out var area) && image.LoadPngFromBuffer(File.ReadAllBytes(file)) == Error.Ok)
            {
                Images[(level, area)] = image;
            }
        }
    }

    /// <summary>Goes through all areas of a level, in a game nobody sees.</summary>
    private static async Task Make(byte[] rom, Color[] palette, int level, string folder)
    {
        var console = new Nescafe.Console { DrawAction = _ => { } };

        if (!console.LoadCartridge(rom))
        {
            return;
        }

        var ram = console.CpuMemory;
        var renderer = new WideRenderer(console, palette);
        var seen = new HashSet<int> { 0 };
        var left = new Queue<(int Area, int Page)>();
        void Set(ushort at, int value) => ram.Write(at, (byte)value);

        ValueTask Frame()
        {
            console.GoUntilFrame();
            console.Apu.TakeSamples();
            return Backstage.Check();
        }

        for (var frame = 0; frame < 260; frame++)
        {
            console.Controller.setButtonState(Controller.Button.Start, frame is >= 100 and < 108);
            await Frame();
        }

        for (var frame = 0; frame < 420 && !(frame > 100 && ram.Read(ScreenKind) == InLevel); frame++)
        {
            Set(World, Levels.World(level));

            if (frame < 14)
            {
                Set(Level, level);
                Set(LevelInit, level);
            }

            console.Controller.setButtonState(Controller.Button.A, frame is >= 10 and < 18);
            await Frame();
        }

        var area = 0;

        while (true)
        {
            for (var frame = 0; frame < 24; frame++)
            {
                Set(0x85, 0x40); // nothing hurts the player
                await Frame();
            }

            if (ram.Read(ScreenKind) == InLevel && ram.Read(Level) == level && ram.Read(Area) == area)
            {
                var tall = ram.Read(Horizontal) == 0;
                var image = renderer.DrawWholeArea();
                image.ShrinkX2();
                image.ShrinkX2();
                Images[(level, area)] = image;
                File.WriteAllBytes(Path.Combine(folder, $"{level}_{area}.png"), image.SavePngToBuffer());

                for (var i = 0; i < 20; i += 2)
                {
                    var (to, place) = (ram.Read((ushort)(Pointers + i)), ram.Read((ushort)(Pointers + i + 1)));

                    if (to == level && place >> 4 < 10 && seen.Add(place >> 4))
                    {
                        left.Enqueue((place >> 4, place & 15));
                    }
                }
            }

            if (!left.TryDequeue(out var next))
            {
                return;
            }

            area = next.Area;

            // Every page leads there, whichever the player is on.
            for (var i = 0; i < 20; i += 2)
            {
                Set((ushort)(Pointers + i), level);
                Set((ushort)(Pointers + i + 1), (area << 4) | next.Page);
            }

            Set(TransitionType, 0);
            Set(AreaTransition, 1);

            var away = false;

            for (var frame = 0; frame < 400 && !(away && ram.Read(ScreenKind) == InLevel); frame++)
            {
                await Frame();
                away |= ram.Read(ScreenKind) != InLevel;
            }
        }
    }

    /// <summary>The picture of an area with the color of its sky, or null as long as there is none.</summary>
    public static (Texture2D Picture, Color Sky, bool Tall)? Get(int level, int area)
    {
        if (Shown.TryGetValue((level, area), out var found))
        {
            return found;
        }

        if (!Images.TryRemove((level, area), out var image))
        {
            return null;
        }

        return Shown[(level, area)] = (ImageTexture.CreateFromImage(image), image.GetPixel(0, 0), image.GetHeight() > 240 / Scale || image.GetWidth() == 448 / Scale);
    }

    /// <summary>An enemy, or its head, in grey.</summary>
    public static Texture2D Enemy(int kind, Cartridge rom)
    {
        if (Enemies[kind] is { } made)
        {
            return made;
        }

        var image = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);
        var colors = new[] { new Color(0, 0, 0, 0), Colors.White, new Color(0.62f, 0.62f, 0.62f), Colors.Black };

        for (var half = 0; half < 2; half++)
        {
            int tile = Tiles[kind][half];
            var bank = tile < 0x80 ? 8 : tile < 0xC0 ? 9 : 12;
            var chr = (bank * 1024) + ((tile & 0x3F) * 16);

            for (var y = 0; y < 16; y++)
            {
                var row = chr + (y & 7) + ((y & 8) * 2);
                var (low, high) = (rom.ReadChr(row), rom.ReadChr(row + 8));

                for (var x = 0; x < 8; x++)
                {
                    image.SetPixel((half * 8) + x, y, colors[((low >> (7 - x)) & 1) | (((high >> (7 - x)) & 1) << 1)]);
                }
            }
        }

        return Enemies[kind] = ImageTexture.CreateFromImage(image);
    }
}
