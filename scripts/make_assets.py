"""Generate AppButler's brand icon, installer artwork and README logo (reproducible)."""
from __future__ import annotations

import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "AppButler" / "Assets"
INSTALLER = ROOT / "installer" / "assets"
DOCS = ROOT / "docs"


def lerp(a: tuple[int, int, int], b: tuple[int, int, int], t: float) -> tuple[int, int, int]:
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(3))


def make_icon(size: int = 1024) -> Image.Image:
    """Rounded emerald tile with a white app stack and a mint upgrade arrow."""
    scale = 2
    n = size * scale
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))

    # Diagonal dark-green → emerald gradient.
    top_left = (8, 43, 35)
    bottom_right = (14, 137, 94)
    grad = Image.new("RGB", (n, n))
    px = grad.load()
    for y in range(n):
        for x in range(n):
            t = max(0.0, min(1.0, (x * 0.42 + y * 0.58) / n))
            px[x, y] = lerp(top_left, bottom_right, t * t * (3 - 2 * t))
    img.paste(grad, (0, 0))

    # Soft glow in the upper-right corner.
    glow = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse((int(n * 0.48), int(-n * 0.22), int(n * 1.18), int(n * 0.50)), fill=(64, 236, 172, 80))
    glow = glow.filter(ImageFilter.GaussianBlur(n * 0.09))
    img = Image.alpha_composite(img, glow)

    draw = ImageDraw.Draw(img)

    # Rounded-square mask.
    mask = Image.new("L", (n, n), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, n - 1, n - 1), radius=int(n * 0.225), fill=255)
    img.putalpha(mask)

    # Five stacked app rows on the left.
    bar_color = (244, 255, 251, 255)
    bar_specs = [(0.165, 0.270, 0.455), (0.165, 0.432, 0.365), (0.165, 0.594, 0.455)]
    for bx, by, bw in bar_specs:
        x0, y0 = int(n * bx), int(n * by)
        x1, y1 = int(n * (bx + bw)), int(n * (by + 0.118))
        draw.rounded_rectangle((x0, y0, x1, y1), radius=int(n * 0.060), fill=bar_color)

    # Small accent dots inside the app rows (adds detail at large sizes).
    for by, dot_color in zip([0.270, 0.432, 0.594], [(20, 150, 104, 255), (20, 150, 104, 255), (20, 150, 104, 255)]):
        cy = int(n * (by + 0.059))
        r = int(n * 0.022)
        cx = int(n * 0.218)
        draw.ellipse((cx - r, cy - r, cx + r, cy + r), fill=dot_color)

    # Mint upward arrow on the right.
    arrow = (64, 232, 168, 255)
    cx = int(n * 0.716)
    stem_top = int(n * 0.430)
    stem_bottom = int(n * 0.735)
    stroke = int(n * 0.084)
    cap = stroke // 2

    def round_line(p1: tuple[int, int], p2: tuple[int, int], width: int) -> None:
        draw.line((p1, p2), fill=arrow, width=width)
        rr = width // 2
        for p in (p1, p2):
            draw.ellipse((p[0] - rr, p[1] - rr, p[0] + rr, p[1] + rr), fill=arrow)

    round_line((cx, stem_bottom), (cx, stem_top + int(n * 0.02)), stroke)
    wing = int(n * 0.145)
    round_line((cx, stem_top), (cx - wing, stem_top + wing), stroke)
    round_line((cx, stem_top), (cx + wing, stem_top + wing), stroke)

    # Subtle inner outline for polish.
    outline = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    od = ImageDraw.Draw(outline)
    inset = int(n * 0.035)
    od.rounded_rectangle((inset, inset, n - inset - 1, n - inset - 1), radius=int(n * 0.19), outline=(255, 255, 255, 34), width=max(2, int(n * 0.008)))
    img = Image.alpha_composite(img, outline)
    img.putalpha(mask)
    return img.resize((size, size), Image.Resampling.LANCZOS)


