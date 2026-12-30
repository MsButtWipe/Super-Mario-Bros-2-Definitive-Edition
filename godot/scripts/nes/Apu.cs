using System;
using System.Collections.Generic;

namespace Nescafe
{
    /// <summary>
    /// NES 2A03 APU: two pulse channels, triangle, noise and DMC.
    /// Produces 44.1 kHz mono samples (one per <see cref="SampleRate"/>).
    /// </summary>
    public class Apu
    {
        public const int SampleRate = 44100;

        const double CpuClock = 1789772.7272;
        const double CyclesPerSample = CpuClock / SampleRate;

        static readonly int[] LengthTable =
        {
            10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14,
            12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30,
        };

        static readonly int[][] DutyTable =
        {
            new[] { 0, 1, 0, 0, 0, 0, 0, 0 },
            new[] { 0, 1, 1, 0, 0, 0, 0, 0 },
            new[] { 0, 1, 1, 1, 1, 0, 0, 0 },
            new[] { 1, 0, 0, 1, 1, 1, 1, 1 },
        };

        static readonly int[] NoisePeriods =
        {
            4, 8, 16, 32, 64, 96, 128, 160,
            202, 254, 380, 508, 762, 1016, 2034, 4068,
        };

        static readonly int[] DmcRates =
        {
            428, 380, 340, 320, 286, 254, 226, 214,
            190, 160, 142, 128, 106, 84, 72, 54,
        };

        readonly Console _console;
        readonly List<float> _samples = new List<float>();

        readonly Pulse _pulse1;
        readonly Pulse _pulse2;
        readonly Triangle _triangle;
        readonly Noise _noise;
        readonly Dmc _dmc;

        int _frameCycle;
        int _nextFrameStep; // nothing happens before this cycle
        bool _frameMode;
        bool _frameIrq;
        bool _frameIrqInhibit;
        double _sampleCounter;
        int _accumulated;
        int _pulse1Sum, _pulse2Sum, _triangleSum, _noiseSum, _dmcSum;

        /// <summary>
        /// Volume of each channel (pulse 1, pulse 2, triangle, noise, DMC), 0 to 1.
        /// </summary>
        public readonly float[] ChannelVolume = { 1f, 1f, 1f, 1f, 1f };

        /// <summary>How high a channel plays, 1 for as the game asks. The first three are possible.</summary>
        public void SetPitch(int channel, float pitch)
        {
            Settle(0);
            if (channel == 0) _pulse1.Pitch = pitch;
            else if (channel == 1) _pulse2.Pitch = pitch;
            else if (channel == 2) _triangle.Pitch = pitch;
        }

        float _hpInput;
        float _hpOutput;

        public Apu(Console console)
        {
            _console = console;
            _pulse1 = new Pulse(this, true);
            _pulse2 = new Pulse(this, false);
            _triangle = new Triangle();
            _noise = new Noise();
            _dmc = new Dmc(this);

            Reset();
        }

        public void Reset()
        {
            _pulse1.Reset();
            _pulse2.Reset();
            _triangle.Reset();
            _noise.Reset();
            _dmc.Reset();

            _frameCycle = 0;
            _frameMode = false;
            _nextFrameStep = 0;
            _frameIrq = false;
            _sampleCounter = 0;
            _elapsed = 0;
            FindOutputs();
            _quiet = 0;
            ClearAccumulator();
            _hpInput = 0;
            _hpOutput = 0;
            _samples.Clear();
        }

        /// <summary>
        /// Whether no time passes for the sound, for frames that nobody hears.
        /// </summary>
        public bool StandsStill { get; set; }

        /// <summary>
        /// Advance the APU by a number of CPU cycles, generating samples.
        /// </summary>
        public void Step(int cpuCycles)
        {
            if (StandsStill) return;

            // Until a channel changes what it puts out, time only adds up.
            _elapsed += cpuCycles;
            if (_elapsed >= _quiet) Settle(cpuCycles);

            _sampleCounter += cpuCycles;

            if (_sampleCounter >= CyclesPerSample)
            {
                Settle(0);
                _samples.Add(Mix());

                do
                {
                    _sampleCounter -= CyclesPerSample;
                }
                while (_sampleCounter >= CyclesPerSample);
            }
        }

