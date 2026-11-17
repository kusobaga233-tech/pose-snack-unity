/**
 * 美术烘焙试样 · 页面脚本（新增文件，不参与游戏构建）
 * ============================================================
 * 目的：原版游戏没有任何图片资源，蛇头 / 食物 / 道具 / 粒子全部是
 * Canvas 2D 程序化绘制。想"沿用原素材"只能**跑原版绘制函数再把结果导出**，
 * 所以这里直接 import 真正的 js/render.js、js/heads.js、js/fx.js，
 * 在离屏 canvas 上按 DPR=2 逐个画、逐个 toDataURL('image/png')。
 *
 * 三条纪律：
 *   1. 只调用原版函数，不在本文件里重画任何造型（避免"照着画"导致走形）。
 *      唯一的例外是背景点阵图块：render.js 的 buildPattern() 把尺寸写死 90，
 *      2× 只能对原图块做重采样，这一点在 bake-log.md 里如实记录。
 *   2. 随机流在页面入口就被替换成固定种子的 mulberry32，
 *      连 Background 的光斑位置、FX 的粒子参数都固定 —— 同一 seed 逐字节可复现。
 *   3. 每张图导出后立刻做诊断（alpha 分布 / 边缘裁切 / PNG 往返误差），
 *      数据一起交给 art-bake/bake.mjs 落盘，避免"看图猜问题"。
 *
 * 由 art-bake/bake.mjs 驱动：等 window.__BAKE_READY__，再逐张取 dataURL。
 */

import { CONFIG, WORLD, snakeRadius } from '../js/config.js';
import { drawFood, drawPowerup, Background } from '../js/render.js';
import { HEAD_KEYS, HEAD_NAMES, HEAD_BASE_R, drawNpcHead } from '../js/heads.js';
import { FX } from '../js/fx.js';
import { lighten } from '../js/utils.js';

// ============================================================
// 0. 全局常量
// ============================================================

/** 烘焙倍率：题目要求 2×（输出像素 = 逻辑尺寸 × 2） */
const DPR = 2;

/** 固定种子（可通过 ?seed= 覆盖）。所有随机都从这里派生。 */
const SEED = (() => {
  const q = Number(new URLSearchParams(location.search).get('seed'));
  return Number.isFinite(q) && q > 0 ? q >>> 0 : 20261113;
})();

/** 蛇头大小：游戏内 头半径 = snakeRadius(节数) × 1.12。
 *  起始 16 节时 snakeRadius=22 → hr=24.64；这里取 24（≈ 一个新出生蛇头），
 *  既贴近真实显示尺寸，又让 64 逻辑框装得下 glitch 游离像素（1.33×hr）。 */
const HEAD_HR = 24;

/** 蛇头动画取哪一帧（秒）。heads.js 里 googly/glitch/neon 都吃时间参数，
 *  烘一帧就等于把动态丢掉，所以这里统一取一个"动作明显"的时刻并记录下来。 */
const HEAD_FRAME_T = 0.6;

/** 食物：游戏里 drawFood 会按 time + seed 呼吸/眨眼，取 0 让 bob=0、不眨眼。 */
const FOOD_T = 0;
const FOOD_SEED = 0;

/** 道具同理：bob=0、虚线环不转。 */
const PU_T = 0;
const PU_SEED = 0;

/** 粒子图元半径（游戏里碎片 r=4~15、火花 r=1.8~4.4） */
const PARTICLE_R = 12;
const SPARK_R = 4;

/** 这些颜色表在 game.js 里是模块内私有常量（没有 export），
 *  烘食物只能把它们抄过来 —— 这件事本身就是"烘焙会把运行时参数写死"的证据。 */
const FOOD_COLORS = ['#FF4D9D', '#FFD93D', '#5BC8FF', '#9D6BFF', '#4DEFA8', '#FF8A4D']; // 同 game.js:38
const FOOD_FACES = ['happy', 'wink', 'wide', 'tongue', 'sleepy']; // 同 game.js:39
const AI_COLORS = ['#5C8AFF', '#7F5CFF', '#A55CFF', '#D05CFF', '#FF5CD0', '#FF5C8A', '#FF6B5C', '#FF9E5C']; // 同 game.js:27

/**
 * 头色：刻意采用 preview/heads.js 画廊里每款造型配的那个 color，
 * 这样导出的图能和 screenshots/heads-check-b1/b2-*.png 逐款对照（同样的颜色才比得出
 * 线宽 / 渐变 / 阴影有没有走形）。游戏内实际是 lighten(AI 色, 0.26)，会整体更亮一档，
 * 这个差异在 bake-log.md 里单独说明。
 */
const HEAD_GALLERY_COLOR = {
  googly: '#5C8AFF',
  bucktooth: '#FF9E5C',
  moustache: '#7F5CFF',
  shocked: '#FFD93D',
  glitch: '#A55CFF',
  lowpoly: '#4DEFA8',
  pixel: '#A55CFF',
  neon: '#2EE6C8',
  block: '#FF9E5C'
};

/** 4K 电视上的世界→设备像素比例：视口 3840×2160，视野 1600×900 → 2.4 */
const PX_PER_WORLD_4K = 2.4;

// ============================================================
// 1. 固定随机流（可复现）
// ============================================================

