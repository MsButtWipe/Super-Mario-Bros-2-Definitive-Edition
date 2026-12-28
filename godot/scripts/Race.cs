using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Smb2Godot;

/// <summary>Someone in a race, or a computer player.</summary>
public sealed class Racer
{
    public long Id;            // who it is in the room, or which player on this device
    public string Name = "";
    public int Look;           // the character
    public bool Bot, Gone;
    public double Finish = -1; // when they were there, or below 0
    public double Progress;    // from 0 to 1
    public readonly List<(double At, double Done)> Plan = new();
}

/// <summary>
/// Races through any level, against the computer and other players, up to eight
/// in all, as in Super Mario Bros. Definitive Edition. Alone and online everyone
/// goes through their own copy of the level. Several players on one device share
/// it, and the first one at the end wins. The computer players follow the ways in
/// LevelRoute. How fast they are only depends on the seed, so every device knows it.
/// </summary>
public sealed class Race
{
    public const int Most = 8, Options = 4, Nobody = -1;

    /// <summary>Who chooses the level: whoever starts the race, everyone out of four, or everyone out of all of them.</summary>
    public const int HostPicks = 0, Vote = 1, AllPick = 2;

    private const double VoteTime = 20, PickTime = 60, DrawnTime = 2.5;
    private const double LastCallTime = 30; // once someone has finished online, the others have this long
    private const double CountTime = 3, GoTime = 0.8, NoteTime = 2.5;

    // Compared with a perfect run, from the slowest to the fastest, for each strength
    private static readonly double[,] Paces = { { 0.42, 0.58 }, { 0.56, 0.74 }, { 0.72, 0.92 } };

    // How often they make a mistake, once in so many seconds
    private static readonly double[] Mistakes = { 9, 14, 24 };

    private const byte VoteBegins = 1, Stopped = 2, Go = 3, Finished = 4, Left = 5, End = 6, Picked = 7;

    /// <summary>What everyone has to know to start with the same racers.</summary>
    private sealed record Start(int Seed, (long Id, string Name, int Look)[] People, int Bots, int Strength);

    private readonly GameSettings _settings;
    private readonly Online _net;
    private readonly Random _random = new();
    private Start _start;
    private double _drawn; // until the race begins, once a level was drawn

    public Race(GameSettings settings, Online net)
    {
        (_settings, _net) = (settings, net);
        net.RaceHeard += Hear;
        net.Changed += RoomChanged;
    }

    /// <summary>A race goes on, which can also be one that only the others still run.</summary>
    public bool Active { get; private set; }

    /// <summary>I am in it, or looking at how it ended.</summary>
    public bool Playing { get; private set; }
    public bool Online { get; private set; }
    public bool InCharge { get; private set; } = true;

    /// <summary>Several players share this device.</summary>
    public bool Shared => Devices != null;

    /// <summary>What each player on this device holds, or null for one player.</summary>
    public string[] Devices { get; set; }

    /// <summary>Which character each of them has.</summary>
    public int[] Cast { get; } = { 0, 3, 2, 1, 0, 3, 2, 1 };

    public bool Voting { get; private set; }

    /// <summary>The four levels to vote for, or none if everyone picks out of all of them.</summary>
    public List<int> Choices { get; private set; } = new();
    public Dictionary<int, int> Picks { get; } = new();

    /// <summary>Who still has to choose on this device.</summary>
    public List<int> Voters { get; } = new();
    public double? VoteLeft { get; private set; }

    public int Level { get; private set; }

    /// <summary>Whose choice the level was. With Most, it was a vote.</summary>
    public int ChosenBy { get; private set; } = Nobody;
    public List<Racer> Racers { get; } = new();
    public int Me { get; private set; }
    public double Clock { get; private set; }

    /// <summary>The seconds until it begins, or below 0 for a moment after that.</summary>
    public double Count { get; private set; } = -GoTime;
    public bool Started { get; private set; }
    public bool Over { get; private set; }

