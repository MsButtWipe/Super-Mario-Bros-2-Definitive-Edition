using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Nescafe;

namespace Smb2Godot;

/// <summary>
/// The moves from Super Mario Bros. Definitive Edition: Spin Jump, Air Twirl,
/// Ground Pound, Wall Slide, Wall Jump, Dive, Jump Buffer and Coyote Time. They work by the same
/// rules there. Speeds are in sixteenths of a pixel a frame.
/// </summary>
public sealed class Moveset
{
    /// <summary>What someone holds that the NES has no button for.</summary>
    public const int SpinButton = 1, DiveButton = 2, PoundButton = 4, OnlyDown = 8;

    private const ushort State = 0x50, XVelocity = 0x3C, YVelocity = 0x46, InAir = 0x99, Ducking = 0x9A, Holding = 0x9C;
    private const ushort Direction = 0x9D, Pose = 0xC7, Pressed = 0xF5, Held = 0xF7, Collision = 0x5A, StateTimer = 0x82;
    private const ushort XHi = 0x14, YHi = 0x1E, XLo = 0x28, YLo = 0x32;
    private const ushort Quicksand = 0x04DF, Carpet = 0x04B2, Transition = 0x0627, CrouchJump = 0x04CA, Slipperiness = 0x0624;
    private const ushort ObjectYHi = 0x1F, ObjectYLo = 0x33, ObjectType = 0x90, ObjectHealth = 0x0465, ObjectFlags = 0x046E;
    private const ushort Character = 0x8F, Small = 0x06F6, PlayerPalette = 0x0637, SpritePage = 0x0200;
    private const int FirstSprite = 8, Hidden = 0xEF;
    private const ushort CurrentObject = 0x12, OtherObject = 0xED, SubspaceOrJar = 0x0628;
    private const ushort SoundEffect1 = 0x0602, SoundEffect2 = 0x0604, SoundEffect3 = 0x0605, ScreenShake = 0x04C5;
    private const ushort ObjectState = 0x51, ObjectAttributes = 0x65, ObjectTimer = 0x86, ObjectAnimation = 0x9F, SpawnsDoor = 0x049B, Unlinked = 0x0441;
    private const ushort Defeated = 0x04AD; // since the last heart
    private const byte Alive = 1, Smoke = 5, Lying = 4, Behind = 0x20, Tall = 0x40; // the last three are how an object looks
    private const int SmokeTime = 0x1F, Heart = 0, HeartFlags = 7, DefeatsForHeart = 8;
    private const ushort LookedPage = 0xE8, LookedColumn = 0xE5, LookedRow = 0xE6;

    private const byte A = 0x80, B = 0x40, Up = 8, Down = 4, Left = 2, Right = 1;
    private const byte Standing = 2, Jumping = 6;
    private const byte ThrowSound = 8, HitSound = 0x20, PoundSound = 4;
    private const byte HurtsFromAbove = 1;
    private const byte Sky = 0x40, DiggableSand = 0x93, BombableBrick = 0x9D;

    private const float SpinHeight = 0.9f, HighJump = 1.15f;
    private const int TwirlTime = 12, TwirlPause = 18, TwirlFall = 11;
    private const int SlideFall = 13, KickSpeed = 40, KickTime = 9;
    private const float LetGo = 5 / 60f, NoWall = 0.5f;
    private const int Leap = 53, Faster = 24, LeastDive = 13, MostDive = 53, StandUp = 13;
    private const float SlideStop = 1.5f / 60, IceStop = 0.25f / 60, Bump = 0.4f;
    private const int HangTime = 15, LandTime = 12, PoundSpeed = 0x39; // any faster, and the game misses the floor
    private const int CoyoteTime = 6, BufferTime = 10;
    private const int TwirlOnJump = 1, TwirlOnSpin = 2; // the choices in the settings
    private const int CrushBounce = 8, LowBounce = 0x28, HighBounce = 0x40;

    // Whoever falls over from one hit. The rest gets stood on, as always.
    private static readonly byte[] Beatable =
    {
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0D, 0x0E, 0x0F, 0x10, 0x12, 0x13, 0x14, 0x23, 0x24, 0x25, 0x29, 0x48,
    };

    // They hurt from above, but there is nothing to bounce off.
    private static readonly byte[] Untouchable = { 0x11, 0x1B, 0x20, 0x27, 0x28, 0x2C };

