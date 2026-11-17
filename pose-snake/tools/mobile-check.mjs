/**
 * 移动端实跑检查（真机视口 + 假摄像头）
 * ------------------------------------------------------------
 * 为什么单独写一个：chrome-check.mjs 跑的是桌面视口、键盘模式，
 * 手机上有三件它测不到的事 ——
 *   1. HTTPS 安全上下文（手机浏览器只在安全上下文里给摄像头）与 gzip 传输；
 *   2. 390px 宽下的三栏排版是否还在屏幕内；
 *   3. 没有键盘时，触摸滑动到底能不能把蛇转过去。
 *
 * 用法：
 *   node tools/mobile-check.mjs                    # 默认 390×844 DPR3，走本机 HTTPS
 *   node tools/mobile-check.mjs --w=430 --h=932    # 换机型
 *   node tools/mobile-check.mjs --url=https://...  # 指定地址（比如隧道地址）
 *   node tools/mobile-check.mjs --no-shot          # 不出截图
 */
import { writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawn } from 'node:child_process';
import net from 'node:net';
import { launchHeadless, openPage, waitFor, sleep, timestamp } from './cdp.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SHOT_DIR = join(ROOT, 'screenshots');

const opt = (name, def) => {
  const hit = process.argv.find((a) => a.startsWith(`--${name}=`));
  return hit ? hit.slice(name.length + 3) : def;
};
const flag = (name) => process.argv.includes(`--${name}`);

const VW = Number(opt('w', 390));
const VH = Number(opt('h', 844));
const TARGET = opt('url', 'https://127.0.0.1:8443/');
const WANT_SHOT = !flag('no-shot');

const checks = [];
const ok = (label, pass, detail = '') => {
  checks.push({ label, pass: !!pass, detail: String(detail) });
  console.log(`  ${pass ? '✓' : '✗'} ${label}${detail ? `  ${detail}` : ''}`);
};

/** 服务没起就顺手拉一个（--no-browser，不弹窗） */
async function ensureServer() {
  const u = new URL(TARGET);
  // 只有本机地址才需要自己拉服务；隧道 / 远程地址直接测，别在本地瞎起一个
  if (!['127.0.0.1', 'localhost', '::1'].includes(u.hostname)) return null;
  const port = Number(u.port || (u.protocol === 'https:' ? 443 : 80));
  // 用裸 TCP 探测：自签证书会让 fetch 直接抛错，但那恰恰说明服务是活的
  const probe = () => new Promise((resolve) => {
    const s = net.createConnection({ host: u.hostname, port }, () => { s.destroy(); resolve(true); });
    s.on('error', () => resolve(false));
    s.setTimeout(1200, () => { s.destroy(); resolve(false); });
  });
  if (await probe()) return null;
  console.log(`  · ${u.hostname}:${port} 无响应，尝试拉起 serve.py ${port} --lan --ssl`);
  const child = spawn('python', ['-u', 'serve.py', String(port), '--lan', '--ssl', '--no-browser'],
    { cwd: ROOT, stdio: 'ignore', windowsHide: true });
  await waitFor(probe, { timeout: 8000, label: '本地服务' });
  return child;
}

