"""Writes godot/scripts/Smb2Code.cs: where the routines the port hooks into or
calls are in the ROM, with a byte pattern for each so that other revisions and
mods, where they moved, work too. Needs the built disassembly in smb2-xkeeper.

Usage: python tools/make_code_table.py
"""
import pathlib
import re

ROOT = pathlib.Path(__file__).resolve().parent.parent
BIN = ROOT / "smb2-xkeeper" / "bin"

# name = label, or label > text: the first line after the label with that text.
# Widescreen ones come first; the rest is for playing together. Names with ? in
# front are for extras: a game without them can still do everything else.
ROUTINES = [line.split("=", 1) for line in (pathlib.Path(__file__).with_name("code_table.txt")).read_text().splitlines()
            if "=" in line and not line.startswith("#")]

SIZES = [int(c) for c in (
    "1200222012103330" "2200222013103330" "3200222012103330" "2200222013103330"
    "1200222012103330" "2200222013103330" "1200222012103330" "2200222013103330"
    "2200222010103330" "2200222013100300" "2220222012103330" "2200222013103330"
    "2200222012103330" "2200222013103330" "2200222012103330" "2200222013103330")]

prg = (BIN / "smb2.nes").read_bytes()[16:16 + 0x20000]

labels = {}
for bank in range(8):
    for line in (BIN / f"smb2.nes.{bank}.nl").read_text(errors="replace").splitlines():
        m = re.match(r"\$([0-9A-F]+)#(\w+)#", line)
        if m:
            labels.setdefault(m[2], (bank, int(m[1], 16)))

listing = (BIN / "smb2.lst").read_text(errors="replace").splitlines()
label_line = {}
for i, line in enumerate(listing):
    m = re.match(r"[0-9A-F]{5}\s+(\w+):", line)
    if m:
        label_line.setdefault(m[1], i)


def bank_of(bank, address, code):
    """The symbol files are now and then one bank off; go by the code itself."""
    for b in (bank, bank - 1, bank + 1, *range(8)):
        offset = b * 0x4000 + (address & 0x3FFF)
        if 0 <= b < 8 and code and prg[offset:offset + min(12, len(code))] == code[:12]:
            return b
    raise SystemExit(f"code not found at {address:X}")


def locate(spec):
    if spec.startswith("@"):
        offset = int(spec[1:], 16)
        return offset // 0x4000, (0xC000 if offset >= 0x1C000 else 0x8000) | (offset & 0x3FFF)
    label, _, text = (p.strip() for p in spec.partition(">"))
    if not text:
        line = label_line[label]
        bank, address = labels.get(label, (7, int(listing[line].split()[0], 16)))
        code = b""
        for line in listing[label_line[label]:label_line[label] + 60]:
            m = re.match(r"[0-9A-F]{5} ((?:[0-9A-F]{2} )+)\s*\t", line)
            code += bytes.fromhex(m[1]) if m else b""
        return bank_of(bank, address, code), address
    # "text ... after" picks the line following the match.
    after = text.startswith("+")
    text = text.lstrip("+").strip()
    for line in listing[label_line[label] + 1:]:
        m = re.match(r"([0-9A-F]{5}) ((?:[0-9A-F]{2} )+)\s*\t(.*)", line)
        if m and " ".join(m[3].split(";")[0].split()) == text:
            offset = int(m[1], 16)
            code = bytes.fromhex(m[2])
            # The listing holds the low 16 bits of the CPU address.
            bank = bank_of(labels.get(label, (7, 0))[0], offset, code)
            return bank, offset + (len(code) if after else 0)
    raise SystemExit(f"not found: {spec}")


TABLE_JUMP = labels["JumpToTableAfterJump"][1]


def pattern(offset, tables):
    """Bytes from offset, None where a ROM address may differ."""
    out = []
    while True:
        op = prg[offset]
        size = SIZES[op] or 1
        code = list(prg[offset:offset + size])
        # After this routine come the addresses it chooses from, which move too.
        table = not tables and op == 0x20 and code[1] | code[2] << 8 == TABLE_JUMP
        if size == 3 and code[2] >= 0x80:
            code[1] = code[2] = None
        out += code + [None] * (2 if table else 0)
        offset += size
        if table:
            yield list(out)
            return
        yield list(out)