    private enum Kind { None, Slide, Dive, Pound }

    private sealed class Mover
    {
        public Kind Kind;
        public bool Spin, StartSpin, StartHigh, Kicked, CanDive = true;
        public int Twirl, Kick, Coyote, Buffer, Hang, Landed, Side, Buttons, LastY;
        public float Speed, FallOff;

        public bool Turns => Spin || Twirl > 0 || (Kind == Kind.Pound && Hang > 0);
    }

    private readonly Extras _game;
    private readonly Party _party;
    private readonly Mover[] _movers = Enumerable.Range(0, Party.MaxPlayers).Select(_ => new Mover()).ToArray();
    private readonly bool[] _hearts = new bool[Extras.Slots]; // whose smoke leaves a heart
    private int _shake; // for how long the picture still shakes from someone who landed hard
    private byte? _direction; // to put back after drawing the player the other way around

    public Moveset(Extras game, Party party)
    {
        _game = game;
        _party = party;

        if (!game.Code.Complete || !game.Code.Has("MovePlayer", "EnemyTouch", "KillEnemy", "ReplaceTile"))
        {
            return;
        }

        game.Hook("PlayerStateRoutine", Step);
        game.Hook("MovePlayer", Steer);
        game.Hook("EnemyTouch", Touch);
        game.Hook("DrawPlayer", TurnAround);
        game.Hook("FrameCommon", () => Replace(false));
        party.Drawn = () => Replace(true);
    }

    /// <summary>What each player holds of the added buttons.</summary>
    public int[] Buttons { get; } = new int[Party.MaxPlayers];

    private Mover Now => _movers[_party.Active ? _party.Current : 0];

    /// <summary>Races and challenges are about being fair.</summary>
    private bool Can(string move) => _game.On("moveset/" + move) && Allowed;

    /// <summary>Races, marathons and battles are the same for everybody.</summary>
    public bool Allowed => _game.Kind is RunKind.Story or RunKind.Custom;

    /// <summary>Players came or went, so everyone takes along what they were doing.</summary>
    public void Arrange(int[] from)
    {
        var (movers, buttons) = ((Mover[])_movers.Clone(), (int[])Buttons.Clone());

        for (var i = 0; i < _movers.Length; i++)
        {
            (_movers[i], Buttons[i]) = from[i] < 0 ? (new Mover(), 0) : (movers[from[i]], buttons[from[i]]);
        }
    }

    public void NewTry()
    {
        for (var i = 0; i < _movers.Length; i++)
        {
            _movers[i] = new Mover { Buttons = _movers[i].Buttons };
        }
    }

    // --- Pictures ------------------------------------------------------------

    /// <summary>Which of the added pictures shows the current player, or 0 if the game has one.</summary>
    public int Look
    {
        get
        {
            var mover = Now;

            if (_game.Ram.Read(State) != 0 || _game.Ram.Read(Holding) != 0)
            {
                return 0;
            }

            return mover.Turns ? (Turn & 1) == 0 ? MoveArt.Side : Turn == 1 ? MoveArt.Front : MoveArt.Back : mover.Kind switch
            {
                Kind.Slide => MoveArt.Slide,
                Kind.Dive => MoveArt.Dive,
                Kind.Pound => MoveArt.Pound,
                _ => 0, // off a wall it is the usual jump
            };
        }
    }

    // From the side, from the front, from the other side and from behind
    private int Turn => _game.Frame / 3 & 3;

    private void TurnAround()
    {
        var mover = Now;

        if (!mover.Turns || _game.Ram.Read(State) != 0 || (Turn & 1) != 0 || _direction != null)
        {
            return;
        }

        _direction = _game.Ram.Read(Direction);

        if (_game.Ram.Read(Holding) == 0)
        {
            _game.Ram.Write(Pose, Standing);
        }

        if (Turn == 2)
        {
            _game.Ram.Write(Direction, (byte)(_direction ^ 1));
        }
    }

