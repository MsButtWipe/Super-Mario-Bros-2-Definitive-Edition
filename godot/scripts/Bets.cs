using System;

namespace Smb2Godot;

/// <summary>Bonus Chance with more than one coin at a time, as in Super Mario Advance.</summary>
public sealed class Bets
{
    private const ushort Coins = 0x062B, Pressed = 0xF5, SoundEffect1 = 0x0602;
    private const ushort LivesDigit = 0x06BD + 11; // of PLAYER 1UP
    private const byte ButtonA = 0x80, Up = 0x08, Down = 0x04;
    private const byte Digit = 0xD0, Blank = 0xFB, TickSound = 0x40, SureSound = 0x04;

    private readonly Extras _game;
    private int _bet = 1;
    private bool _asking;

    public Bets(Extras game)
    {
        _game = game;

        if (!game.Code.Has("BetStart", "BetWon", "BetShown", "WaitFrame"))
        {
            return;
        }

        game.Hook("BetStart", Ask);
        game.Hook("BetWon", () =>
        {
            if (game.Cpu.Y > 0)
            {
                game.Reach("slots");
            }

            game.Cpu.Y = (byte)Math.Min(game.Cpu.Y * _bet, 99);
        });
        game.Hook("BetShown", ShowLives);
    }

    /// <summary>The reels are about to start: first the player chooses how much to bet.</summary>
    private void Ask()
    {
        var ram = _game.Ram;
        int coins = ram.Read(Coins);

        if (!_asking)
        {
            _bet = 1;

            if (coins < 2 || !_game.On("gameplay/multi_bet"))
            {
                return;
            }

            _asking = true;
        }
        else
        {
            var pressed = ram.Read(Pressed);
            var step = _game.BetSteps + ((pressed & Up) != 0 ? 1 : 0) - ((pressed & Down) != 0 ? 1 : 0);
            _game.BetSteps = 0;

            if (step != 0)
            {
                _bet = (((_bet - 1 + step) % coins) + coins) % coins + 1;
                ram.Write(SoundEffect1, TickSound);
            }

            if ((pressed & ButtonA) != 0)
            {
                _asking = false;
                _game.Betting = null;
                ram.Write(SoundEffect1, SureSound);
                ram.Write(Coins, (byte)(coins - _bet + 1)); // the game takes the last one
                return;
            }
        }

        _game.Betting = (_bet, coins);
        _game.Cpu.RunFirst(_game.Code.Address("WaitFrame"));
    }

    /// <summary>The game has room for one digit; there is a blank in front of it.</summary>
    private void ShowLives()
    {
        int lives = _game.Cpu.Y;
        _game.Cpu.A = (byte)(Digit | (lives % 10));
        _game.Ram.Write(LivesDigit - 1, lives < 10 ? Blank : (byte)(Digit | (lives / 10)));
    }
}
