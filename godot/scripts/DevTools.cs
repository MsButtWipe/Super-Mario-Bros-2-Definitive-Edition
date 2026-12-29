using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// Scripted runs for testing, from arguments after "--". Times are in frames
/// since the start, counted while menus are open too.
/// </summary>
public sealed class DevTools
{
    private const int TapFrames = 6;

    private readonly List<(int Frame, Action<Main> Run)> _script = new();
    private readonly HashSet<int> _shots = new();
    private readonly List<float> _samples = new();
    private string _shotFolder = ".";
    private string _wavPath;
    private int _lastFrame = -1;
    private int _frame;
    private int _startGaps;
    private bool _watch;
    private ushort[] _peeks = Array.Empty<ushort>();
    private readonly byte[] _states = new byte[9];

    public string RomPath { get; private set; }
    /// <summary>Hosting only for this computer, which no firewall asks about.</summary>
    public bool Loopback { get; private set; }
    /// <summary>A server for accounts to use for testing, instead of the real one.</summary>
    public string AccountServer { get; private set; }
    /// <summary>A server that plays GitHub, for testing the updater.</summary>
    public string UpdateServer { get; private set; }
    /// <summary>The system the updater should think this is, for testing.</summary>
    public string UpdateSystem { get; private set; }
    /// <summary>Room for a camera at the left and right, as on a phone.</summary>
    public Vector2? Insets { get; private set; }
    public string DriveServer { get; private set; }
    public bool NoRom { get; private set; }
    public bool Turbo { get; private set; }
    private bool _reportSpeed;
    private double _work;

    /// <summary>Whether to say which sprites a visual style has no art for.</summary>
    public bool ReportArt { get; private set; }
    public bool ReportSounds { get; private set; }

    /// <summary>Settings to change for this run, as section/key=value.</summary>
    public List<string> Settings { get; } = new();

