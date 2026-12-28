"""Lists the game's texts that have no line in godot/styles/languages.tsv yet.

It reads the strings out of the C# files, with {0}, {1} for the parts that
change. Not all it finds is a text, so look through the list.
"""
import pathlib
import re

ROOT = pathlib.Path(__file__).resolve().parent.parent / "godot"
SKIP = {"DevTools.cs", "Smb2Code.cs", "NesLetters.cs", "PixelArt.cs", "Language.cs", "AdvanceLayout.cs", "HostCode.cs"}


def scan(code, i, found, inside):
    """Collects the strings from here on. Inside a string's braces, up to the closing one."""
    depth = 0
    while i < len(code):
        two = code[i:i + 2]
        if two == "//":
            i = code.find("\n", i)
            if i < 0:
                return len(code)
        elif two == "/*":
            i = code.find("*/", i) + 2
        elif code[i] == "'":
            i = code.index("'", i + (3 if code[i + 1] == "\\" else 2)) + 1
        elif code[i:i + 3] == '"""':
            i = code.index('"""', i + 3) + 3
        elif code[i] == '"' or two in ('$"', '@"'):
            i = read(code, i, found)
        elif inside and code[i] == "}" and depth == 0:
            return i + 1
        else:
            depth += (code[i] == "{") - (code[i] == "}")
            i += 1
    return i


def read(code, i, found):
    inserts, verbatim = code[i] == "$", code[i] == "@"
    i += 1 if code[i] == '"' else 2
    text, part = "", 0
    while code[i] != '"':
        if code[i] == "\\" and not verbatim:
            text += {"n": "\n"}.get(code[i + 1], code[i + 1])
            i += 2
        elif inserts and code[i:i + 2] in ("{{", "}}"):
            text += code[i]
            i += 2
        elif inserts and code[i] == "{":
            i = scan(code, i + 1, found, True)
            text += "{%d}" % part
            part += 1
        else:
            text += code[i]
            i += 1
    found.append(text)
    return i + 1


def strings(code):
    found = []
    scan(code, 0, found, False)
    return found


def main():
    known = {l.split("\t")[0] for l in (ROOT / "styles/languages.tsv").read_text("utf-8").splitlines()}
    seen = set()
    for file in sorted((ROOT / "scripts").glob("*.cs")):
        if file.name in SKIP:
            continue
        for text in strings(file.read_text("utf-8-sig")):
            key = " ".join(p.strip() for p in text.split("\n") if p.strip())
            plain = re.sub(r"\{\d}", "", key)
            if len(re.findall(r"[A-Z]", plain)) < 2 or re.search(r"[a-z_/|#=\\]", plain.replace("WI-FI/LAN", "")) or key in known or key in seen:
                continue
            seen.add(key)
            print(f"{file.name}\t{key}")


if __name__ == "__main__":
    main()
