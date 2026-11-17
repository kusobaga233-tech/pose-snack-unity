/**
 * NPC 蛇头造型预览（纯预览页，不参与游戏构建）
 * ============================================================
 * 目的：在改游戏本体之前，先按真实俯视角把候选造型画出来给玩家挑。
 *
 * 【坐标约定 · 2026-11-12 用户明确】蛇头的正面朝画面右侧，
 * 整张正脸是「摊平贴在头顶」的，脸的上下轴就是画面的 x 轴：
 *   · +x（画面右）＝脸的下方：下巴、嘴
 *   · −x（画面左）＝脸的上方：额头、发际线、后脑（蛇身从这里伸出去）
 *   · ±y（画面上下）＝脸的左右两侧，两只眼沿这条轴对称
 *   · 五官沿 x 轴从右到左读：嘴 → 鼻 → 眼 → 眉 → 发际线
 * 所以左半圆归头发 / 头盔 / 瓜蒂 / 烟囱这类「头顶上的东西」，
 * 右半圆才是脸；物件造型的正面也必须朝右，不能摊成一整个正对观察者的圆盘。
 *
 * 第 3/4/5 批造型已按这套轴重画，并且刻意简约：
 * 只用大色块 + 1~2 个标志特征，缩小到 50px 能猜出来就算合格。
 * 这一版是**静态阶段**（不驱动时间参数 t），动态效果等静态图确认后再加。
 * 第 1/2 批是早期按旧理解画的表情包，用户暂不要求改，保持原样。
 *
 * 显示比例约 2 倍（游戏里头半径≈25px，这里 hr≈54~78），
 * 底部有一行 1:1 实际尺寸，用来判断远看是否还分得清。
 */

// ============================================================
// 基础工具
// ============================================================
const TAU = Math.PI * 2;