    /// <summary>Computer players who weren't there by then only count with how far they were.</summary>
    public double EndClock { get; private set; } = double.PositiveInfinity;
    public double? LastCall { get; private set; }

    // For as long as the same ones go on racing
    private readonly Dictionary<string, int> _wins = new();

    /// <summary>How often someone was first.</summary>
    public int WinsOf(int who) => _wins.GetValueOrDefault(Known(who));

    /// <summary>Two players online can have the same name.</summary>
    private string Known(int who) => $"{NameOf(who)}#{(Racers[who].Bot ? 0 : Racers[who].Id)}";

    public string Note { get; private set; } = "";
    private double _noteTime;

    /// <summary>Everybody waits for the start.</summary>
    public bool Waits => Playing && !Started;

    public event Action VoteBegan, VoteChanged, VoteStopped, Drawn, Changed;

    /// <summary>The level has to be started, or stopped because time is up.</summary>
    public event Action Enter, TimeUp;

    // --- Settings ------------------------------------------------------------

    public int Strength => _settings["race/strength"];
    public int People => Now().Length;
    public int Bots => Math.Clamp(_settings["race/bots"], 0, Most - People);

    private (long Id, string Name, int Look)[] Now()
    {
        if (Shared)
        {
            return Devices.Select((_, i) => ((long)i, "", Cast[i])).ToArray();
        }

        var found = new List<(long, string, int)> { (_net.InRoom ? _net.OwnId : 0, _net.InRoom ? _net.OwnName : "", _settings["race/character"]) };

        if (_net.InRoom)
        {
            // Whoever is in the middle of the story is left alone.
            found.AddRange(_net.People.Where(p => p.Other.Look.Place == 0 || Racers.Exists(r => Active && Online && r.Id == p.Id && !r.Gone))
                .Take(Most - 1).Select(p => (p.Id, p.Other.Name, 0)));
        }

        return found.ToArray();
    }

    // --- Choosing the level ----------------------------------------------------

    public void Begin()
    {
        if (_net.InRoom && !_net.Hosting)
        {
            return;
        }

        var people = Now();
        var start = new Start(_random.Next(), people, Bots, Strength);
        var choice = _settings["race/choice"];

        if (choice == HostPicks)
        {
            Launch(start, Math.Clamp(_settings["race/level"], 0, Levels.Last), Nobody);
            return;
        }

        var levels = Enumerable.Range(0, Levels.Count).OrderBy(_ => _random.Next()).Take(choice == Vote ? Options : 0).ToList();
        var seconds = !_net.InRoom ? 0 : choice == Vote ? VoteTime : PickTime;
        Send(VoteBegins, w =>
        {
            Write(w, start);
            w.Write((byte)levels.Count);
            levels.ForEach(l => w.Write((byte)l));
            w.Write((float)seconds);
        });
        OpenVote(start, levels, seconds);
    }

    private void OpenVote(Start start, List<int> levels, double seconds)
    {
        SetUp(start);
        Voting = true;
        Choices = levels;
        VoteLeft = seconds > 0 ? seconds : null;
        Picks.Clear();
        Voters.Clear();
        Voters.AddRange(Enumerable.Range(0, Racers.Count).Where(i => !Racers[i].Bot && (Shared || !Online || i == Me)));
        VoteBegan?.Invoke();
    }

    public void Pick(int level)
    {
        if (!Voting || Voters.Count == 0)
        {
            return;
        }

        Picks[Voters[0]] = level;
        Voters.RemoveAt(0);

        if (InCharge)
        {
            CountVotes();
        }
        else
        {
            Send(Picked, w => w.Write((byte)level));
        }

        if (Voting)
        {
            VoteChanged?.Invoke();
        }
    }

    private void CountVotes()
    {
        if (Voting && InCharge && Enumerable.Range(0, Racers.Count).All(i => Racers[i].Bot || Racers[i].Gone || Picks.ContainsKey(i)))
        {
            Decide();
        }
    }

