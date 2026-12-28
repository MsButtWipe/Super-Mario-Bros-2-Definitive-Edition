using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>The menu of the 35 player battle, and what is shown over the level: everyone else, whom the enemies go to, the item and what is on its way.</summary>
public partial class MenuOverlay
{
    private const float Box = 6, BoxStep = 7, BarHeight = 16, TapReach = 9;
    private const float OneAfter = 10, MournTime = 1.5f;

    private static readonly string[] PreviewChoices = { "OFF", "ONE PLAYER", "EVERYONE" };
    private static readonly string[] Aims = { "RANDOM", "LOW TIME", "MOST COINS", "ATTACKERS", "PICKED" };
    private static readonly string[] ItemPictures = { "item_mushroom", "item_star", "item_watch", "item_pow" };
    private static readonly Color Gold = new("ffd23c"), Danger = new("f83800"), Dark = new(0, 0, 0, 0.55f), Around = new("181828");

    // Body and clothes of each character, for someone who is only a few pixels tall
    private static readonly (Color Head, Color Body)[] Minis =
    {
        (new("d82800"), new("0058f8")), (new("f87858"), new("f8b8f8")), (new("fcfcfc"), new("0078f8")), (new("00a800"), new("5038c8")),
    };

    private readonly Dictionary<int, (int Level, int Area, Vector2 At)> _spots = new();
    private int _one = Battle.Nobody;
    private float _oneLeft;

    private Battle Battle => _main.Battle;

    /// <summary>Whether a battle can begin for this player now.</summary>
    public bool WaitsForBattle => IsOpen && Net.InRoom && AtTitle && ShownPage is Page.Online or Page.Race or Page.Battle or Page.BattleHow;

    /// <summary>While the host is here, there is a place for everyone in the room.</summary>
    public bool OnBattlePage => IsOpen && ShownPage is Page.Battle or Page.BattleHow or Page.BattleResult;

    private void OpenBattle()
    {
        if (_main.CanBattle)
        {
            _main.PrepareBattle();
            GoTo(Page.Battle);
        }
        else
        {
            ShowMessage("NOT WITH THIS RESOURCE PACK");
        }
    }

    private List<MenuItem> BattleItems() => new()
    {
        Item("START THE BATTLE", Battle.Begin),
        Choice("CHARACTER", "battle/character", "", Characters),
        Choice("COMPUTER", "battle/strength", "", Strengths),
        Choice("PREVIEWS", "battle/previews", "", PreviewChoices),
        Item("HOW TO PLAY", () => GoTo(Page.BattleHow)),
        Item("BACK", Back),
    };

    // --- How it ended ------------------------------------------------------------

    public void OpenBattleResult()
    {
        _behind = null;
        Open(Page.BattleResult);
    }

    private List<MenuItem> BattleResultItems()
    {
        var items = new List<MenuItem>();

        if (Battle.InCharge)
        {
            items.Add(Item("PLAY AGAIN", Battle.Begin));
        }

        if (Net.CanChat)
        {
            items.Add(Item("CHAT", () => OpenChat(true)));
        }

        items.Add(Item("RETURN TO MENU", LeaveBattle));
        return items;
    }

    private void LeaveBattle() => Leave?.Invoke(Net.InRoom && !Net.Hosting ? Page.Online : Page.Battle);

    /// <summary>Someone went out, or it ended.</summary>
    public void OnBattleChanged()
    {
        if (IsOpen && _page == Page.BattleResult && Battle.InCharge != _items.Exists(i => i.Label == "PLAY AGAIN"))
        {
            GoTo(Page.BattleResult);
        }
    }

