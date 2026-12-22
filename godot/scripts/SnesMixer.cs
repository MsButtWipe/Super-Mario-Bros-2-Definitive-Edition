using System;

namespace Smb2Godot;

/// <summary>The eight voices and the echo of a Super Nintendo.</summary>
public sealed class SnesMixer
{
    private const int Voices = 8;
    private const int Release = 0, Attack = 1, Decay = 2, Sustain = 3;
    private const int LoudestEnvelope = 0x7FF;
    private const int StartDelay = 5;
    private const int CounterRange = 2048 * 5 * 3;

    // After how many samples an envelope or the noise takes a step.
    private static readonly int[] Periods =
    {
        CounterRange + 1, 2048, 1536, 1280, 1024, 768, 640, 512, 384, 320, 256, 192, 160, 128, 96, 80,
        64, 48, 40, 32, 24, 20, 16, 12, 10, 8, 6, 5, 4, 3, 2, 1,
    };

    private static readonly int[] PeriodStarts = { 0, 1040, 536 };
    private static readonly short[] Curve = MakeCurve();

    private readonly byte[] _ram;
    private readonly byte[] _regs = new byte[128];
    private readonly Voice[] _voices = new Voice[Voices];
    private readonly int[] _echoLeft = new int[8], _echoRight = new int[8];
    private int _counter, _noise = 0x4000, _echoAt, _echoStep, _echoLength;
    private byte _keyOn, _ended;
    private bool _odd;

    private sealed class Voice
    {
        // The last twelve sounds decoded, twice, so that any four are in a row.
        public readonly int[] Samples = new int[24];
        public int At, Block, Offset, Position, Envelope, Hidden, Stage, Delay, Out;
        public byte Header;
    }

    public SnesMixer(byte[] ram)
    {
        _ram = ram;
        _regs[0x6C] = 0xE0;

        for (var i = 0; i < Voices; i++)
        {
            _voices[i] = new Voice();
        }
    }

    public byte Read(int register)
    {
        register &= 0x7F;

        if (register == 0x7C)
        {
            return _ended;
        }

        return (register & 0x0F) switch
        {
            8 => (byte)(_voices[register >> 4].Envelope >> 4),
            9 => (byte)(_voices[register >> 4].Out >> 8),
            _ => _regs[register],
        };
    }

    public void Write(int register, byte value)
    {
        switch (register)
        {
            case 0x4C: _keyOn = value; break;
            case 0x7C: _ended = 0; return;
        }

        _regs[register] = value;
    }

    public (short Left, short Right) Sample()
    {
        _counter = _counter == 0 ? CounterRange - 1 : _counter - 1;
        _odd = !_odd;

        var flags = _regs[0x6C];

        if (Due(flags & 31))
        {
            _noise = (((_noise << 13) ^ (_noise << 14)) & 0x4000) ^ (_noise >> 1);
        }

        int left = 0, right = 0, echoLeft = 0, echoRight = 0, previous = 0;

        for (var i = 0; i < Voices; i++)
        {
            var sound = Run(i, previous);
            previous = sound;
            var toLeft = (sound * (sbyte)_regs[i << 4]) >> 7;
            var toRight = (sound * (sbyte)_regs[(i << 4) | 1]) >> 7;
            left = Clamp(left + toLeft);
            right = Clamp(right + toRight);

            if ((_regs[0x4D] & (1 << i)) != 0)
            {
                echoLeft = Clamp(echoLeft + toLeft);
                echoRight = Clamp(echoRight + toRight);
            }
        }

        if (_odd)
        {
            _keyOn = 0;
        }

        var (oldLeft, oldRight) = Echo(echoLeft, echoRight, (flags & 0x20) == 0);

        if ((flags & 0x40) != 0)
        {
            return (0, 0);
        }

        return ((short)Clamp(((left * (sbyte)_regs[0x0C]) >> 7) + ((oldLeft * (sbyte)_regs[0x2C]) >> 7)),
            (short)Clamp(((right * (sbyte)_regs[0x1C]) >> 7) + ((oldRight * (sbyte)_regs[0x3C]) >> 7)));
    }

