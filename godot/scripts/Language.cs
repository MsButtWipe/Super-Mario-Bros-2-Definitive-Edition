using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Smb2Godot;

/// <summary>
/// Puts texts into the chosen language. The English text is what a text is
/// looked up by, so everything else in the game can go on using that. The
/// texts are in styles/languages.tsv, one on each line.
/// </summary>
public static class Language
{
    /// <summary>As the languages call themselves, in the order of the setting.</summary>
    public static readonly string[] Names =
    {
        "ENGLISH", "FRANÇAIS", "ESPAÑOL", "DEUTSCH", "ITALIANO", "PORTUGUÊS", "POLSKI", "TÜRKÇE", "РУССКИЙ", "にほんご", "FILIPINO", "INDONESIA",
    };

    private const string File = "res://styles/languages.tsv";
    private const int MostKept = 3000; // texts with a clock in them are always new

    // In these, a part can be any text. Elsewhere a part has to be a number.
    private static readonly string[] WithNames =
    {
        "MADE {0}", "{0} JOINED", "{0} LEFT", "{0} STARTED {1}", "{0} HAS ANOTHER VERSION", "SECOND PLAYER ON THIS KEYBOARD: PRESS {0}.",
        "PLAYERS {0} OF {1}: {2}", "PLAYER {0}: {1}", "FILE {0} - {1}", "{0} IS OUT!", "{0} IS THERE", "{0} WON", "{0} PICKS",
        "PICKED BY {0}!", "BY {0}",
    };

    private sealed record Pattern(Regex English, string Text);

    private static readonly Dictionary<string, string> Texts = new(), Kept = new();
    private static readonly List<Pattern> Patterns = new();

    public static int Now { get; private set; }

    /// <summary>Tells of texts that have no translation, for tests.</summary>
    public static Action<string> Missing { get; set; }

    public static void Use(int language)
    {
        if (language == Now)
        {
            return;
        }

        Now = language;
        Texts.Clear();
        Kept.Clear();
        Patterns.Clear();

        if (language == 0)
        {
            return;
        }

        foreach (var line in FileAccess.GetFileAsString(File).Split('\n').Skip(1))
        {
            var parts = line.TrimEnd('\r').Split('\t');

            if (parts.Length != Names.Length)
            {
                continue;
            }

            var (english, text) = (parts[0], parts[language] == "" ? parts[0] : parts[language]);

            if (!english.Contains("{0}"))
            {
                Texts[english] = text;
                continue;
            }

            var part = 0;
            var names = WithNames.Contains(english);
            var pattern = Regex.Replace(Regex.Escape(english), @"\\\{(\d)}", m =>
            {
                part++;
                var number = !names || (part == 1 && (english.StartsWith("PLAYER") || english.StartsWith("FILE")));
                return number ? @"([\d.:/,*%-]+(?: [\d:]+)?)" : "(.+)";
            });
            Patterns.Add(new Pattern(new Regex("^" + pattern + "$", RegexOptions.CultureInvariant), text));
        }
    }

    /// <summary>A text in the chosen language, or as it is if there is none.</summary>
    public static string T(string english)
    {
        if (Now == 0 || string.IsNullOrEmpty(english))
        {
            return english;
        }

        if (!Kept.TryGetValue(english, out var text))
        {
            if (Kept.Count > MostKept)
            {
                Kept.Clear();
            }

            Kept[english] = text = Find(english) ?? english;
        }

        return text;
    }

    private static string Find(string english)
    {
        if (english.StartsWith("< ") && english.EndsWith(" >") && english.Length > 4)
        {
            return "< " + T(english[2..^2]) + " >";
        }

        // Longer texts are cut into lines where they fit in English.
        var key = english.Contains('\n') ? string.Join(' ', english.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) : english;

        if (Texts.TryGetValue(key, out var text))
        {
            return text;
        }

        if (key.Any(char.IsAsciiLetter))
        {
            foreach (var pattern in Patterns)
            {
                if (pattern.English.Match(key) is { Success: true } match)
                {
                    var parts = match.Groups.Values.Skip(1).Select(g => (object)Part(g.Value)).ToArray();
                    return string.Format(pattern.Text, parts);
                }
            }

            Missing?.Invoke(key);
        }

        return null;
    }

    // Such as which keyboard a player has, or that a file is new
    private static string Part(string english) => Texts.TryGetValue(english, out var text) ? text : Patterns.Where(p => p.English.IsMatch(english)).Select(_ => Find(english)).FirstOrDefault() ?? english;

    /// <summary>
    /// A longer text in lines that fit. An empty line stays one, and English
    /// keeps its own lines. What has no translation as a whole is looked up line by line.
    /// </summary>
    public static List<string> Lines(string text, int letters)
    {
        if (Now == 0)
        {
            return text.Split('\n').SelectMany(line => Wrapped(line, letters)).ToList();
        }

        var lines = new List<string>();

        foreach (var part in text.Split("\n\n"))
        {
            if (lines.Count > 0)
            {
                lines.Add("");
            }

            lines.AddRange(Find(part) is { } whole ? Wrapped(whole, letters) : part.Split('\n').SelectMany(line => Wrapped(T(line), letters)));
        }

        return lines;
    }

    /// <summary>Whole words in lines. Japanese has no spaces, so it can be cut almost anywhere.</summary>
    public static List<string> Wrapped(string text, int letters)
    {
        var lines = new List<string> { "" };

        foreach (var word in text.Split(' '))
        {
            var rest = word;
            var space = lines[^1] == "" ? 0 : 1;
            var free = letters - lines[^1].Length - space;

            if (rest.Length > free && CutIn(rest, free) is > 0 and var first)
            {
                lines[^1] += new string(' ', space) + rest[..first];
                rest = rest[first..];
                lines.Add("");
            }
            else if (rest.Length > free && space == 1)
            {
                lines.Add("");
            }

            while (rest.Length > letters)
            {
                var cut = CutIn(rest, letters) is > 0 and var good ? good : letters;
                lines[^1] = rest[..cut];
                rest = rest[cut..];
                lines.Add("");
            }

            lines[^1] += (lines[^1] == "" ? "" : " ") + rest;
        }

        return lines;
    }

    /// <summary>Where a word without spaces can be cut, at most after so many letters.</summary>
    private static int CutIn(string word, int most)
    {
        for (var i = Math.Min(most, word.Length - 1); i > 0; i--)
        {
            if (word[i] >= 0x3000 && word[i - 1] >= 0x3000 && !"、。」・ーっゃゅょァィェォッャュョ!?".Contains(word[i]) && word[i - 1] != '「')
            {
                return i;
            }
        }

        return 0;
    }
}