        int _elapsed; // cycles that are not in the sums yet
        int _quiet; // for so many nothing changes
        int _out1, _out2, _out3, _out4, _out5;

        /// <summary>
        /// Works out the cycles that have passed. If something happens in them,
        /// then in the last ones, of which there are this many.
        /// </summary>
        void Settle(int last)
        {
            if (_elapsed > 0)
            {
                _pulse1Sum += _out1 * _elapsed;
                _pulse2Sum += _out2 * _elapsed;
                _triangleSum += _out3 * _elapsed;
                _noiseSum += _out4 * _elapsed;
                _dmcSum += _out5 * _elapsed;
                _accumulated += _elapsed;

                bool changes = _elapsed >= _quiet;
                _quiet -= _elapsed;

                _pulse1.ClockTimer(_elapsed);
                _pulse2.ClockTimer(_elapsed);
                _triangle.ClockTimer(_elapsed);
                _noise.ClockTimer(_elapsed);
                _dmc.ClockTimer(_elapsed);

                if (_frameCycle + _elapsed < _nextFrameStep)
                {
                    _frameCycle += _elapsed;
                }
                else
                {
                    _frameCycle += _elapsed - last;

                    for (var i = 0; i < last; i++)
                    {
                        ClockFrameCounter();
                    }

                    _nextFrameStep = NextFrameStep();
                }

                _elapsed = 0;
                if (changes) FindOutputs();
            }
        }

        void FindOutputs()
        {
            _out1 = _pulse1.Output();
            _out2 = _pulse2.Output();
            _out3 = _triangle.Output();
            _out4 = _noise.Output();
            _out5 = _dmc.Output;
            _quiet = Math.Min(Math.Min(Math.Min(_pulse1.Left, _pulse2.Left), Math.Min(_triangle.Left, _noise.Left)), Math.Min(_dmc.Left, _nextFrameStep - _frameCycle));
        }

        /// <summary>
        /// Return and clear the samples generated since the last call.
        /// </summary>
        public float[] TakeSamples()
        {
            var result = _samples.ToArray();
            _samples.Clear();
            return result;
        }

        public byte ReadStatus()
        {
            Settle(0);
            var status = 0;

            if (_pulse1.Length > 0) status |= 0x01;
            if (_pulse2.Length > 0) status |= 0x02;
            if (_triangle.Length > 0) status |= 0x04;
            if (_noise.Length > 0) status |= 0x08;
            if (_dmc.BytesRemaining > 0) status |= 0x10;

            if (_frameIrq) status |= 0x40;
            if (_dmc.Irq) status |= 0x80;

            _frameIrq = false;

            return (byte)status;
        }

        public void WriteRegister(ushort address, byte value)
        {
            Settle(0);
            Change(address, value);
            FindOutputs();
        }

        void Change(ushort address, byte value)
        {
            switch (address)
            {
                case 0x4000:
                case 0x4001:
                case 0x4002:
                case 0x4003:
                    _pulse1.WriteRegister((ushort)(address & 3), value);
                    break;

                case 0x4004:
                case 0x4005:
                case 0x4006:
                case 0x4007:
                    _pulse2.WriteRegister((ushort)(address & 3), value);
                    break;

                case 0x4008:
                case 0x400A:
                case 0x400B:
                    _triangle.WriteRegister(address, value);
                    break;

                case 0x400C:
                case 0x400E:
                case 0x400F:
                    _noise.WriteRegister(address, value);
                    break;

                case 0x4010:
                case 0x4011:
                case 0x4012:
                case 0x4013:
                    _dmc.WriteRegister(address, value);
                    break;

                case 0x4015:
                    _pulse1.SetEnabled((value & 0x01) != 0);
                    _pulse2.SetEnabled((value & 0x02) != 0);
                    _triangle.SetEnabled((value & 0x04) != 0);
                    _noise.SetEnabled((value & 0x08) != 0);
                    _dmc.SetEnabled((value & 0x10) != 0);
                    break;

                case 0x4017:
                    _frameMode = (value & 0x80) != 0;
                    _frameIrqInhibit = (value & 0x40) != 0;

                    if (_frameMode || _frameIrqInhibit)
                    {
                        _frameIrq = false;
                    }

                    _frameCycle = 0;
                    _nextFrameStep = 0;

                    if ((value & 0x80) != 0)
                    {
                        QuarterFrame();
                        HalfFrame();
                    }
                    break;
            }
        }

