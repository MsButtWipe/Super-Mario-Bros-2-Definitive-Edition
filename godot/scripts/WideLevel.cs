using Nescafe;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// Makes the enemies of a level live in the whole wide picture. The game
/// itself brings them to life, draws them and removes them at the edges of the
/// NES screen; this moves all of that out to the edges of the view.
/// </summary>
public sealed class WideLevel
{
    // SMB2 work RAM
    private const ushort ObjectXHi = 0x0015;
    private const ushort ObjectXLo = 0x0029;
    private const ushort PlayerXHi = 0x0014;
    private const ushort PlayerXLo = 0x0028;
    private const ushort ObjectState = 0x0051;
    private const ushort MovementDirection = 0x006E; // 1 right, 2 left
    private const ushort LevelData = 0x00CC;         // pointer to the list of enemies
    private const ushort IsHorizontal = 0x00EC;
    private const ushort SpriteClipping = 0x00EE;
    private const ushort ScreenLeftHi = 0x04BE;
    private const ushort ScreenLeftLo = 0x04C0;
    private const ushort SwarmType = 0x04B9;
    private const ushort FrameCounter = 0x0010;
    private const ushort LastPage = 0x053F;
    private const ushort InSubspaceOrJar = 0x0628;
    private const ushort MainLeftHi = 0x0514; // where the camera was before Subspace
    private const ushort MainLeftLo = 0x050A;
    private const int SubspaceLeft = TallLevel.JarPage * 256;

    // How far outside the picture the game makes and removes enemies
    private const int SpawnLeft = 0x20;
    private const int SpawnRight = 0x18;
    private const int KeepAround = 0x30;

    private const int FirstSwarm = 0x47;
    private const int FirstBoss = 0x5C;

    // The game keeps level enemies in slots 0 to 4. When a wide view needs
    // more, two of the slots for thrown things are used as well.
    private static readonly int[] Slots = { 4, 3, 2, 1, 0, 6, 7 };

    private readonly Nescafe.Console _console;
    private readonly CpuMemory _ram;
    private readonly Cpu _cpu;
    private readonly Smb2Code _code;
    private readonly TallLevel _tall;

    // Columns of 16 pixels that were near the screen in the last frame
    private int _from = 1;
    private int _to;

    // With views of their own for the players, everything that is near any of them
    private readonly HashSet<int> _near = new();

    // Enemies there was no room for yet: column and place in the list
    private readonly List<(int Column, int Entry)> _waiting = new();

    /// <summary>What each view shows of the level while the picture is split, or null.</summary>
    public IReadOnlyList<PartView> Views { get; set; }

    /// <summary>How much wider than the NES screen the picture is.</summary>
    public int Extra
    {
        get => _tall.Extra;
        set => _tall.Extra = value;
    }

    public WideLevel(Nescafe.Console console, Smb2Code code)
    {
        _console = console;
        _ram = console.CpuMemory;
        _cpu = console.Cpu;
        _code = code;
        _tall = new TallLevel(console, code);

        if (!code.Complete)
        {
            return;
        }

        Hook("InitArea", InitArea);
        Hook("SpawnColumn", SpawnColumns);
        Hook("SpawnRows", SpawnRows);
        Hook("ObjectStart", () => _ram.SpriteBase = Wider ? ObjectX(_cpu.X) - Camera : null);
        Hook("ObjectsDone", () => _ram.SpriteBase = null);
        Hook("DrawPlayer", () =>
        {
            _ram.EyeSprite = -1;
            _ram.DrawingPlayer = true;

            if (_tall.Active || InSubspace)
            {
                _ram.SpriteBase = PlayerX - Camera;
            }
        });
        Hook("FrameCommon", () => { _ram.SpriteBase = null; _ram.DrawingPlayer = false; });
        Hook("HealthBar", () => _ram.SpriteShift = Extra > 0 ? HudLeft - Camera : 0); // at the edge of the picture
        Hook("HealthBarDone", () => _ram.SpriteShift = 0);
        Hook("ClipSprites", ClipSprites);
        Hook("DespawnCheck", CheckDespawn);
        Hook("FindPlayerSide", FindPlayerSide);
        Hook("BeezoDive", MoveToEdge);
        Hook("AlbatossSwarm", MoveToEdge);
        Hook("AlbatossStart", MoveToEdge);
    }

    private void Hook(string name, Action action) => _cpu.SetHook(_code.Offset(name), action);

