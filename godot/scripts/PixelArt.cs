using Godot;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>
/// Pictures the port adds to the game, drawn as text: each letter is a color,
/// a dot is see-through. Colors follow the visual style.
/// </summary>
public static class PixelArt
{
    private static readonly Dictionary<(string, int), ImageTexture> Made = new();

    private static readonly string[] AceCoin =
    {
        "k000000 rd82800 yf0bc3c",
        "k000000 s980810 g500000 re83020 yf8c830 lf8f0a0 wf8f8f8 of08028",
        "kb80810 sb80810 g681800 rf85850 yf8e848 lf8f898 wf8f8f8 of89838",
    };

    // Colors for each visual style: Classic (NES), All-Stars, Advance.
    // k outline, w white, r/s main color and its shade, y shine, o second color, g gray
    private static readonly Dictionary<string, string[]> Colors = new()
    {
        ["ace_coin"] = AceCoin,
        ["hud_ace"] = AceCoin,
        ["egg"] = new[]
        {
            "k000000 wfefefe sfefefe r1a912e",
            "k103818 wf8f8f8 sc0d0c8 r30b038",
            "k184020 wffffff sd0e0d0 r48c848",
        },
        ["birdo_egg"] = new[]
        {
            "k000000 wfefefe sffb8d8 rfefefe",
            "k300828 wf8f8f8 sd8b8c8 rf0e0e8",
            "k401030 wffffff se0c0d0 rf8e8f0",
        },
        ["hud_life"] = new[] { "k000000 rd82800 wfefefe sfefefe", "k000000 re01818 wf8f8f8 sf8d8a8", "k000000 rf03028 wffffff sffe0b0" },
        ["hud_coin"] = new[] { "k000000 yf0bc3c wfefefe s886600", "k000000 yf8c020 wf8f8c0 sc07800", "k000000 yffd038 wffffd0 sd89010" },
        ["hud_cherry"] = new[] { "k000000 rd82800 sd82800 wfefefe g00a800", "k000000 re02020 s981010 wf8c8c8 g20a030", "k000000 rf83840 sb82028 wffd8d8 g40c048" },
        ["item_mushroom"] = new[] { "k000000 rd82800 wfefefe sf0bc3c", "k000000 re01818 wf8f8f8 sf8d8a8", "k000000 rf03028 wffffff sffe0b0" },
        ["item_star"] = new[] { "k000000 yf0bc3c wfefefe s886600", "k000000 yf8c020 wf8f8c0 sc07800", "k000000 yffd038 wffffd0 sd89010" },
        ["item_watch"] = new[] { "k000000 rd82800 wfefefe sbcbcbc", "k000000 re02020 wf8f8f8 sa8b0c0", "k000000 rf83840 wffffff sb0b8d0" },
        ["item_pow"] = new[] { "k000000 b0058f8 wfefefe s0000bc", "k101040 b3868e0 wf8f8f8 s203890", "k101848 b4880f8 wffffff s2850b0" },
        ["hud_clock"] = new[] { "k000000 wfefefe", "k000000 wf8f8f8", "k000000 wffffff" },
        // Take the color of the player they point to: only the light and dark of it is here
        ["marker"] = new[] { "k000000 rffffff sffffff yffffff", "k000000 rf0f0f0 s989898 yffffff", "k303030 re8e8e8 sb0b0b0 yffffff" },
        ["robirdo"] = new[]
        {
            "k000000 rff38c0 sff38c0 yffb8d8 wfefefe g626262 of73910",
            "k300828 rf060b0 sb03080 yffc0e8 wf8f8f8 g7878a0 oe83020",
            "k401030 rff78c0 sd04890 yffd8f0 wffffff g8890b8 off5038",
        },
    };

