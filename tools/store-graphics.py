"""Draws the pictures Google Play asks for besides the screenshots, from the app's own icon.

Writes:
- store/google-play/icon-512.png: the icon as a full square; Play rounds the corners itself.
- store/google-play/feature-graphic.png: 1024 x 500, the badge and the name on the accent.
- website/icon.png: the website's icon, the same rounded one Windows shows.

Run it after changing the icon: python tools/store-graphics.py (needs fontTools and Pillow).
"""
from PIL import Image, ImageDraw, ImageFont

from icon import ACCENT, BADGE, FONT, ROOT, TEXT, WHITE, windows

STORE = ROOT / "store" / "google-play"
GROUND = (0xFB, 0xF8, 0xF3)  # Light's ground
INK = (0x2A, 0x26, 0x22)     # Light's ink


def square(size: int) -> Image.Image:
    big = size * 4
    image = Image.new("RGBA", (big, big), ACCENT)
    font = ImageFont.truetype(str(FONT), round(big * TEXT / BADGE))
    ImageDraw.Draw(image).text((big / 2, big / 2), "S", font=font, fill=WHITE, anchor="mm")
    # Centre the S by its ink, not by the font's line.
    left, top, right, bottom = ImageDraw.Draw(image).textbbox((big / 2, big / 2), "S", font=font, anchor="mm")
    centred = Image.new("RGBA", (big, big), ACCENT)
    ImageDraw.Draw(centred).text((big - (left + right) / 2, big - (top + bottom) / 2), "S", font=font, fill=WHITE, anchor="mm")
    return centred.resize((size, size), Image.LANCZOS)


def feature() -> Image.Image:
    image = Image.new("RGB", (1024, 500), GROUND)
    badge = windows(190)
    pen = ImageDraw.Draw(image)
    name = ImageFont.truetype(str(FONT), 120)
    line = ImageFont.truetype(str(FONT.with_name("OpenSans-SemiBold.ttf")), 34)
    width = 190 + 44 + pen.textlength("Saldo", font=name)
    x = (1024 - width) / 2
    image.paste(badge, (round(x), 110), badge)
    pen.text((x + 234, 205), "Saldo", font=name, fill=INK, anchor="lm")
    pen.text((512, 385), "One ledger for all your accounts together", font=line, fill=ACCENT[:3], anchor="mm")
    return image


if __name__ == "__main__":
    STORE.mkdir(parents=True, exist_ok=True)
    square(512).save(STORE / "icon-512.png")
    feature().save(STORE / "feature-graphic.png")
    windows(192).save(ROOT / "website" / "icon.png")
    print(f"Wrote {STORE} and website/icon.png")
