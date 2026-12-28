using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Smb2Godot;

/// <summary>One of the 35 places in a battle, for a player or the computer.</summary>
public sealed class Fighter
{
    public long Id; // who it is in the room
    public string Name = "";
    public bool Bot = true, Alive = true;
    public double Time = Battle.StartTime;
    public int Coins, Aim = Battle.Nobody, Place, Look;

    /// <summary>Where they are, or a level below 0 if nobody knows.</summary>
    public int Level = -1, Area, X, Y;

    // Who sent them something last, and when
    public int Blame = Battle.Nobody;
    public double Blamed, Seen;

    // The computer players: how good they are, how they aim, how many enemies wait for them, and the way through their level
    public double Skill, Pressure, OnLevel;
    public int Mode, Stage;
}

/// <summary>
/// Up to 35 players go through the same levels at the same time, each in their own
/// copy, against a clock that only goes up by defeating enemies. Those then come into
/// someone else's level. The last one standing wins. The same as in Super Mario Bros.
/// Definitive Edition, with the levels, enemies and items of this game.
/// Computer players take the places nobody else has. They only exist as numbers here.
/// Whoever hosts the room keeps track of everyone, and without a room that is this device.
/// </summary>
public sealed class Battle
{
    public const int Places = 35, Nobody = -1;
    public const double StartTime = 35, MaxTime = 400;
    public const int HurryTime = 15;
    private const int LevelBonus = 30, MushroomBonus = 15, LifeBonus = 15, KnockOutBonus = 15;
    private const int EnemyTime = 4, BossTime = 15, FarmedTime = 1, MaxCombo = 8;
    private const double ComboTime = 1; // defeats this close to each other count as one combo

    public const int ItemCost = 20;
    public enum Item { Mushroom, Star, Stopwatch, Pow }
    private static readonly int[] ItemChances = { 40, 15, 20, 25 };
    public const double RollTime = 1.2;

    /// <summary>Whom the own enemies go to.</summary>
    public enum Aiming { Random, LeastTime, MostCoins, Attackers, Someone }

    // The second part of 5-3 and 6-3 and the whole of 7-2 take too long to find the way.
    private static readonly int[] LeftOut = { 14, 17, 19 };

    // How fast the clock runs once so many seconds are over, and how much faster once so few are left
    private static readonly (int After, double Speed)[] FasterAfter = { (0, 1), (180, 1.25), (300, 1.5), (420, 2), (540, 3) };
    private static readonly (int Left, double More)[] FasterLeft = { (10, 0.25), (5, 0.5), (2, 0.5) };

    // How good the computer players are, from the worst to the best, for each strength
    private static readonly double[,] Skills = { { 0, 0.5 }, { 0.2, 0.8 }, { 0.5, 1 } };
    private const double BotStep = 0.5, SendTime = 0.5;
    private const double SilentAfter = 15; // someone who says nothing for so long is played by the computer from then on
    private const double BlameTime = 30;   // an enemy from longer ago has nothing to do with going out
    private const double FullAfter = 240;  // it gets fuller for four minutes
    private const int MaxWaiting = 60;
    private const double NoteLength = 2, BonusLength = 0.9;

    private const byte Ask = 1, Go = 2, Numbers = 3, Hit = 4, Out = 5, Gone = 6, End = 7;

    /// <summary>Where someone is gets sent in steps of so many pixels.</summary>
    public const int Spot = 4;
    private const int SpotLimit = 2000;

    private readonly GameSettings _settings;
    private readonly Online _net;
    private readonly Progress _progress;
    private readonly Random _random = new();
    private double _botWait, _sendWait, _lastDefeat, _noteUntil, _bonusUntil;
    private int _combo;

    public Battle(GameSettings settings, Online net, Progress progress)
    {
        (_settings, _net, _progress) = (settings, net, progress);
        net.Changed += RoomChanged;
        net.BattleHeard += Hear;
    }

    /// <summary>Whether this player waits in the room, and can be called into a match.</summary>
    public Func<bool> InLobby { get; init; }

    /// <summary>A match goes on, which can also be one that only the others still play.</summary>
    public bool Active { get; private set; }

    /// <summary>I am in it, or looking at how it ended.</summary>
    public bool Playing { get; private set; }
    public bool Alive { get; private set; }
    public bool Online { get; private set; }

