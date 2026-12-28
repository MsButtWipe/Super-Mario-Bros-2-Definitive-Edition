using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// The level editor: the area with a row of tools above it and the parts to place
/// below. Works with the mouse, a finger, the keyboard and a controller. Everything
/// that is chosen from lists is in the menu, see MenuCustom.
/// </summary>
public partial class LevelEditor : Node2D
{
    public enum Tool { Draw, Erase, Fill, Pick, Copy, Hand, Start, Exits }

    private const int Tile = 16, Bar = 18, Button = 17, PartsBar = 33, PartSize = 18, Margin = 24;
    private const int MostUndo = 100;
    private const double AutosaveTime = 60, RepeatDelay = 0.3, RepeatTime = 0.07, ScrollSpeed = 260, NoteTime = 2.5;
    private static readonly float[] Zooms = { 0.5f, 1, 2 };

    private static readonly Color BarColor = new("181830"), Lit = new("f8b800"), Text = Colors.White, Dim = new("a8a8c8"), Line = new(1, 1, 1, 0.16f), PageLine = new(1, 0.85f, 0.3f, 0.7f);

    // The buttons above the level. The first ones are the tools, in their order.
    private static readonly string[] ToolNames = { "DRAW", "ERASE", "FILL", "PICK UP", "COPY", "MOVE THE VIEW", "START", "WHERE DOORS LEAD" };
    private static readonly string[] ActionNames = { "MENU", "UNDO", "REDO", "ZOOM", "TRY IT" };

    private static readonly string[] Icons =
    {
        // Draw, erase, fill, pick, copy, hand, start, exits
        ".......##.|......####|.....####.|....####..|...####...|..####....|.####.....|.###......|.#........|..........",
        "....####..|...######.|..#..#####|.#....####|#......##.|.#....#...|..#..#....|...##.....|..........|.########.",
        "...#......|..#.#.....|.#...#....|#.....#.#.|.######.##|..####...#|...##....#|.........#|..........|##########",
        ".......##.|......####|....#.####|.....####.|....#.##..|...#...#..|..#...#...|.#...#....|##.##.....|##........",
        "#.#.#.#...|......####|#.....#..#|......#..#|#..#######|...#..#..#|#..#..#..#|...#######|#.....#..#|..#.#.####",
        "...#.#....|..#.#.##..|..#.#.#.#.|..#.#.#.#.|#.#####.#.|.########.|..#######.|..######..|...#####..|...#####..",
        "##........|#######...|########..|#######...|#####.....|#.........|#.........|#.........|#.........|###.......",
        ".######...|.#....#...|.#....#.#.|.#....#.##|.#..######|.#....#.##|.#....#.#.|.#....#...|.######...|..........",
        // Menu, undo, redo, zoom, play
        "..........|#########.|#########.|..........|#########.|#########.|..........|#########.|#########.|..........",
        "...#......|..##......|.#######..|..##....#.|...#.....#|.........#|.........#|........#.|...#####..|..........",
        "......#...|......##..|..#######.|.#....##..|#.....#...|#.........|#.........|.#........|..#####...|..........",
        "..####....|.#....#...|#..##..#..|#..##..#..|#.####.#..|#..##..#..|.#....#...|..####.#..|.......##.|........##",
        ".##.......|.####.....|.######...|.########.|.#########|.########.|.######...|.####.....|.##.......|..........",
    };

    private readonly ImageTexture[] _icons = Icons.Select(MakeIcon).ToArray();
    private readonly List<(int Area, CustomArea State)> _undo = new(), _redo = new();
    private readonly int[] _partOf = new int[CustomParts.Groups.Length];

    private Main _main;
    private NesFont _font;
    private LevelStudio _studio;
    private LevelStudio.Pictures _pictures;

    private int _area;
    private Vector2 _camera;
    private int _zoom = 1;
    private Tool _tool;
    private int _group;
    private float _partScroll;
    private CustomParts.Part _stamp;                    // what was copied
    private List<CustomEnemy> _stampEnemies = new();

    private Vector2 _mouse = new(-1, -1);
    private Vector2I _cursor;                           // the tile the next press is about
    private bool _byPad;
    private Tool? _stroke;                              // what is being done while a button is held
    private Vector2I? _last;
    private Vector2I _from;                             // where a copy began
    private Vector2 _held;
    private bool _dragsParts;
    private bool _moved;
    private double _repeat, _sinceSave, _noteLeft;
    private Vector2I _padWas;
    private string _note = "";
    private bool _newer;                                // than the last copy that was kept

    public CustomLevel Made { get; private set; }
    public string File { get; private set; }

    /// <summary>Whether there is something that would be lost.</summary>
    public bool Changed { get; private set; }

    /// <summary>Whether it is on the screen. While trying the level, it only waits.</summary>
    public bool Shown { get; private set; }

    public int AreaNow => _area;
    public bool InJar => _area == Made.Areas.Count;
    public CustomArea Here => InJar ? Made.Jar : Made.Areas[_area];