    private void Decide()
    {
        int Any() => Choices.Count > 0 ? Choices[_random.Next(Choices.Count)] : _random.Next(Levels.Count);

        for (var i = 0; i < Racers.Count; i++)
        {
            if (Racers[i].Bot)
            {
                Picks[i] = Any();
            }
        }

        // Whoever left meanwhile isn't in it any more.
        var start = _start with { Seed = _random.Next(), People = _start.People.Where((_, i) => !Racers[i].Gone).ToArray() };

        if (Picks.Count == 0)
        {
            Launch(start, Any(), Nobody);
        }
        else if (Choices.Count == 0)
        {
            // Everyone's choice has the same chance.
            var who = Picks.Keys.ElementAt(_random.Next(Picks.Count));
            Launch(start, Picks[who], who - Racers.Take(who).Count(r => r.Gone));
        }
        else
        {
            var votes = Picks.Values.GroupBy(l => l).ToList();
            var best = votes.Where(v => v.Count() == votes.Max(o => o.Count())).ToList();
            Launch(start, best[_random.Next(best.Count)].Key, Most);
        }
    }

    /// <summary>The host changed their mind before it began.</summary>
    public void StopVote()
    {
        if (!Voting)
        {
            return;
        }

        Voting = false;

        if (InCharge && Online)
        {
            Send(Stopped, _ => { });
        }

        Active = Playing;
    }

    // --- Starting --------------------------------------------------------------

    private void Launch(Start start, int level, int by)
    {
        Send(Go, w =>
        {
            Write(w, start);
            w.Write((byte)level);
            w.Write((sbyte)by);
        });
        Run(start, level, by);
    }

    private void Run(Start start, int level, int by)
    {
        SetUp(start);
        Voting = false;
        (Level, ChosenBy) = (level, by);
        var route = LevelRoute.Of(level);

        for (var i = 0; i < Racers.Count; i++)
        {
            if (Racers[i].Bot)
            {
                PlanRun(Racers[i], new Random(unchecked((start.Seed * 31) + (i * 7919) + level)), route, start.Strength);
            }
        }

        if (Me < 0)
        {
            return;
        }

        Playing = true;

        if (by != Nobody)
        {
            _drawn = DrawnTime;
            Drawn?.Invoke();
        }
        else
        {
            Enter?.Invoke();
        }
    }

    private void SetUp(Start start)
    {
        _start = start;
        Online = _net.InRoom && !Shared;
        InCharge = !Online || _net.Hosting;
        Racers.Clear();
        Racers.AddRange(start.People.Select(p => new Racer { Id = p.Id, Name = p.Name, Look = p.Look }));
        Racers.AddRange(Enumerable.Range(0, start.Bots).Select(i => new Racer { Id = Nobody, Name = "CPU " + (i + 1), Look = ((start.Seed / 7) + i) % 4, Bot = true }));
        Me = Online ? Racers.FindIndex(r => r.Id == _net.OwnId) : 0;
        Active = true;
        Playing = Started = Over = false;
        Clock = _drawn = 0;
        Count = CountTime;
        EndClock = double.PositiveInfinity;
        LastCall = null;
        Note = "";
    }

    /// <summary>When a computer player is how far, from the start to the end.</summary>
    private static void PlanRun(Racer racer, Random random, LevelRoute route, int strength)
    {
        double Between(double from, double to) => from + ((to - from) * random.NextDouble());

        var pace = Between(Paces[strength, 0], Paces[strength, 1]);
        var at = Between(0.1, 0.5);
        var done = 0.0;
        racer.Plan.Add((0, 0));
        racer.Plan.Add((at, 0));

        while (done < route.Time)
        {
            var part = Math.Min(Between(1.5, 4), route.Time - done);
            done += part;
            at += part / (pace * Between(0.88, 1.12));
            racer.Plan.Add((at, done));

            if (done < route.Time - 1 && random.NextDouble() < part / Mistakes[strength])
            {
                at += Between(0.6, 2.4);
                racer.Plan.Add((at, done));
            }
        }

        racer.Finish = at;
    }