    /// <summary>Whether this device keeps track of everyone.</summary>
    public bool InCharge { get; private set; } = true;

    public List<Fighter> Fighters { get; } = new();
    public int Me { get; private set; }
    private List<int> _order = new();
    private int _stage;

    /// <summary>The level this player is in.</summary>
    public int Level => _order[_stage % _order.Count];

    /// <summary>How long the match goes on, and what is left of this player's time.</summary>
    public double Clock { get; private set; }
    public double Time { get; private set; }
    public int Coins { get; private set; }
    public int KnockOuts { get; private set; }
    public int Defeated { get; private set; }

    /// <summary>How this player did, or 0 as long as nobody knows.</summary>
    public int Place { get; private set; }
    public int Winner { get; private set; } = Nobody;

    /// <summary>Enemies on their way here, and who sent them.</summary>
    public List<(int Kind, int From)> Incoming { get; } = new();

    /// <summary>Enemies that just left for someone else, and when.</summary>
    public List<(int Kind, double At)> Sent { get; } = new();

    public Aiming AimMode { get; private set; }
    private int _someone = Nobody;

    public double Rolling { get; private set; }
    public Item Rolled { get; private set; }

    public string Note => Clock < _noteUntil ? _note : "";
    private string _note = "";
    public string Bonus => Clock < _bonusUntil ? _bonus : "";
    private string _bonus = "";

    public event Action Changed;

    /// <summary>The level has to be started.</summary>
    public event Action Enter;

    /// <summary>This player is the last one standing.</summary>
    public event Action Won;
    public event Action KnockedOut; // somebody, by this player
    public event Action Aimed;
    public event Action<Item> ItemUsed;

    /// <summary>For tests, which let the computers play on when nobody else is left.</summary>
    public static bool WatchComputers { get; set; }

    /// <summary>For tests of winning: only so many computers play, and they have little time.</summary>
    public static int? Rivals { get; set; }

    // --- Starting ----------------------------------------------------------------

    private int Strength => _settings["battle/strength"];

    /// <summary>A new match for me, or for everyone in the room.</summary>
    public void Begin()
    {
        if (_net.InRoom && !_net.Hosting)
        {
            Send(Ask, _ => { });
            return;
        }

        var people = new List<(long Id, string Name)> { (_net.InRoom ? _net.OwnId : 0, _net.InRoom ? _net.OwnName : "") };

        if (_net.InRoom)
        {
            people.AddRange(_net.People.Take(Places - 1).Select(p => (p.Id, p.Other.Name)));
        }

        var seed = _random.Next();
        Send(Go, w =>
        {
            w.Write(seed);
            w.Write((byte)people.Count);

            foreach (var (id, name) in people)
            {
                w.Write(id);
                w.Write(name);
            }
        });
        Start(seed, people);
    }

    private void Start(int seed, List<(long Id, string Name)> people)
    {
        Online = _net.InRoom;
        InCharge = !Online || _net.Hosting;
        _order = LevelOrder(seed);
        Fighters.Clear();

        for (var i = 0; i < Places; i++)
        {
            var skill = Skills[Strength, 0] + ((Skills[Strength, 1] - Skills[Strength, 0]) * _random.NextDouble());
            var fighter = new Fighter { Name = $"CPU {i + 1}", Look = i % 4, Skill = skill, Mode = _random.Next(4) };

            if (i < people.Count)
            {
                (fighter.Id, fighter.Name, fighter.Bot) = (people[i].Id, people[i].Name, false);
            }

            if (fighter.Bot && Rivals is { } rivals)
            {
                (fighter.Alive, fighter.Time) = (i < people.Count + rivals, 8);
            }

            Fighters.Add(fighter);
        }

        Me = Online ? Fighters.FindIndex(f => !f.Bot && f.Id == _net.OwnId) : 0;
        Active = Me >= 0;

        if (!Active)
        {
            return;
        }

        (Clock, Time, Coins, KnockOuts, Defeated, Place, Winner, _stage) = (0, StartTime, 0, 0, 0, 0, Nobody, 0);
        (_combo, _lastDefeat, _noteUntil, _bonusUntil, Rolling, _botWait, _sendWait) = (0, -100, 0, 0, 0, 0, 0);
        (AimMode, _someone) = (Aiming.Random, Nobody);
        Incoming.Clear();
        Sent.Clear();
        Playing = Alive = true;
        Changed?.Invoke();
        Enter?.Invoke();
    }

