using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Smb2Godot;

/// <summary>The menu's pages for levels made by players: the list of them, one of them, and everything the editor asks.</summary>
public partial class MenuOverlay
{
    private const int LevelsShown = 7;
    private static readonly string[] Difficulties = { "VERY EASY", "EASY", "NORMAL", "HARD", "VERY HARD" };

    private List<CustomLevels.Entry> _made = new();
    private CustomLevels.Entry _level;
    private bool _copies;             // the list is that of the autosaves
    private int _levelPage;
    private int _madeFrames;
    private string[] _madeDevices;    // who plays on this device

    /// <summary>Plays a level, with the devices of everyone or null alone.</summary>
    public event Action<CustomLevel, string[]> PlayMade;

    private LevelEditor Maker => _main.Editor;
    private bool OnMadePage => _page is Page.Custom or Page.CustomLevel or Page.CustomResult or Page.Editor or Page.EditorLevel or Page.EditorArea or Page.EditorExit or Page.EditorLeave;

    // --- The list ----------------------------------------------------------------

    private void OpenCustom(bool together)
    {
        if (!_main.CanMakeLevels)
        {
            ShowMessage("NOT WITH THIS RESOURCE PACK");
            return;
        }

        _local = together;
        _copies = false;
        _levelPage = 0;
        GoTo(Page.Custom);
    }

