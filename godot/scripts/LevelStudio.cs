using Godot;
using Nescafe;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// The pictures of the editor: every tile and enemy as the game shows them in an
/// area's look and in the player's Game Style. They are taken in the background,
/// in a game nobody sees that runs on the player's own ROM.
/// </summary>
public sealed class LevelStudio
{
    private const ushort ScreenKind = 0x0100, World = 0x0635, Level = 0x0531, LevelInit = 0x04E7, Hurt = 0x85;
    private const ushort State = 0x51, Type = 0x90, SpawnsDoor = 0x049B, DataOffset = 0x0441, CurrentObject = 0x12;
    private const ushort XHi = 0x15, XLo = 0x29, YHi = 0x1F, YLo = 0x33;
    private const byte InLevel = 0xC0, NoData = 0xFF;
    private const ushort Timer = 0x86, Swarm = 0x04B9;
    private const int Bomb = 0x37, BobOmb = 0x09, ShyGuy = 0x01, ShyGuyJar = 0x15, BobOmbJar = 0x16;
    private const int Slots = 9, Slot = 3, Floor = 13, PlaceX = 256 + 112, PlaceY = (Floor - 1) * 16, Left = 40, Right = 184, Most = 64;

    // Some only come out after a while, or blink.
    private static readonly int[] Looks = { 3, 6, 12, 24, 40 };

    public sealed class Pictures
    {
        /// <summary>All 256 tiles, 16 in a row.</summary>
        public ImageTexture Tiles { get; set; }

        /// <summary>The enemies, and where they stand compared to their tile.</summary>
        public Dictionary<int, (ImageTexture Picture, Vector2 Offset)> Enemies { get; } = new();
    }

    private sealed record Shot(Image Tiles, Dictionary<int, (Image, Vector2)> Enemies);

    private readonly byte[] _rom;
    private readonly Color[] _palette;
    private readonly Styles _styles;
    private readonly Dictionary<(int, int, int), Pictures> _done = new();
    private readonly Dictionary<(int, int, int), Task<Shot>> _making = new();

    public LevelStudio(byte[] rom, Color[] palette, Styles styles) => (_rom, _palette, _styles) = (rom, palette, styles);

    /// <summary>The pictures of a look, or null until they are ready.</summary>
    public Pictures Get(int world, int look, int style)
    {
        var key = (world, look, style);

        if (_done.TryGetValue(key, out var pictures))
        {
            return pictures;
        }

        if (!_making.TryGetValue(key, out var work))
        {
            _styles.Rom(style); // loads it here, since it is shared
            _making[key] = Backstage.Run(() => Take(world, look, style));
            return null;
        }

        if (!work.IsCompleted)
        {
            return null;
        }

        _making.Remove(key);
        pictures = new Pictures();

        if (work.IsCompletedSuccessfully && work.Result is { } shot)
        {
            pictures.Tiles = ImageTexture.CreateFromImage(shot.Tiles);

            foreach (var (type, (image, offset)) in shot.Enemies)
            {
                pictures.Enemies[type] = (ImageTexture.CreateFromImage(image), offset);
            }
        }
        else
        {
            GD.PushWarning("No pictures for the editor: " + work.Exception?.InnerException);
        }

        return _done[key] = pictures;
    }

    private static CustomLevel Set(int world, int look)
    {
        var area = new CustomArea { Look = look, Tiles = CustomArea.Empty(2) };

        for (var tile = 0; tile < CustomArea.PageSize; tile++)
        {
            area.Tiles[tile] = (byte)tile;
        }

        for (var tile = CustomArea.PageSize; tile < 256; tile++)
        {
            area.Tiles[tile] = (byte)tile;
        }

        for (var column = 16; column < 32; column++)
        {
            area.Tiles[area.Index(column, Floor)] = 0xD5;
        }

        // The player waits at the right, out of the picture.
        return new CustomLevel { World = world, StartColumn = 30, StartRow = Floor - 1, Areas = { area } };
    }