    /// <summary>The levels in the same order for everyone. They get harder, and after that it's anything.</summary>
    public static List<int> LevelOrder(int seed)
    {
        var random = new Random(seed);
        var order = new List<int> { 0, 1 };
        var pools = new[] { new List<int>(), new List<int>(), new List<int>() };

        for (var level = 2; level < Levels.Count; level++)
        {
            if (Array.IndexOf(LeftOut, level) < 0)
            {
                pools[level < 6 ? 0 : level < 15 ? 1 : 2].Add(level);
            }
        }

        List<int> Mixed(IEnumerable<int> levels) => levels.Select(l => (l, random.Next())).OrderBy(l => l.Item2).Select(l => l.l).ToList();

        foreach (var pool in pools)
        {
            order.AddRange(Mixed(pool).Take(4));
        }

        for (var i = 0; i < 3; i++)
        {
            order.AddRange(Mixed(pools.SelectMany(p => p)));
        }

        return order;
    }

    /// <summary>The end of a level, or a warp zone.</summary>
    public void LevelFinished()
    {
        if (Alive)
        {
            AddTime(LevelBonus);
            _stage++;
        }
    }

    // --- Leaving -------------------------------------------------------------------

    /// <summary>The match of the others goes on without me. Without anyone else, it's over.</summary>
    public void Leave()
    {
        if (!Playing)
        {
            return;
        }

        var wasAlive = Alive;
        Playing = Alive = false;
        Incoming.Clear();

        if (!Online)
        {
            Active = false;
        }
        else if (InCharge)
        {
            if (wasAlive)
            {
                HandOver(Me);
            }
        }
        else
        {
            Send(Gone, _ => { });
        }

        Changed?.Invoke();
    }

    /// <summary>The computer plays on in this place.</summary>
    private void HandOver(int who)
    {
        Fighters[who].Bot = true;
        Fighters[who].Id = 0;
        LookForWinner();
    }

    private void RoomChanged()
    {
        if (!Active || !Online)
        {
            return;
        }

        if (!_net.InRoom)
        {
            // Whoever kept track of us is gone, so everyone goes on alone.
            Online = false;
            InCharge = true;

            for (var i = 0; i < Places; i++)
            {
                if (i != Me)
                {
                    HandOver(i);
                }
            }

            Active = Playing;
        }
        else if (InCharge)
        {
            for (var i = 0; i < Places; i++)
            {
                if (i != Me && !Fighters[i].Bot && !_net.People.Any(p => p.Id == Fighters[i].Id))
                {
                    HandOver(i);
                }
            }
        }
    }

    // --- The clock -------------------------------------------------------------------

    public int Left => Fighters.Count(f => f.Alive);

    public static double ClockSpeed(double seconds, int left)
    {
        var speed = FasterAfter.Last(f => seconds >= f.After).Speed;
        return speed + FasterLeft.Where(f => left <= f.Left).Sum(f => f.More);
    }

    /// <summary>How full the levels get with the enemies of others, from 0 to 1.</summary>
    public double Fullness => Math.Clamp(Clock / FullAfter, 0, 1);

    private void AddTime(int seconds)
    {
        if (Alive)
        {
            Time = Math.Min(Time + seconds, MaxTime);
            (_bonus, _bonusUntil) = ($"+{seconds}", Clock + BonusLength);
        }
    }

    public void Say(string text) => (_note, _noteUntil) = (text, Clock + NoteLength);

    public void MushroomTaken() => AddTime(MushroomBonus);
    public void LifeTaken() => AddTime(LifeBonus);
    public void Take(int coins) => Coins = Alive ? Math.Min(Coins + coins, 999) : Coins;

    /// <summary>
    /// Called with every picture. The time of this player only runs while the level
    /// can be played, but alone everyone waits for a menu, and the others online don't.
    /// </summary>
    public void Tick(double delta, bool inLevel, bool paused)
    {
        if (!Active || (paused && !Online))
        {
            return;
        }

        if (Winner == Nobody)
        {
            Run(delta);
        }

        if (!Playing || !Alive || !inLevel)
        {
            return;
        }

        Time = Math.Max(0, Time - (delta * ClockSpeed(Clock, Left)));

        if (Rolling > 0 && !paused && (Rolling -= delta) <= 0)
        {
            ItemUsed?.Invoke(Rolled);
        }
    }