    /// <summary>Puts one of the added pictures in the place of the sprites of who was just drawn.</summary>
    private bool Replace(bool ownColors)
    {
        var ram = _game.Ram;

        if (_direction is { } direction)
        {
            ram.Write(Direction, direction);
            _direction = null;
        }

        var look = Look;
        var first = (ushort)(SpritePage + (FirstSprite * 4));

        if (look == 0 || (ram.Read(first) >= Hidden && ram.Read((ushort)(first + 8)) >= Hidden))
        {
            return false; // or blinking
        }

        var x = (short)((ram.Read(XHi) << 8) | ram.Read(XLo)) - _game.CameraX;
        var y = (short)((ram.Read(YHi) << 8) | ram.Read(YLo)) - _game.CameraY;

        if (y is > -32 and < 240)
        {
            var colors = ownColors ? new[] { ram.Read(PlayerPalette + 1), ram.Read(PlayerPalette + 2), ram.Read(PlayerPalette + 3) } : null;
            var flags = ram.Read((ushort)(first + 2));
            var sprite = MoveArt.Sprite(look, ram.Read(Character) & 3, ram.Read(Small) != 0, x, y, flags, (flags & 3) == 0 ? colors : null);
            sprite.Lift = ram.LiftNow;
            ram.ExtraSprites.Add(sprite);
        }

        for (var i = 0; i < 4; i++)
        {
            ram.Write((ushort)(first + (i * 4)), 0xF8);
        }

        if (ram.EyeSprite >= 0)
        {
            ram.Write((ushort)(SpritePage + (ram.EyeSprite * 4)), 0xF8);
        }

        return true;
    }

    // --- Before the game moves the player ------------------------------------

    private void Step()
    {
        var ram = _game.Ram;
        var mover = Now;
        var buttons = Buttons[_party.Active ? _party.Current : 0];
        var more = buttons & ~mover.Buttons;
        mover.Buttons = buttons;
        LeaveHearts();

        if (_shake > 0)
        {
            _shake--;
            ram.Write(ScreenShake, (byte)(_shake / 2 % 2 * 2));
        }

        if (_game.Portals.Panning)
        {
            return;
        }

        if (ram.Read(State) != 0 || ram.Read(Transition) != 0 || ram.Read(Quicksand) != 0 || ram.Read(Carpet) != 0 || _game.Modifiers.Get("walls") != 0)
        {
            Stop(mover);
            mover.Coyote = mover.Buffer = 0;
            return;
        }

        var (pressed, held) = (ram.Read(Pressed), ram.Read(Held));
        var grounded = ram.Read(InAir) == 0;
        var empty = ram.Read(Holding) == 0;
        var jump = (pressed & A) != 0;
        var spinButton = (more & SpinButton) != 0 && empty;
        var spin = spinButton && Can("spin_jump");
        var twirl = empty && Allowed && _game.Choice("moveset/air_twirl") switch { TwirlOnJump => jump, TwirlOnSpin => spinButton, _ => false };
        var dive = (more & DiveButton) != 0 && empty && Can("dive") && mover.CanDive;
        
        // Down in the air, or the button on the screen, which leaves Down free there.
        var pound = empty && Can("ground_pound") && ((more & PoundButton) != 0 || ((pressed & Down) != 0 && (buttons & OnlyDown) == 0));
        var way = (held & Right) != 0 ? 1 : (held & Left) != 0 ? -1 : 0;

        if (!empty)
        {
            Stop(mover);
        }

        mover.Kick = Math.Max(mover.Kick - 1, 0);

        // On the way up there is nothing to hold up yet.
        if (mover.Twirl <= 0 || (sbyte)ram.Read(YVelocity) >= 0)
        {
            mover.Twirl = Math.Max(mover.Twirl - 1, -TwirlPause);
        }

        if (grounded && mover.Kind == Kind.None)
        {
            mover.Spin = false;
            mover.Kicked = false;
            mover.Kick = 0;
            mover.Twirl = Math.Min(mover.Twirl, 0);
            mover.CanDive = true;
        }

        mover.Kicked &= mover.Kick > 0 || (sbyte)ram.Read(YVelocity) < 0;

        switch (mover.Kind)
        {
            case Kind.Slide: SlideDown(mover, way, jump, spin, dive, (pressed & Down) != 0, pound, grounded); break;
            case Kind.Dive: DiveOn(mover, jump, pound, grounded); break;
            case Kind.Pound: PoundDown(mover, jump, (pressed & Up) != 0, dive, grounded); break;
            default: Walk(mover, way, jump, spin, twirl, dive, pound, grounded); break;
        }

        if (mover.Kick > 0)
        {
            // Holding on to the wall would lead right back to it.
            Mask(Left | Right);
        }

        // Holding either button makes a jump higher.
        if ((mover.Spin || mover.StartSpin) && (buttons & SpinButton) != 0)
        {
            ram.Write(Held, (byte)(ram.Read(Held) | A));
        }
    }