    private void DrawBattlePage()
    {
        DrawPanel(Panel);

        switch (_page)
        {
            case Page.Battle:
                DrawCentered("35 PLAYER BATTLE", 30, SelectedColor);
                DrawList();
                var (matches, wins, best, knockOuts) = Battle.Records;
                DrawNote(matches == 0 ? "35 PLAYERS, ONE WINNER. THE COMPUTER PLAYS FOR EVERYONE WHO IS MISSING."
                    : Language.T($"WON {wins} OF {matches}. BEST PLACE: {best}. KNOCKED OUT: {knockOuts}"), 146, DimColor);
                break;

            case Page.BattleHow:
                DrawCentered("HOW TO PLAY", 26, SelectedColor);
                DrawNote(Language.T("DEFEAT ENEMIES TO WIN TIME. THEY GO TO SOMEONE ELSE, AND OTHERS SEND YOU THEIRS IN GREY. ENEMIES, CHERRIES AND COINS PAY FOR ITEMS: TAB, BACK BUTTON OR A TAP ON IT.") + " "
                    + Language.T("CHOOSE WHOM TO ATTACK WITH 1 TO 4, THE RIGHT STICK OR A TAP. Q AND E OR THE TRIGGERS PICK ONE PLAYER."), 42, TextColor);
                DrawList();
                break;

            case Page.BattleResult:
                DrawCentered(Battle.Place == 1 ? "LAST ONE STANDING!" : Battle.Place > 0 ? $"PLACE {Battle.Place} OF {Battle.Places}" : "OUT!", 40, SelectedColor);
                DrawCentered($"ENEMIES DEFEATED: {Battle.Defeated}", 64, TextColor);
                DrawCentered($"KNOCKED OUT: {Battle.KnockOuts}", 78, TextColor);
                DrawCentered($"TIME: {(int)_battleTime / 60}:{(int)_battleTime % 60:00}", 92, TextColor);
                DrawNote(Battle.Winner >= 0 ? Battle.Winner != Battle.Me ? Battle.NameOf(Battle.Winner) + " WON" : ""
                    : $"STILL PLAYING: {Battle.Left}", 112, DimColor);

                if (Battle.Online && !Battle.InCharge)
                {
                    DrawNote("WAITING FOR THE HOST TO START", 124, DimColor);
                }

                DrawList();
                break;
        }
    }

    private double _battleTime; // how long this player lasted

    // --- Over the level ------------------------------------------------------------

    private int Previews => _settings["battle/previews"];

    /// <summary>The names of the parts that can be tapped, or nothing.</summary>
    public enum BattlePart { None, Item, Aim, Someone }

    private Rect2 _battleView;

    private Rect2 ItemBox => new(MathF.Round(_battleView.GetCenter().X) + 30, _battleView.Position.Y + 17, 18, 18);
    private Rect2 AimBox => new(_battleView.Position.X + 6, _battleView.Position.Y + 16, _battleView.Size.X / 2 - 34, 19);
    private int IndexOf(int who) => who < Battle.Me ? who : who - 1;
    private Rect2 BoxOf(int who) => new(MathF.Round(_battleView.GetCenter().X - (BoxStep * (Battle.Places - 1) / 2)) + (IndexOf(who) * BoxStep), _battleView.Position.Y + 6, Box, Box);

    /// <summary>What of the battle is at a point of the picture, and if it is someone, who.</summary>
    public (BattlePart Part, int Who) BattlePartAt(Vector2 point)
    {
        point -= Position;

        if (ItemBox.GrowIndividual(8, 4, 8, 12).HasPoint(point))
        {
            return (BattlePart.Item, 0);
        }

        if (AimBox.HasPoint(point))
        {
            return (BattlePart.Aim, 0);
        }

        for (var who = 0; who < Battle.Places; who++)
        {
            if (who != Battle.Me && Battle.Fighters[who].Alive && PreviewOf(who) is { } area && area.GrowIndividual(0, 0, 0, 10).HasPoint(point))
            {
                return (BattlePart.Someone, who);
            }
        }

        if (_main.ShowsEveryone || Math.Abs(point.Y - _battleView.Position.Y - 6 - (Box / 2)) > TapReach)
        {
            return (BattlePart.None, 0);
        }

        var near = Enumerable.Range(0, Battle.Places).Where(i => i != Battle.Me && Battle.Fighters[i].Alive).OrderBy(i => Math.Abs(BoxOf(i).GetCenter().X - point.X)).FirstOrDefault(-1);
        return near >= 0 && Math.Abs(BoxOf(near).GetCenter().X - point.X) < TapReach ? (BattlePart.Someone, near) : (BattlePart.None, 0);
    }

    private static Color ColorOf(Fighter fighter) => fighter.Time <= Battle.HurryTime ? Danger : fighter.Time <= 35 ? new Color("f8b800") : new Color("38c838");

    private bool Blinks => Battle.Clock % 0.6 < 0.4;

