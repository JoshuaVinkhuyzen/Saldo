"""Draws Saldo's icon on every surface: the sidebar's badge, a bold S on the accent, made large.

Writes:
- src/Saldo.Android/Resources/drawable/saldo_icon_foreground.xml: the S, white, for the adaptive
  icon (src/Saldo.Android/Resources/mipmap-anydpi-v26/saldo_icon.xml puts it on the accent; the
  launcher's mask gives the box its shape). Android's start-up screen shows the same icon.
- src/Saldo.Android/Resources/drawable/saldo_icon_monochrome.xml: the S alone, for themed icons.
- src/Saldo.UI/Assets/Saldo.ico: the same icon as Android's launcher shows, a square with small
  rounded corners (the exe and the window). Joshua asked for Windows to match Android
  (2026-11-21), so it takes the launcher's corner, not the sidebar badge's rounder one.
- dist/shots/icon-windows-512.png: a preview of the Windows icon.

The S is Open Sans Bold's own, taken from the font the app ships, and sized as in the sidebar's
badge (src/Saldo.UI/Views/ShellView.axaml: a 34 box, corner 11, the S at 17). Joshua chose this on
2026-11-21 over a drawn card, which read as a wallet or a credit card. Run it after changing the
badge: python tools/icon.py (needs fontTools and Pillow).
"""
from pathlib import Path

from fontTools.pens.boundsPen import BoundsPen
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.ttLib import TTFont
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent
FONT = ROOT / "src" / "Saldo.UI" / "Assets" / "Fonts" / "OpenSans-Bold.ttf"
DRAWABLE = ROOT / "src" / "Saldo.Android" / "Resources" / "drawable"
ICO = ROOT / "src" / "Saldo.UI" / "Assets" / "Saldo.ico"
PREVIEW = ROOT / "dist" / "shots" / "icon-windows-512.png"

ACCENT = (0x1F, 0x6A, 0x5C, 255)  # Light's Accent
WHITE = (255, 255, 255, 255)      # Light's OnAccent

# The sidebar's badge: a 34 box with a corner of 11, the S set at 17.
BADGE, CORNER, TEXT = 34, 11, 17

# Windows takes the corner Android's launcher gives the icon (measured on the SaldoTest emulator:
# 9 of a 118 box), so the two look alike.
WINDOWS_CORNER = 9 / 118

# Android's adaptive icon is a 108 grid, of which the middle 72 is ever shown (the rest is for the
# launcher's parallax); the mask gives that 72 its shape. So 72 is the badge's box.
GRID, VISIBLE = 108, 72


def glyph():
    font = TTFont(FONT)
    glyphs = font.getGlyphSet()
    s = glyphs[font.getBestCmap()[ord("S")]]
    bounds = BoundsPen(glyphs)
    s.draw(bounds)
    return font, glyphs, s, bounds.bounds


def android_path() -> str:
    font, glyphs, s, (x0, y0, x1, y1) = glyph()
    # The S's ink, centred in the grid, as tall in the 72 as it is in the badge's 34.
    scale = TEXT / font["head"].unitsPerEm * VISIBLE / BADGE
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    pen = SVGPathPen(glyphs, ntos=lambda v: f"{v:.2f}".rstrip("0").rstrip("."))
    # Font units point up; Android's point down.
    s.draw(TransformPen(pen, (scale, 0, 0, -scale, GRID / 2 - cx * scale, GRID / 2 + cy * scale)))
    return pen.getCommands()


def vector(comment: str, path: str) -> str:
    return f"""<?xml version="1.0" encoding="utf-8"?>
<!-- {comment} Written by tools/icon.py: change it there. -->
<vector xmlns:android="http://schemas.android.com/apk/res/android"
    android:width="{GRID}dp" android:height="{GRID}dp" android:viewportWidth="{GRID}" android:viewportHeight="{GRID}">
    <path android:fillColor="#FFFFFF" android:pathData="{path}" />
</vector>
"""


def windows(size: int) -> Image.Image:
    # Drawn four times larger and scaled down, for smooth edges.
    big = size * 4
    image = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    pen = ImageDraw.Draw(image)
    pen.rounded_rectangle([0, 0, big - 1, big - 1], radius=big * WINDOWS_CORNER, fill=ACCENT)
    font = ImageFont.truetype(str(FONT), round(big * TEXT / BADGE))
    left, top, right, bottom = pen.textbbox((0, 0), "S", font=font)
    pen.text(((big - (right - left)) / 2 - left, (big - (bottom - top)) / 2 - top), "S", font=font, fill=WHITE)
    return image.resize((size, size), Image.LANCZOS)


if __name__ == "__main__":
    path = android_path()
    (DRAWABLE / "saldo_icon_foreground.xml").write_text(
        vector("Saldo's icon: the sidebar's S, white, on the accent (the adaptive icon's background).", path),
        encoding="utf-8", newline="\n")
    (DRAWABLE / "saldo_icon_monochrome.xml").write_text(
        vector("The same S for Android's themed icons, which colour it themselves.", path),
        encoding="utf-8", newline="\n")

    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = [windows(s) for s in sizes]
    images[-1].save(ICO, format="ICO", sizes=[(s, s) for s in sizes], append_images=images[:-1])
    PREVIEW.parent.mkdir(parents=True, exist_ok=True)
    windows(512).save(PREVIEW)
    print(f"Wrote {DRAWABLE / 'saldo_icon_foreground.xml'}, the monochrome one, and {ICO}")