    private static readonly Dictionary<string, string[]> Art = new()
    {
        ["item_mushroom"] = new[]
        {
            "....kkkkkk....",
            "..kkrrwwrrkk..",
            ".krrrwwwwrrrk.",
            ".krrrwwwwrrrk.",
            "krwwrrwwrrwwrk",
            "kwwwwrrrrwwwwk",
            "kwwwwrrrrwwwwk",
            "krwwrrrrrrwwrk",
            "krrkkkkkkkkrrk",
            ".kkssksskksskk",
            "..ksskssksssk.",
            "..kssssssssk..",
            "..kssssssssk..",
            "...kkkkkkkk...",
        },
        ["item_star"] = new[]
        {
            "......kk......",
            ".....kyyk.....",
            ".....kyyk.....",
            "....kywyyk....",
            "kkkkkwyyykkkkk",
            "kywyyyyyyyyysk",
            ".kyyykyykyysk.",
            "..kyykyykysk..",
            "..kyyyyyyysk..",
            "..kyyyyyyysk..",
            ".kyyyyyyyyysk.",
            ".kyyyskksyysk.",
            "kyyskk..kkyysk",
            "kkkk......kkkk",
        },
        ["item_watch"] = new[]
        {
            ".....kkkk.....",
            ".....krrk.....",
            "......kk......",
            "....kkkkkk....",
            "..kksssssskk..",
            ".kswwwkwwwwsk.",
            ".kwwwwkwwwwwk.",
            "kswwwwkwwwwwsk",
            "kswwwwkkkkwwsk",
            "kswwwwwwwwwwsk",
            ".kwwwwwwwwwwk.",
            ".kswwwwwwwwsk.",
            "..kksssssskk..",
            "....kkkkkk....",
        },
        ["item_pow"] = new[]
        {
            "kkkkkkkkkkkkkk",
            "kbbbbbbbbbbbsk",
            "kbbbbbbbbbbbsk",
            "kwwwbwwwbwbwsk",
            "kwbwbwbwbwbwsk",
            "kwwwbwbwbwbwsk",
            "kwbbbwbwbwwwsk",
            "kwbbbwwwbwbwsk",
            "kbbbbbbbbbbbsk",
            "kbbbbbbbbbbbsk",
            "kbbbbbbbbbbbsk",
            "kbbbbbbbbbbbsk",
            "kssssssssssssk",
            "kkkkkkkkkkkkkk",
        },
        // Beside the numbers of the modern HUD
        ["hud_life"] = new[]
        {
            "..kkkkk..",
            ".krrwrrk.",
            "krrwwwrrk",
            "kwrrwrrwk",
            "kwwrrrwwk",
            ".kkkkkkk.",
            ".kskskwk.",
            ".kwwwwwk.",
            "..kkkkk..",
        },
        ["hud_coin"] = new[]
        {
            "..kkkkk..",
            ".kwyyysk.",
            ".kwykysk.",
            ".kwykysk.",
            ".kwykysk.",
            ".kwykysk.",
            ".kwykysk.",
            ".kyyyssk.",
            "..kkkkk..",
        },
        ["hud_cherry"] = new[]
        {
            "....kkkk.",
            "...kggk..",
            "..kgkgk..",
            ".kgk.kgk.",
            "kkkkkkkkk",
            "krrkkrrrk",
            "kwrrkwrrk",
            "krrskrrsk",
            ".kkk.kkk.",
        },
        ["hud_clock"] = new[]
        {
            "...kkk...",
            ".kkwwwkk.",
            ".kwwkwwk.",
            "kwwwkwwwk",
            "kwwwkkwwk",
            "kwwwwwwwk",
            ".kwwwwwk.",
            ".kkwwwkk.",
            "...kkk...",
        },
        // The one of Super Mario Advance. The other styles have their own.
        ["ace_coin"] = new[]
        {
            ".....ssssss.....",
            "...ssslyyysss...",
            "..sslyrrrrrrss..",
            "..slrrrrrrrrrs..",
            ".ssyrrwwyosrrss.",
            ".slrrwyrrrssrrs.",
            ".syrwyrrrrrsrrs.",
            "ssyryrrggrrssrss",
            "syyryrgrryrrsros",
            "syryrgrrrryrsros",
            "syryrgrrrryrsrys",
            "syryrgrrrryrsyys",
            "syryryywwyyrsyos",
            "syryrrrrrryrsros",
            "syrorgggggyrsrws",
            "syryrgrrrryrswws",
            "ssyyrgrrrryrswss",
            ".syyrgryyryrsws.",
            ".syrssyyrosssrs.",
            ".ssrrysssssyrss.",
            "..sryyroyyyros..",
            "..ssyrryyyross..",
            "...ssswwwrsss...",
            ".....ssssss.....",
        },
        ["ace_coin:0"] = new[]
        {
            ".....kkkkkk.....",
            "...kkrrrrrrkk...",
            "..krryyyyrrrrk..",
            ".krryrrrrrrrrrk.",
            ".kryrrkkkkrrrrk.",
            "krryrkyyyykrrrrk",
            "kryrkyyyyyykrrrk",
            "kryrkyykkyykrrrk",
            "kryrkyykkyykrrrk",
            "kryrkyykkyykrrrk",
            "kryrkyykkyykrrrk",
            "kryrkyykkyykrrrk",
            "kryrkyyyyyykrrrk",
            "kryrkyyyyyykrrrk",
            "kryrkyykkyykrrrk",
            "kryrkyykkyykrrrk",
            "krrykyykkyykrrrk",
            ".krykyykkyykryk.",
            ".krrkkkkkkkkryk.",
            ".krrrrrrrrrrryk.",
            "..krrrrrrrrryk..",
            "..kkrrrrryyykk..",
            "...kkkrrrrkkk...",
            ".....kkkkkk.....",
        },
        ["ace_coin:1"] = new[]
        {
            ".....kkkkkk.....",
            "...kkslyyyskk...",
            "..kslyrrrrrrsk..",
            "..klrrrrrrrrrk..",
            ".ksyrrwwyosrrsk.",
            ".klrrwyrrrssrrk.",
            ".kyrwyrrrrrsrrk.",
            "ksyryrrggrrssrsk",
            "kyyryrgrryrrsrok",
            "kyryrgrrrryrsrok",
            "kyryrgrrrryrsryk",
            "kyryrgrrrryrsyyk",
            "kyryryywwyyrsyok",
            "kyryrrrrrryrsrok",
            "kyrorgggggyrsrwk",
            "kyryrgrrrryrswwk",
            "ksyyrgrrrryrswsk",
            ".kyyrgryyryrswk.",
            ".kyrssyyrosssrk.",
            ".ksrrysssssyrsk.",
            "..kryyroyyyrok..",
            "..ksyrryyyrosk..",
            "...kkswwwrskk...",
            ".....kkkkkk.....",
        },
        ["hud_ace"] = new[]
        {
            "...kkkk...",
            ".kkyyyrkk.",
            ".kyrrrrrk.",
            "kyrrrrrrrk",
            "kyrrkkrrrk",
            "kyrkrrkrrk",
            "kyrkrrkrrk",
            "kyrkkkkrrk",
            "kyrkrrkrrk",
            "kyrkrrkrrk",
            "kyrrrrrrrk",
            "krrrrrrrrk",
            ".krrrrryk.",
            ".kkrryykk.",
            "...kkkk...",
        },
        ["egg"] = new[]
        {
            ".....kkkk.....",
            "...kkwwwwkk...",
            "..kwwwwwwwwk..",
            "..kwwwrrwwwk..",
            ".kwwwrrrrwwsk.",
            ".kwwwrrrrwwsk.",
            "kwwwwwrrwwwwsk",
            "krrwwwwwwwwwsk",
            "krrrwwwwwwrrsk",
            "krrrwwwwwrrrsk",
            "krrwwrrwwrrrsk",
            ".kwwrrrrwwrsk.",
            ".kwwwrrrwwssk.",
            "..kswwwwwssk..",
            "...kksssskk...",
            ".....kkkk.....",
        },
        // Pointing right
        ["marker"] = new[]
        {
            "kkk......",
            "kykkk....",
            "kyyrkkk..",
            "krrrrrkkk",
            "krrrrrrrk",
            "krrrrskkk",
            "krsskkk..",
            "kskkk....",
            "kkk......",
        },
        // Facing left
        ["robirdo"] = new[]
        {
            "..................ooo...........",
            ".................okkkoo.........",
            ".................okooko.oo......",
            "..............kkkkkkookokko.....",
            "...........kkkrryyyrkkkoookoo...",
            "..........krrryyyyrrrrkokkoko...",
            ".........krrryywwwkrrrrkkooko...",
            ".........krrryywkwkrrrrskoko....",
            "....kkkkkkrrrrywkwkrrrrsk.o.....",
            "..kkrryyyrrrrrrrwkrrrrrsk.......",
            ".krrkkyyrrrrrrrrrrrrrrrssk......",
            "krrkggkrrrrkrrrrrrrrrrrssk......",
            "krrkggkrrrrkrrrrrrrrrrrssk......",
            ".krrkkrrrrrrrrrrrrrrrrsssk......",
            ".kkrrrrrssssssrrrrrrrssssk......",
            "...kkkkkkkkkkksrrrrrrssskk......",
            ".............kssrrrrssskgk......",
            "............kgkkkkkkkkkggk......",
            "............kwggggggggggk.......",
            "...........krrkkkkkkkkkkrk......",
            "..........krrryyyrrrrrrrssk.....",
            ".........krryyyyyyrrrrrrrssk....",
            ".kkk....krrywwwwwwyrrrrrrrssk...",
            "krrrkkkkrrywwwwwwwwyrrrrrrssk...",
            "krrrrrrrrrywwwwwwwwyrrkrrrrssk..",
            ".kksssssrrywwwwwwwwyrrrkrrrssk..",
            "...kkkkksrywwwwwwwwyrrrrkrrssk..",
            "........ksrywwwwwwyrrrrrrrrssk..",
            "........kksrrwwwwyrrrrrrrrrsssk.",
            ".........kkssrrrrrrrrrrrrrssskrk",
            "..........kkkssssrrrrrrrssskkrrk",
            ".........kgkkkkkkkkkkkkkkkkgksk.",
            ".........kggkk........kkggggkk..",
            "........kkrrrrk......krrrrrkk...",
            ".......krryyyrrk....krryyyrrk...",
            "......krryyyyrrsk..krryyyyrrsk..",
            ".....krrrrrrrrssk.krrrrrrrrssk..",
            ".....kssssssssssk.kssssssssssk..",
            "......kkkkkkkkkk...kkkkkkkkkk...",
        },
    };

