using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// Plays the songs and sounds of a Game Boy Advance game that uses Nintendo's
/// usual sound program: notes for sampled instruments, and for the four voices
/// of the older Game Boy. Makes 44100 stereo samples a second.
/// </summary>
public sealed class GbaSound
{
    public const int Rate = 44100;

    private const double FramesPerSecond = 59.7275;
    private const int MixRate = 10512; // what the game mixes at
    private const int Voices = 8;      // sampled notes at the same time
    private const int TempoUnit = 150;
    private const int MiddleKey = 60;
    private const int Square1 = 1, Square2 = 2, Wave = 3, Noise = 4;
    private const float OldVoiceLevel = 1 / 4f; // a loud old voice next to a loud sample

    // How long to wait, and how long notes are, in steps of a song
    private static readonly byte[] Lengths =
    {
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24,
        28, 30, 32, 36, 40, 42, 44, 48, 52, 54, 56, 60, 64, 66, 68, 72, 76, 78, 80, 84, 88, 90, 92, 96,
    };

    private static readonly double[] Duties = { 0.125, 0.25, 0.5, 0.75 };

    private enum Stage { Attack, Decay, Sustain, Release, Off }

    private sealed class Track
    {
        public int At, Wait, Volume = 100, Pan, Bend, BendRange = 2, KeyShift, Tune, Priority;
        public int Modulation, ModulationKind, LfoSpeed = 22, LfoDelay, LfoWait, LfoPhase, LfoValue;
        public int Voice, Repeats, Last, Key = 60, Velocity = 127, Extra;
        public int EchoVolume, EchoLength;
        public readonly Stack<int> Returns = new();
        public bool Done;
    }

    private sealed class Player
    {
        public Track[] Tracks;
        public int Song, Priority, Tempo = TempoUnit, Clock, Instruments;
    }

    private sealed class Note
    {
        public Player Player;
        public Track Track;
        public int Key, PlayedKey, Velocity, Left, Pan, Priority;
        public Stage Stage = Stage.Attack;
        public int Attack, Decay, Sustain, Release;
        public int Level, Goal, Low, Count, Echo;
        public float VolumeLeft, VolumeRight;

        // Sampled
        public int Data, Size, Loop = -1;
        public bool Fixed;
        public double Place, Step;
        public double BaseRate;

        // Older voices
        public int Kind, Shape;
        public double Phase;
        public int Register = 0x7FFF;
        public bool Short;
    }

    private readonly byte[] _rom;
    private readonly int _songs;
    private readonly int _count;
    private readonly Dictionary<int, Player> _players = new();
    private readonly List<int> _finished = new();
    private readonly List<Note> _notes = new();
    private readonly Note[] _old = new Note[5];
    private double _toFrame;
    private int _oddFrame;

    // The echo of the last few frames
    private readonly float[] _past = new float[Rate / 4];
    private int _pastAt;
    private float _reverb;

    public GbaSound(byte[] rom, int songs, int count)
    {
        _rom = rom;
        _songs = songs;
        _count = count;
    }

    /// <summary>Starts a song. It takes the place of the one before it of the same kind.</summary>
    public void Play(int song)
    {
        if (song < 0 || song >= _count)
        {
            return;
        }

        var head = Pointer(_songs + (song * 8));
        var place = Half(_songs + (song * 8) + 4);
        Stop(place);

        if (head <= 0 || _rom[head] == 0)
        {
            return;
        }

        var player = new Player { Song = song, Priority = _rom[head + 2], Instruments = Pointer(head + 4), Tracks = new Track[_rom[head]] };

        for (var i = 0; i < player.Tracks.Length; i++)
        {
            player.Tracks[i] = new Track { At = Pointer(head + 8 + (i * 4)) };
        }

        if ((_rom[head + 3] & 0x80) != 0)
        {
            _reverb = (_rom[head + 3] & 0x7F) / 512f;
        }

        _players[place] = player;
    }

    public void StopAll()
    {
        foreach (var place in new List<int>(_players.Keys))
        {
            Stop(place);
        }
    }

    /// <summary>Whether a song has not ended yet.</summary>
    public bool Playing(int song)
    {
        foreach (var player in _players.Values)
        {
            if (player.Song == song)
            {
                return true;
            }
        }

        return false;
    }

    private void Stop(int place)
    {
        if (!_players.Remove(place, out var player))
        {
            return;
        }

        foreach (var note in _notes)
        {
            Release(note, note.Player == player);
        }

        foreach (var note in _old)
        {
            Release(note, note?.Player == player);
        }
    }

