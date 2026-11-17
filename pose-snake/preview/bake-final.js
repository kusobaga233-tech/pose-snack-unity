/**
 * 最终批次烘焙 · 分层素材（新增文件，不参与游戏构建）
 * ============================================================
 * 和 trial 版（bake.js）的区别：那边烘"整张成品"，这边烘**图层**。
 *
 * 难点：js/heads.js 的 9 款造型是**单体函数**——头底、眼睛、嘴在同一段代码里
 * 连续画出来，没有"只画头底"的入口；js/render.js 的 drawFood / drawPowerup 同理。
 *
 * 解法：不改原文件，给它一个 **LayerCtx 代理**。
 *   原函数照常调用 canvas API，但每个 fill / stroke / fillRect 都会先被记录
 *   （序号、类型、路径包围盒、填充色、线宽、混合模式），再由一张按造型配置的
 *   "分道表"决定这次绘制投递到 base / eyes / mouth / trash 哪一层。
 *   状态类调用（fillStyle / save / clip / transform…）同步应用到所有层，
 *   保证各层坐标系、裁剪、状态栈完全一致。
 *   → 像素仍然 100% 由原版代码产生，只是被"分流"到不同画布。
 *
 * 正确性验证：把 base+eyes+mouth 按序合成，和"一次性整头渲染"逐像素比，
 *   差值应该为 0（容差 1）——本页会把 diff 打进 manifest。
 *
 * 驱动：art-bake/bake-final.mjs（复用 pose-snake/tools/cdp.mjs）
 */

import { CONFIG } from '../js/config.js';
import { drawFood, drawPowerup, Background } from '../js/render.js';
import { HEAD_KEYS, HEAD_NAMES, HEAD_BASE_R, drawNpcHead } from '../js/heads.js';
import { FX } from '../js/fx.js';
import { lighten } from '../js/utils.js';

// ============================================================
// 0. 常量
// ============================================================

/** 最终批次倍率：4× 相对逻辑尺寸（依据见 bake-log §3.1：4K 满加粗蛇头 251px，4× 头 204px → 1.23×） */
const DPR = 4;

/** 头底中性色：白底，运行时乘蛇色 */
const NEUTRAL = '#FFFFFF';

/** 蛇头基准（与 trial 一致：游戏内新出生蛇头 hr≈24.6，取 24） */
const HEAD_HR = 24;
const HEAD_T = 0.6;

/** 各层逻辑框尺寸（与 base 同一世界尺度） */
const BOX = {
  base: 128,   // 512 @4×（要装 neon 辉光 / glitch 游离像素）
  eyes: 64,    // 256
  mouth: 80,   // 320（glitch 锯齿嘴是 miter 连接，尖角会甩到 ~38 逻辑像素，256 框会切）
  neck: 64,    // 256
  orb: 128,    // 512（要装 2.4r 光晕）
  face: 64,    // 256
  crown: 80,   // 320（皇冠内容在 -0.95r..-1.51r，64 框装不下；居中后再摆回去）
  powerup: 144,// 576（要装 2.6r 光晕 + 1.35r 虚线环）
  particle: 32,// 128
  bg: 90       // 360
};

/** 输出目录（页面不知道路径，名字由驱动落盘） */
const OUT = 'Assets/Resources/Baked';

const SEED = (() => {
  const q = Number(new URLSearchParams(location.search).get('seed'));
  return Number.isFinite(q) && q > 0 ? q >>> 0 : 20261113;
})();

const TRACE = new URLSearchParams(location.search).get('trace') === '1';
const DBG = new URLSearchParams(location.search).get('dbg') === '1';
const dbgStore = {};

