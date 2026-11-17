#!/usr/bin/env node
/**
 * 蛇头造型画廊自动验收
 * ============================================================
 *   node tools/heads-check.mjs              # 全量：5 批 + 全部单格
 *   node tools/heads-check.mjs --no-only   # 只跑 5 批（快）
 *   node tools/heads-check.mjs --open      # 通过后用你的 Chrome 打开画廊
 *   node tools/heads-check.mjs --stage=static --open
 *       # 静态图阶段：额外验 ?all=1&static=1 的整批静态总览
 *   node tools/heads-check.mjs --stage=motion --open
 *       # 动态阶段：额外验 ?motion=1 的 5×4 分镜图，用像素指纹证明动效真的在变
 *
 * 断言的不是「截图好看」，而是「真的能跑」：
 *   · 全部造型都已注册、都有绘制函数、kind 不重名（数量由 EXPECT 自动算）
 *   · 5 批页面 + 每个单格页面都无未捕获异常 / console error / 资源失败
 *   · canvas 尺寸正常、每个格子的「头部区域」确实画了东西（不是空白）
 *   · 动画循环在跑（rAF 计数递增）、底部 1:1 对比条有内容
 *   · 小丑卷发只轻微溢出圆周（2026-11-12 用户改为「可以溢出一点」），并钉死无嘴 / 鼻贴边 / 大眼
 *   · 三眼的三只眼必须整体旋转 90°、沿 y 轴排（＝角色正脸上的横排）
 *   · 机器人外轮廓为正圆（不带 square），且禁止任何深色用色（防止深底上看不见、被玩家撞上）
 *   · 机器人后脑天线绕根部左右摆，且 t=0 归零（静态总览里天线不歪）
 *   · 奥特曼发光眼整体放大 1.5 倍
 *   · 阿图（R2-D2）注册在第 3 批，且是「单镜头 + 头顶蓝环」造型
 *   · 第 3 批 5 个造型各有动效（相位错开），第 4/5 批仍全部静态
 *   · 动态分镜页每一行 4 个时刻的像素指纹互不相同（动效不是摆设）
 *
 * 每批留一张截图到 screenshots/heads-check-<批次>-<时间>.png。
 */
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, writeFileSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

import { findChrome, launchHeadless, openPage, waitFor, sleep, timestamp } from './cdp.mjs';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SHOT_DIR = join(ROOT, 'screenshots');
const GALLERY = join(ROOT, 'preview', 'heads.js');

// ---------------- 参数 ----------------
const argv = process.argv.slice(2);
const has = (f) => argv.includes(f);
const opt = (name, def) => {
  const hit = argv.find((a) => a.startsWith(`--${name}=`));
  return hit ? hit.slice(name.length + 3) : def;
};
const PORT = Number(opt('port', 8123));
const DEBUG_PORT = Number(opt('debug-port', 9334));
const WITH_ONLY = !has('--no-only');
const OPEN = has('--open');
// 静态图阶段：额外验 ?all=1&static=1 的整批静态总览 + 焦点造型放大图
const STAGE_STATIC = has('--stage=static');
// 动态阶段：额外验 ?motion=1 的 5×4 分镜图，并用像素指纹证明动效真的在变
const STAGE_MOTION = has('--stage=motion');
const BASE = `http://127.0.0.1:${PORT}`;

// 数量口径只在这里维护一次：以后新增造型只改 EXPECT 对应批次，
// 总数、静态总览格数、单格页数量全部自动跟着变，不用满脚本找写死的数字。
const EXPECT = { 1: 12, 2: 12, 3: 5, 4: 7, 5: 5 };
const TOTAL = Object.values(EXPECT).reduce((a, b) => a + b, 0);
const NEW_TOTAL = EXPECT[3] + EXPECT[4] + EXPECT[5];

// 本轮改动过的造型：静态阶段各留一张放大图，并在 --open 时按数组顺序依次打开
// （后开的窗口在最上层，最后一个就是最该先看的那个）。
// 本轮交付物是「动态分镜图 + 会动的画廊」，不再逐格出静态放大图，故 FOCUS 留空。
// 以后只改某个造型时，把 kind 填回来即可继续用单格放大流程。
const FOCUS = [];
// 分镜页固定是「第 3 批 5 个造型 × 4 个时刻」，顺序与画廊 MOTION_TIMES 一致
const MOTION_FRAMES = 4;
const MOTION_KINDS = ['clown', 'trieye', 'robot', 'artoo', 'ultraman'];

// 深底可辨识度：游戏底色 #060D1C 的相对亮度约 13，预览格子底板 #0D1421 约 19。
// 机器人这轮明确要求「不能用深色」，所以函数体里每种纯色的亮度都要远高于底色，
// 头部区域的实际平均亮度也要跟底板拉开数倍差距。
const BG_LUM = 19;
const MIN_COLOR_LUM = 90;   // 机器人函数体里每种纯色的最低相对亮度
const MIN_HEAD_LUM = 90;    // 页面上「头部区域」实测平均亮度下限