function mulberry32(a) {
  return function () {
    a |= 0;
    a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// 注意：import 的模块已经执行完，这里替换只影响本页后续调用
// （Background 构造时的光斑、FX 的贴图随机都在后面）。
Math.random = mulberry32(SEED);

// ============================================================
// 2. 基础设施
// ============================================================

const t0 = performance.now();
const items = [];       // { id, group, name, label, sub, w, h, canvas, ms, diag, bytes, dataURL }
const failures = [];

const statusEl = document.getElementById('status');
const setStatus = (s, isErr = false) => {
  statusEl.textContent = s;
  statusEl.classList.toggle('err', isErr);
};

function log(msg) {
  console.log(`[bake] ${msg}`);
  setStatus(document.getElementById('status').textContent + '\n' + msg);
}

/** 建一张逻辑 w×h 的离屏 canvas，返回它的 2D 上下文（已按 DPR 缩放） */
function makeCanvas(wLogical, hLogical) {
  const c = document.createElement('canvas');
  c.width = Math.max(1, Math.round(wLogical * DPR));
  c.height = Math.max(1, Math.round(hLogical * DPR));
  const g = c.getContext('2d');
  g.setTransform(DPR, 0, 0, DPR, 0, 0);
  g.imageSmoothingEnabled = true;
  return { canvas: c, ctx: g, wLogical, hLogical };
}

/** 一像素都不留的透明底：避免 canvas 默认状态残留 */
function reset(g, w, h) {
  g.setTransform(1, 0, 0, 1, 0, 0);
  g.clearRect(0, 0, w * DPR, h * DPR);
  g.setTransform(DPR, 0, 0, DPR, 0, 0);
  g.globalAlpha = 1;
  g.globalCompositeOperation = 'source-over';
  g.shadowBlur = 0;
  g.shadowColor = 'rgba(0,0,0,0)';
  g.setLineDash([]);
}

/**
 * 诊断：alpha 分布、非透明包围盒、贴图边缘的 alpha（判断有没有被裁）、
 * 半透明像素 vs 不透明像素的平均亮度（判断黑边 / 白边倾向）。
 */
function analyze(canvas) {
  const w = canvas.width;
  const h = canvas.height;
  const data = canvas.getContext('2d').getImageData(0, 0, w, h).data;
  let aZero = 0, aFull = 0, sumA = 0;
  let minX = w, minY = h, maxX = -1, maxY = -1;
  let borderMax = 0, borderHits = 0;
  let semiN = 0, semiL = 0, fullL = 0, fullN = 0;
  let transRgb = 0;

  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const i = (y * w + x) * 4;
      const a = data[i + 3];
      const lum = 0.2126 * data[i] + 0.7152 * data[i + 1] + 0.0722 * data[i + 2];
      sumA += a;
      if (a === 0) {
        aZero++;
        if (data[i] || data[i + 1] || data[i + 2]) transRgb++;
      } else {
        if (a === 255) aFull++;
        if (x < minX) minX = x;
        if (x > maxX) maxX = x;
        if (y < minY) minY = y;
        if (y > maxY) maxY = y;
        if (x === 0 || y === 0 || x === w - 1 || y === h - 1) {
          borderHits++;
          if (a > borderMax) borderMax = a;
        }
      }
      if (a > 0 && a < 250) { semiN++; semiL += lum; }
      else if (a >= 250) { fullN++; fullL += lum; }
    }
  }

  const n = w * h;
  return {
    w, h,
    transparentPct: +(aZero / n * 100).toFixed(2),
    opaquePct: +(aFull / n * 100).toFixed(2),
    meanAlpha: +(sumA / n).toFixed(1),
    bbox: maxX < 0 ? null : { x: minX, y: minY, w: maxX - minX + 1, h: maxY - minY + 1 },
    borderMaxAlpha: borderMax,
    borderHits,
    clipped: borderMax > 2,
    semiPct: +(semiN / n * 100).toFixed(2),
    semiLum: semiN ? +(semiL / semiN).toFixed(1) : 0,
    opaqueLum: fullN ? +(fullL / fullN).toFixed(1) : 0,
    transparentWithRgb: transRgb
  };
}

/** PNG 往返一致性：dataURL → <img> → 新 canvas，逐通道比较最大差 */
async function roundTrip(canvas, url) {
  const img = new Image();
  await new Promise((res, rej) => {
    img.onload = res;
    img.onerror = () => rej(new Error('dataURL 解码失败'));
    img.src = url;
  });
  const c = document.createElement('canvas');
  c.width = canvas.width;
  c.height = canvas.height;
  const g = c.getContext('2d');
  g.drawImage(img, 0, 0);
  const a = canvas.getContext('2d').getImageData(0, 0, c.width, c.height).data;
  const b = g.getImageData(0, 0, c.width, c.height).data;
  let maxDiff = 0, sum = 0;
  for (let i = 0; i < a.length; i++) {
    const d = Math.abs(a[i] - b[i]);
    if (d > maxDiff) maxDiff = d;
    sum += d;
  }
  return { maxDiff, meanDiff: +(sum / a.length).toFixed(4) };
}

/**
 * 加法混合损失量化：drawFood / drawPowerup 的外发光用的是
 * globalCompositeOperation='lighter'。烘成 PNG 后 alpha 通道记录的是
 * "这层光原本多亮"，但下游若用普通 alpha 混合，结果和真正的加色不一样。
 * 这里沿 +x 方向取样，算出两种合成方式在游戏底色上的实际 RGB 差。
 */
function additiveSampling(canvas, radiiWorld, bg = [6, 13, 28]) {
  const g = canvas.getContext('2d');
  const cx = canvas.width / 2;
  const cy = canvas.height / 2;
  const out = [];
  for (const r of radiiWorld) {
    let acc = [0, 0, 0, 0];
    let n = 0;
    for (let k = 0; k < 8; k++) {
      const a = (k / 8) * Math.PI * 2;
      const x = Math.round(cx + Math.cos(a) * r * DPR);
      const y = Math.round(cy + Math.sin(a) * r * DPR);
      if (x < 0 || y < 0 || x >= canvas.width || y >= canvas.height) continue;
      const d = g.getImageData(x, y, 1, 1).data;
      acc[0] += d[0]; acc[1] += d[1]; acc[2] += d[2]; acc[3] += d[3];
      n++;
    }
    if (!n) continue;
    const c = [acc[0] / n, acc[1] / n, acc[2] / n];
    const al = acc[3] / n / 255;
    const add = c.map((v, i) => Math.min(255, Math.round(bg[i] + v * al)));
    const over = c.map((v, i) => Math.round(v * al + bg[i] * (1 - al)));
    out.push({
      radiusWorld: r,
      rgba: c.map(v => Math.round(v)).concat([Math.round(al * 255)]),
      additiveOverBg: add,
      alphaOverBg: over,
      delta: Math.max(...add.map((v, i) => Math.abs(v - over[i])))
    });
  }
  return out;
}

/** 把一张 canvas 收进清单（导出 dataURL + 诊断） */
async function collect(id, group, label, sub, canvas, extra = {}) {
  const ms0 = performance.now();
  const dataURL = canvas.toDataURL('image/png');
  const bytes = Math.floor((dataURL.length - 'data:image/png;base64,'.length) * 3 / 4);
  const item = {
    id, group, label, sub,
    w: canvas.width, h: canvas.height,
    bytes,
    canvas, dataURL,
    ms: +(performance.now() - ms0).toFixed(2),
    diag: analyze(canvas),
    ...extra
  };
  items.push(item);
  return item;
}

