# -*- coding: utf-8 -*-
"""
主界面背景：按游戏真实口径渲染的俯视 2D 竞技场（非 AI 出图、无透视）。

参数取自工程代码：
  底色   PresPalette.BaseTop #081226 → BaseBottom #040914
  点阵   rgba(120,220,255,0.075)，90 世界单位平铺小十字
  墙     #FF3C6E（辉光 #FF285A）
  玩家蛇 #B6FF57 → #5BEFA0 → #2FD6C8 → #1FA8D8；头比身体粗 12%
  食物   6 色 #FF4D9D #FFD93D #5BC8FF #9D6BFF #4DEFA8 #FF8A4D
  PPU    2.0（4K 下 1 世界单位 = 2 像素）

版式：顶部 28% / 底部 22% 不放主体，留 logo 与「按任意键」。

用法： python tools/menu-bg.py
输出： art-bake/ui/main-menu-scene/scene-2d.png (3840x2160)
"""
from __future__ import annotations

import os
from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "art-bake", "ui", "main-menu-scene")

W, H = 3840, 2160
PPU = 2.0

BASE_TOP = (8, 18, 38)
BASE_BOT = (4, 9, 20)
GRID = (120, 220, 255, 19)
SEAM = (86, 232, 255, 26)
WALL = (255, 60, 110, 235)
WALL_GLOW = (255, 40, 90, 90)

PLAYER_RAMP = ["#B6FF57", "#5BEFA0", "#2FD6C8", "#1FA8D8"]
AI_RAMP_A = ["#5C8AFF", "#7F5CFF", "#D05CFF"]
AI_RAMP_B = ["#FF5CD0", "#FF5C8A", "#FF9E5C"]
FOODS = ["#FF4D9D", "#FFD93D", "#5BC8FF", "#9D6BFF", "#4DEFA8", "#FF8A4D"]


def hexc(h: str, a: int = 255):
    h = h.lstrip("#")
    return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16), a)


def lerp(c0, c1, t):
    return tuple(int(c0[i] + (c1[i] - c0[i]) * t) for i in range(4))


def ramp_at(stops, t):
    t = min(max(t, 0.0), 1.0) * (len(stops) - 1)
    i = int(t)
    if i >= len(stops) - 1:
        return stops[-1]
    return lerp(stops[i], stops[i + 1], t - i)


