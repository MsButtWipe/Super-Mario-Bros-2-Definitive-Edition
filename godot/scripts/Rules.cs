using System;

namespace Smb2Godot;

/// <summary>
/// Rules from Super Mario Bros. Definitive Edition that this game never had: a
/// time limit, more checkpoints, a life for a perfect finish, and changing the
/// character in the middle of a level.
/// </summary>
public sealed class Rules
{
    public const int LevelTime = 600;
    private const int HurryTime = 100;
    private const int UnitFrames = 24, SlowUnitFrames = 60;

    private const ushort YVelocity = 0x46, State = 0x50, InAir = 0x99, Direction = 0x9D;
    private const ushort XHi = 0x14, YHi = 0x1E, XLo = 0x28, YLo = 0x32;
    private const ushort Health = 0x04C2, MostHearts = 0x04C3, SkyFlash = 0x04C6;
    private const ushort LevelInit = 0x04E7, AreaInit = 0x04E8, PageInit = 0x04E9, TransitionInit = 0x04EA, GameMode = 0x04EC;
    private const ushort Page = 0x0533, LastPage = 0x053F, AreaTransition = 0x0627, SoundEffect1 = 0x0602, MusicQueue = 0x0603;
    private const ushort SceneTimer = 0x83;
    private const byte EndingMusic = 4, SceneTime = 0x60;
    private const ushort LevelMap = 0x6000;
    private const byte Sky = 0x40, TickSound = 0x40;
    private const int Climbing = 1;

    // Shorter areas are over before a checkpoint would help.
    private const int LongArea = 5, LeastPages = 3;

    private readonly Extras _game;
    private readonly Party _party;
    private int _frames;
    private bool _perfect;
    private (int Level, int Area, int Page, byte X, byte Y)? _checkpoint;

    /// <summary>The character to play as from now on.</summary>
    public int? NextCharacter { get; set; }

    /// <summary>What is left of the time, or null without a limit.</summary>
    public int? TimeLeft => _game.Choice("difficulty/time_limit") switch
    {
        1 => Math.Max(0, LevelTime - (_frames / UnitFrames)),
        2 => Math.Max(0, LevelTime - (_frames / SlowUnitFrames)),
        _ => null,
    };

    public bool Hurry => TimeLeft <= HurryTime;

    public Rules(Extras game, Party party)
    {
        _game = game;
        _party = party;

        if (!game.Code.Complete)
        {
            return;
        }

        var ram = game.Ram;
        var cpu = game.Cpu;

        game.Hook("LevelCard", () => _frames = 0);
        game.Hook("AfterWart", () =>
        {
            // Runs against the clock keep it, so that times stay comparable. The credits always stay.
            if (game.On("gameplay/skip_cutscenes") && game.Kind == RunKind.Story)
            {
                // Its time is up at once, and the game closes the curtain as always.
                if (game.Ram.Read(SceneTimer) == SceneTime)
                {
                    game.Ram.Write(MusicQueue, EndingMusic);
                }

                game.Ram.Write(SceneTimer, 0);
            }
        });

        game.Hook("PlayerStateRoutine", () =>
        {
            if (TimeLeft == 0 && ram.Read(State) <= Climbing)
            {
                _frames = 0;
                game.Score.Say("TIME UP!", game.ScreenCenter, 100);
                cpu.Call(game.Code.Address("KillPlayer"));
            }
        });

        game.Hook("FrameCommon", () =>
        {
            if (NextCharacter is { } character && ram.Read(State) <= Climbing)
            {
                NextCharacter = null;
                party.Become(character);
                ram.Write(SkyFlash, 1); // shows the new colors
            }
        });

        game.Hook("EndOfLevel", () =>
        {
            game.Reach("level");

            if (!_perfect || party.Active)
            {
                return;
            }

            game.Reach("perfect");

            if (game.On("difficulty/exit_lives"))
            {
                game.OneUp();
            }
        });

        game.Hook("WarpZone", () => game.Reach("warp"));

        // Continuing from the first level is a new game.
        game.Hook("GameOver", () =>
        {
            if (game.Choice("difficulty/continue_at") == 2)
            {
                game.Score.Total = 0;
            }
        });

        if (game.Code.Has("PlacedAtStart"))
        {
            game.Hook("PlacedAtStart", () =>
            {
                if (_checkpoint is var (level, area, page, x, y) && (level, area, page) == (game.Level, game.Area, ram.Read(Page)))
                {
                    // The ground is whole again, so whoever dug there has to stand on top.
                    while (y >= 16 && (TileAt(page, x, y) != Sky || TileAt(page, x, y + 16) != Sky))
                    {
                        y -= 16;
                    }

                    ram.Write(Direction, 1);
                    ram.Write(InAir, 1);
                    ram.Write(XLo, x);
                    ram.Write(YLo, y);
                    cpu.Return();
                }
            });
        }
    }

    private byte TileAt(int page, int x, int y) => _game.Ram.Read((ushort)(LevelMap + (page * 0xF0) + (Math.Min(y >> 4, 14) << 4) + (((x + 8) & 0xFF) >> 4)));

    /// <summary>After every frame of a level.</summary>
    public void Tick(bool shown)
    {
        var ram = _game.Ram;

        if (!shown || ram.Read(GameMode) != 0 || ram.Read(State) > Climbing)
        {
            return;
        }

        var health = ram.Read(Health);
        _perfect = health >> 4 >= ram.Read(MostHearts) + 1;

        if (TimeLeft is { } before)
        {
            _frames += _game.Modifiers.Clock;

            if (TimeLeft < before && before <= HurryTime && before % 10 == 0)
            {
                ram.Write(SoundEffect1, TickSound);
            }
        }

        if (_game.On("difficulty/extra_checkpoints") && !_party.Active)
        {
            FindCheckpoint();
        }
    }

    /// <summary>Half of a long area is a checkpoint, as soon as the player stands on solid ground there.</summary>
    private void FindCheckpoint()
    {
        var ram = _game.Ram;
        var pages = ram.Read(LastPage) + 1;

        if (pages < LongArea || _game.InSubspace || _game.InJar || ram.Read(State) != 0 || ram.Read(InAir) != 0 || ram.Read(AreaTransition) != 0
            || !_game.Code.Has("PlacedAtStart") || (ram.Read(LevelInit), ram.Read(AreaInit)) != (_game.Level, _game.Area))
        {
            return;
        }

        var x = ram.Read(XLo);
        var y = (ram.Read(YHi) << 8) | ram.Read(YLo);
        var page = _game.Horizontal ? ram.Read(XHi) : y / 240;
        var row = _game.Horizontal ? y : y % 240;

        // All of the player has to be on one page, on whole tiles.
        if (page >= pages || Math.Abs(page - ram.Read(PageInit)) < Math.Max(LeastPages, pages / 2) || row % 16 != 0 || row > 192 || x > 0xF0
            || TileAt(page, x, row) != Sky || TileAt(page, x, row + 16) != Sky || TileAt(page, x, row + 32) == Sky)
        {
            return;
        }

        _checkpoint = (_game.Level, _game.Area, page, (byte)x, (byte)row);
        ram.Write(PageInit, (byte)page);
        ram.Write(TransitionInit, 0);
        var (screenX, screenY) = _game.TilePlace(page, row / 16, x / 16);
        _game.Score.Say("CHECKPOINT", screenX, screenY);
        ram.Write(0x0604, 0x04);
    }
}