    private void DrawBattle(Rect2 view)
    {
        if (!Battle.Playing || Battle.Fighters.Count == 0)
        {
            return;
        }

        _battleTime = Battle.Alive ? Battle.Clock : _battleTime;
        _battleView = _main.ShowsEveryone ? new Rect2(0, 0, 256, 240) : view;
        DrawPreviews(view);

        if (!_main.ShowsEveryone)
        {
            DrawBoxes();
        }

        var target = Battle.Fighters[Battle.Me].Aim;
        var aim = AimBox.Position;
        DrawText(">" + Language.T(Aims[(int)Battle.AimMode]), aim, Gold);

        if (target >= 0)
        {
            DrawText(Fit(Battle.NameOf(target), 11, false), aim + new Vector2(8, 10), TextColor);
        }

        // The time is what counts, so it is large.
        var time = $"{Math.Ceiling(Battle.Time):0}";
        var hurry = Battle.Time <= Battle.HurryTime;
        DrawSetTransform(new Vector2(MathF.Round(_battleView.GetCenter().X), _battleView.Position.Y + 17), 0, new Vector2(2, 2));
        DrawText(time, new Vector2(-_font.TextWidth(time) / 2, 0), hurry && Battle.Clock % 0.5 < 0.3 ? new Color("ff5038") : TextColor);
        DrawSetTransform(Vector2.Zero);

        if (Battle.Bonus != "")
        {
            DrawCentered(Battle.Bonus, (int)_battleView.Position.Y + 36, Gold, _battleView);
        }

        DrawItem();
        DrawBar();

        if (Battle.Note != "")
        {
            DrawCentered(Battle.Note, (int)_battleView.Position.Y + 78, TextColor, _battleView);
        }
    }

    private void DrawCentered(string text, int y, Color color, Rect2 view)
        => DrawText(text, new Vector2(MathF.Round(view.GetCenter().X - (_font.TextWidth(text) / 2)), y), color);

    /// <summary>A box for each of the others: how much time they have, whether they are real and whether they aim at me.</summary>
    private void DrawBoxes()
    {
        var target = Battle.Fighters[Battle.Me].Aim;
        var first = BoxOf(Battle.Me == 0 ? 1 : 0).Position;
        DrawRect(new Rect2(first - new Vector2(2, 2), (BoxStep * (Battle.Places - 1)) + 3, Box + 5), Dark);

        for (var i = 0; i < Battle.Places; i++)
        {
            if (i == Battle.Me)
            {
                continue;
            }

            var fighter = Battle.Fighters[i];
            var box = BoxOf(i);

            if (!fighter.Alive)
            {
                DrawRect(box.Grow(-2), new Color(1, 1, 1, 0.25f));
                continue;
            }

            DrawRect(box, ColorOf(fighter));

            if (!fighter.Bot)
            {
                DrawRect(box.Grow(-2), Colors.White);
            }

            if (fighter.Aim == Battle.Me)
            {
                DrawRect(new Rect2(box.Position + new Vector2(0, Box), Box, 2), Danger);
            }

            if (i == target && Battle.Alive)
            {
                DrawFrame(box.Grow(1), Blinks ? Colors.White : Gold);
            }
        }
    }

    private void DrawFrame(Rect2 area, Color color)
    {
        DrawRect(new Rect2(area.Position, area.Size.X, 1), color);
        DrawRect(new Rect2(area.Position.X, area.End.Y - 1, area.Size.X, 1), color);
        DrawRect(new Rect2(area.Position, 1, area.Size.Y), color);
        DrawRect(new Rect2(area.End.X - 1, area.Position.Y, 1, area.Size.Y), color);
    }

    private void DrawItem()
    {
        var box = ItemBox;
        var rolls = Battle.Rolling > 0;
        var gray = new Color("9c9c9c");
        var color = rolls || Battle.CanBuy ? Gold : gray;
        DrawRect(box, Dark);
        DrawFrame(box, color);

        if (rolls)
        {
            var shown = Battle.Rolling < 0.4 ? (int)Battle.Rolled : (int)(Battle.Rolling * 12) % ItemPictures.Length;
            DrawTexture(PixelArt.Get(ItemPictures[shown], _settings.VisualStyle), box.Position + new Vector2(2, 2));
        }
        else
        {
            DrawText("?", box.Position + new Vector2(6, 6), Battle.CanBuy ? TextColor : gray);
        }

        DrawAmount("hud_coin", $"{Battle.Coins}/{Battle.ItemCost}", new Vector2(box.Position.X - 4, box.End.Y + 3), rolls || Battle.CanBuy ? TextColor : gray);
    }