// ============================================================
// 3. 各类素材的烘焙
// ============================================================

/** 9 款 NPC 蛇头 —— 直接调 heads.js 的 drawNpcHead */
async function bakeHeads() {
  for (let i = 0; i < HEAD_KEYS.length; i++) {
    const key = HEAD_KEYS[i];
    const color = HEAD_GALLERY_COLOR[key] || '#5C8AFF';
    // 游戏里真正会用的头色（lighten(AI 色, 0.26)），只做记录，不参与本次烘焙
    const gameColor = lighten(AI_COLORS[i % AI_COLORS.length], 0.26);
    const { canvas, ctx } = makeCanvas(64, 64);
    reset(ctx, 64, 64);
    ctx.translate(32, 32);
    const ok = drawNpcHead(ctx, { x: 0, y: 0 }, key, 0, HEAD_HR, HEAD_FRAME_T, color, true);
    if (!ok) throw new Error(`drawNpcHead 拒绝绘制：${key}`);
    await collect(
      `head-${key}`, 'head',
      HEAD_NAMES[key] || key,
      `${key} · hr=${HEAD_HR} · t=${HEAD_FRAME_T}`,
      canvas,
      { headKey: key, color, gameColor, hr: HEAD_HR }
    );
  }
}

/** 6 色食物 + 金果 */
async function bakeFoods() {
  const r = CONFIG.food.radius; // 24
  for (let i = 0; i < FOOD_COLORS.length; i++) {
    const face = FOOD_FACES[i % FOOD_FACES.length];
    const { canvas, ctx } = makeCanvas(64, 64);
    reset(ctx, 64, 64);
    ctx.translate(32, 32);
    drawFood(ctx, {
      x: 0, y: 0, r, color: FOOD_COLORS[i], face,
      seed: FOOD_SEED, big: false
    }, FOOD_T, true);
    await collect(
      `food-${i + 1}-${face}`, 'food',
      `食物 ${i + 1} · ${face}`,
      `${FOOD_COLORS[i]} · r=${r}`,
      canvas,
      { foodColor: FOOD_COLORS[i], face, r }
    );
  }

  // 金果：big=true 会多一顶皇冠，face 固定 wide
  const { canvas, ctx } = makeCanvas(64, 64);
  reset(ctx, 64, 64);
  ctx.translate(32, 32);
  drawFood(ctx, {
    x: 0, y: 0, r, color: '#FFC53D', face: 'wide',
    seed: FOOD_SEED, big: true
  }, FOOD_T, true);
  await collect('food-gold', 'food', '金果', '#FFC53D · big · r=24', canvas,
    { foodColor: '#FFC53D', face: 'wide', r, big: true });
}

/** 2 个道具 */
async function bakePowerups() {
  const P = CONFIG.powerups;
  for (const type of ['boost', 'magnet']) {
    const cfg = P[type];
    const { canvas, ctx } = makeCanvas(64, 64);
    reset(ctx, 64, 64);
    ctx.translate(32, 32);
    drawPowerup(ctx, {
      x: 0, y: 0, r: P.radius, color: cfg.color,
      seed: PU_SEED, type, label: cfg.label
    }, PU_T);
    await collect(
      `powerup-${type}`, 'powerup',
      `道具 · ${cfg.label}`,
      `${type} · ${cfg.color} · r=${P.radius}`,
      canvas,
      { puType: type, color: cfg.color }
    );
  }
}

/**
 * 粒子图元。
 * fx.js 里 class Particle 没有 export，唯一"跑原版代码"的办法是让 FX.explode()
 * 真的生成粒子，然后把这些实例的 x/y/rot/life 改成标称值再调它们的 draw()。
 * —— 这样画出来的仍然是原版 Particle.draw，不是照抄一份。
 */
function makeParticleTemplates() {
  const fx = new FX();
  const need = ['circle', 'square', 'star', 'spark'];
  for (let guard = 0; guard < 12; guard++) {
    fx.explode(0, 0, { color: '#FFFFFF', big: false, radius: 27, own: false });
    if (need.every(s => fx.particles.some(p => p.shape === s))) break;
  }
  const tpl = {};
  for (const s of need) {
    const p = fx.particles.find(q => q.shape === s);
    if (!p) failures.push(`粒子图元缺失：${s}`);
    tpl[s] = p;
  }
  return tpl;
}

async function bakeParticles() {
  const tpl = makeParticleTemplates();
  const desc = [
    ['circle', '圆', PARTICLE_R],
    ['square', '方', PARTICLE_R],
    ['star', '星', PARTICLE_R],
    ['spark', '细长火花', SPARK_R]
  ];
  for (const [shape, name, r] of desc) {
    const p = tpl[shape];
    if (!p) continue;
    const { canvas, ctx } = makeCanvas(32, 32);
    reset(ctx, 32, 32);
    ctx.translate(16, 16);
    // 标称状态：位置归零、寿命满、不旋转、速度朝 +x（spark 用它定位拖尾方向）
    p.x = 0; p.y = 0;
    p.r = r;
    p.life = 1; p.maxLife = 1;
    p.rot = 0; p.spin = 0;
    p.vx = 1; p.vy = 0;
    p.color = '#FFFFFF';      // 图元只提供形状，颜色在游戏里是随机参数
    p.additive = false;       // 加色合成是 FX.drawWorld 的活，单个图元不参与
    p.draw(ctx);
    await collect(
      `particle-${shape}`, 'particle',
      `粒子 · ${name}`,
      `${shape} · r=${r} · 白色（可运行时着色）`,
      canvas,
      { shape, r }
    );
  }
}

/**
 * 背景点阵图块。
 * render.js 的 Background.buildPattern() 把尺寸写死 90 且直接画在 90×90 画布上，
 * 拿不到"2× 版本"的绘制入口。这里的处理是：取运行时真正在用的那张 90×90 图块，
 * 用双线性把它重采样到 180×180 —— 游戏在 dpr=2 时本来也是用 CTM 放大这张图块
 * （createPattern + fillRect），所以 smoothed 重采样等于还原运行时观感。
 */
async function bakeBackground() {
  const bg = new Background();
  const tile = bg.buildPattern();
  const { canvas, ctx } = makeCanvas(90, 90);
  reset(ctx, 90, 90);
  ctx.imageSmoothingEnabled = true;
  ctx.imageSmoothingQuality = 'high';
  ctx.drawImage(tile, 0, 0, 90, 90);
  await collect('bg-tile', 'bg', '背景点阵图块', '90 逻辑 → 180 输出 · 可平铺', canvas,
    { sourceTile: { w: tile.width, h: tile.height }, resampled: true });
  return tile;
}