def count(p):
    first = next(i for i, b in enumerate(p) if b is not None)
    n, at = 0, prg.find(p[first])
    regex = re.compile(b"(?=" + b"".join(b"." if b is None else re.escape(bytes([b])) for b in p) + b")", re.S)
    return len(regex.findall(prg))


rows = []
for name, spec in ROUTINES:
    name, spec = name.strip(), spec.strip()
    bank, address = locate(spec)
    offset = bank * 0x4000 + (address & 0x3FFF)
    for p in (p for tables in (False, True) for p in pattern(offset, tables)):
        if len(p) >= 12 and count(p) == 1:
            break
        if len(p) > 240:
            raise SystemExit(f"no unique pattern: {name}")
    text = "".join("??" if b is None else f"{b:02X}" for b in p)
    rows.append((name, offset, address & 0xC000, text, spec))

lines = [
    "// Made by tools/make_code_table.py; change tools/code_table.txt instead.",
    "using Nescafe;",
    "using System;",
    "using System.Collections.Generic;",
    "",
    "namespace Smb2Godot;",
    "",
    "/// <summary>Where routines of the game are in the loaded ROM.</summary>",
    "public sealed class Smb2Code",
    "{",
    "    private static readonly (string Name, int Offset, int Base, string Pattern)[] Routines =",
    "    {",
]
lines += [f'        ("{n}", 0x{o:05X}, 0x{b:04X}, "{t}"),' for n, o, b, t, _ in rows]
lines += """    };

    private readonly Dictionary<string, (int Offset, ushort Address)> _found = new();

    /// <summary>Whether every routine was found, apart from those for extras, so the hooks are safe to use.</summary>
    public bool Complete { get; } = true;

    public Smb2Code(Cartridge cartridge)
    {
        var prg = new byte[cartridge.PrgRomBanks * 0x4000];

        for (var i = 0; i < prg.Length; i++)
        {
            prg[i] = cartridge.ReadPrgRom(i);
        }

        foreach (var (name, expected, start, pattern) in Routines)
        {
            var offset = Matches(prg, expected, pattern) ? expected : Search(prg, pattern);

            if (offset < 0)
            {
                Complete &= name[0] == '?';
                Godot.GD.Print("This version of the game has no " + name);
                continue;
            }

            _found[name.TrimStart('?')] = (offset, (ushort)(start | (offset & 0x3FFF)));
        }
    }

    /// <summary>Whether these routines were found, for extras that need them.</summary>
    public bool Has(params string[] names) => Array.TrueForAll(names, _found.ContainsKey);

    /// <summary>Position in the program ROM, which is what hooks go by.</summary>
    public int Offset(string name) => _found[name].Offset;

    /// <summary>Address while the right bank is in place.</summary>
    public ushort Address(string name) => _found[name].Address;

    private static int Search(byte[] prg, string pattern)
    {
        var found = -1;

        for (var i = 0; i < prg.Length; i++)
        {
            if (Matches(prg, i, pattern))
            {
                if (found >= 0)
                {
                    return -1;
                }

                found = i;
            }
        }

        return found;
    }

    private static bool Matches(byte[] prg, int offset, string pattern)
    {
        if (offset + (pattern.Length / 2) > prg.Length)
        {
            return false;
        }

        for (var i = 0; i < pattern.Length; i += 2)
        {
            if (pattern[i] != '?' && prg[offset + (i / 2)] != (Hex(pattern[i]) << 4 | Hex(pattern[i + 1])))
            {
                return false;
            }
        }

        return true;
    }

    private static int Hex(char c) => c <= '9' ? c - '0' : c - 'A' + 10;
}""".split("\n")
(ROOT / "godot" / "scripts" / "Smb2Code.cs").write_text("\n".join(lines) + "\n", newline="\n")
for n, o, b, t, s in rows:
    print(f"{n:22} {o:05X} {b | (o & 0x3FFF):04X} {len(t) // 2:3} {s}")