    private void Walk(Mover mover, int way, bool jump, bool spin, bool twirl, bool dive, bool pound, bool grounded)
    {
        var ram = _game.Ram;
        var speed = (sbyte)ram.Read(YVelocity);

        if (dive)
        {
            StartDive(mover, way, grounded);
            return;
        }

        if (grounded)
        {
            mover.Coyote = Can("coyote_time") ? CoyoteTime : 0;

            if (spin)
            {
                Jump(mover);
                mover.StartSpin = true;
            }
            else if (jump || mover.Buffer > 0)
            {
                Jump(mover);
            }

            return;
        }

        // Only after walking off an edge, and not after a jump or an enemy
        mover.Coyote = speed < 0 ? 0 : Math.Max(mover.Coyote - 1, 0);
        mover.Buffer = Math.Max(mover.Buffer - 1, 0);

        if (mover.Coyote > 0 && (jump || spin))
        {
            Jump(mover);
            mover.StartSpin = spin && !jump;
        }
        else if ((jump || spin) && Can("wall_jump") && AtWall(mover, way, speed))
        {
            KickOff(mover, way, spin && !jump);
        }
        else if (twirl && !mover.Spin && ram.Read(Ducking) == 0 && mover.Twirl <= -TwirlPause && !(jump && LandsSoon(speed)))
        {
            mover.Twirl = TwirlTime;
            mover.Kicked = false;
            ram.Write(SoundEffect1, ThrowSound);
        }
        else if (jump)
        {
            mover.Buffer = Can("jump_buffer") ? BufferTime : 0;
        }
        else if (pound)
        {
            StartPound(mover);
        }
        else if (Can("wall_slide") && AtWall(mover, way, speed))
        {
            Stop(mover);
            mover.Kind = Kind.Slide;
            mover.Side = way;
            mover.FallOff = 0;
            ram.Write(Direction, (byte)(way < 0 ? 1 : 0)); // the back is to the wall
        }
    }

    /// <summary>Lets the game start a jump, wherever the player is.</summary>
    private void Jump(Mover mover)
    {
        var ram = _game.Ram;
        ram.Write(InAir, 0);
        ram.Write(Pressed, (byte)(ram.Read(Pressed) | A));
        mover.Coyote = mover.Buffer = 0;
        mover.Twirl = -TwirlPause; // ready for a twirl at once
    }

    /// <summary>So close to the ground, Jump is meant for the next jump.</summary>
    private bool LandsSoon(int speed)
    {
        if (speed <= 0 || !Can("jump_buffer"))
        {
            return false;
        }

        var feet = Feet;

        for (var row = feet >> 4; row <= (feet + (speed * BufferTime / 16)) >> 4; row++)
        {
            if (Below(row).Any(place => PortalGun.IsFloor(TallLevel.Tile(_game.Ram, place.Page, place.Line, place.Across))))
            {
                return true;
            }
        }

        return false;
    }

    private int Feet => (short)((_game.Ram.Read(YHi) << 8) | _game.Ram.Read(YLo)) + 32;

    /// <summary>The one or two tiles of a row that are below the player.</summary>
    private IEnumerable<(int Page, int Line, int Across)> Below(int row)
    {
        var ram = _game.Ram;
        var x = (short)((ram.Read(XHi) << 8) | ram.Read(XLo));

        foreach (var column in new[] { (x + 4) >> 4, (x + 11) >> 4 }.Distinct())
        {
            var (page, across, line) = _game.Horizontal ? (column >> 4, column & 15, row) : (row / 15, column, row % 15);

            if (row >= 0 && across is >= 0 and <= 15 && line <= 14 && page is >= 0 and <= 9)
            {
                yield return (ram.Read(SubspaceOrJar) != 0 ? 10 : page, line, across);
            }
        }
    }

    private void Mask(int buttons)
    {
        _game.Ram.Write(Held, (byte)(_game.Ram.Read(Held) & ~buttons));
        _game.Ram.Write(Pressed, (byte)(_game.Ram.Read(Pressed) & ~buttons));
    }