    private static void Release(Note note, bool really)
    {
        if (really && note.Stage < Stage.Release)
        {
            note.Stage = Stage.Release;
            note.Count = note.Release;
        }
    }

    private int Half(int at) => _rom[at] | (_rom[at + 1] << 8);
    private int Word(int at) => Half(at) | (Half(at + 2) << 16);
    private int Pointer(int at) => Word(at) - 0x8000000;

    // --- Songs ---------------------------------------------------------------

    private void Frame()
    {
        foreach (var (place, player) in _players)
        {
            player.Clock += player.Tempo;

            while (player.Clock >= TempoUnit)
            {
                player.Clock -= TempoUnit;

                if (!Tick(player))
                {
                    _finished.Add(place);
                    break;
                }
            }
        }

        foreach (var place in _finished)
        {
            _players.Remove(place);
        }

        _finished.Clear();

        for (var i = _notes.Count - 1; i >= 0; i--)
        {
            Update(_notes[i]);
            StepSampled(_notes[i]);

            if (_notes[i].Stage == Stage.Off)
            {
                _notes.RemoveAt(i);
            }
        }

        _oddFrame = (_oddFrame + 1) % 15;

        for (var i = Square1; i <= Noise; i++)
        {
            if (_old[i] == null)
            {
                continue;
            }

            Update(_old[i]);
            StepOld(_old[i]);

            if (_oddFrame == 0 && _old[i].Stage != Stage.Off)
            {
                StepOld(_old[i]); // 64 times a second
            }

            if (_old[i].Stage == Stage.Off)
            {
                _old[i] = null;
            }
        }
    }

    private bool Tick(Player player)
    {
        foreach (var note in _notes)
        {
            CountDown(note, player);
        }

        foreach (var note in _old)
        {
            if (note != null)
            {
                CountDown(note, player);
            }
        }

        var playing = false;

        foreach (var track in player.Tracks)
        {
            if (track.Done)
            {
                continue;
            }

            for (var guard = 0; track.Wait == 0 && !track.Done && guard < 1000; guard++)
            {
                Command(player, track);
            }

            if (track.Done)
            {
                continue;
            }

            playing = true;
            track.Wait--;
            Wobble(track);
        }

        return playing;
    }

    private static void CountDown(Note note, Player player)
    {
        if (note.Player == player && note.Left > 0 && --note.Left == 0)
        {
            Release(note, true);
        }
    }

    private static void Wobble(Track track)
    {
        if (track.LfoSpeed == 0 || track.Modulation == 0)
        {
            track.LfoValue = 0;
        }
        else if (track.LfoWait > 0)
        {
            track.LfoWait--;
        }
        else
        {
            track.LfoPhase = (track.LfoPhase + track.LfoSpeed) & 0xFF;
            var wave = (sbyte)(byte)(track.LfoPhase - 64) < 0 ? (sbyte)track.LfoPhase : 128 - track.LfoPhase;
            track.LfoValue = (track.Modulation * wave) >> 6;
        }
    }

    private void Command(Player player, Track track)
    {
        int command = _rom[track.At];

        if (command < 0x80)
        {
            command = track.Last; // the same command again
        }
        else
        {
            track.At++;

            if (command >= 0xBD)
            {
                track.Last = command;
            }
        }

        if (command >= 0xCF)
        {
            StartNote(player, track, command == 0xCF ? 0 : Lengths[command - 0xCF]);
            return;
        }

        switch (command)
        {
            case >= 0x80 and <= 0xB0:
                track.Wait = Lengths[command - 0x80];
                break;
            case 0xB2:
                track.At = Pointer(track.At);
                break;
            case 0xB3:
                track.Returns.Push(track.At + 4);
                track.At = Pointer(track.At);
                break;
            case 0xB4:
                if (track.Returns.Count > 0)
                {
                    track.At = track.Returns.Pop();
                }
                break;
            case 0xB5:
                Repeat(track);
                break;
            case 0xB9:
                track.At += 3; // for games that talk to their songs
                break;
            case 0xBA:
                track.Priority = Next(track);
                break;
            case 0xBB:
                player.Tempo = Next(track) * 2;
                break;
            case 0xBC:
                track.KeyShift = (sbyte)Next(track);
                break;
            case 0xBD:
                track.Voice = Next(track);
                break;
            case 0xBE:
                track.Volume = Next(track);
                break;
            case 0xBF:
                track.Pan = Next(track) - 64;
                break;
            case 0xC0:
                track.Bend = Next(track) - 64;
                break;
            case 0xC1:
                track.BendRange = Next(track);
                break;
            case 0xC2:
                track.LfoSpeed = Next(track);
                break;
            case 0xC3:
                track.LfoDelay = Next(track);
                break;
            case 0xC4:
                track.Modulation = Next(track);
                break;
            case 0xC5:
                track.ModulationKind = Next(track);
                break;
            case 0xC8:
                track.Tune = Next(track) - 64;
                break;
            case 0xCD:
                Extended(track);
                break;
            case 0xCE:
                EndTie(track);
                break;
            default:
                track.Done = true;
                break;
        }
    }