        public byte ReadMemory(ushort address)
        {
            return _console.CpuMemory.Read(address);
        }

        int NextFrameStep()
        {
            if (_frameCycle < 7457) return 7457;
            if (_frameCycle < 14913) return 14913;
            if (_frameCycle < 22371) return 22371;
            return _frameMode ? (_frameCycle < 37281 ? 37281 : 37282) : _frameCycle < 29829 ? 29829 : 29830;
        }

        void ClockFrameCounter()
        {
            _frameCycle++;

            if (!_frameMode)
            {
                switch (_frameCycle)
                {
                    case 7457:
                        QuarterFrame();
                        break;
                    case 14913:
                        QuarterFrame();
                        HalfFrame();
                        break;
                    case 22371:
                        QuarterFrame();
                        break;
                    case 29829:
                        QuarterFrame();
                        HalfFrame();
                        _frameIrq = !_frameIrqInhibit;
                        break;
                    case 29830:
                        _frameCycle = 0;
                        break;
                }
            }
            else
            {
                switch (_frameCycle)
                {
                    case 7457:
                        QuarterFrame();
                        break;
                    case 14913:
                        QuarterFrame();
                        HalfFrame();
                        break;
                    case 22371:
                        QuarterFrame();
                        break;
                    case 37281:
                        QuarterFrame();
                        HalfFrame();
                        break;
                    case 37282:
                        _frameCycle = 0;
                        break;
                }
            }
        }

        void QuarterFrame()
        {
            _pulse1.ClockEnvelope();
            _pulse2.ClockEnvelope();
            _triangle.ClockLinearCounter();
            _noise.ClockEnvelope();
        }

        void HalfFrame()
        {
            _pulse1.ClockLengthAndSweep();
            _pulse2.ClockLengthAndSweep();
            _triangle.ClockLength();
            _noise.ClockLength();
        }

        void ClearAccumulator()
        {
            _accumulated = 0;
            _pulse1Sum = _pulse2Sum = _triangleSum = _noiseSum = _dmcSum = 0;
        }

        float Mix()
        {
            var scale = 1f / _accumulated;
            var pulseSum = ((_pulse1Sum * ChannelVolume[0]) + (_pulse2Sum * ChannelVolume[1])) * scale;
            var triangle = _triangleSum * ChannelVolume[2] * scale;
            var noise = _noiseSum * ChannelVolume[3] * scale;
            var dmc = _dmcSum * ChannelVolume[4] * scale;
            ClearAccumulator();

            var pulseOut = 0f;

            if (pulseSum > 0)
            {
                pulseOut = 95.88f / (8128f / pulseSum + 100f);
            }

            var tnd = (triangle / 8227f) + (noise / 12241f) + (dmc / 22638f);

            var tndOut = 0f;

            if (tnd > 0)
            {
                tndOut = 159.79f / (1f / tnd + 100f);
            }

            var sample = pulseOut + tndOut;

            // DC blocker so the unipolar DAC output does not offset the signal.
            var filtered = sample - _hpInput + (0.995f * _hpOutput);
            _hpInput = sample;
            _hpOutput = filtered;

            return Math.Clamp(filtered * 1.6f, -1f, 1f);
        }

        sealed class Pulse
        {
            readonly Apu _apu;
            readonly bool _first;

            public bool Enabled;
            public int Length;

            int _timerPeriod;
            int _timer;

            /// <summary>Cycles until it may change by itself.</summary>
            public int Left => _timer;

