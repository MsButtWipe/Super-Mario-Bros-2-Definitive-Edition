using System;

namespace Smb2Godot;

/// <summary>
/// The sound part of a Super Nintendo: its processor and its mixer, enough to
/// run the sound program of a game. Makes 32000 stereo samples a second.
/// </summary>
public sealed class SnesSound
{
    public const int Rate = 32000;

    private const int CyclesPerSample = 32;
    private const byte FlagC = 1, FlagZ = 2, FlagH = 8, FlagP = 0x20, FlagV = 0x40, FlagN = 0x80;

    // How long instructions take. Taken branches add two.
    private static readonly byte[] Times =
    {
        2, 8, 4, 5, 3, 4, 3, 6, 2, 6, 5, 4, 5, 4, 6, 8, 2, 8, 4, 5, 4, 5, 5, 6, 5, 5, 6, 5, 2, 2, 4, 6,
        2, 8, 4, 5, 3, 4, 3, 6, 2, 6, 5, 4, 5, 4, 5, 2, 2, 8, 4, 5, 4, 5, 5, 6, 5, 5, 6, 5, 2, 2, 3, 8,
        2, 8, 4, 5, 3, 4, 3, 6, 2, 6, 4, 4, 5, 4, 6, 6, 2, 8, 4, 5, 4, 5, 5, 6, 5, 5, 4, 5, 2, 2, 4, 3,
        2, 8, 4, 5, 3, 4, 3, 6, 2, 6, 4, 4, 5, 4, 5, 5, 2, 8, 4, 5, 4, 5, 5, 6, 5, 5, 5, 5, 2, 2, 3, 6,
        2, 8, 4, 5, 3, 4, 3, 6, 2, 6, 5, 4, 5, 2, 4, 5, 2, 8, 4, 5, 4, 5, 5, 6, 5, 5, 5, 5, 2, 2, 12, 5,
        3, 8, 4, 5, 3, 4, 3, 6, 2, 6, 4, 4, 5, 2, 4, 4, 2, 8, 4, 5, 4, 5, 5, 6, 5, 5, 5, 5, 2, 2, 3, 4,
        3, 8, 4, 5, 4, 5, 4, 7, 2, 5, 6, 4, 5, 2, 4, 9, 2, 8, 4, 5, 5, 6, 6, 7, 4, 5, 5, 5, 2, 2, 6, 3,
        2, 8, 4, 5, 3, 4, 3, 6, 2, 4, 5, 3, 4, 3, 4, 3, 2, 8, 4, 5, 4, 5, 5, 6, 3, 4, 5, 4, 2, 2, 4, 3,
    };

    private readonly SnesMixer _mixer;
    private readonly byte[] _in = new byte[4];
    private readonly byte[] _out = new byte[4];
    private readonly int[] _timerCount = new int[3], _timerStage = new int[3], _timerOut = new int[3];
    private byte _a, _x, _y, _sp = 0xEF, _control;
    private bool _c, _z, _h, _p, _v, _n, _stopped;
    private ushort _pc;
    private int _spare, _clock;

    /// <summary>The memory of the sound part, 64 KB.</summary>
    public byte[] Ram { get; } = new byte[0x10000];

    public SnesSound()
    {
        _mixer = new SnesMixer(Ram);
    }

    public void Start(ushort address)
    {
        _pc = address;
        _stopped = false;
    }

    /// <summary>What the game writes to one of the four ports.</summary>
    public void Send(int port, byte value) => _in[port] = value;

    /// <summary>What the sound program answers.</summary>
    public byte Answer(int port) => _out[port];

    public (short Left, short Right) Sample()
    {
        _spare += CyclesPerSample;

        while (_spare > 0)
        {
            var time = _stopped ? 2 : Step();
            _spare -= time;
            RunTimers(time);
        }

        return _mixer.Sample();
    }