    /// <summary>Which side a wall was on in the last frame, or 0.</summary>
    private int WallBeside => (_game.Ram.Read(Collision) & 3) switch { Right => 1, Left => -1, _ => 0 };

    private void Stop(Mover mover)
    {
        if (mover.Kind == Kind.Dive && _game.Ram.Read(InAir) != 0)
        {
            _game.Ram.Write(Ducking, 0);
        }

        mover.Kind = Kind.None;
        mover.Spin = mover.StartSpin = mover.StartHigh = mover.Kicked = false;
        mover.Twirl = Math.Min(mover.Twirl, 0);
        mover.Kick = mover.Hang = mover.Landed = 0;
    }

    // --- Wall slide and wall jump --------------------------------------------

    /// <summary>Whether a falling player holds on to a wall.</summary>
    private bool AtWall(Mover mover, int way, int speed) => way != 0 && WallBeside == way && speed > 0
        && _game.Ram.Read(Holding) == 0 && _game.Ram.Read(Ducking) == 0 && mover.Kick == 0 && !mover.Spin && mover.Twirl <= 0;

    /// <summary>Jumps off the wall on a side.</summary>
    private void KickOff(Mover mover, int side, bool spin)
    {
        // As high as a jump on the spot, whatever the speed is afterwards.
        _game.Ram.Write(XVelocity, 0);
        _game.Ram.Write(CrouchJump, 0);
        Stop(mover);
        Jump(mover);
        mover.Side = side;
        mover.StartSpin = spin;
        mover.Kick = KickTime;
        mover.Kicked = !spin;
        mover.CanDive = true;
        _game.Ram.Write(Direction, (byte)(side < 0 ? 1 : 0));
    }

    private void SlideDown(Mover mover, int way, bool jump, bool spin, bool dive, bool down, bool pound, bool grounded)
    {
        var ram = _game.Ram;

        if ((jump || spin) && Can("wall_jump"))
        {
            KickOff(mover, mover.Side, spin && !jump);
            return;
        }

        if (dive)
        {
            StartDive(mover, way, false);
            return;
        }

        if (down || pound)
        {
            ram.Write(XVelocity, 0);
            Stop(mover);

            if (pound)
            {
                StartPound(mover);
            }

            return;
        }

        mover.FallOff += (way != mover.Side ? LetGo : 0) + (WallBeside != mover.Side ? NoWall : 0);

        if (mover.FallOff >= 1 || grounded)
        {
            ram.Write(XVelocity, 0);
            Stop(mover);
            return;
        }

        Mask(Left | Right | A);
        ram.Write(Direction, (byte)(mover.Side < 0 ? 1 : 0));
    }

    // --- Dive ----------------------------------------------------------------

    private void StartDive(Mover mover, int way, bool grounded)
    {
        var ram = _game.Ram;
        var side = way != 0 ? way : ram.Read(Direction) != 0 ? 1 : -1;
        var speed = (sbyte)ram.Read(XVelocity);
        Stop(mover);
        mover.Kind = Kind.Dive;
        mover.Side = side;
        mover.CanDive = false;
        mover.Coyote = mover.Buffer = 0;
        mover.Speed = side * Math.Min(Math.Max(speed * side, LeastDive) + Faster, MostDive);
        ram.Write(YVelocity, (byte)(sbyte)(grounded ? -Leap : (sbyte)ram.Read(YVelocity) / 2));
        ram.Write(InAir, 1);
        ram.Write(Ducking, 1);
        ram.Write(Direction, (byte)(side > 0 ? 1 : 0));
        ram.Write(SoundEffect1, ThrowSound);
        Mask(Left | Right | Down | A | B);
    }

    private void DiveOn(Mover mover, bool jump, bool pound, bool grounded)
    {
        var ram = _game.Ram;

        // Bumping into a wall ends it.
        if (WallBeside == Math.Sign(mover.Speed) && WallBeside != 0)
        {
            ram.Write(XVelocity, (byte)(sbyte)(grounded ? 0 : -mover.Speed * Bump));
            ram.Write(SoundEffect1, HitSound);
            Stop(mover);
            return;
        }

        if (grounded)
        {
            mover.Speed *= 1 - (ram.Read(Slipperiness) != 0 ? IceStop : SlideStop);

            if (jump || Math.Abs(mover.Speed) < StandUp)
            {
                ram.Write(XVelocity, (byte)(sbyte)mover.Speed);
                Stop(mover);
                mover.CanDive = true;
                return;
            }
        }
        else if (pound)
        {
            ram.Write(Ducking, 0);
            StartPound(mover);
            return;
        }

        Mask(Left | Right | A | B | Up);
        ram.Write(Ducking, 1);
        ram.Write(Held, (byte)(ram.Read(Held) | (grounded ? Down : 0))); // stays low
    }