    private int Run(int index, int previous)
    {
        var voice = _voices[index];
        var regs = index << 4;
        var bit = 1 << index;

        if (_odd)
        {
            if ((_keyOn & bit) != 0)
            {
                voice.Delay = StartDelay;
                voice.Stage = Attack;
                _ended &= (byte)~bit;
            }

            if ((_regs[0x5C] & bit) != 0)
            {
                voice.Stage = Release;
            }
        }

        if (voice.Delay > 0)
        {
            if (voice.Delay == StartDelay)
            {
                voice.Block = Word((_regs[0x5D] << 8) + (_regs[regs | 4] * 4));
                voice.Offset = 0;
                voice.Header = 0;
                voice.At = 0;
            }

            voice.Envelope = 0;
            voice.Hidden = 0;
            voice.Delay--;
            voice.Position = voice.Delay is >= 1 and <= 3 ? 0x4000 : 0;

            if (voice.Position != 0)
            {
                Decode(voice, bit);
            }

            voice.Position = 0;
            voice.Out = 0;

            if ((_regs[0x6C] & 0x80) != 0)
            {
                voice.Stage = Release;
            }

            return 0;
        }

        var pitch = (_regs[regs | 2] | (_regs[regs | 3] << 8)) & 0x3FFF;

        if (index > 0 && (_regs[0x2D] & bit) != 0)
        {
            pitch += ((previous >> 5) * pitch) >> 10;
        }

        int sound;

        if ((_regs[0x3D] & bit) != 0)
        {
            sound = (short)(_noise << 1);
        }
        else
        {
            var fraction = (voice.Position >> 4) & 0xFF;
            var from = voice.At + (voice.Position >> 12);
            sound = (Curve[255 - fraction] * voice.Samples[from]) >> 11;
            sound += (Curve[511 - fraction] * voice.Samples[from + 1]) >> 11;
            sound += (Curve[256 + fraction] * voice.Samples[from + 2]) >> 11;
            sound = (short)sound;
            sound += (Curve[fraction] * voice.Samples[from + 3]) >> 11;
            sound = Clamp(sound) & ~1;
        }

        sound = ((sound * voice.Envelope) >> 11) & ~1;
        voice.Out = sound;

        if ((_regs[0x6C] & 0x80) != 0 || (voice.Header & 3) == 1)
        {
            voice.Stage = Release;
            voice.Envelope = 0;
        }

        RunEnvelope(voice, regs);

        var position = (voice.Position & 0x3FFF) + pitch;
        voice.Position = Math.Min(position, 0x7FFF);

        if (voice.Position >= 0x4000)
        {
            Decode(voice, bit);
            voice.Position -= 0x4000;
        }

        return sound;
    }

    private void RunEnvelope(Voice voice, int regs)
    {
        var envelope = voice.Envelope;

        if (voice.Stage == Release)
        {
            voice.Envelope = Math.Max(envelope - 8, 0);
            return;
        }

        var first = _regs[regs | 5];
        var setting = (int)_regs[regs | 6];
        int rate;

        if ((first & 0x80) != 0)
        {
            if (voice.Stage >= Decay)
            {
                envelope--;
                envelope -= envelope >> 8;
                rate = voice.Stage == Decay ? ((first >> 3) & 0x0E) + 0x10 : setting & 31;
            }
            else
            {
                rate = ((first & 15) * 2) + 1;
                envelope += rate < 31 ? 0x20 : 0x400;
            }
        }
        else
        {
            setting = _regs[regs | 7];
            var mode = setting >> 5;

            if (mode < 4)
            {
                envelope = setting * 16;
                rate = 31;
            }
            else
            {
                rate = setting & 31;

                if (mode == 4)
                {
                    envelope -= 0x20;
                }
                else if (mode == 5)
                {
                    envelope--;
                    envelope -= envelope >> 8;
                }
                else
                {
                    envelope += mode == 7 && voice.Hidden >= 0x600 ? 8 : 0x20;
                }
            }
        }

        if (envelope >> 8 == setting >> 5 && voice.Stage == Decay)
        {
            voice.Stage = Sustain;
        }

        voice.Hidden = envelope;

        if ((uint)envelope > LoudestEnvelope)
        {
            envelope = envelope < 0 ? 0 : LoudestEnvelope;

            if (voice.Stage == Attack)
            {
                voice.Stage = Decay;
            }
        }

        if (Due(rate))
        {
            voice.Envelope = envelope;
        }
    }