    private void Run(double delta)
    {
        Clock += delta;
        Sent.RemoveAll(s => Clock - s.At > 0.4);

        if (InCharge)
        {
            _botWait += delta;

            while (_botWait >= BotStep && Winner == Nobody)
            {
                _botWait -= BotStep;
                StepBots(BotStep);
            }
        }

        if (Alive)
        {
            var mine = Fighters[Me];
            (mine.Time, mine.Coins, mine.Aim, mine.Look) = (Time, Coins, Target(), _settings["battle/character"]);
        }

        _sendWait -= delta;

        if (Online && _sendWait <= 0)
        {
            _sendWait = SendTime;

            if (InCharge)
            {
                for (var i = 0; i < Places; i++)
                {
                    if (i != Me && !Fighters[i].Bot && Fighters[i].Alive && Clock - Fighters[i].Seen > SilentAfter)
                    {
                        HandOver(i);
                    }
                }

                Send(Numbers, w => Fighters.ForEach(f => Write(w, f)), reliable: false);
            }
            else if (Alive)
            {
                Send(Numbers, w => Write(w, Fighters[Me]), reliable: false);
            }
        }
    }

    /// <summary>Where this player is.</summary>
    public void StandsAt(int level, int area, int x, int y)
    {
        var mine = Fighters[Me];
        (mine.Level, mine.Area, mine.X, mine.Y) = (level, area, x, y);
    }

    // --- Going out ---------------------------------------------------------------------

    /// <summary>This player's character just lost its life.</summary>
    public void IAmOut()
    {
        if (!Alive)
        {
            return;
        }

        Alive = false;
        Incoming.Clear();
        Fighters[Me].Time = 0;

        if (InCharge)
        {
            GoesOut(Me);
        }
        else
        {
            Send(Out, _ => { });
        }
    }

    /// <summary>Someone went out, which only the device in charge decides.</summary>
    private void GoesOut(int who)
    {
        if (Winner != Nobody || !Fighters[who].Alive)
        {
            return;
        }

        var place = Left;
        var by = Clock - Fighters[who].Blamed < BlameTime ? Fighters[who].Blame : Nobody;
        by = by != Nobody && Fighters[by].Alive && by != who ? by : Nobody;
        Send(Out, w => { w.Write((byte)who); w.Write((byte)place); w.Write((sbyte)by); });
        WentOut(who, place, by);
        LookForWinner();
    }

    private void LookForWinner()
    {
        if (Winner != Nobody || !InCharge)
        {
            return;
        }

        var left = Enumerable.Range(0, Places).Where(i => Fighters[i].Alive).ToList();

        if (left.Count > 1 && !WatchComputers && left.All(i => Fighters[i].Bot))
        {
            // Nobody is there to watch the computer play against itself.
            left = left.OrderByDescending(i => Fighters[i].Time).Take(1).ToList();
        }

        if (left.Count == 1)
        {
            Send(End, w => w.Write((byte)left[0]));
            Wins(left[0]);
        }
    }

    private void WentOut(int who, int place, int by)
    {
        var fighter = Fighters[who];
        (fighter.Alive, fighter.Place) = (false, place);

        if (who == Me)
        {
            Place = place;
            Alive = false;
        }

        if (by == Me && Alive)
        {
            KnockOuts++;
            Take(fighter.Coins);
            AddTime(KnockOutBonus);
            Say(Language.T(NameOf(who) + " IS OUT!"));
            KnockedOut?.Invoke();
        }
        else if (by != Nobody && Fighters[by].Bot)
        {
            Fighters[by].Coins += fighter.Coins;
            Fighters[by].Time = Math.Min(Fighters[by].Time + KnockOutBonus, MaxTime);
        }

        if (who == _someone)
        {
            (AimMode, _someone) = (Aiming.Random, Nobody);
        }

        Changed?.Invoke();
    }

    private void Wins(int who)
    {
        Winner = who;
        Fighters[who].Place = 1;

        if (who == Me && Playing && Alive)
        {
            Place = 1;
            Alive = false;
            Won?.Invoke();
        }

        if (!Playing)
        {
            Active = false;
        }

        Changed?.Invoke();
    }