            int _duty;
            int _dutyPos;
            int _volumeParam;
            bool _constantVolume;
            bool _halt;
            int _envelopeDivider;
            int _decayLevel;
            bool _envelopeStart;
            int _sweepPeriod;
            int _sweepDivider;
            bool _sweepEnable;
            bool _sweepNegate;
            int _sweepShift;
            bool _sweepReload;

            public float Pitch = 1;

            public Pulse(Apu apu, bool first)
            {
                _apu = apu;
                _first = first;
            }

            public void Reset()
            {
                Enabled = false;
                Length = 0;
                _timerPeriod = 0;
                _timer = 0;
                _duty = 0;
                _dutyPos = 0;
                _volumeParam = 0;
                _constantVolume = false;
                _halt = false;
                _envelopeDivider = 0;
                _decayLevel = 0;
                _envelopeStart = false;
                _sweepPeriod = 0;
                _sweepDivider = 0;
                _sweepEnable = false;
                _sweepNegate = false;
                _sweepShift = 0;
                _sweepReload = false;
            }

            public void WriteRegister(ushort index, byte value)
            {
                switch (index)
                {
                    case 0:
                        _duty = value >> 6;
                        _halt = (value & 0x20) != 0;
                        _constantVolume = (value & 0x10) != 0;
                        _volumeParam = value & 0x0F;
                        break;

                    case 1:
                        _sweepEnable = (value & 0x80) != 0;
                        _sweepPeriod = (value >> 4) & 0x07;
                        _sweepNegate = (value & 0x08) != 0;
                        _sweepShift = value & 0x07;
                        _sweepReload = true;
                        break;

                    case 2:
                        _timerPeriod = (_timerPeriod & 0x700) | value;
                        break;

                    case 3:
                        _timerPeriod = (_timerPeriod & 0xFF) | ((value & 0x07) << 8);
                        if (Enabled) Length = LengthTable[value >> 3];
                        _envelopeStart = true;
                        _dutyPos = 0;
                        break;
                }
            }

            public void SetEnabled(bool enabled)
            {
                Enabled = enabled;

                if (!enabled)
                {
                    Length = 0;
                }
            }

            public void ClockTimer(int cycles)
            {
                _timer -= cycles;

                while (_timer <= 0)
                {
                    _timer += Math.Max(1, (int)((_timerPeriod + 1) * 2 / Pitch));
                    _dutyPos = (_dutyPos + 1) & 7;
                }
            }

            public void ClockEnvelope()
            {
                if (_envelopeStart)
                {
                    _envelopeStart = false;
                    _decayLevel = 15;
                    _envelopeDivider = _volumeParam;
                }
                else if (_envelopeDivider > 0)
                {
                    _envelopeDivider--;
                }
                else
                {
                    _envelopeDivider = _volumeParam;

                    if (_decayLevel > 0)
                    {
                        _decayLevel--;
                    }
                    else if (_halt)
                    {
                        _decayLevel = 15;
                    }
                }
            }

            public void ClockLengthAndSweep()
            {
                if (!_halt && Length > 0)
                {
                    Length--;
                }

                if (_sweepDivider == 0 && _sweepEnable && _sweepShift > 0
                    && _timerPeriod >= 8 && SweepTarget() <= 0x7FF)
                {
                    _timerPeriod = Math.Max(0, SweepTarget());
                }

                if (_sweepDivider == 0 || _sweepReload)
                {
                    _sweepDivider = _sweepPeriod;
                    _sweepReload = false;
                }
                else
                {
                    _sweepDivider--;
                }
            }

            int SweepTarget()
            {
                var change = _timerPeriod >> _sweepShift;

                return _sweepNegate
                    ? _timerPeriod - change - (_first ? 1 : 0)
                    : _timerPeriod + change;
            }

            int Volume()
            {
                return _constantVolume ? _volumeParam : _decayLevel;
            }

            public int Output()
            {
                if (Length == 0 || _timerPeriod < 8 || SweepTarget() > 0x7FF)
                {
                    return 0;
                }

                return DutyTable[_duty][_dutyPos] * Volume();
            }
        }

        sealed class Triangle
        {
            public bool Enabled;
            public int Length;

            int _timerPeriod;
            int _timer;