    // --- Ground pound --------------------------------------------------------

    private void StartPound(Mover mover)
    {
        Stop(mover);
        mover.Kind = Kind.Pound;
        mover.Hang = HangTime;
        mover.Coyote = mover.Buffer = 0;
        _game.Ram.Write(Ducking, 0);
        _game.Ram.Write(SoundEffect1, ThrowSound);
        Mask(0xFF);
    }

    private void PoundDown(Mover mover, bool jump, bool up, bool dive, bool grounded)
    {
        var ram = _game.Ram;

        if (mover.Landed > 0)
        {
            if (jump)
            {
                Stop(mover);
                Jump(mover);
                mover.StartHigh = true;
                return;
            }

            if (--mover.Landed == 0 || !grounded)
            {
                Stop(mover);
                return;
            }
        }
        else if (dive)
        {
            StartDive(mover, 0, false);
            return;
        }
        else if (mover.Hang > 0)
        {
            mover.Hang--;
        }
        else if (up)
        {
            Stop(mover);
            return;
        }
        else if (grounded && !Dig())
        {
            mover.Landed = LandTime;
            _shake = _game.On("visuals/screen_shake") ? 7 : 0;
            ram.Write(SoundEffect3, PoundSound);
        }

        Mask(0xFF);
    }

    /// <summary>Whoever is big breaks what bombs and digging can, below them. Returns whether anything broke.</summary>
    private bool Dig()
    {
        var ram = _game.Ram;
        var broke = false;

        if (ram.Read(Small) != 0 || ram.Read(SubspaceOrJar) == 2)
        {
            return false;
        }

        foreach (var (page, line, across) in Below(Feet >> 4).ToArray())
        {
            if (TallLevel.Tile(ram, page, line, across) is not (DiggableSand or BombableBrick))
            {
                continue;
            }

            ram.Write(LookedPage, (byte)page);
            ram.Write(LookedColumn, (byte)across);
            ram.Write(LookedRow, (byte)(line << 4));
            _game.Cpu.A = Sky;
            _game.Cpu.CallAside(_game.Code.Address("ReplaceTile"));
            broke = true;
        }

        if (broke)
        {
            ram.Write(InAir, 1);
            ram.Write(SoundEffect1, HitSound);
        }

        return broke;
    }

    // --- After the game changed the speeds, before it looks for walls --------

    private void Steer()
    {
        var ram = _game.Ram;
        var mover = Now;

        if (ram.Read(State) != 0)
        {
            return;
        }

        var (x, y) = ((sbyte)ram.Read(XVelocity), (sbyte)ram.Read(YVelocity));
        var (newX, newY) = ((float)x, (float)y);

        if (mover.StartSpin)
        {
            newY *= SpinHeight;
            mover.StartSpin = false;
            mover.Spin = true;
            ram.Write(SoundEffect2, 0);
            ram.Write(SoundEffect1, ThrowSound);
        }

        if (mover.StartHigh)
        {
            newY *= HighJump;
            mover.StartHigh = false;
        }

        // The game would slow it down to walking at once.
        if (mover.Kick > 0)
        {
            newX = -mover.Side * KickSpeed;
        }

        if (mover.Twirl > 0)
        {
            newY = Math.Min(newY, TwirlFall);
        }

        switch (mover.Kind)
        {
            case Kind.Slide:
                (newX, newY) = (mover.Side * SlideFall, Math.Min(newY, SlideFall));
                break;
            case Kind.Dive:
                newX = mover.Speed;
                break;
            case Kind.Pound:
                (newX, newY) = (0, mover.Hang > 0 ? 0 : mover.Landed > 0 ? newY : PoundSpeed);
                break;
        }

        if ((int)newX != x)
        {
            ram.Write(XVelocity, (byte)(sbyte)newX);
        }

        if ((int)newY != y)
        {
            ram.Write(YVelocity, (byte)(sbyte)Math.Max(newY, -0x7C));
        }

        if (mover.Kind != Kind.None || mover.Turns)
        {
            ram.Write(Pose, Jumping);
        }
    }