    private int Next(Track track) => _rom[track.At++];

    private void Repeat(Track track)
    {
        var times = Next(track);

        if (times == 0 || ++track.Repeats < times)
        {
            track.At = Pointer(track.At);
        }
        else
        {
            track.Repeats = 0;
            track.At += 4;
        }
    }

    private void Extended(Track track)
    {
        var kind = _rom[track.At] < 0x80 || track.Extra == 0 ? Next(track) : track.Extra;

        switch (kind)
        {
            case 8:
                track.EchoVolume = Next(track);
                break;
            case 9:
                track.EchoLength = Next(track);
                break;
            default:
                track.At++;
                break;
        }
    }

    private void EndTie(Track track)
    {
        if (_rom[track.At] < 0x80)
        {
            track.Key = Next(track);
        }

        foreach (var note in _notes)
        {
            Release(note, note.Track == track && note.Key == track.Key && note.Left == 0);
        }

        foreach (var note in _old)
        {
            Release(note, note?.Track == track && note.Key == track.Key && note.Left == 0);
        }
    }

    private void StartNote(Player player, Track track, int length)
    {
        if (_rom[track.At] < 0x80)
        {
            track.Key = Next(track);

            if (_rom[track.At] < 0x80)
            {
                track.Velocity = Next(track);

                if (_rom[track.At] < 0x80)
                {
                    length += Next(track);
                }
            }
        }

        var voice = player.Instruments + (track.Voice * 12);
        var key = track.Key;
        var pan = 0;

        if ((_rom[voice] & 0x40) != 0)
        {
            voice = Pointer(voice + 4) + (_rom[Pointer(voice + 8) + key] * 12);
        }
        else if ((_rom[voice] & 0x80) != 0)
        {
            voice = Pointer(voice + 4) + (key * 12);
            key = _rom[voice + 1];

            if ((_rom[voice + 3] & 0x80) != 0)
            {
                pan = (_rom[voice + 3] - 0xC0) * 2;
            }
        }

        var kind = _rom[voice] & 7;
        var data = Word(voice + 4);

        var note = new Note
        {
            Player = player,
            Track = track,
            Key = track.Key,
            PlayedKey = key,
            Velocity = track.Velocity,
            Left = length,
            Pan = pan,
            Priority = Math.Min(player.Priority + track.Priority, 255),
            Attack = _rom[voice + 8],
            Decay = _rom[voice + 9],
            Sustain = _rom[voice + 10],
            Release = _rom[voice + 11],
            Kind = kind,
        };

        track.LfoWait = track.LfoDelay;

        if (track.LfoDelay > 0)
        {
            track.LfoPhase = 0;
            track.LfoValue = 0;
        }

        if (kind == 0)
        {
            StartSampled(note, data - 0x8000000, (_rom[voice] & 8) != 0);
        }
        else if (kind <= Noise && (_old[kind] == null || _old[kind].Stage >= Stage.Release || _old[kind].Priority <= note.Priority))
        {
            note.Shape = kind == Wave ? data - 0x8000000 : data & 3;
            note.Short = (data & 1) != 0;
            note.Count = note.Attack;
            note.Stage = Stage.Attack;
            _old[kind] = note;
        }
    }

