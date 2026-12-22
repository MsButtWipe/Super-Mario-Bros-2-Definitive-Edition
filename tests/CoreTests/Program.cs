using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Nescafe;
using C = Nescafe.Console;

// Tests for the NES core. Usage: CoreTests [path to smb2.nes]
static class Program
{
    static int _failed;

    static void Test(string name, Action body)
    {
        try { body(); System.Console.Error.WriteLine("PASS " + name); }
        catch (Exception e) { _failed++; System.Console.Error.WriteLine("FAIL " + name + ": " + e.Message.Split('\n')[0]); }
    }

    static void Equal(double expected, double actual, double tolerance = 0)
    {
        if (Math.Abs(expected - actual) > tolerance) throw new Exception($"expected {expected}, got {actual}");
    }

    static C Machine(byte[] code, bool verticalMirroring = false, bool keepFile = false)
    {
        var rom = new byte[16 + 32768 + 8192];
        new byte[] { 0x4E, 0x45, 0x53, 0x1A, 2, 1, (byte)(verticalMirroring ? 1 : 0), 0 }.CopyTo(rom, 0);
        code.CopyTo(rom, 16 + 0x4000);           // $C000
        for (var v = 0x7FFA; v < 0x8000; v += 2) { rom[16 + v] = 0x00; rom[17 + v] = 0xC0; }
        var path = Path.GetTempFileName();
        File.WriteAllBytes(path, rom);
        var console = new C { DrawAction = _ => { } };
        if (!console.LoadCartridge(path)) throw new Exception("load failed");
        File.WriteAllBytes(path, rom);           // throws if the cartridge still locks the file
        File.Delete(path);
        return console;
    }

    static int CyclesOfLast(byte[] code, int steps)
    {
        var console = Machine(code);
        var cycles = 0;
        for (var i = 0; i < steps; i++) cycles = console.Cpu.Step();
        return cycles;
    }

    static void Run(C m, int cycles) { for (var i = 0; i < cycles; i += 4) m.Apu.Step(4); }

    static readonly byte[] Loop = { 0x4C, 0x00, 0xC0 };

    static int Main(string[] args)
    {
        System.Console.SetOut(TextWriter.Null);

        Test("ROM file is not locked after loading", () => Machine(Loop));
        Test("LDA abs,X same page = 4 cycles", () => Equal(4, CyclesOfLast(new byte[] { 0xA2, 0x01, 0xBD, 0x00, 0xC0 }, 2)));
        Test("LDA abs,X page cross = 5 cycles", () => Equal(5, CyclesOfLast(new byte[] { 0xA2, 0x01, 0xBD, 0xFF, 0xC0 }, 2)));
        Test("BNE taken same page = 3 cycles", () => Equal(3, CyclesOfLast(new byte[] { 0xA2, 0x01, 0xD0, 0x02 }, 2)));
        Test("BMI taken same page = 3 cycles", () => Equal(3, CyclesOfLast(new byte[] { 0xA2, 0x80, 0x30, 0x02 }, 2)));

        Test("One frame is 29780.5 CPU cycles", () =>
        {
            var console = Machine(Loop);
            console.GoUntilFrame();
            var start = console.Cpu.Cycles;
            for (var i = 0; i < 60; i++) console.GoUntilFrame();
            Equal(29780.67, (console.Cpu.Cycles - start) / 60.0, 0.2);
        });

        Test("Horizontal mirroring of $2800", () => Equal(0x400, Machine(Loop).Mapper.VramAddressToIndex(0x2800)));
        Test("Write-only PPU registers can be read", () => { var m = Machine(Loop); for (var r = 0x2000; r < 0x2008; r++) m.CpuMemory.Read((ushort)r); });
        Test("PPU data access above $3FFF wraps", () => { var m = Machine(Loop); m.CpuMemory.Write(0x2006, 0x7F); m.CpuMemory.Write(0x2006, 0x01); m.CpuMemory.Write(0x2007, 1); });

        Test("Screen turned off shows the backdrop", () =>
        {
            var m = Machine(Loop);
            m.PpuMemory.Write(0x3F00, 0x21);
            m.GoUntilFrame(); m.GoUntilFrame();
            Equal(0x21, m.Ppu.BitmapData[120 * 256 + 128]);
        });

        Test("Enabling NMI during vblank fires it", () =>
        {
            var m = Machine(Loop);
            m.GoUntilFrame();
            while (m.Ppu.Scanline != 245) { var c = m.Cpu.Step(); for (var i = 0; i < c * 3; i++) m.Ppu.Step(); }
            var before = m.CpuMemory.Read(0x01FB);
            m.CpuMemory.Write(0x01FD, 0xEE);
            m.CpuMemory.Write(0x2000, 0x80);
            m.Cpu.Step(); m.Cpu.Step();
            if (m.CpuMemory.Read(0x01FD) == 0xEE) throw new Exception("no interrupt");
        });

        Test("Triangle note stops with its linear counter", () =>
        {
            var m = Machine(Loop);
            m.Apu.WriteRegister(0x4015, 4); m.Apu.WriteRegister(0x4008, 0x04);
            m.Apu.WriteRegister(0x400A, 0x80); m.Apu.WriteRegister(0x400B, 0x08);
            Run(m, 20000);
            if (m.Apu.TakeSamples().Max(Math.Abs) < 0.01) throw new Exception("never sounded");
            Run(m, 150000); m.Apu.TakeSamples(); Run(m, 40000);
            Equal(0, m.Apu.TakeSamples().Max(Math.Abs), 0.002);
        });

        Test("Disabled channel ignores new notes", () =>
        {
            var m = Machine(Loop);
            m.Apu.WriteRegister(0x4015, 0); m.Apu.WriteRegister(0x4003, 0x08);
            Equal(0, m.Apu.ReadStatus() & 1);
        });

        if (args.Length > 0) Game(args[0]);
        System.Console.Error.WriteLine(_failed == 0 ? "ALL PASSED" : _failed + " FAILED");
        return _failed;
    }

    static void Game(string rom)
    {
        Test("SMB2 boots into World 1-1 and survives 3600 frames", () =>
        {
            var m = new C { DrawAction = _ => { } };
            m.LoadCartridge(rom);
            var gameplay = -1; var transitions = 0; byte lastArea = 0;
            var clock = Stopwatch.StartNew();
            for (var f = 0; f < 3600; f++)
            {
                m.Controller.setButtonState(Controller.Button.Start, f is >= 100 and < 108);
                m.Controller.setButtonState(Controller.Button.A, f is >= 300 and < 308 || (f > 800 && f % 24 < 12));
                m.Controller.setButtonState(Controller.Button.Right, f > 800 && f % 900 < 600);
                m.Controller.setButtonState(Controller.Button.Left, f > 800 && f % 900 >= 600);
                m.Controller.setButtonState(Controller.Button.Up, f > 800 && f % 60 < 4);
                m.GoUntilFrame();
                if (gameplay < 0 && m.CpuMemory.Read(0x100) == 0xC0) gameplay = f;
                var area = m.CpuMemory.Read(0x532);
                if (area != lastArea) { transitions++; lastArea = area; }
            }
            System.Console.Error.WriteLine($"  gameplay at frame {gameplay}, area changes {transitions}, {clock.Elapsed.TotalMilliseconds / 3600:F2} ms per frame");
            if (gameplay < 0) throw new Exception("never reached gameplay");
        });
    }
}