    private void RunTimers(int time)
    {
        var before = _clock;
        _clock += time;

        for (var i = 0; i < 3; i++)
        {
            var shift = i == 2 ? 4 : 7; // 64 kHz, the others 8 kHz

            for (var ticks = (_clock >> shift) - (before >> shift); ticks > 0; ticks--)
            {
                if ((_control & (1 << i)) == 0)
                {
                    continue;
                }

                _timerStage[i]++;

                if ((_timerStage[i] & 0xFF) == Ram[0xFA + i])
                {
                    _timerStage[i] = 0;
                    _timerOut[i] = (_timerOut[i] + 1) & 15;
                }
            }
        }

        _clock &= 0xFFFF;
    }

    private byte Read(int address)
    {
        address &= 0xFFFF;

        switch (address)
        {
            case 0xF3: return _mixer.Read(Ram[0xF2]);
            case >= 0xF4 and <= 0xF7: return _in[address - 0xF4];
            case >= 0xFD and <= 0xFF:
                var count = (byte)_timerOut[address - 0xFD];
                _timerOut[address - 0xFD] = 0;
                return count;
            default: return Ram[address];
        }
    }

    private void Write(int address, byte value)
    {
        address &= 0xFFFF;

        switch (address)
        {
            case 0xF1:
                for (var i = 0; i < 3; i++)
                {
                    if ((value & ~_control & (1 << i)) != 0)
                    {
                        _timerStage[i] = 0;
                        _timerOut[i] = 0;
                    }
                }

                if ((value & 0x10) != 0)
                {
                    _in[0] = _in[1] = 0;
                }

                if ((value & 0x20) != 0)
                {
                    _in[2] = _in[3] = 0;
                }

                _control = value;
                break;
            case 0xF3:
                if (Ram[0xF2] < 0x80)
                {
                    _mixer.Write(Ram[0xF2], value);
                }

                break;
            case >= 0xF4 and <= 0xF7:
                _out[address - 0xF4] = value;
                break;
            default:
                Ram[address] = value;
                break;
        }
    }

    private byte Next() => Ram[_pc++];

    private int NextWord()
    {
        var low = Next();
        return low | (Next() << 8);
    }

    private int Direct(int address) => (address & 0xFF) | (_p ? 0x100 : 0);
    private int ReadWord(int address) => Read(address) | (Read(address + 1) << 8);
    private int DirectWord(int address) => Read(Direct(address)) | (Read(Direct(address + 1)) << 8);

    private void Push(int value) => Ram[0x100 | _sp--] = (byte)value;
    private byte Pull() => Ram[0x100 | ++_sp];

    private void PushWord(int value)
    {
        Push(value >> 8);
        Push(value);
    }

    private ushort PullWord()
    {
        var low = Pull();
        return (ushort)(low | (Pull() << 8));
    }

    private byte Flags
    {
        get => (byte)((_c ? FlagC : 0) | (_z ? FlagZ : 0) | (_h ? FlagH : 0) | (_p ? FlagP : 0) | (_v ? FlagV : 0) | (_n ? FlagN : 0));
        set
        {
            _c = (value & FlagC) != 0;
            _z = (value & FlagZ) != 0;
            _h = (value & FlagH) != 0;
            _p = (value & FlagP) != 0;
            _v = (value & FlagV) != 0;
            _n = (value & FlagN) != 0;
        }
    }

    private byte Test(int value)
    {
        _z = (value & 0xFF) == 0;
        _n = (value & 0x80) != 0;
        return (byte)value;
    }

    private void TestWord(int value)
    {
        _z = (value & 0xFFFF) == 0;
        _n = (value & 0x8000) != 0;
    }

    private void Compare(int a, int b)
    {
        _c = a >= b;
        Test(a - b);
    }

    private byte Add(int a, int b)
    {
        var sum = a + b + (_c ? 1 : 0);
        _c = sum > 0xFF;
        _h = ((a ^ b ^ sum) & 0x10) != 0;
        _v = (~(a ^ b) & (a ^ sum) & 0x80) != 0;
        return Test(sum);
    }