            /// <summary>Cycles until it may change by itself.</summary>
            public int Left => _timer;

            int _step;
            bool _control;
            int _linearReload;
            int _linearCounter;
            bool _linearReloadFlag;

            public float Pitch = 1;

            public void Reset()
            {
                Enabled = false;
                Length = 0;
                _timerPeriod = 0;
                _timer = 0;
                _step = 0;
                _control = false;
                _linearReload = 0;
                _linearCounter = 0;
                _linearReloadFlag = false;
            }

            public void WriteRegister(ushort address, byte value)
            {
                switch (address)
                {
                    case 0x4008:
                        _control = (value & 0x80) != 0;
                        _linearReload = value & 0x7F;
                        break;

                    case 0x400A:
                        _timerPeriod = (_timerPeriod & 0x700) | value;
                        break;

                    case 0x400B:
                        _timerPeriod = (_timerPeriod & 0xFF) | ((value & 0x07) << 8);
                        if (Enabled) Length = LengthTable[value >> 3];
                        _linearReloadFlag = true;
                        break;
                }
            }

            public void SetEnabled(bool enabled)
            {
                Enabled = enabled;

                if (!enabled)
                {
                    Length = 0;
                }
            }

            public void ClockTimer(int cycles)
            {
                _timer -= cycles;

                while (_timer <= 0)
                {
                    _timer += Math.Max(1, (int)((_timerPeriod + 1) / Pitch));

                    // The sequencer halts (holding its level) when silenced.
                    // Ultrasonic periods are frozen too, as they only cause pops.
                    if (Length > 0 && _linearCounter > 0 && _timerPeriod >= 2)
                    {
                        _step = (_step + 1) & 31;
                    }
                }
            }

            public void ClockLinearCounter()
            {
                if (_linearReloadFlag)
                {
                    _linearCounter = _linearReload;
                }
                else if (_linearCounter > 0)
                {
                    _linearCounter--;
                }

                if (!_control)
                {
                    _linearReloadFlag = false;
                }
            }

            public void ClockLength()
            {
                if (!_control && Length > 0)
                {
                    Length--;
                }
            }

            public int Output()
            {
                return _step < 16 ? 15 - _step : _step - 16;
            }
        }

        sealed class Noise
        {
            public bool Enabled;
            public int Length;

            int _timerPeriod;
            int _timer;

            /// <summary>Cycles until it may change by itself.</summary>
            public int Left => _timer;

            int _lfsr = 1;
            bool _mode;
            int _volumeParam;
            bool _constantVolume;
            bool _halt;
            int _envelopeDivider;
            int _decayLevel;
            bool _envelopeStart;

            public void Reset()
            {
                Enabled = false;
                Length = 0;
                _timerPeriod = NoisePeriods[0];
                _timer = 0;
                _lfsr = 1;
                _mode = false;
                _volumeParam = 0;
                _constantVolume = false;
                _halt = false;
                _envelopeDivider = 0;
                _decayLevel = 0;
                _envelopeStart = false;
            }

            public void WriteRegister(ushort address, byte value)
            {
                switch (address)
                {
                    case 0x400C:
                        _halt = (value & 0x20) != 0;
                        _constantVolume = (value & 0x10) != 0;
                        _volumeParam = value & 0x0F;
                        break;

                    case 0x400E:
                        _mode = (value & 0x80) != 0;
                        _timerPeriod = NoisePeriods[value & 0x0F];
                        break;

                    case 0x400F:
                        if (Enabled) Length = LengthTable[value >> 3];
                        _envelopeStart = true;
                        break;
                }
            }

            public void SetEnabled(bool enabled)
            {
                Enabled = enabled;

                if (!enabled)
                {
                    Length = 0;
                }
            }

            public void ClockTimer(int cycles)
            {
                _timer -= cycles;

                while (_timer <= 0)
                {
                    _timer += _timerPeriod;

                    var feedback = (_lfsr & 1) ^ ((_lfsr >> (_mode ? 6 : 1)) & 1);
                    _lfsr = (_lfsr >> 1) | (feedback << 14);
                }
            }

