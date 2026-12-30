using System;
using System.Threading;
using System.Diagnostics;
using Nescafe.Mappers;

namespace Nescafe
{
    /// <summary>
    /// Represents a NES console.
    /// </summary>
    public class Console
    {
        /// <summary>
        /// This Console's CPU.
        /// </summary>
        public readonly Cpu Cpu;

        /// <summary>
        /// This Console's PPU
        /// </summary>
        public readonly Ppu Ppu;

    /// <summary>
    /// This Console's APU.
    /// </summary>
    public readonly Apu Apu;

        /// <summary>
        /// This Console's CPU Memory.
        /// </summary>
        public readonly CpuMemory CpuMemory;

        /// <summary>
        /// This Console's PPU Memory.
        /// </summary>
        public readonly PpuMemory PpuMemory;

        /// <summary>
        /// This Console's Controller
        /// </summary>
        /// <remarks>
        /// This is currently set up to only work as controller 1.
        /// </remarks>
        public readonly Controller Controller;

        /// <summary>
        /// Gets or sets the console's Cartridge.
        /// </summary>
        /// <value>The Cartridge currently loaded in this console</value>
        public Cartridge Cartridge { get; private set; }

        /// <summary>
        /// Gets or sets the mapper for the cartridge currently loaded in this console.
        /// </summary>
        /// <value>The mapper for the cartridge currently loaded in this console.</value>
        public Mapper Mapper { get; private set; }

