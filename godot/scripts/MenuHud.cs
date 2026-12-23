using Godot;
using System;

namespace Smb2Godot;

/// <summary>What the settings and Marathon show over a level.</summary>
public partial class MenuOverlay
{
    private void DrawChatButton()
    {
        if (_main.ShowsChatButton)
        {
            var at = _main.ChatButton - Position;
            DrawRect(new Rect2(at, Main.ChatButtonSize), TextColor);
            DrawRect(new Rect2(at, Main.ChatButtonSize).Grow(-1), new Color(0.06f, 0.04f, 0.12f));
            DrawRect(new Rect2(at + new Vector2(3, 3), new Vector2(10, 6)), TextColor);
            DrawColoredPolygon(new[] { at + new Vector2(5, 9), at + new Vector2(9, 9), at + new Vector2(5, 12) }, TextColor);
        }
    }

    private void DrawHud(Rect2 view)
    {
        if (IsOpen && !Chatting)
        {
            return;
        }

        if (_main.ShowsPauseButton)
        {
            var corner = _main.PauseButton - Position;
            DrawRect(new Rect2(corner, Main.PauseButtonSize), new Color(0, 0, 0, 0.5f));
            DrawRect(new Rect2(corner + new Vector2(4, 4), new Vector2(3, 8)), TextColor);
            DrawRect(new Rect2(corner + new Vector2(9, 4), new Vector2(3, 8)), TextColor);
        }

        if (!_main.ShowsLevel)
        {
            return;
        }

        var run = _main.Run;
        var y = view.Position.Y + 8 + (_settings["video/show_fps"] == 1 ? 11 : 0) + (_main.ShowsPauseButton ? 18 : _main.TouchControls.CoveredTop(false));

        void Right(string text, Color color)
        {
            DrawText(text, new Vector2(view.End.X - 8 - _font.TextWidth(text), y), color);
            y += 11;
        }

        if (run.Plan?.Kind is RunKind.FullMarathon or RunKind.LevelMarathon)
        {
            Right(Levels.Time(run.Frames), TextColor);
            var best = Saves.BestTime(run.Plan.OneLevel ? run.Plan.Level : null, run.Plan.Warp);

            if (best > 0 && run.Frames != best)
            {
                Right((run.Frames < best ? "-" : "+") + Levels.Time(Math.Abs(run.Frames - best)), run.Frames < best ? new Color("7be87b") : new Color("ff8170"));
            }
        }
        else if (_settings["visuals/level_timer"] == 1)
        {
            Right(Levels.Time(_main.LevelFrames), TextColor);
        }

        var ram = _main.Console.CpuMemory;

        if (_settings["visuals/visible_timers"] == 1)
        {
            // How many frames each of the game's timers takes to count down by one
            foreach (var (name, address, frames) in new[] { ("STAR", 0x04E0, 8), ("STOPWATCH", 0x04FF, 2), ("SUBSPACE", 0x04B7, 4) })
            {
                var left = ram.Read((ushort)address);

                if (left > 0)
                {
                    Right($"{name} {Math.Ceiling(left * frames / Levels.NesRate)}", SelectedColor);
                }
            }
        }

        if (_main.Extras.Rules.TimeLeft is { } time)
        {
            Right($"TIME {time:000}", _main.Extras.Rules.Hurry ? WarningColor : TextColor);
        }

        DrawCounters(_main.Extras, view, y);

        if (_settings["visuals/extra_hud"] == 1)
        {
            var left = view.Position + new Vector2(8, 8 + _main.TouchControls.CoveredTop(true));
            DrawText($"LIVES {Math.Max(0, ram.Read(0x04ED) - 1)}", left, TextColor);
            DrawText($"COINS {ram.Read(0x062B)}", left + new Vector2(0, 10), TextColor);
            DrawText($"CHERRIES {ram.Read(0x062A)}", left + new Vector2(0, 20), TextColor);
        }

        if (_settings["visuals/show_buttons"] == 1)
        {
            var pad = _main.Console.Controller;
            var at = new Vector2(view.End.X - 72, view.End.Y - 18);
            DrawRect(new Rect2(at - new Vector2(4, 4), new Vector2(68, 16)), new Color(0, 0, 0, 0.5f));

            void Button(string text, int x, Nescafe.Controller.Button button)
            {
                _font.Draw(this, text, at + new Vector2(x, 0), pad.IsPressed(button) ? SelectedColor : new Color(1, 1, 1, 0.3f));
            }

            void Arrow(int x, bool up, Nescafe.Controller.Button button)
            {
                var tip = up ? -3 : 3;
                var center = at + new Vector2(x + 4, 4);
                DrawColoredPolygon(new[] { center + new Vector2(-4, -tip), center + new Vector2(4, -tip), center + new Vector2(0, tip) },
                    pad.IsPressed(button) ? SelectedColor : new Color(1, 1, 1, 0.3f));
            }

            Button("<", 0, Nescafe.Controller.Button.Left);
            Arrow(9, true, Nescafe.Controller.Button.Up);
            Arrow(19, false, Nescafe.Controller.Button.Down);
            Button(">", 28, Nescafe.Controller.Button.Right);
            Button("B", 42, Nescafe.Controller.Button.B);
            Button("A", 52, Nescafe.Controller.Button.A);
        }
    }
}
