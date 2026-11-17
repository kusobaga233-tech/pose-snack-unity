# -*- coding: utf-8 -*-
"""
把真 logo 与真文案合到主界面底图上，产出"准最终"效果图。

不生成美术，只做排版：logo（木牌/霓虹/字标）+ 按任意键 + 左下设置 + 右上版本号。
输出 art-bake/ui/main-menu-scene/menu-mock-<scene>-<logo>.png（3840x2160）

用法：python tools/make-menu-mock.py [--scene b] [--logo wood]
"""
from __future__ import annotations

import argparse
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCENE_DIR = os.path.join(ROOT, "art-bake", "ui", "main-menu-scene")
LOGO_DIR = os.path.join(ROOT, "art-bake", "ui", "logo")
FONT = r"C:\Windows\Fonts\Noto Sans SC Bold (TrueType).otf"
FONT_LIGHT = r"C:\Windows\Fonts\Noto Sans SC (TrueType).otf"

W, H = 3840, 2160


def spaced_text(im, text, f, center_xy, fill, tracking_px, shadow=True):
    """逐字排，支持字距；center_xy 为整行中心。"""
    d = ImageDraw.Draw(im)
    widths = [d.textlength(c, font=f) for c in text]
    total = sum(widths) + tracking_px * (len(text) - 1)
    x = center_xy[0] - total / 2
    y = center_xy[1]
    for c, w in zip(text, widths):
        if shadow:
            d.text((x + 3, y + 4), c, font=f, fill=(0, 0, 0, 130))
        d.text((x, y), c, font=f, fill=fill)
        x += w + tracking_px


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--scene", default="b", choices=["a", "b", "c", "2d"])
    ap.add_argument("--logo", default="wood", choices=["wood", "neon", "mark"])
    args = ap.parse_args()

    scene = Image.open(os.path.join(SCENE_DIR, f"scene-{args.scene}.png")).convert("RGBA")
    if scene.size != (W, H):
        scene = scene.resize((W, H), Image.LANCZOS)

    logo = Image.open(os.path.join(LOGO_DIR, f"logo-{args.logo}.png")).convert("RGBA")
    lw = int(W * 0.34)                       # logo 宽 = 屏宽 34%
    lh = int(logo.size[1] * lw / logo.size[0])
    logo = logo.resize((lw, lh), Image.LANCZOS)
    lx = (W - lw) // 2
    ly = int(H * 0.035)

    # logo 底下垫一层极淡的柔光，避免牌匾边界发硬
    halo = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(halo).ellipse([lx - lw * 0.1, ly - lh * 0.1, lx + lw * 1.1, ly + lh * 1.15],
                                 fill=(8, 14, 30, 150))
    scene.alpha_composite(halo.filter(ImageFilter.GaussianBlur(int(H * 0.03))))
    scene.alpha_composite(logo, (lx, ly))

    f_press = ImageFont.truetype(FONT_LIGHT, int(H * 0.038))
    spaced_text(scene, "按任意键开始游戏", f_press, (W // 2, int(H * 0.895)),
                (255, 255, 255, 240), int(H * 0.012))

    f_small = ImageFont.truetype(FONT_LIGHT, int(H * 0.017))
    d = ImageDraw.Draw(scene)
    d.text((int(W * 0.022), int(H * 0.955)), "−  设置", font=f_small, fill=(255, 255, 255, 190))
    ver = "v0.9.0"
    d.text((W - int(W * 0.022) - d.textlength(ver, font=f_small), int(H * 0.022)), ver,
           font=f_small, fill=(255, 255, 255, 170))

    out = os.path.join(SCENE_DIR, f"menu-mock-{args.scene}-{args.logo}.png")
    scene.convert("RGB").save(out)
    print(f"{out}  {scene.size[0]}x{scene.size[1]}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