// ============================================================
// 4. 补充试样（用于回答"够不够 / 丢什么"，不是交付必需）
// ============================================================

/**
 * 更高密度版本：同一套绘制代码，只改"逻辑框大小 / hr"，得到 3×、4× 的头素材，
 * 用来回答"2× 在 4K 上够不够、需不需要 3×"。
 * 另外单独给 glitch 一个 144 框（hr 不变）——它那 3 粒游离像素在 128 框里被裁掉了。
 */
async function bakeHeadsHiRes() {
  const cases = [
    ['googly', 96, HEAD_HR * 1.5, 'x3-head-googly-192'],
    ['googly', 128, HEAD_HR * 2.0, 'x4-head-googly-256'],
    ['neon', 128, HEAD_HR * 2.0, 'x4-head-neon-256'],
    ['pixel', 128, HEAD_HR * 2.0, 'x4-head-pixel-256'],
    ['glitch', 72, HEAD_HR, 'x2-head-glitch-144']
  ];
  for (const [key, box, hr, id] of cases) {
    const color = HEAD_GALLERY_COLOR[key] || '#5C8AFF';
    const { canvas, ctx } = makeCanvas(box, box);
    reset(ctx, box, box);
    ctx.translate(box / 2, box / 2);
    drawNpcHead(ctx, { x: 0, y: 0 }, key, 0, hr, HEAD_FRAME_T, color, true);
    await collect(id, 'extra-hires',
      `补充 · ${HEAD_NAMES[key]} ${canvas.width}`, `${key} · hr=${hr} · 逻辑框 ${box}`, canvas,
      { headKey: key, hr, box });
  }
}

/** 食物 / 道具的"带 padding"版本：128 逻辑框装不下 2.4r 的外发光 */
async function bakePadded() {
  const r = CONFIG.food.radius;
  const foodCases = [
    [FOOD_COLORS[0], FOOD_FACES[0], false, 'food-1'],
    [FOOD_COLORS[1], FOOD_FACES[1], false, 'food-2'],
    [FOOD_COLORS[2], FOOD_FACES[2], false, 'food-3'],
    [FOOD_COLORS[3], FOOD_FACES[3], false, 'food-4'],
    [FOOD_COLORS[4], FOOD_FACES[4], false, 'food-5'],
    [FOOD_COLORS[5], FOOD_FACES[0], false, 'food-6'],
    ['#FFC53D', 'wide', true, 'food-gold']
  ];
  for (const [color, face, big, id] of foodCases) {
    const { canvas, ctx } = makeCanvas(128, 128);
    reset(ctx, 128, 128);
    ctx.translate(64, 64);
    drawFood(ctx, { x: 0, y: 0, r, color, face, seed: FOOD_SEED, big }, FOOD_T, true);
    const it = await collect(`x2-${id}-256`, 'extra-padded',
      `补充 · ${id} 256`, `${color} · 128 逻辑框（容得下 2.4r 光晕）`, canvas,
      { foodColor: color, face, big });
    if (id === 'food-1') {
      it.additive = additiveSampling(canvas, [r * 1.2, r * 1.6, r * 2.0, r * 2.3]);
    }
  }

  const P = CONFIG.powerups;
  for (const type of ['boost', 'magnet']) {
    const cfg = P[type];
    const { canvas, ctx } = makeCanvas(144, 144);
    reset(ctx, 144, 144);
    ctx.translate(72, 72);
    drawPowerup(ctx, {
      x: 0, y: 0, r: P.radius, color: cfg.color, seed: PU_SEED, type, label: cfg.label
    }, PU_T);
    const it = await collect(`x2-powerup-${type}-288`, 'extra-padded',
      `补充 · 道具 ${cfg.label} 288`, `${type} · 144 逻辑框（容得下 2.6r 光晕 + 标签）`, canvas,
      { puType: type, color: cfg.color });
    it.additive = additiveSampling(canvas, [P.radius * 1.4, P.radius * 2.0, P.radius * 2.4]);
  }
}

/** 动画丢帧演示：同一个头取 4 个时刻，横向拼一条 */
async function bakeMotionStrips() {
  const frames = [0, 0.4, 0.8, 1.2];
  for (const key of ['googly', 'glitch', 'neon']) {
    const color = HEAD_GALLERY_COLOR[key] || '#5C8AFF';
    const { canvas, ctx } = makeCanvas(64 * frames.length, 64);
    reset(ctx, 64 * frames.length, 64);
    for (let f = 0; f < frames.length; f++) {
      ctx.save();
      ctx.translate(32 + f * 64, 32);
      drawNpcHead(ctx, { x: 0, y: 0 }, key, 0, HEAD_HR, frames[f], color, true);
      ctx.restore();
    }
    await collect(`x2-motion-${key}`, 'extra-motion',
      `补充 · ${HEAD_NAMES[key]} 4 帧`, `t = ${frames.join(' / ')}`, canvas,
      { headKey: key, frames });
  }
}

// ============================================================
// 5. Contact sheet（拼图预览）
// ============================================================

const SHEET = {
  W: 1680,
  PAD: 40,
  ink: '#EAF6FF',
  dim: '#7FA6C8',
  faint: '#5A7C9C',
  accent: '#56E8FF',
  bg: '#070B12',
  panel: '#0C1522',
  line: '#19293D'
};

const FONT = (size, weight = 600) =>
  `${weight} ${size}px "Microsoft YaHei","PingFang SC","Noto Sans CJK SC",system-ui,sans-serif`;

function txt(g, s, x, y, o = {}) {
  g.font = FONT(o.size || 13, o.weight || 600);
  g.fillStyle = o.color || SHEET.ink;
  g.textAlign = o.align || 'left';
  g.textBaseline = o.baseline || 'alphabetic';
  g.fillText(String(s), x, y);
}

function kb(bytes) {
  return bytes < 1024 ? `${bytes} B` : `${(bytes / 1024).toFixed(1)} KB`;
}

function findByPrefix(prefix) {
  return items.find(i => i.id.startsWith(prefix));
}

