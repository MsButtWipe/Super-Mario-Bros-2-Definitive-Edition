using System;

namespace Smb2Godot;

/// <summary>
/// The game has one song for everything outside and one for everything inside.
/// This plays them higher and faster or lower and slower in some places, and
/// faster when the time runs out.
/// </summary>
public sealed class ExtraMusic
{
    private const ushort CurrentWorld = 0x0635, IsHorizontal = 0xEC, InSubspaceOrJar = 0x0628;
    private const ushort Queue1 = 0x0600, Queue2 = 0x0603, MusicPlaying = 0x0609, JinglePlaying = 0x0606;
    private const byte Outside = 0x01, Inside = 0x04;

    // Steps of the scale: two up, one up, two down, three up
    private const float Higher = 1.1225f, Lighter = 1.0595f, Lower = 0.8909f, Hurried = 1.1892f;

    private readonly Extras _game;
    private readonly GameSettings _settings;
    private float _due;
    private bool _again;

    public ExtraMusic(Extras game, GameSettings settings)
    {
        _game = game;
        _settings = settings;

        if (game.Code.Has("MusicFrame"))
        {
            game.Hook("MusicFrame", KeepTime);
        }
    }

    /// <summary>How fast and high the music is now, 1 for as in the game.</summary>
    public float Rate { get; private set; } = 1;

    private float Find()
    {
        var ram = _game.Ram;

        if (ram.Read(JinglePlaying) != 0)
        {
            return 1;
        }

        var song = ram.Read(MusicPlaying);
        var rate = _game.Rules.TimeLeft != null && _game.Rules.Hurry ? Hurried : 1;

        if (_settings["audio/extra_bgm"] == 0)
        {
            return song is Outside or Inside ? rate : 1;
        }

        var world = ram.Read(CurrentWorld);
        var jar = ram.Read(InSubspaceOrJar) == 1;

        return song switch
        {
            Outside when ram.Read(IsHorizontal) == 0 && !jar => rate * Higher, // climbing
            Outside when world is 1 or 5 => rate * Lower, // deserts
            Outside when world == 3 => rate * Lighter, // ice
            Outside => rate,
            Inside when jar => rate * Higher,
            Inside when world >= 4 => rate * Lower,
            Inside => rate,
            _ => 1,
        };
    }

    // The song is a list of notes and frames to wait: read more or less often, it is faster or slower.
    private void KeepTime()
    {
        if (_again)
        {
            return;
        }

        Rate = Find();

        if (Rate == 1 || _game.Ram.Read(Queue1) != 0 || _game.Ram.Read(Queue2) != 0)
        {
            _due = 0;
            return;
        }

        _due += Rate - 1;

        if (_due >= 1)
        {
            _due--;
            _again = true;
            _game.Cpu.Call(_game.Code.Address("MusicFrame"));
            _again = false;
        }
        else if (_due <= -1)
        {
            _due++;
            _game.Cpu.Return();
        }
    }
}