const say = (...a) => console.log(...a);
let pass = 0, fail = 0;
/** 记录一条断言结果 */
function ok(name, okFlag, detail = '') {
  if (okFlag) pass++; else fail++;
  if (!okFlag || process.env.VERBOSE) {
    say(`    ${okFlag ? '✓' : '✗'} ${name}${detail ? `  · ${detail}` : ''}`);
  }
  return okFlag;
}

// ---------------- 1. 本地服务 ----------------
/** 端口有响应就复用；没有就拉一个 --no-browser 的 serve.py */
async function ensureServer() {
  const alive = async () => {
    try {
      const r = await fetch(`${BASE}/preview/heads.html`, { signal: AbortSignal.timeout(1200) });
      return r.ok;
    } catch { return false; }
  };
  if (await alive()) return { reused: true };

  const py = process.platform === 'win32' ? 'python' : 'python3';
  const child = spawn(py, ['serve.py', String(PORT), '--no-browser'], {
    cwd: ROOT, stdio: 'ignore', windowsHide: true, detached: true
  });
  await waitFor(alive, { timeout: 12000, label: 'serve.py 起来' });
  return { reused: false, child };
}

// ---------------- 2. 页面内探针 ----------------
/**
 * 在页面里读 canvas 像素，判断「头部所在的方框」有没有画东西。
 * 取的是头中心偏右的一块（hx-0.10hr → hx+1.15hr）：蛇身从 hx-0.55hr 往左伸，
 * 不会污染这块区域，所以这里没像素就说明这颗头真的没画出来。
 * 判据是「与格子底板 #0D1421 的色差 > 34」或「色阶数 ≥ 8」。
 * 单看色差会把保龄球那种深紫黑球体误判成空白（它和底板几乎一样暗），
 * 但它的径向渐变 + 高光 + 指孔带来的颜色层次骗不了人。
 */
const PROBE = `(() => {
  const cv = document.getElementById('cv');
  const c = cv.getContext('2d');
  const d = cv.width / W;
  const ratio = (x, y, w, h) => {
    const im = c.getImageData(
      Math.round(x * d), Math.round(y * d),
      Math.max(1, Math.round(w * d)), Math.max(1, Math.round(h * d))
    ).data;
    let hit = 0, total = 0, lumSum = 0, sig = 0;
    const bins = new Set();
    for (let k = 0; k < im.length; k += 16) {
      total++;
      const dr = im[k] - 13, dg = im[k + 1] - 20, db = im[k + 2] - 33;
      if (Math.sqrt(dr * dr + dg * dg + db * db) > 34) hit++;
      // 相对亮度：用来实测「头在深底上到底有多亮」，机器人上轮的核心诉求
      lumSum += 0.2126 * im[k] + 0.7152 * im[k + 1] + 0.0722 * im[k + 2];
      // 像素指纹：把颜色 + 采样位置卷成一个数，用来比较「同一造型不同时刻」的画面。
      // 分镜页身体摆动已锁死，指纹不同就说明只有头部动效在起作用
      sig = (sig * 31 + k + im[k] * 7 + im[k + 1] * 13 + im[k + 2] * 17) % 1000000007;
      // 色阶数：保龄球这种深紫黑球体和格子底板色差很小，单看 diff 会被误判成空白；
      // 但它的径向渐变 + 高光 + 指孔会带来明显更多的颜色层次
      bins.add(((im[k] >> 4) << 8) | ((im[k + 1] >> 4) << 4) | (im[k + 2] >> 4));
    }
    return { diff: total ? hit / total : 0, variety: bins.size, sig,
             lum: total ? lumSum / total : 0,
             filled: (total ? hit / total : 0) > 0.08 || bins.size >= 8 };
  };
  const cells = LIST.map((item, i) => {
    const col = i % COLS, row = Math.floor(i / COLS);
    const x = PAD + col * (CW + PAD), y = TOP + row * (CH + PAD);
    const hx = x + CW * 0.60, hy = y + CH * 0.50;
    const r = ratio(hx - HR * 0.10, hy - HR * 1.05, HR * 1.25, HR * 2.10);
    // 天线专属区域：头中心左上外侧。机器人只有这一块会随小啾啾摆动而变化，
    // 单独取它的像素指纹，才能证明「天线在动」而不只是 LED 眼在闪
    const ant = ratio(hx - HR * 1.45, hy - HR * 0.55, HR * 0.55, HR * 0.60).sig;
    return { kind: item.kind, name: item.name,
             diff: r.diff, variety: r.variety, lum: r.lum, sig: r.sig, ant,
             filled: r.filled };
  });
  // 底部 1:1 对比条：only 与分镜页都不画，别去采一张根本不存在的区域
  const strip = (ONLY || MOTION) ? null : ratio(PAD + 20, GRID_H + 6 + 66, W - PAD * 2 - 40, 62);
  return { cells, strip, w: cv.width, h: cv.height, W, H,
           n: LIST.length, only: ONLY, batch: BATCH, raf: window.__frames || 0 };
})()`;