    public string NameOf(int who) => who < 0 || who >= Fighters.Count ? "?" : Fighters[who].Name != "" ? Fighters[who].Name : Language.T("YOU");

    // --- Defeating enemies ---------------------------------------------------------------

    /// <summary>
    /// This player beat an enemy. What someone sent doesn't go any further, and neither
    /// do those that never end, such as the ones out of a jar.
    /// </summary>
    public void Beat(int kind, bool boss, bool sent, bool endless)
    {
        if (!Alive)
        {
            return;
        }

        Defeated++;
        _combo = Clock - _lastDefeat < ComboTime ? Math.Min(_combo + 1, MaxCombo) : 0;
        _lastDefeat = Clock;
        AddTime((endless ? FarmedTime : boss ? BossTime : EnemyTime) + _combo);
        Take(1);

        if (kind >= 0 && !sent && !endless)
        {
            Attack(Me, Target(), kind);
        }
    }

    private void Attack(int from, int to, int kind)
    {
        if (to == Nobody || to == from || !Fighters[to].Alive)
        {
            return;
        }

        if (from == Me)
        {
            Sent.Add((kind, Clock));
        }

        if (!InCharge)
        {
            Send(Hit, w => { w.Write((byte)to); w.Write((byte)kind); });
            return;
        }

        (Fighters[to].Blame, Fighters[to].Blamed) = (from, Clock);

        if (to == Me)
        {
            Arrives(from, kind);
        }
        else if (Fighters[to].Bot)
        {
            Fighters[to].Pressure += kind == BattleField.Boss ? 5 : 1;
        }
        else
        {
            Send(Hit, w => { w.Write((byte)from); w.Write((byte)kind); }, Fighters[to].Id);
        }
    }

    private void Arrives(int from, int kind)
    {
        if (Alive)
        {
            Incoming.Add((kind, from));

            if (Incoming.Count > MaxWaiting)
            {
                Incoming.RemoveAt(0);
            }
        }
    }

    // --- Whom the enemies go to ------------------------------------------------------------

    /// <summary>Whom my enemies go to now.</summary>
    public int Target() => AimMode == Aiming.Someone && _someone != Nobody && Fighters[_someone].Alive ? _someone : PickFor(Me, AimMode);

    private int PickFor(int who, Aiming mode)
    {
        var choices = Enumerable.Range(0, Places).Where(i => i != who && Fighters[i].Alive).ToList();

        if (choices.Count == 0)
        {
            return Nobody;
        }

        switch (mode)
        {
            case Aiming.LeastTime:
                return choices.MinBy(i => Fighters[i].Time);

            case Aiming.MostCoins:
                return choices.MaxBy(i => Fighters[i].Coins);

            case Aiming.Attackers when choices.Where(i => Fighters[i].Aim == who).ToList() is { Count: > 0 } attackers:
                choices = attackers;
                break;
        }

        // The same one for a few seconds, so that it can be seen.
        return choices[(int)((uint)unchecked((who * 7919) + ((int)(Clock / 3) * 104729)) % choices.Count)];
    }

    public void SetAim(Aiming mode)
    {
        (AimMode, _someone) = (mode, Nobody);
        Aimed?.Invoke();
    }

    public void NextAim() => SetAim(AimMode >= Aiming.Attackers ? Aiming.Random : AimMode + 1);

    public void Choose(int who)
    {
        if (who != Me && Fighters[who].Alive)
        {
            (AimMode, _someone) = (Aiming.Someone, who);
            Aimed?.Invoke();
        }
    }

    public void StepSomeone(int step)
    {
        var who = _someone != Nobody ? _someone : Target();

        for (var i = 0; who != Nobody && i < Places; i++)
        {
            who = (who + step + Places) % Places;

            if (who != Me && Fighters[who].Alive)
            {
                Choose(who);
                return;
            }
        }
    }

    // --- Items -------------------------------------------------------------------------------

    public bool CanBuy => Alive && Rolling <= 0 && Coins >= ItemCost;

    public bool BuyItem()
    {
        if (!CanBuy)
        {
            return false;
        }

        Coins -= ItemCost;
        Rolling = RollTime;
        var number = _random.Next(ItemChances.Sum());
        Rolled = Item.Mushroom;

        while (number >= ItemChances[(int)Rolled])
        {
            number -= ItemChances[(int)Rolled++];
        }

        return true;
    }

