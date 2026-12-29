using Nescafe;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Smb2Godot;

/// <summary>
/// Music and sounds from the other versions of the game. The NES game asks for
/// a sound by writing to one of its queues; this listens to that, and plays
/// what the other version plays there. The sound program of the NES keeps
/// running, only silent, because the game waits for its music.
/// </summary>
public sealed class StyleSound
{
    // Queues of the NES sound program, from $0600
    private const int Music = 0, Sample = 1, Effect1 = 2, Jingle = 3, Effect2 = 4, Effect3 = 5;
    private const byte TitleSong = 0x80, ThrowSound = 0x08, HitSound = 0x20;
    private const ushort Queues = 0x0600, JinglePlaying = 0x0606, MusicPlaying = 0x0609;
    private const ushort Character = 0x8F, CrouchTime = 0x04CA, StackKind = 0x0100;
    private const byte Paused = 0x41, StopMusic = 0x80, FullCrouch = 60;
    private const int SoundProgram = 0x8000, SoundProgramEnd = 0x9000;

    private const int AdvanceSongs = 0xF4368, AdvanceSongCount = 447;

    /// <summary>
    /// A moment with a sound. SNES: port and number. GBA: song. Voice: what the
    /// character says, 270 to 298, for Mario.
    /// </summary>
    private sealed record Cue(int Port, byte Snes, int Gba, int Voice = 0);

    // The voices of the four characters are this far from Mario's.
    private static readonly int[] VoiceOf = { 0, 104, 147, 77 }; // Mario, Princess, Toad, Luigi
    private static readonly int[] Chosen = { 272, 377, 414, 349 };

    private static readonly Dictionary<int, Cue> Songs = new()
    {
        [0x001] = new(2, 0x01, 171),      // outside
        [0x002] = new(2, 0x04, 174),      // choosing a character
        [0x004] = new(2, 0x06, 172),      // inside
        [0x008] = new(2, 0x08, 175),      // boss
        [0x010] = new(2, 0x0D, 182, 291), // star
        [0x020] = new(2, 0x05, 173),      // Subspace
        [0x040] = new(2, 0x07, 176),      // Wart
        [0x080] = new(2, 0x11, 170),      // title
        [0x101] = new(2, 0x0C, 180, 292), // mushroom
        [0x102] = new(2, 0x0B, 177),      // boss beaten
        [0x104] = new(2, 0x0E, 184),      // ending
        [0x108] = new(2, 0x09, 181),      // life lost, or nothing won
        [0x110] = new(2, 0x0A, 179),      // game over
        [0x120] = new(2, 0x10, 178),      // crystal ball, or won
        [0x140] = new(2, 0x0F, 180),      // warp, or Bonus Chance
    };

    // What is played for each bit of a queue, unless the place in the game says better
    private static readonly Cue[][] Usual =
    {
        null,
        new Cue[] { new(3, 0x0F, 196), null, new(0, 0x04, 192, 286), new(0, 0x2B, 203, 276), new(3, 0x20, 236), null, new(3, 0x28, 215), new(0, 0, 0, 284) },
        new Cue[] { new(0, 0x20, 216), new(0, 0x10, 218), new(3, 0x3B, 189), new(0, 0x31, 188, 293), new(3, 0x05, 205), new(0, 0x0F, 219), new(0, 0x2F, 195), new(0, 0x2C, 209) },
        null,
        new Cue[] { new(1, 0x01, 220), new(0, 0x30, 191), new(3, 0x01, 201), new(0, 0x04, 222, 285), new(0, 0x23, 217), new(0, 0x0A, 210, 291), null, null },
        new Cue[] { new(3, 0x49, 199), new(3, 0x35, 221), new(3, 0x09, 206), null, null, null, null, null },
    };

    private static readonly Cue Silent = new(0, 0, 0);
    private static readonly Cue HawkCloses = new(0, 0x2D, 208), Fireball = new(3, 0x17, 216), Move = new(3, 0x01, 186), Beaten = new(0, 0x34, 190);
    private static readonly Cue PauseCue = new(0, 0x43, 207), HighJump = new(3, 0x2D, 202, 279), JumpVoice = new(0, 0, 0, 274);