async function main() {
  console.log('\n移动端实跑检查');
  console.log(`  地址：${TARGET}`);
  console.log(`  视口：${VW}×${VH} @DPR3（触摸）\n`);

  const server = await ensureServer();

  // 自签证书在无头环境必须放行，否则页面根本加载不出来
  const browser = await launchHeadless({
    debugPort: 9334, width: Math.max(VW, 520), height: Math.max(VH, 620),
    extraArgs: ['--ignore-certificate-errors', '--allow-insecure-localhost']
  });
  const { cdp } = browser;

  const errors = [];
  const netFails = [];
  // 记下每个响应的真实头：wasm 有没有被 gzip，页面内 performance API 查不到（跨域计时被清零）
  const netResponses = [];
  try {
    await openPage(cdp, 'about:blank');

    // 设备仿真要在导航前设好：媒体查询、DPR、触摸能力都依赖它
    await cdp.send('Emulation.setDeviceMetricsOverride', {
      width: VW, height: VH, deviceScaleFactor: 3, mobile: true
    });
    await cdp.send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 5 });

    cdp.on('Runtime.exceptionThrown', (p) => {
      errors.push(p.exceptionDetails?.exception?.description || p.exceptionDetails?.text || '未捕获异常');
    });
    cdp.on('Runtime.consoleAPICalled', (p) => {
      if (p.type === 'error') {
        errors.push((p.args || []).map((a) => a.value ?? a.description ?? '').join(' '));
      }
    });
    cdp.on('Network.responseReceived', (p) => {
      const r = p.response || {};
      if (r.url) netResponses.push({ url: r.url, status: r.status, headers: r.headers || {} });
    });
    cdp.on('Network.loadingFailed', (p) => {
      if (!p.errorText?.includes('ERR_ABORTED')) netFails.push(p.errorText || '加载失败');
    });

    await openPage(cdp, TARGET);

    // 1) 页面可用
    await waitFor(() => cdp.eval('!!window.__poseSnake'), { timeout: 20000, label: '__poseSnake' });
    ok('页面加载并初始化完成', true, 'window.__poseSnake 就位');

    const env = await cdp.eval(`(() => ({
      secure: window.isSecureContext,
      proto: location.protocol,
      vw: innerWidth, vh: innerHeight, dpr: devicePixelRatio,
      touch: 'ontouchstart' in window || navigator.maxTouchPoints > 0,
      media: !!(navigator.mediaDevices && navigator.mediaDevices.getUserMedia),
      canvas: (() => { const c = document.getElementById('game'); return c ? [c.width, c.height] : null; })()
    }))()`);
    ok('HTTPS 安全上下文（手机给摄像头的前提）', env.secure && env.proto === 'https:', env.proto);
    ok('触摸能力已识别', env.touch, `maxTouchPoints=${env.touch}`);
    ok('摄像头 API 可用', env.media, env.media ? 'mediaDevices 就位' : '缺失');

    // 2) 手机排版：三栏都得在屏幕里
    const box = (sel) => cdp.eval(`(() => {
      const e = document.querySelector('${sel}');
      if (!e) return null;
      const b = e.getBoundingClientRect();
      const cs = getComputedStyle(e);
      return { l: Math.round(b.left), r: Math.round(b.right), w: Math.round(b.width),
               h: Math.round(b.height), show: cs.display !== 'none' && cs.visibility !== 'hidden' };
    })()`);

    const cam = await box('#cam');
    const hud = await box('#hud');
    const rank = await box('#rankBlock');
    ok('视口宽度为手机尺寸', env.vw === VW, `${env.vw}×${env.vh} @${env.dpr}x`);
    ok('三栏都在视口内（无水平溢出）',
      cam && hud && rank && cam.l >= 0 && rank.r <= env.vw + 1,
      `cam ${cam?.l}~${cam?.r} · hud ${hud?.l}~${hud?.r} · rank ${rank?.l}~${rank?.r} / 视口 ${env.vw}`);
    ok('倒计时舱没有被挤扁', hud && hud.w >= 110, `宽 ${hud?.w}px`);
    // 三栏不仅要在屏幕内，内部文字也不能被自己的盒子裁掉（"6 / 8" 曾经顶出右边缘）
    const clipped = await cdp.eval(`(() => {
      const bad = [];
      for (const sel of ['.rank-k', '#rank', '.rank-total', '#hud .stat .k', '#hud .stat .v', '#uiBar']) {
        const e = document.querySelector(sel);
        if (e && e.scrollWidth > e.clientWidth + 1) bad.push(sel + ' ' + e.scrollWidth + '>' + e.clientWidth);
      }
      return bad;
    })()`);
    ok('栏内文字没有被裁切', clipped.length === 0, clipped.join(' · ') || '无溢出');

    ok('战场画布充满可用高度', env.canvas && env.canvas[1] > env.vh * 0.7,
      env.canvas ? `画布 ${env.canvas[0]}×${env.canvas[1]}` : '无画布');

    // 相机视野：竖屏必须按「短边装 640 世界单位」算。
    // 旧实现把 1600×900 硬塞进竖屏，高度被撑到 2870（整个世界才 2700），
    // 一屏看光所有内容、蛇只有 10px —— 这条断言就是卡这个回归。
    const vs = await cdp.eval(`JSON.stringify(__poseSnake.viewSize())`);
    const view = typeof vs === 'string' ? JSON.parse(vs) : vs;
    ok('手机镜头不再被拉远', view && view.w <= 800 && view.h <= 1500 && view.perUnit >= 0.5,
      `视野 ${view.w}×${view.h} 世界单位 · 每单位 ${view.perUnit} CSS px`);

    // 3) 真走一遍开摄像头 → 姿态模型 → 举手准备
    await cdp.eval(`document.getElementById('startBtn').click()`);
    const camOn = await waitFor(async () => {
      const v = await cdp.eval(`(() => { const v = document.getElementById('video');
        return v && v.videoWidth > 0 ? { w: v.videoWidth, h: v.videoHeight, t: v.currentTime } : null; })()`);
      return v;
    }, { timeout: 30000, label: '摄像头画面' }).catch(() => null);
    ok('手机视口下摄像头成功出画', camOn && camOn.w > 0, camOn ? `${camOn.w}×${camOn.h}` : '无帧');

    const ready = await waitFor(() => cdp.eval('__poseSnake.poseReady'), {
      timeout: 90000, label: '姿态模型就绪'
    }).catch(() => false);
    ok('姿态模型加载完成（走 gzip 传输）', ready,
      ready ? `资源来源：${await cdp.eval('__poseSnake.assetSource')}` : '超时');

    // 分阶段计时：手机上要能看出「是下不动、还是编译/初始化挂住」
    const stageLog = await cdp.eval('__poseSnake.tracker.stageLog');
    ok('模型加载分阶段计时可见', Array.isArray(stageLog) && stageLog.length >= 2,
      Array.isArray(stageLog) ? stageLog.join(' → ') : String(stageLog));

    const phase = await waitFor(() => cdp.eval(`document.body.classList.contains('ready-phase')`), {
      timeout: 4000, interval: 80, label: '举手准备'
    }).catch(() => false);
    ok('进入举手准备环节', phase, phase ? 'body.ready-phase' : '未进入');

    const readyUI = await waitFor(() => cdp.eval(`(() => {
      const e = document.getElementById('camReady1');
      return e ? getComputedStyle(e).display !== 'none' : false;
    })()`), { timeout: 3000, interval: 80, label: '举手进度条' }).catch(() => false);
    ok('镜像框内显示举手进度条', readyUI === true, String(readyUI));

    // gzip 是否真的生效：看 wasm 的传输体积 vs 原始体积
    const wasm = netResponses.find((r) => /vision_wasm.*\.wasm$/.test(r.url));
    const enc = wasm ? (wasm.headers['content-encoding'] || wasm.headers['Content-Encoding'] || '') : '';
    const len = wasm ? Number(wasm.headers['content-length'] || wasm.headers['Content-Length'] || 0) : 0;
    ok('wasm 走 gzip 传输（手机首屏省一半时间）',
      !!wasm && enc.includes('gzip') && len > 0 && len < 4 * 1024 * 1024,
      wasm ? `${enc || '未压缩'} · ${Math.round(len / 1024)}KB（原始 8.99MB）` : '没有抓到 wasm 响应');

    // 4) 触摸：准备阶段点屏幕即开局
    await cdp.send('Input.dispatchTouchEvent', {
      type: 'touchStart', touchPoints: [{ x: VW / 2, y: VH / 2 }]
    });
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
    const started = await waitFor(() => cdp.eval('__poseSnake.started'), {
      timeout: 6000, label: '开局'
    }).catch(() => false);
    ok('点屏幕即可开局（手机没有空格键）', started, started ? '已进局' : '仍在准备');

    if (started) {
      const state = await cdp.eval('__poseSnake.game.state');
      ok('局内状态正常', state === 'playing', `state=${state}`);
      const snakes = await cdp.eval('__poseSnake.game.snakes.length');
      const ais = await cdp.eval(`__poseSnake.game.snakes.filter(s => !s.isPlayer).length`);
      ok('蛇群数量正确', snakes === 8 && ais === 7, `${snakes} 条蛇 / ${ais} 个 AI`);
    }

    // 5) 触摸滑动转向（真派发 touch 事件，不是直接改内部变量）
    const before = await cdp.eval(`(() => {
      const p = __poseSnake.game.player;
      return Math.round(Math.atan2(p.body[0].y - p.body[3].y, p.body[0].x - p.body[3].x) * 180 / Math.PI);
    })()`);
    // 从中心往下拖 → 应该朝下（90°）
    await cdp.send('Input.dispatchTouchEvent', {
      type: 'touchStart', touchPoints: [{ x: VW / 2, y: VH * 0.45 }]
    });
    for (const dy of [0.52, 0.6, 0.68]) {
      await cdp.send('Input.dispatchTouchEvent', {
        type: 'touchMove', touchPoints: [{ x: VW / 2, y: VH * dy }]
      });
      await sleep(30);
    }
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
    // 输入层先判：手指确实被解析成"朝下 90°"。这是触摸控制的核心契约，
    // 比读蛇头朝向精确得多（蛇身转弯时 head-body 连线在弧线上会滞后几帧）。
    const touchAng = await cdp.eval(`Math.round(__poseSnake.touch.angle * 180 / Math.PI)`);
    ok('滑动方向被解析为朝下', Math.abs(touchAng - 90) <= 10, `输入角度 ${touchAng}°`);
    // 再等蛇真的转过去（转向 8.5rad/s，理论 0.14s 到位；留足弧线滞后的余量）
    await sleep(900);
    const after = await cdp.eval(`(() => {
      const p = __poseSnake.game.player;
      return Math.round(Math.atan2(p.body[0].y - p.body[3].y, p.body[0].x - p.body[3].x) * 180 / Math.PI);
    })()`);
    const turned = Math.abs(after - 90) < 30 || Math.abs(after + 270) < 30;
    ok('手指下滑 → 蛇掉头朝下', turned, `朝向 ${before}° → ${after}°（目标 ≈90°）`);

    // 6) 横竖屏切换：同一套界面在 390×844 ↔ 844×390 都要能用。
    //    竖屏口径是「宽度 ≤ 620」，横屏口径是「高度 ≤ 620」，
    //    两边的 CSS 断点与 viewRectFor 必须同时切过去，否则会出现
    //    「界面按手机排、镜头按平板算」这种半吊子状态。
    const rotate = async (w, h) => {
      await cdp.send('Emulation.setDeviceMetricsOverride', { width: w, height: h, deviceScaleFactor: 3, mobile: true });
      await sleep(520);   // 等 resize + 一次 rAF，量到最终盒子
    };
    const layoutSnapshot = () => cdp.eval(`(() => {
      const bar = document.getElementById('uiBar').getBoundingClientRect();
      const c = document.getElementById('game');
      return {
        vw: innerWidth, vh: innerHeight,
        barH: Math.round(bar.height),
        camW: Math.round(document.getElementById('cam').getBoundingClientRect().width),
        hudW: Math.round(document.getElementById('hud').getBoundingClientRect().width),
        rankR: Math.round(document.getElementById('rankBlock').getBoundingClientRect().right),
        canvasCssH: Math.round(c.getBoundingClientRect().height),
        view: __poseSnake.viewSize()
      };
    })()`);

    const portrait = await layoutSnapshot();
    await rotate(VH, VW);                 // → 横屏 844×390
    const land = await layoutSnapshot();
    ok('旋转后视口真的换向', land.vw === VH && land.vh === VW, `${land.vw}×${land.vh}`);
    ok('横屏界面带压扁（不超 1/4 屏高）', land.barH <= land.vh * 0.25,
      `界面带 ${land.barH}px / 屏高 ${land.vh}px`);
    ok('横屏战场拿到高度', land.canvasCssH >= land.vh * 0.7,
      `画布高 ${land.canvasCssH}px / 屏高 ${land.vh}px`);
    ok('横屏三栏不溢出', land.rankR <= land.vw + 1, `名次右边界 ${land.rankR} / 视口 ${land.vw}`);
    ok('横屏倒计时反而更宽（宽度被利用起来）', land.hudW > portrait.hudW,
      `${portrait.hudW}px → ${land.hudW}px`);
    // 核心：旋转换向不能让蛇突然变大/变小。perUnit 是「每世界单位占多少 CSS px」，
    // 它跨方向稳定，才说明镜头是按画布短边收敛的，而不是照抄某个固定矩形。
    ok('旋转后镜头密度保持一致', Math.abs(land.view.perUnit - portrait.view.perUnit) <= 0.06,
      `竖屏 ${portrait.view.perUnit} → 横屏 ${land.view.perUnit} px/单位`);
    ok('横屏视野是横向铺开的', land.view.w > land.view.h,
      `视野 ${land.view.w}×${land.view.h} 世界单位`);

    const landClipped = await cdp.eval(`(() => {
      const bad = [];
      for (const sel of ['#uiBar', '#hud .stat .k', '#hud .stat .v', '#rankBlock', '.rank-k', '.rank-v']) {
        const e = document.querySelector(sel);
        if (e && e.scrollWidth > e.clientWidth + 1) bad.push(sel + ' ' + e.scrollWidth + '>' + e.clientWidth);
      }
      return bad;
    })()`);
    ok('横屏栏内文字没有被裁切', landClipped.length === 0, landClipped.join(' · ') || '无溢出');

    // 转回竖屏：既要恢复成竖屏尺寸，也要让后续触摸用例的坐标继续有效
    await rotate(VW, VH);
    const back = await layoutSnapshot();
    ok('转回竖屏后布局复原',
      back.vw === VW && Math.abs(back.view.perUnit - portrait.view.perUnit) <= 0.02 && back.barH === portrait.barH,
      `${back.vw}×${back.vh} · 界面带 ${back.barH}px · ${back.view.perUnit} px/单位`);

    // 7) 帧率采样（无 GPU 的软渲染，只当下限参考）
    await cdp.eval(`(() => {
      window.__fpsN = 0; window.__fpsT0 = performance.now();
      const tick = () => {
        window.__fpsN++;
        if (performance.now() - window.__fpsT0 < 1500) requestAnimationFrame(tick);
      };
      requestAnimationFrame(tick);
      return true;
    })()`);
    await sleep(1700);
    const fps = await cdp.eval(`Math.round(window.__fpsN / ((performance.now() - window.__fpsT0) / 1000))`);
    // 无头 Chrome 没有垂直同步，这个数字会超过 60，只能说明"循环没卡死"，不是手机性能基准
    ok('渲染循环持续在跑', fps >= 30, `${fps} 帧/秒（无头无 vsync，仅证明循环健康）`);

    // 7) 无报错
    ok('无未捕获异常 / console.error', errors.length === 0, errors.slice(0, 3).join(' | ') || '干净');
    ok('无资源加载失败', netFails.length === 0, netFails.slice(0, 3).join(' | ') || '干净');

    // 8) 截图
    if (WANT_SHOT) {
      const png = await cdp.screenshot();
      if (!existsSync(SHOT_DIR)) mkdirSync(SHOT_DIR, { recursive: true });
      const shot = join(SHOT_DIR, `mobile-run-${timestamp()}.png`);
      writeFileSync(shot, png);
      console.log(`\n  截图：${shot}`);
    }
  } finally {
    await browser.close();
    if (server) { try { server.kill(); } catch {} }
  }

  const failed = checks.filter((c) => !c.pass);
  console.log(`\n  ${checks.length - failed.length} ✓ / ${failed.length} ✗`);
  if (failed.length) {
    console.log('  失败项：');
    for (const f of failed) console.log(`    ✗ ${f.label}  ${f.detail}`);
  }
  process.exit(failed.length ? 1 : 0);
}

main().catch((e) => {
  console.error('\n移动端检查异常：', e.message);
  process.exit(1);
});
