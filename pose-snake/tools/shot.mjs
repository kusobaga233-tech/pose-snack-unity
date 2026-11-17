#!/usr/bin/env node
/**
 * 无头截图工具：进局 → 执行一段页面脚本 → 截图
 * ============================================================
 * 用来做「改前 / 改后」对比图，不污染浏览器 profile，也不用手动摆姿势。
 *
 *   node tools/shot.mjs --out=girth-16
 *   node tools/shot.mjs --out=girth-120 --js="__poseSnake.game.player.grow(104)" --wait=900
 *   node tools/shot.mjs --out=center --js="__poseSnake.setCenterXManual(0.1)"
 *
 * 参数：
 *   --out=名字        文件名前缀（必填），存到 screenshots/<名字>-<时间>.png
 *   --js=代码         截图前在页面里执行（可选，可多次给，按顺序执行）
 *   --wait=毫秒       执行完再等多久让画面稳定（默认 700）
 *   --full            截整个窗口（默认同样截窗口；保留参数便于以后切视口）
 *   --url=地址        默认 http://127.0.0.1:<port>/
 *   --page=路径       改为截某个静态页（相对项目根），不进局、不点「直接开玩」
 *   --port=8123      本地服务端口（没起会自动拉起 serve.py --no-browser）
 *   --w=1600 --h=900  无头窗口尺寸（截预览页时要和页面尺寸对齐）
 *   --mobile          按手机设备的视口渲染（--w/--h 即手机分辨率，DPR=3、开触摸）
 *                     不加这个参数时 --w 会被 Chrome 的窗口最小宽度（约 512）顶住
 */
import { spawn } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

import { findChrome, launchHeadless, openPage, waitFor, sleep, timestamp } from './cdp.mjs';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SHOT_DIR = join(ROOT, 'screenshots');

const argv = process.argv.slice(2);
const opt = (name, def) => {
  const hit = argv.find((a) => a.startsWith(`--${name}=`));
  return hit ? hit.slice(name.length + 3) : def;
};
const opts = (name) => argv.filter((a) => a.startsWith(`--${name}=`)).map((a) => a.slice(name.length + 3));

const OUT = opt('out', '');
const PORT = Number(opt('port', 8123));
const WAIT = Number(opt('wait', 700));
const SCRIPTS = opts('js');
const PAGE = opt('page', '');
const VW = Number(opt('w', 1600));
const VH = Number(opt('h', 900));
const MOBILE = argv.includes('--mobile');
// --stay：停在标题画面不进局（验手机 / 横屏标题排版时用，进局会把 overlay 藏起来）
const STAY = argv.includes('--stay');
// --players=2：进局前先切成双人分屏（必须在 startGame 之前，人数决定建几条蛇）
const PLAYERS = Number(opt('players', 0));
const URL = opt('url', `http://127.0.0.1:${PORT}/${PAGE}`);

/** 端口没服务就拉一个（与 chrome-check 同款：detached，退出后仍可用） */
async function ensureServer() {
  const alive = async () => {
    try {
      const r = await fetch(`http://127.0.0.1:${PORT}/`, { signal: AbortSignal.timeout(1200) });
      return r.ok;
    } catch {
      return false;
    }
  };
  if (await alive()) return null;
  const py = process.platform === 'win32' ? 'python' : 'python3';
  const child = spawn(py, ['serve.py', String(PORT), '--no-browser'], {
    cwd: ROOT, stdio: 'ignore', windowsHide: true, detached: true
  });
  await waitFor(alive, { timeout: 12000, label: 'serve.py 起来' });
  return child;
}

