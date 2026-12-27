using System;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// Changes to the rules for whoever has seen every level of the story, chosen
/// in the pause menu as in Super Mario Bros. Definitive Edition. They only
/// work in the story: challenges and marathons are about being fair.
/// </summary>
public sealed class Modifiers
{
    /// <summary>One change: its choices, of which the first is the normal game.</summary>
    public sealed record Modifier(string Key, string Label, string Help, params string[] Choices);

    private static readonly string[] OnOff = { "OFF", "ON" };

    public static readonly (string Name, Modifier[] Modifiers)[] Groups =
    {
        ("POWERS AND LIVES", new Modifier[]
        {
            new("lives", "INFINITE LIVES", "YOU NEVER RUN OUT OF LIVES", OnOff),
            new("invincible", "INVINCIBLE", "ONLY FALLING CAN HURT YOU", OnOff),
            new("star", "ENDLESS STAR", "THE STAR NEVER STOPS", OnOff),
            new("wings", "ENDLESS WINGS", "HOLD JUMP TO FLY", OnOff),
            new("pits", "BOUNCY PITS", "HOLES THROW YOU BACK OUT", OnOff),
            new("one_hit", "ONE HIT", "EVERY HIT COSTS A LIFE", OnOff),
        }),
        ("HOW YOU MOVE", new Modifier[]
        {
            new("run", "SPEED", "HOW FAST YOU WALK AND RUN", "NORMAL", "SLOW", "FAST", "VERY FAST"),
            new("jump", "JUMP", "HOW HIGH YOU JUMP", "NORMAL", "LOW", "HIGH", "VERY HIGH"),
            new("air_jumps", "AIR JUMPS", "JUMP AGAIN IN THE AIR", "OFF", "1", "2", "ENDLESS"),
            new("gravity", "GRAVITY", "HOW FAST YOU FALL", "NORMAL", "MOON", "HEAVY"),
            new("auto_run", "NEVER STOP", "YOU KEEP RUNNING. DOWN STOPS", OnOff),
            new("ice", "SLIPPERY", "EVERY FLOOR IS MADE OF ICE", OnOff),
            new("portal_gun", "PORTAL GUN", "TWO PORTALS, AS IN MARI0", OnOff),
            new("reversed", "REVERSED", "LEFT IS RIGHT", OnOff),
            new("walls", "FLY THROUGH WALLS", "TURN IT OFF TO USE DOORS", OnOff),
        }),
        ("THE LEVEL", new Modifier[]
        {
            new("speed", "GAME SPEED", "THE SPEED OF EVERYTHING", "100%", "50%", "75%", "125%", "150%", "200%", "300%"),
            new("time", "CLOCK", "WITH A TIME LIMIT", "NORMAL", "STOPPED", "FAST"),
            new("coins", "COINS COUNT AS", "HOW MUCH EACH COIN IS WORTH", "1", "2", "5", "10"),
            new("frozen", "FROZEN ENEMIES", "ENEMIES STAY WHERE THEY ARE", OnOff),
        }),
        ("THE PICTURE", new Modifier[]
        {
            new("flip", "FLIP LEVEL", "THE CONTROLS TURN WITH IT", "OFF", "MIRRORED", "UPSIDE DOWN", "BOTH"),
            new("colours", "COLOURS", "ANOTHER LOOK FOR THE LEVEL", "NORMAL", "GREY", "GREEN", "OLD PHOTO", "INVERTED"),
            new("effect", "EFFECT", "ANOTHER PICTURE", "OFF", "WAVES", "BIG PIXELS", "OLD TV"),
            new("dark", "DARKNESS", "YOU ONLY SEE WHAT IS NEAR", "OFF", "DIM", "DARK"),
            new("invisible", "INVISIBLE", "YOU CAN'T SEE WHO IS THERE", "OFF", "YOU", "ENEMIES", "BOTH"),
            new("rainbow", "RAINBOW", "THE COLOURS OF THE STAR", OnOff),
        }),
    };

    private const ushort Pressed = 0xF5, Held = 0xF7, State = 0x50, InAir = 0x99, Attributes = 0x64;
    private const ushort XHi = 0x14, YHi = 0x1E, XLo = 0x28, YLo = 0x32, XVelocity = 0x3C, YVelocity = 0x46, Direction = 0x9D;
    private const ushort Holding = 0x9C, FrameCounter = 0x10;
    private const ushort Health = 0x04C2, Star = 0x04E0, Lives = 0x04ED, Stopwatch = 0x04FF;
    private const ushort Stats = 0x0546, Coins = 0x062B, Slipperiness = 0x0624, SoundEffect2 = 0x0604, LastPage = 0x053F;
    private const ushort SpritePage = 0x0200;
    private const int StatCount = 23, FirstJump = 6, LastJump = 12, FirstGravity = 14, LastGravity = 16, FirstRun = 17;
    private const byte ButtonA = 0x80, ButtonB = 0x40, Up = 8, Down = 4, Left = 2, Right = 1;
    private const byte StarLeft = 0x20, JumpSound = 1, Hidden = 0xF8, SureLives = 100;
    private const int Climbing = 1;
    private const int PitTime = 16; // frames of being thrown out, from where the picture ends
    private const byte PitSpeed = 0x90;

