# -*- coding: utf-8 -*-
"""
《百变贪吃蛇》主界面 logo 生成器（纯 Pillow，无 AI 出字）

工艺：
  · 中文由字体排版 + 假立体（向下叠深色挤出）+ 顶部高光 + 深色描边
  · 牌匾由矢量绘制：圆角、倒角、四角螺丝、外发光
  · neon 风格用"灯管"画法：模糊辉光 + 亮管 + 深色内腔 + 白色灯芯

输出：art-bake/ui/logo/logo-{style}.png（RGBA，2400x820）
用法：python tools/make-logo.py [--style neon|wood|mark|all] [--title 百变贪吃蛇]
"""
from __future__ import annotations

import argparse
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DIR = os.path.join(ROOT, "art-bake", "ui", "logo")
FONT_BOLD = r"C:\Windows\Fonts\Noto Sans SC Bold (TrueType).otf"

SS = 2
W, H = 2000, 800
MARGIN = 30


def fnt(size: int) -> ImageFont.FreeTypeFont:
    return ImageFont.truetype(FONT_BOLD, max(8, int(size)))


def fit_font(text: str, max_w: float, start_px: float, stroke_w: int = 0) -> ImageFont.FreeTypeFont:
    size = start_px
    probe = ImageDraw.Draw(Image.new("RGBA", (8, 8)))
    while size > 16:
        f = fnt(size)
        if probe.textlength(text, font=f) + 2 * stroke_w <= max_w:
            return f
        size *= 0.985
    return fnt(16)


def linear_gradient(size, c0, c1) -> Image.Image:
    w, h = size
    strip = Image.new("RGB", (1, h))
    px = strip.load()
    for i in range(h):
        t = i / max(1, h - 1)
        px[(0, i)] = tuple(int(c0[k] + (c1[k] - c0[k]) * t) for k in range(3))
    return strip.resize(size, Image.BILINEAR).convert("RGBA")


def rounded_mask(size, radius) -> Image.Image:
    m = Image.new("L", size, 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size[0] - 1, size[1] - 1], radius=radius, fill=255)
    return m


def draw_text(im: Image.Image, text: str, f, xy, fill, stroke_w=0, stroke_fill=None):
    d = ImageDraw.Draw(im)
    if stroke_w:
        d.text(xy, text, font=f, fill=(0, 0, 0, 0), stroke_width=stroke_w, stroke_fill=stroke_fill)
    if isinstance(fill, Image.Image):
        mask = Image.new("L", im.size, 0)
        ImageDraw.Draw(mask).text(xy, text, font=f, fill=255)
        colored = Image.new("RGBA", im.size, (0, 0, 0, 0))
        colored.paste(fill, (0, 0), mask)
        im.alpha_composite(colored)
    else:
        d.text(xy, text, font=f, fill=fill)


def draw_extruded(im, text, f, xy, depth, side_col, stroke_w, stroke_col, fill_img, highlight=True):
    x, y = xy
    d = ImageDraw.Draw(im)
    for k in range(depth, 0, -1):
        t = k / max(1, depth)
        shade = tuple(int(c * (0.45 + 0.40 * t)) for c in side_col[:3]) + (255,)
        d.text((x, y + k), text, font=f, fill=(0, 0, 0, 0), stroke_width=stroke_w, stroke_fill=shade)
    d.text((x, y), text, font=f, fill=(0, 0, 0, 0), stroke_width=stroke_w, stroke_fill=stroke_col)
    draw_text(im, text, f, (x, y), fill_img)
    if highlight:
        mask = Image.new("L", im.size, 0)
        ImageDraw.Draw(mask).text((x, y + 2), text, font=f, fill=255)
        band = Image.new("RGBA", im.size, (0, 0, 0, 0))
        bh = int(getattr(f, "size", 100) * 0.30)
        ImageDraw.Draw(band).rectangle([0, 0, im.size[0], bh], fill=(255, 255, 255, 64))
        band.putalpha(Image.composite(band.getchannel("A"), Image.new("L", im.size, 0), mask))
        im.alpha_composite(band)