/** 十六进制颜色 → [r,g,b] */
function parseHex(hex) {
  const n = parseInt(hex.slice(1), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}

/** 调亮 / 调暗：amt > 0 向白色靠，amt < 0 向黑色靠 */
function shade(hex, amt) {
  const [r, g, b] = parseHex(hex);
  const f = (c) => Math.round(amt >= 0 ? c + (255 - c) * amt : c * (1 + amt));
  return `rgb(${f(r)},${f(g)},${f(b)})`;
}

// ============================================================
// 动态相位工具（只给第 3 批 5 个角色用，第 4/5 批继续保持静态）
// ------------------------------------------------------------
// 统一 2 秒一个周期；分镜页按 0 / 0.5 / 1.0 / 1.5s 取四个时刻。
// 初相 0.4 是刻意的：若从正弦零点起步，t=0 与 t=1 会落在同一个值，
// 分镜里就会有两格长得一模一样，看不出在动。off 让五颗头的节奏错开，
// 免得整排造型整齐划一地一起闪。
// ============================================================
/** 2 秒周期，返回 0~1 的相位 */
function phase(t) {
  return ((t % 2) + 2) % 2 / 2;
}

/** 带初相的正弦波（-1~1）；off 是各造型自己的相位偏移 */
function wave(t, off = 0) {
  return Math.sin(TAU * phase(t) + 0.4 + off);
}

/** 圆角矩形路径（不填充，调用方自己 fill / stroke） */
function roundRect(ctx, x, y, w, h, r) {
  const rr = Math.min(r, Math.abs(w) / 2, Math.abs(h) / 2);
  ctx.beginPath();
  ctx.moveTo(x + rr, y);
  ctx.arcTo(x + w, y, x + w, y + h, rr);
  ctx.arcTo(x + w, y + h, x, y + h, rr);
  ctx.arcTo(x, y + h, x, y, rr);
  ctx.arcTo(x, y, x + w, y, rr);
  ctx.closePath();
}

/**
 * 画一只眼睛：眼白椭圆 + 瞳孔椭圆 + 高光
 * 全部用椭圆表达，方便直接做「圆眼 / 眯眼 / 斜眼 / 竖瞳」各种变形。
 * @param {number} rot 整体旋转（做斜眼用）
 */
function drawEye(ctx, x, y, rx, ry, rot, px, py, prx, pry, pupilColor = '#101A16') {
  ctx.beginPath();
  ctx.ellipse(x, y, rx, ry, rot, 0, TAU);
  ctx.fillStyle = '#FFFFFF';
  ctx.fill();
  ctx.strokeStyle = 'rgba(10,30,20,0.45)';
  ctx.lineWidth = 2.5;
  ctx.stroke();

  // 瞳孔
  ctx.beginPath();
  ctx.ellipse(x + px, y + py, prx, pry, rot, 0, TAU);
  ctx.fillStyle = pupilColor;
  ctx.fill();

  // 高光
  ctx.beginPath();
  ctx.arc(x + px + prx * 0.38, y + py - pry * 0.42, Math.min(prx, pry) * 0.42, 0, TAU);
  ctx.fillStyle = 'rgba(255,255,255,0.92)';
  ctx.fill();
}

/**
 * 头部主体：椭圆 + 描边 + 一层顶部高光
 * @param {{rx?:number, ry?:number, ox?:number}} o 外形微调系数（相对 hr）
 */
function headShape(ctx, hr, color, o = {}) {
  const rx = hr * (o.rx ?? 1.06);
  const ry = hr * (o.ry ?? 1.0);
  const ox = hr * (o.ox ?? 0.06);

  ctx.beginPath();
  ctx.ellipse(ox, 0, rx, ry, 0, 0, TAU);
  ctx.fillStyle = color;
  ctx.fill();
  ctx.strokeStyle = 'rgba(6,20,14,0.5)';
  ctx.lineWidth = 3.5;
  ctx.stroke();

  const g = ctx.createRadialGradient(-hr * 0.3, -hr * 0.55, hr * 0.08, 0, 0, hr * 1.2);
  g.addColorStop(0, 'rgba(255,255,255,0.48)');
  g.addColorStop(1, 'rgba(255,255,255,0)');
  ctx.fillStyle = g;
  ctx.beginPath();
  ctx.ellipse(ox, 0, rx * 0.96, ry * 0.96, 0, 0, TAU);
  ctx.fill();
}

/** 一根向外的尖刺 / 角：两个曲线边收成锥形 */
function horn(ctx, x, y, len, ang, w, fill) {
  const nx = Math.cos(ang);
  const ny = Math.sin(ang);
  const sx = -ny; // 法线
  const sy = nx;
  const tipX = x + nx * len;
  const tipY = y + ny * len;
  const midX = x + nx * len * 0.5;
  const midY = y + ny * len * 0.5;

  ctx.beginPath();
  ctx.moveTo(x + sx * w, y + sy * w);
  ctx.quadraticCurveTo(midX + sx * w * 0.6, midY + sy * w * 0.6, tipX, tipY);
  ctx.quadraticCurveTo(midX - sx * w * 0.5, midY - sy * w * 0.5, x - sx * w, y - sy * w);
  ctx.closePath();
  ctx.fillStyle = fill;
  ctx.fill();
  ctx.strokeStyle = 'rgba(8,14,12,0.45)';
  ctx.lineWidth = 2.5;
  ctx.stroke();
}

// ============================================================
// 新坐标的简约画法工具（第 3/4/5 批共用）
// ------------------------------------------------------------
// 为了把新造型压到「几个大色块」的量级，把重复动作抽成下面几个函数。
// 所有坐标的单位都是 hr（头半径），x 正方向永远是脸的下方 / 前进方向。
// ============================================================

/** 五官在 x 轴上的标准站位：眉 → 眼 → 鼻 → 嘴（从左到右读会更顺：反过来记） */
const FACE = { brow: -0.14, eye: 0.28, eyeY: 0.40, nose: 0.62, mouth: 0.86 };

/** 头形路径：默认正圆，square=true 时是圆角方壳；只建路径，不填不描 */
function headPath(ctx, hr, o = {}) {
  if (o.square) {
    roundRect(ctx, -hr, -hr, hr * 2, hr * 2, hr * (o.r ?? 0.26));
  } else {
    ctx.beginPath();
    ctx.ellipse(hr * (o.ox ?? 0), 0, hr * (o.rx ?? 1), hr * (o.ry ?? 1), 0, 0, TAU);
  }
}

/** 只描一遍头的外轮廓（在色带盖住原描边之后补回来） */
function outlineHead(ctx, hr, o = {}) {
  headPath(ctx, hr, o);
  ctx.lineWidth = o.lw ?? 3;
  ctx.strokeStyle = o.stroke ?? 'rgba(8,16,26,0.55)';
  ctx.stroke();
}

/** 实心头：填充 + 描边，是新造型的第一步 */
function solidHead(ctx, hr, o = {}) {
  headPath(ctx, hr, o);
  ctx.fillStyle = o.fill;
  ctx.fill();
  outlineHead(ctx, hr, o);
}

/** 在头形内填一条竖向色带（x0~x1，单位 hr）：常用来分「左半额头 / 右半脸」 */
function band(ctx, hr, x0, x1, fill, o = {}) {
  ctx.save();
  headPath(ctx, hr, o);
  ctx.clip();
  ctx.fillStyle = fill;
  ctx.fillRect(hr * x0, -hr * 1.2, hr * (x1 - x0), hr * 2.4);
  ctx.restore();
}

/** 一对眼：沿 ±y 对称（＝脸的左右两侧），眼白 + 瞳孔，尺寸与配色可覆写 */
function pairEyes(ctx, hr, o = {}) {
  const x = hr * (o.x ?? FACE.eye);
  const y = hr * (o.y ?? FACE.eyeY);
  const rx = hr * (o.rx ?? 0.20), ry = hr * (o.ry ?? 0.17);
  for (const s of [-1, 1]) {
    ctx.beginPath();
    ctx.ellipse(x, s * y, rx, ry, 0, 0, TAU);
    ctx.fillStyle = o.white ?? '#FFFFFF';
    ctx.fill();
    ctx.lineWidth = o.lw ?? 2;
    ctx.strokeStyle = o.edge ?? 'rgba(12,22,32,0.55)';
    ctx.stroke();
    ctx.beginPath();
    ctx.ellipse(x + hr * (o.px ?? 0.05), s * y,
      rx * (o.pr ?? 0.45), ry * (o.pr ?? 0.45), 0, 0, TAU);
    ctx.fillStyle = o.pupil ?? '#16202C';
    ctx.fill();
  }
}

/** 一道嘴：位于最右侧（+x，脸的下方），沿 ±y 展开的短弧 */
function mouthArc(ctx, hr, o = {}) {
  const x = hr * (o.x ?? FACE.mouth);
  const w = hr * (o.w ?? 0.44);
  const bend = hr * (o.bend ?? 0.06);
  ctx.beginPath();
  ctx.moveTo(x - bend, -w);
  ctx.quadraticCurveTo(x + bend, 0, x - bend, w);
  ctx.strokeStyle = o.color ?? '#5A1826';
  ctx.lineWidth = hr * (o.lw ?? 0.09);
  ctx.lineCap = 'round';
  ctx.stroke();
}

/** 多边形：pts 是 [[x,y], ...]（单位 hr），用来画角、三角眼、排障器这类硬边块 */
function poly(ctx, hr, pts, fill, stroke) {
  ctx.beginPath();
  pts.forEach(([x, y], i) => (i ? ctx.lineTo(hr * x, hr * y) : ctx.moveTo(hr * x, hr * y)));
  ctx.closePath();
  ctx.fillStyle = fill;
  ctx.fill();
  if (stroke) {
    ctx.lineWidth = 2;
    ctx.strokeStyle = stroke;
    ctx.stroke();
  }
}

// ============================================================
// 全部造型
// 统一签名：(ctx, hr, t, color)，进入前已 translate 到头部中心、朝向 +x
// ============================================================
const KINDS = {
  // ---------------- 搞笑 ----------------

  /** 斗鸡眼：两只眼白挤在一起，瞳孔各自往中间怼 */
  googly(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // 小波浪嘴
    ctx.strokeStyle = 'rgba(12,45,30,0.8)';
    ctx.lineWidth = 4;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(hr * 0.64, -hr * 0.24);
    ctx.quadraticCurveTo(hr * 0.76, -hr * 0.06, hr * 0.88, -hr * 0.22);
    ctx.quadraticCurveTo(hr * 0.99, -hr * 0.36, hr * 1.08, -hr * 0.18);
    ctx.stroke();

    // 两只大眼几乎贴在一起，瞳孔向内侧偏，还各晃各的
    for (const s of [-1, 1]) {
      const ex = hr * 0.40;
      const ey = s * hr * 0.32;
      const wob = Math.sin(t * 4.4 + (s > 0 ? 0 : 2.1)) * hr * 0.06;
      drawEye(ctx, ex, ey, hr * 0.40, hr * 0.40, 0,
        -hr * 0.12, -s * hr * 0.14 + wob, hr * 0.17, hr * 0.18);
    }
  },

  /** 大板牙：眯眼笑 + 两片门板牙从两侧颚顶到最前 */
  bucktooth(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // 腮红
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.ellipse(-hr * 0.10, s * hr * 0.66, hr * 0.22, hr * 0.14, 0, 0, TAU);
      ctx.fillStyle = 'rgba(255,120,160,0.30)';
      ctx.fill();
    }

    // 笑眼：两侧各一条上凸弧
    ctx.strokeStyle = '#132A1C';
    ctx.lineWidth = 5;
    ctx.lineCap = 'round';
    for (const s of [-1, 1]) {
      const ex = hr * 0.34;
      const ey = s * hr * 0.44;
      ctx.beginPath();
      ctx.moveTo(ex - hr * 0.20, ey + s * hr * 0.06);
      ctx.quadraticCurveTo(ex, ey - s * hr * 0.22, ex + hr * 0.20, ey + s * hr * 0.06);
      ctx.stroke();
    }

    // 咧开的嘴（口腔）
    ctx.beginPath();
    ctx.moveTo(hr * 0.46, -hr * 0.40);
    ctx.quadraticCurveTo(hr * 1.14, 0, hr * 0.46, hr * 0.40);
    ctx.quadraticCurveTo(hr * 0.82, 0, hr * 0.46, -hr * 0.40);
    ctx.closePath();
    ctx.fillStyle = '#4A0E22';
    ctx.fill();
    ctx.strokeStyle = 'rgba(12,40,25,0.8)';
    ctx.lineWidth = 3;
    ctx.stroke();

    // 两片大板牙：并排在正前方，中间留一条缝，明显超出头部轮廓
    for (const s of [-1, 1]) {
      const y0 = s > 0 ? hr * 0.03 : -hr * 0.31;
      roundRect(ctx, hr * 0.58, y0, hr * 0.58, hr * 0.28, hr * 0.09);
      ctx.fillStyle = '#FFFDF0';
      ctx.fill();
      ctx.strokeStyle = 'rgba(30,55,40,0.35)';
      ctx.lineWidth = 2;
      ctx.stroke();
    }
  },

  /** 小胡子 + 香肠嘴：一本正经的滑稽 */
  moustache(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // 小圆眼 + 高挑眉
    for (const s of [-1, 1]) {
      drawEye(ctx, hr * 0.20, s * hr * 0.44, hr * 0.20, hr * 0.22, 0,
        hr * 0.07, s * hr * 0.02, hr * 0.10, hr * 0.11);
      ctx.strokeStyle = '#241A12';
      ctx.lineWidth = 5.5;
      ctx.lineCap = 'round';
      ctx.beginPath();
      ctx.moveTo(hr * 0.02, s * hr * 0.68);
      ctx.quadraticCurveTo(hr * 0.26, s * hr * 0.84, hr * 0.44, s * hr * 0.62);
      ctx.stroke();
    }

    // 八字胡：从唇边往斜后方掠，末端收在眼睛外面，别盖住眼
    ctx.fillStyle = '#2B1C14';
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(hr * 0.96, s * hr * 0.06);
      ctx.quadraticCurveTo(hr * 0.94, s * hr * 0.54, hr * 0.40, s * hr * 0.80);
      ctx.quadraticCurveTo(hr * 0.62, s * hr * 0.54, hr * 0.44, s * hr * 0.12);
      ctx.closePath();
      ctx.fill();
    }

    // 香肠嘴：正前方一个厚唇椭圆
    ctx.beginPath();
    ctx.ellipse(hr * 0.88, 0, hr * 0.18, hr * 0.28, 0, 0, TAU);
    ctx.fillStyle = '#D6427A';
    ctx.fill();
    ctx.strokeStyle = 'rgba(90,15,45,0.75)';
    ctx.lineWidth = 3;
    ctx.stroke();

    // 唇缝
    ctx.beginPath();
    ctx.moveTo(hr * 0.74, 0);
    ctx.lineTo(hr * 1.03, 0);
    ctx.strokeStyle = 'rgba(90,15,45,0.6)';
    ctx.lineWidth = 2.5;
    ctx.stroke();
  },

  /** 歪舌：一大一小两只眼，舌头歪到嘴外，还一晃一晃 */
  derp(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // 左大右小，瞳孔一个看前一个看天
    drawEye(ctx, hr * 0.28, -hr * 0.42, hr * 0.34, hr * 0.36, 0,
      hr * 0.06, -hr * 0.02, hr * 0.13, hr * 0.14);
    drawEye(ctx, hr * 0.26, hr * 0.38, hr * 0.19, hr * 0.21, 0,
      -hr * 0.01, hr * 0.13, hr * 0.08, hr * 0.09);

    // 只有一边有眉毛，还翘得老高
    ctx.strokeStyle = '#132A1C';
    ctx.lineWidth = 5;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(-hr * 0.02, -hr * 0.72);
    ctx.quadraticCurveTo(hr * 0.24, -hr * 0.94, hr * 0.36, -hr * 0.58);
    ctx.stroke();

    // 歪嘴
    ctx.strokeStyle = 'rgba(12,45,30,0.85)';
    ctx.lineWidth = 4;
    ctx.beginPath();
    ctx.moveTo(hr * 0.62, hr * 0.14);
    ctx.quadraticCurveTo(hr * 0.90, hr * 0.34, hr * 0.99, hr * 0.04);
    ctx.stroke();

    // 舌头从嘴角垂出来，随时间摆动
    ctx.save();
    ctx.translate(hr * 0.99, hr * 0.14);
    ctx.rotate(0.58 + Math.sin(t * 2.2) * 0.22);
    roundRect(ctx, 0, -hr * 0.12, hr * 0.66, hr * 0.24, hr * 0.11);
    ctx.fillStyle = '#FF6B8A';
    ctx.fill();
    ctx.strokeStyle = 'rgba(120,25,55,0.7)';
    ctx.lineWidth = 2.5;
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(hr * 0.12, 0);
    ctx.lineTo(hr * 0.56, 0);
    ctx.strokeStyle = 'rgba(120,25,55,0.5)';
    ctx.lineWidth = 2;
    ctx.stroke();
    ctx.restore();
  },

  // ---------------- 抽象 ----------------

  /** 故障：头部横切成条随机错位，青 / 品红描边重影 */
  glitch(ctx, hr, t, color) {
    const bands = 5;
    const top = -hr * 1.2;
    const bh = (hr * 2.4) / bands;

    // 一条横带里的完整造型（会被裁切）
    // fill 为空时只描边，用来做色散通道，不会把颜色糊成一团
    const paint = (c, fill, stroke, lw = 3) => {
      c.beginPath();
      c.ellipse(hr * 0.06, 0, hr * 1.04, hr * 0.98, 0, 0, TAU);
      if (fill) {
        c.fillStyle = fill;
        c.fill();
      }
      if (stroke) {
        c.strokeStyle = stroke;
        c.lineWidth = lw;
        c.stroke();
      }
      // 方块眼
      for (const s of [-1, 1]) {
        c.fillStyle = '#FFFFFF';
        c.fillRect(hr * 0.16, s * hr * 0.46 - hr * 0.18, hr * 0.38, hr * 0.36);
        c.fillStyle = '#0B1013';
        c.fillRect(hr * 0.32, s * hr * 0.46 - hr * 0.09, hr * 0.18, hr * 0.18);
      }
      // 锯齿嘴
      c.beginPath();
      c.moveTo(hr * 0.70, -hr * 0.30);
      for (let i = 0; i < 3; i++) {
        c.lineTo(hr * (0.84 + i * 0.09), 0);
        c.lineTo(hr * (0.78 + i * 0.09), hr * 0.26);
      }
      c.strokeStyle = '#0B1013';
      c.lineWidth = 3.5;
      c.lineJoin = 'miter';
      c.stroke();
    };

    for (let i = 0; i < bands; i++) {
      const y0 = top + i * bh;
      const j = Math.sin(t * 6.5 + i * 2.1) * hr * 0.22;
      ctx.save();
      ctx.beginPath();
      ctx.rect(-hr * 2, y0, hr * 4.4, bh);
      ctx.clip();

      // 青色 / 品红只描边，错开画成两个通道
      ctx.save();
      ctx.translate(j - hr * 0.08, 0);
      paint(ctx, null, 'rgba(0,255,225,0.85)', 3);
      ctx.restore();

      ctx.save();
      ctx.translate(j + hr * 0.08, 0);
      paint(ctx, null, 'rgba(255,0,200,0.80)', 3);
      ctx.restore();

      ctx.save();
      ctx.translate(j, 0);
      paint(ctx, color, 'rgba(6,20,14,0.5)', 3);
      ctx.restore();

      ctx.restore();
    }

    // 几粒游离的像素
    for (let i = 0; i < 3; i++) {
      const px = hr * (0.55 + 0.45 * Math.sin(t * 3 + i * 1.7));
      const py = hr * (1.05 + 0.28 * Math.cos(t * 2 + i));
      ctx.globalAlpha = 0.8;
      ctx.fillStyle = ['#00FFE1', '#FF00C8', '#FFF45C'][i % 3];
      ctx.fillRect(px, py, hr * 0.10, hr * 0.10);
    }
    ctx.globalAlpha = 1;
  },

  /** 几何：八边形头 + 菱形眼 + 折线嘴，全部硬边 */
  lowpoly(ctx, hr, t, color) {
    const N = 8;
    const pts = [];
    for (let i = 0; i < N; i++) {
      const a = (i / N) * TAU;
      const rr = 1.02 + (i % 2 ? 0.05 : -0.03);
      pts.push([Math.cos(a) * hr * 1.08 * rr, Math.sin(a) * hr * 1.0 * rr]);
    }
    ctx.beginPath();
    ctx.moveTo(pts[0][0], pts[0][1]);
    for (let i = 1; i < N; i++) ctx.lineTo(pts[i][0], pts[i][1]);
    ctx.closePath();
    ctx.fillStyle = color;
    ctx.fill();
    ctx.strokeStyle = 'rgba(6,20,14,0.55)';
    ctx.lineWidth = 4;
    ctx.lineJoin = 'miter';
    ctx.stroke();

    // 亮面 / 暗面两块三角
    ctx.save();
    ctx.clip();
    ctx.beginPath();
    ctx.moveTo(-hr, -hr);
    ctx.lineTo(hr * 1.3, -hr);
    ctx.lineTo(-hr, hr * 0.16);
    ctx.closePath();
    ctx.fillStyle = 'rgba(255,255,255,0.16)';
    ctx.fill();
    ctx.beginPath();
    ctx.moveTo(hr * 1.3, hr * 0.28);
    ctx.lineTo(hr * 1.3, hr * 1.3);
    ctx.lineTo(hr * 0.05, hr * 1.3);
    ctx.closePath();
    ctx.fillStyle = 'rgba(0,0,0,0.15)';
    ctx.fill();
    ctx.restore();

    // 菱形眼
    for (const s of [-1, 1]) {
      const ex = hr * 0.28;
      const ey = s * hr * 0.44;
      const d = hr * 0.31;
      ctx.beginPath();
      ctx.moveTo(ex + d, ey);
      ctx.lineTo(ex, ey + d);
      ctx.lineTo(ex - d, ey);
      ctx.lineTo(ex, ey - d);
      ctx.closePath();
      ctx.fillStyle = '#FFFFFF';
      ctx.fill();
      ctx.strokeStyle = 'rgba(10,30,20,0.5)';
      ctx.lineWidth = 2.5;
      ctx.stroke();

      const pd = hr * 0.16;
      ctx.beginPath();
      ctx.moveTo(ex + pd * 1.3, ey);
      ctx.lineTo(ex, ey + pd);
      ctx.lineTo(ex - pd * 0.4, ey);
      ctx.lineTo(ex, ey - pd);
      ctx.closePath();
      ctx.fillStyle = '#0B1013';
      ctx.fill();
    }

    // Z 字嘴
    ctx.beginPath();
    ctx.moveTo(hr * 0.70, -hr * 0.26);
    ctx.lineTo(hr * 0.92, 0);
    ctx.lineTo(hr * 0.70, hr * 0.26);
    ctx.strokeStyle = '#0B1013';
    ctx.lineWidth = 4;
    ctx.lineJoin = 'miter';
    ctx.stroke();
  },

  /** 多眼怪：七只大小不一的眼，一起盯着正前方 */
  polyeye(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // [x, y, 半径] 全部相对 hr，位置刻意错落
    const EYES = [
      [0.36, -0.48, 0.21],
      [0.26, 0.44, 0.26],
      [0.66, -0.14, 0.14],
      [-0.06, -0.06, 0.23],
      [0.02, 0.62, 0.13],
      [-0.36, 0.42, 0.11]
    ];
    for (const [ex, ey, er] of EYES) {
      drawEye(ctx, hr * ex, hr * ey, hr * er, hr * er, 0,
        hr * er * 0.42, hr * er * 0.06, hr * er * 0.46, hr * er * 0.5);
    }

    // 只有一条细缝当嘴
    ctx.strokeStyle = 'rgba(10,40,25,0.8)';
    ctx.lineWidth = 3;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(hr * 0.88, -hr * 0.16);
    ctx.lineTo(hr * 0.88, hr * 0.16);
    ctx.stroke();
  },

  /** 爆眼：两颗大眼球被眼柄顶出头外，血丝 + 乱转 */
  eyeball(ctx, hr, t, color) {
    headShape(ctx, hr, color, { rx: 0.92, ry: 0.86 });

    const reach = hr * 0.42;
    const jitter = Math.sin(t * 2.6) * hr * 0.05;

    // 两根眼柄
    for (const s of [-1, 1]) {
      const bx = hr * 0.34;
      const by = s * hr * 0.48;
      const tx = bx + hr * 0.18 + jitter * s;
      const ty = s * (hr * 0.5 + reach);
      ctx.beginPath();
      ctx.moveTo(bx, by);
      ctx.quadraticCurveTo(bx + hr * 0.26, (by + ty) / 2, tx, ty);
      ctx.strokeStyle = shade(color, -0.28);
      ctx.lineWidth = hr * 0.34;
      ctx.lineCap = 'round';
      ctx.stroke();
    }

    // 大眼球
    for (const s of [-1, 1]) {
      const tx = hr * 0.38 + jitter * s * 0.6;
      const ty = s * (hr * 0.55 + reach);
      const r = hr * 0.48;

      ctx.beginPath();
      ctx.arc(tx, ty, r, 0, TAU);
      ctx.fillStyle = '#FDFDF7';
      ctx.fill();
      ctx.strokeStyle = 'rgba(10,30,20,0.45)';
      ctx.lineWidth = 3;
      ctx.stroke();

      // 血丝
      ctx.strokeStyle = 'rgba(220,60,80,0.45)';
      ctx.lineWidth = 1.8;
      for (let i = 0; i < 3; i++) {
        const a = -0.7 + i * 0.62 + Math.sin(t + i) * 0.1;
        ctx.beginPath();
        ctx.moveTo(tx + Math.cos(a) * r * 0.95, ty + Math.sin(a) * r * 0.95);
        ctx.quadraticCurveTo(
          tx + Math.cos(a) * r * 0.62, ty + Math.sin(a) * r * 0.62,
          tx + Math.cos(a) * r * 0.36, ty + Math.sin(a) * r * 0.36
        );
        ctx.stroke();
      }

      // 大瞳孔，左右来回瞟
      const look = Math.sin(t * 1.4 + (s > 0 ? 0 : 1.2)) * 0.4;
      ctx.beginPath();
      ctx.ellipse(tx + r * 0.26, ty + r * look * 0.4, r * 0.34, r * 0.38, 0, 0, TAU);
      ctx.fillStyle = '#0B1013';
      ctx.fill();
      ctx.beginPath();
      ctx.arc(tx + r * 0.32, ty + r * look * 0.4 - r * 0.16, r * 0.12, 0, TAU);
      ctx.fillStyle = 'rgba(255,255,255,0.95)';
      ctx.fill();
    }
  },

  // ---------------- 凶恶 ----------------

  /** 暴怒：前窄后宽的头型 + 怒眉压眼 + 竖瞳 + 侧颚獠牙前伸 */
  furious(ctx, hr, t, color) {
    ctx.beginPath();
    ctx.moveTo(hr * 1.14, 0);
    ctx.bezierCurveTo(hr * 1.10, -hr * 0.70, hr * 0.46, -hr * 1.04, -hr * 0.30, -hr * 0.94);
    ctx.bezierCurveTo(-hr * 0.95, -hr * 0.86, -hr * 1.08, -hr * 0.32, -hr * 1.08, 0);
    ctx.bezierCurveTo(-hr * 1.08, hr * 0.32, -hr * 0.95, hr * 0.86, -hr * 0.30, hr * 0.94);
    ctx.bezierCurveTo(hr * 0.46, hr * 1.04, hr * 1.10, hr * 0.70, hr * 1.14, 0);
    ctx.closePath();
    ctx.fillStyle = color;
    ctx.fill();
    ctx.strokeStyle = 'rgba(6,20,14,0.55)';
    ctx.lineWidth = 4;
    ctx.stroke();

    // 头顶鳞纹（三道弧，只在头型内部）
    ctx.save();
    ctx.clip();
    ctx.strokeStyle = 'rgba(0,0,0,0.18)';
    ctx.lineWidth = 3.5;
    ctx.lineCap = 'round';
    for (let i = 0; i < 3; i++) {
      ctx.beginPath();
      ctx.arc(-hr * 0.30, 0, hr * (0.66 + i * 0.20), -0.95, 0.95);
      ctx.stroke();
    }
    ctx.restore();

    // 细长斜眼 + 竖瞳
    for (const s of [-1, 1]) {
      ctx.save();
      ctx.translate(hr * 0.36, s * hr * 0.46);
      ctx.rotate(s * 0.42);
      ctx.beginPath();
      ctx.ellipse(0, 0, hr * 0.38, hr * 0.22, 0, 0, TAU);
      ctx.fillStyle = '#FFF6D8';
      ctx.fill();
      ctx.strokeStyle = 'rgba(20,10,8,0.7)';
      ctx.lineWidth = 3;
      ctx.stroke();
      ctx.beginPath();
      ctx.ellipse(hr * 0.04, 0, hr * 0.08, hr * 0.18, 0, 0, TAU);
      ctx.fillStyle = '#1A0806';
      ctx.fill();
      ctx.restore();
    }

    // 怒眉：从外侧向内侧前方压下来
    ctx.strokeStyle = '#2A1510';
    ctx.lineWidth = hr * 0.15;
    ctx.lineCap = 'round';
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(-hr * 0.02, s * hr * 0.90);
      ctx.quadraticCurveTo(hr * 0.46, s * hr * 0.82, hr * 0.62, s * hr * 0.42);
      ctx.stroke();
    }

    // 两侧颚的獠牙，朝正前伸
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(hr * 0.48, s * hr * 0.50);
      ctx.lineTo(hr * 1.02, s * hr * 0.32);
      ctx.lineTo(hr * 0.52, s * hr * 0.12);
      ctx.closePath();
      ctx.fillStyle = '#FFFDF0';
      ctx.fill();
      ctx.strokeStyle = 'rgba(30,50,40,0.4)';
      ctx.lineWidth = 2;
      ctx.stroke();
    }

    // 嘴缝
    ctx.beginPath();
    ctx.moveTo(hr * 0.58, 0);
    ctx.lineTo(hr * 0.99, 0);
    ctx.strokeStyle = 'rgba(20,8,6,0.6)';
    ctx.lineWidth = 3;
    ctx.stroke();
  },

  /** 尖刺：两侧各三根棘刺往后扎，眼眶是黑色细缝 */
  spike(ctx, hr, t, color) {
    // 先画刺，让根部被头部盖住
    for (const s of [-1, 1]) {
      for (let i = 0; i < 3; i++) {
        const bx = hr * (0.34 - i * 0.44);
        const by = s * hr * 0.70;
        const len = hr * (0.80 - i * 0.12);
        horn(ctx, bx, by, len, s * 2.18, hr * 0.20, shade(color, -0.32));
      }
    }

    headShape(ctx, hr, color, { ry: 0.92 });

    // 黑色眼缝 + 亮瞳
    for (const s of [-1, 1]) {
      ctx.save();
      ctx.translate(hr * 0.30, s * hr * 0.42);
      ctx.rotate(s * 0.30);
      ctx.beginPath();
      ctx.ellipse(0, 0, hr * 0.30, hr * 0.15, 0, 0, TAU);
      ctx.fillStyle = '#120806';
      ctx.fill();
      ctx.beginPath();
      ctx.ellipse(hr * 0.02, 0, hr * 0.17, hr * 0.07, 0, 0, TAU);
      ctx.fillStyle = '#FF8A4D';
      ctx.fill();
      ctx.beginPath();
      ctx.ellipse(hr * 0.02, 0, hr * 0.06, hr * 0.07, 0, 0, TAU);
      ctx.fillStyle = '#1A0A06';
      ctx.fill();
      ctx.restore();
    }

    // 上下颚交错锯齿牙
    ctx.fillStyle = '#FFF8E6';
    for (const s of [-1, 1]) {
      for (let i = 0; i < 3; i++) {
        const x0 = hr * (0.54 + i * 0.18);
        const w = hr * 0.13;
        ctx.beginPath();
        if (s > 0) {
          ctx.moveTo(x0, hr * 0.46);
          ctx.lineTo(x0 + w, hr * 0.46);
          ctx.lineTo(x0 + w * 0.5, hr * 0.16);
        } else {
          ctx.moveTo(x0, -hr * 0.46);
          ctx.lineTo(x0 + w, -hr * 0.46);
          ctx.lineTo(x0 + w * 0.5, -hr * 0.16);
        }
        ctx.closePath();
        ctx.fill();
      }
    }

    // 嘴缝
    ctx.beginPath();
    ctx.moveTo(hr * 0.56, 0);
    ctx.lineTo(hr * 1.02, 0);
    ctx.strokeStyle = 'rgba(20,8,6,0.55)';
    ctx.lineWidth = 3;
    ctx.stroke();
  },

  /** 骨面：整颗头是白骨，黑洞眼窝 + 鼻洞 + 一道斜疤 */
  skull(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // 白骨面具
    ctx.beginPath();
    ctx.moveTo(hr * 1.08, 0);
    ctx.bezierCurveTo(hr * 1.06, -hr * 0.88, hr * 0.24, -hr * 1.12, -hr * 0.42, -hr * 0.96);
    ctx.bezierCurveTo(-hr * 1.06, -hr * 0.82, -hr * 1.14, -hr * 0.24, -hr * 1.12, 0);
    ctx.bezierCurveTo(-hr * 1.14, hr * 0.24, -hr * 1.06, hr * 0.82, -hr * 0.42, hr * 0.96);
    ctx.bezierCurveTo(hr * 0.24, hr * 1.12, hr * 1.06, hr * 0.88, hr * 1.08, 0);
    ctx.closePath();
    ctx.fillStyle = '#F2EEE0';
    ctx.fill();
    ctx.strokeStyle = 'rgba(40,35,30,0.5)';
    ctx.lineWidth = 3.5;
    ctx.stroke();

    // 骨缝
    ctx.strokeStyle = 'rgba(120,110,95,0.55)';
    ctx.lineWidth = 2.5;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(-hr * 0.12, -hr * 0.34);
    ctx.lineTo(-hr * 0.38, -hr * 0.90);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(-hr * 0.12, hr * 0.34);
    ctx.lineTo(-hr * 0.38, hr * 0.90);
    ctx.stroke();

    // 黑洞眼窝 + 一点红光
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.ellipse(hr * 0.28, s * hr * 0.46, hr * 0.30, hr * 0.32, 0, 0, TAU);
      ctx.fillStyle = '#0A0A0C';
      ctx.fill();
      ctx.beginPath();
      ctx.arc(hr * 0.34, s * hr * 0.46, hr * 0.08, 0, TAU);
      ctx.fillStyle = 'rgba(255,60,50,0.9)';
      ctx.fill();
    }

    // 鼻洞：前端一个倒三角
    ctx.beginPath();
    ctx.moveTo(hr * 0.84, -hr * 0.13);
    ctx.lineTo(hr * 1.00, 0);
    ctx.lineTo(hr * 0.84, hr * 0.13);
    ctx.closePath();
    ctx.fillStyle = '#14100F';
    ctx.fill();

    // 两侧颚的牙
    for (const s of [-1, 1]) {
      for (let i = 0; i < 3; i++) {
        roundRect(ctx, hr * (0.46 + i * 0.18), s * hr * 0.56 - hr * 0.09, hr * 0.14, hr * 0.20, hr * 0.03);
        ctx.fillStyle = '#FFFDF0';
        ctx.fill();
        ctx.strokeStyle = 'rgba(80,70,60,0.5)';
        ctx.lineWidth = 1.5;
        ctx.stroke();
      }
    }

    // 一道暗红斜疤
    ctx.strokeStyle = 'rgba(180,40,40,0.75)';
    ctx.lineWidth = 3;
    ctx.beginPath();
    ctx.moveTo(hr * 0.08, -hr * 0.84);
    ctx.lineTo(hr * 0.58, hr * 0.22);
    ctx.stroke();
  },

  /** 恶魔：双角往后弯 + 发光红瞳 + 血口交错獠牙 */
  demon(ctx, hr, t, color) {
    // 双角
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(-hr * 0.02, s * hr * 0.58);
      ctx.quadraticCurveTo(-hr * 0.64, s * hr * 1.06, -hr * 1.34, s * hr * 0.72);
      ctx.quadraticCurveTo(-hr * 0.66, s * hr * 0.68, -hr * 0.06, s * hr * 0.30);
      ctx.closePath();
      ctx.fillStyle = '#2A0A10';
      ctx.fill();
      ctx.strokeStyle = 'rgba(255,120,80,0.55)';
      ctx.lineWidth = 2;
      ctx.stroke();
    }

    // 身体颜色压暗，才凶得起来（其余造型保持本色）
    headShape(ctx, hr, shade(color, -0.38), { rx: 1.02, ry: 0.96 });

    // 发光红瞳
    for (const s of [-1, 1]) {
      const ex = hr * 0.40;
      const ey = s * hr * 0.44;
      const pulse = 0.85 + 0.15 * Math.sin(t * 3.4);
      ctx.save();
      ctx.globalCompositeOperation = 'lighter';
      const g = ctx.createRadialGradient(ex, ey, 0, ex, ey, hr * 0.40 * pulse);
      g.addColorStop(0, 'rgba(255,90,60,0.95)');
      g.addColorStop(1, 'rgba(255,40,20,0)');
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(ex, ey, hr * 0.40 * pulse, 0, TAU);
      ctx.fill();
      ctx.restore();

      ctx.beginPath();
      ctx.ellipse(ex, ey, hr * 0.10, hr * 0.20, 0, 0, TAU);
      ctx.fillStyle = '#FFF0C0';
      ctx.fill();
    }

    // 眉
    ctx.strokeStyle = '#1A0A08';
    ctx.lineWidth = hr * 0.13;
    ctx.lineCap = 'round';
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(hr * 0.08, s * hr * 0.84);
      ctx.quadraticCurveTo(hr * 0.44, s * hr * 0.74, hr * 0.58, s * hr * 0.36);
      ctx.stroke();
    }

    // 血口
    ctx.beginPath();
    ctx.moveTo(hr * 0.50, -hr * 0.52);
    ctx.quadraticCurveTo(hr * 1.18, 0, hr * 0.50, hr * 0.52);
    ctx.closePath();
    ctx.fillStyle = '#4A0710';
    ctx.fill();
    ctx.strokeStyle = 'rgba(20,5,5,0.8)';
    ctx.lineWidth = 3;
    ctx.stroke();

    // 交错獠牙
    ctx.fillStyle = '#FFF6DC';
    for (const s of [-1, 1]) {
      for (let i = 0; i < 2; i++) {
        const x0 = hr * (0.60 + i * 0.22);
        ctx.beginPath();
        ctx.moveTo(x0, s * hr * 0.46);
        ctx.lineTo(x0 + hr * 0.16, s * hr * 0.36);
        ctx.lineTo(x0 + hr * 0.02, s * hr * 0.20);
        ctx.closePath();
        ctx.fill();
      }
    }
  },

  // ============================================================
  // 第 2 批（用户保留 5 款后重新设计的 12 个）
  // 设计取向：头保持一个完整干净的体块，五官都在头内，
  // 不靠「眼球凸出头外 / 满嘴獠牙 / 头上长刺」这些手段。
  // ============================================================

  /** 震惊：瞳孔缩成小点，嘴张成 O 型，眉毛挑到最高 */
  shocked(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // 大眼白 + 极小瞳孔
    for (const s of [-1, 1]) {
      drawEye(ctx, hr * 0.30, s * hr * 0.42, hr * 0.33, hr * 0.34, 0,
        hr * 0.05, 0, hr * 0.07, hr * 0.08);
    }

    // 高挑眉（挂在眼睛外侧，不能被眼盖住）
    ctx.strokeStyle = '#16281C';
    ctx.lineWidth = 5;
    ctx.lineCap = 'round';
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(hr * 0.06, s * hr * 0.80);
      ctx.quadraticCurveTo(hr * 0.28, s * hr * 0.99, hr * 0.50, s * hr * 0.80);
      ctx.stroke();
    }

    // O 型嘴
    ctx.beginPath();
    ctx.ellipse(hr * 0.88, 0, hr * 0.15, hr * 0.18, 0, 0, TAU);
    ctx.fillStyle = '#3B0F22';
    ctx.fill();
    ctx.strokeStyle = 'rgba(12,40,25,0.8)';
    ctx.lineWidth = 3;
    ctx.stroke();
  },

  /** 困倦：上眼皮压掉半只眼，打哈欠，挂着黑眼圈 */
  sleepy(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    for (const s of [-1, 1]) {
      const ex = hr * 0.30;
      const ey = s * hr * 0.42;

      // 完整眼白
      ctx.beginPath();
      ctx.ellipse(ex, ey, hr * 0.34, hr * 0.32, 0, 0, TAU);
      ctx.fillStyle = '#FFFFFF';
      ctx.fill();
      ctx.strokeStyle = 'rgba(10,30,20,0.45)';
      ctx.lineWidth = 2.5;
      ctx.stroke();

      // 瞳孔偏下
      ctx.beginPath();
      ctx.ellipse(ex + hr * 0.04, ey + hr * 0.14, hr * 0.11, hr * 0.12, 0, 0, TAU);
      ctx.fillStyle = '#101A16';
      ctx.fill();

      // 上眼皮：用「上半月」盖住眼睛上半，颜色比头略深，看起来才是眼睑
      ctx.beginPath();
      ctx.ellipse(ex, ey, hr * 0.34, hr * 0.32, 0, Math.PI, TAU);
      ctx.closePath();
      ctx.fillStyle = shade(color, -0.22);
      ctx.fill();
      ctx.strokeStyle = 'rgba(10,35,22,0.55)';
      ctx.lineWidth = 2.5;
      ctx.stroke();

      // 黑眼圈
      ctx.beginPath();
      ctx.ellipse(ex, ey + hr * 0.30, hr * 0.26, hr * 0.10, 0, 0, TAU);
      ctx.fillStyle = 'rgba(40,25,60,0.30)';
      ctx.fill();
    }

    // 打哈欠的嘴：正前方一个纵向大开口，带一圈内唇
    ctx.beginPath();
    ctx.ellipse(hr * 0.86, 0, hr * 0.17, hr * 0.28, 0, 0, TAU);
    ctx.fillStyle = '#4A0E22';
    ctx.fill();
    ctx.strokeStyle = 'rgba(12,40,25,0.85)';
    ctx.lineWidth = 3;
    ctx.stroke();
    ctx.beginPath();
    ctx.ellipse(hr * 0.88, 0, hr * 0.09, hr * 0.15, 0, 0, TAU);
    ctx.fillStyle = '#8C2A44';
    ctx.fill();
  },

  /** 独眼海盗：一只眼罩 + 一道小疤 + 咧嘴笑 */
  pirate(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    const ex = hr * 0.32;

    // 眼罩的带子绕过脑后
    ctx.beginPath();
    ctx.moveTo(ex, -hr * 0.28);
    ctx.quadraticCurveTo(-hr * 0.25, -hr * 1.06, -hr * 1.02, -hr * 0.58);
    ctx.strokeStyle = '#141018';
    ctx.lineWidth = hr * 0.15;
    ctx.lineCap = 'round';
    ctx.stroke();

    // 眼罩
    ctx.beginPath();
    ctx.ellipse(ex, -hr * 0.46, hr * 0.36, hr * 0.31, 0, 0, TAU);
    ctx.fillStyle = '#141018';
    ctx.fill();
    ctx.strokeStyle = 'rgba(0,0,0,0.5)';
    ctx.lineWidth = 2;
    ctx.stroke();

    // 露出的一只眼
    drawEye(ctx, ex, hr * 0.46, hr * 0.34, hr * 0.36, 0,
      hr * 0.10, 0, hr * 0.13, hr * 0.14);

    // 眼下的疤
    ctx.strokeStyle = 'rgba(200,70,70,0.8)';
    ctx.lineWidth = 3;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(hr * 0.06, hr * 0.88);
    ctx.lineTo(hr * 0.32, hr * 0.68);
    ctx.stroke();

    // 咧嘴
    ctx.beginPath();
    ctx.moveTo(hr * 0.58, -hr * 0.34);
    ctx.quadraticCurveTo(hr * 1.08, 0, hr * 0.54, hr * 0.40);
    ctx.strokeStyle = 'rgba(12,40,25,0.85)';
    ctx.lineWidth = 4.5;
    ctx.stroke();
  },

  /** 晕眩：X X 眼 + 波浪嘴 + 重腮红 */
  dizzy(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // 腮红
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.ellipse(hr * 0.02, s * hr * 0.84, hr * 0.20, hr * 0.12, 0, 0, TAU);
      ctx.fillStyle = 'rgba(255,110,150,0.38)';
      ctx.fill();
    }

    // X 眼
    ctx.strokeStyle = '#16281C';
    ctx.lineWidth = hr * 0.11;
    ctx.lineCap = 'round';
    for (const s of [-1, 1]) {
      const ex = hr * 0.32;
      const ey = s * hr * 0.46;
      const d = hr * 0.23;
      ctx.beginPath();
      ctx.moveTo(ex - d, ey - d);
      ctx.lineTo(ex + d, ey + d);
      ctx.moveTo(ex - d, ey + d);
      ctx.lineTo(ex + d, ey - d);
      ctx.stroke();
    }

    // 波浪嘴
    ctx.beginPath();
    ctx.moveTo(hr * 0.60, hr * 0.04);
    ctx.quadraticCurveTo(hr * 0.74, -hr * 0.18, hr * 0.86, hr * 0.04);
    ctx.quadraticCurveTo(hr * 0.98, hr * 0.26, hr * 1.10, hr * 0.02);
    ctx.strokeStyle = 'rgba(12,45,30,0.85)';
    ctx.lineWidth = 4;
    ctx.stroke();
  },

  /** 像素：整个头由方块拼成，边缘用深色格做描边 */
  pixel(ctx, hr, t, color) {
    const px = hr * 0.165;      // 一个像素格
    const dark = shade(color, -0.42);
    const ox = hr * 0.06;

    // 按椭圆范围逐格填方块，越靠边越暗
    for (let gy = -6; gy <= 6; gy++) {
      for (let gx = -6; gx <= 6; gx++) {
        const cx = ox + gx * px;
        const cy = gy * px;
        const d = Math.pow(cx / (hr * 1.02), 2) + Math.pow(cy / (hr * 0.98), 2);
        if (d > 1) continue;
        ctx.fillStyle = d > 0.55 ? dark : color;
        ctx.fillRect(cx - px * 0.52, cy - px * 0.52, px * 1.04, px * 1.04);
      }
    }

    // 方块眼：2×2 白 + 1×1 黑，中心对齐到像素网格（第 2 列 / 上下各 2 行）
    for (const s of [-1, 1]) {
      const bx = ox + px * 2;
      const by = s * px * 2;
      ctx.fillStyle = '#FFFFFF';
      ctx.fillRect(bx - px, by - px, px * 2, px * 2);
      ctx.fillStyle = '#0B1013';
      ctx.fillRect(bx, by, px, px);
    }

    // 嘴：中线上两格宽的深色块，放在眼睛前面
    ctx.fillStyle = '#0B1013';
    ctx.fillRect(ox + px * 3.5, -px * 0.5, px * 2, px * 1.02);
  },

  /** 霓虹：只画发光轮廓，内部压暗，像电子宠物 */
  neon(ctx, hr, t, color) {
    const pulse = 0.78 + 0.22 * Math.sin(t * 3);

    // 暗底 + 三层辉光描边
    ctx.save();
    ctx.beginPath();
    ctx.ellipse(hr * 0.06, 0, hr * 1.04, hr * 0.98, 0, 0, TAU);
    ctx.fillStyle = 'rgba(8,12,24,0.92)';
    ctx.fill();
    ctx.globalCompositeOperation = 'lighter';
    for (const [w, a] of [[16, 0.09], [8, 0.20], [2.5, 0.95]]) {
      ctx.strokeStyle = hexA(color, a * pulse);
      ctx.lineWidth = w;
      ctx.stroke();
    }
    ctx.restore();

    // 发光眼
    ctx.save();
    ctx.globalCompositeOperation = 'lighter';
    for (const s of [-1, 1]) {
      const ex = hr * 0.34;
      const ey = s * hr * 0.44;
      const g = ctx.createRadialGradient(ex, ey, 0, ex, ey, hr * 0.34);
      g.addColorStop(0, 'rgba(255,255,255,0.95)');
      g.addColorStop(0.35, hexA(color, 0.85));
      g.addColorStop(1, hexA(color, 0));
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(ex, ey, hr * 0.34, 0, TAU);
      ctx.fill();
    }

    // 发光嘴线
    ctx.strokeStyle = hexA(color, 0.95);
    ctx.lineWidth = 3;
    ctx.lineJoin = 'round';
    ctx.shadowColor = color;
    ctx.shadowBlur = 14;
    ctx.beginPath();
    ctx.moveTo(hr * 0.72, -hr * 0.20);
    ctx.lineTo(hr * 0.98, 0);
    ctx.lineTo(hr * 0.72, hr * 0.20);
    ctx.stroke();
    ctx.restore();
  },

  /** 方头：圆角方脑袋 + 两只小圆眼 + 一字嘴，极简 */
  block(ctx, hr, t, color) {
    // 方头
    roundRect(ctx, -hr * 0.98, -hr * 0.92, hr * 2.10, hr * 1.84, hr * 0.46);
    ctx.fillStyle = color;
    ctx.fill();
    ctx.strokeStyle = 'rgba(6,20,14,0.5)';
    ctx.lineWidth = 3.5;
    ctx.stroke();

    // 上半部一块亮面
    ctx.save();
    roundRect(ctx, -hr * 0.98, -hr * 0.92, hr * 2.10, hr * 1.84, hr * 0.46);
    ctx.clip();
    ctx.fillStyle = 'rgba(255,255,255,0.14)';
    ctx.fillRect(-hr, -hr, hr * 2.2, hr * 0.72);
    ctx.restore();

    // 小圆眼
    for (const s of [-1, 1]) {
      drawEye(ctx, hr * 0.30, s * hr * 0.44, hr * 0.26, hr * 0.28, 0,
        hr * 0.08, 0, hr * 0.11, hr * 0.12);
    }

    // 一字嘴
    ctx.beginPath();
    ctx.moveTo(hr * 0.62, 0);
    ctx.lineTo(hr * 0.96, 0);
    ctx.strokeStyle = 'rgba(12,40,25,0.8)';
    ctx.lineWidth = 4;
    ctx.lineCap = 'round';
    ctx.stroke();
  },

  /** 剪影：整颗头只剩黑影 + 两点发光白眼，远看最认得出 */
  shadow(ctx, hr, t, color) {
    // 黑影
    ctx.beginPath();
    ctx.ellipse(hr * 0.06, 0, hr * 1.04, hr * 0.99, 0, 0, TAU);
    ctx.fillStyle = '#080B14';
    ctx.fill();
    ctx.strokeStyle = hexA(color, 0.55);
    ctx.lineWidth = 2.5;
    ctx.stroke();

    // 眼部辉光
    ctx.save();
    ctx.globalCompositeOperation = 'lighter';
    for (const s of [-1, 1]) {
      const ex = hr * 0.34;
      const ey = s * hr * 0.44;
      const g = ctx.createRadialGradient(ex, ey, 0, ex, ey, hr * 0.32);
      g.addColorStop(0, 'rgba(255,255,255,0.95)');
      g.addColorStop(0.4, hexA(color, 0.65));
      g.addColorStop(1, hexA(color, 0));
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(ex, ey, hr * 0.32, 0, TAU);
      ctx.fill();
    }
    ctx.restore();

    // 眼心
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.arc(hr * 0.34, s * hr * 0.44, hr * 0.11, 0, TAU);
      ctx.fillStyle = '#FFFFFF';
      ctx.fill();
    }
  },

  /** 阴险：一只眼竖瞳、一只眯成线，眉一低一高，嘴角单边翘 */
  sinister(ctx, hr, t, color) {
    headShape(ctx, hr, color);

    // 上侧：斜置竖瞳
    ctx.save();
    ctx.translate(hr * 0.34, -hr * 0.44);
    ctx.rotate(-0.20);
    ctx.beginPath();
    ctx.ellipse(0, 0, hr * 0.28, hr * 0.22, 0, 0, TAU);
    ctx.fillStyle = '#FFF6D8';
    ctx.fill();
    ctx.strokeStyle = 'rgba(20,10,8,0.55)';
    ctx.lineWidth = 2.5;
    ctx.stroke();
    ctx.beginPath();
    ctx.ellipse(hr * 0.03, 0, hr * 0.06, hr * 0.18, 0, 0, TAU);
    ctx.fillStyle = '#120806';
    ctx.fill();
    ctx.restore();

    // 下侧：眯成一条弧线，这是「坏」的来源
    ctx.beginPath();
    ctx.moveTo(hr * 0.10, hr * 0.46);
    ctx.quadraticCurveTo(hr * 0.34, hr * 0.32, hr * 0.58, hr * 0.44);
    ctx.strokeStyle = '#25180F';
    ctx.lineWidth = hr * 0.09;
    ctx.lineCap = 'round';
    ctx.stroke();

    // 眉毛：上侧压低贴着眼，下侧抬高
    ctx.strokeStyle = '#25180F';
    ctx.lineWidth = hr * 0.11;
    ctx.beginPath();
    ctx.moveTo(-hr * 0.02, -hr * 0.86);
    ctx.quadraticCurveTo(hr * 0.34, -hr * 0.66, hr * 0.52, -hr * 0.44);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(hr * 0.02, hr * 0.60);
    ctx.quadraticCurveTo(hr * 0.26, hr * 0.88, hr * 0.48, hr * 0.68);
    ctx.stroke();

    // 单边翘嘴
    ctx.beginPath();
    ctx.moveTo(hr * 0.48, hr * 0.14);
    ctx.quadraticCurveTo(hr * 0.82, hr * 0.18, hr * 0.94, -hr * 0.20);
    ctx.strokeStyle = 'rgba(12,40,25,0.9)';
    ctx.lineWidth = 4.5;
    ctx.stroke();
  },

  /** 冷面：两条横缝眼 + 直线嘴 + 面板接缝和螺丝，像台机器 */
  cold(ctx, hr, t, color) {
    const steel = '#8E9CB4';
    headShape(ctx, hr, steel);

    // 面板接缝：把后半颗头切成「机壳」
    ctx.strokeStyle = 'rgba(38,50,68,0.45)';
    ctx.lineWidth = 2.5;
    ctx.beginPath();
    ctx.arc(hr * 0.06, 0, hr * 0.62, -1.35, 1.35);
    ctx.stroke();
    ctx.beginPath();
    ctx.arc(hr * 0.06, 0, hr * 0.86, 2.5, 3.78);
    ctx.stroke();

    // 三颗螺丝
    for (const [sx, sy] of [[-0.55, -0.55], [-0.55, 0.55], [-0.15, 0]]) {
      ctx.beginPath();
      ctx.arc(hr * sx, hr * sy, hr * 0.07, 0, TAU);
      ctx.fillStyle = '#65748C';
      ctx.fill();
      ctx.strokeStyle = 'rgba(30,40,56,0.6)';
      ctx.lineWidth = 1.5;
      ctx.stroke();
    }

    // 横缝眼，前半段有一点冷光
    for (const s of [-1, 1]) {
      ctx.lineCap = 'butt';
      ctx.strokeStyle = '#141A24';
      ctx.lineWidth = hr * 0.10;
      ctx.beginPath();
      ctx.moveTo(hr * 0.10, s * hr * 0.46);
      ctx.lineTo(hr * 0.56, s * hr * 0.46);
      ctx.stroke();

      ctx.strokeStyle = hexA(color, 0.9);
      ctx.lineWidth = hr * 0.05;
      ctx.beginPath();
      ctx.moveTo(hr * 0.30, s * hr * 0.46);
      ctx.lineTo(hr * 0.56, s * hr * 0.46);
      ctx.stroke();
    }

    // 直线嘴
    ctx.strokeStyle = '#141A24';
    ctx.lineWidth = 3.5;
    ctx.beginPath();
    ctx.moveTo(hr * 0.64, 0);
    ctx.lineTo(hr * 0.98, 0);
    ctx.stroke();

    // 几道扫描线
    ctx.save();
    ctx.beginPath();
    ctx.ellipse(hr * 0.06, 0, hr * 1.04, hr * 0.98, 0, 0, TAU);
    ctx.clip();
    ctx.strokeStyle = 'rgba(255,255,255,0.10)';
    ctx.lineWidth = 2;
    for (let i = 0; i < 3; i++) {
      const y = -hr * (0.22 + i * 0.30);
      ctx.beginPath();
      ctx.moveTo(-hr, y);
      ctx.lineTo(hr, y);
      ctx.stroke();
    }
    ctx.restore();
  },

  /** 疫医：前端一根长喙 + 两片圆镜片，古典又阴森 */
  plague(ctx, hr, t, color) {
    headShape(ctx, hr, color, { rx: 0.92, ry: 1.02 });

    // 长喙（压得很深，和头部拉开对比）
    ctx.beginPath();
    ctx.moveTo(hr * 0.52, -hr * 0.42);
    ctx.quadraticCurveTo(hr * 1.58, -hr * 0.18, hr * 1.88, 0);
    ctx.quadraticCurveTo(hr * 1.58, hr * 0.18, hr * 0.52, hr * 0.42);
    ctx.closePath();
    ctx.fillStyle = '#241812';
    ctx.fill();
    ctx.strokeStyle = 'rgba(8,6,4,0.8)';
    ctx.lineWidth = 3;
    ctx.stroke();

    // 喙上的一道高光
    ctx.beginPath();
    ctx.moveTo(hr * 0.70, -hr * 0.22);
    ctx.quadraticCurveTo(hr * 1.36, -hr * 0.12, hr * 1.62, -hr * 0.02);
    ctx.strokeStyle = 'rgba(255,255,255,0.18)';
    ctx.lineWidth = 3;
    ctx.stroke();

    // 喙上的缝
    ctx.beginPath();
    ctx.moveTo(hr * 0.68, 0);
    ctx.lineTo(hr * 1.84, 0);
    ctx.strokeStyle = 'rgba(0,0,0,0.4)';
    ctx.lineWidth = 2;
    ctx.stroke();

    // 圆镜片眼
    for (const s of [-1, 1]) {
      const ex = hr * 0.18;
      const ey = s * hr * 0.56;
      ctx.beginPath();
      ctx.arc(ex, ey, hr * 0.30, 0, TAU);
      ctx.fillStyle = 'rgba(190,240,255,0.86)';
      ctx.fill();
      ctx.strokeStyle = '#231A14';
      ctx.lineWidth = 4;
      ctx.stroke();
      ctx.beginPath();
      ctx.arc(ex - hr * 0.09, ey - hr * 0.09, hr * 0.09, 0, TAU);
      ctx.fillStyle = 'rgba(255,255,255,0.9)';
      ctx.fill();
    }
  },

  /** 眼镜蛇：头后张开扇形兜帽 + 竖瞳 + 吐信，俯视角天然适合 */
  cobra(ctx, hr, t, color) {
    // 兜帽：向头后方张开的两片扇形（先画，头压在上面）
    ctx.beginPath();
    ctx.moveTo(hr * 0.30, -hr * 0.28);
    ctx.bezierCurveTo(-hr * 0.32, -hr * 1.92, -hr * 1.88, -hr * 1.52, -hr * 1.72, -hr * 0.28);
    ctx.bezierCurveTo(-hr * 1.36, -hr * 0.04, -hr * 0.60, -hr * 0.10, hr * 0.20, -hr * 0.06);
    ctx.closePath();
    ctx.fillStyle = shade(color, -0.16);
    ctx.fill();
    ctx.strokeStyle = 'rgba(6,20,14,0.45)';
    ctx.lineWidth = 3;
    ctx.stroke();

    // 兜帽下半
    ctx.beginPath();
    ctx.moveTo(hr * 0.30, hr * 0.28);
    ctx.bezierCurveTo(-hr * 0.32, hr * 1.92, -hr * 1.88, hr * 1.52, -hr * 1.72, hr * 0.28);
    ctx.bezierCurveTo(-hr * 1.36, hr * 0.04, -hr * 0.60, hr * 0.10, hr * 0.20, hr * 0.06);
    ctx.closePath();
    ctx.fill();
    ctx.stroke();

    // 兜帽纹路
    ctx.strokeStyle = 'rgba(255,255,255,0.18)';
    ctx.lineWidth = 2.5;
    for (const s of [-1, 1]) {
      for (let i = 0; i < 2; i++) {
        ctx.beginPath();
        ctx.moveTo(-hr * 0.10, s * hr * (0.42 + i * 0.30));
        ctx.quadraticCurveTo(-hr * 0.92, s * hr * (0.92 + i * 0.22), -hr * 1.56, s * hr * (0.56 + i * 0.16));
        ctx.stroke();
      }
    }

    // 头
    headShape(ctx, hr, color, { rx: 0.96, ry: 0.86, ox: 0.10 });

    // 斜置竖瞳
    for (const s of [-1, 1]) {
      ctx.save();
      ctx.translate(hr * 0.34, s * hr * 0.40);
      ctx.rotate(s * 0.26);
      ctx.beginPath();
      ctx.ellipse(0, 0, hr * 0.28, hr * 0.19, 0, 0, TAU);
      ctx.fillStyle = '#FFF6D8';
      ctx.fill();
      ctx.strokeStyle = 'rgba(20,10,8,0.6)';
      ctx.lineWidth = 2.5;
      ctx.stroke();
      ctx.beginPath();
      ctx.ellipse(hr * 0.03, 0, hr * 0.06, hr * 0.16, 0, 0, TAU);
      ctx.fillStyle = '#0E0604';
      ctx.fill();
      ctx.restore();
    }

    // 前端分叉的信子
    const et = (Math.sin(t * 2.4) + 1) / 2;
    const len = hr * (0.32 + et * 0.42);
    ctx.strokeStyle = '#FF3D6E';
    ctx.lineWidth = 4;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(hr * 0.96, 0);
    ctx.lineTo(hr * 0.96 + len, 0);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(hr * 0.96 + len, 0);
    ctx.lineTo(hr * 0.96 + len * 1.35, -len * 0.30);
    ctx.moveTo(hr * 0.96 + len, 0);
    ctx.lineTo(hr * 0.96 + len * 1.35, len * 0.30);
    ctx.stroke();
  },

  // ---------------- 第 3 批：角色化 ----------------
  // 这批不再是"表情包"，而是认得出出处的角色：小丑 / 三眼 / 机器人 / 阿图 / 奥特曼。
  // 共同做法是给头一个"非蛇"的体块（炸毛、方壳、银盔），靠剪影就能认出来。
  // 静态造型确认后，这 5 个各加了一个简约动效（见各函数内注释）。

  /**
   * 马戏团小丑
   * 识别点压到三个：① 左半（额头/后脑）的彩色卷发 ② 右半白脸 ③ 白脸最右端一颗红鼻。
   * 按 2026-11-12 的反馈调整：去掉嘴、红鼻右移到基本贴住圆周、两只眼放大、
   * 卷发球允许轻微溢出圆周（约 8%）但仍是一圈卷，不能变回爆炸头。
   * 白脸只占右半，左半全部留给头发，这样不会又看成「秃顶」。
   */
  // ==========================================================
  // 第 3 / 4 / 5 批：按「正面朝右」的新坐标重画的静态简约版
  // ----------------------------------------------------------
  // 约定（用户 2026-11-12 明确）：
  //   +x（画面右）＝脸的下方：下巴、嘴
  //   −x（画面左）＝脸的上方：额头、发际线、后脑（蛇身从这里伸出去）
  //   ±y（画面上下）＝脸的左右两侧，两只眼沿这条轴对称
  //   所以五官沿 x 轴「从右到左」读：嘴 → 鼻 → 眼 → 眉 → 发际线。
  // 这一版刻意只用大色块和 1~2 个标志特征，缩小到游戏内 50px 也能猜。
  // 静态图确认后，第 3 批 5 个角色已各自加上简约动效（统一 2 秒周期、相位错开）；
  // 第 4/5 批仍完全不驱动 t，保持静态。用 ?motion=1 可以把动效按时刻摊成分镜图。
  // ==========================================================

  /** 马戏团小丑：左半彩色卷发（额头/后脑），右半白脸，红鼻贴最右侧边缘，无嘴 */
  clown(ctx, hr, t, color) {
    // 暗红底盘：卷发球之间露底时不会透出格子背景
    solidHead(ctx, hr, { fill: '#7A2440' });
    const PUF = ['#FF4D6D', '#FFC23F', '#5BC8FF', '#4DEFA8', '#B06BFF', '#FF8A4D'];
    /** 一颗卷发球：a = 角度，rr = 球心半径，rad = 球半径（单位都是 hr） */
    const curl = (a, rr, rad, ci) => {
      ctx.beginPath();
      ctx.arc(Math.cos(a) * rr * hr, Math.sin(a) * rr * hr, rad * hr, 0, TAU);
      ctx.fillStyle = ci === 'self' ? color : PUF[ci % PUF.length];
      ctx.fill();
      ctx.strokeStyle = 'rgba(12,18,28,0.28)';
      ctx.lineWidth = 2;
      ctx.stroke();
    };
    // 外圈 9 颗撑剪影：球心 0.82 + 球半径 0.26 = 1.08hr，
    // 卷儿只比蛇头圆鼓出 8%（约 4~5px @hr=58），既能看出卷发又不喧宾夺主
    for (let i = 0; i < 9; i++) {
      const a = Math.PI + (i - 4) * 0.35;
      curl(a, 0.82, 0.26, i === 4 ? 'self' : i);
    }
    // 内圈 5 颗只负责填额头、把发际线打成波浪，全部留在圆内
    for (let i = 0; i < 5; i++) {
      const a = Math.PI + (i - 2) * 0.52;
      curl(a, 0.44, 0.26, i + 2);
    }

    // 白脸只占右半（从发际线 x=-0.05 一路到下巴），左半全部是头发
    band(ctx, hr, -0.05, 1.10, '#FFF7EC');
    outlineHead(ctx, hr);

    // 两只眼放大：眼白 0.23×0.21hr，缩到游戏内 50px 也还能看出一对大眼
    pairEyes(ctx, hr, { x: 0.16, y: 0.43, rx: 0.23, ry: 0.21 });
    // 红鼻头挪到脸的最右端：中心 0.80hr + 半径 0.18hr = 0.98hr，基本贴合圆周；
    // 嘴已去掉，这颗红鼻就是整张脸最右的识别点。
    // 动效：「红鼻呼吸」—— 半径固定不动（贴边是用户定过的），只让外圈光晕
    // 和鼻头亮度一起胀缩，像马戏团那颗会亮的小丑鼻。
    const puff = wave(t, 0);
    const lit = 0.5 + 0.5 * puff;
    ctx.beginPath();
    ctx.arc(hr * 0.80, 0, hr * (0.18 + 0.11 * lit), 0, TAU);
    ctx.fillStyle = `rgba(255,70,90,${(0.08 + 0.26 * lit).toFixed(3)})`;
    ctx.fill();
    ctx.beginPath();
    ctx.arc(hr * 0.80, 0, hr * 0.18, 0, TAU);
    ctx.fillStyle = shade('#FF3348', 0.08 + 0.30 * lit);
    ctx.fill();
    ctx.strokeStyle = 'rgba(90,10,24,0.5)'; ctx.lineWidth = 2; ctx.stroke();
  },

  /** 三眼（玩具总动员三眼仔）：亮绿塑料头 + 三只等大白眼；三眼整体旋转 90°，在正脸上横排 */
  trieye(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#8FD24C' });
    // 左上一块镜面高光，做出硬塑料玩具的质感。
    // 高光代表画面里的固定光源，只转眼睛排列、不跟着头一起转。
    ctx.beginPath();
    ctx.ellipse(-hr * 0.40, -hr * 0.52, hr * 0.28, hr * 0.14, -0.5, 0, TAU);
    ctx.fillStyle = 'rgba(255,255,255,0.32)';
    ctx.fill();
    // 三只等大圆眼整体旋转 90°：从沿 x 轴等距排改成沿 y 轴等距排。
    // 按俯视坐标，±y 才是角色脸的左右两侧 —— 所以画面上看着是「上下竖排」，
    // 把头转正（正面朝上）后，正是三眼仔脸上那排经典横排三只眼。
    // 瞳孔的偏移也跟着转 90°（+x → +y），保证是整组刚体旋转，而不是重新摆位。
    //
    // 动效：「瞳孔扫视 + 眨眼」—— look 让三只瞳孔一起沿 ±y 左右看（俯视坐标里
    // ±y 才是脸的左右）；每 2 秒走到周期中点时三只眼同步眨一下（半径一起缩）。
    // 眼位、眼色、大小基准全部沿用静态版，静态图上看仍是那只三眼仔。
    const look = 0.09 * wave(t, 0.6);
    const blink = Math.max(0, 1 - Math.abs(phase(t) - 0.5) / 0.12);
    const eyeR = 0.25 * (1 - 0.55 * blink);
    for (const y of [-0.54, 0, 0.54]) {
      ctx.beginPath();
      ctx.arc(0, hr * y, hr * eyeR, 0, TAU);
      ctx.fillStyle = '#FFFFFF';
      ctx.fill();
      ctx.strokeStyle = 'rgba(20,50,20,0.45)'; ctx.lineWidth = 2; ctx.stroke();
      ctx.beginPath();
      ctx.arc(0, hr * (y + 0.07) + hr * look, hr * 0.10 * (1 - 0.55 * blink), 0, TAU);
      ctx.fillStyle = '#15231A';
      ctx.fill();
    }
  },

  /**
   * 机器人：圆形金属头（额头在左）+ 右半亮蓝面板 + 两条 LED 眼 + 后脑天线。
   *
   * 配色原则：游戏底色是 #060D1C 一类的深蓝黑，格子里也是 #0D1421，
   * 头的大面积色块必须保持高亮度，否则玩家在深底上看不清蛇头、容易直接撞上去。
   * 所以这里彻底不用深色面板，改成「亮银额头 + 亮蓝面板 + 一圈白描边」，
   * 深色只字不留；小面积的红色状态灯属于点缀，本身也是亮色。
   * 结构、坐标、识别点全部沿用上一版，只换颜色。
   * 动效两处：两条 LED 眼做扫描灯，后脑的小啾啾天线绕根部左右摆。
   */
  robot(ctx, hr, t, color) {
    // 外轮廓是正圆：不给 headPath 传 square / r，实心、色带、描边三处口径必须一致。
    // 同时把描边换成不透明白色（solidHead 会把 stroke / lw 透传给 outlineHead），
    // 深底上先靠这圈白边把整颗头「框」出来，是最直接的防撞可辨识度。
    solidHead(ctx, hr, { fill: '#E3F0FF', stroke: '#FFFFFF', lw: 4 });
    // 右半面板用明快的亮蓝而不是深色：亮度远高于底板，玩家一眼能定位
    band(ctx, hr, -0.04, 1.02, '#6FA9EE');
    // 额头/面板的分界线：一根亮白竖条，让两块亮色也能分开读，不至于糊成一整片
    ctx.beginPath();
    ctx.moveTo(-hr * 0.04, -hr * 0.96);
    ctx.lineTo(-hr * 0.04, hr * 0.96);
    ctx.strokeStyle = 'rgba(255,255,255,0.85)'; ctx.lineWidth = hr * 0.05;
    ctx.stroke();
    // band 的裁剪会盖掉右半边的描边，最后补一圈白，保证整圆轮廓完整
    outlineHead(ctx, hr, { stroke: '#FFFFFF', lw: 4 });

    // 天线属于「头顶」，只能往左（−x）伸；画在实心头之后才不会被圆头盖掉。
    // 杆子也换亮银，避免深底上出现一截看不见的深色须。
    //
    // 动效：「小啾啾左右摆」—— 整根天线绕根部以 2 秒周期来回摇 ±0.34rad（约 19°），
    // 顶端小球沿弧线在画面上左右晃。这里刻意用 sin(TAU * phase(t)) 而不是 wave()：
    // wave 自带 0.4 初相，t=0 时不会归零，会把静态总览里的天线画歪；
    // 这条曲线在 t=0 严格为 0，静态图仍然保持原来的中性角度。
    // 只在 save/rotate/restore 里改坐标系，杆长、颜色、根部位置一律不动。
    const sway = 0.34 * Math.sin(TAU * phase(t));
    ctx.save();
    ctx.translate(-hr * 0.96, 0);
    ctx.rotate(sway);
    ctx.beginPath();
    ctx.moveTo(0, 0);
    ctx.lineTo(-hr * 0.22, -hr * 0.28);
    ctx.strokeStyle = '#B9D4F2'; ctx.lineWidth = hr * 0.07;
    ctx.lineCap = 'round'; ctx.stroke();
    ctx.beginPath();
    ctx.arc(-hr * 0.22, -hr * 0.28, hr * 0.085, 0, TAU);
    ctx.fillStyle = '#57E0FF'; ctx.fill();
    ctx.restore();

    // 两条青色 LED 眼（沿 ±y 分列 = 脸的左右两侧）。
    // 亮蓝面板上单放青色对比不够，外面先垫一圈白色底衬，1:1 小尺寸也看得清。
    // 动效：「扫描灯」—— 上下两条眼一亮一暗交替（s 决定反相），
    // 亮的那条同时伸长，像扫描光束在两条槽里来回跑；只向白色调亮、
    // 绝不往暗处掉，守住「深底上看得见」这条底线。
    const scan = wave(t, 1.2);
    for (const s of [-1, 1]) {
      const ey = s * hr * 0.40 - hr * 0.08;
      // 白色底槽恒定长度：亮条缩短时露出来的是白底，不会出现深色空档
      roundRect(ctx, hr * 0.14, ey - hr * 0.02, hr * 0.54, hr * 0.20, hr * 0.10);
      ctx.fillStyle = '#FFFFFF'; ctx.fill();
      const lit = 0.5 + 0.5 * s * scan;
      roundRect(ctx, hr * 0.16, ey, hr * (0.26 + 0.24 * lit), hr * 0.16, hr * 0.08);
      ctx.fillStyle = shade('#57E0FF', 0.20 + 0.50 * lit); ctx.fill();
    }
    // 状态灯当嘴：跟 LED 眼反相闪一下，亮红本身仍是高亮色
    roundRect(ctx, hr * 0.76, -hr * 0.10, hr * 0.12, hr * 0.20, hr * 0.05);
    ctx.fillStyle = shade('#FF6B6B', 0.35 - 0.25 * scan);
    ctx.fill();
  },

  /**
   * 阿图（星球大战 R2-D2）：白色圆顶 + 头顶蓝色雷达盘 + 正面一只大圆镜头。
   * 坐标沿用「正面朝右」：−x（画面左）是圆顶/后脑，+x（画面右）是脸的正面，
   * 所以镜头放右半、蓝色雷达盘放左半。R2-D2 天生只有一只镜头，
   * 不用 pairEyes 的两只眼模板。
   * 动效：「雷达扫描 + 自动对焦」—— 圆顶上的扫描点绕蓝环转一圈，
   * 镜头里的亮蓝内圈同步轻微收缩，两处都是 R2 本来就有的机械动作。
   */
  artoo(ctx, hr, t, color) {
    // 2 秒转一圈的雷达相位；focus 只做小幅对焦，不让镜头变形过头
    const spin = TAU * phase(t);
    const focus = 1 + 0.18 * wave(t, 2.4);
    // 白色圆顶：R2 的识别底色，跟普通机器人那块亮蓝面板区分开
    solidHead(ctx, hr, { fill: '#EDF2F7' });
    // 左半压一层淡银，做出金属半球的分界（band 会裁在圆内）
    band(ctx, hr, -1.02, -0.06, '#D7E2EC');

    // 头顶（−x）的蓝色雷达盘：一圈蓝环 + 中心蓝点，俯视最像 R2 的圆顶图案
    ctx.beginPath();
    ctx.arc(-hr * 0.46, 0, hr * 0.32, 0, TAU);
    ctx.strokeStyle = '#2F7FD1'; ctx.lineWidth = hr * 0.11; ctx.stroke();
    ctx.beginPath();
    ctx.arc(-hr * 0.46, 0, hr * 0.10, 0, TAU);
    ctx.fillStyle = '#2F7FD1'; ctx.fill();
    // 雷达扫描点：绕蓝环转，俯视看就是 R2 圆顶上那颗会跑的信号灯
    ctx.beginPath();
    ctx.arc(-hr * 0.46 + Math.cos(spin) * hr * 0.32,
      Math.sin(spin) * hr * 0.32, hr * 0.075, 0, TAU);
    ctx.fillStyle = '#FFF0A0'; ctx.fill();

    // 正面（+x）一只大圆镜头：银环 → 深蓝镜片 → 亮蓝内圈 → 一点白高光
    const lensX = hr * 0.44;
    ctx.beginPath();
    ctx.arc(lensX, 0, hr * 0.34, 0, TAU);
    ctx.fillStyle = '#AEBECE'; ctx.fill();
    ctx.strokeStyle = 'rgba(40,60,80,0.55)'; ctx.lineWidth = 2; ctx.stroke();
    ctx.beginPath();
    ctx.arc(lensX, 0, hr * 0.26, 0, TAU);
    ctx.fillStyle = '#142C4A'; ctx.fill();
    // 内圈半径随对焦相位轻微呼吸，像镜头在找焦点
    ctx.beginPath();
    ctx.arc(lensX + hr * 0.03, 0, hr * 0.15 * focus, 0, TAU);
    ctx.fillStyle = '#3FA9FF'; ctx.fill();
    ctx.beginPath();
    ctx.arc(lensX - hr * 0.06, -hr * 0.07, hr * 0.05, 0, TAU);
    ctx.fillStyle = 'rgba(255,255,255,0.9)'; ctx.fill();

    // 两侧各一颗蓝色小灯（±y = 脸的左右），1:1 尺寸下也留着蓝点记忆点
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.arc(hr * 0.06, s * hr * 0.66, hr * 0.09, 0, TAU);
      ctx.fillStyle = '#2F7FD1'; ctx.fill();
    }
    // 红色状态灯：R2 头上那颗小红灯，贴在最右边缘内侧
    ctx.beginPath();
    ctx.arc(hr * 0.80, -hr * 0.36, hr * 0.07, 0, TAU);
    ctx.fillStyle = '#FF5B52'; ctx.fill();

    // band 盖掉了左半描边，最后补一遍完整圆轮廓
    outlineHead(ctx, hr);
  },

  /** 奥特曼：银盔 + 中脊（沿 x 轴）+ 两侧红纹 + 琥珀眼 + 脑后一截头冠鳍 */
  ultraman(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#DCE6F0' });
    // 头冠鳍长在「后脑」（−x）：必须画在实心头之后，否则整截会被银盔吃掉
    poly(ctx, hr, [[-0.92, -0.24], [-1.20, 0], [-0.92, 0.24]], '#E8F0F8', 'rgba(60,80,100,0.5)');

    // 两侧红纹：从额头（左）往眼下（右）拉
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(hr * 0.24, s * hr * 0.70);
      ctx.quadraticCurveTo(-hr * 0.26, s * hr * 0.86, -hr * 0.80, s * hr * 0.48);
      ctx.strokeStyle = '#E23B3B'; ctx.lineWidth = hr * 0.14;
      ctx.lineCap = 'round'; ctx.stroke();
    }
    // 中脊：沿脸的上下轴（= 画面 x 轴）的一条白线，从额头贯到下巴
    ctx.beginPath();
    ctx.moveTo(-hr * 0.86, 0);
    ctx.lineTo(hr * 0.88, 0);
    ctx.strokeStyle = '#FFFFFF'; ctx.lineWidth = hr * 0.09;
    ctx.lineCap = 'round'; ctx.stroke();

    // 两只杏仁发光眼：眼区 x=+0.34，沿 ±y 对称。
    // 按用户要求整体放大到原来的 1.5 倍：在局部坐标系里统一 scale，
    // 眼形、眼芯、描边一起等比放大，不用逐个改坐标，倍数也只在一处调。
    // 动效：「能量脉动」—— 眼外光晕与眼芯亮度一起呼吸；
    // 只改发光强度，EYE_SCALE 固定 1.5 不跟着变，放大倍数不会被破坏。
    const glow = 0.5 + 0.5 * wave(t, 1.8);
    const EYE_SCALE = 1.5;
    for (const s of [-1, 1]) {
      ctx.save();
      ctx.translate(hr * 0.34, s * hr * 0.42);
      ctx.scale(EYE_SCALE, EYE_SCALE);
      ctx.rotate(-s * 0.18);
      // 琥珀色光晕：半径与透明度都随 glow 胀缩，做出「能量在涌」的感觉
      ctx.beginPath();
      ctx.ellipse(0, 0, hr * (0.40 + 0.16 * glow), hr * (0.26 + 0.12 * glow), 0, 0, TAU);
      ctx.fillStyle = `rgba(255,214,80,${(0.10 + 0.26 * glow).toFixed(3)})`;
      ctx.fill();
      ctx.beginPath();
      ctx.moveTo(-hr * 0.36, 0);
      ctx.quadraticCurveTo(0, -hr * 0.24, hr * 0.36, 0);
      ctx.quadraticCurveTo(0, hr * 0.15, -hr * 0.36, 0);
      ctx.closePath();
      ctx.fillStyle = shade('#FFD75E', 0.15 + 0.45 * glow);
      ctx.fill();
      ctx.strokeStyle = 'rgba(150,100,20,0.65)'; ctx.lineWidth = 2; ctx.stroke();
      // 眼芯一点近白，亮度跟着脉动，做出「发光眼」的记忆点
      ctx.beginPath();
      ctx.ellipse(0, 0, hr * 0.14, hr * 0.075, 0, 0, TAU);
      ctx.fillStyle = `rgba(255,255,235,${(0.55 + 0.40 * glow).toFixed(3)})`; ctx.fill();
      ctx.restore();
    }
  },

  /** 南瓜头：橙色瓜身 + 放射瓣线 + 左端瓜蒂（头顶）+ 右半三角眼与发光嘴 */
  pumpkin(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#F08A22' });
    // 瓜瓣只画在左半（额头）：从中心放射的线一旦伸进脸区，
    // 会和两个三角眼连成「一张张开的嘴」，整颗头像播放按钮。
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(-hr * 0.88, s * hr * 0.18);
      ctx.quadraticCurveTo(-hr * 0.34, s * hr * 0.60, -hr * 0.10, s * hr * 0.74);
      ctx.strokeStyle = 'rgba(140,52,8,0.40)';
      ctx.lineWidth = hr * 0.05;
      ctx.stroke();
    }
    // 瓜蒂长在头顶（−x）
    roundRect(ctx, -hr * 1.02, -hr * 0.14, hr * 0.28, hr * 0.28, hr * 0.05);
    ctx.fillStyle = '#4C7A2B';
    ctx.fill();

    // 两只小三角眼：右半脸、沿 ±y 分列且互相拉开，尖端都朝前（+x）
    for (const s of [-1, 1]) {
      poly(ctx, hr, [[0.14, s * 0.22], [0.46, s * 0.34], [0.14, s * 0.52]], '#FFD75E',
        'rgba(120,50,10,0.32)');
    }
    // 嘴：最右一条短粗竖条（沿 ±y），两颗橙方块切出牙口 —— 锯齿嘴的极简版
    roundRect(ctx, hr * 0.72, -hr * 0.46, hr * 0.20, hr * 0.92, hr * 0.06);
    ctx.fillStyle = '#FFD75E';
    ctx.fill();
    for (const s of [-1, 1]) {
      ctx.fillStyle = '#F08A22';
      ctx.fillRect(hr * 0.72, s * hr * 0.24 - hr * 0.055, hr * 0.11, hr * 0.11);
    }
  },

  /** 孙悟空：金毛头 + 额头（左）一道金箍弧 + 右半浅色猴脸 + 脑后两根雉鸡翎 */
  monkeyking(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#C9882C' });
    // 浅色猴脸只占右半，左半是金毛额头
    band(ctx, hr, 0.02, 1.05, '#F7DFB6');
    outlineHead(ctx, hr);

    // 雉鸡翎长在后脑（−x），画在实心头之后才露得出来；是全造型唯一探出圆外的细长件
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(-hr * 0.92, s * hr * 0.32);
      ctx.quadraticCurveTo(-hr * 1.06, s * hr * 0.48, -hr * 1.18, s * hr * 0.60);
      ctx.strokeStyle = '#B4632E'; ctx.lineWidth = hr * 0.10;
      ctx.lineCap = 'round'; ctx.stroke();
      // 翎根一颗小金环，读得出是「插在头上」而不是两条线
      ctx.beginPath();
      ctx.arc(-hr * 0.92, s * hr * 0.32, hr * 0.065, 0, TAU);
      ctx.fillStyle = '#F2C33C'; ctx.fill();
    }

    // 金箍：套在额头（x≈-0.22）的一道弧，绝不穿过眼睛
    ctx.beginPath();
    ctx.moveTo(-hr * 0.22, -hr * 0.86);
    ctx.quadraticCurveTo(-hr * 0.06, 0, -hr * 0.22, hr * 0.86);
    ctx.strokeStyle = '#F5C542'; ctx.lineWidth = hr * 0.14;
    ctx.lineCap = 'round'; ctx.stroke();
    ctx.beginPath();
    ctx.arc(-hr * 0.12, 0, hr * 0.055, 0, TAU);
    ctx.fillStyle = '#C8921E'; ctx.fill();

    pairEyes(ctx, hr, { x: 0.32, y: 0.40, rx: 0.18, ry: 0.16, pupil: '#7A4A0C' });
    mouthArc(ctx, hr, { x: 0.84, w: 0.24, color: '#96561C', lw: 0.07, bend: 0.04 });
  },

  /** 蜜蜂：黄黑横带 + 两片后伸的翅（头顶）+ 右半两只大复眼 */
  bee(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#F5C21B' });
    // 两道黑带沿 x 方向排（俯视下的黄黑条纹）
    band(ctx, hr, -0.66, -0.40, '#241C10');
    band(ctx, hr, -0.08, 0.16, '#241C10');
    outlineHead(ctx, hr);

    // 翅长在头顶/后脑（−x）：画在实心头之后，且用近乎不透明的浅蓝才看得见
    for (const s of [-1, 1]) {
      ctx.save();
      ctx.translate(-hr * 0.58, s * hr * 0.58);
      ctx.rotate(s * 0.88);
      ctx.beginPath();
      ctx.ellipse(-hr * 0.30, 0, hr * 0.46, hr * 0.19, 0, 0, TAU);
      ctx.fillStyle = 'rgba(214,238,255,0.88)';
      ctx.fill();
      ctx.strokeStyle = 'rgba(140,190,230,0.85)'; ctx.lineWidth = 2.5; ctx.stroke();
      ctx.restore();
    }

    // 大复眼：眼区在右半，沿 ±y 分列
    pairEyes(ctx, hr, { x: 0.36, y: 0.42, rx: 0.24, ry: 0.22,
      white: '#2B2438', pupil: '#0B0810', edge: 'rgba(10,8,16,0.6)', pr: 0.48 });
  },

  /** 三角龙：左半摊开的扇形颈盾（后脑）+ 右半三只朝前（+x）的白角 */
  dino(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#5E8F3C', rx: 0.90, ry: 0.88, ox: 0.10 });
    // 扇形颈盾：画在实心头之后才不会被吃掉；只占左半（x≤-0.16），不盖住右半的脸
    ctx.beginPath();
    ctx.ellipse(-hr * 0.16, 0, hr * 1.06, hr * 1.00, 0, Math.PI * 0.5, Math.PI * 1.5);
    ctx.closePath();
    ctx.fillStyle = '#3F6A2A';
    ctx.fill();
    ctx.strokeStyle = 'rgba(10,30,10,0.55)'; ctx.lineWidth = 3; ctx.stroke();
    // 颈盾边缘三枚钝齿，扇形轮廓更强
    for (const a of [0.68, 0.90, 1.12]) {
      const ang = Math.PI * a;
      ctx.beginPath();
      ctx.arc(-hr * 0.16 + Math.cos(ang) * hr * 1.02, Math.sin(ang) * hr * 0.98,
        hr * 0.08, 0, TAU);
      ctx.fillStyle = '#3F6A2A'; ctx.fill();
    }

    pairEyes(ctx, hr, { x: 0.18, y: 0.32, rx: 0.13, ry: 0.12 });

    // 两只额角 + 一只鼻角，全部朝右（脸的下方 = 前进方向）
    for (const s of [-1, 1]) {
      poly(ctx, hr, [[0.30, s * 0.38], [0.80, s * 0.60], [0.42, s * 0.24]],
        '#F1E6C8', 'rgba(90,70,40,0.5)');
    }
    poly(ctx, hr, [[0.68, -0.13], [1.02, 0], [0.68, 0.13]],
      '#F1E6C8', 'rgba(90,70,40,0.5)');
  },

  /** 汉字「四」：方框当脸占右半，框内「儿」的两笔正好是一对竖眼 */
  hanzi(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#EFE4C8' });
    const INK = '#252A33';
    ctx.strokeStyle = INK;
    ctx.lineJoin = 'round';
    // 囗：偏右放置，左边留给额头
    ctx.lineWidth = hr * 0.13;
    roundRect(ctx, -hr * 0.10, -hr * 0.68, hr * 0.92, hr * 1.36, hr * 0.04);
    ctx.stroke();
    // 儿：两笔沿 ±y 分列，读成两只眼
    ctx.lineWidth = hr * 0.12;
    ctx.lineCap = 'round';
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(hr * 0.22, s * hr * 0.14);
      ctx.quadraticCurveTo(hr * 0.42, s * hr * 0.30, hr * 0.22, s * hr * 0.50);
      ctx.stroke();
    }
    // 左半（额头）一笔淡墨，让整颗头像写出来的字，而不是一个印上去的章
    ctx.beginPath();
    ctx.moveTo(-hr * 0.78, -hr * 0.30);
    ctx.lineTo(-hr * 0.36, -hr * 0.30);
    ctx.strokeStyle = 'rgba(37,42,51,0.35)';
    ctx.lineWidth = hr * 0.08;
    ctx.stroke();
  },

  /** 京剧花脸：左半整片黑（额头/髯口）+ 右半白脸 + 黑眼窝红纹 + 额心一点金 */
  peking(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#F4EFE2' });
    band(ctx, hr, -1.05, -0.18, '#1A1A22');
    outlineHead(ctx, hr);

    // 眼窝：黑底白瞳，沿 ±y 分列
    pairEyes(ctx, hr, { x: 0.30, y: 0.40, rx: 0.22, ry: 0.18,
      white: '#1A1A22', pupil: '#FFFFFF', edge: 'rgba(10,10,10,0.6)', pr: 0.40 });
    // 红纹：从眼往额头（左）勾出去，是脸谱最认得的一笔
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(hr * 0.10, s * hr * 0.48);
      ctx.quadraticCurveTo(-hr * 0.28, s * hr * 0.62, -hr * 0.62, s * hr * 0.34);
      ctx.strokeStyle = '#D2263A'; ctx.lineWidth = hr * 0.12;
      ctx.lineCap = 'round'; ctx.stroke();
    }
    // 额心一点金（在最左的「脸之上」）
    ctx.beginPath();
    ctx.arc(-hr * 0.66, 0, hr * 0.14, 0, TAU);
    ctx.fillStyle = '#E0B250'; ctx.fill();
    // 嘴：最右一道红弧
    mouthArc(ctx, hr, { x: 0.80, w: 0.34, color: '#C01F30', lw: 0.12, bend: 0.04 });
  },

  /** 火车头：从右往左读 —— 红色排障器 / 两盏车灯 / 铜箍锅炉 / 左端烟囱冒烟 */
  train(ctx, hr, t, color) {
    solidHead(ctx, hr, { square: true, r: 0.22, fill: '#2C4038' });
    // 左端驾驶室一节浅色带（车尾/头顶）
    band(ctx, hr, -1.02, -0.62, '#4A6258', { square: true, r: 0.22 });
    // 烟囱口：左端一颗黑圆
    ctx.beginPath();
    ctx.arc(-hr * 0.80, 0, hr * 0.13, 0, TAU);
    ctx.fillStyle = '#17231E'; ctx.fill();
    outlineHead(ctx, hr, { square: true, r: 0.22 });

    // 烟：从烟囱往左（−x）飘，画在车身之后才看得见，收在 1.25hr 内
    for (let i = 0; i < 3; i++) {
      ctx.beginPath();
      ctx.arc(-hr * (0.90 + i * 0.12), -hr * (0.20 + i * 0.13), hr * (0.15 - i * 0.02), 0, TAU);
      ctx.fillStyle = `rgba(228,236,246,${0.60 - i * 0.14})`;
      ctx.fill();
    }

    // 两道铜箍：竖线（沿 ±y）把锅炉分成段
    for (const x of [-0.12, 0.36]) {
      ctx.beginPath();
      ctx.moveTo(hr * x, -hr * 0.86);
      ctx.lineTo(hr * x, hr * 0.86);
      ctx.strokeStyle = '#C9A25A'; ctx.lineWidth = hr * 0.07; ctx.stroke();
    }
    // 两盏车灯：车头正面（右）的 ±y 两侧
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.arc(hr * 0.62, s * hr * 0.52, hr * 0.15, 0, TAU);
      ctx.fillStyle = '#FFE487'; ctx.fill();
    }
    // 排障器：最右一片红色梯形 + 两道白斜纹
    poly(ctx, hr, [[0.70, -0.70], [0.98, -0.40], [0.98, 0.40], [0.70, 0.70]], '#B32B22');
    for (const s of [-1, 1]) {
      ctx.beginPath();
      ctx.moveTo(hr * 0.76, s * hr * 0.30);
      ctx.lineTo(hr * 0.96, s * hr * 0.46);
      ctx.strokeStyle = 'rgba(255,238,225,0.85)'; ctx.lineWidth = hr * 0.06; ctx.stroke();
    }
  },

  /** 煎蛋：波浪蛋白 + 橙黄蛋黄当鼻（右半）+ 两只小眼 + 最右一条小嘴 */
  egg(ctx, hr, t, color) {
    // 蛋白：半径带一点周期起伏的不规则圆，收在 1.0hr 内
    ctx.beginPath();
    for (let i = 0; i <= 32; i++) {
      const a = (i / 32) * TAU;
      const r = hr * (0.90 + Math.sin(a * 5 + 0.6) * 0.06);
      const x = Math.cos(a) * r, y = Math.sin(a) * r;
      i ? ctx.lineTo(x, y) : ctx.moveTo(x, y);
    }
    ctx.closePath();
    ctx.fillStyle = '#FFF8E8';
    ctx.fill();
    ctx.strokeStyle = 'rgba(190,170,130,0.55)'; ctx.lineWidth = 3; ctx.stroke();

    // 蛋黄在「鼻位」（x=+0.55），是整颗头最醒目的色块
    ctx.beginPath();
    ctx.arc(hr * 0.55, 0, hr * 0.32, 0, TAU);
    ctx.fillStyle = '#F7B733';
    ctx.fill();
    ctx.strokeStyle = 'rgba(180,110,20,0.45)'; ctx.lineWidth = 2.5; ctx.stroke();

    // 两眼在蛋黄左侧的蛋白上，嘴在蛋黄右缘 —— 仍是「右→左：嘴鼻眼」
    pairEyes(ctx, hr, { x: 0.08, y: 0.34, rx: 0.10, ry: 0.10 });
    mouthArc(ctx, hr, { x: 0.86, w: 0.16, color: '#B47A20', lw: 0.055, bend: 0.02 });
  },

  /** 插座：米白面板 + 两个竖插孔当眼 + 最右接地孔当嘴 */
  socket(ctx, hr, t, color) {
    solidHead(ctx, hr, { square: true, r: 0.26, fill: '#EFE7D6' });
    // 左半（额头）一道淡灰边，暗示面板的边框
    band(ctx, hr, -1.02, -0.80, '#D6CDB8', { square: true, r: 0.26 });
    outlineHead(ctx, hr, { square: true, r: 0.26 });

    // 两个竖插孔 = 两只眼
    for (const s of [-1, 1]) {
      roundRect(ctx, hr * 0.10, s * hr * 0.38 - hr * 0.20, hr * 0.16, hr * 0.40, hr * 0.04);
      ctx.fillStyle = '#2B3038';
      ctx.fill();
    }
    // 中间一颗螺丝当鼻
    ctx.beginPath();
    ctx.arc(hr * 0.44, 0, hr * 0.055, 0, TAU);
    ctx.fillStyle = 'rgba(70,70,70,0.55)'; ctx.fill();
    // 接地孔 = 嘴，位于最右
    roundRect(ctx, hr * 0.62, -hr * 0.10, hr * 0.26, hr * 0.20, hr * 0.06);
    ctx.fillStyle = '#2B3038';
    ctx.fill();
  },

  /** 保龄球：深紫黑球 + 三个指孔正好排成一张脸（两眼一鼻） */
  bowling(ctx, hr, t, color) {
    solidHead(ctx, hr, { fill: '#24232F' });
    // 左上（额头外侧）一块柔和高光，让深色球有体积
    ctx.beginPath();
    ctx.arc(-hr * 0.42, -hr * 0.44, hr * 0.24, 0, TAU);
    ctx.fillStyle = 'rgba(255,255,255,0.16)';
    ctx.fill();
    // 三孔：两眼在 x=+0.20，鼻孔在 x=+0.66
    for (const [x, y, r] of [[0.20, -0.38, 0.15], [0.20, 0.38, 0.15], [0.66, 0, 0.17]]) {
      ctx.beginPath();
      ctx.arc(hr * x, hr * y, hr * r, 0, TAU);
      ctx.fillStyle = '#08080E';
      ctx.fill();
      ctx.strokeStyle = 'rgba(150,150,180,0.28)'; ctx.lineWidth = 2; ctx.stroke();
    }
  },

  /** 骰子：白色圆角方 + 标准五点面；右两点是眼、中心点是鼻、左两点落在额头 */
  dice(ctx, hr, t, color) {
    solidHead(ctx, hr, { square: true, r: 0.24, fill: '#F1EADC' });
    for (const [x, y] of [[-0.50, -0.50], [-0.50, 0.50], [0, 0], [0.50, -0.50], [0.50, 0.50]]) {
      ctx.beginPath();
      ctx.arc(hr * x, hr * y, hr * 0.13, 0, TAU);
      ctx.fillStyle = '#22262E';
      ctx.fill();
    }
  },

  /** 灯泡：玻璃泡偏右（脸）+ 左端铜螺口（头顶）+ 泡内一根钨丝 + 两点眼 */
  bulb(ctx, hr, t, color) {
    // 玻璃泡：先画，螺口随后压在它左端才不会被白色盖掉
    solidHead(ctx, hr, { fill: '#FFF6DD', ox: 0.10, rx: 0.90 });
    // 螺口：三道铜弧，位于最左（−x）
    for (let i = 0; i < 3; i++) {
      ctx.beginPath();
      ctx.arc(-hr * 0.86, 0, hr * (0.30 - i * 0.055), Math.PI * 0.55, Math.PI * 1.45);
      ctx.strokeStyle = i % 2 ? '#8C6C3C' : '#C9A25A';
      ctx.lineWidth = hr * 0.06;
      ctx.stroke();
    }
    // 钨丝：左半泡内的一根折线，静态常亮
    ctx.beginPath();
    ctx.moveTo(-hr * 0.36, -hr * 0.20);
    for (let i = 0; i < 5; i++) {
      ctx.lineTo(-hr * (0.36 - i * 0.09), (i % 2 ? -1 : 1) * hr * 0.16);
    }
    ctx.strokeStyle = '#E8A93C'; ctx.lineWidth = hr * 0.045;
    ctx.lineCap = 'round'; ctx.stroke();
    // 两眼 + 小嘴都在右半（脸）
    pairEyes(ctx, hr, { x: 0.42, y: 0.30, rx: 0.10, ry: 0.10, pupil: '#8A6420' });
    mouthArc(ctx, hr, { x: 0.84, w: 0.18, color: '#A07A30', lw: 0.055, bend: 0.02 });
  }
};


