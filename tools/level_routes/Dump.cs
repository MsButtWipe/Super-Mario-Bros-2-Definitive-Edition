// Writes down every area of the levels, for routes.py: dotnet run -c Release -- <rom> <areas.json>
using Nescafe;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using C = Nescafe.Console;

static class Dump
{
    static readonly int[] Worlds = Enumerable.Range(0, 20).Select(l => l / 3).ToArray();

    static object Area(string rom, int level, int area, int page, out byte[] pointers)
    {
        var m = new C { DrawAction = _ => { } };
        m.LoadCartridge(rom);
        var ram = m.CpuMemory;
        void Frame() { m.GoUntilFrame(); m.Apu.TakeSamples(); }

        for (var f = 0; f < 250; f++)
        {
            m.Controller.setButtonState(Controller.Button.Start, f is >= 100 and < 108);
            Frame();
        }

        void Set(int at, int value) => ram.Write((ushort)at, (byte)value);

        for (var f = 0; f < 420; f++)
        {
            Set(0x635, Worlds[level]);

            if (f < 4)
            {
                Set(0x531, level);
            }

            m.Controller.setButtonState(Controller.Button.A, f is >= 10 and < 18);

            if (f >= 14 && ram.Read(0x100) != 0xC0)
            {
                foreach (var (at, value) in new[] { (0x4E7, level), (0x531, level), (0x532, area), (0x533, page), (0x4E8, area), (0x4E9, page) })
                {
                    Set(at, value);
                }
            }

            Frame();

            if (ram.Read(0x100) == 0xC0 && ram.Read(0x4AE) != 0 && f > 100)
            {
                break;
            }
        }

        byte[] Bytes(int from, int count) => Enumerable.Range(from, count).Select(a => ram.Read((ushort)a)).ToArray();
        pointers = Bytes(0x51D, 20);
        return new
        {
            level, area,
            loaded = ram.Read(0x100) == 0xC0 && ram.Read(0x531) == level && ram.Read(0x532) == area,
            across = ram.Read(0xEC), last = ram.Read(0x53F),
            x = (ram.Read(0x14) << 8) | ram.Read(0x28), y = (ram.Read(0x1E) << 8) | ram.Read(0x32),
            pointers = Convert.ToHexString(pointers),
            tiles = Convert.ToHexString(Bytes(0x6000, 0xF0 * 10)),
            enemies = Convert.ToHexString(Bytes(0x7B00, 256)),
        };
    }

    static void Main(string[] args)
    {
        var found = new ConcurrentBag<object>();
        Parallel.For(0, 20, new ParallelOptions { MaxDegreeOfParallelism = 6 }, level =>
        {
            var seen = new HashSet<int> { 0 };
            var left = new Queue<(int Area, int Page)>();
            left.Enqueue((0, 0));

            while (left.TryDequeue(out var next))
            {
                found.Add(Area(args[0], level, next.Area, next.Page, out var pointers));

                for (var i = 0; i < 20; i += 2)
                {
                    if (pointers[i] == level && pointers[i + 1] >> 4 is var area && area < 10 && seen.Add(area))
                    {
                        left.Enqueue((area, pointers[i + 1] & 15));
                    }
                }
            }
        });
        File.WriteAllText(args[1], JsonSerializer.Serialize(found));
        System.Console.WriteLine(found.Count + " areas");
    }
}
