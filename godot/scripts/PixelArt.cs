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

    // Colors for each visual style: Classic (NES), All-Stars, Advance.
    // k outline, w white, r/s main color and its shade, y shine, o second color, g gray
    private static readonly Dictionary<string, string[]> Colors = new()
    {
        ["coin"] = new[]
        {
            "k000000 rf73910 sf73910 yffd8a0",
            "k400000 rf83018 sb01010 yffd0b0",
            "k500000 rff4030 sc81818 yffe0c8",
        },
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
        ["robirdo"] = new[]
        {
            "k000000 rff38c0 sff38c0 yffb8d8 wfefefe g626262 of73910",
            "k300828 rf060b0 sb03080 yffc0e8 wf8f8f8 g7878a0 oe83020",
            "k401030 rff78c0 sd04890 yffd8f0 wffffff g8890b8 off5038",
        },
    };

    private static readonly Dictionary<string, string[]> Art = new()
    {
        ["coin"] = new[]
        {
            "....kkkkkk....",
            "..kkrrrrrrkk..",
            ".krryyyyyrrsk.",
            ".kryyrrrrsrsk.",
            "kryyrrkkrrsrsk",
            "kryrrkrrkrrssk",
            "kryrrkrrkrrssk",
            "kryrrkkkkrrssk",
            "kryrrkrrkrrssk",
            "kryrrkrrkrrssk",
            "krrrrrrrrrrssk",
            ".krrrrrrrrssk.",
            ".krssrrrrsssk.",
            "..kksssssskk..",
            "....kkkkkk....",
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

        var rows = Art[name == "birdo_egg" ? "egg" : name];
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
    public static void Set(string name, int style, ImageTexture texture) => Made[(name, style)] = texture;
}