// ============================================================
// 方案清单
// batch 1 = 第一批（用户保留了 斗鸡眼 / 大板牙 / 小胡子 / 故障 / 几何）
// batch 2 = 第二批（按保留款的设计取向重做，头是完整体块、五官在头内）
// ============================================================
const HEADS = [
  // ---------------- 第 1 批 ----------------
  { batch: 1, kind: 'googly', name: '斗鸡眼', cat: '搞笑', color: '#5C8AFF', note: '两眼挤到一起，永远在瞪自己的鼻子' },
  { batch: 1, kind: 'bucktooth', name: '大板牙', cat: '搞笑', color: '#FF9E5C', note: '眯眼傻笑，两片门板牙顶到最前' },
  { batch: 1, kind: 'moustache', name: '小胡子', cat: '搞笑', color: '#7F5CFF', note: '八字胡加一根香肠嘴，假绅士' },
  { batch: 1, kind: 'derp', name: '歪舌', cat: '搞笑', color: '#5BC8FF', note: '一大一小两只眼，舌头挂到嘴外' },

  { batch: 1, kind: 'glitch', name: '故障', cat: '抽象', color: '#A55CFF', note: '横切成条随机错位，青色品红重影' },
  { batch: 1, kind: 'lowpoly', name: '几何', cat: '抽象', color: '#4DEFA8', note: '八边形头配菱形眼，硬边折线嘴' },
  { batch: 1, kind: 'polyeye', name: '多眼怪', cat: '抽象', color: '#D05CFF', note: '七只大小不一的眼，一起盯前面' },
  { batch: 1, kind: 'eyeball', name: '爆眼', cat: '抽象', color: '#FF5CD0', note: '两颗大眼球被眼柄顶出头外' },

  { batch: 1, kind: 'furious', name: '暴怒', cat: '凶恶', color: '#FF6B5C', note: '怒眉压眼、竖瞳、侧颚獠牙前伸' },
  { batch: 1, kind: 'spike', name: '棘冠', cat: '凶恶', color: '#FF8A4D', note: '两侧各三根棘刺，眼眶是黑缝' },
  { batch: 1, kind: 'skull', name: '骨面', cat: '凶恶', color: '#9AA7C4', note: '白骨面具、黑洞眼窝、一道斜疤' },
  { batch: 1, kind: 'demon', name: '恶魔', cat: '凶恶', color: '#C81E3C', note: '后弯双角、发光红瞳、交错獠牙' },

  // ---------------- 第 2 批 ----------------
  { batch: 2, kind: 'shocked', name: '震惊', cat: '搞笑', color: '#FFD93D', note: '瞳孔缩成小点，嘴张成 O 型' },
  { batch: 2, kind: 'sleepy', name: '困倦', cat: '搞笑', color: '#7FA8FF', note: '上眼皮压掉半只眼，还在打哈欠' },
  { batch: 2, kind: 'pirate', name: '独眼海盗', cat: '搞笑', color: '#C98B5C', note: '一只眼罩加一道疤，咧嘴坏笑' },
  { batch: 2, kind: 'dizzy', name: '晕眩', cat: '搞笑', color: '#5BC8FF', note: 'X X 眼配波浪嘴，腮红糊一脸' },

  { batch: 2, kind: 'pixel', name: '像素', cat: '抽象', color: '#A55CFF', note: '整个头由方块拼成，8-bit 马赛克' },
  { batch: 2, kind: 'neon', name: '霓虹', cat: '抽象', color: '#2EE6C8', note: '只画发光轮廓，内部压暗' },
  { batch: 2, kind: 'block', name: '方头', cat: '抽象', color: '#FF9E5C', note: '圆角方脑袋配两只小圆眼' },
  { batch: 2, kind: 'shadow', name: '剪影', cat: '抽象', color: '#6E7CFF', note: '只剩黑影和两点发光白眼' },

  { batch: 2, kind: 'sinister', name: '阴险', cat: '凶恶', color: '#FF6B5C', note: '竖瞳加单边翘嘴，一条眉压低' },
  { batch: 2, kind: 'cold', name: '冷面', cat: '凶恶', color: '#7C8FA8', note: '两道横缝眼，直线嘴，一脸无机质' },
  { batch: 2, kind: 'plague', name: '疫医', cat: '凶恶', color: '#B08A5A', note: '前端一根长喙，两片圆镜片' },
  { batch: 2, kind: 'cobra', name: '眼镜蛇', cat: '凶恶', color: '#4DEFA8', note: '头后张开扇形兜帽，吐着信子' },

  // ---------------- 第 3 批：角色化 ----------------
  { batch: 3, kind: 'clown', name: '马戏团小丑', cat: '角色', color: '#B06BFF', note: '左半彩色卷发、右半白脸，大眼 + 贴右缘的红鼻头，无嘴' },
  { batch: 3, kind: 'trieye', name: '三眼', cat: '角色', color: '#8FD24C', note: '亮绿头 + 三只等大白眼；画面上下排＝角色正脸横排' },
  { batch: 3, kind: 'robot', name: '机器人', cat: '角色', color: '#5C8AFF', note: '亮银圆头 + 亮蓝面板 + 白描边，LED 扫描眼，后脑小啾啾天线左右摆' },
  { batch: 3, kind: 'artoo', name: '阿图 R2-D2', cat: '角色', color: '#3B9BFF', note: '白色圆顶 + 头顶蓝环 + 正面一只大圆镜头，星战宇航技工机器人' },
  { batch: 3, kind: 'ultraman', name: '奥特曼', cat: '角色', color: '#FF6B5C', note: '银盔中脊、两侧红纹、放大 1.5 倍的琥珀发光眼' },

  // ---------------- 第 4 批：角色与物件 ----------------
  { batch: 4, kind: 'pumpkin', name: '南瓜头', cat: '物件', color: '#F08A22', note: '瓜瓣与三角眼，瓜蒂长在头顶（画面左）' },
  { batch: 4, kind: 'monkeyking', name: '孙悟空', cat: '角色', color: '#C9882C', note: '金箍套额头，两根雉鸡翎从后脑伸出' },
  { batch: 4, kind: 'bee', name: '蜜蜂', cat: '物件', color: '#F5C21B', note: '黄黑横带 + 两片后伸的翅 + 大复眼' },
  { batch: 4, kind: 'dino', name: '三角龙', cat: '角色', color: '#5E8F3C', note: '左半扇形颈盾，三只白角一律朝右' },
  { batch: 4, kind: 'hanzi', name: '汉字「四」', cat: '抽象', color: '#D8C79E', note: '方框当脸，「儿」的两笔正好一对眼' },
  { batch: 4, kind: 'peking', name: '京剧花脸', cat: '角色', color: '#D2263A', note: '左半黑底右半白脸，红纹往额头勾' },
  { batch: 4, kind: 'train', name: '火车头', cat: '物件', color: '#22322B', note: '从右往左读：排障器 / 车灯 / 锅炉 / 烟囱' },

  // ---------------- 第 5 批：原创幽默 ----------------
  { batch: 5, kind: 'egg', name: '煎蛋', cat: '幽默', color: '#FFF3D6', note: '波浪蛋白 + 橙黄蛋黄当鼻' },
  { batch: 5, kind: 'socket', name: '插座', cat: '幽默', color: '#EFE7D6', note: '两竖孔是眼，接地孔是嘴' },
  { batch: 5, kind: 'bowling', name: '保龄球', cat: '幽默', color: '#24232F', note: '三个指孔排成两眼一鼻' },
  { batch: 5, kind: 'dice', name: '骰子', cat: '幽默', color: '#F1EADC', note: '五点面：右两点是眼、中心点是鼻' },
  { batch: 5, kind: 'bulb', name: '灯泡', cat: '幽默', color: '#FFF6DD', note: '玻璃泡偏右，铜螺口在头顶，泡内一根钨丝' }
];