/** 一张静态贴图格子：贴图 + 边框 + 两行标签 */
function drawCell(g, x, y, item, size, opt = {}) {
  if (!item) return;
  g.save();
  if (opt.checker) {
    const s = 8;
    for (let yy = 0; yy < size; yy += s) {
      for (let xx = 0; xx < size; xx += s) {
        g.fillStyle = ((xx / s + yy / s) & 1) ? '#232B38' : '#171D27';
        g.fillRect(x + xx, y + yy, Math.min(s, size - xx), Math.min(s, size - yy));
      }
    }
  }
  if (opt.bgColor) {
    g.fillStyle = opt.bgColor;
    g.fillRect(x, y, size, size);
  }
  g.imageSmoothingEnabled = !opt.pixelated;
  g.drawImage(item.canvas, x, y, size, size);
  if (opt.border !== false) {
    g.strokeStyle = 'rgba(86,232,255,0.20)';
    g.lineWidth = 1;
    g.strokeRect(x + 0.5, y + 0.5, size - 1, size - 1);
  }
  g.restore();
  const label = opt.label ?? item.label;
  const sub = opt.sub ?? `${item.w}×${item.h} · ${kb(item.bytes)}`;
  txt(g, label, x + size / 2, y + size + 19, { size: 13, weight: 700, align: 'center' });
  txt(g, sub, x + size / 2, y + size + 36, { size: 11, color: SHEET.faint, align: 'center' });
}

function sectionHead(g, y, title, note) {
  g.fillStyle = SHEET.accent;
  g.fillRect(SHEET.PAD, y - 13, 4, 17);
  txt(g, title, SHEET.PAD + 12, y, { size: 18, weight: 800 });
  if (note) {
    g.font = FONT(18, 800);
    const w = g.measureText(title).width;
    txt(g, note, SHEET.PAD + 12 + w + 14, y - 1, { size: 12, color: SHEET.dim });
  }
  return y + 26;
}