    /// <summary>How far along the way a computer player is, in seconds of a perfect run.</summary>
    public static double RunOf(Racer racer, double now)
    {
        for (var i = 1; i < racer.Plan.Count; i++)
        {
            if (now < racer.Plan[i].At)
            {
                var (from, to) = (racer.Plan[i - 1], racer.Plan[i]);
                return from.Done + ((to.Done - from.Done) * (now - from.At) / Math.Max(to.At - from.At, 0.001));
            }
        }

        return racer.Plan[^1].Done;
    }

    // --- Ending ----------------------------------------------------------------

    public void Leave()
    {
        _drawn = 0;

        if (Voting && !InCharge)
        {
            Send(Left, w => w.Write((byte)0));
            Voting = Active = false;
            return;
        }

        StopVote();

        if (!Playing)
        {
            return;
        }

        Playing = false;

        if (!Online)
        {
            Active = false;
        }
        else if (InCharge)
        {
            IsGone(Me);
        }
        else
        {
            Send(Left, w => w.Write((byte)0));
        }
    }

    private void IsGone(int who)
    {
        if (who < 0 || who >= Racers.Count || Racers[who].Gone)
        {
            return;
        }

        Racers[who].Gone = true;

        if (InCharge)
        {
            Send(Left, w => w.Write((byte)who));
            CountVotes();
            LookIfOver();
        }

        Changed?.Invoke();
    }

    private void RoomChanged()
    {
        if (!Active || !Online)
        {
            return;
        }

        if (!_net.InRoom)
        {
            // Whoever kept track of everyone is gone, so everyone goes on alone.
            Online = false;
            InCharge = true;

            for (var i = 0; i < Racers.Count; i++)
            {
                Racers[i].Gone |= i != Me && !Racers[i].Bot;
            }

            if (Voting)
            {
                Voting = false;
                VoteStopped?.Invoke();
            }

            if (!Playing)
            {
                Active = false;
            }
            else if (Started && Racers[Me].Finish >= 0)
            {
                LookIfOver();
            }

            Changed?.Invoke();
        }
        else if (InCharge)
        {
            for (var i = 0; i < Racers.Count; i++)
            {
                if (i != Me && !Racers[i].Bot && !_net.People.Any(p => p.Id == Racers[i].Id))
                {
                    IsGone(i);
                }
            }
        }
    }

    /// <summary>One of the players here reached the end of the level.</summary>
    public void Reached(int player)
    {
        var who = Shared ? player : Me;

        if (!Playing || Over || Racers[who].Finish >= 0)
        {
            return;
        }

        IsThere(who, Clock);

        if (Shared)
        {
            EndClock = Clock;
            Finish();
        }
        else if (InCharge)
        {
            LookIfOver();
        }
        else
        {
            Send(Finished, w => { w.Write((byte)0); w.Write((float)Clock); });
        }
    }

    private void IsThere(int who, double at)
    {
        Racers[who].Finish = at;
        Racers[who].Progress = 1;

        if (Online && InCharge)
        {
            Send(Finished, w => { w.Write((byte)who); w.Write((float)at); });
            LastCall ??= LastCallTime;
        }

        if (who != Me && Playing && !Shared)
        {
            (Note, _noteTime) = (Language.T(NameOf(who) + " IS THERE"), NoteTime);
        }

        Changed?.Invoke();
    }

    private void LookIfOver()
    {
        if (!Over && InCharge && !Voting && Racers.All(r => r.Bot || r.Gone || r.Finish >= 0))
        {
            Send(End, w => w.Write(-1f));
            Finish();
        }
    }

    private void Finish()
    {
        if (Over)
        {
            return;
        }

        Over = true;
        LastCall = null;
        var first = Known(Order()[0]);
        _wins[first] = _wins.GetValueOrDefault(first) + 1;

        if (!Playing)
        {
            Active = false;
        }
        else if (Racers[Me].Finish < 0 && !Shared)
        {
            TimeUp?.Invoke();
        }

        Changed?.Invoke();
    }