def make_wizard_image(icon: Image.Image) -> Image.Image:
    w, h = 328, 628  # 2x of Inno's 164x314 for sharper text when downscaled
    top = (8, 38, 31)
    bottom = (12, 92, 67)
    bg = Image.new("RGB", (w, h))
    px = bg.load()
    for y in range(h):
        t = y / (h - 1)
        color = lerp(top, bottom, t)
        for x in range(w):
            px[x, y] = color

    # Soft abstract rings.
    overlay = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    od = ImageDraw.Draw(overlay)
    for radius, alpha in [(230, 26), (185, 22), (140, 20), (95, 18)]:
        od.ellipse((w - radius + 60, h - 300 - radius, w - radius + 60 + radius * 2, h - 300 + radius), outline=(78, 232, 174, alpha), width=3)
    bg = Image.alpha_composite(bg.convert("RGBA"), overlay).convert("RGB")

    # Icon near the top.
    icon_small = icon.resize((112, 112), Image.Resampling.LANCZOS)
    bg.paste(icon_small, ((w - 112) // 2, 58), icon_small)

    draw = ImageDraw.Draw(bg)
    try:
        font_bold = ImageFont.truetype(r"C:\Windows\Fonts\msyhbd.ttc", 38)
        font_small = ImageFont.truetype(r"C:\Windows\Fonts\msyh.ttc", 20)
        font_latin = ImageFont.truetype(r"C:\Windows\Fonts\segoeuib.ttf", 17)
    except OSError:
        font_bold = font_small = font_latin = ImageFont.load_default()

    def centered(text: str, y: int, font: ImageFont.FreeTypeFont | ImageFont.ImageFont, fill: tuple[int, int, int]) -> None:
        box = draw.textbbox((0, 0), text, font=font)
        draw.text(((w - (box[2] - box[0])) // 2, y), text, font=font, fill=fill)

    centered("应用管家", 214, font_bold, (245, 255, 251))
    centered("APPBUTLER", 274, font_latin, (84, 230, 169))

    # Thin divider.
    draw.line((70, 322, w - 70, 322), fill=(67, 139, 112), width=2)
    centered("发现更新", 350, font_small, (214, 239, 228))
    centered("把选择权留给你", 384, font_small, (214, 239, 229))
    centered("安全校验 · 静默安装", 444, font_small, (122, 189, 161))
    centered("每一次升级都有记录", 478, font_small, (122, 189, 161))

    # Bottom ornament.
    for i, r in enumerate([6, 4, 3]):
        cx = w // 2 - 22 + i * 22
        draw.ellipse((cx - r, 566 - r, cx + r, 566 + r), fill=(64, 232, 168) if i == 0 else (48, 134, 103))

    return bg


def main() -> None:
    for directory in (ASSETS, INSTALLER, DOCS):
        directory.mkdir(parents=True, exist_ok=True)

    icon = make_icon(1024)
    icon.save(ASSETS / "app.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    icon.resize((256, 256), Image.Resampling.LANCZOS).save(ASSETS / "app-256.png")
    icon.resize((96, 96), Image.Resampling.LANCZOS).save(ASSETS / "app-96.png")
    icon.resize((48, 48), Image.Resampling.LANCZOS).save(ASSETS / "app-48.png")
    icon.resize((512, 512), Image.Resampling.LANCZOS).save(DOCS / "logo.png")

    wizard = make_wizard_image(icon)
    wizard.resize((164, 314), Image.Resampling.LANCZOS).save(INSTALLER / "wizard.bmp")
    small = Image.new("RGB", (108, 108), (12, 58, 45))
    mark = icon.resize((98, 98), Image.Resampling.LANCZOS)
    small.paste(mark, (5, 5), mark)
    small.resize((55, 55), Image.Resampling.LANCZOS).save(INSTALLER / "wizard-small.bmp")
    wizard.resize((328, 628), Image.Resampling.LANCZOS).save(DOCS / "installer-wizard-preview.png")

    print("Generated icon, PNG logos, installer bitmaps and docs preview.")


if __name__ == "__main__":
    main()
