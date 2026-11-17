#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
把模块化的源码打包成单个自包含 HTML
------------------------------------------------------------
为什么需要：模块化版本靠相对路径加载 js/*.js，一旦通过预览镜像、
子路径、或者某些静态服务器打开，路径不对就整页白屏。
单文件版把 CSS 和所有 JS 内联进去，只依赖一个 html 文件，不怕路径问题。

用法：python build.py
产出：play.html
"""
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent

# 按依赖顺序拼接（被依赖的放前面）
MODULES = [
    'js/utils.js',
    'js/config.js',
    'js/diag.js',
    'js/pose.js',
    'js/poselog.js',
    'js/snake.js',
    'js/ai.js',
    'js/fx.js',
    'js/game.js',
    'js/heads.js',    # NPC 蛇头造型库，render.js 的 drawSnakeHead 会调它，必须排在前面
    'js/render.js',
    'js/resultStage.js',  # 结算舞台依赖 render.js 的 drawSnake，必须排在它之后
    'js/main.js',
]

# 匹配 import 语句。注意要支持跨行的多行 import：
#   import {
#     A, B
#   } from './x.js';
# 用 [^;]*? 保证不会跨过语句去匹配到下一条
RE_IMPORT = re.compile(r"^\s*import\s+[^;]*?from\s*['\"][^'\"]+['\"];?[ \t]*\r?\n?", re.M)
# 副作用 import，例如 import './polyfill.js';
RE_IMPORT_SIDE = re.compile(r"^\s*import\s*['\"][^'\"]+['\"];?[ \t]*\r?\n?", re.M)
# 匹配 export 关键字修饰符
RE_EXPORT_DECL = re.compile(r'^export\s+(const|let|var|function|async\s+function|class)\b', re.M)
# 匹配 export { ... }; 这种汇总导出
RE_EXPORT_LIST = re.compile(r'^\s*export\s*\{[^}]*\};?\s*$\n?', re.M)

# 体感离线所需的本地模型包。play.html 放到别处时允许缺失（会自动回退 CDN），
# 但留在项目目录里应当齐全，构建时把缺件明确报出来。
VENDOR_FILES = [
    'vendor/mediapipe/vision_bundle.js',
    'vendor/mediapipe/pose_landmarker_lite.task',
    'vendor/mediapipe/wasm/vision_wasm_internal.js',
    'vendor/mediapipe/wasm/vision_wasm_internal.wasm',
    'vendor/mediapipe/wasm/vision_wasm_nosimd_internal.js',
    'vendor/mediapipe/wasm/vision_wasm_nosimd_internal.wasm',
]


def strip_module_syntax(src: str, name: str) -> str:
    """去掉 ESM 的 import / export 语法，转成普通脚本代码"""
    before = src
    src = RE_IMPORT.sub('', src)
    src = RE_IMPORT_SIDE.sub('', src)
    src = RE_EXPORT_LIST.sub('', src)
    src = RE_EXPORT_DECL.sub(r'\1', src)
    if re.search(r'^\s*(import|export)\s', src, re.M):
        # 漏网的写法会导致单文件报错，宁可构建失败也不要产出坏文件
        leftover = re.findall(r'^\s*(?:import|export)\s.*$', src, re.M)
        raise SystemExit(f'[build] {name} 仍有未处理的模块语法：\n' + '\n'.join(leftover))
    return src


def main() -> int:
    html_path = ROOT / 'index.html'
    css_path = ROOT / 'style.css'
    if not html_path.exists() or not css_path.exists():
        raise SystemExit('[build] 缺少 index.html 或 style.css')

    html = html_path.read_text(encoding='utf-8')
    css = css_path.read_text(encoding='utf-8')

    # ---- 拼接 JS ----
    chunks = []
    for rel in MODULES:
        p = ROOT / rel
        if not p.exists():
            raise SystemExit(f'[build] 缺少模块 {rel}')
        code = strip_module_syntax(p.read_text(encoding='utf-8'), rel)
        chunks.append(f'/* ===== {rel} ===== */\n{code.strip()}\n')

    js = '\n'.join(chunks)

    # 单文件里脚本内容直接嵌进 <script>，出现 </script> 会提前闭合
    if '</script' in js.lower():
        raise SystemExit('[build] JS 中含有 </script 字面量，需要转义')
    js = js.replace('</script', '<\\/script')

    # ---- 去掉模块预加载标签 ----
    # index.html 用 <link rel="modulepreload"> 把 12 个模块并行抓下来，抵消
    # 公网下 13 次串行往返。单文件版的脚本已经内联，这些标签只会变成 13 次 404。
    html = re.sub(r'[ \t]*<link rel="modulepreload"[^>]*>\s*\n', '', html)

    # ---- 内联 CSS ----
    html = html.replace(
        '<link rel="stylesheet" href="style.css" />',
        f'<style>\n{css}\n</style>'
    )

    # ---- 内联 JS ----
    old_tag = '<script type="module" src="js/main.js"></script>'
    if old_tag not in html:
        raise SystemExit(f'[build] index.html 里找不到脚本标签：{old_tag}')
    html = html.replace(old_tag, f'<script type="module">\n{js}\n</script>')

    out = ROOT / 'play.html'
    out.write_text(html, encoding='utf-8')

    # ---- 自检：确认没有残留外部引用 ----
    leftovers = re.findall(r'(?:src|href)="(?!data:|#)([^"]+)"', html)
    external = [u for u in leftovers if not u.startswith('http')]
    size_kb = out.stat().st_size / 1024
    print(f'[build] 已生成 {out.name}  ({size_kb:.1f} KB)')
    print(f'[build] 拼接模块 {len(MODULES)} 个，JS {len(js)/1024:.1f} KB，CSS {len(css)/1024:.1f} KB')
    if external:
        print(f'[build] 警告：仍有本地外部引用 {external}')
    else:
        print('[build] 自检通过：无本地外部依赖，游戏本体单文件可独立运行')

    # ---- 自检：本地模型包是否齐全（决定体感能不能完全离线） ----
    present = [f for f in VENDOR_FILES if (ROOT / f).is_file()]
    missing = [f for f in VENDOR_FILES if f not in present]
    total_mb = sum((ROOT / f).stat().st_size for f in present) / 1024 / 1024
    if missing:
        print(f'[build] 警告：本地模型包缺 {len(missing)} 个文件，体感将依赖在线 CDN：{missing}')
    else:
        print(f'[build] 本地模型包齐全（{total_mb:.1f} MB）：体感可完全离线，不依赖外网')
    return 0


if __name__ == '__main__':
    sys.exit(main())
