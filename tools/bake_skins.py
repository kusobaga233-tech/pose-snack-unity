"""把 art-bake/characters/<ID>/layers/*.png 烘成游戏用的角色头图。

规则（详见 docs/CHARACTER_SPEC.md）：
  · 源画布 400x1200，四层（head/eyes/mouth/decor）同尺寸逐像素对齐，脸朝下
  · 以**头底**为基准：bbox 75..322 / 786..1044（247x258，中心 198.5,915）
  · 裁 440x440（头底占 56.14%，四周 220 给装饰，超出即裁）
  · 旋转 90° 让脸朝 +x，缩到 256x256
  · 输出 Assets/Resources/Baked/skin_<id>.png 与 skins.json（含身体主色）

用法：
  python tools/bake_skins.py
"""

import glob
import json
import os
import sys

from PIL import Image
import numpy as np

ROOT = os.path.join("art-bake", "characters")
OUTDIR = os.path.join("Assets", "Resources", "Baked")

CANVAS = 440            # 头底 247 -> 56.14%，四周 220 给装饰（实测最大外扩 216）
CENTER_X = 198.5        # 头底中心（所有角色一致）
CENTER_Y = 915.0
HEAD_W = 247.0
OUT_SIZE = 256
LAYERS = ("head", "eyes", "mouth", "decor")


def bake_one(folder):
    cid = os.path.basename(folder)

    comp = Image.new("RGBA", (400, 1200), (0, 0, 0, 0))
    for name in LAYERS:
        path = os.path.join(folder, "layers", name + ".png")
        if not os.path.exists(path):
            raise SystemExit("缺少图层：" + path)
        comp = Image.alpha_composite(comp, Image.open(path).convert("RGBA"))

    half = CANVAS / 2.0
    box = (int(round(CENTER_X - half)), int(round(CENTER_Y - half)),
           int(round(CENTER_X + half)), int(round(CENTER_Y + half)))
    crop = comp.crop(box)                                  # 超出画布的部分被裁掉
    rot = crop.rotate(90, expand=True)                     # 脸朝下 -> 脸朝 +x
    rot = rot.resize((OUT_SIZE, OUT_SIZE), Image.LANCZOS)
    rot.save(os.path.join(OUTDIR, "skin_" + cid.lower() + ".png"))

    body_path = os.path.join(folder, "layers", "body.png")
    color = [120, 220, 140]
    if os.path.exists(body_path):
        ba = np.asarray(Image.open(body_path).convert("RGBA"))
        mask = ba[:, :, 3] > 200
        if mask.any():
            color = ba[mask][:, :3].mean(axis=0).round().astype(int).tolist()

    display = cid
    meta_path = os.path.join(folder, "skin.json")
    if os.path.exists(meta_path):
        try:
            with open(meta_path, "r", encoding="utf-8-sig") as f:
                meta = json.load(f)
            if isinstance(meta, dict) and meta.get("name"):
                display = str(meta["name"])
        except Exception:
            pass

    return {
        "id": cid.lower(),
        "name": display,
        "bodyColor": color,
        "headFrac": round(HEAD_W / CANVAS, 4),
    }


def main():
    if not os.path.isdir(ROOT):
        raise SystemExit("找不到源素材目录：" + ROOT)
    os.makedirs(OUTDIR, exist_ok=True)

    manifest = []
    for folder in sorted(glob.glob(os.path.join(ROOT, "*"))):
        if not os.path.isdir(folder):
            continue
        entry = bake_one(folder)
        manifest.append(entry)
        print("baked %-12s bodyColor=%s" % (entry["name"], entry["bodyColor"]))

    with open(os.path.join(OUTDIR, "skins.json"), "w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=1)

    print("done: %d characters -> %s" % (len(manifest), OUTDIR))


if __name__ == "__main__":
    sys.exit(main())
