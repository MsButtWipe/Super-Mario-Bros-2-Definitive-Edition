using System;

namespace Smb2Godot;

/// <summary>
/// How characters run, float and throw in the other versions of the game. The
/// Super Nintendo version kept every number of the NES one, and only lets fast
/// blocks slide where they land. The numbers for Super Mario Advance were read
/// from its code.
/// </summary>
public sealed class Physics
{
    private const ushort Velocity = 0x3C, Character = 0x8F, InAir = 0x99, Held = 0xF7;
    private const ushort FloatLength = 0x0553, ObjectVelocity = 0x3D;
    private const byte ButtonRun = 0x40;
    private const int Mario = 0, Princess = 1, Luigi = 3;

    private const int WalkLimit = 20;
    private const byte NesFloat = 60, AdvanceFloat = 48;
    private const int NesThrow = 0x30, AdvanceThrow = 0x40, RunningThrow = 6;
    private const int SlideLimit = 0x30;

    public Physics(Extras game)
    {
        var ram = game.Ram;
        var cpu = game.Cpu;
        var code = game.Code;

        if (!code.Has("RunLimit", "WalkFaster", "WalkedFaster", "WalkSlower", "WalkedSlower", "FloatStart", "ThrowSpeed", "BlockLands"))
        {
            return;
        }

        bool Is(int style) => game.Choice("gameplay/physics") == style;
        bool Brother() => ram.Read(Character) is Mario or Luigi;
        int Speed() => (sbyte)ram.Read(Velocity);

        game.Hook("WalkFaster", () =>
        {
            if (!Is(Styles.Advance) || !Brother())
            {
                return;
            }

            var way = cpu.Y == 0 ? -1 : 1;
            var speed = Speed() * way;

            // Turning around on the ground is as quick as on the NES.
            speed += speed >= 0 ? Up(speed) : ram.Read(InAir) == 0 ? 2 : Down(-speed);
            ram.Write(Velocity, (byte)(speed * way));
            cpu.Jump(code.Address("WalkedFaster"));
        });

        game.Hook("WalkSlower", () =>
        {
            if (!Is(Styles.Advance) || !Brother())
            {
                return;
            }

            var speed = Speed();
            ram.Write(Velocity, (byte)(speed - (Math.Sign(speed) * Down(Math.Abs(speed)))));
            cpu.Jump(code.Address("WalkedSlower"));
        });

        game.Hook("RunLimit", () =>
        {
            if (Is(Styles.Advance) && ram.Read(Character) == Mario && Math.Abs(Speed()) > WalkLimit
                && (ram.Read(Held) & ButtonRun) == 0 && !game.On("gameplay/auto_run") && !game.TouchRuns)
            {
                ram.Write(Velocity, (byte)(Math.Sign(Speed()) * WalkLimit));
            }
        });

        game.Hook("FloatStart", () =>
        {
            var (from, to) = Is(Styles.Advance) ? (NesFloat, AdvanceFloat) : (AdvanceFloat, NesFloat);

            if (ram.Read(Character) == Princess && ram.Read(FloatLength) == from)
            {
                ram.Write(FloatLength, to);
            }
        });

        game.Hook("ThrowSpeed", () =>
        {
            if (Is(Styles.Advance) && cpu.Y >= RunningThrow && Math.Abs((sbyte)cpu.A) == NesThrow)
            {
                cpu.A = (byte)(Math.Sign((sbyte)cpu.A) * AdvanceThrow);
            }
        });

        game.Hook("BlockLands", () =>
        {
            var speed = (sbyte)game.Get(ObjectVelocity, cpu.X);

            if (Is(Styles.AllStars) && Math.Abs((int)speed) >= SlideLimit)
            {
                game.Set(ObjectVelocity, cpu.X, Math.Sign(speed) * (SlideLimit - 1));
                cpu.Return();
            }
        });
    }

    /// <summary>
    /// Super Mario Advance changes speed by one and a half a frame, but speeds
    /// are whole numbers here. Taking turns with 1 and 2, they are never more
    /// than a half off.
    /// </summary>
    private static int Up(int speed) => speed % 3 == 1 ? 2 : 1;

    private static int Down(int speed) => speed == 0 ? 0 : speed % 3 == 0 ? 2 : 1;
}