    // The six that take two values, in the order of their numbers.
    private byte Combine(int kind, int a, int b)
    {
        switch (kind)
        {
            case 0: return Test(a | b);
            case 1: return Test(a & b);
            case 2: return Test(a ^ b);
            case 3: Compare(a, b); return (byte)a;
            case 4: return Add(a, b);
            default: return Add(a, b ^ 0xFF);
        }
    }

    // Shifts and steps, in the order of their numbers.
    private byte Change(int kind, int value)
    {
        var carry = _c ? 1 : 0;

        switch (kind)
        {
            case 0: _c = value > 0x7F; return Test(value << 1);
            case 1: _c = value > 0x7F; return Test((value << 1) | carry);
            case 2: _c = (value & 1) != 0; return Test(value >> 1);
            case 3: _c = (value & 1) != 0; return Test((value >> 1) | (carry << 7));
            case 4: return Test(value - 1);
            default: return Test(value + 1);
        }
    }

    private int Branch(bool take)
    {
        var way = (sbyte)Next();

        if (!take)
        {
            return 0;
        }

        _pc = (ushort)(_pc + way);
        return 2;
    }

    // Where the usual ways to name a value point to.
    private int Place(int way)
    {
        switch (way)
        {
            case 0x04: return Direct(Next());
            case 0x05: return NextWord();
            case 0x06: return Direct(_x);
            case 0x07: return DirectWord(Next() + _x);
            case 0x08: return _pc++;
            case 0x14: return Direct(Next() + _x);
            case 0x15: return NextWord() + _x;
            case 0x16: return NextWord() + _y;
            default: return DirectWord(Next()) + _y; // 0x17
        }
    }

    private (int Address, int Bit) NextBit()
    {
        var word = NextWord();
        return (word & 0x1FFF, word >> 13);
    }

