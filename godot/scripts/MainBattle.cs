using Godot;
using System;

namespace Smb2Godot;

/// <summary>The 35 player battle in the running game: starting its levels, its buttons and its picture.</summary>
public partial class Main
{
    private const int TallTop = 135; // room for everyone above the level, when the window is taller than wide

    private Battle _battle;
    private BattleField _field;
    private bool _stickUsed;

    public Battle Battle => _battle;
    public bool CanBattle => CanPlayTogether && _extras.Code.Has("InitEnemy", "MushroomTaken");

    private bool InBattle => _battle.Playing && _run.Plan?.Kind == RunKind.Battle;

    /// <summary>Whether everyone is shown around the level, which then is as wide as on the NES.</summary>
    public bool ShowsEveryone => InBattle && _settings["battle/previews"] == 2;

    /// <summary>The small pictures are made or loaded in the background.</summary>
    public void PrepareBattle() => BattleMaps.Prepare(_originalRom, NesPalette);

    private void SetUpBattle()
    {
        _battle = new Battle(_settings, _online, _progress) { InLobby = () => _menu.WaitsForBattle };
        _battle.Enter += EnterBattle;
        _battle.Changed += _menu.OnBattleChanged;
        _battle.ItemUsed += item => _field.Use(item);
        _battle.Won += StartCheering;
        _battle.KnockedOut += () => _console.CpuMemory.Write(0x0602, 0x10); // as for an extra life
        _battle.Aimed += _menu.Blip;
    }

    private const double CheerTime = 3.2; // the fanfare after a boss
    private double _cheering;

    private void StartCheering()
    {
        _cheering = CheerTime;
        _console.CpuMemory.Write(0x0603, 0x02);
    }

    /// <summary>The winner hears a fanfare, and nothing can happen to them, before the result covers the level.</summary>
    private void Cheer(double delta)
    {
        if (_cheering <= 0 || _menu.IsOpen)
        {
            return;
        }

        if (!InBattle || _run.Finished)
        {
            _cheering = 0;
            return;
        }

        _console.CpuMemory.Write(0x04E0, 0x30); // like with a star
        _cheering -= delta;

        if (_cheering <= 0)
        {
            _run.Finish();
            ShowResults();
        }
    }

    private void EnterBattle()
    {
        PrepareBattle();
        StartRun(new RunPlan(RunKind.Battle, _battle.Level, Character: _settings["battle/character"]), null);
    }

    /// <summary>The next level, or how it ended for this player.</summary>
    private void EndBattleLevel()
    {
        if (_battle.Alive)
        {
            _battle.LevelFinished();
            EnterBattle();
            return;
        }

        _battle.Remember();
        _menu.OpenBattleResult();
        BlockHeldButtons();
    }

    private void TickBattle(double delta)
    {
        _online.RoomFor = _battle.Active || _menu.OnBattlePage ? Battle.Places : Online.MaxPlayers;
        _online.Quiet = _battle.Playing;
        _battle.Tick(delta, InBattle && !_run.Finished && ShowsLevel && _field.Runs, _menu.IsOpen);
        _settings.Everyone = ShowsEveryone;
        Cheer(delta);
    }

    /// <summary>A click or a tap on the display. Returns whether something was there.</summary>
    private bool UseBattleAt(Vector2 point)
    {
        if (!InBattle || !_battle.Alive || _menu.IsOpen || !ShowsLevel)
        {
            return false;
        }

        var (part, who) = _menu.BattlePartAt(point);

        switch (part)
        {
            case MenuOverlay.BattlePart.Item: BuyItem(); break;
            case MenuOverlay.BattlePart.Aim: _battle.NextAim(); break;
            case MenuOverlay.BattlePart.Someone: _battle.Choose(who); break;
        }

        return part != MenuOverlay.BattlePart.None;
    }

    /// <summary>The buttons for the item and for whom to attack. Returns whether it was one of them.</summary>
    private bool UseBattle(InputEvent @event)
    {
        if (!InBattle || !_battle.Alive || _menu.IsOpen || !ShowsLevel)
        {
            return false;
        }

        switch (@event)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click:
                return UseBattleAt(((InputEventMouse)MakeInputLocal(click)).Position);

            case InputEventJoypadMotion { Axis: JoyAxis.RightX or JoyAxis.RightY } motion:
                var stick = new Vector2(Input.GetJoyAxis(motion.Device, JoyAxis.RightX), Input.GetJoyAxis(motion.Device, JoyAxis.RightY));

                if (stick.Length() < 0.4f)
                {
                    _stickUsed = false;
                }
                else if (stick.Length() > 0.7f && !_stickUsed)
                {
                    // Up, right, down and left, in the order of the aims
                    _stickUsed = true;
                    _battle.SetAim((Battle.Aiming)(Math.Abs(stick.X) > Math.Abs(stick.Y) ? stick.X > 0 ? 1 : 3 : stick.Y < 0 ? 0 : 2));
                }

                return true;
        }

        // What somebody uses to play stays that.
        if (@event.IsEcho() || Array.Exists(GameSettings.Actions, a => _settings.Matches(a.Action, @event)))
        {
            return false;
        }

        switch (@event)
        {
            case InputEventKey { Pressed: true } key:
                switch (key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode)
                {
                    case Key.Tab: BuyItem(); return true;
                    case Key.Q: _battle.StepSomeone(-1); return true;
                    case Key.E: _battle.StepSomeone(1); return true;
                    case >= Key.Key1 and <= Key.Key4 and var number: _battle.SetAim((Battle.Aiming)(number - Key.Key1)); return true;
                }

                break;

            case InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Back }:
                BuyItem();
                return true;

            case InputEventJoypadMotion { Axis: JoyAxis.TriggerLeft or JoyAxis.TriggerRight } trigger:
                var pulled = trigger.AxisValue > 0.5f;
                var side = trigger.Axis == JoyAxis.TriggerLeft ? 0 : 1;

                if (pulled && !_triggers[side])
                {
                    _battle.StepSomeone(side == 0 ? -1 : 1);
                }

                _triggers[side] = pulled;
                return true;
        }

        return false;
    }

    private readonly bool[] _triggers = new bool[2];

    private void BuyItem()
    {
        if (_battle.BuyItem())
        {
            _console.CpuMemory.Write(0x0602, 0x04); // as when a cherry is taken
        }
    }
}