            public void ClockEnvelope()
            {
                if (_envelopeStart)
                {
                    _envelopeStart = false;
                    _decayLevel = 15;
                    _envelopeDivider = _volumeParam;
                }
                else if (_envelopeDivider > 0)
                {
                    _envelopeDivider--;
                }
                else
                {
                    _envelopeDivider = _volumeParam;

                    if (_decayLevel > 0)
                    {
                        _decayLevel--;
                    }
                    else if (_halt)
                    {
                        _decayLevel = 15;
                    }
                }
            }

            public void ClockLength()
            {
                if (!_halt && Length > 0)
                {
                    Length--;
                }
            }

            int Volume()
            {
                return _constantVolume ? _volumeParam : _decayLevel;
            }

            public int Output()
            {
                if (Length == 0 || (_lfsr & 1) != 0)
                {
                    return 0;
                }

                return Volume();
            }
        }

        sealed class Dmc
        {
            readonly Apu _apu;

            public bool Enabled;
            public bool Irq;
            public int BytesRemaining;

            int _timer;

            /// <summary>Cycles until it may change by itself.</summary>
            public int Left => _timer;

            int _rateIndex;
            int _sampleAddress = 0xC000;
            int _sampleLength = 1;
            int _currentAddress;
            int _sampleBuffer;
            int _bitsRemaining;
            int _delta;
            bool _loop;
            bool _irqEnable;

            public Dmc(Apu apu)
            {
                _apu = apu;
            }

            public void Reset()
            {
                Enabled = false;
                Irq = false;
                BytesRemaining = 0;
                _timer = 0;
                _rateIndex = 0;
                _sampleAddress = 0xC000;
                _sampleLength = 1;
                _currentAddress = 0xC000;
                _sampleBuffer = 0;
                _bitsRemaining = 0;
                _delta = 0;
                _loop = false;
                _irqEnable = false;
            }

            public int Output => _delta;

            public void WriteRegister(ushort address, byte value)
            {
                switch (address)
                {
                    case 0x4010:
                        _irqEnable = (value & 0x80) != 0;
                        if (!_irqEnable) Irq = false;
                        _loop = (value & 0x40) != 0;
                        _rateIndex = value & 0x0F;
                        break;

                    case 0x4011:
                        _delta = value & 0x7F;
                        break;

                    case 0x4012:
                        _sampleAddress = 0xC000 + (value * 64);
                        break;

                    case 0x4013:
                        _sampleLength = (value * 16) + 1;
                        break;
                }
            }

            public void SetEnabled(bool enabled)
            {
                Enabled = enabled;
                Irq = false;

                if (!enabled)
                {
                    BytesRemaining = 0;
                }
                else if (BytesRemaining == 0)
                {
                    RestartSample();
                }
            }

            void RestartSample()
            {
                _currentAddress = _sampleAddress;
                BytesRemaining = _sampleLength;
            }

            public void ClockTimer(int cycles)
            {
                _timer -= cycles;

                if (_timer > 0)
                {
                    return;
                }

                _timer += DmcRates[_rateIndex];

                if (_bitsRemaining == 0 && BytesRemaining > 0)
                {
                    _sampleBuffer = _apu.ReadMemory((ushort)_currentAddress);
                    _currentAddress = (_currentAddress + 1) & 0xFFFF;

                    if (_currentAddress < 0x8000)
                    {
                        _currentAddress = 0x8000;
                    }

                    BytesRemaining--;
                    _bitsRemaining = 8;
                }

                if (_bitsRemaining > 0)
                {
                    if ((_sampleBuffer & 1) != 0)
                    {
                        _delta = Math.Min(127, _delta + 2);
                    }
                    else
                    {
                        _delta = Math.Max(0, _delta - 2);
                    }

                    _sampleBuffer >>= 1;
                    _bitsRemaining--;

                    if (_bitsRemaining == 0 && BytesRemaining == 0)
                    {
                        if (_loop)
                        {
                            RestartSample();
                        }
                        else if (_irqEnable)
                        {
                            Irq = true;
                        }
                    }
                }
            }
        }
    }
}