    /// <summary>Whether the level is shown wider than the NES screen.</summary>
    public bool Active => Extra > 0 && _code.Complete && IsWide(_ram);

    /// <summary>The same, or a vertical area or Subspace with its added sides.</summary>
    public bool Wider => Active || _tall.Active || InSubspace;

    /// <summary>
    /// Vertical areas, subspace and jars are one screen wide in the game.
    /// </summary>
    public static bool IsWide(CpuMemory ram) => ram.Read(IsHorizontal) != 0 && ram.Read(InSubspaceOrJar) == 0;

    /// <summary>Whether this is Subspace, shown wider than the NES screen.</summary>
    public bool InSubspace => Extra > 0 && _code.Complete && TallLevel.IsSubspace(_ram);

    public static int LevelWidth(CpuMemory ram) => (Math.Min((int)ram.Read(LastPage), 9) + 1) * 256;

    /// <summary>
    /// How much of the extra width is left of the NES screen: the view follows
    /// the camera, but never looks past the ends of the level.
    /// </summary>
    public static int LeftPart(int camera, int levelWidth, int extra)
    {
        var width = 256 + extra;
        var left = levelWidth <= width
            ? (levelWidth - width) / 2
            : Math.Clamp(camera - (extra / 2), 0, levelWidth - width);

        return Math.Clamp(camera - left, 0, extra);
    }

    /// <summary>The first of the 16 columns of the level that are mirrored in Subspace.</summary>
    public static int SubspaceColumn(CpuMemory ram) => ((ram.Read(MainLeftHi) * 256) + ram.Read(MainLeftLo) + 8) >> 4;

    /// <summary>
    /// The same for Subspace, which shows the mirror image of what was in the
    /// picture before. Only one page is there on each side.
    /// </summary>
    public static int LeftPartInSubspace(CpuMemory ram, int extra)
    {
        var left = extra - LeftPart(SubspaceColumn(ram) * 16, LevelWidth(ram), extra);
        return extra <= 0 ? 0 : extra >= TallLevel.Furthest * 2 ? extra / 2 : Math.Clamp(left, Math.Max(0, extra - TallLevel.Furthest), Math.Min(extra, TallLevel.Furthest));
    }

    /// <summary>How far one can walk in Subspace: to the edges of the picture, or of the level.</summary>
    public (int Left, int Right) SubspaceEdges()
    {
        var (left, right) = View();
        var end = SubspaceLeft + 256 + (SubspaceColumn(_ram) * 16);
        return (Math.Max(Math.Max(left, end - LevelWidth(_ram)), SubspaceLeft - TallLevel.Furthest), Math.Min(Math.Min(right, end), SubspaceLeft + 256 + TallLevel.Furthest));
    }

    private int Camera => (_ram.Read(ScreenLeftHi) * 256) + _ram.Read(ScreenLeftLo);
    private int PlayerX => (short)((_ram.Read(PlayerXHi) * 256) + _ram.Read(PlayerXLo));
    private int ObjectX(int slot) => (short)((_ram.Read((ushort)(ObjectXHi + slot)) * 256) + _ram.Read((ushort)(ObjectXLo + slot)));

    private void SetObjectX(int slot, int x)
    {
        _ram.Write((ushort)(ObjectXHi + slot), (byte)(x >> 8));
        _ram.Write((ushort)(ObjectXLo + slot), (byte)x);
    }

    /// <summary>Whether the hearts stay where they are on the NES.</summary>
    public bool Centered { get; set; }

    /// <summary>What the hearts are placed from: the edge of the picture, or of the NES picture in its middle.</summary>
    public int HudLeft
    {
        get
        {
            // What is around a jar cannot be reached, but it is in the picture.
            var jar = _ram.Read(InSubspaceOrJar) == 1 && !_tall.Active;
            return (jar ? Camera - (Math.Max(0, Extra) / 2) : View().Left) + (Centered ? Math.Max(0, Extra) / 2 : 0);
        }
    }

    /// <summary>The view: its left and right edge in the level.</summary>
    public (int Left, int Right) View()
    {
        var camera = Camera;

        if (!Active)
        {
            if (InSubspace)
            {
                var start = camera - LeftPartInSubspace(_ram, Extra);
                return (start, start + 256 + Extra);
            }

            return _tall.Active ? (_tall.Left, _tall.Right) : (camera, camera + 256);
        }

        var left = camera - LeftPart(camera, LevelWidth(_ram), Extra);
        return (left, left + 256 + Extra);
    }

    // --- Bringing enemies to life --------------------------------------------