def bg_layer() -> Image.Image:
    img = Image.new("RGBA", (W, H))
    d = ImageDraw.Draw(img)
    for y in range(H):
        d.line([(0, y), (W, y)], fill=lerp(BASE_TOP + (255,), BASE_BOT + (255,), y / (H - 1)))
    blobs = [((0.18, 0.32), 0.30, (24, 116, 255, 26)),
             ((0.72, 0.24), 0.34, (0, 200, 255, 20)),
             ((0.55, 0.62), 0.40, (96, 72, 220, 22)),
             ((0.88, 0.50), 0.26, (0, 235, 190, 16))]
    for (cx, cy), r, col in blobs:
        layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        rr = int(min(W, H) * r)
        ImageDraw.Draw(layer).ellipse([int(cx * W) - rr, int(cy * H) - rr,
                                       int(cx * W) + rr, int(cy * H) + rr], fill=col)
        img.alpha_composite(layer.filter(ImageFilter.GaussianBlur(rr // 2)))
    return img


def grid_layer() -> Image.Image:
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    tile = int(90 * PPU)
    arm = max(3, tile // 18)
    for gy in range(0, H + tile, tile):
        for gx in range(0, W + tile, tile):
            d.line([(gx - arm, gy), (gx + arm, gy)], fill=GRID, width=2)
            d.line([(gx, gy - arm), (gx, gy + arm)], fill=GRID, width=2)
            d.ellipse([gx - 2, gy - 2, gx + 2, gy + 2], fill=(120, 220, 255, 34))
    return layer


def seam_layer() -> Image.Image:
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    dash, gap = 26, 20
    for x in (W // 3, 2 * W // 3):
        y = 0
        while y < H:
            d.line([(x, y), (x, y + dash)], fill=SEAM, width=3)
            y += dash + gap
    for y in (H // 3, 2 * H // 3):
        x = 0
        while x < W:
            d.line([(x, y), (x + dash, y)], fill=SEAM, width=3)
            x += dash + gap
    return layer


def wall_layer() -> Image.Image:
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    xr, yb = int(W * 0.965), int(H * 0.975)
    d.line([(xr, int(H * 0.30)), (xr, yb)], fill=WALL, width=6)
    d.line([(int(W * 0.30), yb), (xr, yb)], fill=WALL, width=6)
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.line([(xr - 8, int(H * 0.30)), (xr - 8, yb)], fill=WALL_GLOW, width=26)
    gd.line([(int(W * 0.30), yb - 8), (xr, yb - 8)], fill=WALL_GLOW, width=26)
    layer.alpha_composite(glow.filter(ImageFilter.GaussianBlur(18)))
    return layer


def catmull(ctrl, samples=18):
    pts = []
    ext = [ctrl[0]] + list(ctrl) + [ctrl[-1]]
    for i in range(1, len(ext) - 2):
        p0, p1, p2, p3 = ext[i - 1], ext[i], ext[i + 1], ext[i + 2]
        for s in range(samples):
            t = s / samples
            t2, t3 = t * t, t * t * t
            x = 0.5 * ((2 * p1[0]) + (-p0[0] + p2[0]) * t +
                       (2 * p0[0] - 5 * p1[0] + 4 * p2[0] - p3[0]) * t2 +
                       (-p0[0] + 3 * p1[0] - 3 * p2[0] + p3[0]) * t3)
            y = 0.5 * ((2 * p1[1]) + (-p0[1] + p2[1]) * t +
                       (2 * p0[1] - 5 * p1[1] + 4 * p2[1] - p3[1]) * t2 +
                       (-p0[1] + 3 * p1[1] - 3 * p2[1] + p3[1]) * t3)
            pts.append((x, y))
    pts.append(ctrl[-1])
    return pts


def draw_snake(im, ctrl, r_head, r_tail, ramp, tongue=True):
    pts = catmull(ctrl)
    n = len(pts)
    radii = [r_head + (r_tail - r_head) * (i / (n - 1)) for i in range(n)]

    mask = Image.new("L", (W, H), 0)
    md = ImageDraw.Draw(mask)
    for (x, y), r in zip(pts, radii):
        md.ellipse([x - r, y - r, x + r, y + r], fill=255)

    fill = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    fd = ImageDraw.Draw(fill)
    for i, ((x, y), r) in enumerate(zip(pts, radii)):
        c = ramp_at(ramp, i / (n - 1))
        fd.ellipse([x - r, y - r, x + r, y + r], fill=c[:3] + (255,))

    body = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    body.paste(fill, (0, 0), mask)

    hl = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    hd = ImageDraw.Draw(hl)
    for i in range(n - 1):
        r = radii[i]
        hd.line([(pts[i][0], pts[i][1] - r * 0.34),
                 (pts[i + 1][0], pts[i + 1][1] - radii[i + 1] * 0.34)],
                fill=(255, 255, 255, 50), width=max(2, int(r * 0.7)))
    hl.putalpha(ImageChops.multiply(hl.getchannel("A"), mask))
    body.alpha_composite(hl.filter(ImageFilter.GaussianBlur(3)))

    outer = mask.filter(ImageFilter.MaxFilter(17))
    ring = ImageChops.subtract(outer, mask).point(lambda v: int(v * 0.45))
    outline = Image.new("RGBA", (W, H), (6, 30, 34, 255))
    outline.putalpha(ring)
    im.alpha_composite(outline.filter(ImageFilter.GaussianBlur(1)))
    im.alpha_composite(body)

    hx, hy = pts[-1]
    hr = r_head * 1.12
    head = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    hd2 = ImageDraw.Draw(head)
    hd2.ellipse([hx - hr, hy - hr, hx + hr, hy + hr], fill=(6, 30, 34, 200))
    hd2.ellipse([hx - hr + 5, hy - hr + 5, hx + hr - 5, hy + hr - 5],
                fill=ramp_at(ramp, 0.0)[:3] + (255,))
    gloss = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(gloss).ellipse([hx - hr * 0.60, hy - hr * 0.76,
                                   hx + hr * 0.52, hy - hr * 0.18],
                                  fill=(255, 255, 255, 74))
    head.alpha_composite(gloss.filter(ImageFilter.GaussianBlur(int(hr * 0.2))))
    im.alpha_composite(head)

    d = ImageDraw.Draw(im)
    er = hr * 0.40
    for s in (-1, 1):
        ex, ey = hx + s * hr * 0.50, hy - hr * 0.10
        d.ellipse([ex - er, ey - er, ex + er, ey + er], fill=(12, 26, 12, 255))
        d.ellipse([ex - er * 0.84, ey - er * 0.84, ex + er * 0.84, ey + er * 0.84],
                  fill=(255, 255, 255, 255))
        pr = er * 0.54
        d.ellipse([ex - pr, ey - pr, ex + pr, ey + pr], fill=(20, 33, 15, 255))
        rr = max(2, pr * 0.34)
        d.ellipse([ex - pr + rr, ey - pr + rr, ex - pr + 3 * rr, ey - pr + 3 * rr],
                  fill=(255, 255, 255, 245))

    if tongue:
        d.line([(hx, hy + hr * 0.90), (hx, hy + hr * 1.26)], fill=(255, 61, 110, 255),
               width=max(3, int(hr * 0.14)))
        d.line([(hx, hy + hr * 1.26), (hx - hr * 0.24, hy + hr * 1.42)],
               fill=(255, 61, 110, 255), width=max(2, int(hr * 0.11)))
        d.line([(hx, hy + hr * 1.26), (hx + hr * 0.24, hy + hr * 1.42)],
               fill=(255, 61, 110, 255), width=max(2, int(hr * 0.11)))


def draw_food(im, xy, r, color):
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    x, y = xy
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse([x - r * 2.0, y - r * 2.0, x + r * 2.0, y + r * 2.0],
                                 fill=color[:3] + (44,))
    layer.alpha_composite(glow.filter(ImageFilter.GaussianBlur(int(r * 0.8))))
    d = ImageDraw.Draw(layer)
    d.ellipse([x - r, y - r, x + r, y + r], fill=(28, 10, 42, 190))
    d.ellipse([x - r + 3, y - r + 3, x + r - 3, y + r - 3], fill=color[:3] + (255,))
    er = r * 0.20
    for s in (-1, 1):
        ex, ey = x + s * r * 0.32, y - r * 0.12
        d.ellipse([ex - er, ey - er, ex + er, ey + er], fill=(30, 10, 26, 235))
    d.arc([x - r * 0.40, y + r * 0.02, x + r * 0.40, y + r * 0.55], 20, 160,
          fill=(30, 10, 26, 230), width=max(2, int(r * 0.14)))
    d.ellipse([x - r * 0.42, y - r * 0.62, x - r * 0.10, y - r * 0.34],
              fill=(255, 255, 255, 90))
    im.alpha_composite(layer)


def vig_layer() -> Image.Image:
    vig = Image.new("L", (W, H), 0)
    ImageDraw.Draw(vig).ellipse([-int(W * 0.18), -int(H * 0.22),
                                 int(W * 1.18), int(H * 1.22)], fill=255)
    vig = vig.filter(ImageFilter.GaussianBlur(int(W * 0.06)))
    dark = Image.new("RGBA", (W, H), (2, 5, 12, 255))
    dark.putalpha(Image.eval(vig, lambda v: 255 - v))
    return dark


def main() -> int:
    img = bg_layer()
    img.alpha_composite(grid_layer())
    img.alpha_composite(seam_layer())

    foods = [(0.30, 0.66, 44, 0), (0.46, 0.58, 50, 1), (0.58, 0.74, 42, 2),
             (0.70, 0.62, 46, 3), (0.38, 0.47, 38, 4), (0.62, 0.50, 40, 5),
             (0.82, 0.70, 42, 1), (0.24, 0.80, 38, 2), (0.52, 0.86, 36, 3)]
    for fx, fy, r, ci in foods:
        draw_food(img, (int(fx * W), int(fy * H)), int(r * PPU * 0.9), hexc(FOODS[ci]))

    draw_snake(img, [(int(0.14 * W), int(0.90 * H)), (int(0.26 * W), int(0.74 * H)),
                     (int(0.38 * W), int(0.80 * H)), (int(0.50 * W), int(0.66 * H))],
               r_head=30 * PPU, r_tail=21 * PPU, ramp=[hexc(c) for c in PLAYER_RAMP])

    draw_snake(img, [(int(0.98 * W), int(0.86 * H)), (int(0.86 * W), int(0.72 * H)),
                     (int(0.74 * W), int(0.78 * H)), (int(0.64 * W), int(0.64 * H))],
               r_head=24 * PPU, r_tail=17 * PPU, ramp=[hexc(c) for c in AI_RAMP_A], tongue=False)

    draw_snake(img, [(int(0.56 * W), int(0.52 * H)), (int(0.66 * W), int(0.44 * H)),
                     (int(0.76 * W), int(0.50 * H)), (int(0.86 * W), int(0.42 * H))],
               r_head=21 * PPU, r_tail=15 * PPU, ramp=[hexc(c) for c in AI_RAMP_B], tongue=False)

    img.alpha_composite(wall_layer())
    img.alpha_composite(vig_layer())

    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, "scene-2d.png")
    img.convert("RGB").save(path)
    print(f"{path}  {W}x{H}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