    public static ImageTexture Get(string name, int style)
    {
        style = Math.Clamp(style, 0, 2);

        if (Made.TryGetValue((name, style), out var texture))
        {
            return texture;
        }

        var rows = Art.TryGetValue($"{name}:{style}", out var own) ? own : Art[name == "birdo_egg" ? "egg" : name];
        var image = Image.CreateEmpty(rows[0].Length, rows.Length, false, Image.Format.Rgba8);
        var colors = new Dictionary<char, Color>();

        foreach (var color in Colors[name][style].Split(' '))
        {
            colors[color[0]] = new Color(color[1..]);
        }

        for (var y = 0; y < rows.Length; y++)
        {
            for (var x = 0; x < rows[y].Length; x++)
            {
                image.SetPixel(x, y, colors.TryGetValue(rows[y][x], out var color) ? color : new Color(0, 0, 0, 0));
            }
        }

        return Made[(name, style)] = ImageTexture.CreateFromImage(image);
    }

    /// <summary>Uses another picture for a style, such as one from Super Mario Advance.</summary>
    /// <summary>The shape of a picture in white, to put behind it.</summary>
    public static ImageTexture Outline(string name)
    {
        if (!Made.TryGetValue((name, -1), out var texture))
        {
            var rows = Art[name];
            var image = Image.CreateEmpty(rows[0].Length, rows.Length, false, Image.Format.Rgba8);

            for (var y = 0; y < rows.Length; y++)
            {
                for (var x = 0; x < rows[y].Length; x++)
                {
                    image.SetPixel(x, y, new Color(1, 1, 1, rows[y][x] == '.' ? 0 : 1));
                }
            }

            Made[(name, -1)] = texture = ImageTexture.CreateFromImage(image);
        }

        return texture;
    }

    public static void Set(string name, int style, ImageTexture texture) => Made[(name, style)] = texture;
}