    // --- Who is where ----------------------------------------------------------

    public string NameOf(int who) => who < 0 || who >= Racers.Count ? "?"
        : Racers[who].Name != "" ? Racers[who].Name : Language.T(Shared ? $"PLAYER {who + 1}" : "YOU");

    /// <summary>Whether someone is there already, by the clock that counts.</summary>
    public bool IsThere(Racer racer) => racer.Finish >= 0 && (!racer.Bot || racer.Finish <= (Over ? EndClock : Clock));

    /// <summary>Everyone from the first to the last.</summary>
    public List<int> Order() => Enumerable.Range(0, Racers.Count)
        .OrderBy(i => IsThere(Racers[i]) ? 0 : Racers[i].Gone ? 2 : 1)
        .ThenBy(i => IsThere(Racers[i]) ? Racers[i].Finish : -Racers[i].Progress).ToList();

    /// <summary>Called with everything on the screen, whether the level is shown and whether it goes on.</summary>
    public void Tick(double delta, bool ready, bool paused)
    {
        if (Voting && VoteLeft is { } left)
        {
            VoteLeft = Math.Max(0, left - delta);

            if (VoteLeft <= 0 && InCharge)
            {
                Decide();
            }
        }

        if (!Active)
        {
            return;
        }

        if (_drawn > 0 && (_drawn -= delta) <= 0 && Playing)
        {
            Enter?.Invoke();
        }

        if (Playing && _drawn <= 0 && ready && Count > -GoTime && (!paused || Online || Started))
        {
            Count -= delta;
            Started |= Count <= 0;
        }

        // The others don't wait for somebody's menu.
        if (paused && Online && Started && !Over)
        {
            Clock += delta;
        }

        _noteTime -= delta;
        Note = _noteTime > 0 ? Note : "";

        if (LastCall is { } call)
        {
            LastCall = call - delta;

            if (LastCall <= 0 && InCharge && !Over)
            {
                EndClock = Playing ? Clock : double.PositiveInfinity;
                Send(End, w => w.Write(Playing ? (float)Clock : -1f));
                Finish();
            }
        }

        foreach (var racer in Racers)
        {
            if (racer.Bot && racer.Plan.Count > 0)
            {
                racer.Progress = RunOf(racer, Clock) / LevelRoute.Of(Level).Time;
            }
        }

        if (Online && Started)
        {
            foreach (var (id, other) in _net.People)
            {
                if (Racers.Find(r => r.Id == id) is { } racer)
                {
                    racer.Look = MoveArt.CharacterOf(other.Look);

                    if (racer.Finish < 0 && other.Look.Place != 0 && other.Level == Level)
                    {
                        Follow(racer, (int)(byte)(other.Look.Place >> 16), other.Look.X, other.Look.Y);
                    }
                }
            }
        }
    }

    /// <summary>A frame of the game has passed.</summary>
    public void Pass(double seconds)
    {
        if (Playing && Started && !Over)
        {
            Clock += seconds;
        }
    }

    /// <summary>Where a player on this device is.</summary>
    public void Follow(int player, int area, int x, int y)
    {
        if (Playing && Started && Racers.ElementAtOrDefault(Shared ? player : Me) is { Finish: < 0 } racer)
        {
            Follow(racer, area, x, y);
        }
    }

    private void Follow(Racer racer, int area, int x, int y) => racer.Progress = LevelRoute.Of(Level).Progress(area, x, y, racer.Progress);

    // --- With others -----------------------------------------------------------

    /// <summary>The host tells everybody, and the others tell the host.</summary>
    private void Send(byte kind, Action<BinaryWriter> write)
    {
        if (!Shared && _net.Connected)
        {
            _net.SendRace(w =>
            {
                w.Write(kind);
                write(w);
            });
        }
    }

    private static void Write(BinaryWriter to, Start start)
    {
        to.Write(start.Seed);
        to.Write((byte)start.People.Length);

        foreach (var (id, name, look) in start.People)
        {
            to.Write(id);
            to.Write(name);
            to.Write((byte)look);
        }

        to.Write((byte)start.Bots);
        to.Write((byte)start.Strength);
    }