/**
 * URL 参数
 *   ?batch=4        看第 N 批（1~5，默认第一批）
 *   ?only=pixel     只放大看某一个造型（调细节用，名字对应 kind）
 *   ?all=1          第 3/4/5 批全部铺成一张总览图（改版对照用）
 *   ?motion=1       第 3 批 5 个造型 × 4 个时刻的动态分镜图（一张图看全动效）
 *   ?static=1       固定 t 只画一帧、不启动动画循环（all / motion 模式默认开启）
 */
const PARAMS = new URLSearchParams(location.search);
const BATCH = Math.max(1, Math.min(5, Number(PARAMS.get('batch')) || 1));
const ONLY = PARAMS.get('only');
const MOTION = !ONLY && PARAMS.get('motion') === '1';
const ALL = !ONLY && !MOTION && PARAMS.get('all') === '1';
const STATIC = ALL || MOTION || PARAMS.get('static') === '1';

// 动态分镜：一行一个造型、一列一个时刻。四个时刻覆盖一个完整的 2 秒周期，
// t=0 是动效中性帧，0.5 / 1.0 / 1.5 分别落在三个不同相位上。
// 每格带上 frameT（固定时刻）和 note（时刻 + 动效名），渲染时身体摆动锁死，
// 于是同一行不同列之间的像素差异只可能来自头部动效本身。
const MOTION_TIMES = [0, 0.5, 1.0, 1.5];
const MOTION_EFFECT = {
  clown: '红鼻呼吸', trieye: '瞳孔扫视 + 眨眼', robot: 'LED 扫描 + 天线摆动',
  artoo: '雷达旋转 + 对焦', ultraman: '发光眼脉动'
};
const LIST = ONLY
  ? HEADS.filter((h) => h.kind === ONLY)
  : MOTION
    ? HEADS.filter((h) => h.batch === 3).flatMap((h) =>
      MOTION_TIMES.map((ft) => ({
        ...h,
        frameT: ft,
        note: `t=${ft.toFixed(1)}s · ${MOTION_EFFECT[h.kind]}`
      })))
    : ALL
      ? HEADS.filter((h) => h.batch >= 3)
      : HEADS.filter((h) => h.batch === BATCH);