(async () => {
  if (!OUT) {
    console.error('缺少 --out=名字');
    process.exitCode = 2;
    return;
  }
  if (!findChrome()) {
    console.error('没找到 chrome.exe');
    process.exitCode = 1;
    return;
  }

  const server = await ensureServer();
  const browser = await launchHeadless({ debugPort: Number(opt('debug-port', 9334)), width: VW, height: VH });

  try {
    const { cdp } = browser;
    await openPage(cdp, URL);

    // 手机视口：Chrome 窗口本身有最小宽度，靠改窗口尺寸模拟不出 390px 的手机，
    // 必须走 Emulation 覆盖设备参数（DPR 3 + 触摸），页面才会按真机重新布局。
    if (MOBILE) {
      await cdp.send('Emulation.setDeviceMetricsOverride', {
        width: VW, height: VH, deviceScaleFactor: 3, mobile: true
      });
      await cdp.send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 5 });
      await sleep(400);
      console.log(`  · 手机视口 ${VW}×${VH} · DPR 3 · 触摸已开`);
    }

    if (PAGE) {
      // 静态预览页：不需要进局，等画布出现即可
      await waitFor(() => cdp.eval(`!!document.querySelector('canvas')`), {
        timeout: 15000, label: '预览页画布'
      });
      // 预览页通常比窗口高：把视口直接改成画布实际尺寸，否则底部会被裁掉。
      // --mobile 已经按手机分辨率设好了视口，这里不能再用画布尺寸盖回去。
      if (!MOBILE) {
        const box = await cdp.eval(`(() => {
          const c = document.querySelector('canvas');
          return { w: Math.ceil(c.clientWidth), h: Math.ceil(c.clientHeight) };
        })()`);
        await cdp.send('Emulation.setDeviceMetricsOverride', {
          width: box.w, height: box.h, deviceScaleFactor: 1, mobile: false
        });
        await sleep(320);
        console.log(`  · 预览页视口 ${box.w}×${box.h}`);
      }
    } else if (STAY) {
      // 标题画面：等 overlay 展示出来即可，不点「直接开玩」
      await waitFor(() => cdp.eval(`!!window.__poseSnake && !document.getElementById('overlay').classList.contains('hidden')`), {
        timeout: 15000, label: '标题画面'
      });
      if (PLAYERS) await cdp.eval(`__poseSnake.setPlayers(${PLAYERS})`);
    } else {
      // 进局：直接开玩（键盘模式），避免依赖摄像头
      await waitFor(() => cdp.eval(`!!window.__poseSnake && !!window.__poseSnake.game`), {
        timeout: 15000, label: '首页初始化'
      });
      // 人数必须在开局前定：startGame 会按当前人数决定建几条蛇
      if (PLAYERS) await cdp.eval(`__poseSnake.setPlayers(${PLAYERS})`);
      await cdp.eval(`document.getElementById('quickPlayBtn').click()`);
      await waitFor(() => cdp.eval(`window.__poseSnake.game.state === 'playing'`), {
        timeout: 12000, label: '进入局内'
      });
    }

    // 依次执行传入的脚本片段（比如把玩家拉长到 120 节）
    for (const code of SCRIPTS) {
      const r = await cdp.eval(code);
      console.log(`  · 执行：${code}${r === undefined ? '' : ` → ${JSON.stringify(r)}`}`);
    }

    await sleep(WAIT);

    const info = PAGE ? null : await cdp.eval(`(() => {
      const g = window.__poseSnake.game, p = g.player;
      return { len: p ? p.body.length : 0, alive: !!p && p.alive, radius: window.__poseSnake.radiusOf(p ? p.body.length : 16) };
    })()`);

    mkdirSync(SHOT_DIR, { recursive: true });
    const file = join(SHOT_DIR, `${OUT}-${timestamp()}.png`);
    writeFileSync(file, await cdp.screenshot());
    if (info) {
      console.log(`  · 玩家 ${info.len} 节 · 半径 ${info.radius.toFixed(1)}px · 存活 ${info.alive}`);
    }
    console.log(`  ✓ 截图：${file}`);
  } finally {
    await browser.close();
    if (server) {
      try { server.unref(); } catch {}
    }
  }
})().catch((e) => {
  console.error('截图失败：', e.message);
  process.exitCode = 1;
});