    private int Step()
    {
        var op = Next();
        var time = (int)Times[op];
        int at, value, word;

        // The regular ones first.
        if ((op & 0x0F) is >= 4 and <= 8 && op < 0xC0 && op % 0x20 != 0x18)
        {
            _a = Combine(op >> 5, _a, Read(Place(op & 0x1F)));
            return time;
        }

        switch (op & 0x1F)
        {
            case 0x01 or 0x11:
                PushWord(_pc);
                _pc = (ushort)ReadWord(0xFFDE - ((op >> 4) * 2));
                return time;
            case 0x02:
                at = Direct(Next());
                Write(at, (byte)(Read(at) | (1 << (op >> 5))));
                return time;
            case 0x12:
                at = Direct(Next());
                Write(at, (byte)(Read(at) & ~(1 << (op >> 5))));
                return time;
            case 0x03 or 0x13:
                value = Read(Direct(Next()));
                return time + Branch((((value >> (op >> 5)) & 1) != 0) == ((op & 0x10) == 0));
            case 0x09 when op < 0xC0:
                value = Read(Direct(Next()));
                at = Direct(Next());
                value = Combine(op >> 5, Read(at), value);

                if (op >> 5 != 3)
                {
                    Write(at, (byte)value);
                }

                return time;
            case 0x18 when op < 0xC0:
                value = Next();
                at = Direct(Next());
                value = Combine(op >> 5, Read(at), value);

                if (op >> 5 != 3)
                {
                    Write(at, (byte)value);
                }

                return time;
            case 0x19 when op < 0xC0:
                value = Read(Direct(_y));
                at = Direct(_x);
                value = Combine(op >> 5, Read(at), value);

                if (op >> 5 != 3)
                {
                    Write(at, (byte)value);
                }

                return time;
            case 0x0B when op < 0xC0:
                at = Direct(Next());
                Write(at, Change(op >> 5, Read(at)));
                return time;
            case 0x1B when op < 0xC0:
                at = Direct(Next() + _x);
                Write(at, Change(op >> 5, Read(at)));
                return time;
            case 0x0C when op < 0xC0:
                at = NextWord();
                Write(at, Change(op >> 5, Read(at)));
                return time;
            case 0x1C when op < 0xC0:
                _a = Change(op >> 5, _a);
                return time;
        }

        switch (op)
        {
            case 0x00: break;
            case 0x20: _p = false; break;
            case 0x40: _p = true; break;
            case 0x60: _c = false; break;
            case 0x80: _c = true; break;
            case 0xA0 or 0xC0: break; // there are no interrupts
            case 0xE0: _v = _h = false; break;

            case 0x10: return time + Branch(!_n);
            case 0x30: return time + Branch(_n);
            case 0x50: return time + Branch(!_v);
            case 0x70: return time + Branch(_v);
            case 0x90: return time + Branch(!_c);
            case 0xB0: return time + Branch(_c);
            case 0xD0: return time + Branch(!_z);
            case 0xF0: return time + Branch(_z);
            case 0x2F: return time + Branch(true);

            case 0xE4 or 0xE5 or 0xE6 or 0xE7 or 0xE8 or 0xF4 or 0xF5 or 0xF6 or 0xF7:
                _a = Test(Read(Place(op & 0x1F)));
                break;
            case 0xC4 or 0xC5 or 0xC6 or 0xC7 or 0xD4 or 0xD5 or 0xD6 or 0xD7:
                Write(Place(op & 0x1F), _a);
                break;
            case 0xAF: Write(Direct(_x++), _a); break;
            case 0xBF: _a = Test(Read(Direct(_x++))); break;

            case 0xC8: Compare(_x, Next()); break;
            case 0x1E: Compare(_x, Read(NextWord())); break;
            case 0x3E: Compare(_x, Read(Direct(Next()))); break;
            case 0xAD: Compare(_y, Next()); break;
            case 0x5E: Compare(_y, Read(NextWord())); break;
            case 0x7E: Compare(_y, Read(Direct(Next()))); break;

            case 0xC9: Write(NextWord(), _x); break;
            case 0xCC: Write(NextWord(), _y); break;
            case 0xCB: Write(Direct(Next()), _y); break;
            case 0xDB: Write(Direct(Next() + _x), _y); break;
            case 0xD8: Write(Direct(Next()), _x); break;
            case 0xD9: Write(Direct(Next() + _y), _x); break;
            case 0xCD: _x = Test(Next()); break;
            case 0x8D: _y = Test(Next()); break;
            case 0xE9: _x = Test(Read(NextWord())); break;
            case 0xEC: _y = Test(Read(NextWord())); break;
            case 0xEB: _y = Test(Read(Direct(Next()))); break;
            case 0xFB: _y = Test(Read(Direct(Next() + _x))); break;
            case 0xF8: _x = Test(Read(Direct(Next()))); break;
            case 0xF9: _x = Test(Read(Direct(Next() + _y))); break;
            case 0x8F:
                value = Next();
                Write(Direct(Next()), (byte)value);
                break;
            case 0xFA:
                value = Read(Direct(Next()));
                Write(Direct(Next()), (byte)value);
                break;

            case 0x5D: _x = Test(_a); break;
            case 0x7D: _a = Test(_x); break;
            case 0xDD: _a = Test(_y); break;
            case 0xFD: _y = Test(_a); break;
            case 0x9D: _x = Test(_sp); break;
            case 0xBD: _sp = _x; break;
            case 0x1D: _x = Test(_x - 1); break;
            case 0x3D: _x = Test(_x + 1); break;
            case 0xDC: _y = Test(_y - 1); break;
            case 0xFC: _y = Test(_y + 1); break;

            case 0x0D: Push(Flags); break;
            case 0x2D: Push(_a); break;
            case 0x4D: Push(_x); break;
            case 0x6D: Push(_y); break;
            case 0x8E: Flags = Pull(); break;
            case 0xAE: _a = Pull(); break;
            case 0xCE: _x = Pull(); break;
            case 0xEE: _y = Pull(); break;

            case 0x0A or 0x2A:
                (at, value) = NextBit();
                _c |= (((Read(at) >> value) & 1) != 0) == (op == 0x0A);
                break;
            case 0x4A or 0x6A:
                (at, value) = NextBit();
                _c &= (((Read(at) >> value) & 1) != 0) == (op == 0x4A);
                break;
            case 0x8A:
                (at, value) = NextBit();
                _c ^= ((Read(at) >> value) & 1) != 0;
                break;
            case 0xAA:
                (at, value) = NextBit();
                _c = ((Read(at) >> value) & 1) != 0;
                break;
            case 0xCA:
                (at, value) = NextBit();
                Write(at, (byte)((Read(at) & ~(1 << value)) | (_c ? 1 << value : 0)));
                break;
            case 0xEA:
                (at, value) = NextBit();
                Write(at, (byte)(Read(at) ^ (1 << value)));
                break;
            case 0xED: _c = !_c; break;

            case 0x1A or 0x3A:
                at = Next();
                word = DirectWord(at) + (op == 0x1A ? -1 : 1);
                TestWord(word);
                Write(Direct(at), (byte)word);
                Write(Direct(at + 1), (byte)(word >> 8));
                break;
            case 0x5A:
                word = DirectWord(Next());
                value = (_y << 8) | _a;
                _c = value >= word;
                TestWord(value - word);
                break;
            case 0x7A or 0x9A:
                word = DirectWord(Next()) ^ (op == 0x9A ? 0xFFFF : 0);
                _c = op == 0x9A;
                _a = Add(_a, word & 0xFF);
                _y = Add(_y, word >> 8);
                _z = _a == 0 && _y == 0;
                break;
            case 0xBA:
                word = DirectWord(Next());
                TestWord(word);
                (_a, _y) = ((byte)word, (byte)(word >> 8));
                break;
            case 0xDA:
                at = Next();
                Write(Direct(at), _a);
                Write(Direct(at + 1), _y);
                break;

            case 0x0E or 0x4E:
                at = NextWord();
                value = Read(at);
                Test(_a - value);
                Write(at, (byte)(op == 0x0E ? value | _a : value & ~_a));
                break;
            case 0x2E:
                value = Read(Direct(Next()));
                return time + Branch(_a != value);
            case 0xDE:
                value = Read(Direct(Next() + _x));
                return time + Branch(_a != value);
            case 0x6E:
                at = Direct(Next());
                value = (byte)(Read(at) - 1);
                Write(at, (byte)value);
                return time + Branch(value != 0);
            case 0xFE:
                _y--;
                return time + Branch(_y != 0);

            case 0x9F: _a = Test((_a >> 4) | (_a << 4)); break;
            case 0xCF:
                word = _y * _a;
                (_a, _y) = ((byte)word, Test(word >> 8));
                break;
            case 0x9E: Divide(); break;
            case 0xBE:
                if (!_c || _a > 0x99)
                {
                    _a -= 0x60;
                    _c = false;
                }

                if (!_h || (_a & 15) > 9)
                {
                    _a -= 6;
                }

                Test(_a);
                break;
            case 0xDF:
                if (_c || _a > 0x99)
                {
                    _a += 0x60;
                    _c = true;
                }

                if (_h || (_a & 15) > 9)
                {
                    _a += 6;
                }

                Test(_a);
                break;

            case 0x1F: _pc = (ushort)ReadWord(NextWord() + _x); break;
            case 0x5F: _pc = (ushort)NextWord(); break;
            case 0x3F:
                at = NextWord();
                PushWord(_pc);
                _pc = (ushort)at;
                break;
            case 0x4F:
                at = 0xFF00 | Next();
                PushWord(_pc);
                _pc = (ushort)at;
                break;
            case 0x6F: _pc = PullWord(); break;
            case 0x7F:
                Flags = Pull();
                _pc = PullWord();
                break;
            default: _stopped = true; break; // sleeps, or a break no program uses
        }

        return time;
    }

    private void Divide()
    {
        var value = (_y << 8) | _a;
        _h = (_y & 15) >= (_x & 15);
        _v = _y >= _x;

        if (_y < _x << 1)
        {
            (_a, _y) = ((byte)(value / _x), (byte)(value % _x));
        }
        else
        {
            var over = value - (_x << 9);
            (_a, _y) = ((byte)(255 - (over / (256 - _x))), (byte)(_x + (over % (256 - _x))));
        }

        Test(_a);
    }
}