    private List<MenuItem> CustomItems()
    {
        _made = _copies ? CustomLevels.Autosaves() : CustomLevels.All();
        var pages = Math.Max(1, (_made.Count + LevelsShown - 1) / LevelsShown);
        _levelPage = Math.Clamp(_levelPage, 0, pages - 1);
        var items = new List<MenuItem>();

        if (!_copies)
        {
            items.Add(Item("NEW LEVEL", () => _main.EditLevel(CustomLevel.New(), null)));
        }

        foreach (var entry in _made.Skip(_levelPage * LevelsShown).Take(LevelsShown))
        {
            items.Add(new() { Id = entry.Path, Label = NameOf(entry.Level), Activate = () => { _level = entry; GoTo(Page.CustomLevel); } });
        }

        if (pages > 1)
        {
            void Turn(int way)
            {
                _levelPage = Wrap(_levelPage + way, pages);
                GoTo(Page.Custom);
                _selected = Math.Max(0, _items.FindIndex(i => i.Label == "PAGE"));
            }

            items.Add(new() { Label = "PAGE", Value = () => $"{_levelPage + 1}/{pages}", Activate = () => Turn(1), Adjust = Turn });
        }

        if (!_copies)
        {
            items.Add(Item("AUTOSAVES", () => { _copies = true; _levelPage = 0; GoTo(Page.Custom); }));
            items.Add(Item("ADD A LEVEL", AddLevel));

            if (!Touch.Phone && !WebPage.Is)
            {
                items.Add(Item("OPEN FOLDER", () => { Directory.CreateDirectory(CustomLevels.Folder); OS.ShellOpen(CustomLevels.Folder); }));
            }
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    private static string NameOf(CustomLevel level) => level.Name.Trim() == "" ? "LEVEL WITHOUT A NAME" : level.Name;

    /// <summary>Copies a level from anywhere, such as one a friend sent.</summary>
    private void AddLevel()
    {
        if (WebPage.Is)
        {
            WebPage.Choose(CustomLevel.Ending, (_, file) => AddLevel(file));
            return;
        }

        DisplayServer.FileDialogShow("", "", "", false, DisplayServer.FileDialogMode.OpenFile, Array.Empty<string>(),
            Callable.From((bool chosen, string[] files, int _) =>
            {
                if (chosen && files.Length > 0)
                {
                    AddLevel(Godot.FileAccess.GetFileAsBytes(files[0]));
                }
            }));
    }

    private void AddLevel(byte[] file)
    {
        var level = CustomLevel.Read(file);
        ShowMessage(level == null ? "THAT IS NOT A LEVEL" : CustomLevels.Save(level, null) == null ? "IT COULD NOT BE SAVED" : "LEVEL ADDED");
        GoTo(Page.Custom);
    }

    /// <summary>Saves a copy anywhere, to send it to someone.</summary>
    private void ShareLevel()
    {
        if (WebPage.Is)
        {
            WebPage.Download(_level.Level.Save(), Path.GetFileName(_level.Path));
            return;
        }

        DisplayServer.FileDialogShow("", "", Path.GetFileName(_level.Path), false, DisplayServer.FileDialogMode.SaveFile, new[] { "*" + CustomLevel.Ending },
            Callable.From((bool chosen, string[] files, int _) =>
            {
                if (!chosen || files.Length == 0)
                {
                    return;
                }

                using var file = Godot.FileAccess.Open(files[0], Godot.FileAccess.ModeFlags.Write);
                ShowMessage(file?.StoreBuffer(_level.Level.Save()) == true ? "LEVEL SAVED" : "IT COULD NOT BE SAVED");
            }));
    }

    private List<MenuItem> CustomLevelItems()
    {
        var items = new List<MenuItem> { Item("PLAY", PlayThis) };

        if (!Net.InRoom)
        {
            // An autosave becomes a level of its own, so nothing is written over.
            items.Add(Item("EDIT", () => _main.EditLevel(_level.Level.Copy(), _copies ? null : _level.Path)));
        }

        items.Add(Item("SAVE A COPY", ShareLevel));
        items.Add(Careful("DELETE", () =>
        {
            ShowMessage(CustomLevels.Delete(_level.Path) ? "LEVEL DELETED" : "THAT DIDN'T WORK");
            GoTo(Page.Custom);
        }));
        items.Add(Item("BACK", Back));
        return items;
    }

    private void PlayThis()
    {
        if (_local)
        {
            OpenJoin(PlayMode.Coop, new RunPlan(RunKind.Custom, Custom: _level.Level));
        }
        else
        {
            _madeDevices = null;
            PlayMade?.Invoke(_level.Level, null);
        }
    }

    /// <summary>The host of the room started a level.</summary>
    public void OnLevelShared()
    {
        if (IsOpen && _page == Page.Online)
        {
            JoinIn();
        }
    }

    // --- After playing ---------------------------------------------------------------

    public void OpenMadeResult(int frames)
    {
        _madeFrames = frames;
        Open(Page.CustomResult);
    }

    private List<MenuItem> CustomResultItems()
    {
        var items = new List<MenuItem>();

        if (!Net.InRoom || Net.Hosting)
        {
            items.Add(Item("PLAY AGAIN", () => PlayMade?.Invoke(_main.Run.Plan.Custom, _madeDevices)));
        }

        items.Add(Item("RETURN TO MENU", LeaveMade));
        return items;
    }

    private void LeaveMade()
    {
        if (_main.TriesLevel)
        {
            _main.BackToEditor();
        }
        else
        {
            Leave?.Invoke(Net.InRoom ? Page.Online : _level == null || !File.Exists(_level.Path) ? Page.Custom : Page.CustomLevel);
        }
    }

    // --- In the editor -----------------------------------------------------------------

    public void OpenEditor() => Open(Page.Editor);
    public void OpenExit() => Open(Page.EditorExit);

    private List<MenuItem> EditorItems() => new()
    {
        Item("BACK TO THE LEVEL", Close),
        Item("TRY IT", _main.TryLevel),
        Item("SAVE IT", SaveMade),
        Item("ABOUT THE LEVEL", () => GoTo(Page.EditorLevel)),
        Item("AREAS", () => GoTo(Page.EditorArea)),
        Choice("GRID", "custom/grid", "", OnOff),
        Choice("CHARACTER", "custom/character", "", Characters),
        Item("LEAVE THE EDITOR", LeaveEditor),
    };

    /// <summary>Asks for a name the first time.</summary>
    public void SaveMade()
    {
        if (Maker.Made.Name.Trim() != "")
        {
            if (Maker.Save())
            {
                Close();
            }

            return;
        }

        if (!IsOpen)
        {
            Open(Page.Editor);
        }

        Type("LEVEL NAME", "", CustomLevel.NameLength, name =>
        {
            Maker.Made.Name = name.Trim();

            if (Maker.Made.Name != "")
            {
                Maker.Save();
            }
        });
    }

    private void LeaveEditor()
    {
        if (Maker.Changed)
        {
            GoTo(Page.EditorLeave);
        }
        else
        {
            _main.LeaveEditor();
        }
    }

    private List<MenuItem> EditorLeaveItems() => new()
    {
        Item("SAVE IT", () =>
        {
            if (Maker.Made.Name.Trim() == "")
            {
                SaveMade();
            }
            else if (Maker.Save())
            {
                _main.LeaveEditor();
            }
        }),
        Item("LEAVE WITHOUT SAVING", _main.LeaveEditor),
        Item("BACK", Back),
    };

    /// <summary>A row that goes through numbers, shown as anything.</summary>
    private static MenuItem Steps(string label, Func<int> now, Func<int> count, Action<int> set, Func<int, string> show) => new()
    {
        Label = label,
        Value = () => show(now()),
        Ways = () => (now() > 0, now() < count() - 1),
        Adjust = way => { if (now() + way >= 0 && now() + way < count()) set(now() + way); },
        Activate = () => set(Wrap(now() + 1, count())),
    };

    private MenuItem MadeText(string label, Func<string> now, int length, Action<string> set) => new()
    {
        Label = label, Value = now, Field = true, Activate = () => Type(label, now(), length, text => { set(text.Trim()); Maker.Touched(); }),
    };

    private List<MenuItem> EditorLevelItems()
    {
        var level = Maker.Made;
        return new List<MenuItem>
        {
            MadeText("LEVEL NAME", () => level.Name, CustomLevel.NameLength, t => level.Name = t),
            MadeText("AUTHOR", () => level.Author, CustomLevel.AuthorLength, t => level.Author = t),
            MadeText("DESCRIPTION", () => level.Description, CustomLevel.TextLength, t => level.Description = t),
            Steps("DIFFICULTY", () => level.Difficulty, () => Difficulties.Length, i => { level.Difficulty = i; Maker.Touched(); }, i => Difficulties[i]),
            Steps("WORLD", () => level.World, () => CustomLevel.Worlds, ChangeWorld, i => (i + 1).ToString()),
            Item("BACK", Back),
        };
    }

    /// <summary>Each world has its own pictures. An area keeps the look of the same name, if there is one.</summary>
    private void ChangeWorld(int world)
    {
        var level = Maker.Made;

        foreach (var area in level.Areas)
        {
            var name = CustomParts.Looks[level.World][area.Look].Name;
            area.Look = Math.Max(0, Array.FindIndex(CustomParts.Looks[world], l => l.Name == name));
        }

        level.World = world;
        Maker.ForgetSteps();
        Maker.Touched();
    }

    private List<MenuItem> EditorAreaItems()
    {
        var level = Maker.Made;
        string AreaName(int i) => i == level.Areas.Count ? "JAR" : (i + 1).ToString();

        void Change(Action change)
        {
            Maker.Remember();
            change();
            Maker.Touched();
            Maker.GoToArea(Maker.AreaNow);
        }

        void Again(string row)
        {
            GoTo(Page.EditorArea);
            _selected = Math.Max(0, _items.FindIndex(i => i.Label == row));
        }

        var items = new List<MenuItem>
        {
            Steps("AREA", () => Maker.AreaNow, () => level.Areas.Count + 1, i => { Maker.GoToArea(i); Again("AREA"); }, AreaName),
        };

        if (!Maker.InJar)
        {
            var looks = CustomParts.Looks[level.World];
            items.Add(Steps("LOOK", () => Maker.Here.Look, () => looks.Length, i => Change(() => Maker.Here.Look = i), i => looks[i].Name));
            items.Add(Steps("MUSIC", () => Maker.Here.Music, () => CustomParts.Music.Length, i => Change(() => Maker.Here.Music = i), i => CustomParts.Music[i]));
            items.Add(Steps("GOES", () => Maker.Here.Tall ? 1 : 0, () => 2, _ => Change(() => Maker.Here.Turn()), i => i == 0 ? "ACROSS" : "UP"));
            items.Add(Steps("PAGES", () => Maker.Here.Pages - 1, () => CustomArea.MostPages, i => Change(() => Maker.Here.Resize(i + 1)), i => (i + 1).ToString()));
        }

        if (level.Areas.Count < CustomLevel.MostAreas)
        {
            items.Add(Item("NEW AREA", () =>
            {
                level.Areas.Add(CustomLevel.NewArea(2));
                Maker.ForgetSteps();
                Maker.Touched();
                Maker.GoToArea(level.Areas.Count - 1);
                Again("AREA");
            }));
        }

        if (!Maker.InJar && level.Areas.Count > 1)
        {
            items.Add(Careful("DELETE AREA", () =>
            {
                var gone = Maker.AreaNow;
                level.Areas.RemoveAt(gone);
                level.FixExits(gone);
                Maker.ForgetSteps();
                Maker.Touched();
                Maker.GoToArea(Math.Max(0, gone - 1));
                Again("AREA");
            }));
        }

        items.Add(Item("BACK", Back));
        return items;
    }

    private List<MenuItem> EditorExitItems()
    {
        var exits = Maker.Here.Exits;
        var page = Maker.ExitPage;

        void Set(int exit)
        {
            exits[page] = Maker.Made.Exit(exit);
            Maker.Touched();
        }

        return new List<MenuItem>
        {
            Steps("TO AREA", () => exits[page] / 10, () => Maker.Made.Areas.Count, i => Set(i * 10), i => (i + 1).ToString()),
            Steps("TO PAGE", () => exits[page] % 10, () => Maker.Made.Areas[exits[page] / 10].Pages, i => Set((exits[page] / 10 * 10) + i), i => (i + 1).ToString()),
            Item("DONE", Close),
        };
    }

    // --- Drawing ---------------------------------------------------------------------------

    private void DrawMadePage()
    {
        DrawPanel(Panel);
        var bottom = HasBigButtons ? 60 : ListY + (_items.Count * ListSpacing) + 6;

        switch (_page)
        {
            case Page.Custom:
                DrawCentered(_copies ? "AUTOSAVES" : "CUSTOM LEVELS", 26, SelectedColor);
                DrawList();
                var entry = _selected >= 0 && _selected < _items.Count ? _made.Find(m => m.Path == _items[_selected].Id) : null;
                DrawNote(entry != null ? About(entry) : _made.Count == 0 ? "NO LEVELS YET" : "", 206, DimColor);
                break;

            case Page.CustomLevel:
                DrawCentered(NameOf(_level.Level), 34, SelectedColor);
                DrawNote(About(_level), 48, DimColor);
                DrawNote(_level.Level.Description, 64, TextColor);
                DrawList();
                DrawNote(_sure >= 0 ? "PRESS AGAIN TO DELETE IT." : "", bottom, WarningColor);
                break;

            case Page.CustomResult:
                DrawCentered("LEVEL CLEAR!", 60, SelectedColor);
                DrawCentered(NameOf(_main.Run.Plan.Custom), 80, TextColor);
                DrawCentered("TIME", 100, DimColor);
                DrawCentered(Levels.Time(_madeFrames), 112, TextColor);
                DrawList();
                break;

            case Page.Editor:
                DrawCentered("LEVEL EDITOR", 30, SelectedColor);
                DrawList();
                DrawNote(HasBigButtons ? "TAP TO PLACE. THE HAND MOVES THE VIEW." : _main.Editor.ByPad ? "A PLACES, B ERASES, X PICKS UP. LB AND RB CHANGE THE PART, Y THE GROUP, L3 THE TOOL. R3 UNDOES." : "LEFT CLICK PLACES, RIGHT CLICK ERASES, MIDDLE CLICK PICKS UP. THE KEYS WASD MOVE THE VIEW, Q AND E CHANGE THE PART.", bottom, DimColor);
                break;

            case Page.EditorLevel:
                DrawCentered("ABOUT THE LEVEL", 30, SelectedColor);
                DrawList();
                DrawNote("THE WORLD DECIDES HOW EVERYTHING LOOKS AND WHICH BOSSES THERE ARE.", bottom, DimColor);
                break;

            case Page.EditorArea:
                DrawCentered("AREAS", 30, SelectedColor);
                DrawList();
                DrawNote(_sure >= 0 ? "PRESS AGAIN TO DELETE IT." : Maker.InJar ? "THIS ROOM IS INSIDE EVERY JAR OF THE LEVEL." : "DOORS LEAD TO ANOTHER AREA. CHOOSE WHERE WITH THE DOOR AMONG THE TOOLS.", bottom, _sure >= 0 ? WarningColor : DimColor);
                break;

            case Page.EditorExit:
                DrawCentered($"DOORS ON PAGE {Maker.ExitPage + 1}", 30, SelectedColor);
                DrawList();
                DrawNote("PUT A DOOR ON THE OTHER PAGE TOO, AS FAR FROM THE RIGHT EDGE AS THIS ONE IS FROM THE LEFT. THE PLAYER COMES OUT THERE.", bottom, DimColor);
                break;

            case Page.EditorLeave:
                DrawCentered("SAVE BEFORE LEAVING?", 60, SelectedColor);
                DrawList();
                break;
        }
    }

    private string About(CustomLevels.Entry entry)
    {
        var level = entry.Level;
        var by = level.Author.Trim() == "" ? "" : Language.T($"BY {level.Author}") + ". ";
        return by + (_copies ? entry.Changed.ToString("yyyy-MM-dd HH:mm") : Language.T($"WORLD {level.World + 1}") + ". " + Language.T(Difficulties[level.Difficulty]));
    }
}