// 分类配色（顶部分类徽章用）
const CAT_COLOR = {
  搞笑: '#FFD93D', 抽象: '#5BC8FF', 凶恶: '#FF5C5C',
  角色: '#FFC23F', 物件: '#7FE3B0', 幽默: '#FF9ECB'
};

// ============================================================
// 画布与布局（only 模式放大单格，方便逐个抠细节）
// ============================================================

// 每批的排版单独配：造型越少，格子越大，头画得越大
const LAYOUT = {
  1: { cols: 4, w: 1560, ch: 315, hr: 54 },
  2: { cols: 4, w: 1560, ch: 315, hr: 54 },
  3: { cols: 2, w: 1060, ch: 372, hr: 78 },   // 4 个 → 2×2
  4: { cols: 4, w: 1560, ch: 348, hr: 64 },   // 7 个 → 4+3
  5: { cols: 3, w: 1200, ch: 392, hr: 76 }    // 5 个 → 3+2，格子大一点看细节
};
// 静态总览：新造型一次排完（列数固定、行数自动），格子略小但一张图能看全
const ALL_LAY = { cols: 4, w: 1560, ch: 252, hr: 58 };
// 动态分镜：5 行 × 4 列，格子压矮一点，20 格仍能塞进一张图
const MOTION_LAY = { cols: 4, w: 1560, ch: 224, hr: 56 };
const LAY = MOTION ? MOTION_LAY : (ALL ? ALL_LAY : (LAYOUT[BATCH] || LAYOUT[1]));