    // Unpacks the next four samples of a voice.
    private void Decode(Voice voice, int bit)
    {
        voice.Header = _ram[voice.Block];
        var shift = voice.Header >> 4;
        var filter = (voice.Header >> 2) & 3;
        var word = (_ram[(voice.Block + 1 + voice.Offset) & 0xFFFF] << 8) | _ram[(voice.Block + 2 + voice.Offset) & 0xFFFF];
        var samples = voice.Samples;

        for (var i = 0; i < 4; i++, word <<= 4)
        {
            var value = (short)word >> 12;
            value = shift <= 12 ? (value << shift) >> 1 : value < 0 ? -0x800 : 0;

            var place = voice.At + i;
            var last = samples[place + 11];
            var older = samples[place + 10] >> 1;

            switch (filter)
            {
                case 1:
                    value += (last >> 1) + (-last >> 5);
                    break;
                case 2:
                    value += last - older + (older >> 4) + ((last * -3) >> 6);
                    break;
                case 3:
                    value += last - older + ((last * -13) >> 7) + ((older * 3) >> 4);
                    break;
            }

            value = (short)(Clamp(value) * 2);
            samples[place] = value;
            samples[place + 12] = value;
        }

        voice.At = voice.At == 8 ? 0 : voice.At + 4;
        voice.Offset += 2;

        if (voice.Offset < 8)
        {
            return;
        }

        voice.Offset = 0;

        if ((voice.Header & 1) != 0)
        {
            _ended |= (byte)bit;
            var index = 0;

            while (1 << index != bit)
            {
                index++;
            }

            voice.Block = Word((_regs[0x5D] << 8) + (_regs[(index << 4) | 4] * 4) + 2);
        }
        else
        {
            voice.Block = (voice.Block + 9) & 0xFFFF;
        }
    }

    private (int Left, int Right) Echo(int left, int right, bool write)
    {
        var at = ((_regs[0x6D] << 8) + _echoAt) & 0xFFFF;
        _echoStep = (_echoStep + 1) & 7;
        _echoLeft[_echoStep] = (short)Word(at) >> 1;
        _echoRight[_echoStep] = (short)Word(at + 2) >> 1;

        int oldLeft = 0, oldRight = 0;

        for (var i = 0; i < 8; i++)
        {
            var share = (sbyte)_regs[(i << 4) | 0x0F];
            var from = (_echoStep + 1 + i) & 7;

            if (i == 7)
            {
                (oldLeft, oldRight) = ((short)oldLeft, (short)oldRight);
            }

            oldLeft += (_echoLeft[from] * share) >> 6;
            oldRight += (_echoRight[from] * share) >> 6;
        }

        oldLeft = Clamp(oldLeft) & ~1;
        oldRight = Clamp(oldRight) & ~1;

        if (write)
        {
            var again = (sbyte)_regs[0x0D];
            SetWord(at, Clamp(left + ((oldLeft * again) >> 7)) & ~1);
            SetWord(at + 2, Clamp(right + ((oldRight * again) >> 7)) & ~1);
        }

        if (_echoAt == 0)
        {
            _echoLength = (_regs[0x7D] & 15) << 11;
        }

        _echoAt += 4;

        if (_echoAt >= _echoLength)
        {
            _echoAt = 0;
        }

        return (oldLeft, oldRight);
    }

    private bool Due(int rate) => rate != 0 && (_counter + (rate >= 30 ? 0 : PeriodStarts[(rate - 1) % 3])) % Periods[rate] == 0;

    private int Word(int address) => _ram[address & 0xFFFF] | (_ram[(address + 1) & 0xFFFF] << 8);

    private void SetWord(int address, int value)
    {
        _ram[address & 0xFFFF] = (byte)value;
        _ram[(address + 1) & 0xFFFF] = (byte)(value >> 8);
    }

    private static int Clamp(int value) => Math.Clamp(value, short.MinValue, short.MaxValue);

    // The bell curve that samples are blended with, as a formula that comes to
    // the same numbers as the table in the chip.
    private static short[] MakeCurve()
    {
        var curve = new double[512];

        for (var i = 0; i < 512; i++)
        {
            var k = 0.5 + i;
            var s = Math.Sin(Math.PI * k * 1.280 / 1024);
            var t = (Math.Cos(Math.PI * k * 2.000 / 1023) - 1) * 0.50;
            var u = (Math.Cos(Math.PI * k * 4.000 / 1023) - 1) * 0.08;
            curve[511 - i] = s * (t + u + 1.0) / k;
        }

        var result = new short[512];

        for (var phase = 0; phase < 128; phase++)
        {
            var sum = curve[phase] + curve[phase + 256] + curve[511 - phase] + curve[255 - phase];
            var scale = 2048.0 / sum;
            result[phase] = (short)(curve[phase] * scale + 0.5);
            result[phase + 256] = (short)(curve[phase + 256] * scale + 0.5);
            result[511 - phase] = (short)(curve[511 - phase] * scale + 0.5);
            result[255 - phase] = (short)(curve[255 - phase] * scale + 0.5);
        }

        return result;
    }
}