    private void StartSampled(Note note, int wave, bool sameSpeed)
    {
        if (wave <= 0 || wave + 16 >= _rom.Length)
        {
            return;
        }

        note.Data = wave + 16;
        note.Size = Word(wave + 12);
        note.Loop = (_rom[wave + 3] & 0xC0) != 0 ? Word(wave + 8) : -1;
        note.BaseRate = Word(wave + 4) / 1024.0;
        note.Fixed = sameSpeed;

        if (_notes.Count >= Voices)
        {
            var least = 0;

            for (var i = 1; i < _notes.Count; i++)
            {
                var (a, b) = (_notes[i], _notes[least]);
                var (free, freeBefore) = (a.Stage >= Stage.Release, b.Stage >= Stage.Release);

                if ((free && !freeBefore) || (free == freeBefore && a.Priority < b.Priority))
                {
                    least = i;
                }
            }

            if (_notes[least].Stage < Stage.Release && _notes[least].Priority > note.Priority)
            {
                return;
            }

            _notes.RemoveAt(least);
        }

        _notes.Add(note);
    }

    // --- Notes ---------------------------------------------------------------

    /// <summary>Works out how loud and how high a note is now.</summary>
    private void Update(Note note)
    {
        var track = note.Track;
        var level = track.Volume * 2;

        if (track.ModulationKind == 1)
        {
            level = (level * (track.LfoValue + 128)) >> 7;
        }

        var pan = track.Pan * 2;

        if (track.ModulationKind == 2)
        {
            pan += track.LfoValue;
        }

        pan = Math.Clamp(pan, -128, 127);
        var right = ((pan + 128) * level) >> 8;
        var left = ((127 - pan) * level) >> 8;
        right = Math.Min(((128 + note.Pan) * note.Velocity * right) >> 14, 255);
        left = Math.Min(((127 - note.Pan) * note.Velocity * left) >> 14, 255);

        var pitch = ((track.Tune + (track.Bend * track.BendRange)) * 4) + (track.KeyShift << 8);

        if (track.ModulationKind == 0)
        {
            pitch += 16 * track.LfoValue;
        }

        var key = Math.Max(note.PlayedKey + (pitch / 256.0), 0);

        if (note.Kind == 0)
        {
            note.VolumeLeft = left / 256f;
            note.VolumeRight = right / 256f;
            note.Step = (note.Fixed ? MixRate : note.BaseRate * Math.Pow(2, (key - MiddleKey) / 12)) / Rate;
            return;
        }

        note.Goal = Math.Min((left + right) / 16, 15);
        note.Low = ((note.Goal * note.Sustain) + 15) >> 4;
        note.VolumeLeft = right / 2 >= left && right >= left ? 0 : 1;
        note.VolumeRight = left / 2 >= right && left > right ? 0 : 1;

        var frequency = 440 * Math.Pow(2, (key - 69) / 12);
        note.Step = note.Kind switch
        {
            Wave => frequency / 2 / Rate,
            Noise => NoiseRate((int)key) / Rate,
            _ => frequency / Rate,
        };
    }

    // The higher the key, the shorter the steps of the noise.
    private static double NoiseRate(int key)
    {
        var index = Math.Clamp(key - 21, 0, 59);
        var (shift, ratio) = index < 56 ? (13 - (index / 4), 7 - (index % 4)) : (0, 59 - index);
        return 524288.0 / (ratio == 0 ? 0.5 : ratio) / (2 << shift);
    }

    private static void StepSampled(Note note)
    {
        switch (note.Stage)
        {
            case Stage.Attack:
                note.Level += note.Attack;

                if (note.Level >= 255)
                {
                    note.Level = 255;
                    note.Stage = Stage.Decay;
                }
                break;

            case Stage.Decay:
                note.Level = (note.Level * note.Decay) >> 8;

                if (note.Level <= note.Sustain)
                {
                    note.Level = note.Sustain;
                    note.Stage = note.Sustain == 0 ? Stage.Off : Stage.Sustain;
                }
                break;

            case Stage.Release:
                if (note.Echo > 0)
                {
                    note.Stage = --note.Echo == 0 ? Stage.Off : Stage.Release;
                    break;
                }

                note.Level = (note.Level * note.Release) >> 8;

                if (note.Level <= note.Track.EchoVolume)
                {
                    note.Level = note.Track.EchoVolume;
                    note.Echo = note.Level == 0 ? 0 : note.Track.EchoLength;
                    note.Stage = note.Echo == 0 ? Stage.Off : Stage.Release;
                }
                break;
        }
    }