    // The same NES sound is used for different things. Where the game asks for it tells which.
    private static readonly Dictionary<int, Cue> Places = new()
    {
        [0x24FE] = Silent with { Port = 1, Snes = 0x01, Gba = 220 }, // the freed Subcons jump
        [0x4DFF] = HawkCloses,
        [0x511A] = new(3, 0x4A, 200),      // bomb
        [0x5192] = Silent,                 // potion, together with another sound
        [0x53A5] = new(0, 0x2E, 198),      // Phanto wakes up
        [0x5999] = Beaten,
        [0x599E] = Silent,                 // together with the one before
        [0x68AC] = Fireball,
        [0x69E6] = Silent,
        [0x7097] = HawkCloses,
        [0x722D] = new(3, 0x46, 233),      // Wart spits
        [0x7A2E] = new(0, 0x33, 192, 286), // hurt by an enemy
        [0x1E2FB] = Move,
        [0x1E308] = Move,
        [0x1E3B0] = new(0, 0x3C, 187, -1), // character chosen
        [0x1E881] = new(3, 0x42, 211),     // reels turn
        [0x1EAD8] = new(0, 0x42, 211),     // a reel stops
    };

    private readonly Dictionary<int, Cue> _places = new(); // where they are in this version of the game
    private readonly Styles _styles;
    private readonly GameSettings _settings;
    private readonly ConditionalWeakTable<Nescafe.Console, object> _known = new();
    private readonly Random _random = new();
    private readonly SnesPlayer[] _snes = new SnesPlayer[2];
    private readonly GbaSound[] _gba = new GbaSound[2];
    private Nescafe.Console _console;
    private GbaSound _voices;
    private byte _jingleBefore;
    private bool _paused, _crouched, _asked, _introPlays;
    private int _musicStyle, _effectStyle;
    private int _song;
    private float[] _side = Array.Empty<float>();

    public StyleSound(Styles styles, GameSettings settings)
    {
        _styles = styles;
        _settings = settings;
    }

    /// <summary>For testing: told about everything the game asks for.</summary>
    public Action<string> Report { get; set; }

    /// <summary>Whether the NES should leave the music to this.</summary>
    public bool HasMusic => _musicStyle != Styles.Classic;

    /// <summary>Whether the NES should leave the sounds to this.</summary>
    public bool HasEffects => _effectStyle != Styles.Classic;

    /// <summary>Half of what is louder on the left than on the right, for each sample of the last mix.</summary>
    public float[] Side => _side;

    /// <summary>Listens to this game from now on.</summary>
    public void Listen(Nescafe.Console console, Smb2Code code)
    {
        if (console == _console)
        {
            return;
        }

        _console = console;
        Silence();
        _places.Clear();

        foreach (var (place, cue) in Places)
        {
            if (code.Has($"Sound{place:X}"))
            {
                _places[code.Offset($"Sound{place:X}")] = cue;
            }
        }

        if (!_known.TryGetValue(console, out _))
        {
            _known.Add(console, null);
            console.CpuMemory.Asked = (queue, value) => Heard(console, queue, value);
        }

        Resume();
    }

    private void Silence()
    {
        for (var i = 0; i < 2; i++)
        {
            _snes[i] = null;
            _gba[i]?.StopAll();
        }

        _voices?.StopAll();
    }

    // --- Listening -----------------------------------------------------------

    private void Heard(Nescafe.Console console, int queue, byte value)
    {
        if (console != _console || value == 0)
        {
            return;
        }

        var cpu = console.Cpu;
        var place = cpu.Next >= 0x8000 ? console.Mapper.PrgOffset(cpu.Next) - 3 : -1;

        if (place is >= SoundProgram and < SoundProgramEnd)
        {
            return; // drums
        }

        Report?.Invoke($"sound {queue} {value:X2} at {place:X}");

        if (queue is Music or Jingle)
        {
            _asked = true;
            Start(queue == Music ? value : value == StopMusic ? 0 : 0x100 | value);
            return;
        }

        if (!_places.TryGetValue(place, out var cue))
        {
            for (var bit = 0; bit < 8 && cue == null; bit++)
            {
                cue = (value & (1 << bit)) != 0 ? Usual[queue][bit] : null;
            }
        }

        if (cue != null)
        {
            Play(cue);

            if (queue == Effect2 && value == 1 && _random.Next(8) == 0)
            {
                Say(JumpVoice.Voice);
            }
        }
    }

    private void Start(int song)
    {
        _song = song;

        if (!Songs.TryGetValue(song, out var cue))
        {
            StopSong();
            return;
        }

        if (_musicStyle == Styles.AllStars)
        {
            _snes[0]?.Play(cue.Port, cue.Snes);
        }
        else if (_musicStyle == Styles.Advance)
        {
            _gba[0]?.Play(cue.Gba);
        }

        Say(cue.Voice);
    }

    private void StopSong()
    {
        _snes[0]?.Play(2, StopMusic);
        _gba[0]?.StopAll();
    }

    /// <summary>The music that the NES is playing now, from its start.</summary>
    private void Resume()
    {
        if (_console == null)
        {
            return;
        }

        var ram = _console.CpuMemory;
        var (jingle, music) = (ram.Read(JinglePlaying), ram.Read(MusicPlaying));
        var song = jingle != 0 ? 0x100 | jingle : music;

        if (Songs.TryGetValue(song, out var cue))
        {
            _song = song;
            _snes[0]?.Play(cue.Port, cue.Snes);
            _gba[0]?.Play(cue.Gba);
        }
    }