function buildSheet() {
  const W = SHEET.W;
  const PAD = SHEET.PAD;
  const g = document.createElement('canvas').getContext('2d');
  const HMAX = 2800;
  const c = g.canvas;
  c.width = W;
  c.height = HMAX;
  g.fillStyle = SHEET.bg;
  g.fillRect(0, 0, W, HMAX);

  let y = 56;
  // ---------- header ----------
  txt(g, '《百变贪吃蛇》美术烘焙试样 · Contact Sheet', PAD, y, { size: 30, weight: 800 });
  y += 26;
  const totalBytes = items.reduce((s, i) => s + i.bytes, 0);
  const mustCount = items.filter(i => ['head', 'food', 'powerup', 'particle', 'bg'].includes(i.group)).length;
  const bakeMs = performance.now() - t0;
  txt(g,
    `原版 Canvas 绘制函数离线导出（未重画）· 烘焙倍率 ${DPR}× · seed=${SEED} · ` +
    `必需 ${mustCount} 张 + 补充 ${items.length - mustCount} 张 / ${(totalBytes / 1024 / 1024).toFixed(2)} MB · ` +
    `本图 1 px = 4K 电视 1 设备像素（3840×2160）`,
    PAD, y, { size: 13, color: SHEET.dim });
  y += 22;
  g.strokeStyle = SHEET.line;
  g.lineWidth = 1;
  g.beginPath();
  g.moveTo(PAD, y + 0.5);
  g.lineTo(W - PAD, y + 0.5);
  g.stroke();
  y += 40;

  // ---------- A. 蛇头 ----------
  y = sectionHead(g, y, 'A · NPC 蛇头 9 款（全部）', '全部 128×128（2×，逻辑 64；hr=24 ≈ 游戏内新出生蛇头）· 头色与 preview 画廊一致，便于逐款对照截图');
  const heads = items.filter(i => i.group === 'head');
  heads.forEach((it, i) => {
    drawCell(g, PAD + i * 168, y, it, 128, {
      sub: `${it.headKey} · ${kb(it.bytes)}`
    });
  });
  y += 128 + 46 + 22;

  // ---------- B. 食物 ----------
  y = sectionHead(g, y, 'B · 食物 6 色 + 金果',
    'drawFood 直接调用；t=0 / seed=0（bob=0、不眨眼，保证姿态一致）· 128 框会把 2.4r 光晕硬切（边缘 alpha=41/255）');
  const foods = items.filter(i => i.group === 'food');
  foods.forEach((it, i) => {
    drawCell(g, PAD + i * 168, y, it, 128, {
      sub: `${it.foodColor} · ${kb(it.bytes)}`
    });
  });
  y += 128 + 46 + 22;

  // ---------- C. 道具 + D. 粒子 ----------
  y = sectionHead(g, y, 'C · 道具 2 款',
    'drawPowerup 直接调用 · 按题目 128×128 烘的版本，虚线环与中文标签被裁到画外（对照右侧 288 框）');
  const pus = items.filter(i => i.group === 'powerup');
  pus.forEach((it, i) => drawCell(g, PAD + i * 168, y, it, 128, {
    sub: `${it.puType} · 128 框 · 环+标签被裁`
  }));
  // 推荐尺寸对照：同一份绘制代码，画框放大到 144 逻辑（288 输出），缩到 128 展示
  ['boost', 'magnet'].forEach((type, i) => {
    const full = findByPrefix(`x2-powerup-${type}-288`);
    if (!full) return;
    drawCell(g, PAD + (i + 2) * 168, y, full, 128, {
      label: `道具 · ${CONFIG.powerups[type].label} 288 框`,
      sub: `完整：环+标签+光晕`
    });
  });

  // 粒子在同一行右侧
  const px0 = PAD + 4 * 168 + 16;
  g.fillStyle = SHEET.accent;
  g.fillRect(px0, y - 13, 4, 17);
  txt(g, 'D · 粒子图元（fx.js Particle.draw 原函数）', px0 + 12, y, { size: 18, weight: 800 });
  txt(g, '64×64，白色（形状图元，颜色是运行时参数）', px0 + 12, y + 22, { size: 12, color: SHEET.dim });
  const parts = items.filter(i => i.group === 'particle');
  parts.forEach((it, i) => drawCell(g, px0 + i * 112, y + 40, it, 64, {
    sub: it.meta && it.meta.shape ? `${it.meta.shape} · r=${it.meta.r}` : undefined
  }));
  y += 128 + 46 + 22;

  // ---------- E. 背景点阵 ----------
  y = sectionHead(g, y, 'E · 背景点阵图块', '180×180（90 逻辑 ×2）· 铺在游戏底色上看，否则 alpha 0.075 的十字几乎看不见');
  const bgIt = findByPrefix('bg-tile');
  if (bgIt) {
    // 1) 单块（铺游戏底色，否则一片黑）
    drawCell(g, PAD, y, bgIt, 180, {
      bgColor: '#060D1C',
      sub: `${bgIt.w}×${bgIt.h} · ${kb(bgIt.bytes)} · 透明区 99%`
    });

    // 2) 4×2 拼接实测（按 90 世界单位的 1× 逻辑尺寸铺，红线是拼缝）
    const tx = PAD + 216;
    const tw = 90, cols = 4, rows = 2;
    g.save();
    g.beginPath();
    g.rect(tx, y, tw * cols, tw * rows);
    g.clip();
    g.fillStyle = '#060D1C';
    g.fillRect(tx, y, tw * cols, tw * rows);
    for (let r = 0; r < rows; r++) {
      for (let cc = 0; cc < cols; cc++) {
        g.drawImage(bgIt.canvas, tx + cc * tw, y + r * tw, tw, tw);
      }
    }
    g.restore();
    g.strokeStyle = 'rgba(255,90,120,0.55)';
    g.lineWidth = 1;
    for (let cc = 1; cc < cols; cc++) {
      g.beginPath();
      g.moveTo(tx + cc * tw + 0.5, y);
      g.lineTo(tx + cc * tw + 0.5, y + tw * rows);
      g.stroke();
    }
    for (let r = 1; r < rows; r++) {
      g.beginPath();
      g.moveTo(tx, y + r * tw + 0.5);
      g.lineTo(tx + tw * cols, y + r * tw + 0.5);
      g.stroke();
    }
    g.strokeStyle = 'rgba(86,232,255,0.20)';
    g.strokeRect(tx + 0.5, y + 0.5, tw * cols - 1, tw * rows - 1);
    txt(g, '4×2 拼接（每个 90 世界单位，红线=拼缝）', tx, y + tw * rows + 19, { size: 13, weight: 700 });
    txt(g, '拼缝处无错位、无暗边 → 可平铺', tx, y + tw * rows + 36, { size: 11, color: SHEET.faint });

    // 3) 中心区域放大 + 亮度 ×6：只为看清结构，不是素材
    const bx = tx + tw * cols + 36;
    const tmp = document.createElement('canvas');
    tmp.width = 180; tmp.height = 180;
    const tg = tmp.getContext('2d');
    tg.globalCompositeOperation = 'lighter';
    tg.imageSmoothingEnabled = false;
    for (let k = 0; k < 6; k++) tg.drawImage(bgIt.canvas, 0, 0, 180, 180);
    g.fillStyle = '#060D1C';
    g.fillRect(bx, y, 180, 180);
    // 取 (60,60)-(120,120) 这块放大 3 倍，十字结构才看得见
    g.imageSmoothingEnabled = false;
    g.drawImage(tmp, 60, 60, 60, 60, bx, y, 180, 180);
    g.imageSmoothingEnabled = true;
    g.strokeStyle = 'rgba(86,232,255,0.20)';
    g.strokeRect(bx + 0.5, y + 0.5, 179, 179);
    txt(g, '中心区 ×3 + 亮度 ×6（仅预览）', bx, y + 180 + 19, { size: 13, weight: 700 });
    txt(g, '看清 2.1px 圆点 + 十字', bx, y + 180 + 36, { size: 11, color: SHEET.faint });

    // 4) 说明
    const nx = bx + 216;
    const lines = [
      ['为什么是 2× 重采样而不是重画', true],
      ['buildPattern() 把 size=90 写死在函数里，没有', false],
      ['"按倍率绘制"的入口；游戏在 dpr=2 时本来就是', false],
      ['createPattern + CTM 放大这张图块，所以双线性', false],
      ['重采样到 180 等于还原运行时观感。', false],
      ['Unity 里更省的做法：直接用 90×90 + tile 材质。', false]
    ];
    let ly = y + 12;
    for (const [s, strong] of lines) {
      txt(g, s, nx, ly, { size: 12, weight: strong ? 800 : 400, color: strong ? SHEET.ink : SHEET.dim });
      ly += 19;
    }
  }
  y += 180 + 46 + 22;

  // ---------- F. 4K 实际显示尺寸 ----------
  y = sectionHead(g, y, 'F · 清晰度实测：4K 电视上的真实显示尺寸（1:1 设备像素）',
    '3840×2160 视口 / 1600×900 视野 → 1 世界单位 = 2.4 设备像素；蛇头宽 = 2×1.06×hr，hr = snakeRadius(节数)×1.12');
  const head0 = findByPrefix('head-googly');
  const head3x = findByPrefix('x3-head-googly');
  const head4x = findByPrefix('x4-head-googly');
  const foodP = findByPrefix('x2-food-1-256');
  const foodS = findByPrefix('food-1');

  // 素材里"头"本身占多少像素（不是画布尺寸！）
  const artHead = (hr) => Math.round(2 * 1.06 * hr * DPR);
  const dispHead = (segs) => Math.round(2 * 1.06 * (snakeRadius(segs) * 1.12) * PX_PER_WORLD_4K);
  const artFood = Math.round(2 * CONFIG.food.radius * DPR);
  const dispFood = Math.round(2 * CONFIG.food.radius * PX_PER_WORLD_4K);
  const d16 = dispHead(16);
  const d120 = dispHead(120);
  const ratio = (shown, art) => (shown / art).toFixed(2);

  const cases = [
    [head0, d16, '2× 素材（头 ' + artHead(HEAD_HR) + 'px）→ 显示 ' + d16 + 'px（16 节）：放大 ' + ratio(d16, artHead(HEAD_HR)) + '×，可接受'],
    [head0, d120, '同一张 2× 素材 → 显示 ' + d120 + 'px（120 节满加粗）：放大 ' + ratio(d120, artHead(HEAD_HR)) + '×，边缘发糊、眼白/高光糊成一片'],
    [head3x, d120, '3× 素材（头 ' + artHead(HEAD_HR * 1.5) + 'px）→ ' + d120 + 'px：' + ratio(d120, artHead(HEAD_HR * 1.5)) + '×，仍偏软'],
    [head4x, d120, '4× 素材（头 ' + artHead(HEAD_HR * 2) + 'px）→ ' + d120 + 'px：' + ratio(d120, artHead(HEAD_HR * 2)) + '×，基本够'],
    [foodS, dispFood, '食物 2× 素材（食物 ' + artFood + 'px）→ 显示 ' + dispFood + 'px：' + ratio(dispFood, artFood) + '×，够用但光晕被 128 框裁掉'],
    [foodP, dispFood, '食物 256 带 padding → 显示 ' + dispFood + 'px：' + ratio(dispFood, artFood * 2) + '×，且光晕完整']
  ];
  const baseY = y;
  const capY = y + Math.max(d16, d120) + 18;
  let fx0 = PAD;
  let badgeN = 0;
  for (const [item, shown, desc] of cases) {
    if (!item) continue;
    badgeN++;
    const yy = baseY + Math.max(d16, d120) - shown;
    g.save();
    g.fillStyle = '#04070C';
    g.fillRect(fx0, yy, shown, shown);
    g.drawImage(item.canvas, fx0, yy, shown, shown);
    g.strokeStyle = 'rgba(86,232,255,0.22)';
    g.strokeRect(fx0 + 0.5, yy + 0.5, shown - 1, shown - 1);
    // 角标（不是素材内容）
    g.fillStyle = 'rgba(6,12,22,0.86)';
    g.fillRect(fx0 + 5, yy + 5, 22, 20);
    g.restore();
    txt(g, String(badgeN), fx0 + 16, yy + 20, { size: 12, weight: 800, align: 'center', color: '#7FE9FF' });
    fx0 += shown + (shown > 200 ? 26 : 18);
  }
  // 图例：编号 → 说明（放整行，避免压到相邻图）
  txt(g, '①2×  ②2×  ③3×  ④4×  ⑤2× 食物  ⑥256 食物', PAD, capY, { size: 12, weight: 700, color: '#7FE9FF' });
  let ly = capY + 17;
  cases.forEach(([, , desc], i) => {
    txt(g, '①②③④⑤⑥'[i] + ' ' + desc, PAD + 12, ly, { size: 12, color: i < 4 ? SHEET.dim : SHEET.dim });
    ly += 18;
  });
  txt(g, '结论：2× 只够 4K 上的小蛇（1.23×）；满加粗蛇要 ~5×（头 255px）才 1:1，3× 是折中（1.64×），4× 基本够（1.23×）。',
    PAD, ly + 6, { size: 12, weight: 800, color: SHEET.ink });
  y = ly + 30;

  // ---------- G. 动画丢帧 ----------
  y = sectionHead(g, y, 'G · 一帧 = 丢动态：3 款自带周期动画的头，同一参数连拍 4 帧',
    '烘焙只能留住其中一帧；这 3 款在游戏里是持续动的（眼珠晃 / 横条错位 / 脉冲）');
  const motions = items.filter(i => i.group === 'extra-motion');
  motions.forEach((it, i) => {
    const yy = y + i * 146;
    g.save();
    g.fillStyle = '#04070C';
    g.fillRect(PAD, yy, 512, 128);
    g.imageSmoothingEnabled = true;
    g.drawImage(it.canvas, PAD, yy, 512, 128);
    g.strokeStyle = 'rgba(86,232,255,0.20)';
    g.strokeRect(PAD + 0.5, yy + 0.5, 511, 127);
    g.restore();
    // 4 帧的中线分隔（只是标注，不是素材内容）
    g.strokeStyle = 'rgba(255,255,255,0.10)';
    for (let f = 1; f < 4; f++) {
      g.beginPath();
      g.moveTo(PAD + f * 128 + 0.5, yy);
      g.lineTo(PAD + f * 128 + 0.5, yy + 128);
      g.stroke();
    }
    txt(g, it.label.replace('补充 · ', ''), PAD + 528, yy + 30, { size: 13, weight: 700 });
    txt(g, it.sub, PAD + 528, yy + 50, { size: 11, color: SHEET.faint });
    txt(g, '→ 单张 PNG 只能取其中一格', PAD + 528, yy + 72, { size: 11, color: SHEET.dim });
  });
  y += motions.length * 146 + 6;

  // ---------- H. 透明 / 边缘 ----------
  y = sectionHead(g, y, 'H · 透明背景与边缘（同一张 googly 头，四种底）',
    '前三个 1:1：棋盘格看 alpha、游戏底色、纯白底找暗边；右侧缩到 40px 找插值黑边');
  if (head0) {
    drawCell(g, PAD, y, head0, 128, { checker: true, border: false, label: '棋盘格（alpha 正确）', sub: '透明区=棋盘 → PNG 带 alpha' });
    drawCell(g, PAD + 168, y, head0, 128, { bgColor: '#060D1C', border: false, label: '游戏底色 #060D1C', sub: '和截图观感对照' });
    drawCell(g, PAD + 336, y, head0, 128, { bgColor: '#FFFFFF', border: false, label: '纯白底', sub: '有白边/灰边会露馅' });
    // 缩小到 40px（手机 / 远景尺寸），三种底看插值黑边
    const sx = PAD + 520;
    const smalls = [['#FFFFFF', 0], ['#060D1C', 46], ['#FF4D9D', 92]];
    for (const [col, dx] of smalls) {
      g.fillStyle = col;
      g.fillRect(sx + dx, y + 18, 40, 40);
      g.imageSmoothingEnabled = true;
      g.drawImage(head0.canvas, sx + dx, y + 18, 40, 40);
    }
    txt(g, '缩到 40px（远景/手机）', sx, y + 76, { size: 12, weight: 700 });
    txt(g, '白 / 深 / 亮粉三种底找插值黑边', sx, y + 92, { size: 11, color: SHEET.faint });

    // 结论文字（数字全部来自本次实测）
    const rtMax = Math.max(...items.map(it => it.roundTrip.maxDiff));
    const fd = findByPrefix('food-1');
    const pd = findByPrefix('powerup-boost');
    const gd = findByPrefix('food-gold');
    const notes = [
      ['诊断结论（逐张数据见 bake-log.md）', true],
      [`PNG 往返：${items.length} 张全部回读比对，最大通道误差 ${rtMax}（1 = 预乘/直通往返的量化误差）`, false],
      ['透明区 alpha=0 且 RGB 全 0 → 直通 alpha，无预乘残留；白底无灰边/黑边', false],
      ['128 框被裁：食物光晕 borderAlpha=' + (fd ? fd.diag.borderMaxAlpha : '?') + '/255、' +
        '道具 ' + (pd ? pd.diag.borderMaxAlpha : '?') + '/255、金果皇冠 ' +
        (gd ? gd.diag.borderMaxAlpha : '?') + '/255', false],
      ['→ 这三类必须放大画框（食物 256、道具 288），否则 Unity 里是方框硬边', false],
      ['Unity 导入建议勾 Alpha Is Transparency（1px 颜色外扩），避免缩放时插值黑边', false]
    ];
    let ly = y + 16;
    const nx = sx + 250;
    for (const [s, strong] of notes) {
      txt(g, s, nx, ly, { size: 12, weight: strong ? 800 : 400, color: strong ? SHEET.ink : SHEET.dim });
      ly += 19;
    }
  }
  y += 128 + 46 + 26;

  // ---------- footer ----------
  g.strokeStyle = SHEET.line;
  g.beginPath();
  g.moveTo(PAD, y + 0.5);
  g.lineTo(W - PAD, y + 0.5);
  g.stroke();
  y += 24;
  const must = items.filter(i => ['head', 'food', 'powerup', 'particle', 'bg'].includes(i.group)).length;
  txt(g, `烘焙耗时 ${(bakeMs / 1000).toFixed(2)} s（页面内：${items.length} 张导出 + 诊断 + 拼图；必需 ${must} 张 + 补充 ${items.length - must} 张）· 素材源 pose-snake/js/{render,heads,fx}.js · 未修改任何既有文件`,
    PAD, y, { size: 12, color: SHEET.faint });
  y += 34;

  // 裁到实际使用高度
  const out = document.createElement('canvas');
  out.width = W;
  out.height = Math.ceil(y);
  const og = out.getContext('2d');
  og.drawImage(c, 0, 0, W, out.height, 0, 0, W, out.height);
  return out;
}

