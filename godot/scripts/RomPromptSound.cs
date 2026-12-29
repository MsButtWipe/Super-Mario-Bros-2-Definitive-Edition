using Godot;
using Nescafe;
using System;

namespace Smb2Godot;

/// <summary>
/// The music and sounds of the screen that asks for the ROM: those of choosing
/// a character in All-Stars, which don't need one.
/// </summary>
public sealed partial class RomPromptSound : Node
{
    private const int Frame = Apu.SampleRate / 60, MusicPort = 2;
    private const byte Song = 0x04;
    private const double Waiting = 0.12; // seconds of sound that are ready

    private readonly SnesPlayer _music, _effects;
    private readonly GameSettings _settings;
    private AudioStreamPlayer _player;
    private AudioStreamGeneratorPlayback _playback;
    private int _capacity, _effectLeft;
    private bool _ended;

    /// <summary>For testing: told about every sample.</summary>
    public Action<float[]> Heard { get; init; }

    public RomPromptSound(byte[] rom, GameSettings settings)
    {
        _settings = settings;
        (_music, _effects) = (new SnesPlayer(rom), new SnesPlayer(rom));
        _music.Play(MusicPort, Song);
    }

    public void Move() => Play(3, 0x01);
    public void Refuse() => Play(0, 0x2C);

    /// <summary>The music stops for the sound of a character who was chosen.</summary>
    public void Accept()
    {
        _ended = true;
        Play(0, 0x3C);
    }

    private void Play(int port, byte sound)
    {
        _effects.Play(port, sound);
        _effectLeft = 60 * 3;
    }

    public override void _Ready()
    {
        if (DisplayServer.GetName() == "headless")
        {
            return;
        }

        _player = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = Apu.SampleRate, BufferLength = 0.25f } };
        AddChild(_player);
        _player.Play();
        _playback = _player.GetStreamPlayback() as AudioStreamGeneratorPlayback;
        _capacity = _playback?.GetFramesAvailable() ?? 0;
    }

    public override void _Process(double delta)
    {
        // A few frames at most, so that a slow device gets quieter sooner than slower.
        for (var i = 0; _playback != null && i < 6 && _capacity - _playback.GetFramesAvailable() < Apu.SampleRate * Waiting; i++)
        {
            Fill();
        }
    }

    private void Fill()
    {
        var music = _ended || _settings["audio/menu_bgm"] == 0 ? 0 : _settings["audio/music"] / 10f;
        var effects = _settings["audio/sfx"] / 10f * 0.6f; // together they would be too loud
        var heard = Heard == null ? null : new float[Frame];
        var both = new Vector2[Frame];
        var effect = _effectLeft > 0;
        _effectLeft -= effect ? 1 : 0;

        if (music > 0)
        {
            _music.Tick();
        }

        if (effect)
        {
            _effects.Tick();
        }

        for (var i = 0; i < Frame; i++)
        {
            if (music > 0)
            {
                var (left, right) = _music.Sample();
                both[i] += new Vector2(left, right) * music;
            }

            if (effect)
            {
                var (left, right) = _effects.Sample();
                both[i] += new Vector2(left, right) * effects;
            }

            if (heard != null)
            {
                heard[i] = (both[i].X + both[i].Y) / 2;
            }
        }

        _playback.PushBuffer(both);
        Heard?.Invoke(heard);
    }
}