    /// <summary>The page whose doors are being changed.</summary>
    public int ExitPage { get; private set; }

    private Vector2 View => _main.Menu.ViewSize;
    private Vector2 Edges => _main.TouchControls.PictureInsets; // for a camera or round corners
    private Rect2 Field => new(0, Bar, View.X, View.Y - Bar - PartsBar);
    private float Zoom => Zooms[_zoom];
    private CustomParts.Part[] Parts => CustomParts.Groups[_group].Parts.Where(p => CustomParts.Fits(p, Made.World)).ToArray();
    private CustomParts.Part Part => _stamp ?? Parts[Math.Clamp(_partOf[_group], 0, Parts.Length - 1)];

    public void Initialize(Main main, NesFont font, LevelStudio studio)
    {
        (_main, _font, _studio) = (main, font, studio);
        TextureFilter = TextureFilterEnum.Nearest;
        Visible = false;
    }

    private static ImageTexture MakeIcon(string rows)
    {
        var lines = rows.Split('|');
        var image = Image.CreateEmpty(10, 10, false, Image.Format.Rgba8);

        for (var y = 0; y < 10; y++)
        {
            for (var x = 0; x < 10; x++)
            {
                if (lines[y][x] == '#')
                {
                    image.SetPixel(x, y, Colors.White);
                }
            }
        }

        return ImageTexture.CreateFromImage(image);
    }

    // --- Opening and closing ---------------------------------------------------------

    public void Edit(CustomLevel level, string file)
    {
        (Made, File, Changed, _newer) = (level, file, false, false);
        _undo.Clear();
        _redo.Clear();
        _stamp = null;
        _tool = Tool.Draw;
        _group = 0;
        _sinceSave = 0;
        Array.Clear(_partOf);
        GoToArea(0);
        Come();
    }

    /// <summary>Also back from trying the level.</summary>
    public void Come()
    {
        Shown = Visible = true;
        _stroke = null;
        _held = Vector2.Zero;
    }

    public void Leave() => Shown = Visible = false;

    public void GoToArea(int area)
    {
        _area = Math.Clamp(area, 0, Made.Areas.Count);
        _cursor = area == 0 ? new Vector2I(Made.StartColumn, Made.StartRow) : new Vector2I(8, Here.Rows - 4);
        _pictures = null;
        LookAt(_cursor);
    }

    private void LookAt(Vector2I tile)
    {
        _camera = ((Vector2)tile * Tile) - (Field.Size / Zoom / 2);
        KeepInside();
    }

    public void Touched()
    {
        Changed = _newer = true;
        Made.FixExits();
    }

    /// <summary>Keeps the area as it is now, to go back to.</summary>
    public void Remember()
    {
        _undo.Add((_area, Here.Copy()));
        _redo.Clear();

        if (_undo.Count > MostUndo)
        {
            _undo.RemoveAt(0);
        }
    }

    /// <summary>After an area came or went, its number means another one.</summary>
    public void ForgetSteps()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private void Step(List<(int Area, CustomArea State)> from, List<(int Area, CustomArea State)> to)
    {
        if (from.Count == 0)
        {
            Note("NOTHING MORE");
            return;
        }

        var (area, state) = from[^1];
        from.RemoveAt(from.Count - 1);

        if (area != _area)
        {
            GoToArea(area);
        }

        to.Add((area, Here));

        if (InJar)
        {
            Made.Jar = state;
        }
        else
        {
            Made.Areas[area] = state;
        }

        _pictures = null;
        KeepInside();
        Touched();
    }

    public bool Save()
    {
        if (CustomLevels.Save(Made, File) is not { } path)
        {
            Note("IT COULD NOT BE SAVED");
            return false;
        }

        File = path;
        Changed = false;
        Note("LEVEL SAVED");
        return true;
    }

    private void Note(string text) => (_note, _noteLeft) = (text, NoteTime);

    // --- Every frame -------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (!Shown)
        {
            return;
        }

        _noteLeft -= delta;
        _sinceSave += delta;

        if (_newer && _sinceSave > AutosaveTime && _stroke == null)
        {
            _newer = false;
            _sinceSave = 0;
            CustomLevels.Autosave(Made);
        }

        _pictures = _studio.Get(Made.World, InJar ? 0 : Here.Look, _main.Settings["visuals/style"]) ?? _pictures;

        if (!_main.Menu.IsOpen)
        {
            Scroll(delta);
            MovePad(delta);
        }

