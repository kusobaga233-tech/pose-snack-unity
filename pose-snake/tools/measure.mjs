#!/usr/bin/env node
/**
 * 结算界面尺寸测量：把结果态各块 DOM 的像素高度 / 位置打印出来
 * ------------------------------------------------------------
 * 用来确认「顶部标题占多少、底部成绩牌占多少、给蛇留了多少」，
 * 改完 CSS 前后各跑一次就能看出让出了多少空间。
 *
 *   node tools/measure.mjs
 *   node tools/measure.mjs --w=1600 --h=900
 */
import { spawn } from 'node:child_process';
import { dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

import { launchHeadless, openPage, waitFor, sleep } from './cdp.mjs';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));

/** 端口没服务就拉一个（与 chrome-check 同款：detached，本脚本退出后仍可用） */
async function ensureServer(port) {
  try {
    const r = await fetch(`http://127.0.0.1:${port}/`, { signal: AbortSignal.timeout(1200) });
    if (r.ok) return;
  } catch { /* 没服务，继续拉起 */ }
  const py = process.platform === 'win32' ? 'python' : 'python3';
  const child = spawn(py, ['serve.py', String(port), '--no-browser'], {
    cwd: ROOT, stdio: 'ignore', windowsHide: true, detached: true
  });
  child.unref();
  for (let i = 0; i < 40; i++) {
    await sleep(200);
    try {
      const r = await fetch(`http://127.0.0.1:${port}/`, { signal: AbortSignal.timeout(800) });
      if (r.ok) return;
    } catch { /* 再等一会儿 */ }
  }
  throw new Error('本地服务没起来');
}

const argv = process.argv.slice(2);
const num = (name, def) => {
  const hit = argv.find((a) => a.startsWith(`--${name}=`));
  return hit ? Number(hit.slice(name.length + 3)) : def;
};
const PORT = num('port', 8123);
const VW = num('w', 1600);
const VH = num('h', 900);

const browser = await launchHeadless({ debugPort: 9344, width: VW, height: VH });
try {
  await ensureServer(PORT);
  const cdp = browser.cdp;
  await openPage(cdp, `http://127.0.0.1:${PORT}/`);
  await waitFor(() => cdp.eval('!!window.__poseSnake && !!window.__poseSnake.game'), { timeout: 15000 });
  await cdp.eval(`document.getElementById('quickPlayBtn').click()`);
  await waitFor(() => cdp.eval(`window.__poseSnake.game.state === 'playing'`), { timeout: 12000 });
  await cdp.eval(`__poseSnake.game.player.grow(60)`);
  await cdp.eval(`__poseSnake.forceFinish()`);
  await cdp.eval(`__poseSnake.skipResultStage()`);
  await sleep(700);

  const out = await cdp.eval(`(() => {
    const q = (sel) => {
      const el = document.querySelector(sel);
      if (!el) return null;
      const r = el.getBoundingClientRect();
      return { top: +r.top.toFixed(1), bottom: +r.bottom.toFixed(1), w: +r.width.toFixed(1), h: +r.height.toFixed(1) };
    };
    const c = document.querySelector('canvas');
    const st = __poseSnake.resultStage && __poseSnake.resultStage.debug;
    return {
      viewport: { w: innerWidth, h: innerHeight },
      canvas: c ? { w: c.clientWidth, h: c.clientHeight } : null,
      top: q('.result-top'),
      rows: q('.result-rows'),
      row: q('.result-row'),
      bottom: q('.result-bottom'),
      actions: q('.result-actions'),
      stage: st ? { lift: st.lift, liftScreens: st.liftScreens, unit: st.unit, maxHeight: st.maxHeight } : null,
      bg: {
        bottom: getComputedStyle(document.querySelector('.result-bottom')).backgroundImage,
        row: getComputedStyle(document.querySelector('.result-row')).backgroundColor
      }
    };
  })()`);
  console.log(JSON.stringify(out, null, 2));
} finally {
  await browser.close();
}
