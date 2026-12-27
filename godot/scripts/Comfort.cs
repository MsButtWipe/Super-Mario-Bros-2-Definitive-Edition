using Nescafe;
using System;

namespace Smb2Godot;

/// <summary>
/// The options that change small things in the game itself: less waiting and
/// flickering, and how hard it is.
/// </summary>
public sealed class Comfort
{
    private const ushort Timer2 = 0x02, Timer10 = 0x10;
    private const ushort NotWaiting = 0xEB;
    private const ushort Held = 0xF7;
    private const ushort FlickerSlot = 0x0400;
    private const ushort PlayerHealth = 0x04C2;
    private const ushort SkyFlashTimer = 0x04C6;
    private const ushort ExtraLives = 0x04ED;
    private const ushort CurrentLevel = 0x0531, CurrentWorld = 0x0635;
    private const ushort Continues = 0x05C5;
    private const ushort Coins = 0x062B;

    private const int ShortCard = 24;   // frames instead of 80
    private const int ShortChoice = 14; // frames instead of 64, twice

    public static readonly int[] StartingLives = { 3, 5, 10, 30, 99 };

    private readonly GameSettings _settings;

    /// <summary>In Marathon and the Yoshi Egg hunt everybody plays by the same rules.</summary>
    public bool Fair { get; set; }

    public Comfort(Nescafe.Console console, Smb2Code code, Party party, GameSettings settings)
    {
        _settings = settings;

        if (!code.Complete)
        {
            return;
        }

        var ram = console.CpuMemory;
        var cpu = console.Cpu;

        // The game clears this while it waits for the next frame.
        console.NeedsTime = () => ram.Read(NotWaiting) != 0 && !On("gameplay/slowdown");

        void Hook(string name, Action action) => cpu.SetHook(code.Offset(name), action);

        void Shorten(ushort timer, int frames)
        {
            if (On("gameplay/short_cards") && ram.Read(timer) is var left && left > frames && left < 0x80)
            {
                ram.Write(timer, (byte)frames);
            }
        }

        Hook("CardWait", () => Shorten(Timer2, ShortCard));
        Hook("ChosenWait1", () => Shorten(Timer10, ShortChoice));
        Hook("ChosenWait2", () => Shorten(Timer10, ShortChoice));

        // Objects take turns in being in front, so where they touch they
        // flicker as well. Counting down from 1 gives everybody a fixed place.
        Hook("FlickerSlot", () =>
        {
            if (!On("visuals/sprite_flicker"))
            {
                ram.Write(FlickerSlot, 1);
            }
        });

        Hook("SkyFlash", () =>
        {
            if (!On("visuals/flashes") && ram.Read(SkyFlashTimer) > 1)
            {
                ram.Write(SkyFlashTimer, 1); // the last step puts the sky's own color back
            }
        });

        Hook("QuakeOffset", () =>
        {
            if (!On("visuals/screen_shake"))
            {
                cpu.A = 0;
            }
        });

        // Only where the game looks up the top speed, so that the button can
        // still be pressed to pick up and throw.
        Hook("RunLimit", () =>
        {
            _held = ram.Read(Held);

            if (On("gameplay/auto_run") || party.TouchRuns)
            {
                ram.Write(Held, (byte)(_held | 0x40));
            }
        });

        Hook("RunLimited", () => ram.Write(Held, _held));

        Hook("BonusChance", () =>
        {
            if (On("gameplay/skip_bonus") || Fair)
            {
                ram.Write(Coins, 0);
                cpu.Jump(code.Address("NextLevel"));
            }
        });

        Hook("Hurt", () =>
        {
            switch (Fair ? 0 : _settings["difficulty/damage"])
            {
                case 1: cpu.Return(); break;
                case 2: ram.Write(PlayerHealth, 0); break;
            }
        });

        Hook("FirstLives", () =>
        {
            if (!Fair && !party.Active)
            {
                cpu.A = (byte)StartingLives[_settings["difficulty/start_lives"]];
            }
        });

        Hook("GameOver", () =>
        {
            if (Fair)
            {
                return;
            }

            if (On("difficulty/inf_continues"))
            {
                ram.Write(Continues, 2);
            }

            _overAt = (ram.Read(CurrentWorld), ram.Read(CurrentLevel));
        });

        // Continuing starts the world over, or only the level.
        Hook("WorldStart", () =>
        {
            // Two continues are left only after RETRY, which starts from the beginning.
            if (_overAt != null && !Fair && ram.Read(Continues) != 2 && _settings["difficulty/continue_at"] == 2)
            {
                ram.Write(CurrentWorld, 0);
                ram.Write(0x062D, 0);
                ram.Write(0x062E, 0);
                ram.Write(0x062F, 0);
                ram.Write(0x0630, 0);
            }
            else if (_overAt is var (world, level) && world == ram.Read(CurrentWorld) && ram.Read(Continues) != 2 && !Fair && _settings["difficulty/continue_at"] == 1)
            {
                ram.Write(CurrentLevel, level);
                ram.Write(0x04E7, level);
                cpu.Jump(code.Address("ChooseForLevel"));
            }

            _overAt = null;
        });
    }

    private byte _held;
    private (byte World, byte Level)? _overAt;

    private bool On(string key) => _settings[key] == 1;
}