const PAD = 24;
const COLS = ONLY ? 1 : LAY.cols;
const ROWS = ONLY ? 1 : Math.ceil(LIST.length / COLS);      // 按本批数量算行数
const W = ONLY ? 760 : LAY.w;
const TOP = ONLY ? 56 : 132;                        // 顶部标题区高度
const CH = ONLY ? 476 : LAY.ch;                     // 格子高
const GRID_H = ONLY ? 580 : TOP + PAD + ROWS * (CH + PAD);  // 网格区域的总高度
// 分镜页不画底部 1:1 对比条（20 格挤一条没有意义），画布高度相应收掉 168
const H = ONLY ? 580 : (MOTION ? GRID_H + PAD : GRID_H + PAD + 168);
const CW = (W - PAD * (COLS + 1)) / COLS;           // 格子宽
const HR = ONLY ? 165 : LAY.hr;                     // 头部半径（游戏内约 25px，放大 2 倍多）

const cv = document.getElementById('cv');
const dpr = Math.min(2, window.devicePixelRatio || 1);
cv.width = Math.round(W * dpr);
cv.height = Math.round(H * dpr);
cv.style.width = W + 'px';
cv.style.height = H + 'px';
const ctx = cv.getContext('2d');
ctx.scale(dpr, dpr);