    private Start ReadStart(BinaryReader from)
    {
        var seed = from.ReadInt32();
        var people = new (long Id, string Name, int Look)[from.ReadByte()];

        if (people.Length is 0 or > Most || seed < 0)
        {
            return null;
        }

        for (var i = 0; i < people.Length; i++)
        {
            people[i] = (from.ReadInt64(), Smb2Godot.Online.Clean(from.ReadString(), Smb2Godot.Online.NameLength), from.ReadByte() & 3);
        }

        var (bots, strength) = (from.ReadByte(), from.ReadByte());
        return bots + people.Length > Most || strength > 2 || people.All(p => p.Id != _net.OwnId) ? null : new Start(seed, people, bots, strength);
    }

    /// <summary>Whether this player waits in the room, or for the next race.</summary>
    public Func<bool> InLobby { get; set; } = () => false;

    private bool CanBeCalled => !Shared && (Voting || (Playing ? Over || Racers[Me].Finish >= 0 : InLobby()));

    /// <summary>It comes from somebody else's game, so nothing about it is certain.</summary>
    private void Hear(long from, BinaryReader message)
    {
        var kind = message.ReadByte();

        if (_net.Hosting)
        {
            HearPlayer(from, kind, message);
        }
        else if (from == 1)
        {
            HearHost(kind, message);
        }
    }

    private void HearPlayer(long id, byte kind, BinaryReader message)
    {
        var who = Racers.FindIndex(r => r.Id == id && !r.Bot);

        if (!Active || !Online || who < 0 || Racers[who].Gone)
        {
            return;
        }

        switch (kind)
        {
            case Picked:
                var level = message.ReadByte();

                if (Voting && level <= Levels.Last && (Choices.Count == 0 || Choices.Contains(level)))
                {
                    Picks[who] = level;
                    CountVotes();
                    VoteChanged?.Invoke();
                }

                break;

            case Finished:
                message.ReadByte();
                var at = message.ReadSingle();

                if (!Voting && !Over && Racers[who].Finish < 0 && at is >= 1 and < 36000)
                {
                    IsThere(who, at);
                    LookIfOver();
                }

                break;

            case Left: IsGone(who); break;
        }
    }

    private void HearHost(byte kind, BinaryReader message)
    {
        if (kind is VoteBegins or Go && !CanBeCalled)
        {
            // So that nobody waits for this player.
            Send(Left, w => w.Write((byte)0));
            return;
        }

        switch (kind)
        {
            case VoteBegins:
                if (ReadStart(message) is { } vote)
                {
                    var levels = message.ReadBytes(message.ReadByte()).Select(l => (int)l).ToList();
                    var seconds = message.ReadSingle();

                    if (levels.Count is 0 or Options && levels.All(l => l <= Levels.Last) && seconds is >= 0 and <= 600)
                    {
                        OpenVote(vote, levels, seconds);
                    }
                }

                return;

            case Go:
                if (ReadStart(message) is { } start)
                {
                    var (level, by) = (message.ReadByte(), message.ReadSByte());

                    if (level <= Levels.Last && by is >= Nobody and <= Most)
                    {
                        Run(start, level, by);
                    }
                }

                return;
        }

        if (!Active || !Online)
        {
            return;
        }

        switch (kind)
        {
            case Stopped when Voting:
                Voting = false;
                Active = Playing;
                VoteStopped?.Invoke();
                break;

            case Finished:
                var (who, at) = (message.ReadByte(), message.ReadSingle());

                if (who < Racers.Count && who != Me && at is >= 1 and < 36000)
                {
                    LastCall ??= LastCallTime;
                    IsThere(who, at);
                }

                break;

            case Left: IsGone(message.ReadByte()); break;

            case End:
                var end = message.ReadSingle();
                EndClock = end >= 0 ? end : double.PositiveInfinity;
                Finish();
                break;
        }
    }
}