// 固定随机流（虽然实测不参与这批素材，保留口径）
function mulberry32(a) {
  return function () {
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
Math.random = mulberry32(SEED);

const statusEl = document.getElementById('status');
const lines = [];
function log(msg) {
  lines.push(msg);
  statusEl.textContent = lines.join('\n');
  console.log(`[bake-final] ${msg}`);
}

// ============================================================
// 1. LayerCtx：给原版绘制函数用的"分道代理"
// ============================================================

const STYLE_PROPS = [
  'fillStyle', 'strokeStyle', 'lineWidth', 'lineCap', 'lineJoin', 'miterLimit',
  'globalAlpha', 'globalCompositeOperation', 'shadowColor', 'shadowBlur',
  'shadowOffsetX', 'shadowOffsetY', 'font', 'textAlign', 'textBaseline',
  'lineDashOffset', 'imageSmoothingEnabled', 'imageSmoothingQuality', 'filter'
];

function makeCanvas(boxLogical) {
  const c = document.createElement('canvas');
  c.width = Math.round(boxLogical * DPR);
  c.height = Math.round(boxLogical * DPR);
  const g = c.getContext('2d');
  // 统一把"头心 / 食物心"放在画布中心，各层共享同一世界尺度
  g.setTransform(DPR, 0, 0, DPR, c.width / 2, c.height / 2);
  g.imageSmoothingEnabled = true;
  return { canvas: c, ctx: g, box: boxLogical };
}

function buildGrad(ctx, d) {
  let g;
  if (d.type === 'radial') g = ctx.createRadialGradient(d.args[0], d.args[1], d.args[2], d.args[3], d.args[4], d.args[5]);
  else g = ctx.createLinearGradient(d.args[0], d.args[1], d.args[2], d.args[3]);
  for (const [o, c] of d.stops) g.addColorStop(o, c);
  return g;
}

const fmtStyle = (v) => {
  if (typeof v === 'string') return v;
  if (v && v.__grad) return `grad(${v.type}:${v.desc})`;
  return String(v);
};

class LayerCtx {
  /**
   * @param {Record<string, CanvasRenderingContext2D>} targets key -> 真实 ctx
   * @param {(rec:object)=>string} pick 分道函数
   * @param {{hr?:number}} opt hr 只影响 trace 的可读性（把坐标换成 hr 单位）
   */
  constructor(targets, pick, opt = {}) {
    this.targets = targets;
    this.keys = Object.keys(targets);
    this.pick = pick || (() => this.keys[0]);
    this.hr = opt.hr || HEAD_BASE_R;
    this.store = Object.create(null);
    this.m = [1, 0, 0, 1, 0, 0];
    this.stack = [];
    this.bbox = null;
    this.i = 0;
    this.trace = [];

    for (const p of STYLE_PROPS) {
      Object.defineProperty(this, p, {
        configurable: true,
        enumerable: true,
        get: () => this.store[p],
        set: (v) => {
          this.store[p] = v;
          for (const k of this.keys) {
            const ctx = this.targets[k];
            ctx[p] = (v && v.__grad) ? buildGrad(ctx, v) : v;
          }
        }
      });
    }
  }

  // ---------- 状态 ----------
  save() {
    this.stack.push({ m: this.m.slice(), store: Object.assign(Object.create(null), this.store) });
    for (const k of this.keys) this.targets[k].save();
  }
  restore() {
    const s = this.stack.pop();
    if (s) { this.m = s.m; this.store = s.store; }
    for (const k of this.keys) this.targets[k].restore();
  }

  // ---------- 变换 ----------
  _scale() { return Math.sqrt(Math.abs(this.m[0] * this.m[3] - this.m[1] * this.m[2])); }
  translate(x, y) {
    const m = this.m;
    m[4] += m[0] * x + m[2] * y;
    m[5] += m[1] * x + m[3] * y;
    for (const k of this.keys) this.targets[k].translate(x, y);
  }
  rotate(a) {
    const m = this.m, c = Math.cos(a), s = Math.sin(a);
    const a0 = m[0], b0 = m[1], c0 = m[2], d0 = m[3];
    m[0] = a0 * c + c0 * s; m[1] = b0 * c + d0 * s;
    m[2] = -a0 * s + c0 * c; m[3] = -b0 * s + d0 * c;
    for (const k of this.keys) this.targets[k].rotate(a);
  }
  scale(x, y) {
    const m = this.m;
    m[0] *= x; m[1] *= x; m[2] *= y; m[3] *= y;
    for (const k of this.keys) this.targets[k].scale(x, y);
  }

  // ---------- 路径（同步到所有 ctx，同时记包围盒） ----------
  _pt(x, y) {
    const m = this.m;
    const px = m[0] * x + m[2] * y + m[4];
    const py = m[1] * x + m[3] * y + m[5];
    if (!this.bbox) this.bbox = { x0: px, y0: py, x1: px, y1: py };
    else {
      if (px < this.bbox.x0) this.bbox.x0 = px;
      if (px > this.bbox.x1) this.bbox.x1 = px;
      if (py < this.bbox.y0) this.bbox.y0 = py;
      if (py > this.bbox.y1) this.bbox.y1 = py;
    }
  }
  _quad(...pts) { for (let i = 0; i < pts.length; i += 2) this._pt(pts[i], pts[i + 1]); }
  beginPath() {
    this.bbox = null;
    for (const k of this.keys) this.targets[k].beginPath();
  }
  closePath() { for (const k of this.keys) this.targets[k].closePath(); }
  moveTo(x, y) { this._pt(x, y); for (const k of this.keys) this.targets[k].moveTo(x, y); }
  lineTo(x, y) { this._pt(x, y); for (const k of this.keys) this.targets[k].lineTo(x, y); }
  quadraticCurveTo(cx, cy, x, y) {
    this._quad(cx, cy, x, y);
    for (const k of this.keys) this.targets[k].quadraticCurveTo(cx, cy, x, y);
  }
  bezierCurveTo(c1x, c1y, c2x, c2y, x, y) {
    this._quad(c1x, c1y, c2x, c2y, x, y);
    for (const k of this.keys) this.targets[k].bezierCurveTo(c1x, c1y, c2x, c2y, x, y);
  }
  arc(cx, cy, r, s, e, ccw) {
    this._quad(cx - r, cy - r, cx + r, cy - r, cx + r, cy + r, cx - r, cy + r);
    for (const k of this.keys) this.targets[k].arc(cx, cy, r, s, e, ccw);
  }
  arcTo(x1, y1, x2, y2, r) {
    this._quad(x1, y1, x2, y2);
    for (const k of this.keys) this.targets[k].arcTo(x1, y1, x2, y2, r);
  }
  ellipse(cx, cy, rx, ry, rot, s, e, ccw) {
    this._quad(cx - rx, cy - ry, cx + rx, cy - ry, cx + rx, cy + ry, cx - rx, cy + ry);
    for (const k of this.keys) this.targets[k].ellipse(cx, cy, rx, ry, rot, s, e, ccw);
  }
  rect(x, y, w, h) {
    this._quad(x, y, x + w, y, x + w, y + h, x, y + h);
    for (const k of this.keys) this.targets[k].rect(x, y, w, h);
  }

  // ---------- 记录 + 分道 ----------
  _rec(kind, extra) {
    const b = this.bbox;
    const hr = this.hr;
    const rec = {
      i: this.i++,
      kind,
      fill: fmtStyle(this.store.fillStyle),
      stroke: fmtStyle(this.store.strokeStyle),
      lw: +((this.store.lineWidth || 1) * this._scale()).toFixed(2),
      alpha: this.store.globalAlpha ?? 1,
      gco: this.store.globalCompositeOperation || 'source-over',
      bbox: b ? {
        x0: +(b.x0 / hr).toFixed(2), y0: +(b.y0 / hr).toFixed(2),
        x1: +(b.x1 / hr).toFixed(2), y1: +(b.y1 / hr).toFixed(2),
        cx: +(((b.x0 + b.x1) / 2) / hr).toFixed(2),
        cy: +(((b.y0 + b.y1) / 2) / hr).toFixed(2),
        w: +((b.x1 - b.x0) / hr).toFixed(2),
        h: +((b.y1 - b.y0) / hr).toFixed(2)
      } : null,
      ...extra
    };
    this.trace.push(rec);
    return rec;
  }
  _goto(rec) {
    const k = this.pick(rec);
    return this.targets[k] || this.targets.trash || null;
  }
  fill() {
    const r = this._rec('fill');
    const t = this._goto(r);
    if (t) t.fill();
  }
  stroke() {
    const r = this._rec('stroke');
    const t = this._goto(r);
    if (t) t.stroke();
  }
  fillRect(x, y, w, h) {
    this.bbox = null;
    this._quad(x, y, x + w, y, x + w, y + h, x, y + h);
    const r = this._rec('fillRect', { rect: true });
    const t = this._goto(r);
    if (t) t.fillRect(x, y, w, h);
  }
  strokeRect(x, y, w, h) {
    this.bbox = null;
    this._quad(x, y, x + w, y, x + w, y + h, x, y + h);
    const r = this._rec('strokeRect', { rect: true });
    const t = this._goto(r);
    if (t) t.strokeRect(x, y, w, h);
  }
  fillText(txt, x, y) {
    this.bbox = null;
    this._pt(x, y);
    const r = this._rec('fillText', { text: String(txt) });
    const t = this._goto(r);
    if (t) t.fillText(txt, x, y);
  }
  strokeText(txt, x, y) {
    this.bbox = null;
    this._pt(x, y);
    const r = this._rec('strokeText', { text: String(txt) });
    const t = this._goto(r);
    if (t) t.strokeText(txt, x, y);
  }
  clip() { for (const k of this.keys) this.targets[k].clip(); }
  setLineDash(a) { for (const k of this.keys) this.targets[k].setLineDash(a); }
  getLineDash() { const k = this.keys[0]; return this.targets[k].getLineDash(); }

  // ---------- 渐变（返回描述符，赋给 fillStyle 时为每个 ctx 各建一份） ----------
  createRadialGradient(x0, y0, r0, x1, y1, r1) {
    const d = { __grad: true, type: 'radial', args: [x0, y0, r0, x1, y1, r1], stops: [] };
    d.desc = d.args.map((v) => +v.toFixed(2)).join(',');
    d.addColorStop = (o, c) => d.stops.push([o, c]);
    return d;
  }
  createLinearGradient(x0, y0, x1, y1) {
    const d = { __grad: true, type: 'linear', args: [x0, y0, x1, y1], stops: [] };
    d.desc = d.args.map((v) => +v.toFixed(2)).join(',');
    d.addColorStop = (o, c) => d.stops.push([o, c]);
    return d;
  }
  createPattern() { return null; }
}

/** 建一组层，返回 { keys, targets, layers } */
function makeLayers(spec) {
  const layers = {};
  const targets = {};
  for (const [key, box] of Object.entries(spec)) {
    const l = makeCanvas(box);
    layers[key] = l;
    targets[key] = l.ctx;
  }
  // 丢垃圾层（道具中文标签等），尺寸给最小
  if (!targets.trash) {
    const t = makeCanvas(spec.base || 64);
    targets.trash = t.ctx;
    layers.trash = t;
  }
  return { layers, targets, keys: Object.keys(spec) };
}

// ============================================================
// 2. 分道表（每款造型：哪一笔算哪一层）
// ------------------------------------------------------------
// 依据：先跑 trace 把每款的绘制序列打印出来（?trace=1），再按
// "头底=轮廓+明暗 / 眼睛=眼白+瞳孔+高光 / 嘴=口腔+牙+胡须+腮红" 归类。
// 数字是 LayerCtx 记录到的绘制序号。
// ============================================================

/** 通用：头底固定占前 N 笔（hdHeadShape = 填充 + 描边 + 高光渐变填充） */
const HEAD_PICK = {
  // 0=头底填充 1=头底描边 2=高光径向渐变；3=波浪嘴；4..11=两只眼(眼白/描边/瞳孔/高光)
  googly: (r) => (r.i <= 2 ? 'base' : r.i === 3 ? 'mouth' : 'eyes'),

  // 0..2 头底；3,4 腮红（面部特征→嘴部层，不随眼动）；5,6 眯眼笑弧；7..12 口腔+两片门牙
  bucktooth: (r) => (r.i <= 2 ? 'base' : (r.i === 5 || r.i === 6) ? 'eyes' : 'mouth'),

  // 0..2 头底；3..12 两只眼 + 高挑眉；13,14 八字胡；15..17 香肠嘴
  moustache: (r) => (r.i <= 2 ? 'base' : r.i <= 12 ? 'eyes' : 'mouth'),

  // 0..2 头底；3..12 两只眼(眼白/描边/缩瞳/高光) + 高挑眉；13,14 O 型嘴
  shocked: (r) => (r.i <= 2 ? 'base' : r.i <= 12 ? 'eyes' : 'mouth'),

  // 每条约 19 笔 × 5 条带：椭圆描边/填充=头底；方块眼=眼睛；锯齿嘴=嘴。
  // 注意：青/品红两遍的"方块眼"是色散重影，必须留在头底——原版里它们被第三遍的
  // 实心椭圆盖住；一起丢进眼睛层的话，眼白周围会多出一圈彩色描边。
  glitch: (r) => {
    if (r.kind === 'fillRect') {
      if (r.bbox && r.bbox.w < 0.15) return 'base';                            // 游离像素
      if (/0,255,225|255,0,200/.test(String(r.stroke || ''))) return 'base';   // 色散重影
      return 'eyes';
    }
    if (r.kind === 'stroke' && r.bbox && r.bbox.w < 1.5) return 'mouth';
    return 'base';
  },

  // 0,1 八边形头；2,3 亮面/暗面三角；4..9 两只菱形眼；10 Z 字嘴
  lowpoly: (r) => (r.i <= 3 ? 'base' : r.i <= 9 ? 'eyes' : 'mouth'),

  // 全是 fillRect：头部格子 0.17×0.17 → 头底；眼白 0.33×0.33 → 眼睛；
  // 瞳孔 0.17×0.17#0B1013 → 眼睛；嘴 0.33×0.17#0B1013 → 嘴
  pixel: (r) => {
    const b = r.bbox;
    if (!b) return 'base';
    if (b.w > 0.28 && b.h > 0.28) return 'eyes';
    if (b.w > 0.28 && b.h < 0.25) return 'mouth';
    if (r.fill === '#0B1013') return 'eyes';
    return 'base';
  },

  // 0 暗底；1..3 三层加色辉光；4,5 发光眼；6 "<" 发光嘴
  neon: (r) => (r.i <= 3 ? 'base' : r.i <= 5 ? 'eyes' : 'mouth'),

  // 0,1 圆角方头；2 顶部亮面；3..10 两只小圆眼；11 一字嘴
  block: (r) => (r.i <= 2 ? 'base' : r.i <= 10 ? 'eyes' : 'mouth')
};

/**
 * glitch 专用分道：需要跨调用状态。
 * 每条带固定三遍：青(只描边) → 品红(只描边) → 实心填充。
 *   · 青/品红的方块眼是色散重影，要留在头底（原版里被第三遍的实心椭圆盖住）
 *   · 青/品红的锯齿嘴同理，也留在头底
 *   · 只有第三遍的方块眼/锯齿嘴进眼睛层和嘴层
 * 每条带都以"青色椭圆描边"开头 → 用它复位状态。
 */
function makeHeadPick(key) {
  if (key !== 'glitch') return HEAD_PICK[key] || (() => 'base');
  let filled = false;
  return (r) => {
    if (r.kind === 'stroke' && r.bbox && r.bbox.w > 2) {
      if (/0,255,225/.test(String(r.stroke || ''))) filled = false;  // 新一条带
      return 'base';
    }
    if (r.kind === 'fill' && r.bbox && r.bbox.w > 2) { filled = true; return 'base'; }   // 第三遍实心椭圆
    if (r.kind === 'fillRect') {
      if (r.bbox && r.bbox.w < 0.15) return 'base';                  // 游离像素
      if (/0,255,225|255,0,200/.test(String(r.stroke || ''))) return 'base';  // 色散重影
      return 'eyes';
    }
    if (r.kind === 'stroke' && r.bbox && r.bbox.w < 1.5) return filled ? 'mouth' : 'base';
    return 'base';
  };
}
/** 食物：0 发光 fillRect / 1 本体 / 2 描边 / 3 顶部高光 → 球体；其余 → 贴花 */
const FOOD_ORB_PICK = (r) => (r.i <= 3 ? 'orb' : 'trash');
const FOOD_FACE_PICK = (r) => (r.i <= 3 ? 'trash' : 'face');
/** 皇冠：唯一的负 y 大块（填充 + 描边） */
const FOOD_CROWN_PICK = (r) => (r.bbox && r.bbox.cy < -0.9 ? 'crown' : 'trash');

/** 道具：0 外发光 / 1 虚线环 / 2 深色底盘 / 3 白描边 → 底盘；4,5 符号；文字 → 丢弃 */
const PU_PLATE_PICK = (r) => (r.i <= 3 ? 'plate' : 'trash');
const PU_SYMBOL_PICK = (r) => ((r.i === 4 || r.i === 5) ? 'symbol' : 'trash');

// ============================================================
// 3. 烘焙
// ============================================================

const items = [];

function analyze(canvas) {
  const w = canvas.width, h = canvas.height;
  const data = canvas.getContext('2d').getImageData(0, 0, w, h).data;
  let aZero = 0, aFull = 0, sumA = 0, borderMax = 0, borderHits = 0;
  let minX = w, minY = h, maxX = -1, maxY = -1;
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const i = (y * w + x) * 4;
      const a = data[i + 3];
      sumA += a;
      if (a === 0) { aZero++; continue; }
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
  }
  const n = w * h;
  return {
    w, h,
    transparentPct: +(aZero / n * 100).toFixed(2),
    meanAlpha: +(sumA / n).toFixed(1),
    bbox: maxX < 0 ? null : { x: minX, y: minY, w: maxX - minX + 1, h: maxY - minY + 1 },
    borderMaxAlpha: borderMax,
    borderHits,
    clipped: borderMax > 2
  };
}

function collect(name, canvas, extra = {}) {
  const dataURL = canvas.toDataURL('image/png');
  const bytes = Math.floor((dataURL.length - 'data:image/png;base64,'.length) * 3 / 4);
  const item = {
    name,
    file: `${OUT}/${name}.png`,
    w: canvas.width,
    h: canvas.height,
    bytes,
    canvas,
    dataURL,
    diag: analyze(canvas),
    ...extra
  };
  items.push(item);
  return item;
}

/**
 * 把层按序合成到一张大画布（用于和整头渲染对比）
 * @param {HTMLCanvasElement} baseCanvas
 * @param {Array<{c:HTMLCanvasElement, additive?:boolean}>} list
 */
function composite(baseCanvas, list) {
  const out = document.createElement('canvas');
  out.width = baseCanvas.width;
  out.height = baseCanvas.height;
  const g = out.getContext('2d');
  g.drawImage(baseCanvas, 0, 0);
  for (const e of list) {
    if (!e || !e.c) continue;
    g.globalCompositeOperation = e.additive ? 'lighter' : 'source-over';
    g.drawImage(e.c, (out.width - e.c.width) / 2, (out.height - e.c.height) / 2);
  }
  g.globalCompositeOperation = 'source-over';
  return out;
}

function diffCanvas(a, b) {
  const w = a.width, h = a.height;
  const da = a.getContext('2d').getImageData(0, 0, w, h).data;
  const db = b.getContext('2d').getImageData(0, 0, w, h).data;
  let max = 0, n = 0, sum = 0;
  for (let i = 0; i < da.length; i += 4) {
    let d = 0;
    for (let k = 0; k < 4; k++) d = Math.max(d, Math.abs(da[i + k] - db[i + k]));
    if (d > 2) n++;
    if (d > max) max = d;
    sum += d;
  }
  return { maxDiff: max, pixelsOver2: n, meanDiff: +(sum / (w * h)).toFixed(3) };
}

/** 渲染一整张（不分层），用于正确性对照 */
function renderWhole(drawFn, boxLogical, hr) {
  const l = makeCanvas(boxLogical);
  const single = { whole: l.ctx };
  const ctx = new LayerCtx(single, () => 'whole', { hr });
  drawFn(ctx);
  return l.canvas;
}

/** 渲染分层 */
function renderLayers(drawFn, spec, pick, opt = {}) {
  const { layers, targets } = makeLayers(spec);
  const ctx = new LayerCtx(targets, pick, opt);
  drawFn(ctx);
  return { layers, trace: ctx.trace };
}

// ---------- 3.1 头部四层 ----------

function bakeHead(key) {
  const style = HEAD_KEYS.includes(key) ? key : null;
  if (!style) throw new Error(`未知造型 ${key}`);
  const pick = makeHeadPick(key);

  const draw = (ctx) => {
    drawNpcHead(ctx, { x: 0, y: 0 }, key, 0, HEAD_HR, HEAD_T, NEUTRAL, true);
  };

  // 分层渲染
  const { layers, trace } = renderLayers(draw, {
    base: BOX.base, eyes: BOX.eyes, mouth: BOX.mouth
  }, pick, { hr: HEAD_HR });

  // 整头参考 + 两种层序的对照
  const whole = renderWhole(draw, BOX.base, HEAD_HR);
  const orderA = composite(layers.base.canvas, [   // 嘴 → 眼（眼睛压在嘴上）
    { c: layers.mouth.canvas }, { c: layers.eyes.canvas }
  ]);
  const orderB = composite(layers.base.canvas, [   // 眼 → 嘴（嘴压在眼上）
    { c: layers.eyes.canvas }, { c: layers.mouth.canvas }
  ]);
  const diff = diffCanvas(whole, orderA);
  const diffB = diffCanvas(whole, orderB);
  // 加法层（neon 的发光眼和发光嘴都在 gco='lighter' 里画的）用 lighter 合成时能不能回到 0 差
  const orderAdd = composite(layers.base.canvas, [
    { c: layers.mouth.canvas, additive: true }, { c: layers.eyes.canvas, additive: true }
  ]);
  const diffAdd = diffCanvas(whole, orderAdd);
  if (DBG) dbgStore[key] = { whole, base: layers.base.canvas, eyes: layers.eyes.canvas, mouth: layers.mouth.canvas, A: orderA };

  const nameBase = `head_base_${key}`;
  const extra = { group: 'head', style: key, layerDiff: diff, layerDiffB: diffB, layerDiffAdditive: diffAdd };
  collect(nameBase, layers.base.canvas, { ...extra, layer: 'base', trace });
  collect(`eyes_${key}`, layers.eyes.canvas, { ...extra, layer: 'eyes' });
  collect(`mouth_${key}`, layers.mouth.canvas, { ...extra, layer: 'mouth' });

  // 颈部：新画的衔接件（原版没有单独这一层）
  const neck = makeCanvas(BOX.neck);
  drawNeck(neck.ctx);
  collect(`neck_${key}`, neck.canvas, { group: 'head', style: key, layer: 'neck' });

  return { trace, diff, diffB, diffAdd };
}

/**
 * 颈部：头与蛇身之间的一小段颈圈，白底（运行时乘蛇色）。
 * 这不是从 heads.js 抠出来的——原版把头直接画在身体上、没有中间层。
 * 形状：从头心向后(-x)延伸的梯形，alpha 由 1 渐隐到 0，末端完全透明（不留硬边），
 * 长度收在 1.25hr 以内，正好放进 64 逻辑框。
 */
function drawNeck(g) {
  const hr = HEAD_HR;
  const x0 = hr * 0.30;          // 前端（藏在头底下）
  const x1 = -hr * 1.25;         // 后端（融进身体）
  const y0 = hr * 0.86;
  const y1 = hr * 0.68;
  const grd = g.createLinearGradient(x1, 0, x0, 0);
  grd.addColorStop(0, 'rgba(255,255,255,0)');
  grd.addColorStop(0.45, 'rgba(255,255,255,0.5)');
  grd.addColorStop(1, 'rgba(255,255,255,1)');
  g.fillStyle = grd;
  g.beginPath();
  g.moveTo(x0, -y0);
  g.lineTo(x1, -y1);
  g.lineTo(x1, y1);
  g.lineTo(x0, y0);
  g.quadraticCurveTo(x0 + hr * 0.14, 0, x0, -y0);
  g.closePath();
  g.fill();
}

// ---------- 3.2 食物三层 ----------

function bakeFood() {
  const r = CONFIG.food.radius;
  const faceKeys = ['happy', 'wink', 'wide', 'tongue', 'sleepy'];

  // 球体（中性白）：发光 + 本体 + 描边 + 顶部高光
  const drawOrb = (ctx) => drawFood(ctx, {
    x: 0, y: 0, r, color: NEUTRAL, face: 'happy', seed: 0, big: false
  }, 0, true);
  const orb = renderLayers(drawOrb, { orb: BOX.orb }, FOOD_ORB_PICK, { hr: r });
  collect('food_orb', orb.layers.orb.canvas, { group: 'food', layer: 'orb', trace: orb.trace });

  // 表情贴花 ×5（只有五官）
  for (const face of faceKeys) {
    const drawFace = (ctx) => drawFood(ctx, {
      x: 0, y: 0, r, color: NEUTRAL, face, seed: 0, big: false
    }, 0, true);
    const res = renderLayers(drawFace, { face: BOX.face }, FOOD_FACE_PICK, { hr: r });
    collect(`food_face_${face}`, res.layers.face.canvas, { group: 'food', layer: 'face', face });
  }

  // 皇冠（金果）：先按原位置画进 80 逻辑框，再把旋转轴搬到画布中心
  const drawCrown = (ctx) => drawFood(ctx, {
    x: 0, y: 0, r, color: NEUTRAL, face: 'wide', seed: 0, big: true
  }, 0, true);
  const crown = renderLayers(drawCrown, { crown: BOX.crown }, FOOD_CROWN_PICK, { hr: r });
  collect('food_crown', recenter(crown.layers.crown.canvas, 0, -0.95 * r * DPR), {
    group: 'food', layer: 'crown',
    note: `内容已让旋转轴(-0.95r=${(-0.95 * r).toFixed(1)})居中；运行时摆在食物中心上方 0.95r，绕自身中心转`
  });
}

/** 把画布内容平移 (dx,dy) 设备像素后重新居中（用于皇冠） */
function recenter(canvas, dx, dy) {
  const out = document.createElement('canvas');
  out.width = canvas.width;
  out.height = canvas.height;
  const g = out.getContext('2d');
  g.drawImage(canvas, -dx, -dy);
  return out;
}

// ---------- 3.3 道具三层 ----------

function bakePowerups() {
  const P = CONFIG.powerups;
  const r = P.radius;

  // 底盘：外发光 + 虚线环 + 深色盘 + 白描边（中性白，运行时按道具色 tint）
  const drawPlate = (ctx) => drawPowerup(ctx, {
    x: 0, y: 0, r, color: NEUTRAL, seed: 0, type: 'boost', label: '加速'
  }, 0);
  const plate = renderLayers(drawPlate, { plate: BOX.powerup }, PU_PLATE_PICK, { hr: r });
  collect('powerup_plate', plate.layers.plate.canvas, { group: 'powerup', layer: 'plate', trace: plate.trace });

  // 两个符号（原色，不含中文标签——文字交给引擎）
  for (const type of ['boost', 'magnet']) {
    const cfg = P[type];
    const drawSym = (ctx) => drawPowerup(ctx, {
      x: 0, y: 0, r, color: cfg.color, seed: 0, type, label: cfg.label
    }, 0);
    const res = renderLayers(drawSym, { symbol: BOX.powerup }, PU_SYMBOL_PICK, { hr: r });
    collect(`powerup_${type}`, res.layers.symbol.canvas, { group: 'powerup', layer: 'symbol', type });
  }
}

// ---------- 3.4 粒子 ----------

function bakeParticles() {
  const fx = new FX();
  const need = ['circle', 'square', 'star', 'spark'];
  for (let guard = 0; guard < 12; guard++) {
    fx.explode(0, 0, { color: '#FFFFFF', big: false, radius: 27, own: false });
    if (need.every((s) => fx.particles.some((p) => p.shape === s))) break;
  }
  const radii = { circle: 12, square: 12, star: 12, spark: 4 };
  for (const shape of need) {
    const p = fx.particles.find((q) => q.shape === shape);
    if (!p) continue;
    const l = makeCanvas(BOX.particle);
    const g = l.ctx;
    const s = BOX.particle * DPR;
    g.save();
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.translate(s / 2, s / 2);
    // 原版 Particle.draw 按 1× 逻辑像素写死，这里放大到 4×
    g.scale(DPR, DPR);
    p.x = 0; p.y = 0; p.r = radii[shape];
    p.life = 1; p.maxLife = 1;
    p.rot = 0; p.spin = 0;
    p.vx = 1; p.vy = 0;
    p.color = '#FFFFFF';
    p.additive = false;
    p.draw(g);
    g.restore();
    collect(`px_${shape}`, l.canvas, { group: 'particle', shape });
  }
}

// ---------- 3.5 背景图块 ----------

function bakeBackground() {
  const bg = new Background();
  const tile = bg.buildPattern();
  const l = makeCanvas(BOX.bg);
  const g = l.ctx;
  g.save();
  g.setTransform(1, 0, 0, 1, 0, 0);
  g.imageSmoothingEnabled = true;
  g.imageSmoothingQuality = 'high';
  g.drawImage(tile, 0, 0, tile.width, tile.height, 0, 0, l.canvas.width, l.canvas.height);
  g.restore();
  collect('bg_grid_tile', l.canvas, {
    group: 'bg', sourceTile: tile.width, resampled: true
  });
}

// ---------- 3.6 彩色头底（72 组合 → 去重成 48 张） ----------

/** game.js:27 的 AI_COLORS（8 种），索引即 c0..c7 */
const AI_COLORS = [
  '#5C8AFF', '#7F5CFF', '#A55CFF', '#D05CFF',
  '#FF5CD0', '#FF5C8A', '#FF6B5C', '#FF9E5C'
];

/** 画布内容哈希（FNV-1a over RGBA），用来给 72 个组合去重 */
function hashCanvas(cv) {
  const d = cv.getContext('2d').getImageData(0, 0, cv.width, cv.height).data;
  const u = new Uint32Array(d.buffer, d.byteOffset, d.length >> 2);
  let h = 2166136261 >>> 0;
  for (let i = 0; i < u.length; i++) {
    h ^= u[i];
    h = Math.imul(h, 16777619) >>> 0;
  }
  return h.toString(16).padStart(8, '0');
}

/**
 * 彩色头底：9 款 × 8 色 = 72 个组合。
 * 实测 googly / bucktooth / moustache / shocked 四款的头底**完全相同**
 * （差异只在眼睛和嘴上，而那两层是独立素材），所以每色只需 6 张唯一图 → 48 张。
 * 唯一图按"该内容第一次出现时的造型名"命名（圆头底落在 googly 名下），
 * 其余造型通过 styleToBase 映射指过去。
 */
async function bakeColoredBases() {
  const styleToBase = {};
  const colors = [];
  const groupStats = [];
  const files = [];

  for (let ci = 0; ci < AI_COLORS.length; ci++) {
    const ai = AI_COLORS[ci];
    // 游戏里 drawNpcHead 收到的是 lighten(snake.color, 0.26)（render.js:737）
    const color = lighten(ai, 0.26);
    colors.push({ index: ci, aiColor: ai, bakedColor: color });

    const groups = new Map();   // hash -> { name, canvas, styles }
    for (const key of HEAD_KEYS) {
      // 必须走分道表：只留头底，眼睛/嘴丢到旁路画布（否则 9 款会因为五官不同而全都唯一）
      const { layers } = renderLayers(
        (ctx) => drawNpcHead(ctx, { x: 0, y: 0 }, key, 0, HEAD_HR, HEAD_T, color, true),
        { base: BOX.base, eyes: BOX.eyes, mouth: BOX.mouth }, makeHeadPick(key), { hr: HEAD_HR }
      );
      const h = hashCanvas(layers.base.canvas);
      let g = groups.get(h);
      if (!g) {
        g = { name: `head_base_${key}_c${ci}`, canvas: layers.base.canvas, styles: [], hash: h };
        groups.set(h, g);
      }
      g.styles.push(key);
      styleToBase[key] = g.name.replace(/_c\d+$/, '');
    }

    for (const g of groups.values()) {
      collect(g.name, g.canvas, {
        group: 'head_color',
        colorIndex: ci,
        aiColor: ai,
        bakedColor: color,
        styles: g.styles,
        contentHash: g.hash
      });
      files.push(g.name);
    }
    groupStats.push({ colorIndex: ci, ai, bakedColor: color, groups: groups.size, mapping: Object.fromEntries(
      [...groups.values()].map((g) => [g.name, g.styles])
    ) });
  }
  return { styleToBase, colors, groupStats, files };
}

/**
 * neon 的发光眼和发光嘴是**从头色派生**的（hdWithA(color, …) + shadowColor=color），
 * 其它 8 款的眼睛/嘴是固定色。所以彩色批次里 neon 需要自己的一套眼睛/嘴，
 * 否则辉光会永远是白色。这 16 张不在"48 张头底"里，单独标注。
 */
async function bakeNeonColorLayers() {
  const out = [];
  for (let ci = 0; ci < AI_COLORS.length; ci++) {
    const color = lighten(AI_COLORS[ci], 0.26);
    const { layers } = renderLayers(
      (ctx) => drawNpcHead(ctx, { x: 0, y: 0 }, 'neon', 0, HEAD_HR, HEAD_T, color, true),
      { base: BOX.base, eyes: BOX.eyes, mouth: BOX.mouth }, makeHeadPick('neon'), { hr: HEAD_HR }
    );
    collect(`eyes_neon_c${ci}`, layers.eyes.canvas, {
      group: 'head_color', colorIndex: ci, aiColor: AI_COLORS[ci], bakedColor: color, styles: ['neon'], derived: 'eyes'
    });
    collect(`mouth_neon_c${ci}`, layers.mouth.canvas, {
      group: 'head_color', colorIndex: ci, aiColor: AI_COLORS[ci], bakedColor: color, styles: ['neon'], derived: 'mouth'
    });
    out.push(`eyes_neon_c${ci}`, `mouth_neon_c${ci}`);
  }
  return out;
}

// ============================================================
// 4. Contact sheet
// ============================================================

const SHEET = { W: 1720, PAD: 40, ink: '#EAF6FF', dim: '#7FA6C8', faint: '#5A7C9C', accent: '#56E8FF', bg: '#070B12', line: '#19293D' };
const FONT = (size, weight = 600) => `${weight} ${size}px "Microsoft YaHei","PingFang SC",system-ui,sans-serif`;

function txt(g, s, x, y, o = {}) {
  g.font = FONT(o.size || 13, o.weight || 600);
  g.fillStyle = o.color || SHEET.ink;
  g.textAlign = o.align || 'left';
  g.textBaseline = o.baseline || 'alphabetic';
  g.fillText(String(s), x, y);
}

function kb(b) { return b < 1024 ? `${b} B` : `${(b / 1024).toFixed(1)} KB`; }

function cell(g, x, y, item, size, opt = {}) {
  if (!item) return;
  if (opt.bg) { g.fillStyle = opt.bg; g.fillRect(x, y, size, size); }
  g.drawImage(item.canvas, x, y, size, size);
  g.strokeStyle = 'rgba(86,232,255,0.18)';
  g.lineWidth = 1;
  g.strokeRect(x + 0.5, y + 0.5, size - 1, size - 1);
  if (opt.label !== false) {
    txt(g, opt.label ?? item.name, x + size / 2, y + size + 17, { size: 12, weight: 700, align: 'center' });
    txt(g, opt.sub ?? `${item.w}×${item.h} · ${kb(item.bytes)}`, x + size / 2, y + size + 33,
      { size: 10, color: SHEET.faint, align: 'center' });
  }
}

function findBy(name) { return items.find((i) => i.name === name); }

/** 按内容包围盒裁切显示（512 框里的小内容才不会缩成一点点） */
function cellCrop(g, x, y, item, size, opt = {}) {
  const b = item.diag.bbox;
  if (!b) { cell(g, x, y, item, size, opt); return; }
  const pad = Math.max(2, Math.round(Math.max(b.w, b.h) * 0.12));
  const sx = Math.max(0, b.x - pad), sy = Math.max(0, b.y - pad);
  const sw = Math.min(item.w - sx, b.w + pad * 2), sh = Math.min(item.h - sy, b.h + pad * 2);
  const k = Math.min(size / sw, size / sh);
  const dw = sw * k, dh = sh * k;
  g.save();
  g.fillStyle = opt.bg || '#05080E';
  g.fillRect(x, y, size, size);
  g.imageSmoothingEnabled = true;
  g.drawImage(item.canvas, sx, sy, sw, sh, x + (size - dw) / 2, y + (size - dh) / 2, dw, dh);
  g.strokeStyle = 'rgba(86,232,255,0.18)';
  g.lineWidth = 1;
  g.strokeRect(x + 0.5, y + 0.5, size - 1, size - 1);
  g.restore();
  if (opt.label !== false) {
    txt(g, opt.label ?? item.name, x + size / 2, y + size + 17, { size: 12, weight: 700, align: 'center' });
    txt(g, opt.sub ?? `${item.w}×${item.h} · ${kb(item.bytes)}`, x + size / 2, y + size + 33,
      { size: 10, color: SHEET.faint, align: 'center' });
  }
}

/** 圆头底的唯一文件名（4 款共用 head_base_googly_cN） */
const BASE_CANON = { bucktooth: 'googly', moustache: 'googly', shocked: 'googly' };
const baseNameOf = (st) => BASE_CANON[st] || st;

/** 头底主色（不透明像素的平均 RGB）——颈片按它 tint，在 neon 这种"暗头"上也才衔接得上 */
function meanColor(cv) {
  const d = cv.getContext('2d').getImageData(0, 0, cv.width, cv.height).data;
  let r = 0, g = 0, b = 0, n = 0;
  for (let i = 0; i < d.length; i += 4) {
    if (d[i + 3] < 200) continue;
    r += d[i]; g += d[i + 1]; b += d[i + 2]; n++;
  }
  if (!n) return '#808080';
  return `rgb(${Math.round(r / n)},${Math.round(g / n)},${Math.round(b / n)})`;
}

/**
 * 用分层素材把一颗头"组装"出来（用于和原版整头对照）。
 * 默认走**彩色头底**路径：头底已经是成品色，只有颈部需要 tint；
 * 传入 colorIndex 为 null 时退回"白底 + tint"路径。
 */
function composeHead(styleKey, colorIndex, additive) {
  const box = BOX.base * DPR;
  const c = document.createElement('canvas');
  c.width = c.height = box;
  const g = c.getContext('2d');
  const base = findBy(`head_base_${baseNameOf(styleKey)}_c${colorIndex}`);
  const eyes = styleKey === 'neon' ? findBy(`eyes_neon_c${colorIndex}`) : findBy('eyes_' + styleKey);
  const mouth = styleKey === 'neon' ? findBy(`mouth_neon_c${colorIndex}`) : findBy('mouth_' + styleKey);
  const neckTint = base ? meanColor(base.canvas) : '#FFFFFF';
  const put = (canvasOrItem, add, tintColor) => {
    if (!canvasOrItem) return;
    const cv = canvasOrItem.canvas || canvasOrItem;
    const w = canvasOrItem.w || cv.width;
    const h = canvasOrItem.h || cv.height;
    g.globalCompositeOperation = add ? 'lighter' : 'source-over';
    g.drawImage(tintColor ? tinted(cv, tintColor) : cv, (box - w) / 2, (box - h) / 2);
  };
  put(findBy('neck_' + styleKey), false, neckTint);   // 颈片仍是白的，靠 tint 追头底主色
  put(base, false);
  put(mouth, additive);
  put(eyes, additive);
  g.globalCompositeOperation = 'source-over';
  return c;
}

/** 乘色 tint 模拟（和 Unity SpriteRenderer.color 的算法一致：RGB 相乘、alpha 保留） */
function tinted(sprite, color) {
  const c = document.createElement('canvas');
  c.width = sprite.width;
  c.height = sprite.height;
  const g = c.getContext('2d');
  g.drawImage(sprite, 0, 0);
  g.globalCompositeOperation = 'multiply';
  g.fillStyle = color;
  g.fillRect(0, 0, c.width, c.height);
  g.globalCompositeOperation = 'destination-in';
  g.drawImage(sprite, 0, 0);
  return c;
}

function buildSheet() {
  const W = SHEET.W, PAD = SHEET.PAD;
  const g = document.createElement('canvas').getContext('2d');
  g.canvas.width = W;
  g.canvas.height = 2600;
  g.fillStyle = SHEET.bg;
  g.fillRect(0, 0, W, 2600);

  let y = 58;
  txt(g, '《百变贪吃蛇》最终批次 · 分层素材 Contact Sheet', PAD, y, { size: 28, weight: 800 });
  y += 26;
  const total = items.reduce((s, i) => s + i.bytes, 0);
  txt(g, `${items.length} 张 · ${(total / 1024 / 1024).toFixed(2)} MB · 4× 相对逻辑尺寸 · seed=${SEED} · ` +
    `图层像素全部由 js/heads.js、js/render.js、js/fx.js 原函数产生（只做分流，不重画）`,
    PAD, y, { size: 12, color: SHEET.dim });
  y += 24;
  g.strokeStyle = SHEET.line;
  g.beginPath(); g.moveTo(PAD, y + 0.5); g.lineTo(W - PAD, y + 0.5); g.stroke();
  y += 38;

  const sectionHead = (title, note) => {
    g.fillStyle = SHEET.accent;
    g.fillRect(PAD, y - 13, 4, 17);
    txt(g, title, PAD + 12, y, { size: 18, weight: 800 });
    if (note) {
      g.font = FONT(18, 800);
      txt(g, note, PAD + 12 + g.measureText(title).width + 14, y - 1, { size: 12, color: SHEET.dim });
    }
    y += 24;
  };

  // A. 头部四层：9 列 × 4 行（按内容包围盒裁切显示，否则 512 框里的头只有 40%）
  sectionHead('A · 头部 4 层 × 9 款', '头底 512 / 眼睛 256 / 嘴 320 / 颈 256（同一世界尺度 4×）；每格按内容包围盒裁切显示');
  const styles = HEAD_KEYS;
  const colW = 176, cellSz = 120;
  const rowLabels = [
    ['base', 'head_base_', '头底（白·可 tint）'],
    ['eyes', 'eyes_', '眼睛层'],
    ['mouth', 'mouth_', '嘴部层'],
    ['neck', 'neck_', '颈部'],
  ];
  rowLabels.forEach(([layer, prefix, label], ri) => {
    const yy = y + ri * (cellSz + 44);
    txt(g, label, PAD, yy + 22, { size: 12, weight: 700, color: SHEET.dim });
    styles.forEach((st, ci) => {
      const it = findBy(prefix + st);
      if (!it) return;
      const x = PAD + 104 + ci * colW;
      cellCrop(g, x, yy, it, cellSz, {
        label: ri === 0 ? HEAD_NAMES[st] : '',
        sub: ri === 0 ? `${st} · ${kb(it.bytes)}` : ''
      });
    });
  });
  y += 4 * (cellSz + 44) + 6;

  // A2. 分层重组：原版整头 vs 用素材拼出来的头（彩色头底路径）
  sectionHead('A2 · 分层重组验证（彩色头底）',
    '左=原版整头一次性渲染；右=颈部(tint)+彩色头底+嘴+眼 叠出来的；neon 的两层用加法混合');
  {
    // [造型, 颜色索引] —— 用彩色批次里的 cN，颜色即 lighten(AI_COLORS[N], 0.26)
    const demo = [['googly', 0], ['bucktooth', 7], ['glitch', 2], ['neon', 1]];
    demo.forEach(([st, ci], i) => {
      const x = PAD + i * 400;
      const color = lighten(AI_COLORS[ci], 0.26);
      const whole = renderWhole(
        (ctx) => drawNpcHead(ctx, { x: 0, y: 0 }, st, 0, HEAD_HR, HEAD_T, color, true),
        BOX.base, HEAD_HR);
      const comp = composeHead(st, ci, st === 'neon');
      g.fillStyle = '#05080E';
      g.fillRect(x, y, 150, 150);
      g.fillRect(x + 165, y, 150, 150);
      g.drawImage(whole, x, y, 150, 150);
      g.drawImage(comp, x + 165, y, 150, 150);
      g.strokeStyle = 'rgba(86,232,255,0.18)';
      g.strokeRect(x + 0.5, y + 0.5, 149, 149);
      g.strokeRect(x + 165.5, y + 0.5, 149, 149);
      txt(g, `${HEAD_NAMES[st]}　原版整头`, x + 75, y + 168, { size: 12, weight: 700, align: 'center' });
      txt(g, `分层重组（c${ci}）`, x + 240, y + 168, { size: 12, weight: 700, align: 'center' });
      txt(g, `${st} · ${color} · 512→150`, x + 75, y + 184, { size: 10, color: SHEET.faint, align: 'center' });
    });
  }
  y += 200;

  // A2. tint 模拟
  sectionHead('A3 · 头底 tint 验证（白底 × 蛇色）', '同一张 head_base_googly 乘 4 种 AI 配色；这就是"9 张覆盖 8 色"的实测');
  const baseGoogly = findBy('head_base_googly');
  if (baseGoogly) {
    const cols = ['#5C8AFF', '#FF5CD0', '#4DEFA8', '#FF9E5C'];
    cols.forEach((c, i) => {
      const t = tinted(baseGoogly.canvas, c);
      const x = PAD + i * 172;
      g.fillStyle = '#0C1522';
      g.fillRect(x, y, 160, 160);
      g.drawImage(t, x, y, 160, 160);
      txt(g, c, x + 80, y + 178, { size: 12, weight: 700, align: 'center' });
      txt(g, '× 蛇色', x + 80, y + 194, { size: 10, color: SHEET.faint, align: 'center' });
    });
    txt(g, '注意：白底乘色后，头底的白色高光会被染成同色（高光变平）——', PAD + 700, y + 60, { size: 12, color: SHEET.dim });
    txt(g, '这是 multiply 的物理限制，不是导出问题；要保留高光需加一层加色高光。', PAD + 700, y + 80, { size: 12, color: SHEET.dim });
  }
  y += 220;

  // B. 食物
  sectionHead('B · 食物层', '球体 512（白·可 tint）+ 表情贴花 256 ×5 + 皇冠 320（旋转轴居中）');
  const orb = findBy('food_orb');
  if (orb) cell(g, PAD, y, orb, 160, { label: 'food_orb（白·可 tint）' });
  ['happy', 'wink', 'wide', 'tongue', 'sleepy'].forEach((f, i) => {
    const it = findBy('food_face_' + f);
    if (it) cell(g, PAD + 190 + i * 130, y, it, 96, { label: f });
  });
  const crown = findBy('food_crown');
  if (crown) cell(g, PAD + 190 + 5 * 130, y, crown, 96, { label: 'crown' });
  // tint 后的球
  if (orb) {
    const tx = PAD + 900;
    ['#FF4D9D', '#FFD93D', '#5BC8FF', '#9D6BFF', '#4DEFA8', '#FF8A4D'].forEach((c, i) => {
      const t = tinted(orb.canvas, c);
      const x = tx + i * 76;
      g.fillStyle = '#0C1522';
      g.fillRect(x, y + 20, 68, 68);
      g.drawImage(t, x, y + 20, 68, 68);
    });
    txt(g, '球体 × 6 色 tint', tx, y + 108, { size: 11, color: SHEET.faint });
  }
  y += 210;

  // C. 道具
  sectionHead('C · 道具层', '底盘 576（白·可 tint，含虚线环；288 会裁切）+ 符号 576（原色，不含中文标签）');
  const plate = findBy('powerup_plate');
  if (plate) cell(g, PAD, y, plate, 144, { label: 'powerup_plate' });
  ['boost', 'magnet'].forEach((t, i) => {
    const it = findBy('powerup_' + t);
    if (it) cell(g, PAD + 180 + i * 160, y, it, 144, { label: t });
  });
  if (plate) {
    ['#FFD93D', '#5BC8FF'].forEach((c, i) => {
      const t = tinted(plate.canvas, c);
      const x = PAD + 620 + i * 170;
      g.fillStyle = '#0C1522';
      g.fillRect(x, y, 150, 150);
      g.drawImage(t, x, y, 150, 150);
      txt(g, c, x + 75, y + 168, { size: 11, color: SHEET.faint, align: 'center' });
    });
    txt(g, '底盘 tint 后', PAD + 620, y + 190, { size: 11, color: SHEET.faint });
  }
  y += 230;

  // D. 粒子 + E. 背景
  sectionHead('D · 粒子图元 / E · 背景图块', '粒子 128 白色可 tint；背景 360 = 90 逻辑 ×4，可平铺');
  ['circle', 'square', 'star', 'spark'].forEach((s, i) => {
    const it = findBy('px_' + s);
    if (it) cell(g, PAD + i * 130, y, it, 96, { label: s });
  });
  const bg = findBy('bg_grid_tile');
  if (bg) {
    const x = PAD + 4 * 130 + 40;
    g.fillStyle = '#060D1C';
    g.fillRect(x, y, 180, 180);
    g.drawImage(bg.canvas, x, y, 180, 180);
    g.strokeStyle = 'rgba(86,232,255,0.18)';
    g.strokeRect(x + 0.5, y + 0.5, 179, 179);
    txt(g, 'bg_grid_tile（铺游戏底色）', x, y + 198, { size: 12, weight: 700 });
    txt(g, `${bg.w}×${bg.h} · ${kb(bg.bytes)}`, x, y + 214, { size: 10, color: SHEET.faint });
  }
  y += 250;

  // F. 彩色头底：6 唯一款 × 8 色
  sectionHead('F · 彩色头底 6 × 8 = 48 张（72 组合去重）',
    '直接烘进 lighten(AI_COLORS[i], 0.26)；第一行那张圆头底同时给 bucktooth / moustache / shocked 用');
  {
    const rows = ['googly', 'glitch', 'lowpoly', 'pixel', 'neon', 'block'];
    const cellS = 74, colGap = 96;
    for (let ci = 0; ci < 8; ci++) {
      const x = PAD + 120 + ci * colGap;
      txt(g, `c${ci}`, x + cellS / 2, y + 10, { size: 11, weight: 700, align: 'center', color: '#7FE9FF' });
      txt(g, AI_COLORS[ci], x + cellS / 2, y + 24, { size: 9, color: SHEET.faint, align: 'center' });
    }
    rows.forEach((st, ri) => {
      const yy = y + 34 + ri * (cellS + 6);
      txt(g, st, PAD, yy + cellS / 2 + 4, { size: 11, weight: 700, color: SHEET.dim });
      for (let ci = 0; ci < 8; ci++) {
        const it = findBy(`head_base_${st}_c${ci}`);
        if (!it) continue;
        const x = PAD + 120 + ci * colGap;
        g.drawImage(it.canvas, x, yy, cellS, cellS);
        g.strokeStyle = 'rgba(86,232,255,0.15)';
        g.lineWidth = 1;
        g.strokeRect(x + 0.5, yy + 0.5, cellS - 1, cellS - 1);
      }
    });
    const nx = PAD + 120 + 8 * colGap + 10;
    const notes = [
      ['去重依据', true],
      ['72 个组合里 googly / bucktooth /', false],
      ['moustache / shocked 的头底逐字节相同，', false],
      ['所以每色只有 6 张唯一图 → 48 张。', false],
      ['接入映射：', true],
      ['bucktooth / moustache / shocked', false],
      ['→ head_base_googly_cN', false],
      ['其余 5 款 → head_base_<style>_cN', false]
    ];
    let ly = y + 40;
    for (const [s, strong] of notes) {
      txt(g, s, nx, ly, { size: 11, weight: strong ? 800 : 400, color: strong ? SHEET.ink : SHEET.dim });
      ly += 17;
    }
  }
  y += 34 + 6 * (74 + 6) + 18;

  // G. 校验
  sectionHead('G · 自动校验', '分层合成 vs 整头渲染（逐像素）；A=嘴→眼，B=眼→嘴，加法=眼睛层用 lighter 合成');
  const perStyle = {};
  for (const it of items) {
    if (it.style && it.layerDiff) {
      perStyle[it.style] = {
        A: it.layerDiff, B: it.layerDiffB, add: it.layerDiffAdditive
      };
    }
  }
  let ly = y + 6;
  txt(g, '款式        A 嘴→眼            B 眼→嘴            眼睛层用加法', PAD, ly, { size: 12, weight: 700, color: SHEET.dim });
  ly += 20;
  for (const st of HEAD_KEYS) {
    const d = perStyle[st];
    if (!d) continue;
    const f = (x) => `${x.maxDiff}/${x.pixelsOver2}px`;
    txt(g, `${st.padEnd(10)}  ${f(d.A).padEnd(16)}  ${f(d.B).padEnd(16)}  ${f(d.add)}`, PAD, ly,
      { size: 12, color: (d.A.maxDiff <= 2 && d.add.maxDiff <= 2) ? SHEET.ink : '#FFD08A' });
    ly += 18;
  }
  const clipped = items.filter((i) => i.diag.clipped);
  txt(g, clipped.length ? `边缘裁切：${clipped.map((c) => c.name).join(', ')}` : '边缘 α：51 张全部为 0（无裁切）',
    PAD + 700, y + 6, { size: 12, weight: 700, color: clipped.length ? '#FF8FA0' : '#8CF0B0' });
  txt(g, '数值 = maxDiff / 差>2 的像素数（画布 512²）', PAD + 700, y + 26, { size: 11, color: SHEET.faint });
  txt(g, 'googly/bucktooth 的 A≠B 来自原版层序：嘴在眼下 / 眼在嘴上', PAD + 700, y + 46, { size: 11, color: SHEET.faint });
  txt(g, 'neon 的 A 差 = 加色层被 alpha 混合（B/加法两列证明内容本身是准的）', PAD + 700, y + 66, { size: 11, color: SHEET.faint });
  y = Math.max(ly, y + 90) + 20;

  // 裁高
  const out = document.createElement('canvas');
  out.width = W;
  out.height = Math.ceil(y);
  out.getContext('2d').drawImage(g.canvas, 0, 0, W, out.height, 0, 0, W, out.height);
  return out;
}

// ============================================================
// 5. 主流程
// ============================================================

window.__BAKE_READY__ = false;
window.__BAKE_ERROR__ = null;

(async function main() {
  const t0 = performance.now();
  try {
    if (TRACE) {
      // 只打印绘制序列，不产出素材（给分道表用）
      const dump = (label, trace) => {
        console.log(`\n### ${label} (${trace.length} ops)`);
        for (const r of trace) {
          const b = r.bbox;
          const bb = b ? `[${b.x0},${b.y0} → ${b.x1},${b.y1}] c=(${b.cx},${b.cy}) ${b.w}×${b.h}` : '-';
          console.log(`#${String(r.i).padStart(2)} ${r.kind.padEnd(9)} ${bb}  fill=${r.fill} stroke=${r.stroke} lw=${r.lw}${r.gco !== 'source-over' ? ' gco=' + r.gco : ''}${r.text ? ' text=' + r.text : ''}`);
        }
      };
      for (const key of HEAD_KEYS) {
        const res = renderLayers((ctx) => drawNpcHead(ctx, { x: 0, y: 0 }, key, 0, HEAD_HR, HEAD_T, NEUTRAL, true),
          { base: BOX.base, eyes: BOX.eyes, mouth: BOX.mouth }, () => 'base', { hr: HEAD_HR });
        dump(`head ${key}`, res.trace);
      }
      const r = CONFIG.food.radius;
      dump('food happy', renderLayers((ctx) => drawFood(ctx, { x: 0, y: 0, r, color: NEUTRAL, face: 'happy', seed: 0, big: false }, 0, true),
        { orb: BOX.orb }, () => 'orb', { hr: r }).trace);
      dump('food wide+big', renderLayers((ctx) => drawFood(ctx, { x: 0, y: 0, r, color: NEUTRAL, face: 'wide', seed: 0, big: true }, 0, true),
        { orb: BOX.orb }, () => 'orb', { hr: r }).trace);
      const P = CONFIG.powerups;
      dump('powerup boost', renderLayers((ctx) => drawPowerup(ctx, { x: 0, y: 0, r: P.radius, color: '#FFFFFF', seed: 0, type: 'boost', label: '加速' }, 0),
        { plate: BOX.powerup }, () => 'plate', { hr: P.radius }).trace);
      dump('powerup magnet', renderLayers((ctx) => drawPowerup(ctx, { x: 0, y: 0, r: P.radius, color: '#5BC8FF', seed: 0, type: 'magnet', label: '磁铁' }, 0),
        { plate: BOX.powerup }, () => 'plate', { hr: P.radius }).trace);

      window.__BAKE_META__ = { mode: 'trace', seed: SEED };
      window.__BAKE_ITEMS__ = [];
      window.__BAKE_READY__ = true;
      log('trace done');
      return;
    }

    // ---- 正式烘焙 ----
    for (const key of HEAD_KEYS) {
      const r = bakeHead(key);
      log(`head ${key}: A(嘴→眼) max=${r.diff.maxDiff}/${r.diff.pixelsOver2}px  ` +
        `B(眼→嘴) max=${r.diffB.maxDiff}/${r.diffB.pixelsOver2}px  ` +
        `加色合成 max=${r.diffAdd.maxDiff}/${r.diffAdd.pixelsOver2}px`);
    }
    bakeFood();
    bakePowerups();
    bakeParticles();
    bakeBackground();
    log(`白底/整件批次完成：${items.length} 张`);

    // ---- 彩色头底：72 组合 → 去重成 48 张 ----
    const colorBake = await bakeColoredBases();
    const neonFiles = await bakeNeonColorLayers();
    log(`彩色头底：72 组合 → ${colorBake.files.length} 张唯一图（每色 ${colorBake.groupStats[0].groups} 组），` +
      `另有 neon 派生 ${neonFiles.length} 张`);
    log(`烘完 ${items.length} 张`);

    const sheet = buildSheet();
    const sheetURL = sheet.toDataURL('image/png');
    const shown = document.getElementById('sheet');
    shown.width = sheet.width;
    shown.height = sheet.height;
    shown.getContext('2d').drawImage(sheet, 0, 0);
    shown.hidden = false;

    const totalBytes = items.reduce((s, i) => s + i.bytes, 0);
    const bakeMs = performance.now() - t0;

    window.__BAKE_ITEMS__ = items.map((it, i) => ({
      index: i, name: it.name, file: it.file, w: it.w, h: it.h, bytes: it.bytes,
      group: it.group, style: it.style || null, layer: it.layer || null,
      diag: it.diag, note: it.note || null,
      layerDiff: it.layerDiff || null,
      layerDiffB: it.layerDiffB || null,
      layerDiffAdditive: it.layerDiffAdditive || null
    }));
    window.__BAKE_PNG__ = (i) => items[i].dataURL;
    window.__BAKE_SHEET__ = () => sheetURL;
    window.__BAKE_META__ = {
      mode: 'final', seed: SEED, dpr: DPR, out: OUT,
      neutral: NEUTRAL, headHr: HEAD_HR, headT: HEAD_T,
      box: BOX,
      count: items.length,
      totalBytes,
      colorBases: {
        styleToBase: colorBake.styleToBase,
        colors: colorBake.colors,
        groupStats: colorBake.groupStats,
        uniqueCount: colorBake.files.length,
        neonDerived: neonFiles
      },
      sheet: { w: sheet.width, h: sheet.height, bytes: Math.floor((sheetURL.length - 22) * 3 / 4) },
      bakeMs: +bakeMs.toFixed(1),
      clipped: items.filter((i) => i.diag.clipped).map((i) => i.name),
      empty: items.filter((i) => !i.diag.bbox).map((i) => i.name),
      layerDiffs: Object.fromEntries(items.filter((i) => i.layerDiff).map((i) => [i.style, {
        A: i.layerDiff, B: i.layerDiffB, additive: i.layerDiffAdditive
      }]))
    };
    if (DBG) { window.__DBG__ = Object.fromEntries(Object.entries(dbgStore.glitch).map(([k, v]) => [k, v.toDataURL()])); window.__DBG_READY__ = true; }
    log(`done: ${items.length} 张 / ${(totalBytes / 1024 / 1024).toFixed(2)} MB / ${(bakeMs / 1000).toFixed(2)}s`);
    window.__BAKE_READY__ = true;
  } catch (e) {
    window.__BAKE_ERROR__ = String(e && e.stack || e);
    console.error(e);
    statusEl.textContent = 'FAILED\n' + window.__BAKE_ERROR__;
    statusEl.classList.add('err');
  }
})();