/**
 * 画一段身体：从头的后方伸出去，逐渐变细 + 轻微摆动
 * 只为让每个头看起来是「长在一条蛇上」，不追求和游戏里完全一致。
 * 长度控制在 4 个头以内、比头略细，避免身体抢掉格子的视觉重心。
 */
function drawBody(c, hx, hy, hr, color, t) {
  const N = 6;
  const dark = shade(color, -0.16);
  let px = hx - hr * 0.55;
  let py = hy;
  c.lineCap = 'round';
  c.strokeStyle = dark;
  for (let i = 1; i <= N; i++) {
    const p = i / N;
    const ang = Math.PI + 0.22 + p * 0.80 + Math.sin(t * 1.5 + i * 0.45) * 0.05;
    const nx = px + Math.cos(ang) * hr * 0.82;
    const ny = py + Math.sin(ang) * hr * 0.82;
    c.lineWidth = hr * 1.34 * (1 - p * 0.42);
    c.beginPath();
    c.moveTo(px, py);
    c.lineTo(nx, ny);
    c.stroke();
    px = nx;
    py = ny;
  }
}

/** 单个格子 */
function drawCell(x, y, w, h, item, idx, t, bodyT) {
  // 底板
  roundRect(ctx, x, y, w, h, 18);
  ctx.fillStyle = '#0D1421';
  ctx.fill();
  ctx.strokeStyle = 'rgba(120,180,255,0.14)';
  ctx.lineWidth = 1.5;
  ctx.stroke();

  ctx.save();
  roundRect(ctx, x, y, w, h, 18);
  ctx.clip();

  // 身体 + 头
  const hx = x + w * 0.60;
  const hy = y + h * 0.50;
  // 调用方显式给 bodyT 时（动态分镜）把身体摆动锁成同一相位，
  // 这样同一造型不同时刻的画面差异就只来自头部动效，便于逐格对照
  const bt = bodyT === undefined ? t + idx * 0.7 : bodyT;
  drawBody(ctx, hx, hy, HR, item.color, bt);

  ctx.save();
  ctx.translate(hx, hy);
  KINDS[item.kind](ctx, HR, t, item.color);
  ctx.restore();

  ctx.restore();

  // 编号 + 分类徽章
  const catC = CAT_COLOR[item.cat];
  roundRect(ctx, x + 14, y + 13, 54, 22, 11);
  ctx.fillStyle = hexA(catC, 0.16);
  ctx.fill();
  ctx.fillStyle = catC;
  ctx.font = '700 13px "PingFang SC","Microsoft YaHei",sans-serif';
  ctx.textAlign = 'center';
  ctx.textBaseline = 'middle';
  ctx.fillText(item.cat, x + 41, y + 25);

  ctx.textAlign = 'left';
  ctx.fillStyle = 'rgba(150,175,210,0.65)';
  ctx.font = '700 13px "PingFang SC","Microsoft YaHei",sans-serif';
  ctx.fillText(String(idx + 1).padStart(2, '0'), x + 78, y + 25);

  // 名字
  ctx.textAlign = 'left';
  ctx.textBaseline = 'alphabetic';
  ctx.fillStyle = '#EAF2FF';
  ctx.font = '800 20px "PingFang SC","Microsoft YaHei",sans-serif';
  ctx.fillText(item.name, x + 16, y + h - 38);

  // 一句说明
  ctx.fillStyle = 'rgba(160,185,220,0.62)';
  ctx.font = '400 13px "PingFang SC","Microsoft YaHei",sans-serif';
  ctx.fillText(item.note, x + 16, y + h - 17);
}