    /// <summary>Below the level: how many are left, and the enemies on their way here.</summary>
    private void DrawBar()
    {
        var view = _battleView;
        var top = view.End.Y - BarHeight;
        DrawRect(new Rect2(view.Position.X, top, view.Size.X, BarHeight), new Color("6830c8"));
        DrawRect(new Rect2(view.Position.X, top + 9, view.Size.X, 7), new Color("48209c"));
        DrawRect(new Rect2(view.Position.X, top, view.Size.X, 1), new Color("c0a0ff"));
        DrawMini(new Vector2(view.Position.X + 10, view.End.Y - 2), _settings["battle/character"], 11);
        DrawText($"{Battle.Left}/{Battle.Places}", new Vector2(view.Position.X + 20, top + 5), TextColor);

        if (Battle.KnockOuts > 0)
        {
            DrawText($"KO {Battle.KnockOuts}", new Vector2(view.Position.X + 68, top + 5), Gold);
        }

        for (var i = 0; i < Battle.Incoming.Count; i++)
        {
            var x = view.End.X - 18 - (i * 17);

            if (x < view.Position.X + 110)
            {
                break;
            }

            DrawTexture(BattleMaps.Enemy(Battle.Incoming[i].Kind, _main.Console.Cartridge), new Vector2(x, top));
        }

        // What I send flies up to whom it is for.
        if (Battle.Fighters[Battle.Me].Aim is >= 0 and var target)
        {
            var goal = (PreviewOf(target) ?? BoxOf(target)).GetCenter();

            foreach (var (kind, at) in Battle.Sent)
            {
                var place = new Vector2(view.GetCenter().X, view.Position.Y + (view.Size.Y * 0.55f)).Lerp(goal, (float)((Battle.Clock - at) / 0.4));
                DrawTexture(BattleMaps.Enemy(kind, _main.Console.Cartridge), (place - new Vector2(8, 8)).Round());
            }
        }
    }

    private void DrawMini(Vector2 feet, int look, float tall)
    {
        var (head, body) = Minis[look & 3];
        var width = MathF.Max(3, MathF.Round(tall * 0.6f));
        var place = new Rect2((feet - new Vector2(width / 2, tall)).Round(), width, tall);
        DrawRect(place.Grow(1), Colors.Black);
        DrawRect(new Rect2(place.Position, width, MathF.Ceiling(tall * 0.35f)), head);
        DrawRect(new Rect2(place.Position + new Vector2(0, MathF.Ceiling(tall * 0.35f)), width, MathF.Ceiling(tall * 0.2f)), new Color("ffcfa0"));
        DrawRect(new Rect2(place.Position + new Vector2(0, MathF.Ceiling(tall * 0.55f)), width, tall - MathF.Ceiling(tall * 0.55f)), body);
    }

    // --- What the others are doing ----------------------------------------------------

    private Rect2 _whole;

    /// <summary>Where someone is shown, without what is written below, or null if they aren't.</summary>
    private Rect2? PreviewOf(int who)
    {
        if (who == Battle.Me || Previews == 0 || !_whole.HasArea())
        {
            return null;
        }

        if (!_main.ShowsEveryone)
        {
            var top = _battleView.Position.Y + 16 + (_main.ShowsPauseButton ? 18 : _main.TouchControls.CoveredTop(false));
            return who == _one ? new Rect2(_battleView.End.X - 70, top, 64, 52) : null;
        }

        var index = IndexOf(who);

        if (-_whole.Position.X < 40)
        {
            // Above the level, when the window is taller than wide
            const int columns = 7, rows = 5;
            var cell = new Vector2(_whole.Size.X / columns, -_whole.Position.Y / rows);
            var corner = _whole.Position + (new Vector2(index % columns, index / columns) * cell);
            return new Rect2(corner.Round() + Vector2.One, (cell - new Vector2(2, 11)).Floor());
        }

        // Three columns on each side
        const int half = (Battle.Places - 1 + 1) / 2;
        var place = index % half;
        var side = -_whole.Position.X;
        var room = new Vector2(side / 3, _whole.Size.Y / 6);
        var size = new Vector2(MathF.Min(room.X - 2, 48), MathF.Min(room.Y - 12, 60)).Floor();
        var left = index < half ? _whole.Position.X : 256;
        return new Rect2((new Vector2(left, _whole.Position.Y) + (new Vector2(place % 3, place / 3) * room) + new Vector2((room.X - size.X) / 2, 1)).Round(), size);
    }

    private void DrawPreviews(Rect2 view)
    {
        _whole = new Rect2(-Position, ViewSize);

        if (_main.ShowsEveryone)
        {
            DrawRect(new Rect2(_whole.Position, -_whole.Position.X, _whole.Size.Y), Around);
            DrawRect(new Rect2(256, _whole.Position.Y, _whole.End.X - 256, _whole.Size.Y), Around);
            DrawRect(new Rect2(0, _whole.Position.Y, 256, -_whole.Position.Y), Around);
            DrawRect(new Rect2(0, 240, 256, _whole.End.Y - 240), Around);
        }

        if (Previews == 0)
        {
            return;
        }

        var delta = (float)GetProcessDeltaTime();

        if (!_main.ShowsEveryone)
        {
            ChooseOne(delta);
        }

        for (var i = 0; i < Battle.Places; i++)
        {
            if (PreviewOf(i) is not { } area)
            {
                continue;
            }

            Glide(i, delta);
            DrawPreview(i, area);
        }
    }