    public DevTools(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--rom": RomPath = args[++i]; break;
                case "--report-texts": Language.Missing = text => GD.Print("No translation: " + text); break;
                case "--no-rom": NoRom = true; break;
                case "--account-server": AccountServer = args[++i]; break;
                case "--drive-server": DriveServer = args[++i]; break;
                case "--update-server": UpdateServer = args[++i]; break;
                case "--update-system": UpdateSystem = args[++i]; break;
                case "--notch": Insets = args[++i].Split(',').Select(int.Parse).ToArray() is var sides ? new Vector2(sides[0], sides[1]) : null; break;
                case "--type": AddTyping(args[++i]); break;
                case "--play": AddPlay(args[++i]); break;
                case "--level": AddLevel(args[++i]); break;
                case "--together": AddTogether(args[++i]); break;
                case "--room-server": OnlineRoom.OtherServer = args[++i]; break;
                case "--room-code": OnlineRoom.OtherCode = args[++i]; break;
                case "--host-room": var hostAt = int.Parse(args[++i]); _script.Add((hostAt, main => main.Online.Host())); break;
                case "--join-room": var (joinAt, _, room) = Parse(args[++i]); _script.Add((joinAt, main => main.Online.JoinRoom(room))); break;
                case "--loopback": Loopback = true; break;
                case "--rivals": Battle.Rivals = int.Parse(args[++i]); break;
                case "--watch-computers": Battle.WatchComputers = true; break;
                case "--follow": RaceTrack.Followed = int.Parse(args[++i]); break;
                case "--set": Settings.Add(args[++i]); break;
                case "--report-art": ReportArt = true; break;
                case "--report-sounds": ReportSounds = true; break;
                case "--turbo": Turbo = true; break;
                case "--report-speed": _reportSpeed = true; break;
                case "--stutter": _stutter = args[++i].Split(':').Select(int.Parse).ToArray(); break; // every so many frames : for this many ms : and each frame
                case "--report-hitches": _reportHitches = true; break;
                case "--frames": _lastFrame = int.Parse(args[++i]); break;
                case "--shots": _shots.UnionWith(args[++i].Split(',').Select(int.Parse)); break;
                case "--shot-dir": _shotFolder = args[++i]; break;
                case "--wav": _wavPath = args[++i]; break;
                case "--key": AddKey(args[++i]); break;
                case "--hold": AddHold(args[++i]); break;
                case "--pad": AddPad(args[++i]); break;
                case "--stick": AddStick(args[++i]); break;
                case "--mouse": AddMouse(args[++i]); break;
                case "--finger": AddFinger(args[++i]); break;
                case "--poke": AddPoke(args[++i]); break;
                case "--state": AddState(args[++i]); break;
                case "--watch": _watch = true; break;
                case "--peek": _peeks = args[++i].Split(',').Select(a => Convert.ToUInt16(a, 16)).ToArray(); break;
                case "--map": AddMap(args[++i]); break;
                case "--drop": var (dropAt, _, dropped) = Parse(args[++i]); _script.Add((dropAt, main => main.GetWindow().EmitSignal(Window.SignalName.FilesDropped, new[] { dropped }))); break;
                case "--resize": AddResize(args[++i]); break;
            }
        }
    }

    // FRAME[-END]:VALUE, held until END or for a short tap.
    private static (int From, int To, string Value) Parse(string text)
    {
        var parts = text.Split(':', 2);
        var range = parts[0].Split('-');
        var from = int.Parse(range[0]);
        return (from, range.Length > 1 ? int.Parse(range[1]) : from + TapFrames, parts[1]);
    }

    private void Send(int frame, InputEvent input)
    {
        _script.Add((frame, _ => Input.ParseInputEvent(input)));
    }

    // FRAME or FRAME:KIND,LEVEL starts a run at a frame, as the menu does.
    // FRAME:MODE:PLAYERS, the first of them with the keyboard
    private void AddTogether(string text)
    {
        var parts = text.Split(':');
        var devices = new[] { GameSettings.Keyboard, GameSettings.SecondKeyboard, "test 3", "test 4", "test 5", "test 6", "test 7", "test 8" }[..int.Parse(parts[2])];
        _script.Add((int.Parse(parts[0]), main => main.PlayTogetherNow(Enum.Parse<PlayMode>(parts[1]), devices)));
    }

    private void AddPlay(string text)
    {
        var parts = text.Split(':', ',');
        var plan = parts.Length < 3 ? new RunPlan(RunKind.Story) : new RunPlan(Enum.Parse<RunKind>(parts[1]), int.Parse(parts[2]));
        _script.Add((int.Parse(parts[0]), main => main.StartRunNow(plan)));
    }

    /// <summary>FRAME:FILE plays a level from the editor, or a new one without a file.</summary>
    private void AddLevel(string text)
    {
        var parts = text.Split(':', 2);
        var level = parts[1] == "" ? CustomLevel.New() : CustomLevels.Load(parts[1]) ?? throw new ArgumentException("No level in " + parts[1]);
        _script.Add((int.Parse(parts[0]), main => main.StartRunNow(new RunPlan(RunKind.Custom, Levels.At(level.World, 0), Character: 0, Custom: level))));
    }

    private void AddKey(string text)
    {
        var (from, to, value) = Parse(text);
        var code = OS.FindKeycodeFromString(value);
        Send(from, new InputEventKey { Keycode = code, PhysicalKeycode = code, Unicode = (long)code < 128 ? (long)code : 0, Pressed = true });
        Send(to, new InputEventKey { Keycode = code, PhysicalKeycode = code });
    }

    // FRAME:TEXT, one character per frame.
    private void AddTyping(string text)
    {
        var frame = int.Parse(text[..text.IndexOf(':')]);

        foreach (var c in text[(text.IndexOf(':') + 1)..])
        {
            Send(frame, new InputEventKey { Unicode = c, Pressed = true });
            Send(frame + 1, new InputEventKey());
            frame += 2;
        }
    }

    // FRAME[-END]:BUTTON, or BUTTON@CONTROLLER for another than the first.
    private void AddPad(string text)
    {
        var (from, to, value) = Parse(text);
        var parts = value.Split('@').Select(int.Parse).ToArray();
        var button = (JoyButton)parts[0];
        var device = parts.Length > 1 ? parts[1] : 0;
        Send(from, new InputEventJoypadButton { Device = device, ButtonIndex = button, Pressed = true });
        Send(to, new InputEventJoypadButton { Device = device, ButtonIndex = button });
    }

    private void AddStick(string text)
    {
        var (from, to, value) = Parse(text);
        var parts = value.Split(',');
        var axis = (JoyAxis)int.Parse(parts[0]);
        Send(from, new InputEventJoypadMotion { Axis = axis, AxisValue = float.Parse(parts[1], CultureInfo.InvariantCulture) });
        Send(to, new InputEventJoypadMotion { Axis = axis, AxisValue = 0 });
    }

    // FRAME:X,Y,BUTTON in window pixels; button 0 only moves.
    private void AddMouse(string text)
    {
        var (from, to, value) = Parse(text);
        var parts = value.Split(',').Select(int.Parse).ToArray();
        var point = new Vector2(parts[0], parts[1]);
        Send(from, new InputEventMouseMotion { Position = point, GlobalPosition = point });

        if (parts[2] > 0)
        {
            var button = (MouseButton)parts[2];
            Send(from + 1, new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = button, Pressed = true });
            Send(to + 1, new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = button });
        }
    }

    // FRAME[-END]:X,Y[,X2,Y2] in window pixels; with a second place, the finger is dragged there.
    private int _fingers;

    private void AddFinger(string text)
    {
        var (from, to, value) = Parse(text);
        var parts = value.Split(',').Select(int.Parse).ToArray();
        var (start, end) = (new Vector2(parts[0], parts[1]), new Vector2(parts[^2], parts[^1]));
        var finger = _fingers++ % 2;
        Send(from, new InputEventScreenTouch { Index = finger, Position = start, Pressed = true });

        for (var frame = from + 1; frame < to && start != end; frame++)
        {
            Send(frame, new InputEventScreenDrag { Index = finger, Position = start.Lerp(end, (frame - from) / (float)(to - from)), Relative = (end - start) / (to - from) });
        }

        Send(to, new InputEventScreenTouch { Index = finger, Position = end });
    }

    // FRAME[-END]:ADDRESS=VALUE in hexadecimal; with an end, every frame until then.
    // FRAME-END:PLAYER=BUTTONS, for the third and fourth player, as the game stores a controller.
    private void AddHold(string text)
    {
        var (from, to, value) = Parse(text);
        var parts = value.Split('=');
        var device = parts[0] switch { "1" => GameSettings.Keyboard, "2" => GameSettings.SecondKeyboard, _ => "test " + parts[0] };
        _script.Add((from, _ => GameSettings.Tested[device] = Convert.ToByte(parts[1], 16)));
        _script.Add((to, _ => GameSettings.Tested[device] = 0));
    }

    private void AddPoke(string text)
    {
        var (from, to, value) = Parse(text);
        var parts = value.Split('=').Select(p => Convert.ToInt32(p, 16)).ToArray();

        for (var frame = from; frame <= (text.Split(':')[0].Contains('-') ? to : from); frame++)
        {
            _script.Add((frame, main => main.Console.CpuMemory.Write((ushort)parts[0], (byte)parts[1])));
        }
    }

    // FRAME:ADDRESS,ADDRESS prints the screen, menu and those bytes.
    private void AddState(string text)
    {
        var (from, _, value) = Parse(text);
        _script.Add((from, main =>
        {
            var bytes = value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a + "=" + main.Console.CpuMemory.Read(Convert.ToUInt16(a, 16)).ToString("X2"));
            GD.Print($"STATE {from} {main.CurrentScreen} menu={main.Menu.Describe()} window={main.GetWindow().Size} others={main.Online.Others.Count()} {string.Join(' ', bytes)}");
        }));
    }

    // FRAME:NAME saves the whole area in each style, and its blocks.
    private void AddMap(string text)
    {
        var (from, _, name) = Parse(text);
        _script.Add((from, main =>
        {
            var ram = main.Console.CpuMemory;
            var path = Path.Combine(_shotFolder, name);
            File.WriteAllBytes(path + ".bin", Enumerable.Range(0, 0x960).Select(i => ram.Read((ushort)(0x6000 + i)))
                .Concat(ram.Added).Concat(Enumerable.Range(0, 0x800).Select(i => ram.Read((ushort)i))).ToArray());
            main.DrawWholeArea(path);
        }));
    }

    private void AddResize(string text)
    {
        var (from, _, value) = Parse(text);
        var parts = value.Split('x').Select(int.Parse).ToArray();
        _script.Add((from, main => main.GetWindow().Size = new Vector2I(parts[0], parts[1])));
    }

    private int[] _stutter;
    private bool _reportHitches, _wasLoading;
    private ulong _hitchTime;

    public void Record(float[] samples)
    {
        if (_wavPath != null)
        {
            _samples.AddRange(samples);
        }
    }

    public void Tick(Main main)
    {
        if (Turbo)
        {
            Engine.MaxFps = 0;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        }

        _work += Performance.GetMonitor(Performance.Monitor.TimeProcess);

        if (_stutter != null)
        {
            // Like a slow phone
            System.Threading.Thread.Sleep(_frame % _stutter[0] == 0 ? _stutter[1] : _stutter[2]);
        }

        if (_reportHitches)
        {
            // The time since the last frame, how much of it was the game's own work, and the sound that waits
            var now = Time.GetTicksUsec();
            var took = (now - _hitchTime) / 1000.0;
            _hitchTime = now;

            if (_frame > 0 && (took > 25 || main.IsLoading || _wasLoading || _frame % 100 == 0))
            {
                GD.Print($"Frame {_frame}: {took:F1} ms ({main.GetProcessDeltaTime() * 1000:F1} by the engine), {main.WorkTime:F1} ms of work, {main.SoundWaiting * 1000:F0} ms of sound waiting, {main.SoundLost / 44.1:F0} ms lost, {main.SoundAhead} ahead, {main.Cushion * 1000:F0} ms wanted, {main.AudioGaps - _startGaps} gaps{(main.IsLoading ? ", loading" : "")}");
            }

            _wasLoading = main.IsLoading;
        }

        if (_reportSpeed && _frame % 120 == 0)
        {
            GD.Print($"Speed at {_frame}: {_work * 1000 / 120:F1} ms of work per frame, {Engine.GetFramesPerSecond()} frames per second, {main.AudioGaps} gaps in the sound.");
            _work = 0;
        }

        if (_frame == 60)
        {
            _startGaps = main.AudioGaps; // loading always leaves some
        }

        if (_shots.Contains(_frame))
        {
            Directory.CreateDirectory(_shotFolder);
            main.TouchControls.Picture().SavePng(Path.Combine(_shotFolder, $"shot_{_frame:D5}.png"));
        }

        if (_watch && main.Console != null)
        {
            WatchObjects(main);
        }

        if (_peeks.Length > 0 && main.Console != null)
        {
            GD.Print($"Memory at {_frame}: " + string.Join(' ', _peeks.Select(a => main.Console.CpuMemory.Read(a).ToString("X2"))));
        }

        foreach (var step in _script.Where(s => s.Frame == _frame).ToArray())
        {
            step.Run(main);
        }

        if (_frame == _lastFrame)
        {
            GD.Print($"Finished {_frame} frames, {main.AudioGaps - _startGaps} gaps in the sound, {main.BlackFrames} black frames.");
            FinishWav();
            main.GetTree().Quit();
        }

        _frame++;
    }

    /// <summary>Prints where in the picture each enemy or item appears and goes.</summary>
    private void WatchObjects(Main main)
    {
        var ram = main.Console.CpuMemory;

        if (_frame % 20 == 0 && main.CurrentScreen == GameScreen.Level && main.Party.Active)
        {
            GD.Print($"PLAYERS {_frame} " + main.Party.Describe());
        }

        for (var slot = 0; slot < _states.Length; slot++)
        {
            var state = ram.Read((ushort)(0x51 + slot));

            if (state != 0 != (_states[slot] != 0) && main.CurrentScreen == GameScreen.Level)
            {
                var x = (short)((ram.Read((ushort)(0x15 + slot)) << 8) | ram.Read((ushort)(0x29 + slot)));
                var camera = (ram.Read(0x04BE) << 8) | ram.Read(0x04C0);
                GD.Print($"{(state != 0 ? "NEW " : "GONE")} {_frame} slot {slot} type {ram.Read((ushort)(0x90 + slot)):X2} level x {x} in picture {main.NesLeft + x - camera}");
            }

            _states[slot] = state;
        }
    }

    private void FinishWav()
    {
        if (_wavPath == null)
        {
            return;
        }

        using var stream = File.Create(_wavPath);
        using var writer = new BinaryWriter(stream);

        var dataSize = _samples.Count * 2;
        var ascii = System.Text.Encoding.ASCII;

        writer.Write(ascii.GetBytes("RIFF"));
        writer.Write(36 + dataSize);
        writer.Write(ascii.GetBytes("WAVE"));
        writer.Write(ascii.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(Nescafe.Apu.SampleRate);
        writer.Write(Nescafe.Apu.SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write(ascii.GetBytes("data"));
        writer.Write(dataSize);

        foreach (var sample in _samples)
        {
            writer.Write((short)(Math.Clamp(sample, -1f, 1f) * 32767));
        }

        GD.Print("Saved WAV: " + _wavPath);
    }
}