    private static readonly double[] Runs = { 1, 0.6, 1.5, 2 }, Jumps = { 1, 0.75, 1.15, 1.35 }, Gravities = { 1, 0.6, 1.5 };
    private static readonly double[] Speeds = { 1, 0.5, 0.75, 1.25, 1.5, 2, 3 };
    private static readonly int[] AirJumps = { 0, 1, 2, int.MaxValue }, CoinValues = { 1, 2, 5, 10 };

    private readonly Extras _game;
    private readonly Party _party;
    private readonly GameSettings _settings;
    private readonly Progress _progress;
    private readonly byte[] _own = new byte[StatCount], _changed = new byte[StatCount];
    private bool _copied = true;
    private int _jumps, _lift, _coins;
    private bool _froze;

    public Modifiers(Extras game, Party party, GameSettings settings, Progress progress)
    {
        _game = game;
        _party = party;
        _settings = settings;
        _progress = progress;

        if (!game.Code.Complete)
        {
            return;
        }

        var (ram, cpu) = (game.Ram, game.Cpu);

        game.Hook("CopyStats", () => _copied = true);
        game.Hook("PlayerStateRoutine", Move);

        game.Hook("Hurt", () =>
        {
            if (IsOn("invincible") && settings["difficulty/damage"] != 1) // which does the same
            {
                cpu.Return();
            }
            else if (IsOn("one_hit"))
            {
                ram.Write(Health, 0);
            }
        });

        game.Hook("PitCheck", () =>
        {
            if (IsOn("pits") && ram.Read(State) <= Climbing)
            {
                _lift = PitTime;
                cpu.Return();
            }
        });

        game.Hook("DrawPlayer", () =>
        {
            if (IsOn("rainbow"))
            {
                ram.Write(Attributes, (byte)((ram.Read(Attributes) & 0xFC) | (ram.Read(FrameCounter) >> 1 & 3)));
            }
        });

        // As with the stopwatch, but without its ticking
        game.Hook("ObjectStart", () =>
        {
            if (IsOn("frozen") && ram.Read(Stopwatch) == 0)
            {
                ram.Write(Stopwatch, 4);
                _froze = true;
            }
        });

        game.Hook("HealthBar", () =>
        {
            if (_froze)
            {
                ram.Write(Stopwatch, 0);
                _froze = false;
            }

            Hide();
        });
    }

    /// <summary>Whether every level was seen and the game was finished.</summary>
    public static bool Unlocked(Progress progress) => progress.Get("story/cleared") > 0 && progress.Get("story/visited") == (1 << Levels.Count) - 1;

    /// <summary>Whether they can be chosen now.</summary>
    public bool Usable => _game.Kind == RunKind.Story && !_party.Active && Unlocked(_progress);

    public static int CountOn(GameSettings settings) => Groups.SelectMany(g => g.Modifiers).Count(m => settings["modifiers/" + m.Key] != 0);

    public bool AnyOn => Usable && CountOn(_settings) > 0;

    /// <summary>What counts right now: 0 is the normal game.</summary>
    public int Get(string key) => _settings["modifiers/" + key] is var value and not 0 && Usable ? value : 0;

    private bool IsOn(string key) => Get(key) != 0;

    public double Speed => Speeds[Get("speed")];

    /// <summary>How many frames of a time limit pass in one.</summary>
    public int Clock => Get("time") switch { 1 => 0, 2 => 3, _ => 1 };

    public bool Mirrored => (Get("flip") & 1) != 0;
    public bool UpsideDown => (Get("flip") & 2) != 0;