def draw_tube(im, text, f, xy, tube_col, core_col, cavity_col, sw, glow):
    """霓虹灯管：辉光 → 亮管 → 深色内腔 → 白灯芯。"""
    layer = Image.new("RGBA", im.size, (0, 0, 0, 0))
    ImageDraw.Draw(layer).text(xy, text, font=f, fill=(0, 0, 0, 0),
                               stroke_width=sw * 2, stroke_fill=tube_col + (255,))
    im.alpha_composite(layer.filter(ImageFilter.GaussianBlur(glow)))
    d = ImageDraw.Draw(im)
    d.text(xy, text, font=f, fill=(0, 0, 0, 0), stroke_width=sw, stroke_fill=tube_col + (255,))
    d.text(xy, text, font=f, fill=cavity_col + (255,))
    d.text(xy, text, font=f, fill=(0, 0, 0, 0), stroke_width=max(2, sw // 3), stroke_fill=core_col + (235,))


def screws(im, box, r, rim, dark):
    d = ImageDraw.Draw(im)
    x0, y0, x1, y1 = box
    for cx, cy in [(x0 + r * 3, y0 + r * 3), (x1 - r * 3, y0 + r * 3),
                   (x0 + r * 3, y1 - r * 3), (x1 - r * 3, y1 - r * 3)]:
        d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=dark + (210,))
        d.ellipse([cx - r * 0.8, cy - r * 0.8, cx + r * 0.8, cy + r * 0.8], fill=rim + (230,))
        d.line([(cx - r * 0.55, cy), (cx + r * 0.55, cy)], fill=dark + (200,), width=max(2, int(r * 0.3)))


def build(style: str, title: str) -> Image.Image:
    w, h = W * SS, H * SS
    canvas = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    pad = MARGIN * SS
    radius = int(h * 0.20)
    box = [pad, pad, w - pad, h - pad]
    sw = int(h * 0.013)

    avail = (box[2] - box[0]) - int(w * 0.10)
    f_title = fit_font(title, avail - 2 * sw, int(h * 0.38), sw)
    probe = ImageDraw.Draw(Image.new("RGBA", (8, 8)))
    tw = probe.textlength(title, font=f_title)
    tb = probe.textbbox((0, 0), title, font=f_title)
    th = tb[3] - tb[1]
    tx = box[0] + (box[2] - box[0] - tw) / 2
    ty = box[1] + (box[3] - box[1]) * 0.36 - th * 0.5 - tb[1]

    if style == "wood":
        body = linear_gradient((w, h), (214, 156, 94), (166, 108, 54))
        grain = Image.new("RGBA", (w, h), (0, 0, 0, 0))
        gd = ImageDraw.Draw(grain)
        y = int(h * 0.06)
        while y < h * 0.96:
            gd.line([(0, y), (w, y + int(h * 0.008))], fill=(112, 64, 28, 26), width=max(1, int(h * 0.0032)))
            y += int(h * 0.038)
        body = Image.alpha_composite(body, grain)
        rim, dark, glow = (255, 238, 200), (92, 52, 24), (255, 205, 130)
        t_top, t_bot = (255, 253, 240), (255, 212, 128)
        stroke_col, side_col = (86, 48, 22), (120, 70, 34)
        sub_col = (255, 242, 212, 245)
    elif style == "neon":
        body = linear_gradient((w, h), (20, 32, 68), (8, 14, 34))
        rim, dark, glow = (120, 232, 255), (6, 12, 30), (86, 232, 255)
        t_top = t_bot = None
        stroke_col = side_col = None
        sub_col = (150, 228, 255, 245)
    else:  # mark：无牌
        body = rim = glow = dark = None
        t_top, t_bot = (214, 255, 130), (58, 220, 210)
        stroke_col, side_col = (8, 16, 38), (22, 44, 70)
        sub_col = (176, 238, 255, 245)

    if body is not None:
        g = Image.new("RGBA", (w, h), (0, 0, 0, 0))
        ImageDraw.Draw(g).rounded_rectangle(box, radius=radius, outline=glow + (170,), width=int(h * 0.013))
        canvas.alpha_composite(g.filter(ImageFilter.GaussianBlur(int(h * 0.05))))

        layer = Image.new("RGBA", (w, h), (0, 0, 0, 0))
        layer.paste(body, (0, 0), rounded_mask((w, h), radius))
        canvas.alpha_composite(layer)

        d = ImageDraw.Draw(canvas)
        d.rounded_rectangle(box, radius=radius, outline=rim + (240,), width=max(3, int(h * 0.0065)))
        d.rounded_rectangle([box[0] + int(h * 0.016), box[1] + int(h * 0.016),
                             box[2] - int(h * 0.016), box[3] - int(h * 0.016)],
                            radius=radius - int(h * 0.012), outline=(255, 255, 255, 50),
                            width=max(2, int(h * 0.003)))
        if style == "wood":
            screws(canvas, box, int(h * 0.024), rim, dark)

    if style == "neon":
        draw_tube(canvas, title, f_title, (tx, ty), rim, (235, 252, 255), (10, 16, 34), sw, int(h * 0.028))
    else:
        draw_extruded(canvas, title, f_title, (tx, ty), int(h * 0.022), side_col, sw, stroke_col,
                      linear_gradient((w, h), t_top, t_bot))

    # 副标（逐字排，拉开字距）
    sub_f = fnt(h * 0.058)
    sub = "POSE SNAKE"
    total = sum(probe.textlength(c, font=sub_f) for c in sub) + int(h * 0.012) * (len(sub) - 1)
    sx = box[0] + (box[2] - box[0] - total) / 2
    sy = box[1] + (box[3] - box[1]) * 0.78
    for c in sub:
        draw_text(canvas, c, sub_f, (sx, sy), sub_col)
        sx += probe.textlength(c, font=sub_f) + int(h * 0.012)

    return canvas.resize((W, H), Image.LANCZOS)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--style", default="all", choices=["all", "neon", "wood", "mark"])
    ap.add_argument("--title", default="百变贪吃蛇")
    args = ap.parse_args()
    os.makedirs(OUT_DIR, exist_ok=True)
    styles = ["neon", "wood", "mark"] if args.style == "all" else [args.style]
    for s in styles:
        img = build(s, args.title)
        p = os.path.join(OUT_DIR, f"logo-{s}.png")
        img.save(p)
        prev = Image.new("RGBA", img.size, (18, 26, 46, 255))
        prev.alpha_composite(img)
        prev.convert("RGB").save(os.path.join(OUT_DIR, f"logo-{s}-preview.png"))
        print(f"{p}  {img.size[0]}x{img.size[1]}  {img.mode}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