    // --- Enemies -------------------------------------------------------------

    private void Touch()
    {
        var (ram, cpu, mover) = (_game.Ram, _game.Cpu, Now);

        if (cpu.X != 0 || ram.Read(State) != 0 || !(mover.Spin || mover.Kind is Kind.Dive or Kind.Pound))
        {
            return;
        }

        var slot = ram.Read(CurrentObject);
        var type = _game.Get(ObjectType, slot);
        var top = (short)((_game.Get(ObjectYHi, slot) << 8) | _game.Get(ObjectYLo, slot));
        var over = Feet < top + 12;
        var above = over && (sbyte)ram.Read(YVelocity) > 0;
        var spiky = (_game.Get(ObjectFlags, slot) & HurtsFromAbove) != 0;

        if (Array.IndexOf(Untouchable, type) >= 0 || (mover.Kind != Kind.Dive && !above && !(mover.Spin && spiky && over)))
        {
            return;
        }

        if (mover.Spin && spiky)
        {
            // Still in reach on the way up again, but that must not hurt either.
            if (above)
            {
                Bounce(LowBounce);
                ram.Write(SoundEffect1, HitSound);
            }

            cpu.X = ram.Read(OtherObject);
            cpu.Return();
            return;
        }

        if (spiky || Array.IndexOf(Beatable, type) < 0 || _game.Get(ObjectHealth, slot) != 0)
        {
            return;
        }

        ram.Write(SoundEffect1, HitSound);

        if (mover.Spin && _game.Get(SpawnsDoor, slot) == 0)
        {
            Bounce(CrushBounce);
            Vanish(slot);
            cpu.X = ram.Read(OtherObject);
            cpu.Y = slot;
            cpu.Return();
            return;
        }

        if (mover.Spin)
        {
            Bounce(CrushBounce);
        }

        cpu.X = slot;
        cpu.Jump(_game.Code.Address("KillEnemy"));
    }

    /// <summary>Nothing is left of whoever gets crushed but smoke. It counts for the next heart as always.</summary>
    private void Vanish(byte slot)
    {
        var looks = _game.Get(ObjectAttributes, slot);

        if ((looks & (Tall | Lying)) == Tall)
        {
            // One puff in the middle of who is two sprites high
            var y = ((_game.Get(ObjectYHi, slot) << 8) | _game.Get(ObjectYLo, slot)) + 8;
            _game.Set(ObjectYHi, slot, y >> 8);
            _game.Set(ObjectYLo, slot, y & 0xFF);
        }

        _game.Set(ObjectAttributes, slot, (looks & Behind) | 1);
        _game.Set(ObjectFlags, slot, 0);
        _game.Set(ObjectState, slot, Smoke);
        _game.Set(ObjectAnimation, slot, Smoke);
        _game.Set(ObjectTimer, slot, SmokeTime);
        var count = _game.Ram.Read(Defeated) + 1;
        _hearts[slot] = count >= DefeatsForHeart;
        _game.Ram.Write(Defeated, (byte)(_hearts[slot] ? 0 : count));
    }

    /// <summary>Every eighth enemy leaves a heart, where its smoke was.</summary>
    private void LeaveHearts()
    {
        for (var slot = 0; slot < _hearts.Length; slot++)
        {
            if (!_hearts[slot] || (_game.Get(ObjectState, slot) == Smoke && _game.Get(ObjectTimer, slot) > 1))
            {
                continue;
            }

            _hearts[slot] = false;

            if (_game.Get(ObjectState, slot) == Smoke)
            {
                _game.Set(ObjectState, slot, Alive);
                _game.Set(ObjectAttributes, slot, 0);
                _game.Set(ObjectFlags, slot, HeartFlags);
                _game.Set(ObjectType, slot, Heart);
                _game.Set(Unlinked, slot, 0xFF);
            }
        }
    }

    private void Bounce(int low)
    {
        var high = (_game.Ram.Read(Held) & A) != 0 || (Now.Buttons & SpinButton) != 0;
        _game.Ram.Write(YVelocity, (byte)(sbyte)-(high ? HighBounce : low));
        _game.Ram.Write(InAir, 1);
    }
}
