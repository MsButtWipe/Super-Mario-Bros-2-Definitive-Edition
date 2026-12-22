"""Makes a small NES program of our own that the game accepts, so builds can be
tried on machines that must never get a real ROM. It draws stripes, counts as
the title screen, and as a level once Start is pressed.

    python make_test_rom.py test.nes
"""
import sys

START = 0xE000
code, labels, jumps = bytearray(), {}, []


def op(*values):
    code.extend(values)


def label(name):
    labels[name] = len(code)


def branch(opcode, name):
    jumps.append((len(code) + 1, name, 1))
    op(opcode, 0)


def jump(opcode, name):
    jumps.append((len(code) + 1, name, 2))
    op(opcode, 0, 0)


def store(value, address):
    op(0xA9, value, 0x8D, address & 255, address >> 8)


op(0x78, 0xD8, 0xA2, 0xFF, 0x9A)  # SEI, CLD, stack
store(0, 0x2000)
store(0, 0x2001)

for i in range(2):  # the picture chip needs two frames
    label(f"wait{i}")
    op(0x2C, 0x02, 0x20)
    branch(0x10, f"wait{i}")

store(0x40, 0x0100)  # a menu
store(0, 0x06F3)     # on the title screen
store(0x3F, 0x2006)
store(0, 0x2006)

for color in (0x21, 0x30, 0x16, 0x2A):
    store(color, 0x2007)

store(0, 0x2005)
store(0, 0x2005)
store(0x80, 0x2000)
store(0x0A, 0x2001)
label("loop")
jump(0x4C, "loop")

label("frame")
store(1, 0x4016)
store(0, 0x4016)
op(*[0xAD, 0x16, 0x40] * 4, 0x29, 1)  # A, B, Select, Start
branch(0xF0, "end")
store(0x80, 0x0100)
store(1, 0x06F3)
label("end")
op(0xE6, 0x10, 0x40)

for at, name, size in jumps:
    if size == 1:
        code[at] = (labels[name] - at - 1) & 255
    else:
        code[at:at + 2] = (START + labels[name]).to_bytes(2, "little")

last = bytes(code).ljust(0x1FFA, b"\xEA") + b"".join((START + a).to_bytes(2, "little") for a in (labels["frame"], 0, 0))
prg = bytes(0x20000 - 0x2000) + last
chr_ = (b"\xF0" * 8 + b"\0" * 8) * (0x20000 // 16)

# 0-9 and A-Z, drawn for this, where the menus of the game look for its font
font = bytes.fromhex(
    "304858684830000010301010103800001C240408103C00003C04180404380000181828487C0800003C20380404380000"
    "3840784848300000780810103020000078487078487800003048487808700000102828243C2400003C24382424380000"
    "384040404038000070484848487000003820382020380000382020382020000038405848483800004848784848480000"
    "381010101038000038080808083800002C2830302824000020202020203C000028282838284800006868685858580000"
    "304848484830000038242438202000003048484848301018382424382824000038406018087000007C10101010100000"
    "484848484870000048486828281000002828382828280000101018282800000044282810101000007810102020780000"
)
at = 0x2F * 1024 + 0x10 * 16
chr_ = chr_[:at] + b"".join(font[i:i + 8] + bytes(8) for i in range(0, len(font), 8)) + chr_[at + len(font) * 2:]
open(sys.argv[1], "wb").write(b"NES\x1a\x08\x10\x40" + bytes(9) + prg + chr_)