    private async Task<Shot> Take(int world, int look, int style)
    {
        var console = new Nescafe.Console { DrawAction = _ => { } };

        if (!console.LoadCartridge(_rom))
        {
            return null;
        }

        var level = Set(world, look);
        var code = new Smb2Code(console.Cartridge);
        _ = new CustomLoader(console, code) { Playing = () => level };
        console.Ppu.AllSprites = true;
        var ram = console.CpuMemory;
        void Put(int at, int value) => ram.Write((ushort)at, (byte)value);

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

        for (var frame = 0; frame < 480 && !(frame > 100 && ram.Read(ScreenKind) == InLevel); frame++)
        {
            Put(World, world);

            if (frame < 14)
            {
                Put(Level, Levels.At(world, 0));
                Put(LevelInit, Levels.At(world, 0));
            }

            console.Controller.setButtonState(Controller.Button.A, frame is >= 10 and < 18);
            await Frame();
        }

        if (ram.Read(ScreenKind) != InLevel)
        {
            return null;
        }

        int? wanted = null;
        console.Cpu.SetHook(code.Offset("ObjectStart"), () =>
        {
            if (wanted is not { } type)
            {
                return;
            }

            wanted = null;
            var cpu = console.Cpu;
            var (a, x, y, current) = (cpu.A, cpu.X, cpu.Y, ram.Read(CurrentObject));
            Put(CurrentObject, Slot);
            Put(State + Slot, 1);
            Put(Type + Slot, type);
            Put(SpawnsDoor + Slot, 0);

            void Stand()
            {
                Put(XHi + Slot, PlaceX >> 8);
                Put(XLo + Slot, PlaceX & 255);
                Put(YHi + Slot, 0);
                Put(YLo + Slot, PlaceY);
            }

            Stand();
            (cpu.A, cpu.X) = ((byte)type, Slot);
            cpu.CallAside(code.Address("InitEnemy"));
            Stand(); // some that fly begin at an edge of the screen

            if (type is Bomb or BobOmb)
            {
                Put(Timer + Slot, 0xFF); // so that it doesn't go off
            }

            Put(DataOffset + Slot, NoData);
            Put(CurrentObject, current);
            (cpu.A, cpu.X, cpu.Y) = (a, x, y);
        });

        void Clear()
        {
            for (var slot = 0; slot < Slots; slot++)
            {
                Put(State + slot, 0);
            }

            Put(Swarm, 0); // nothing goes on coming
            Put(Hurt, 0x40);
        }

        for (var frame = 0; frame < 30; frame++)
        {
            Clear();
            await Frame();
        }

        var renderer = new WideRenderer(console, _palette) { Style = _styles.Renderer(console, style), Still = true };

        if (renderer.Style != null)
        {
            renderer.Style.ShowScenery = false;
        }

        // The tiles, from two pages under each other into one square
        var whole = renderer.DrawWholeArea();
        var tiles = Image.CreateEmpty(256, 256, false, Image.Format.Rgba8);
        tiles.BlitRect(whole, new Rect2I(0, 0, 256, 240), Vector2I.Zero);
        tiles.BlitRect(whole, new Rect2I(256, 0, 256, 16), new Vector2I(0, 240));

        // The renderer only knows the screen after some frames, and the player is still on the way in.
        for (var frame = 0; frame < 40; frame++)
        {
            Clear();
            await Frame();
        }

        var empty = renderer.Picture();
        var enemies = new Dictionary<int, (Image, Vector2)>();

        foreach (var type in CustomParts.Groups.SelectMany(g => g.Parts).Where(p => p.IsEnemy && !CustomParts.IsSwarm(p.Enemy) && CustomParts.Fits(p, world)).Select(p => p.Enemy).Distinct())
        {
            Clear();
            await Frame();
            wanted = type >= 0x5C ? type - 0x40 : type; // those of the bosses that guard a door
            var passed = 0;

            foreach (var look2 in Looks)
            {
                for (; passed < look2; passed++)
                {
                    Put(Hurt, 0x40);
                    await Frame();
                }

                if (ram.Read(ScreenKind) == InLevel && Cut(renderer.Picture(), empty) is { } cut)
                {
                    enemies[type] = cut;
                    break;
                }
            }
        }

        // These can't be seen themselves, only what comes out of them.
        foreach (var (jar, inside) in new[] { (ShyGuyJar, ShyGuy), (BobOmbJar, BobOmb) })
        {
            if (enemies.TryGetValue(inside, out var picture))
            {
                enemies[jar] = picture;
            }
        }

        return new Shot(tiles, enemies);
    }

    /// <summary>What is there that was not before: the enemy, without the player and the hearts.</summary>
    private static (Image, Vector2)? Cut(byte[] now, byte[] before)
    {
        var (left, top, right, bottom) = (int.MaxValue, int.MaxValue, -1, -1);
        bool Differs(int at) => now[at] != before[at] || now[at + 1] != before[at + 1] || now[at + 2] != before[at + 2];

        for (var y = 16; y < Floor * 16; y++) // the tiles in the first row may move
        {
            for (var x = Left; x < Right; x++)
            {
                if (Differs(((y * 256) + x) * 4))
                {
                    (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
                }
            }
        }

        if (right < 0)
        {
            return null;
        }

        var size = new Vector2I(Math.Min(right - left + 1, Most), Math.Min(bottom - top + 1, Most));
        var image = Image.CreateEmpty(size.X, size.Y, false, Image.Format.Rgba8);

        for (var y = 0; y < size.Y; y++)
        {
            for (var x = 0; x < size.X; x++)
            {
                var at = (((top + y) * 256) + left + x) * 4;

                if (Differs(at))
                {
                    image.SetPixel(x, y, Color.Color8(now[at], now[at + 1], now[at + 2]));
                }
            }
        }

        // Those that came in from an edge are shown on their tile.
        var offset = new Vector2(left - (PlaceX - 256), top - PlaceY);
        return (image, Math.Abs(offset.X) > 40 || Math.Abs(offset.Y) > 56 ? new Vector2(8 - (size.X / 2), 16 - size.Y) : offset);
    }
}