    private void Play(Cue cue)
    {
        if (_effectStyle == Styles.AllStars && cue.Snes != 0)
        {
            _snes[1]?.Play(cue.Port, cue.Snes);
        }
        else if (_effectStyle == Styles.Advance && cue.Gba != 0)
        {
            _gba[1]?.Play(cue.Gba);
        }

        Say(cue.Voice);
    }

    private void Say(int line)
    {
        if (_voices == null || line == 0)
        {
            return;
        }

        var who = _console.CpuMemory.Read(Character) & 3;
        _voices.Play(line < 0 ? Chosen[who] : line + VoiceOf[who]);
    }

    /// <summary>What can be heard in the intro. The music and jumps are those of the game.</summary>
    public void PlayIntro(Intro.Sound sound)
    {
        var ram = _console.CpuMemory;

        switch (sound)
        {
            case Intro.Sound.Music:
                ram.Write(Queues + Music, TitleSong);
                break;

            // The song ends before the intro does, but for that of Advance, which goes on by itself.
            case Intro.Sound.None when _musicStyle != Styles.Advance && _introPlays && ram.Read(MusicPlaying) == 0:
                ram.Write(Queues + Music, TitleSong);
                break;

            case Intro.Sound.Jump:
                ram.Write(Queues + Effect2, 0x01);
                break;

            case not Intro.Sound.None when _effectStyle == Styles.Advance:
                _gba[1]?.Play(sound switch { Intro.Sound.Skid => 223, Intro.Sound.LogoOut => 257, Intro.Sound.LogoLands => 248, Intro.Sound.Voice => 258, _ => 259 });
                break;

            case Intro.Sound.Skid:
                Squeak();
                break;

            case Intro.Sound.LogoOut:
                ram.Write(Queues + Effect1, ThrowSound);
                break;

            case Intro.Sound.LogoLands:
                ram.Write(Queues + Effect1, HitSound);
                break;
        }

        _introPlays = ram.Read(MusicPlaying) != 0; // so that it starts by itself the first time
    }

    // --- Skidding ------------------------------------------------------------

    private const ushort PlayerState = 0x50, InAir = 0x99, SpeedX = 0x3C, Held = 0xF7;
    private const int SkidSpeed = 0x0C, SkidSong = 223, SkidStep = 1800;
    private static readonly float[] SkidNotes = { 1976, 2637, 2217, 2960 };
    private int _skidLeft;
    private double _skidPhase;
    private bool _skids;

    private void Squeak() => _skidLeft = SkidStep * SkidNotes.Length;

    // Holding the other way than where one still slides to, on the ground
    private void ListenForSkid(CpuMemory ram, bool inLevel)
    {
        var speed = (sbyte)ram.Read(SpeedX);
        var held = ram.Read(Held) & 3;
        var skids = inLevel && ram.Read(PlayerState) == 0 && ram.Read(InAir) == 0 && ((speed >= SkidSpeed && held == 2) || (speed <= -SkidSpeed && held == 1));

        if (skids && !_skids && _settings["audio/skid_sfx"] == 1)
        {
            Report?.Invoke("skid");

            if (_effectStyle == Styles.Advance)
            {
                _gba[1]?.Play(SkidSong);
            }
            else
            {
                Squeak();
            }
        }

        _skids = skids;
    }

    // Neither the NES nor the SNES game has a sound for it.
    private void AddSkid(float[] samples, float volume)
    {
        for (var i = 0; i < samples.Length && _skidLeft > 0; i++, _skidLeft--)
        {
            var done = (SkidStep * SkidNotes.Length) - _skidLeft;
            _skidPhase += SkidNotes[done / SkidStep] / Apu.SampleRate;
            samples[i] += ((_skidPhase % 1) < 0.5 ? 0.05f : -0.05f) * volume * (1 - (done % SkidStep / (float)SkidStep * 0.7f));
        }
    }

    // --- Each frame ----------------------------------------------------------

    /// <summary>After every frame, also those that make no sound.</summary>
    public void Tick(bool inLevel)
    {
        Choose();

        if (_console.Apu.StandsStill)
        {
            return; // nobody hears this frame
        }

        var ram = _console.CpuMemory;
        var jingle = ram.Read(JinglePlaying);

        if (_jingleBefore != 0 && jingle == 0 && !_asked && ram.Read(MusicPlaying) != 0)
        {
            Resume(); // the music goes on after a jingle
        }

        _jingleBefore = jingle;
        _asked = false;

        var paused = ram.Read(StackKind) == Paused;

        if (paused && !_paused)
        {
            Play(PauseCue);
        }

        _paused = paused;

        ListenForSkid(ram, inLevel);

        var crouched = ram.Read(CrouchTime) == FullCrouch;

        if (crouched && !_crouched)
        {
            Play(HighJump);
        }

        _crouched = crouched;

        foreach (var player in _snes)
        {
            player?.Tick();
        }
    }