    /// <summary>An area starts: everything in and around the view appears.</summary>
    private void InitArea()
    {
        _waiting.Clear();
        _from = 1;
        _to = 0;

        if (!Active)
        {
            return;
        }

        var (left, right) = View();
        SetColumns(left - KeepAround, right + KeepAround);

        for (var column = _from; column <= _to; column++)
        {
            StartSwarms(column);
        }

        // What the game itself would show comes first, in case it gets crowded.
        var near = (Camera - KeepAround) >> 4;

        for (var column = near; column < near + 24; column++)
        {
            Spawn(column);
        }

        for (var column = _from; column <= _to; column++)
        {
            Spawn(column);
        }

        _near.Clear();

        for (var column = _from; column <= _to; column++)
        {
            _near.Add(column);
        }

        _cpu.Return();
    }

    /// <summary>
    /// Every frame: enemies in the columns that come near the view. The game
    /// looks at one column at the edge it moves towards.
    /// </summary>
    private void SpawnColumns()
    {
        if (!Active)
        {
            _from = 1; // look at everything again when the view gets wide
            _to = 0;
            _near.Clear();
            return;
        }

        if (Views != null)
        {
            SpawnNear();
            _cpu.Return();
            return;
        }

        _near.Clear();
        var (left, right) = View();
        var (from, to) = (_from, _to);
        SetColumns(left - SpawnLeft, right + SpawnRight);

        _waiting.RemoveAll(w => w.Column < _from || w.Column > _to);

        foreach (var (column, entry) in _waiting.ToArray())
        {
            // Not right on top of the player, now that it is late.
            if (Math.Abs((column * 16) - PlayerX) >= 0x50 && Create(column, entry))
            {
                _waiting.Remove((column, entry));
            }
        }

        for (var column = _from; column <= _to; column++)
        {
            if (column < from || column > to || column == (_ram.Read(MovementDirection) == 2 ? _from : _to))
            {
                StartSwarms(column);
                Spawn(column);
            }
        }

        _cpu.Return();
    }

    /// <summary>The same for several views, which can be anywhere.</summary>
    private void SpawnNear()
    {
        var near = new HashSet<int>();
        var edges = new HashSet<int>();

        foreach (var view in Views)
        {
            SetColumns(view.Area.Position.X - SpawnLeft, view.Area.End.X + SpawnRight);

            for (var column = _from; column <= _to; column++)
            {
                near.Add(column);
            }

            edges.Add(_from);
            edges.Add(_to);
        }

        _waiting.RemoveAll(w => !near.Contains(w.Column));

        foreach (var (column, entry) in _waiting.ToArray())
        {
            if (!InSight(column * 16) && Create(column, entry))
            {
                _waiting.Remove((column, entry));
            }
        }

        foreach (var column in near)
        {
            if (!_near.Contains(column) || (edges.Contains(column) && !InSight(column * 16)))
            {
                StartSwarms(column);
                Spawn(column);
            }
        }

        _near.Clear();
        _near.UnionWith(near);
    }