/** #RRGGBB → rgba 字符串（带透明度） */
function hexA(hex, a) {
  const [r, g, b] = parseHex(hex);
  return `rgba(${r},${g},${b},${a})`;
}

/** 顶部标题区 */
function drawHeader() {
  if (ONLY) return;                 // 单格放大模式不需要标题
  ctx.textAlign = 'left';
  ctx.textBaseline = 'alphabetic';

  const TITLE = MOTION
    ? `NPC 蛇头造型 · 第 3 批 5 款动态分镜（${MOTION_TIMES.length} 个时刻 · 2 秒周期）`
    : ALL
      ? `NPC 蛇头造型 · 第 3/4/5 批改版静态图（${LIST.length} 个）`
      : {
      1: 'NPC 蛇头造型 · 第 1 批 12 个',
      2: 'NPC 蛇头造型 · 第 2 批 12 个',
      3: `NPC 蛇头造型 · 第 3 批 ${LIST.length} 个（角色化）`,
      4: 'NPC 蛇头造型 · 第 4 批 7 个（角色与物件）',
      5: 'NPC 蛇头造型 · 第 5 批 5 个（原创幽默）'
    }[BATCH];

  const SUB = MOTION
    ? '一行一个造型、一列一个时刻（0 / 0.5 / 1.0 / 1.5s）· 身体摆动已锁死，格子之间只有头部在动'
    : ALL
      ? '正面朝画面右侧：左半是额头 / 后脑，右半才是脸 · 五官从右到左读：嘴 → 鼻 → 眼 → 眉 · 静态图锁在动效中性帧'
      : {
      1: '按游戏内真实俯视角与配色绘制 · 显示比例约 2 倍 · 搞笑 4 / 抽象 4 / 凶恶 4',
      2: '已保留：斗鸡眼 / 大板牙 / 小胡子 / 故障 / 几何 · 本批头型保持完整体块，不靠眼球外凸、獠牙和尖刺',
      3: '角色化改版 · 按新坐标重画 · 5 款各有简约动效，画廊里可直接看动画',
      4: '角色与物件改版 · 左半归头顶 / 后脑，右半归脸 · 剪影一律收在 1.06hr',
      5: '原创幽默改版 · 每个只留大色块和 1~2 个标志特征，认不出也可以猜'
    }[BATCH];

  ctx.fillStyle = '#EAF4FF';
  ctx.font = '800 30px "PingFang SC","Microsoft YaHei",sans-serif';
  ctx.fillText(TITLE, PAD, 56);

  ctx.fillStyle = 'rgba(160,185,220,0.68)';
  ctx.font = '400 15px "PingFang SC","Microsoft YaHei",sans-serif';
  ctx.fillText(SUB, PAD, 86);

  // 右侧图例：从本批实际用到的分类里取，不写死
  const LEGEND = [...new Set(LIST.map((h) => h.cat))];
  let lx = W - PAD - LEGEND.length * 94;
  for (const k of LEGEND) {
    ctx.beginPath();
    ctx.arc(lx, 78, 5.5, 0, TAU);
    ctx.fillStyle = CAT_COLOR[k];
    ctx.fill();
    ctx.fillStyle = 'rgba(175,198,230,0.8)';
    ctx.font = '600 14px "PingFang SC","Microsoft YaHei",sans-serif';
    ctx.textAlign = 'left';
    ctx.fillText(k, lx + 12, 83);
    lx += 94;
  }

  // 分隔线
  ctx.beginPath();
  ctx.moveTo(PAD, 104);
  ctx.lineTo(W - PAD, 104);
  ctx.strokeStyle = 'rgba(120,180,255,0.16)';
  ctx.lineWidth = 1.5;
  ctx.stroke();
}

/**
 * 底部 1:1 实际尺寸对比条
 * 游戏里蛇头半径约 25px，这里就按 25px 画，用来看「三米外看电视」时
 * 这些造型还分不分得清 —— 细节在放大图里好看，缩小后糊掉就没意义。
 */
function drawScaleStrip(y, t) {
  const stripH = 168;

  // 底板
  roundRect(ctx, PAD, y, W - PAD * 2, stripH, 18);
  ctx.fillStyle = '#0B1220';
  ctx.fill();
  ctx.strokeStyle = 'rgba(120,180,255,0.12)';
  ctx.lineWidth = 1.5;
  ctx.stroke();

  // 说明
  ctx.textAlign = 'left';
  ctx.textBaseline = 'alphabetic';
  ctx.fillStyle = 'rgba(170,195,230,0.85)';
  ctx.font = '700 15px "PingFang SC","Microsoft YaHei",sans-serif';
  ctx.fillText('实际尺寸 1:1（游戏内约 50px 直径 · 三米看 75 寸电视的观感）', PAD + 20, y + 30);

  // 本批的头横排（1:1 尺寸）
  const n = LIST.length;
  const step = (W - PAD * 2 - 40) / n;
  LIST.forEach((item, i) => {
    const cx = PAD + 20 + step * (i + 0.5);
    ctx.save();
    ctx.translate(cx, y + 92);
    KINDS[item.kind](ctx, 25, t, item.color);
    ctx.restore();

    ctx.textAlign = 'center';
    ctx.fillStyle = 'rgba(190,210,240,0.72)';
    ctx.font = '600 13px "PingFang SC","Microsoft YaHei",sans-serif';
    ctx.fillText(item.name, cx, y + 150);
  });
}

/** 画一帧：静态 / 分镜模式也走这里，只是 t 固定、不续帧 */
function render(now) {
  // 静态图锁 t=0：所有波函数都回到中性相位，静态总览仍是那张「标准造型」对照图。
  // 分镜页不靠这个 t，每个格子用自己的 frameT。
  const t = STATIC ? 0 : now / 1000;

  // 背景
  ctx.fillStyle = '#06080F';
  ctx.fillRect(0, 0, W, H);

  // 背景网格（呼应游戏战场的科技感底纹）
  ctx.strokeStyle = 'rgba(90,150,255,0.05)';
  ctx.lineWidth = 1;
  for (let gx = 0; gx < W; gx += 52) {
    ctx.beginPath();
    ctx.moveTo(gx, 0);
    ctx.lineTo(gx, H);
    ctx.stroke();
  }
  for (let gy = 0; gy < H; gy += 52) {
    ctx.beginPath();
    ctx.moveTo(0, gy);
    ctx.lineTo(W, gy);
    ctx.stroke();
  }

  drawHeader();

  LIST.forEach((item, i) => {
    const col = i % COLS;
    const row = Math.floor(i / COLS);
    const x = PAD + col * (CW + PAD);
    const y = TOP + row * (CH + PAD);
    // 分镜格用自己固定的时刻；其它页面统一用当前时间 t
    const cellT = item.frameT ?? t;
    drawCell(x, y, CW, CH, item, i, cellT, MOTION ? 0 : undefined);
  });

  if (!ONLY && !MOTION) {
    drawScaleStrip(GRID_H + 6, t);
  }
}

/** 主动画循环：静态 / 分镜页只画一帧，不申请下一帧 */
function frame(now) {
  render(now);
  if (!STATIC) requestAnimationFrame(frame);
}

// 静态 / 分镜都是单帧：t 会被 render 锁到 0，这里传什么 now 都不影响画面
if (STATIC) render(0);
else requestAnimationFrame(frame);