    /// <summary>Someone else after a while, or once this one is out.</summary>
    private void ChooseOne(float delta)
    {
        _oneLeft -= delta;

        if (_one >= 0 && _one != Battle.Me && _oneLeft > 0)
        {
            _oneLeft = Battle.Fighters[_one].Alive ? _oneLeft : Math.Min(_oneLeft, MournTime);
            return;
        }

        var choices = Enumerable.Range(0, Battle.Places).Where(i => i != Battle.Me && i != _one && Battle.Fighters[i].Alive).ToList();
        _one = choices.Count > 0 ? choices[(int)(GD.Randi() % choices.Count)] : Battle.Nobody;
        _oneLeft = OneAfter;
    }

    /// <summary>Only a few places a second arrive, so they move smoothly from one to the next.</summary>
    private void Glide(int who, float delta)
    {
        var now = Battle.Fighters[who];
        var at = new Vector2(now.X, now.Y);
        _spots[who] = _spots.TryGetValue(who, out var spot) && (spot.Level, spot.Area) == (now.Level, now.Area) && spot.At.DistanceTo(at) < 400
            ? spot with { At = spot.At.Lerp(at, 1 - MathF.Exp(-5 * delta)) }
            : (now.Level, now.Area, at);
    }

    private void DrawPreview(int who, Rect2 area)
    {
        var fighter = Battle.Fighters[who];
        var color = fighter.Alive ? ColorOf(fighter) : new Color("585858");
        DrawRect(area.Grow(1), color);
        DrawRect(area, Colors.Black);
        DrawPlaceOf(who, area, fighter.Alive ? Colors.White : new Color(0.35f, 0.35f, 0.35f));

        if (fighter.Alive && Battle.Alive && who == Battle.Fighters[Battle.Me].Aim)
        {
            DrawFrame(area.Grow(1), Blinks ? Colors.White : Gold);
        }

        if (fighter.Alive && fighter.Aim == Battle.Me)
        {
            DrawRect(new Rect2(area.Position.X, area.End.Y - 2, area.Size.X, 2), Danger);
        }

        void Write(string text, float y, Color ink) => DrawText(text, new Vector2(MathF.Round(area.GetCenter().X - (_font.TextWidth(text) / 2)), y), ink);

        if (!fighter.Alive)
        {
            Write(fighter.Place > 0 ? $"{fighter.Place}" : "KO", area.GetCenter().Y - 4, Colors.White);
        }

        if (!_main.ShowsEveryone)
        {
            Write(Fit(Battle.NameOf(who), 8, false), area.End.Y + 2, fighter.Bot ? TextColor : Gold);
        }
        else if (fighter.Alive)
        {
            Write($"{Math.Ceiling(fighter.Time):0}", area.End.Y + 2, fighter.Bot ? color.Lightened(0.3f) : Colors.White);
        }
    }

    /// <summary>The part of the level around someone, half as large when there is little room.</summary>
    private void DrawPlaceOf(int who, Rect2 area, Color light)
    {
        var (level, room, at) = _spots[who];

        if (level < 0 || BattleMaps.Get(level, room) is not var (picture, sky, tall))
        {
            DrawMini(area.GetCenter() + new Vector2(0, 5), Battle.Fighters[who].Look, 9);
            return;
        }

        DrawRect(area, sky * light);
        var larger = area.Size.X >= 60 ? 1f : 0.5f;
        var feet = (at + new Vector2(8 - (tall ? BattleMaps.TallLeft : 0), 32)) / BattleMaps.Scale;
        var look = area.Size / larger;
        var size = picture.GetSize();
        var from = (feet - (look * new Vector2(0.45f, 0.65f))).Clamp(Vector2.Zero, (size - look).Max(Vector2.Zero)).Floor();
        var part = new Rect2(from, look.Min(size));

        // Low levels stand at the bottom.
        var corner = area.Position + new Vector2(0, area.Size.Y - (part.Size.Y * larger));
        DrawTextureRectRegion(picture, new Rect2(corner, part.Size * larger), part, light);
        var height = larger == 1 ? 9f : 7f;
        var place = (corner + ((feet - from) * larger)).Clamp(area.Position + new Vector2(4, height + 1), area.End - new Vector2(4, 1));
        DrawMini(place, Battle.Fighters[who].Look, height);
    }
}