    /// <summary>Before the game moves the player.</summary>
    private void Move()
    {
        var (ram, cpu) = (_game.Ram, _game.Cpu);
        ChangeStats();

        if (Mirrored != IsOn("reversed"))
        {
            SwapSides(Pressed);
            SwapSides(Held);
        }

        if (IsOn("star") && ram.Read(Star) < StarLeft)
        {
            ram.Write(Star, StarLeft);
        }

        if (_lift > 0)
        {
            _lift--;
            ram.Write(State, 0);
            ram.Write(InAir, 1);
            ram.Write(YVelocity, PitSpeed);
        }

        if (ram.Read(State) != 0)
        {
            return;
        }

        if (IsOn("walls"))
        {
            FlyThrough();
            cpu.Return();
            return;
        }

        var held = ram.Read(Held);

        if (IsOn("auto_run") && (held & (Left | Right | Down)) == 0)
        {
            held |= (byte)((ram.Read(Direction) != 0 ? Right : Left) | ButtonB);
            ram.Write(Held, held);
        }

        if (ram.Read(InAir) == 0)
        {
            _jumps = 0;

            if (IsOn("ice"))
            {
                ram.Write(Slipperiness, 0x0F);
            }

            return;
        }

        if ((ram.Read(Pressed) & ButtonA) != 0 && _jumps < AirJumps[Get("air_jumps")])
        {
            _jumps++;
            ram.Write(YVelocity, ram.Read((ushort)(Stats + FirstJump + (ram.Read(Holding) != 0 ? 1 : 0))));
            ram.Write(SoundEffect2, JumpSound);
        }

        if (IsOn("wings") && (held & ButtonA) != 0)
        {
            // Not out of the top of the level
            var y = (short)((ram.Read(YHi) << 8) | ram.Read(YLo));
            ram.Write(YVelocity, (byte)(y < 0 ? 0 : Math.Max((sbyte)ram.Read(YVelocity) - 10, -0x28)));
        }
    }

    private void SwapSides(ushort buttons)
    {
        var pad = _game.Ram.Read(buttons);
        _game.Ram.Write(buttons, (byte)((pad & 0xFC) | ((pad & 1) << 1) | ((pad >> 1) & 1)));
    }

    private void FlyThrough()
    {
        var ram = _game.Ram;
        var held = ram.Read(Held);
        var step = (held & ButtonB) != 0 ? 5 : 3;
        var x = (short)((ram.Read(XHi) << 8) | ram.Read(XLo)) + (step * ((held & Right) - ((held & Left) >> 1)));
        var y = (short)((ram.Read(YHi) << 8) | ram.Read(YLo)) + (step * (((held & Down) >> 2) - ((held & Up) >> 3)));
        var oneScreen = _game.InSubspace || _game.InJar;
        var pages = Math.Min((int)ram.Read(LastPage), 9) + 1;
        x = Math.Clamp(x, 0, (_game.Horizontal && !oneScreen ? pages * 256 : 256) - 16);
        y = Math.Clamp(y, 0, (_game.Horizontal || oneScreen ? 240 : pages * 240) - 48);

        ram.Write(XHi, (byte)(x >> 8));
        ram.Write(XLo, (byte)x);
        ram.Write(YHi, (byte)(y >> 8));
        ram.Write(YLo, (byte)y);
        ram.Write(XVelocity, 0);
        ram.Write(YVelocity, 0);
        ram.Write(InAir, 0);

        if ((held & (Left | Right)) != 0)
        {
            ram.Write(Direction, (byte)(held & Right));
        }
    }

    /// <summary>Changes how the character runs and jumps, from what the game copied for them.</summary>
    private void ChangeStats()
    {
        var ram = _game.Ram;
        var (run, jump, gravity) = (Runs[Get("run")], Jumps[Get("jump")], Gravities[Get("gravity")]);

        for (var i = 0; i < StatCount; i++)
        {
            var at = (ushort)(Stats + i);
            var now = ram.Read(at);

            // Something else changed it.
            if (_copied || now != _changed[i])
            {
                _own[i] = now;
            }

            var factor = i is >= FirstJump and <= LastJump ? jump : i is >= FirstGravity and <= LastGravity ? gravity : i >= FirstRun ? run : 1;
            var value = factor == 1 ? _own[i] : (byte)(sbyte)Math.Clamp((int)Math.Round((sbyte)_own[i] * factor), -0x7C, 0x7C);
            _changed[i] = value;

            if (value != now)
            {
                ram.Write(at, value);
            }
        }

        _copied = false;
    }

    /// <summary>Takes players or enemies out of the picture that was just made.</summary>
    private void Hide()
    {
        var who = Get("invisible");

        if (who == 0)
        {
            return;
        }

        var ram = _game.Ram;

        for (var i = 0; i < 64; i++)
        {
            var player = i is >= 8 and < 12 || i == ram.EyeSprite;

            if (player ? (who & 1) != 0 : (who & 2) != 0 && Score.IsFoe(ram.SpriteTag[i] & 0xFF))
            {
                ram.Write((ushort)(SpritePage + (i * 4)), Hidden);
            }
        }
    }

    /// <summary>After every frame of a level.</summary>
    public void Tick(bool shown)
    {
        var ram = _game.Ram;
        var coins = ram.Read(Coins);

        if (shown && coins == _coins + 1 && IsOn("coins"))
        {
            coins = (byte)Math.Min(coins + CoinValues[Get("coins")] - 1, 99);
            ram.Write(Coins, coins);
        }

        _coins = coins;

        if (shown && IsOn("lives"))
        {
            ram.Write(Lives, SureLives); // shown as 99
        }
    }
}
