using Nescafe;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// Gives the game the areas of a level somebody made, at the moments it would
/// read its own out of the ROM. Everything after that is the game itself.
/// </summary>
public sealed class CustomLoader
{
    private const ushort Level = 0x0531, Area = 0x0532, Page = 0x0533, Transition = 0x0534, LevelInit = 0x04E7;
    private const ushort LevelMap = 0x6000, JarMap = 0x0700, LevelData = 0x7800, JarData = 0x7A00, EnemyData = 0x7B00, Pointers = 0x051D;
    private const ushort InSubspaceOrJar = 0x0628, PlayerXHi = 0x14, PlayerXLo = 0x28, PlayerYHi = 0x1E, PlayerYLo = 0x32;
    private const byte NoGround = 0x1F, End = 0xFF;
    private const int JarPage = 10;

    private readonly CpuMemory _ram;
    private readonly Cpu _cpu;

    /// <summary>What is being played, or null for the game's own levels.</summary>
    public Func<CustomLevel> Playing { get; init; }

    public CustomLoader(Nescafe.Console console, Smb2Code code)
    {
        _ram = console.CpuMemory;
        _cpu = console.Cpu;

        if (!Works(code))
        {
            return;
        }

        void Hook(string name, Action<CustomLevel> action) => _cpu.SetHook(code.Offset(name), () =>
        {
            if (Playing?.Invoke() is { } level)
            {
                action(level);
            }
        });

        Hook("LevelCard", GoToStart);
        Hook("CopyLevel", level => { WriteLevel(level); _cpu.Return(); });
        Hook("CopyJar", level => { WriteHeader(JarData, new byte[] { 0x18, NoGround, 0x01, 0x01 }); _cpu.Return(); });
        Hook("CopyEnemies", level => { WriteEnemies(level.Jar, true); _cpu.Return(); }); // only comes here for a jar
        Hook("LevelLoaded", WriteMap);
        Hook("JarLoaded", level => WriteTiles(level.Jar, JarMap));
        Hook("AreaStart", PlacePlayer);
    }

    public static bool Works(Smb2Code code) => code.Complete && code.Has("CopyLevel", "CopyJar", "CopyEnemies", "LevelLoaded", "JarLoaded");

    private CustomArea Here(CustomLevel level) => level.Areas[Math.Min((int)_ram.Read(Area), level.Areas.Count - 1)];

    /// <summary>The game begins every level on the first page of its first area.</summary>
    private void GoToStart(CustomLevel level)
    {
        if (_ram.Read(Area) == 0 && _ram.Read(Transition) == 0)
        {
            var page = (byte)level.Areas[0].PageAt(level.StartColumn, level.StartRow);
            _ram.Write(Page, page);
            _ram.Write(LevelInit + 2, page);
        }
    }

    private void WriteLevel(CustomLevel level)
    {
        var area = Here(level);
        var look = CustomParts.Looks[level.World][area.Look];
        _ram.Look = (look.Level * 16) + look.Area;
        WriteHeader(LevelData, new[]
        {
            (byte)((area.Tall ? 0 : 0x80) | (look.Background << 3) | look.Sprites), NoGround, (byte)((area.Pages - 1) << 4), (byte)area.Music,
        });
        WriteEnemies(area, false);
    }

    private void WriteHeader(ushort to, byte[] header)
    {
        for (var i = 0; i < 16; i++)
        {
            _ram.Write((ushort)(to + i), i < header.Length ? header[i] : End);
        }
    }

    private void WriteEnemies(CustomArea area, bool jar)
    {
        // The game counts sixteen rows to a page for the enemies, in areas that go up too.
        var pages = area.Enemies.ToLookup(e => jar ? JarPage : area.Tall ? e.Row >> 4 : e.Column >> 4);
        var at = EnemyData;

        for (var page = 0; page <= JarPage; page++)
        {
            var here = pages[page].ToList();
            _ram.Write(at++, (byte)((here.Count * 2) + 1));

            foreach (var enemy in here)
            {
                _ram.Write(at++, (byte)enemy.Type);
                _ram.Write(at++, (byte)((enemy.Column << 4) | (enemy.Row & 15)));
            }
        }
    }

    private void WriteTiles(CustomArea area, ushort to)
    {
        for (var i = 0; i < area.Tiles.Length; i++)
        {
            _ram.Write((ushort)(to + i), area.Tiles[i]);
        }
    }

    private void WriteMap(CustomLevel level)
    {
        var area = Here(level);
        WriteTiles(area, LevelMap);

        for (var page = 0; page < CustomArea.MostPages; page++)
        {
            var exit = level.Exit(area.Exits[page]);
            _ram.Write((ushort)(Pointers + (page * 2)), _ram.Read(Level));
            _ram.Write((ushort)(Pointers + (page * 2) + 1), (byte)((exit / 10 << 4) | (exit % 10)));
        }
    }

    /// <summary>The game puts the player in the middle of the page, so this moves them to the flag.</summary>
    private void PlacePlayer(CustomLevel level)
    {
        if (_ram.Read(Area) != 0 || _ram.Read(Transition) != 0 || _ram.Read(InSubspaceOrJar) != 0)
        {
            return;
        }

        var tall = level.Areas[0].Tall;
        var (x, y) = (level.StartColumn * 16, (level.StartRow * 16) - 16);
        _ram.Write(PlayerXHi, (byte)(x >> 8));
        _ram.Write(PlayerXLo, (byte)x);
        _ram.Write(PlayerYHi, (byte)(tall ? y >> 8 : 0));
        _ram.Write(PlayerYLo, (byte)y);
    }
}