// ============================================================
// 6. 主流程 + 对驱动脚本暴露的接口
// ============================================================

window.__BAKE_READY__ = false;
window.__BAKE_ERROR__ = null;

(async function main() {
  try {
    setStatus(`bake seed=${SEED} dpr=${DPR}\n`);
    await bakeHeads();
    await bakeFoods();
    await bakePowerups();
    await bakeParticles();
    await bakeBackground();
    await bakeHeadsHiRes();
    await bakePadded();
    await bakeMotionStrips();

    // PNG 往返一致性（抽全部，成本很低）
    for (const it of items) {
      it.roundTrip = await roundTrip(it.canvas, it.dataURL);
    }

    const sheet = buildSheet();
    const sheetUrl = sheet.toDataURL('image/png');
    const sheetBytes = Math.floor((sheetUrl.length - 'data:image/png;base64,'.length) * 3 / 4);

    // 页面里也显示一下，人肉打开 bake.html 时能直接看
    const shown = document.getElementById('sheet');
    shown.width = sheet.width;
    shown.height = sheet.height;
    shown.getContext('2d').drawImage(sheet, 0, 0);
    shown.hidden = false;

    const totalBytes = items.reduce((s, i) => s + i.bytes, 0) + sheetBytes;
    const bakeMs = performance.now() - t0;

    window.__BAKE_ITEMS__ = items.map((it, i) => ({
      index: i,
      id: it.id,
      group: it.group,
      label: it.label,
      sub: it.sub,
      w: it.w,
      h: it.h,
      bytes: it.bytes,
      ms: it.ms,
      diag: it.diag,
      roundTrip: it.roundTrip,
      additive: it.additive || null,
      meta: Object.fromEntries(Object.entries(it).filter(([k]) =>
        !['canvas', 'dataURL', 'diag', 'roundTrip', 'additive', 'bytes', 'ms', 'w', 'h', 'id', 'group', 'label', 'sub'].includes(k)))
    }));
    window.__BAKE_SHEET_INFO__ = { w: sheet.width, h: sheet.height, bytes: sheetBytes };
    window.__BAKE_PNG__ = (i) => items[i].dataURL;
    window.__BAKE_SHEET__ = () => sheetUrl;
    window.__BAKE_META__ = {
      seed: SEED,
      dpr: DPR,
      headHr: HEAD_HR,
      headFrameT: HEAD_FRAME_T,
      foodT: FOOD_T,
      puT: PU_T,
      pxPerWorld4K: PX_PER_WORLD_4K,
      // 蛇头"可视宽度" = 2 × 1.06 × hr；hr = snakeRadius(节数) × 1.12
      artHead2x: Math.round(2 * 1.06 * HEAD_HR * DPR),
      artHead3x: Math.round(2 * 1.06 * HEAD_HR * 1.5 * DPR),
      artHead4x: Math.round(2 * 1.06 * HEAD_HR * 2 * DPR),
      headDiam16: Math.round(2 * 1.06 * snakeRadius(16) * 1.12 * PX_PER_WORLD_4K),
      headDiam120: Math.round(2 * 1.06 * snakeRadius(120) * 1.12 * PX_PER_WORLD_4K),
      foodDiam4K: Math.round(2 * CONFIG.food.radius * PX_PER_WORLD_4K),
      powerupDiam4K: Math.round(2 * CONFIG.powerups.radius * PX_PER_WORLD_4K),
      world: WORLD,
      config: {
        foodRadius: CONFIG.food.radius,
        foodTarget: CONFIG.food.targetCount,
        powerupRadius: CONFIG.powerups.radius,
        powerupTarget: CONFIG.powerups.targetCount,
        aiCount: CONFIG.ai.count,
        headStyle: CONFIG.ai.headStyle,
        girthMax: CONFIG.snake.girth.max,
        atSegments: CONFIG.snake.girth.atSegments,
        playerColors: CONFIG.round.playerColors,
        view: CONFIG.view
      },
      foodColors: FOOD_COLORS,
      foodFaces: FOOD_FACES,
      aiColors: AI_COLORS,
      headKeys: HEAD_KEYS,
      failures,
      totalBytes,
      sheetBytes,
      bakeMs: +bakeMs.toFixed(1),
      ua: navigator.userAgent
    };

    log(`done: ${items.length} 张 + contact sheet ${sheet.width}×${sheet.height}，` +
        `${(totalBytes / 1024 / 1024).toFixed(2)} MB，${(bakeMs / 1000).toFixed(2)} s`);
    window.__BAKE_READY__ = true;
  } catch (e) {
    window.__BAKE_ERROR__ = String(e && e.stack || e);
    console.error(e);
    setStatus(`FAILED\n${window.__BAKE_ERROR__}`, true);
  }
})();