    // --- The computer players ----------------------------------------------------------------

    private void StepBots(double delta)
    {
        var speed = ClockSpeed(Clock, Left);
        double Between(double from, double to, double at) => from + ((to - from) * at);
        bool Happens(double chance) => _random.NextDouble() < chance;

        for (var i = 0; i < Places && Winner == Nobody; i++)
        {
            var bot = Fighters[i];

            if (!bot.Bot || !bot.Alive)
            {
                continue;
            }

            bot.Time -= delta * speed;

            if (Happens(delta * Between(0.38, 0.85, bot.Skill)))
            {
                bot.Time += 1 + (int)(_random.NextDouble() * _random.NextDouble() * 3);
                bot.Aim = PickFor(i, (Aiming)bot.Mode);
                Attack(i, bot.Aim, RandomKind());
            }

            if (bot.Pressure > 0 && Happens(delta * Between(0.5, 1.2, bot.Skill)))
            {
                bot.Pressure = Math.Max(0, bot.Pressure - 1);
                bot.Time++;
            }

            var needed = LevelRoute.Of(StageOf(bot)).Time * Between(1.9, 1.2, bot.Skill);
            bot.OnLevel += delta;

            if (bot.OnLevel > needed)
            {
                bot.OnLevel = 0;
                bot.Stage++;
                bot.Time += LevelBonus / 2;
            }

            var level = StageOf(bot);
            var spot = LevelRoute.Of(level).At(bot.OnLevel / Between(1.9, 1.2, bot.Skill));
            (bot.Level, bot.Area, bot.X, bot.Y) = (level, spot.Area, (int)spot.X, (int)spot.Y);

            if (Happens(delta * 0.5) && ++bot.Coins > ItemCost + 10)
            {
                bot.Coins -= ItemCost;
                bot.Time += _random.Next(16);
            }

            if (Happens(delta * 0.02))
            {
                bot.Mode = _random.Next(4);
            }

            bot.Time = Math.Min(bot.Time, MaxTime);
            var danger = (Between(0.004, 0.0006, bot.Skill) * (1 + (Clock / 240))) + (Math.Min(bot.Pressure, 25) * Between(0.0008, 0.0002, bot.Skill));

            if (bot.Time <= 0 || Happens(delta * danger * (Clock < 20 ? 0.2 : 1)))
            {
                GoesOut(i);
            }
        }
    }

    private int StageOf(Fighter bot) => _order[bot.Stage % _order.Count];

    /// <summary>What is met most often, and more of the dangerous ones later.</summary>
    private int RandomKind()
    {
        var hard = Math.Clamp(Clock / 480, 0, 1);
        return _random.NextDouble() switch
        {
            var chance when chance < 0.02 + (0.05 * hard) => BattleField.Boss,
            var chance when chance < 0.12 + (0.45 * hard) => _random.Next(BattleField.Boss),
            _ => _random.Next(4) % 3,
        };
    }

    // --- With others ----------------------------------------------------------------------------

    private void Send(byte kind, Action<BinaryWriter> write, long to = 0, bool reliable = true)
    {
        if (_net.Connected)
        {
            _net.SendBattle(to, w =>
            {
                w.Write(kind);
                write(w);
            }, reliable);
        }
    }

    private static void Write(BinaryWriter to, Fighter fighter)
    {
        to.Write((short)(fighter.Alive ? Math.Ceiling(fighter.Time) : -1));
        to.Write((short)fighter.Coins);
        to.Write((sbyte)fighter.Aim);
        to.Write((sbyte)fighter.Level);
        to.Write((byte)((fighter.Area << 4) | fighter.Look));
        to.Write((short)Math.Clamp(fighter.X / Spot, -SpotLimit, SpotLimit));
        to.Write((short)Math.Clamp(fighter.Y / Spot, -SpotLimit, SpotLimit));
    }

