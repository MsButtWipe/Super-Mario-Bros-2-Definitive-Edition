using Godot;
using System;
using System.Runtime.CompilerServices;

namespace Smb2Godot;

/// <summary>
/// The other versions of the game that levels can look, sound and feel like.
/// Their art, sounds and levels are in a file for each in the styles folder.
/// </summary>
public sealed class Styles
{
    public const int Classic = 0;
    public const int AllStars = 1;
    public const int Advance = 2;

    public static readonly string[] Names = { "CLASSIC", "ALL-STARS", "ADVANCE" };

    private static readonly string[] PackFiles = { null, "res://styles/allstars.bin", "res://styles/advance.bin" };

    private readonly StylePack[] _packs = new StylePack[3];
    private readonly bool[] _tried = new bool[3];
    private readonly ConditionalWeakTable<Nescafe.Console, StyleRenderer[]> _renderers = new();

    /// <summary>Called for every new renderer, so that other features can add their own art.</summary>
    public event Action<StyleRenderer> Created;

    /// <summary>The parts of the ROM of a style that are used, at their places there, or null.</summary>
    public byte[] Rom(int style)
    {
        Load(style);
        return _packs[style]?.Rom;
    }

    /// <summary>The pictures of a style, or null.</summary>
    public StylePack Pack(int style)
    {
        Load(style);
        return _packs[style];
    }

    /// <summary>What draws levels in this style, or null for the NES art.</summary>
    public StyleRenderer Renderer(Nescafe.Console console, int style)
    {
        if (style == Classic || console == null)
        {
            return null;
        }

        Load(style);

        if (_packs[style] == null)
        {
            return null;
        }

        var renderers = _renderers.GetValue(console, _ => new StyleRenderer[3]);

        if (renderers[style] == null)
        {
            renderers[style] = new StyleRenderer(console, _packs[style]);
            Created?.Invoke(renderers[style]);
        }

        return renderers[style];
    }

    private Scenery _scenery;
    private bool _triedScenery;

    /// <summary>The scenery of All-Stars in the colors of the NES game, or null if it is missing.</summary>
    public Scenery ClassicScenery
    {
        get
        {
            if (!_triedScenery)
            {
                _triedScenery = true;
                Load(AllStars);

                if (_packs[AllStars] != null && Godot.FileAccess.FileExists(SceneryFile))
                {
                    _scenery = new Scenery(_packs[AllStars], Godot.FileAccess.GetFileAsBytes(SceneryFile));
                }
                else
                {
                    GD.PushWarning("Missing: " + SceneryFile);
                }
            }

            return _scenery;
        }
    }

    private const string SceneryFile = "res://styles/classic.bin";

    private void Load(int style)
    {
        if (style == Classic || _tried[style])
        {
            return;
        }

        _tried[style] = true;

        if (Godot.FileAccess.FileExists(PackFiles[style]))
        {
            _packs[style] = StylePack.Open(Godot.FileAccess.GetFileAsBytes(PackFiles[style]));
        }

        if (_packs[style] == null)
        {
            GD.PushWarning("Missing or damaged: " + PackFiles[style]);
        }
    }
}
