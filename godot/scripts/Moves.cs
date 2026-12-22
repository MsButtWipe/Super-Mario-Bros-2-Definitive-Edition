namespace Smb2Godot;

/// <summary>Small changes from Super Mario Advance: letting go of vines, and shells that bounce.</summary>
public sealed class Moves
{
    private const ushort PlayerState = 0x50, PlayerYVelocity = 0x46, PlayerInAir = 0x99, Pressed = 0xF5;
    private const ushort Direction = 0x6F, Collision = 0x5B, SoundEffect1 = 0x0602;
    private const byte ButtonA = 0x80, HitSound = 0x20;
    private const byte Right = 1, Left = 2;

    // Stuck between two walls, a shell breaks after a while.
    private const int MostBounces = 12, ForgetAfter = 120;
    private readonly int[] _bounces = new int[Extras.Slots];
    private readonly int[] _lastBounce = new int[Extras.Slots];

    public Moves(Extras game)
    {
        var ram = game.Ram;
        var cpu = game.Cpu;

        if (game.Code.Has("Climbing"))
        {
            game.Hook("Climbing", () =>
            {
                if (game.On("gameplay/vine_drop") && (ram.Read(Pressed) & ButtonA) != 0)
                {
                    ram.Write(PlayerState, 0);
                    ram.Write(PlayerYVelocity, 0);
                    ram.Write(PlayerInAir, 1);
                    cpu.Return();
                }
            });
        }

        if (game.Code.Has("ShellWall", "ShellSlide"))
        {
            game.Hook("ShellWall", () =>
            {
                if (cpu.A == 0 || !game.On("gameplay/shell_bounce"))
                {
                    return;
                }

                _bounces[cpu.X] = game.Frame - _lastBounce[cpu.X] > ForgetAfter ? 1 : _bounces[cpu.X] + 1;
                _lastBounce[cpu.X] = game.Frame;

                if (_bounces[cpu.X] > MostBounces)
                {
                    return;
                }

                game.Set(Direction, cpu.X, (game.Get(Collision, cpu.X) & Right) != 0 ? Left : Right);
                ram.Write(SoundEffect1, HitSound);
                cpu.Jump(game.Code.Address("ShellSlide"));
            });
        }
    }
}
