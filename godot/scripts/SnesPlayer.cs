using System;

namespace Smb2Godot;

/// <summary>
/// The sound part of Super Mario All-Stars with the sounds of Super Mario
/// Bros. 2 in it, and the way the game talks to it.
/// </summary>
public sealed class SnesPlayer
{
    private const int MusicPort = 2, StickyPort = 3;
    private const byte FirstCommand = 0xF0;
    private const float Level = 2.6f; // these sounds are quiet next to the NES

    // Pieces of the ROM: where in the sound memory, where in the ROM, how long
    private static readonly (int To, int From, int Length)[] Pieces =
    {
        (0x3C00, 0x58004, 0x70), (0x4000, 0x58078, 0x7C20), (0x3D00, 0x3FC04, 0x9C), (0x3EE8, 0x3FCA4, 0x18),
        (0x0500, 0x3FCC0, 0x340), (0x0840, 0x1D8000, 0x1DCF), (0xC000, 0xFC004, 0x2CCE),
    };

    private readonly SnesSound _sound = new();
    private readonly byte[] _next = new byte[4];
    private readonly byte[] _sent = new byte[4];
    private readonly int[] _waited = new int[4];
    private int _musicLeft;
    private byte _turn;
    private double _at = 1;
    private (float Left, float Right) _from, _to;

    public SnesPlayer(byte[] rom)
    {
        foreach (var (to, from, length) in Pieces)
        {
            Array.Copy(rom, from, _sound.Ram, to, length);
        }

        _sound.Start(0x500);

        // The program needs a moment before it listens.
        for (var i = 0; i < SnesSound.Rate / 20; i++)
        {
            _sound.Sample();
        }
    }

    public void Play(int port, byte sound) => _next[port] = sound;

    /// <summary>Once a frame: hands over new sounds, and takes back those that were heard.</summary>
    public void Tick()
    {
        for (var port = 0; port < 4; port++)
        {
            if (port == MusicPort)
            {
                TickMusic();
                continue;
            }

            var sound = _next[port];
            _next[port] = 0;

            if (sound != 0)
            {
                if (port == StickyPort && sound is 0x01 or 0x05 or 0x06 or 0x4A)
                {
                    _turn ^= 0x80; // so that the same sound twice is not missed
                    sound |= _turn;
                }

                _sound.Send(port, sound);
                _sent[port] = (byte)(port == 1 ? sound & 0x0F : port == StickyPort ? sound & 0x7F : sound);
                _waited[port] = 0;
                continue;
            }

            var answer = _sound.Answer(port);

            if ((port == StickyPort ? answer & 0x7F : answer) == _sent[port] || ++_waited[port] >= 3)
            {
                _waited[port] = 0;
                _sound.Send(port, 0);
            }
        }
    }

    private void TickMusic()
    {
        var song = _next[MusicPort];
        _next[MusicPort] = 0;

        if (song != 0)
        {
            _sound.Send(MusicPort, song);
            _musicLeft = 4;

            if (song < FirstCommand)
            {
                _sent[MusicPort] = song;
            }
        }
        else if (_sound.Answer(MusicPort) == _sent[MusicPort] && _musicLeft > 0 && --_musicLeft == 0)
        {
            _musicLeft = 1;
            _sound.Send(MusicPort, 0);
        }
    }

    /// <summary>One of 44100 samples a second, from the 32000 the console makes.</summary>
    public (float Left, float Right) Sample()
    {
        while (_at >= 1)
        {
            _at -= 1;
            _from = _to;
            var (left, right) = _sound.Sample();
            _to = (left / 32768f * Level, right / 32768f * Level);
        }

        var part = (float)_at;
        _at += (double)SnesSound.Rate / Nescafe.Apu.SampleRate;
        return (_from.Left + ((_to.Left - _from.Left) * part), _from.Right + ((_to.Right - _from.Right) * part));
    }
}
