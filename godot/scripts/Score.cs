using Nescafe;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// Points, which the NES game does not have. Enemies beaten shortly after one
/// another are worth more and more, with a rising note, up to an extra life.
/// </summary>
public sealed class Score
{
    private const ushort State = 0x51, Type = 0x90, Health = 0x0465;
    private const ushort CherryCount = 0x062A, SlotMachineCoins = 0x062B, MostHearts = 0x04C3;
    private const byte Alive = 1, Dead = 2;
    private const byte Heart = 0, Birdo = 0x1C;
    private const int ComboTime = 90;
    private const int Most = 9_999_990;

    private static readonly int[] Worth = { 100, 200, 400, 800, 1000, 2000, 4000, 8000 };
    private static readonly HashSet<int> Bosses = new() { 0x1D, 0x1F, 0x21, 0x2A, 0x2C };

    // Notes of a rising scale, for each enemy of a combo
    private static readonly float[] Notes = { 523.25f, 587.33f, 659.25f, 698.46f, 783.99f, 880f, 987.77f, 1046.5f };

    private readonly Extras _game;
    private readonly byte[] _states = new byte[Extras.Slots];
    private readonly byte[] _types = new byte[Extras.Slots];
    private readonly byte[] _healths = new byte[Extras.Slots];
    private readonly List<(string Text, int X, int Y, int Until)> _popups = new();
    private int _lastHit = -1000;
    private int _cherries, _coins, _hearts;
    private float _note;
    private double _phase;
    private int _noteLeft;

    private const int NoteLength = 6000;

    public Score(Extras game) => _game = game;

    /// <summary>Points made in this level.</summary>
    public int Current { get; private set; }

    /// <summary>Points made since the game was started.</summary>
    public int Total { get; set; }

    /// <summary>Enemies beaten in a row.</summary>
    public int Combo { get; private set; }

    public bool Active => _game.Kind == RunKind.ChallengeHunt || _game.On("gameplay/score");

    public void NewLevel()
    {
        Current = 0;
        _popups.Clear();
        Combo = 0;
        _cherries = _game.Ram.Read(CherryCount);
        _coins = _game.Ram.Read(SlotMachineCoins);
        _hearts = _game.Ram.Read(MostHearts);
    }

    /// <summary>Adds points, and shows them where they were made.</summary>
    public void Add(int points, int x, int y)
    {
        if (!Active)
        {
            return;
        }

        Current = Math.Min(Current + points, Most);
        Total = Math.Min(Total + points, Most);

        if (Total >= 100000 && _game.Kind == RunKind.Story)
        {
            _game.Reach("score");
        }

        Say(points.ToString(), x, y);
    }

    /// <summary>Shows words that rise and are gone.</summary>
    public void Say(string text, int x, int y)
    {
        _popups.Add((text, x + _game.CameraX, y + _game.CameraY, _game.Frame + 40));
    }

    public void Tick()
    {
        if (Combo > 0 && _game.Frame - _lastHit > ComboTime)
        {
            Combo = 0;
        }

        for (var slot = 0; slot < Extras.Slots; slot++)
        {
            Watch(slot);
        }

        var (x, y) = (0, 0);

        foreach (var place in _game.Players())
        {
            (x, y) = place;
            break;
        }

        CountUp(CherryCount, ref _cherries, 100, x, y);
        CountUp(SlotMachineCoins, ref _coins, 200, x, y);
        CountUp(MostHearts, ref _hearts, 1000, x, y);
        _popups.RemoveAll(p => p.Until <= _game.Frame);
    }

    private void CountUp(ushort address, ref int before, int points, int x, int y)
    {
        var now = _game.Ram.Read(address);

        if (now == before + 1)
        {
            Add(points, x, y);
        }

        before = now;
    }

    private void Watch(int slot)
    {
        var state = _game.Get(State, slot);
        var type = _game.Get(Type, slot);
        var health = _game.Get(Health, slot);
        var (stateBefore, typeBefore, healthBefore) = (_states[slot], _types[slot], _healths[slot]);
        (_states[slot], _types[slot], _healths[slot]) = (state, type, health);

        var kind = Plain(typeBefore);

        if (stateBefore != Alive || !IsEnemy(kind) || !Active)
        {
            return;
        }

        var (x, y) = _game.ObjectPlace(slot);

        // Every eighth enemy or so turns into a heart at once.
        if ((state == Dead && Plain(type) == kind) || (state == Alive && type == Heart))
        {
            if (kind == Birdo || Bosses.Contains(kind))
            {
                Add(kind == Birdo ? 1000 : 5000, x, y);
                return;
            }

            Hit(x, y);
        }
        else if (state == Alive && Plain(type) == kind && health == healthBefore - 1)
        {
            Add(200, x, y);
        }
    }

    private void Hit(int x, int y)
    {
        _lastHit = _game.Frame;
        Combo++;
        Play(Math.Min(Combo, Notes.Length) - 1);

        if (Combo >= Worth.Length)
        {
            _game.OneUp();
            _game.Reach("combo");
            Say("1UP", x, y);
            return;
        }

        Add(Worth[Combo - 1], x, y);
    }

    /// <summary>Whether a type of object is an enemy or a boss.</summary>
    public static bool IsFoe(int type) => IsEnemy(Plain(type)) || Bosses.Contains(Plain(type));

    // Boss rooms have a second set of numbers for the same enemies.
    private static int Plain(int type) => type >= 0x5C ? type - 0x40 : type;

    private static bool IsEnemy(int kind) => kind is (>= 0x01 and <= 0x10) or 0x12 or 0x13 or 0x14 or 0x17 or 0x18 or 0x19 or 0x1A
        or 0x1C or 0x1D or 0x1F or 0x21 or (>= 0x23 and <= 0x26) or (>= 0x29 and <= 0x2C) or (>= 0x2E and <= 0x31);

    public void Draw()
    {
        foreach (var (text, x, y, until) in _popups)
        {
            _game.Show(new Points(text, x - _game.CameraX, y - _game.CameraY - ((40 - until + _game.Frame) / 2)));
        }
    }

    // --- Sound ---------------------------------------------------------------

    private void Play(int note)
    {
        _note = Notes[note];
        _noteLeft = NoteLength;
        _phase = 0;
    }

    /// <summary>Mixes the note of a combo into the sound of the game.</summary>
    public void Mix(float[] samples, float volume)
    {
        for (var i = 0; i < samples.Length && _noteLeft > 0; i++, _noteLeft--)
        {
            _phase += _note / Apu.SampleRate;
            var wave = (_phase % 1) < 0.25 ? 0.75f : -0.25f;
            samples[i] += wave * 0.12f * volume * _noteLeft / NoteLength;
        }
    }
}