        /// <summary>
        /// Gets or sets the Action called when the Console is ready to draw a frame.
        /// </summary>
        /// <value>The Action called when the Console is ready to draw a frame.</value>
        public Action<byte[]> DrawAction { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this <see cref="T:Nescafe.Console"/> should stop.
        /// </summary>
        /// <value><c>true</c> if the console has been stopped; otherwise, <c>false</c>.</value>
        public bool Stop { get; set; }

        // Used internally to determine if we've reached a new frame
        bool _frameEvenOdd;

        /// <summary>
        /// Initializes a new instance of the <see cref="T:Nescafe.Console"/> class.
        /// </summary>
        public Console()
        {
            Controller = new Controller();

            CpuMemory = new CpuMemory(this);
            PpuMemory = new PpuMemory(this);

            Cpu = new Cpu(this);
            Ppu = new Ppu(this);
            Apu = new Apu(this);
        }

        /// <summary>
        /// Loads a cartridge into the console.
        /// </summary>
        /// <remarks>
        /// Logs information about the cartridge to stdout while loading including
        /// any errors that would cause the method to return <c>false</c>.
        /// </remarks>
        /// <returns><c>true</c>, if cartridge was loaded successfully, <c>false</c> otherwise.</returns>
        /// <param name="path">Path to the iNES cartridge file to load</param>
        public bool LoadCartridge(string path)
        {
            return LoadCartridge(System.IO.File.ReadAllBytes(path));
        }

        /// <summary>
        /// Loads a cartridge from the contents of an iNES file.
        /// </summary>
        public bool LoadCartridge(byte[] data)
        {
            Cartridge = new Cartridge(data);
            if (Cartridge.Invalid) return false;

            // Set mapper
            System.Console.Write("iNES Mapper Number: " + Cartridge.MapperNumber.ToString());
            switch (Cartridge.MapperNumber)
            {
                case 0:
                    System.Console.WriteLine(" (NROM) Supported!");
                    Mapper = new NromMapper(this);
                    break;
                case 1:
                    System.Console.WriteLine(" (MMC1) Supported!");
                    Mapper = new Mmc1Mapper(this);
                    break;
                case 2:
                    System.Console.WriteLine(" (UxROM) Supported!");
                    Mapper = new UxRomMapper(this);
                    break;
                case 4:
                    System.Console.WriteLine(" (MMC3) Supported!");
                    Mapper = new Mmc3Mapper(this);
                    break;
                default:
                    System.Console.WriteLine(" mapper is not supported");
                    return false;
            }

            CpuMemory.Reset();
            PpuMemory.Reset();

            Cpu.Reset();
            Ppu.Reset();
            Apu.Reset();

            _frameEvenOdd = false;
            _owed = 0;
            _untilEvent = 0;
            return true;
        }

        /// <summary>
        /// Forces the console to call <see cref="T:Nescafe.Console.DrawAction"/>
        /// with current data from the PPU.
        /// </summary>
        public void DrawFrame()
        {
            DrawAction(Ppu.BitmapData);
            _frameEvenOdd = !_frameEvenOdd;
        }

        /// <summary>For hooks: stop here instead of at the end of the frame. The next call goes on from there.</summary>
        public bool StopNow { get; set; }

        public void GoUntilFrame()
        {
            bool orig = _frameEvenOdd;
            StopNow = false;
            while (orig == _frameEvenOdd && !StopNow)
            {
                if (Ppu.Scanline != 240) _spareTime = SpareCycles;
                else if (_spareTime > 0 && NeedsTime != null) FinishWork();

                int cpuCycles = Cpu.Step();

                Apu.Step(cpuCycles);

                _owed += cpuCycles * 3; // 3 PPU cycles for each CPU cycle

                if (_owed >= _untilEvent)
                {
                    CatchUp();
                    _untilEvent = Ppu.UntilEvent();
                }
                else if (Cpu.Waits)
                {
                    SkipWaiting();
                }
            }

            CatchUp();
        }

        // Most of the time the game waits in a small loop for the next interrupt.
        // The rounds until then are all the same.
        void SkipWaiting()
        {
            int[] steps = Cpu.Round;
            int count = Cpu.RoundSteps, round = Cpu.RoundCycles, rounds = 0;

            while (_owed + (round * 3) < _untilEvent)
            {
                for (int i = 0; i < count; i++) Apu.Step(steps[i]);
                _owed += round * 3;
                rounds++;
            }

            Cpu.PassRounds(rounds);
        }

        /// <summary>The mapper was written to: there may be other graphics now, or interrupts.</summary>
        public void MapperChanged()
        {
            Ppu.SpritesChanged();
            _untilEvent = 0;
        }

        // The PPU cycles that have passed but were not worked out yet, and after
        // how many of them it does something the CPU notices by itself.
        int _owed, _untilEvent;

        /// <summary>
        /// Brings the PPU to where the CPU is. It works through many cycles at
        /// once, so it only does when something wants to know or change its
        /// state, or when it would interrupt the CPU or end the line.
        /// </summary>
        public void CatchUp()
        {
            if (_owed == 0) return;

            int cycles = _owed;
            _owed = 0;
            _untilEvent -= cycles;
            Ppu.Run(cycles);
        }

        /// <summary>
        /// Whether the game has not finished its work for this frame. The CPU
        /// then gets more time at the end of the picture than the NES has, so
        /// that games neither slow down nor show half of their sprites.
        /// </summary>
        public Func<bool> NeedsTime { get; set; }

        const int SpareCycles = 60000; // two more frames
        int _spareTime;

        void FinishWork()
        {
            CatchUp();

            while (_spareTime > 0 && !StopNow && NeedsTime())
            {
                _spareTime -= Cpu.Step();
            }

            _spareTime = 0;
        }

        /// <summary>
        /// Starts running the console and drawing frames.
        /// </summary>
        public void Start()
        {
            Stop = false;
            byte[] bitmapData = Ppu.BitmapData;

            while (!Stop)
            {
                Stopwatch frameWatch = Stopwatch.StartNew();
                GoUntilFrame();
                frameWatch.Stop();

                long timeTaken = frameWatch.ElapsedMilliseconds;

                int sleepTime = (int)((1000.0 / 60) - timeTaken);
                Thread.Sleep(Math.Max(sleepTime, 0));
            }
        }
    }    
}