    /// <summary>What someone else's game says, so nothing about it is certain.</summary>
    private static void Read(BinaryReader from, Fighter fighter)
    {
        var (time, coins, aim, level, place) = (from.ReadInt16(), from.ReadInt16(), from.ReadSByte(), from.ReadSByte(), from.ReadByte());
        var (x, y) = (from.ReadInt16(), from.ReadInt16());

        if (fighter == null || !fighter.Alive)
        {
            return;
        }

        fighter.Time = Math.Clamp((int)time, 0, (int)MaxTime);
        fighter.Coins = Math.Clamp((int)coins, 0, 999);
        fighter.Aim = Math.Clamp((int)aim, Nobody, Places - 1);
        fighter.Look = place & 3;

        if (level is >= 0 and <= Levels.Last && place >> 4 < 10)
        {
            (fighter.Level, fighter.Area) = (level, place >> 4);
            (fighter.X, fighter.Y) = (Math.Clamp((int)x, -SpotLimit, SpotLimit) * Spot, Math.Clamp((int)y, -SpotLimit, SpotLimit) * Spot);
        }
    }

    private void Hear(long id, BinaryReader reader)
    {
        var kind = reader.ReadByte();

        if (_net.Hosting)
        {
            HearPlayer(id, kind, reader);
        }
        else if (id == Smb2Godot.Online.HostId)
        {
            HearHost(kind, reader);
        }
    }

    private void HearPlayer(long id, byte kind, BinaryReader reader)
    {
        if (kind == Ask)
        {
            if (_net.OthersPick && InLobby() && (!Active || Winner != Nobody))
            {
                Begin();
            }

            return;
        }

        var who = Fighters.FindIndex(f => !f.Bot && f.Id == id);

        if (!Active || !InCharge || !Online || Winner != Nobody || who < 0 || !Fighters[who].Alive)
        {
            return;
        }

        Fighters[who].Seen = Clock;

        switch (kind)
        {
            case Numbers:
                Read(reader, Fighters[who]);
                break;

            case Hit:
                var (to, what) = (reader.ReadByte(), reader.ReadByte());

                if (to < Places && what <= BattleField.Boss)
                {
                    Attack(who, to, what);
                }

                break;

            case Out:
                GoesOut(who);
                break;

            case Gone:
                HandOver(who);
                break;
        }
    }

    private void HearHost(byte kind, BinaryReader reader)
    {
        if (kind == Go)
        {
            var seed = reader.ReadInt32();
            var count = reader.ReadByte();

            if (seed < 0 || count is 0 or > Places)
            {
                return;
            }

            var people = new List<(long, string)>();

            for (var i = 0; i < count; i++)
            {
                people.Add((reader.ReadInt64(), Smb2Godot.Online.Clean(reader.ReadString(), Smb2Godot.Online.NameLength)));
            }

            // Whoever is in the middle of something else is left alone, and the computer plays for them.
            if (Playing ? !Alive : InLobby())
            {
                Start(seed, people);
            }

            return;
        }

        if (!Active || !Online)
        {
            return;
        }

        switch (kind)
        {
            case Numbers:
                for (var i = 0; i < Places; i++)
                {
                    Read(reader, i == Me ? null : Fighters[i]);
                }

                break;

            case Hit:
                var (from, what) = (reader.ReadByte(), reader.ReadByte());

                if (from < Places && what <= BattleField.Boss)
                {
                    Arrives(from, what);
                }

                break;

            case Out:
                var (who, place, by) = (reader.ReadByte(), reader.ReadByte(), reader.ReadSByte());

                if (who < Places && place is >= 1 and <= Places && by is >= Nobody and < Places)
                {
                    WentOut(who, place, by);
                }

                break;

            case End:
                if (reader.ReadByte() is < Places and var winner)
                {
                    Wins(winner);
                }

                break;
        }
    }

    // --- What is kept ----------------------------------------------------------------------------

    public (int Matches, int Wins, int Best, int KnockOuts) Records
        => (_progress.Get("battle/matches"), _progress.Get("battle/wins"), _progress.Get("battle/best"), _progress.Get("battle/knock_outs"));

    /// <summary>Once for every match, when the result is shown.</summary>
    public void Remember()
    {
        var (matches, wins, best, knockOuts) = Records;
        _progress.Set(("battle/matches", matches + 1), ("battle/wins", wins + (Place == 1 ? 1 : 0)),
            ("battle/best", Place > 0 && (best == 0 || Place < best) ? Place : best), ("battle/knock_outs", knockOuts + KnockOuts));
    }
}
