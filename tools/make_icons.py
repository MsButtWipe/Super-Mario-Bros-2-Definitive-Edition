"""Makes the icons of every system from godot/icons/potion.png (14 x 16 pixels).

    python tools/make_icons.py     needs Pillow
"""
from pathlib import Path
from PIL import Image

GODOT = Path(__file__).resolve().parent.parent / "godot"
ICONS = GODOT / "icons"
POTION = Image.open(ICONS / "potion.png").convert("RGBA")
SKY = (188, 220, 255, 255)  # behind it where a system allows no see-through icon


def square(size, pixel, background=(0, 0, 0, 0), art=POTION):
    """The whole potion in the middle, each of its pixels this large."""
    big = art.resize((art.width * pixel, art.height * pixel), Image.Resampling.NEAREST)
    image = Image.new("RGBA", (size, size), background)
    image.alpha_composite(big, ((size - big.width) // 2, (size - big.height) // 2))
    return image


square(1024, 64).save(GODOT / "icon.png", optimize=True)
square(1024, 44, SKY).convert("RGB").save(ICONS / "ios.png", optimize=True)

# Android cuts these to a circle or another shape: only the middle 264 pixels are safe.
square(192, 9, SKY).save(ICONS / "android.png", optimize=True)
square(432, 12).save(ICONS / "android_front.png", optimize=True)
Image.new("RGBA", (432, 432), SKY).save(ICONS / "android_back.png", optimize=True)

# For icons in the colors of the phone: the outline, and the highlights
outline = Image.new("RGBA", POTION.size)
outline.putdata([(255, 255, 255, 255) if p[3] and p[0] != 181 else (0, 0, 0, 0) for p in POTION.getdata()])
square(432, 12, art=outline).save(ICONS / "android_plain.png", optimize=True)

sizes = [256, 128, 64, 48, 32, 16]
pictures = [square(s, s // 16) for s in sizes]
pictures[0].save(ICONS / "windows.ico", append_images=pictures[1:], sizes=[(s, s) for s in sizes])