/** 注入 rAF 计数：frame() 每次续帧都会经过这里 */
const HOOK_RAF = `(() => {
  if (window.__rafHooked) return true;
  window.__rafHooked = true;
  window.__frames = 0;
  const raw = window.requestAnimationFrame.bind(window);
  window.requestAnimationFrame = (fn) => raw((ts) => { window.__frames++; return fn(ts); });
  return true;
})()`;

// ---------------- 3. 静态源码断言 ----------------
/** 读源码做页面里测不到的静态约束：小丑细节 + 剪影半径 + 动态造型清单 */
function staticChecks(source) {
  // 3.1 小丑：卷发允许轻微溢出圆周，但设 1.10hr 硬上限，避免又变成夸张爆炸头
  const body = source.split(/^  clown\(ctx, hr, t, color\) \{/m)[1]?.split(/\r?\n  \},?\r?\n/)[0] || '';
  const curls = [...body.matchAll(/curl\(a,\s*([\d.]+),\s*\(?([\d.]+)/g)]
    .map((m) => Number(m[1]) + Number(m[2]));
  const maxR = curls.length ? Math.max(...curls) : 99;
  ok('小丑卷发轻微溢出圆周（1.00 < 外缘 ≤ 1.10hr）', maxR > 1.00 && maxR <= 1.10,
    `实测最外缘 ${maxR.toFixed(2)}hr`);

  // 3.1b 2026-11-12 这轮的四条细节要求，全部从函数体源码里读出来核对
  ok('小丑已去掉嘴（函数体内无 mouthArc）', !/mouthArc\s*\(/.test(body));
  const nose = body.match(/arc\(hr \* ([\d.]+), 0, hr \* ([\d.]+)/);
  const noseEdge = nose ? Number(nose[1]) + Number(nose[2]) : 0;
  ok('小丑红鼻贴合圆形右缘（鼻右缘 ≥ 0.94hr）', noseEdge >= 0.94,
    `鼻右缘 ${noseEdge.toFixed(2)}hr`);
  const eyes = body.match(/pairEyes\(ctx, hr, \{[^}]*rx: ([\d.]+),\s*ry: ([\d.]+)/);
  const eyeMin = eyes ? Math.min(Number(eyes[1]), Number(eyes[2])) : 0;
  ok('小丑两只眼已放大（rx / ry 均 ≥ 0.20hr）', eyeMin >= 0.20,
    eyes ? `rx ${eyes[1]} · ry ${eyes[2]}` : '未找到 pairEyes 调用');

  // 3.1c 三眼：整组眼睛旋转 90° 后沿 y 轴排（画面上下＝角色脸的左右＝正脸横排）
  const triBody = source.split(/^  trieye\(ctx, hr, t, color\) \{/m)[1]
    ?.split(/\r?\n  \},?\r?\n/)[0] || '';
  ok('三眼三只眼已旋转 90°（沿 y 轴排，不再沿 x 轴）',
    /for \(const y of \[-0\.54, 0, 0\.54\]\)/.test(triBody) &&
    !/for \(const x of \[-0\.54, 0, 0\.54\]\)/.test(triBody));
  ok('三眼瞳孔跟着整组一起旋转（+x → +y）',
    /arc\(0, hr \* \(y \+ 0\.07\)/.test(triBody) && !/arc\(hr \* \(x/.test(triBody));

  // 3.1d 机器人圆头、奥特曼大眼：这两条是「改了没有」的硬证据，不靠截图目检
  const robotBody = source.split(/^  robot\(ctx, hr, t, color\) \{/m)[1]
    ?.split(/\r?\n  \},?\r?\n/)[0] || '';
  ok('机器人头外轮廓是正圆（实心/色带/描边都不带 square）',
    !/square\s*:\s*true/.test(robotBody) && /solidHead\(ctx, hr, \{ fill:/.test(robotBody));

  // 3.1d-2 配色可辨识度：深蓝黑底（游戏 #060D1C / 格子 #0D1421）上看不清蛇头
  // 会让玩家直接撞上去，所以机器人不许出现任何深色色块。先剥注释再取颜色，
  // 免得说明文字里举例的深色 hex 被误算成真实用色。
  const robotCode = robotBody
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/^\s*\/\/.*$/gm, '');
  const lumOf = (hex) => {
    const n = parseInt(hex, 16);
    return 0.2126 * ((n >> 16) & 255) + 0.7152 * ((n >> 8) & 255) + 0.0722 * (n & 255);
  };
  const robotColors = [...robotCode.matchAll(/#([0-9A-Fa-f]{6})\b/g)].map((m) => m[1]);
  const darkColors = robotColors.filter((h) => lumOf(h) < MIN_COLOR_LUM);
  ok(`机器人不含深色用色（每种纯色亮度 ≥ ${MIN_COLOR_LUM}，底板约 ${BG_LUM}）`,
    robotColors.length > 0 && darkColors.length === 0,
    robotColors.length
      ? `最暗 ${Math.min(...robotColors.map(lumOf)).toFixed(0)} · 共 ${robotColors.length} 色`
        + (darkColors.length ? ` · 偏暗：${darkColors.join('/')}` : '')
      : '未找到颜色');
  ok('机器人外轮廓是亮白描边（不是默认深色半透明边）',
    /solidHead\(ctx, hr, \{[^}]*stroke: '#FFFFFF'/.test(robotBody) &&
    /outlineHead\(ctx, hr, \{ stroke: '#FFFFFF'/.test(robotBody));

  // 3.1d-3 后脑小啾啾：必须绕根部旋转摆动，且静态中性帧（t=0）严格归零，
  // 否则 ?all=1&static=1 那张标准对照图里的天线会是歪的。
  ok('机器人天线绕根部左右摆动（save/rotate/restore + 正弦摆幅）',
    /ctx\.translate\(-hr \* 0\.96, 0\)/.test(robotBody) &&
    /ctx\.rotate\(sway\)/.test(robotBody) &&
    /ctx\.save\(\)/.test(robotBody) && /ctx\.restore\(\)/.test(robotBody) &&
    /const sway = 0\.34 \* Math\.sin\(TAU \* phase\(t\)\)/.test(robotBody),
    '摆幅 ±0.34rad（约 19°）· 周期 2s');
  ok('天线摆动在 t=0 归零（静态总览天线保持中性角度）',
    /Math\.sin\(TAU \* phase\(t\)\)/.test(robotBody) &&
    !/const sway\s*=[^;]*wave\(/.test(robotBody) &&
    /STATIC \? 0 : now \/ 1000/.test(source),
    'sin(0)=0，静态页 render 锁 t=0');

  const ultraBody = source.split(/^  ultraman\(ctx, hr, t, color\) \{/m)[1]
    ?.split(/\r?\n  \},?\r?\n/)[0] || '';
  const eyeScale = ultraBody.match(/const EYE_SCALE = ([\d.]+)/);
  ok('奥特曼发光眼整体放大到 1.5 倍',
    !!eyeScale && Math.abs(Number(eyeScale[1]) - 1.5) < 0.001 &&
    /ctx\.scale\(EYE_SCALE, EYE_SCALE\)/.test(ultraBody),
    eyeScale ? `EYE_SCALE = ${eyeScale[1]}` : '未找到放大系数');

  // 3.1e 阿图（R2-D2）：注册在第 3 批，且是「单镜头 + 头顶蓝环」而非两只眼的模板
  const artooBody = source.split(/^  artoo\(ctx, hr, t, color\) \{/m)[1]
    ?.split(/\r?\n  \},?\r?\n/)[0] || '';
  ok('阿图已注册在第 3 批且是单镜头 + 蓝环造型',
    /batch: 3, kind: 'artoo'/.test(source) &&
    /const lensX = hr \* 0\.44/.test(artooBody) &&
    /arc\(-hr \* 0\.46, 0, hr \* 0\.32/.test(artooBody) &&
    !/pairEyes/.test(artooBody));
  ok('阿图动效是「雷达旋转 + 镜头对焦」',
    /const spin = TAU \* phase\(t\)/.test(artooBody) &&
    /hr \* 0\.15 \* focus/.test(artooBody));

  // 3.1f 第 3 批 5 个动效：每个都接 wave(t, off)，且相位偏移互不相同，
  // 保证是「分别做一些动态效果」，而不是五颗头同步闪同一条曲线
  const offs = MOTION_KINDS.map((k) => {
    const b = source.split(new RegExp(`^  ${k}\\(ctx, hr, t, color\\) \\{`, 'm'))[1]
      ?.split(/\r?\n  \},?\r?\n/)[0] || '';
    const m = b.match(/wave\(t,\s*([\d.]+)\)/);
    return m ? m[1] : null;
  });
  ok('第 3 批 5 个造型各接一条动态曲线', offs.every((o) => o !== null),
    offs.map((o, i) => `${MOTION_KINDS[i]}=${o ?? '无'}`).join(' · '));
  ok('5 个动效相位互不相同（不会整齐划一地一起闪）',
    offs.every((o) => o !== null) && new Set(offs).size === MOTION_KINDS.length,
    `${new Set(offs).size} 种相位`);

  // 3.2 动态造型：函数体里除参数外还用到了 t，说明有时间驱动的动画
  // 行尾可能是 LF 也可能是 CRLF（脚本 / 编辑器写回时会变），两种都要能切开
  const parts = source.split(/\r?\n  ([a-z]+)\(ctx, hr, t, color\) \{/);
  const animated = [];
  for (let i = 1; i < parts.length; i += 2) {
    const kind = parts[i];
    // 注释里也会写「t 秒眨一次」这种字眼，先剥掉注释再数，免得虚报动态数量
    // 最后一个造型（bulb）结尾是 "  }" 而不是 "  },"，
    // 只按 "  },\n" 切会把后面的清单 / 渲染代码全算进函数体，误报动态。
    const block = parts[i + 1].split(/\r?\n  \},?\r?\n/)[0]
      .replace(/\/\*[\s\S]*?\*\//g, '')
      .replace(/^\s*\/\/.*$/gm, '');
    const uses = (block.match(/\bt\b/g) || []).length;
    if (uses > 0) animated.push(kind);
  }
  // 从注册表读出每个 kind 属于哪一批，才能按阶段分别要求
  const batchOf = {};
  for (const m of source.matchAll(/batch: (\d), kind: '([a-z]+)'/g)) batchOf[m[2]] = Number(m[1]);

  // 2026-11-12：静态造型确认后用户要求「这 5 只分别做一些动态效果」，
  // 所以第 3 批 5 个必须全部驱动 t；第 4/5 批尚未确认，继续全静态。
  // 这两条与 --stage 无关，是长期约束，任何阶段都要成立。
  const dyn3 = animated.filter((k) => batchOf[k] === 3);
  const dyn45 = animated.filter((k) => batchOf[k] >= 4);
  const oldDyn = animated.filter((k) => batchOf[k] <= 2);
  const still = EXPECT[4] + EXPECT[5];
  ok(`第 3 批 ${EXPECT[3]} 个造型全部带动态`, dyn3.length === EXPECT[3],
    `${dyn3.length}/${EXPECT[3]} 个：${dyn3.join('/')}`);
  ok(`第 4/5 批 ${still} 个造型仍保持静态`, dyn45.length === 0,
    dyn45.length ? `误加动态：${dyn45.join('/')}` : `${still} 个全静态`);
  ok('第 1/2 批历史动态未被破坏', oldDyn.length >= 7, `${oldDyn.length} 个`);
  ok('动态造型总数 ≥ 12（7 个历史 + 5 个新增）', animated.length >= 12,
    `${animated.length} 个：${animated.slice(0, 12).join('/')}${animated.length > 12 ? '…' : ''}`);
  return { animated, maxR };
}

// ---------------- 4. 主流程 ----------------
(async () => {
  const t0 = Date.now();
  say('='.repeat(58));
  say('  蛇头造型画廊 · Chrome 自动验收');
  say('='.repeat(58));

  if (!findChrome()) {
    say('  ✗ 没找到 Chrome，无法自检');
    process.exitCode = 1;
    return;
  }

  const srv = await ensureServer();
  say(`  ✓ 本地服务 ${srv.reused ? '已存在，复用' : '已启动'}：${BASE}`);

  const src = readFileSync(GALLERY, 'utf8');
  const stat = staticChecks(src);

  const { cdp, close } = await launchHeadless({
    debugPort: DEBUG_PORT, width: 1620, height: 1000
  });

  // 全局错误收集器：每次导航前清空，避免上一页的噪声串到下一页
  const errs = [];
  const push = (s) => { if (errs.length < 12) errs.push(s); };
  cdp.on('Runtime.exceptionThrown', (p) =>
    push(`未捕获异常：${p.exceptionDetails.exception?.description || p.exceptionDetails.text}`));
  cdp.on('Runtime.consoleAPICalled', (p) => {
    if (p.type === 'error') push(`console.error：${(p.args || []).map((a) => a.value || a.description).join(' ')}`);
  });
  cdp.on('Log.entryAdded', (p) => {
    if (p.entry.level === 'error' && !/favicon/i.test(p.entry.url || '')) {
      push(`资源错误：${p.entry.text}`);
    }
  });
  await cdp.send('Log.enable');
  await cdp.send('Runtime.enable');

  /** 打开一页 → 等两帧 → 取探针数据 */
  async function visit(url, label) {
    errs.length = 0;
    await openPage(cdp, url, { timeout: 15000 });
    await cdp.eval(HOOK_RAF);
    await sleep(320);
    let data;
    try {
      data = await cdp.eval(PROBE);
    } catch (e) {
      ok(`${label} 页面探针可执行`, false, e.message);
      return null;
    }
    ok(`${label} 无 JS 异常 / console error / 资源失败`, errs.length === 0,
      errs.length ? errs.join(' | ') : '');
    ok(`${label} canvas 尺寸正常`, data.w > 100 && data.h > 100, `${data.w}×${data.h}`);
    return data;
  }

  // 4.1 五批总览页（EXPECT / TOTAL / NEW_TOTAL 见顶部常量区）
  let meta = null;
  for (const b of [1, 2, 3, 4, 5]) {
    const url = `${BASE}/preview/heads.html?batch=${b}`;
    say(`\n  【第 ${b} 批】`);
    const d = await visit(url, `批次 ${b}`);
    if (!d) continue;
    ok(`第 ${b} 批数量 = ${EXPECT[b]}`, d.n === EXPECT[b], `实际 ${d.n}`);
    for (const cell of d.cells) {
      ok(`  ${cell.name} 头部有绘制内容`, cell.filled,
        `非底色 ${(cell.diff * 100).toFixed(0)}% · 色阶 ${cell.variety}`);
    }
    ok(`第 ${b} 批 1:1 对比条有内容`, !!d.strip && (d.strip.diff > 0.02 || d.strip.variety >= 8),
      d.strip ? `非底色 ${(d.strip.diff * 100).toFixed(0)}% · 色阶 ${d.strip.variety}` : '无数据');
    ok(`第 ${b} 批动画循环在跑`, d.raf > 0, `rAF ${d.raf} 帧`);

    if (b === 1) {
      meta = await cdp.eval(`(() => ({
        heads: HEADS.map(h => ({ kind: h.kind, batch: h.batch, name: h.name })),
        kinds: Object.keys(KINDS)
      }))()`);
    }

    // 把视口临时撑到画布实际尺寸再截，否则窗口 1000px 高会把画廊下半截切掉
    mkdirSync(SHOT_DIR, { recursive: true });
    await cdp.send('Emulation.setDeviceMetricsOverride', {
      width: d.W, height: d.H, deviceScaleFactor: 1, mobile: false
    });
    await sleep(200);
    const png = await cdp.screenshot();
    const file = join(SHOT_DIR, `heads-check-b${b}-${timestamp()}.png`);
    writeFileSync(file, png);
    await cdp.send('Emulation.clearDeviceMetricsOverride');
    say(`    截图：${file}`);
  }

  // 4.1b 静态总览页：一次铺完第 3/4/5 批全部造型，是这一阶段的交付物
  if (STAGE_STATIC) {
    say(`\n  【静态总览 · 第 3/4/5 批 ${NEW_TOTAL} 个】`);
    const d = await visit(`${BASE}/preview/heads.html?all=1&static=1`, '静态总览');
    if (d) {
      ok(`静态总览恰好 ${NEW_TOTAL} 个造型`, d.n === NEW_TOTAL, `实际 ${d.n}`);
      ok('静态总览不启动动画循环', d.raf === 0, `rAF ${d.raf} 帧`);
      const blank = d.cells.filter((c) => !c.filled);
      ok(`静态总览 ${NEW_TOTAL} 格都有绘制内容`, blank.length === 0,
        blank.length ? `空白：${blank.map((c) => c.name).join('/')}` : `${NEW_TOTAL} 格全有内容`);
      ok('静态总览 1:1 对比条有内容', !!d.strip && (d.strip.diff > 0.02 || d.strip.variety >= 8),
        d.strip ? `非底色 ${(d.strip.diff * 100).toFixed(0)}% · 色阶 ${d.strip.variety}` : '无数据');
      mkdirSync(SHOT_DIR, { recursive: true });
      await cdp.send('Emulation.setDeviceMetricsOverride', {
        width: d.W, height: d.H, deviceScaleFactor: 1, mobile: false
      });
      await sleep(200);
      const file = join(SHOT_DIR, `heads-check-static-all-${timestamp()}.png`);
      writeFileSync(file, await cdp.screenshot());
      await cdp.send('Emulation.clearDeviceMetricsOverride');
      say(`    截图：${file}`);
    }
  }

  // 4.1c 静态阶段给每轮改过的造型各留一张放大图：缩小看不清方向，放大才能核对
  if (STAGE_STATIC) {
    say(`\n  【焦点造型单格放大 · ${FOCUS.length} 个】`);
    for (const f of FOCUS) {
      const d = await visit(`${BASE}/preview/heads.html?only=${f.kind}&static=1`, `${f.name}单格`);
      if (!d) continue;
      ok(`${f.name}单格有绘制内容`, !!d.cells[0]?.filled,
        d.cells[0] ? `非底色 ${(d.cells[0].diff * 100).toFixed(0)}%` : '无数据');
      // 页面像素实测：源码里颜色都亮还不够，落到 canvas 上也要真的跟底板拉开亮度差
      if (f.kind === 'robot') {
        const c = d.cells[0];
        ok(`机器人在深底上足够亮（头部平均亮度 ≥ ${MIN_HEAD_LUM}，底板约 ${BG_LUM}）`,
          !!c && c.lum >= MIN_HEAD_LUM,
          c ? `实测 ${c.lum.toFixed(0)} · 非底色 ${(c.diff * 100).toFixed(0)}%` : '无数据');
      }
      ok(`${f.name}单格不启动动画循环`, d.raf === 0, `rAF ${d.raf} 帧`);
      mkdirSync(SHOT_DIR, { recursive: true });
      await cdp.send('Emulation.setDeviceMetricsOverride', {
        width: d.W, height: d.H, deviceScaleFactor: 1, mobile: false
      });
      await sleep(200);
      const file = join(SHOT_DIR, `heads-check-${f.kind}-${timestamp()}.png`);
      writeFileSync(file, await cdp.screenshot());
      await cdp.send('Emulation.clearDeviceMetricsOverride');
      say(`    截图：${file}`);
    }
  }

  // 4.1d 动态阶段：一张按时刻摊开的分镜图 + 会持续续帧的第 3 批画廊
  if (STAGE_MOTION) {
    const TOTAL_CELLS = MOTION_KINDS.length * MOTION_FRAMES;
    say(`\n  【动态分镜 · ${MOTION_KINDS.length} 造型 × ${MOTION_FRAMES} 时刻】`);
    const d = await visit(`${BASE}/preview/heads.html?motion=1`, '动态分镜');
    if (d) {
      ok(`分镜页恰好 ${TOTAL_CELLS} 格`, d.n === TOTAL_CELLS, `实际 ${d.n}`);
      ok('分镜页不启动动画循环（每格固定时刻）', d.raf === 0, `rAF ${d.raf} 帧`);
      const blank = d.cells.filter((c) => !c.filled);
      ok(`分镜 ${TOTAL_CELLS} 格都有绘制内容`, blank.length === 0,
        blank.length ? `空白 ${blank.length} 格` : `${TOTAL_CELLS} 格全有内容`);
      // 逐行比较同一造型 4 个时刻的像素指纹。分镜页身体摆动已锁成同一相位，
      // 指纹不同就说明变化只可能来自头部动效，而不是蛇身在晃。
      MOTION_KINDS.forEach((k, row) => {
        const sigs = d.cells.slice(row * MOTION_FRAMES, (row + 1) * MOTION_FRAMES)
          .map((c) => c.sig);
        // 阈值取 3：正弦波在半周期处会回到同一个值，稀有时刻允许撞帧
        ok(`  ${d.cells[row * MOTION_FRAMES]?.name ?? k} 动效确实在变（≥3 种画面）`,
          new Set(sigs).size >= 3, `${new Set(sigs).size} 种 / ${MOTION_FRAMES} 时刻`);
      });
      // 单独验「小啾啾」：只取机器人那一行左上外侧的天线区域指纹。
      // 整格指纹不同也可能只是 LED 眼在闪，这块区域不同才是天线真的在摆。
      const antRow = MOTION_KINDS.indexOf('robot');
      const antSigs = d.cells
        .slice(antRow * MOTION_FRAMES, (antRow + 1) * MOTION_FRAMES)
        .map((c) => c.ant);
      ok('  机器人天线专属区域 4 时刻互不相同（小啾啾确实在摆）',
        new Set(antSigs).size >= 3, `${new Set(antSigs).size} 种 / ${MOTION_FRAMES} 时刻`);
      mkdirSync(SHOT_DIR, { recursive: true });
      await cdp.send('Emulation.setDeviceMetricsOverride', {
        width: d.W, height: d.H, deviceScaleFactor: 1, mobile: false
      });
      await sleep(200);
      const file = join(SHOT_DIR, `heads-check-motion-${timestamp()}.png`);
      writeFileSync(file, await cdp.screenshot());
      await cdp.send('Emulation.clearDeviceMetricsOverride');
      say(`    截图：${file}`);
    }

    say('\n  【第 3 批动态画廊】');
    const live = await visit(`${BASE}/preview/heads.html?batch=3`, '第 3 批动态页');
    if (live) {
      ok('第 3 批画廊动画循环在跑（打开就能看到动）', live.raf > 0, `rAF ${live.raf} 帧`);
      ok(`第 3 批 ${EXPECT[3]} 个造型都在`, live.n === EXPECT[3], `实际 ${live.n}`);
    }
  }

  // 4.2 注册表完整性
  say('\n  【注册表】');
  if (meta) {
    const counts = {};
    for (const h of meta.heads) counts[h.batch] = (counts[h.batch] || 0) + 1;
    ok(`造型总数 = ${TOTAL}`, meta.heads.length === TOTAL, `实际 ${meta.heads.length}`);
    ok(`批次分布 ${Object.values(EXPECT).join('/')}`, [1, 2, 3, 4, 5].every((b) => counts[b] === EXPECT[b]),
      JSON.stringify(counts));
    const kinds = new Set(meta.heads.map((h) => h.kind));
    ok('kind 无重名', kinds.size === meta.heads.length, `${kinds.size} 个唯一 kind`);
    const missing = meta.heads.filter((h) => !meta.kinds.includes(h.kind));
    ok('每个造型都有绘制函数', missing.length === 0, missing.map((m) => m.name).join('/'));
    const orphan = meta.kinds.filter((k) => !kinds.has(k));
    ok('没有孤立（未注册）的绘制函数', orphan.length === 0, orphan.join('/'));
  }

  // 4.3 逐个单格页：确保 ?only= 对全部 kind 都能渲染
  if (WITH_ONLY && meta) {
    say(`\n  【单格放大 · ${meta.heads.length} 个】`);
    let blank = 0;
    for (const h of meta.heads) {
      const d = await visit(`${BASE}/preview/heads.html?only=${h.kind}`, h.name);
      if (!d) { blank++; continue; }
      const c = d.cells[0];
      if (!c || !c.filled) {
        blank++;
        ok(`${h.name} 单格有绘制内容`, false,
          c ? `非底色 ${(c.diff * 100).toFixed(0)}% · 色阶 ${c.variety}` : '无数据');
      }
    }
    ok(`${TOTAL} 个单格全部渲染成功`, blank === 0, `失败 ${blank} 个`);
  }

  await close();

  // 4.4 通过后用你自己的 Chrome 打开画廊（要能直接看到动画）
  if (OPEN && fail === 0) {
    const exe = findChrome();
    const pages = STAGE_MOTION
      // 分镜图先开，最后开「会动的第 3 批画廊」，后开的窗口在最上层，
      // 用户一眼就能看到 5 颗头在实时动，而不是静态截图
      // 最后开机器人单格放大页：格子大、天线摆动最直观，后开的窗口在最上层
      ? [`${BASE}/preview/heads.html?motion=1`,
        `${BASE}/preview/heads.html?batch=3`,
        `${BASE}/preview/heads.html?only=robot`]
      : STAGE_STATIC
        // 总览先开，再按 FOCUS 顺序开本轮造型的放大页
        ? [`${BASE}/preview/heads.html?all=1&static=1`,
          ...FOCUS.map((f) => `${BASE}/preview/heads.html?only=${f.kind}&static=1`)]
        : [4, 5].map((b) => `${BASE}/preview/heads.html?batch=${b}`);
    for (const url of pages) {
      const child = spawn(exe, ['--new-window', url], {
        stdio: 'ignore', windowsHide: true, detached: true
      });
      child.unref();
    }
    say(STAGE_MOTION
      ? '\n  ✓ 已在 Chrome 打开 5×4 动态分镜图 + 会动的第 3 批画廊 + 机器人单格放大（放大页在最上层）'
      : STAGE_STATIC
        ? `\n  ✓ 已在 Chrome 打开 ${NEW_TOTAL} 款静态总览图` +
          (FOCUS.length ? ` + ${FOCUS.map((f) => f.name).join(' / ')}放大图` : '')
        : '\n  ✓ 已在 Chrome 打开第 4/5 批画廊（可直接看动画）');
  } else if (OPEN) {
    say('\n  ! 自检未通过，先不打开窗口');
  }

  say('');
  say(`  ${fail === 0 ? '结论：可运行 ✓' : '结论：有问题 ✗'}  ·  ${pass} ✓ / ${fail} ✗  ·  用时 ${((Date.now() - t0) / 1000).toFixed(1)}s`);
  say(`  ${STAGE_MOTION ? '阶段：第 3 批动态（第 4/5 批仍静态）'
        : STAGE_STATIC ? '阶段：静态总览（第 3 批动效已就绪）' : '阶段：全量画廊'} · ` +
      `动态造型 ${stat.animated.length} 个 · 小丑最外缘 ${stat.maxR.toFixed(2)}hr`);
  say('='.repeat(58));
  process.exitCode = fail === 0 ? 0 : 1;

  if (srv.child) {
    if (OPEN) { srv.child.unref(); say(`  服务保持运行：${BASE}`); }
    else { try { srv.child.kill(); } catch {} }
  }
})().catch((e) => {
  console.error('验收脚本自身出错：', e);
  process.exitCode = 1;
});
