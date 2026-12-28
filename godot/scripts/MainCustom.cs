using Godot;
using System;

namespace Smb2Godot;

/// <summary>Levels made by players in the running game: the editor over it, trying them, and playing them with others.</summary>
public partial class Main
{
    private LevelEditor _editor;

    public LevelEditor Editor => _editor;
    public bool CanMakeLevels => CanPlayTogether && CustomLoader.Works(_extras.Code);

    /// <summary>The level is only being tried, and the editor waits for it.</summary>
    public bool TriesLevel => _run.Plan is { Kind: RunKind.Custom, Trying: true };

    private bool Editing => _editor?.Shown == true;

    private void SetUpEditor(NesFont font)
    {
        _editor = new LevelEditor();
        AddChild(_editor);
        MoveChild(_editor, _menu.GetIndex()); // under the menu
        _editor.Initialize(this, font, new LevelStudio(_originalRom, NesPalette, _styles));
        _menu.PlayMade += PlayLevel;
        _online.LevelShared += _menu.OnLevelShared;
    }

    public void EditLevel(CustomLevel level, string file)
    {
        _menu.Close();
        _editor.Edit(level, file);
        BlockHeldButtons();
    }

    public void LeaveEditor()
    {
        _editor.Leave();
        _menu.OpenTitle(TitleImage(), MenuOverlay.Page.Custom);
        BlockHeldButtons();
    }

    private RunPlan PlanFor(CustomLevel level, bool trying) => new(RunKind.Custom, Levels.At(level.World, 0),
        Character: trying ? _settings["custom/character"] : null, Custom: level.Copy(), Trying: trying);

    /// <summary>Plays the level as it is in the editor now. Ending it in any way leads back there.</summary>
    public void TryLevel()
    {
        _editor.Leave();
        StartRun(PlanFor(_editor.Made, true));
    }

    private void PlayLevel(CustomLevel level, string[] devices)
    {
        if (_online.Hosting && _online.InRoom)
        {
            StartRun(PlanFor(level, false), null);
            _online.ShareLevel(level);
            return;
        }

        StartRun(PlanFor(level, false), devices);
    }

    /// <summary>From trying a level back to the editor, which still is as it was.</summary>
    public void BackToEditor()
    {
        PowerOn();
        Boot(31);
        _editor.Come();
        BlockHeldButtons();
    }

    private void EndMadeLevel()
    {
        if (TriesLevel)
        {
            BackToEditor();
            return;
        }

        _menu.OpenMadeResult(_run.Frames);
        BlockHeldButtons();
    }
}