    private bool InSight(int x)
    {
        foreach (var view in Views)
        {
            if (x > view.Area.Position.X - 16 && x < view.Area.End.X)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Vertical areas: the game looks at the rows above and below its screen, this at those of every view.</summary>
    private void SpawnRows()
    {
        if (Views == null)
        {
            _near.Clear();
            return;
        }

        var near = new HashSet<int>();
        var seen = new HashSet<int>();

        foreach (var view in Views)
        {
            for (var row = Math.Max(0, (view.Area.Position.Y - SpawnLeft) >> 4); row <= Math.Min(0x9F, (view.Area.End.Y + SpawnRight) >> 4); row++)
            {
                near.Add(row);

                if ((row * 16) + 16 > view.Area.Position.Y && row * 16 < view.Area.End.Y)
                {
                    seen.Add(row);
                }
            }
        }

        foreach (var row in near)
        {
            if (!seen.Contains(row) || !_near.Contains(row))
            {
                _ram.Write(5, (byte)(row << 4));
                _ram.Write(6, (byte)(row >> 4));
                _cpu.Call(_code.Address("SpawnRow"));
            }
        }

        _near.Clear();
        _near.UnionWith(near);
        _cpu.Return();
    }

    /// <summary>Whether something across the level is in or near what is shown.</summary>
    private bool IsNear(int x, int before, int after)
    {
        if (Views != null && Active)
        {
            foreach (var view in Views)
            {
                if (x >= view.Area.Position.X - before && x < view.Area.End.X + after)
                {
                    return true;
                }
            }

            return false;
        }

        var (left, right) = View();
        return x >= left - before && x < right + after;
    }

    private void SetColumns(int left, int right)
    {
        _from = Math.Max(0, left >> 4);
        _to = Math.Min(right, LevelWidth(_ram) - 1) >> 4;
    }

    private int DataPointer => _ram.Read(LevelData) | (_ram.Read(LevelData + 1) << 8);
    private int Data(int entry) => _ram.Read((ushort)(DataPointer + (entry & 0xFF)));

    /// <summary>
    /// The level's enemies that belong to a column and are not there now. The
    /// list has a block for every page: its length, then two bytes for each.
    /// </summary>
    private IEnumerable<int> Entries(int column)
    {
        var block = 0;

        for (var page = 0; page < column >> 4; page++)
        {
            block += Data(block);
        }

        for (var i = 1; i < Data(block); i += 2)
        {
            if ((Data(block + i) & 0x80) == 0 && Data(block + i + 1) >> 4 == (column & 15))
            {
                yield return (block + i) & 0xFF;
            }
        }
    }

    private void StartSwarms(int column)
    {
        foreach (var entry in Entries(column))
        {
            if (Data(entry) is >= FirstSwarm and < FirstBoss)
            {
                _ram.Write(SwarmType, (byte)Data(entry));
            }
        }
    }

    private void Spawn(int column)
    {
        foreach (var entry in new List<int>(Entries(column)))
        {
            if (Data(entry) is < FirstSwarm or >= FirstBoss && !Create(column, entry) && !_waiting.Contains((column, entry)))
            {
                _waiting.Add((column, entry));
            }
        }
    }

    private bool Create(int column, int entry)
    {
        foreach (var slot in Slots)
        {
            if (_ram.Read((ushort)(ObjectState + slot)) != 0)
            {
                continue;
            }

            _ram.Write(5, (byte)(column << 4));
            _ram.Write(6, (byte)(column >> 4));
            _cpu.X = (byte)slot;
            _cpu.Y = (byte)entry;
            _cpu.Call(_code.Address("CreateLevelObject"));

            // The game refuses when the player is too close; then it is over.
            return true;
        }

        return false;
    }

    /// <summary>
    /// Some enemies fly in from the edge of the screen. The slot is in X.
    /// </summary>
    private void MoveToEdge()
    {
        if (!Wider)
        {
            return;
        }

        var camera = Camera;
        var (left, right) = View();
        var x = ObjectX(_cpu.X) - camera;

        if (Views != null && Active)
        {
            // From the edge of anyone's view
            var area = Views[_ram.Read(FrameCounter) / 4 % Views.Count].Area;
            SetObjectX(_cpu.X, x >= 128 ? area.End.X : area.Position.X - 16);
            return;
        }

        if (x >= 128)
        {
            SetObjectX(_cpu.X, x + right - 256);
        }
        else if (left < camera)
        {
            SetObjectX(_cpu.X, left - 16);
        }
    }

    // --- Keeping them around -------------------------------------------------

    private void ClipSprites()
    {
        if (!Wider)
        {
            return;
        }

        // Every sprite near the view can be shown in full.
        _ram.Write(SpriteClipping, (byte)(IsNear(ObjectX(_cpu.X), KeepAround - 1, 8) ? 0 : 0x0F));
        _cpu.Y = 0xFF;
        _cpu.Return();
    }

    private void CheckDespawn()
    {
        if (!Wider)
        {
            return;
        }

        if (IsNear(ObjectX(_cpu.X), KeepAround, KeepAround))
        {
            _cpu.Return();
        }
        else
        {
            _cpu.Jump(_code.Address("Despawn"));
        }
    }

    /// <summary>
    /// The game's way for an enemy in slot X to tell where the player is: Y is 1
    /// when the player is to the left, and $0F the distance. That is one byte,
    /// so a player a whole screen away would seem to be very close.
    /// </summary>
    private void FindPlayerSide()
    {
        if (!Wider)
        {
            return;
        }

        var x = ObjectX(_cpu.X);
        var away = PlayerX - x - (_cpu.C ? 0 : 1);
        _ram.Write(0x0F, (byte)(Math.Abs(away) >= 0xE0 ? 0x80 : away));
        _cpu.A = (byte)(away >> 8);
        _cpu.C = away >= 0;
        _cpu.Y = (byte)(_cpu.C ? 0 : 1);
        _cpu.Return();
    }
}