    private void Choose()
    {
        var music = Available(_settings["audio/music_style"]);
        var effects = Available(_settings["audio/sfx_style"]);

        if (music != _musicStyle)
        {
            _musicStyle = music;
            _snes[0] = null;
            _gba[0] = null;
            Prepare(0, music);
            Resume();
        }
        else if (music == Styles.AllStars && _snes[0] == null)
        {
            Prepare(0, music);
            Resume();
        }

        if (effects != _effectStyle || (effects == Styles.AllStars && _snes[1] == null))
        {
            _effectStyle = effects;
            _snes[1] = null;
            _gba[1] = null;
            Prepare(1, effects);
        }

        var voices = _settings["audio/voices"] != 0 && _styles.Rom(Styles.Advance) != null;

        if (voices != (_voices != null))
        {
            _voices = voices ? NewGba() : null;
        }
    }

    private int Available(int style) => _styles.Rom(style) != null ? style : Styles.Classic;

    private void Prepare(int part, int style)
    {
        if (style == Styles.AllStars)
        {
            _snes[part] = new SnesPlayer(_styles.Rom(style));
        }
        else if (style == Styles.Advance)
        {
            _gba[part] = NewGba();
        }
    }

    private GbaSound NewGba() => new(_styles.Rom(Styles.Advance), AdvanceSongs, AdvanceSongCount);

    // --- Mixing --------------------------------------------------------------

    /// <summary>Adds the music and the sounds to what the NES played.</summary>
    public void Mix(float[] samples, float music, float effects, float rate = 1)
    {
        if (_side.Length != samples.Length)
        {
            _side = new float[samples.Length];
        }

        Array.Clear(_side);

        // The music waits while the game is paused.
        if (!_paused)
        {
            if (rate != 1 && (_snes[0] != null || _gba[0] != null))
            {
                AddAtRate(samples, music, rate);
            }
            else
            {
                Add(_snes[0], samples, music);
                Add(_gba[0], samples, music);
            }
        }

        Add(_snes[1], samples, effects);
        Add(_gba[1], samples, effects);
        Add(_voices, samples, effects);
        AddSkid(samples, effects);
    }

    private double _between;
    private (float Left, float Right) _from, _to;

    // Like a tape that runs faster or slower
    private void AddAtRate(float[] samples, float volume, float rate)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            for (_between += rate; _between >= 1; _between--)
            {
                _from = _to;
                var (left, right) = _snes[0]?.Sample() ?? (0, 0);
                var (gbaLeft, gbaRight) = _gba[0]?.Sample() ?? (0, 0);
                _to = (left + (gbaLeft * AdvanceLevel), right + (gbaRight * AdvanceLevel));
            }

            var share = (float)_between;
            var (l, r) = (_from.Left + ((_to.Left - _from.Left) * share), _from.Right + ((_to.Right - _from.Right) * share));
            samples[i] += (l + r) * 0.5f * volume;
            _side[i] += (l - r) * 0.5f * volume;
        }
    }

    private const float AdvanceLevel = 0.95f; // as loud as the console itself

    private readonly float[] _low = new float[4];

    /// <summary>As through a wall, for the last mix.</summary>
    public void Muffle(float[] samples)
    {
        const float share = 0.09f; // about 650 Hz

        for (var i = 0; i < samples.Length; i++)
        {
            _low[0] += (samples[i] - _low[0]) * share;
            _low[1] += (_low[0] - _low[1]) * share;
            _low[2] += (_side[i] - _low[2]) * share;
            _low[3] += (_low[2] - _low[3]) * share;
            samples[i] = _low[1];
            _side[i] = _low[3];
        }
    }

    private void Add(SnesPlayer player, float[] samples, float volume)
    {
        for (var i = 0; player != null && i < samples.Length; i++)
        {
            var (left, right) = player.Sample();
            samples[i] += (left + right) * 0.5f * volume;
            _side[i] += (left - right) * 0.5f * volume;
        }
    }

    private void Add(GbaSound player, float[] samples, float volume)
    {
        for (var i = 0; player != null && i < samples.Length; i++)
        {
            var (left, right) = player.Sample();
            samples[i] += (left + right) * 0.5f * AdvanceLevel * volume;
            _side[i] += (left - right) * 0.5f * AdvanceLevel * volume;
        }
    }
}