    // Older voices go up and down in 15 steps, some frames apart.
    private static void StepOld(Note note)
    {
        if (note.Stage == Stage.Sustain)
        {
            note.Level = note.Low;
            return;
        }

        if (note.Stage == Stage.Attack && note.Attack == 0)
        {
            note.Level = note.Goal;
            note.Stage = Stage.Decay;
            note.Count = note.Decay;
        }

        if (note.Count > 0)
        {
            note.Count--;

            if (note.Count > 0)
            {
                return;
            }
        }

        switch (note.Stage)
        {
            case Stage.Attack:
                note.Count = note.Attack;

                if (++note.Level >= note.Goal)
                {
                    note.Level = note.Goal;
                    note.Stage = Stage.Decay;
                    note.Count = note.Decay;
                }
                break;

            case Stage.Decay:
                note.Count = note.Decay;

                if (note.Decay == 0 || --note.Level <= note.Low)
                {
                    note.Level = note.Low;
                    note.Stage = note.Sustain == 0 ? Stage.Off : Stage.Sustain;
                }
                break;

            case Stage.Release:
                note.Count = note.Release;

                if (note.Release == 0 || --note.Level <= 0)
                {
                    note.Stage = Stage.Off;
                }
                break;
        }
    }

    // --- Mixing --------------------------------------------------------------

    public (float Left, float Right) Sample()
    {
        _toFrame -= FramesPerSecond / Rate;

        if (_toFrame <= 0)
        {
            _toFrame += 1;
            Frame();
        }

        var (left, right) = (0f, 0f);

        foreach (var note in _notes)
        {
            var value = SampledValue(note) * note.Level / 255f;
            left += value * note.VolumeLeft;
            right += value * note.VolumeRight;
        }

        if (_reverb > 0)
        {
            const int frame = (int)(Rate / FramesPerSecond);
            var echo = (Past(frame * 9) + Past(frame * 8)) * _reverb;
            left += echo;
            right += echo;
        }

        _past[_pastAt] = left + right;
        _pastAt = (_pastAt + 1) % _past.Length;

        for (var i = Square1; i <= Noise; i++)
        {
            if (_old[i] is { } note)
            {
                var value = OldValue(note) * note.Level / 15f * OldVoiceLevel;
                left += value * note.VolumeLeft;
                right += value * note.VolumeRight;
            }
        }

        return (left, right);
    }

    private float Past(int back) => _past[(_pastAt - back + _past.Length) % _past.Length];

    private float SampledValue(Note note)
    {
        if (note.Place >= note.Size)
        {
            if (note.Loop < 0 || note.Loop >= note.Size)
            {
                note.Stage = Stage.Off;
                return 0;
            }

            note.Place = note.Loop + ((note.Place - note.Loop) % (note.Size - note.Loop));
        }

        var at = (int)note.Place;
        var next = at + 1 < note.Size ? at + 1 : note.Loop >= 0 ? note.Loop : at;
        var part = (float)(note.Place - at);
        note.Place += note.Step;
        var (a, b) = ((sbyte)_rom[note.Data + at], (sbyte)_rom[note.Data + next]);
        return (a + ((b - a) * part)) / 128f;
    }

    private float OldValue(Note note)
    {
        switch (note.Kind)
        {
            case Noise:
                return NoiseValue(note);

            case Wave:
                note.Phase = (note.Phase + note.Step) % 1;
                var at = (int)(note.Phase * 32);
                var two = _rom[note.Shape + (at / 2)];
                return (((at & 1) == 0 ? two >> 4 : two & 15) / 7.5f) - 1;

            default:
                // How much of this sample the wave is up, which keeps high notes clean.
                var duty = Duties[note.Shape];
                var (from, to) = (note.Phase, note.Phase + note.Step);
                note.Phase = to % 1;
                var up = Up(to, duty) - Up(from, duty);
                return (float)((2 * up / note.Step) - 1);
        }
    }

    private static double Up(double phase, double duty) => (Math.Floor(phase) * duty) + Math.Min(phase % 1, duty);

    private static float NoiseValue(Note note)
    {
        note.Phase += note.Step;
        var steps = (int)note.Phase;
        note.Phase -= steps;

        if (steps == 0)
        {
            return (note.Register & 1) == 0 ? 1 : -1;
        }

        var sum = 0;

        for (var i = 0; i < steps; i++)
        {
            var bit = (note.Register ^ (note.Register >> 1)) & 1;
            note.Register = (note.Register >> 1) | (bit << 14);

            if (note.Short)
            {
                note.Register = (note.Register & ~0x40) | (bit << 6);
            }

            sum += (note.Register & 1) == 0 ? 1 : -1;
        }

        return (float)sum / steps;
    }
}