        QueueRedraw();
    }

    private void Scroll(double delta)
    {
        if (Input.IsKeyPressed(Key.Ctrl) || Input.IsKeyPressed(Key.Meta))
        {
            return;
        }

        int Down(Key a, Key b) => Input.IsPhysicalKeyPressed(a) || Input.IsKeyPressed(b) ? 1 : 0;
        var way = new Vector2(Down(Key.D, Key.Right) - Down(Key.A, Key.Left), Down(Key.S, Key.Down) - Down(Key.W, Key.Up));
        way += new Vector2(Stick(JoyAxis.RightX), Stick(JoyAxis.RightY));

        if (way != Vector2.Zero)
        {
            _camera += way * (float)(ScrollSpeed * delta) * (Input.IsKeyPressed(Key.Shift) ? 3 : 1) / Zoom;
            KeepInside();
            PointAt(_mouse);
        }
    }

    /// <summary>Whether a controller was used last, and not the mouse.</summary>
    public bool ByPad => _byPad;

    private static IEnumerable<int> Pads => Input.GetConnectedJoypads().DefaultIfEmpty(0);
    private static float Stick(JoyAxis axis) => Pads.Select(pad => Input.GetJoyAxis(pad, axis)).FirstOrDefault(v => Math.Abs(v) > 0.3f);
    private static int Pad(JoyButton less, JoyButton more) => Pads.Sum(pad => (Input.IsJoyButtonPressed(pad, more) ? 1 : 0) - (Input.IsJoyButtonPressed(pad, less) ? 1 : 0));

    private void MovePad(double delta)
    {
        var way = new Vector2I(
            Math.Clamp(Pad(JoyButton.DpadLeft, JoyButton.DpadRight) + MathF.Sign(Stick(JoyAxis.LeftX)), -1, 1),
            Math.Clamp(Pad(JoyButton.DpadUp, JoyButton.DpadDown) + MathF.Sign(Stick(JoyAxis.LeftY)), -1, 1));
        _repeat -= delta;

        if (way == Vector2I.Zero || (way == _padWas && _repeat > 0))
        {
            _padWas = way;
            return;
        }

        _repeat = way == _padWas ? RepeatTime : RepeatDelay;
        _padWas = way;
        _byPad = true;
        _cursor = new Vector2I(Math.Clamp(_cursor.X + way.X, 0, Here.Columns - 1), Math.Clamp(_cursor.Y + way.Y, 0, Here.Rows - 1));

        // The view comes along before the edge.
        var at = PlaceOf(_cursor);
        var room = Field.Grow(-Tile * 2 * Zoom);
        _camera += new Vector2(Beyond(at.X, room.Position.X, room.End.X - (Tile * Zoom)), Beyond(at.Y, room.Position.Y, room.End.Y - (Tile * Zoom))) / Zoom;
        KeepInside();
        GoOn();

        static float Beyond(float at, float from, float to) => at < from ? at - from : at > to ? at - to : 0;
    }

    private void KeepInside()
    {
        var room = Field.Size / Zoom;
        var size = new Vector2(Here.Columns, Here.Rows) * Tile;

        // What is smaller than the view stays in its middle.
        _camera = new Vector2(Inside(_camera.X, size.X, room.X), Inside(_camera.Y, size.Y, room.Y));

        static float Inside(float at, float size, float room) =>
            MathF.Round(size + (Margin * 2) <= room ? (size - room) / 2 : Math.Clamp(at, -Margin, size + Margin - room));
    }

    private Vector2 PlaceOf(Vector2I tile) => (((Vector2)tile * Tile) - _camera) * Zoom + Field.Position;
    private Vector2I TileAt(Vector2 point) => (Vector2I)(((point - Field.Position) / Zoom + _camera) / Tile).Floor();

    // --- Changing the area ----------------------------------------------------------------

    private void PointAt(Vector2 point)
    {
        if (Field.HasPoint(point))
        {
            _cursor = TileAt(point);
        }
    }

    private void Begin(Tool tool)
    {
        _last = null;
        _stroke = tool;
        _from = _cursor;

        switch (tool)
        {
            case Tool.Draw or Tool.Erase:
                Remember();
                GoOn();
                break;

            case Tool.Fill:
                _stroke = null;
                Fill();
                break;

            case Tool.Pick:
                _stroke = null;
                PickUp();
                break;

            case Tool.Start:
                _stroke = null;

                if (_area != 0)
                {
                    Note("THE LEVEL STARTS IN AREA 1");
                }
                else if (Here.Index(_cursor.X, _cursor.Y) >= 0 && _cursor.Y > 0)
                {
                    (Made.StartColumn, Made.StartRow) = (_cursor.X, _cursor.Y);
                    Touched();
                }

                break;

            case Tool.Exits:
                _stroke = null;

                if (InJar)
                {
                    Note("THE PLAYER LEAVES A JAR AT ITS TOP");
                }
                else if (Here.Index(_cursor.X, _cursor.Y) >= 0)
                {
                    ExitPage = Here.PageAt(_cursor.X, _cursor.Y);
                    _main.Menu.OpenExit();
                }

                break;
        }
    }

    /// <summary>Everything between the last tile and this one, so that a quick stroke has no gaps.</summary>
    private void GoOn()
    {
        if (_stroke is not (Tool.Draw or Tool.Erase) || _last == _cursor)
        {
            return;
        }

        var from = _last ?? _cursor;
        var steps = Math.Max(Math.Max(Math.Abs(_cursor.X - from.X), Math.Abs(_cursor.Y - from.Y)), 1);

        for (var i = _last == null ? 0 : 1; i <= steps; i++)
        {
            var at = new Vector2I(Mathf.RoundToInt(Mathf.Lerp(from.X, _cursor.X, (float)i / steps)), Mathf.RoundToInt(Mathf.Lerp(from.Y, _cursor.Y, (float)i / steps)));

            if (_stroke == Tool.Erase)
            {
                Erase(at);
            }
            else if (_last == null ? i == 0 : (at.X - _from.X) % Part.Across == 0 && (at.Y - _from.Y) % Part.Down == 0)
            {
                Place(at);
            }
        }

        _last = _cursor;
        Touched();
    }

    private void Erase(Vector2I at)
    {
        var index = Here.Index(at.X, at.Y);

        // An enemy first, then what is behind it with the next click
        if (index >= 0 && Here.Enemies.RemoveAll(e => e.Column == at.X && e.Row == at.Y) == 0)
        {
            Here.Tiles[index] = CustomArea.Sky;
        }
    }

    private void Place(Vector2I at)
    {
        if (Part.IsEnemy)
        {
            AddEnemy(new CustomEnemy(Part.Enemy, at.X, at.Y));
            return;
        }

        for (var i = 0; i < Part.Tiles.Length; i++)
        {
            var index = Here.Index(at.X + (i % Part.Across), at.Y + (i / Part.Across));

            if (index >= 0)
            {
                Here.Tiles[index] = Part.Tiles[i];
            }
        }

        if (_stamp != null)
        {
            _stampEnemies.ForEach(e => AddEnemy(new CustomEnemy(e.Type, at.X + e.Column, at.Y + e.Row)));
        }
    }

    private void AddEnemy(CustomEnemy enemy)
    {
        if (Here.Index(enemy.Column, enemy.Row) < 0)
        {
            return;
        }

        Here.Enemies.RemoveAll(e => e.Column == enemy.Column && e.Row == enemy.Row);

        if (Here.Enemies.Count >= CustomArea.MostEnemies)
        {
            Note("NO MORE FIT IN THIS AREA");
            return;
        }

        Here.Enemies.Add(enemy);
    }

    private void Fill()
    {
        var start = Here.Index(_cursor.X, _cursor.Y);

        if (start < 0 || Part.IsEnemy)
        {
            return;
        }

        Remember();
        var old = Here.Tiles[start];
        var seen = new HashSet<Vector2I> { _cursor };
        var left = new Queue<Vector2I>(seen);

        while (left.TryDequeue(out var at))
        {
            foreach (var way in new[] { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down })
            {
                if (Here.Index(at.X + way.X, at.Y + way.Y) is >= 0 and var next && Here.Tiles[next] == old && seen.Add(at + way))
                {
                    left.Enqueue(at + way);
                }
            }
        }

        foreach (var at in seen)
        {
            var (x, y) = (Mathf.PosMod(at.X - _cursor.X, Part.Across), Mathf.PosMod(at.Y - _cursor.Y, Part.Down));
            Here.Tiles[Here.Index(at.X, at.Y)] = Part.Tiles[(y * Part.Across) + x];
        }

        Touched();
    }

    private void PickUp()
    {
        var index = Here.Index(_cursor.X, _cursor.Y);

        if (index < 0)
        {
            return;
        }

        var enemy = Here.Enemies.Find(e => e.Column == _cursor.X && e.Row == _cursor.Y);

        for (var group = 0; group < CustomParts.Groups.Length; group++)
        {
            var parts = CustomParts.Groups[group].Parts.Where(p => CustomParts.Fits(p, Made.World)).ToArray();
            var found = Array.FindIndex(parts, p => enemy != null ? p.Enemy == enemy.Type : p.Tiles is { Length: 1 } one && one[0] == Here.Tiles[index]);
            found = found >= 0 || enemy != null ? found : Array.FindIndex(parts, p => p.Tiles?.Contains(Here.Tiles[index]) == true);

            if (found >= 0)
            {
                Choose(group, found);
                _tool = Tool.Draw;
                return;
            }
        }

        _tool = Tool.Erase; // only the sky is not among the parts
    }

    private void Choose(int group, int part)
    {
        _group = Mathf.PosMod(group, CustomParts.Groups.Length);
        _partOf[_group] = Mathf.PosMod(part, Parts.Length);
        _stamp = null;
        var left = _partOf[_group] * PartSize;
        _partScroll = Math.Clamp(_partScroll, left + PartSize - PartsRoom.Size.X, left);
        KeepParts();

        if (_tool is not (Tool.Draw or Tool.Fill))
        {
            _tool = Tool.Draw;
        }
    }

    private void KeepParts() => _partScroll = Math.Clamp(_partScroll, 0, Math.Max(0, (Parts.Length * PartSize) - PartsRoom.Size.X));

    private void EndStroke()
    {
        if (_stroke == Tool.Copy)
        {
            var area = Chosen(_from, _cursor).Intersection(new Rect2I(0, 0, Here.Columns, Here.Rows));

            if (area.HasArea())
            {
                var tiles = new byte[area.Size.X * area.Size.Y];

                for (var i = 0; i < tiles.Length; i++)
                {
                    tiles[i] = Here.Tiles[Here.Index(area.Position.X + (i % area.Size.X), area.Position.Y + (i / area.Size.X))];
                }

                _stamp = new CustomParts.Part("COPY", area.Size.X, tiles);
                _stampEnemies = Here.Enemies.Where(e => area.HasPoint(new Vector2I(e.Column, e.Row)))
                    .Select(e => new CustomEnemy(e.Type, e.Column - area.Position.X, e.Row - area.Position.Y)).ToList();
                _tool = Tool.Draw;
                Note("CHOOSE WHERE TO PUT IT");
            }
        }

        _stroke = null;
        _last = null;
    }

    private static Rect2I Chosen(Vector2I a, Vector2I b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X) + 1, Math.Abs(a.Y - b.Y) + 1);

    // --- Buttons ------------------------------------------------------------------------------

    private int ButtonCount => ToolNames.Length + ActionNames.Length;

    // The menu comes first, where a thumb and the eye find it.
    private Rect2 ButtonAt(int index) => new(Edges.X + 1 + ((index >= ToolNames.Length ? index == ToolNames.Length ? 0 : index : index + 1) * Button), 1, Button - 1, Bar - 2);

    private Rect2 PartsRoom => new(Edges.X + 2, View.Y - 20, View.X - Edges.X - Edges.Y - 4, 20);
    private Rect2 GroupBack => new(Edges.X, View.Y - PartsBar, 16, 13);
    private Rect2 GroupNext => new(GroupBack.End.X + (GroupLetters * 8) + 2, View.Y - PartsBar, 16, 13);
    private static int GroupLetters => Math.Max(9, CustomParts.Groups.Max(g => Language.T(g.Name).Length));

    private void Press(int button)
    {
        if (button < ToolNames.Length)
        {
            _tool = (Tool)button;
            _stamp = _tool is Tool.Draw or Tool.Fill ? _stamp : null;
            Note(ToolNames[button]);
            return;
        }

        switch (button - ToolNames.Length)
        {
            case 0: _main.Menu.OpenEditor(); break;
            case 1: Step(_undo, _redo); break;
            case 2: Step(_redo, _undo); break;
            case 3: ChangeZoom((_zoom + 1) % Zooms.Length, Field.GetCenter()); break;
            case 4: _main.TryLevel(); break;
        }
    }

    private void ChangeZoom(int zoom, Vector2 around)
    {
        var place = ((around - Field.Position) / Zoom) + _camera;
        _zoom = Math.Clamp(zoom, 0, Zooms.Length - 1);
        _camera = place - ((around - Field.Position) / Zoom);
        KeepInside();
    }

    // --- Input ------------------------------------------------------------------------------------

    /// <summary>What is pressed while no menu is open. The place of the mouse is that in the picture.</summary>
    public void HandleInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseMotion motion: MoveMouse(motion); break;
            case InputEventMouseButton { Pressed: true } button: PressMouse(button); break;

            case InputEventMouseButton { Pressed: false }:
                if (_dragsParts && !_moved && PartsRoom.HasPoint(_mouse) && (int)((_mouse.X - PartsRoom.Position.X + _partScroll) / PartSize) is var part && part < Parts.Length)
                {
                    Choose(_group, part);
                }

                _dragsParts = false;
                EndStroke();
                break;

            case InputEventKey { Pressed: true } key: PressKey(key); break;
            case InputEventJoypadButton pad: PressPad(pad); break;
        }
    }

    private void MoveMouse(InputEventMouseMotion motion)
    {
        var way = motion.Position - _mouse;
        _mouse = motion.Position;
        _byPad = false;

        if (_dragsParts)
        {
            _moved |= Math.Abs(_mouse.X - _held.X) > 4;

            if (_moved)
            {
                _partScroll -= way.X;
                KeepParts();
            }
        }
        else if (_stroke == Tool.Hand)
        {
            _camera -= way / Zoom;
            KeepInside();
        }
        else
        {
            PointAt(_mouse);
            GoOn();
        }
    }

    private void PressMouse(InputEventMouseButton button)
    {
        _mouse = button.Position;
        _byPad = false;

        switch (button.ButtonIndex)
        {
            case MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight:
                Wheel(button);
                return;

            case MouseButton.Left when _mouse.Y < Bar:
                for (var i = 0; i < ButtonCount; i++)
                {
                    if (ButtonAt(i).HasPoint(_mouse))
                    {
                        Press(i);
                        return;
                    }
                }

                return;

            case MouseButton.Left when PartsRoom.HasPoint(_mouse):
                (_dragsParts, _moved, _held) = (true, false, _mouse);
                return;

            case MouseButton.Left when _mouse.Y >= Field.End.Y:
                if (GroupBack.HasPoint(_mouse) || (_mouse.X < GroupNext.Position.X && _mouse.X < GroupBack.End.X))
                {
                    ChangeGroup(-1);
                }
                else if (_mouse.X < GroupNext.End.X)
                {
                    ChangeGroup(1);
                }

                return;
        }

        if (!Field.HasPoint(_mouse))
        {
            return;
        }

        PointAt(_mouse);

        switch (button.ButtonIndex)
        {
            case MouseButton.Left when Input.IsKeyPressed(Key.Space): _stroke = Tool.Hand; break;
            case MouseButton.Left: Begin(_tool); break;
            case MouseButton.Right: Begin(Tool.Erase); break;
            case MouseButton.Middle: Begin(Tool.Pick); break;
        }
    }

    private void Wheel(InputEventMouseButton button)
    {
        var up = button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelLeft ? -1 : 1;

        if (_mouse.Y >= Field.End.Y)
        {
            _partScroll += up * PartSize * 2;
            KeepParts();
        }
        else if (button.CtrlPressed)
        {
            ChangeZoom(_zoom - up, _mouse);
        }
        else
        {
            // Along the area, whichever way it goes
            var across = button.ButtonIndex is MouseButton.WheelLeft or MouseButton.WheelRight || Here.Tall == button.ShiftPressed;
            _camera += (across ? new Vector2(up, 0) : new Vector2(0, up)) * Tile * 3 / Zoom;
            KeepInside();
            PointAt(_mouse);
        }
    }

    private void ChangeGroup(int way)
    {
        _group = Mathf.PosMod(_group + way, CustomParts.Groups.Length);
        _partScroll = 0;
        Choose(_group, _partOf[_group]);
    }

    private void PressKey(InputEventKey key)
    {
        if (key.CtrlPressed || key.MetaPressed)
        {
            switch (key.Keycode)
            {
                case Key.Z when key.ShiftPressed: Step(_redo, _undo); break;
                case Key.Z: Step(_undo, _redo); break;
                case Key.Y: Step(_redo, _undo); break;
                case Key.S when !key.Echo: _main.Menu.SaveMade(); break;
                case Key.C when !key.Echo: Press((int)Tool.Copy); break;
            }

            return;
        }

        if (key.Echo)
        {
            return;
        }

        switch (key.Keycode)
        {
            case Key.Escape: _main.Menu.OpenEditor(); break;
            case Key.Enter or Key.KpEnter: _main.TryLevel(); break;
            case Key.Tab: ChangeGroup(key.ShiftPressed ? -1 : 1); break;
            case Key.Q: Choose(_group, _partOf[_group] - 1); break;
            case Key.E: Choose(_group, _partOf[_group] + 1); break;
            case Key.Plus or Key.Equal or Key.KpAdd: ChangeZoom(_zoom + 1, Field.GetCenter()); break;
            case Key.Minus or Key.KpSubtract: ChangeZoom(_zoom - 1, Field.GetCenter()); break;
            case >= Key.Key1 and <= Key.Key8 and var number: Press((int)(number - Key.Key1)); break;
        }
    }

    private void PressPad(InputEventJoypadButton pad)
    {
        _byPad = true;
        _cursor = new Vector2I(Math.Clamp(_cursor.X, 0, Here.Columns - 1), Math.Clamp(_cursor.Y, 0, Here.Rows - 1));

        if (!pad.Pressed)
        {
            if (pad.ButtonIndex is JoyButton.A or JoyButton.B)
            {
                EndStroke();
            }

            return;
        }

        switch (pad.ButtonIndex)
        {
            case JoyButton.A: Begin(_tool == Tool.Hand ? Tool.Draw : _tool); break;
            case JoyButton.B: Begin(Tool.Erase); break;
            case JoyButton.X: Begin(Tool.Pick); break;
            case JoyButton.Y: ChangeGroup(1); break;
            case JoyButton.LeftShoulder: Choose(_group, _partOf[_group] - 1); break;
            case JoyButton.RightShoulder: Choose(_group, _partOf[_group] + 1); break;
            case JoyButton.LeftStick: Press(((int)_tool + 1) % ToolNames.Length); break;
            case JoyButton.RightStick: Step(_undo, _redo); break;
            case JoyButton.Start: _main.Menu.OpenEditor(); break;
            case JoyButton.Back: _main.TryLevel(); break;
        }
    }

    // --- Drawing ---------------------------------------------------------------------------------------

    public override void _Draw()
    {
        if (!Shown)
        {
            return;
        }

        DrawRect(new Rect2(Vector2.Zero, View), new Color("101020"));
        DrawArea();
        DrawBars();

        if (_noteLeft > 0)
        {
            Say(_note, new Vector2((View.X - _font.TextWidth(_note)) / 2, Field.End.Y - 14), Text);
        }
    }

    private void Say(string text, Vector2 at, Color color)
    {
        DrawRect(new Rect2(at - new Vector2(2, 2), new Vector2(_font.TextWidth(text) + 4, 12)), new Color(0, 0, 0, 0.7f));
        _font.Draw(this, text, at, color);
    }

    private void DrawTile(byte tile, Rect2 to, Color tint)
    {
        if (_pictures?.Tiles is { } tiles)
        {
            DrawTextureRectRegion(tiles, to, new Rect2(tile % 16 * Tile, tile / 16 * Tile, Tile, Tile), tint);
        }
        else if (tile != CustomArea.Sky)
        {
            DrawRect(to.Grow(-1), new Color("606080") * tint);
        }
    }

    private void DrawEnemy(int type, Vector2 at, float scale, Color tint, bool fit = false)
    {
        if (_pictures?.Enemies.TryGetValue(type, out var enemy) == true)
        {
            var size = enemy.Picture.GetSize();
            var smaller = fit ? Math.Min(1, Tile / Math.Max(size.X, size.Y)) : 1;
            DrawTextureRect(enemy.Picture, new Rect2(at + (fit ? (new Vector2(Tile, Tile) - (size * smaller)) / 2 : enemy.Offset * scale), size * (fit ? smaller : scale)), false, tint);
            return;
        }

        // Without a picture, the first letter has to do.
        DrawRect(new Rect2(at, new Vector2(Tile, Tile) * scale).Grow(-1), new Color("b02040") * tint);
        _font.Draw(this, Language.T(CustomParts.NameOf(type))[..1], at + new Vector2(4, 4), Text, 1, true);
    }

    private void DrawArea()
    {
        var size = Tile * Zoom;
        var first = TileAt(Field.Position);
        var last = TileAt(Field.End);

        for (var y = Math.Max(0, first.Y); y <= Math.Min(Here.Rows - 1, last.Y); y++)
        {
            for (var x = Math.Max(0, first.X); x <= Math.Min(Here.Columns - 1, last.X); x++)
            {
                var tile = Here.Tiles[Here.Index(x, y)];
                var at = PlaceOf(new Vector2I(x, y));
                DrawTile(tile, new Rect2(at, new Vector2(size, size)), Colors.White);

                if (_zoom > 0 && CustomParts.Hint(tile) is { Length: > 0 } hint)
                {
                    Say(hint, at + new Vector2((size - 8) / 2, 2), Lit);
                }
            }
        }

        if (_main.Settings["custom/grid"] == 1 && _zoom > 0)
        {
            for (var x = Math.Max(0, first.X); x <= Math.Min(Here.Columns, last.X + 1); x++)
            {
                DrawRect(new Rect2(PlaceOf(new Vector2I(x, Math.Max(0, first.Y))), new Vector2(1, (Math.Min(Here.Rows, last.Y + 1) - Math.Max(0, first.Y)) * size)), Line);
            }

            for (var y = Math.Max(0, first.Y); y <= Math.Min(Here.Rows, last.Y + 1); y++)
            {
                DrawRect(new Rect2(PlaceOf(new Vector2I(Math.Max(0, first.X), y)), new Vector2((Math.Min(Here.Columns, last.X + 1) - Math.Max(0, first.X)) * size, 1)), Line);
            }
        }

        foreach (var enemy in Here.Enemies)
        {
            DrawEnemy(enemy.Type, PlaceOf(new Vector2I(enemy.Column, enemy.Row)), Zoom, Colors.White);
        }

        DrawPages();

        if (_area == 0)
        {
            var flag = PlaceOf(new Vector2I(Made.StartColumn, Made.StartRow));
            DrawRect(new Rect2(flag - new Vector2(0, size), new Vector2(size, size * 2)), new Color(0.2f, 1, 0.3f, 0.35f));
            DrawTextureRect(_icons[(int)Tool.Start], new Rect2(flag + (new Vector2(3, -5) * Zoom), new Vector2(10, 10) * Zoom), false, Text);
        }

        DrawCursor(size);
    }

    /// <summary>Where one page ends, and where its doors go.</summary>
    private void DrawPages()
    {
        for (var page = 0; page < Here.Pages && !InJar; page++)
        {
            var at = PlaceOf(Here.Tall ? new Vector2I(0, page * CustomArea.Down) : new Vector2I(page * CustomArea.Across, 0));
            var size = new Vector2(CustomArea.Across, CustomArea.Down) * Tile * Zoom;

            if (page > 0)
            {
                DrawRect(new Rect2(at, Here.Tall ? new Vector2(size.X, 1) : new Vector2(1, size.Y)), PageLine);
            }

            if (_tool == Tool.Exits)
            {
                var exit = Made.Exit(Here.Exits[page]);
                Say(Zoom < 1 ? $"{page + 1}>{(exit / 10) + 1}.{(exit % 10) + 1}" : Language.T($"PAGE {page + 1} > AREA {(exit / 10) + 1}") + $".{(exit % 10) + 1}", new Vector2(at.X + 4, Math.Max(at.Y, Field.Position.Y) + 4), Lit);
            }
        }
    }

    private void DrawCursor(float size)
    {
        if ((!_byPad && !Field.HasPoint(_mouse)) || _main.Menu.IsOpen || (_tool == Tool.Hand && !_byPad))
        {
            return;
        }

        if (_stroke == Tool.Copy)
        {
            var area = Chosen(_from, _cursor);
            DrawRect(new Rect2(PlaceOf(area.Position), (Vector2)area.Size * size), new Color(Lit, 0.3f));
            return;
        }

        var part = Part;
        var draws = _tool == Tool.Draw && _stroke == null;

        if (draws && part.IsEnemy)
        {
            DrawEnemy(part.Enemy, PlaceOf(_cursor), Zoom, new Color(1, 1, 1, 0.6f));
        }
        else if (draws)
        {
            for (var i = 0; i < part.Tiles.Length; i++)
            {
                DrawTile(part.Tiles[i], new Rect2(PlaceOf(_cursor + new Vector2I(i % part.Across, i / part.Across)), new Vector2(size, size)), new Color(1, 1, 1, 0.6f));
            }
        }

        DrawRect(new Rect2(PlaceOf(_cursor), draws && !part.IsEnemy ? new Vector2(part.Across, part.Down) * size : new Vector2(size, size)), Lit, false, 1);
    }

    private void DrawBars()
    {
        DrawRect(new Rect2(0, 0, View.X, Bar), BarColor);
        DrawRect(new Rect2(0, Field.End.Y, View.X, PartsBar), BarColor);

        for (var i = 0; i < ButtonCount; i++)
        {
            var at = ButtonAt(i);
            var on = i < ToolNames.Length && (int)_tool == i;
            var off = (i == ToolNames.Length + 1 && _undo.Count == 0) || (i == ToolNames.Length + 2 && _redo.Count == 0);
            DrawRect(at, on ? Lit : new Color("303058"));
            DrawTextureRect(_icons[i], new Rect2(at.Position + new Vector2(3, 3), new Vector2(10, 10)), false, on ? BarColor : off ? new Color(Dim, 0.4f) : Text);
        }

        // Which area this is, where there is room for it
        var title = InJar ? "JAR" : $"AREA {_area + 1}";
        var right = View.X - Edges.Y - 4 - _font.TextWidth(title);

        if (right > ButtonAt(ButtonCount - 1).End.X + 6)
        {
            _font.Draw(this, title, new Vector2(right, 5), Changed ? Lit : Dim);
        }

        var top = Field.End.Y + 3;
        var group = CustomParts.Groups[_group].Name;
        _font.Draw(this, "<", new Vector2(GroupBack.Position.X + 4, top), Lit);
        _font.Draw(this, group, new Vector2((GroupBack.End.X + GroupNext.Position.X - _font.TextWidth(group)) / 2, top), Text);
        _font.Draw(this, ">", new Vector2(GroupNext.Position.X + 4, top), Lit);

        // What the mouse is on, or what is chosen
        var parts = Parts;
        var under = PartsRoom.HasPoint(_mouse) && !_byPad ? (int)((_mouse.X - PartsRoom.Position.X + _partScroll) / PartSize) : -1;
        var name = Language.T(under >= 0 && under < parts.Length ? parts[under].Name : Part.Name);
        var room = Math.Max(0, (int)((View.X - Edges.Y - GroupNext.End.X - 8) / 8));
        name = name.Length > room ? name[..room] : name;
        _font.Draw(this, name, new Vector2(View.X - Edges.Y - 4 - (name.Length * 8), top), Dim, 1, true);

        for (var i = 0; i < parts.Length; i++)
        {
            var at = new Vector2(PartsRoom.Position.X + (i * PartSize) - _partScroll, PartsRoom.Position.Y + 1);

            if (at.X < PartsRoom.Position.X - PartSize || at.X > PartsRoom.End.X)
            {
                continue;
            }

            if (_stamp == null && i == _partOf[_group])
            {
                DrawRect(new Rect2(at, new Vector2(PartSize, PartSize)), Lit);
            }

            DrawPart(parts[i], at + Vector2.One);
        }
    }

    private void DrawPart(CustomParts.Part part, Vector2 at)
    {
        if (part.IsEnemy)
        {
            DrawRect(new Rect2(at, new Vector2(Tile, Tile)), new Color("404070"));
            DrawEnemy(part.Enemy, at, 1, Colors.White, true);
            return;
        }

        var size = (float)Tile / Math.Max(part.Across, part.Down);
        var corner = at + ((new Vector2(Tile, Tile) - (new Vector2(part.Across, part.Down) * size)) / 2);

        for (var i = 0; i < part.Tiles.Length; i++)
        {
            DrawTile(part.Tiles[i], new Rect2(corner + (new Vector2(i % part.Across, i / part.Across) * size), new Vector2(size, size)), Colors.White);
        }

        if (part.Tiles.Length == 1 && CustomParts.Hint(part.Tiles[0]) is { Length: > 0 } hint)
        {
            Say(hint, at + new Vector2(4, 1), Lit);
        }
    }
}
