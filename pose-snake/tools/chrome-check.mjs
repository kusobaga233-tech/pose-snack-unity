#!/usr/bin/env node
/**
 * 改动后自动验收：起服务 → 在 Chrome 里打开 → 用 CDP 确认「真的能跑」
 * ============================================================
 * 每次改完代码跑这一条就够了：
 *
 *   node tools/chrome-check.mjs            # 起服务 + 打开可见 Chrome + 自检
 *   node tools/chrome-check.mjs --no-open  # 只自检，不弹窗口
 *   node tools/chrome-check.mjs --play     # 额外检查打包版 play.html
 *
 * 两个 Chrome 实例分工，互不打扰：
 *   1) 可见实例：用你平时的 profile（摄像头授权、调好的滑块都在），
 *      只负责「给你看、给你玩」，不参与断言。
 *   2) 无头实例：临时 profile + 假摄像头 + 独立调试端口，
 *      负责跑断言和截图；用完即删，不污染你的浏览器。
 *
 * 断言的就是"能玩"这件事本身：没有报错、首页按钮在、点了进局、
 * 状态机走到 playing、倒计时在走、自己会动、7 个 AI 都在、画面不是空白。
 */
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

import { findChrome, launchHeadless, openPage, waitFor, sleep, timestamp } from './cdp.mjs';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SHOT_DIR = join(ROOT, 'screenshots');

// ---------------- 参数 ----------------
const argv = process.argv.slice(2);
const has = (f) => argv.includes(f);
const opt = (name, def) => {
  const hit = argv.find((a) => a.startsWith(`--${name}=`));
  return hit ? hit.slice(name.length + 3) : def;
};

const PORT = Number(opt('port', 8123));
const OPEN = !has('--no-open');
const CHECK_PLAY = has('--play') || has('--both');
const DEBUG_PORT = Number(opt('debug-port', 9333));
const PAGE_TIMEOUT = Number(opt('timeout', 20000));

const BASE = `http://127.0.0.1:${PORT}`;

// ---------------- 1. 本地服务 ----------------
/** 端口有响应就算就绪；没有就自己拉一个 --no-browser 的 serve.py */
async function ensureServer() {
  const alive = async () => {
    try {
      const r = await fetch(`${BASE}/`, { signal: AbortSignal.timeout(1200) });
      return r.ok;
    } catch {
      return false;
    }
  };

  if (await alive()) return { reused: true };

  const py = process.platform === 'win32' ? 'python' : 'python3';
  // detached + ignore：验收脚本退出后服务还能活着（你要继续玩）；
  // 输出丢掉，避免父进程退出后管道断掉把 python 写崩。
  const child = spawn(py, ['serve.py', String(PORT), '--no-browser'], {
    cwd: ROOT,
    stdio: 'ignore',
    windowsHide: true,
    detached: true
  });

  await waitFor(alive, { timeout: 12000, label: 'serve.py 起来' });
  return { reused: false, child };
}

// ---------------- 2. 可见 Chrome（给你玩） ----------------
function openInChrome(url) {
  const exe = findChrome();
  if (!exe) return { ok: false, reason: '没找到 chrome.exe' };
  // 不指定 user-data-dir：用你平时的 profile，摄像头授权和滑块设置都还在。
  // Chrome 已在运行时会把这个 URL 交给现有实例，只多开一个标签页。
  const child = spawn(exe, ['--new-window', url], { detached: true, stdio: 'ignore' });
  child.unref();
  return { ok: true, exe };
}

// ---------------- 3. 无头自检 ----------------
async function selfCheck(pageUrl) {
  const errors = [];
  const consoleErrors = [];
  const failedRequests = [];
  const browser = await launchHeadless({ debugPort: DEBUG_PORT, width: 1600, height: 900 });
  const { cdp } = browser;

  try {
    cdp.on('Runtime.exceptionThrown', (p) => {
      const d = p.exceptionDetails;
      errors.push(d?.exception?.description || d?.text || '未捕获异常');
    });
    cdp.on('Runtime.consoleAPICalled', (p) => {
      if (p.type !== 'error') return;
      const text = (p.args || []).map((a) => a.value ?? a.description ?? '').join(' ');
      consoleErrors.push(text);
    });
    cdp.on('Network.loadingFailed', (p) => {
      // 主动取消/预检失败不算
      if (p.canceled || p.errorText === 'net::ERR_ABORTED') return;
      failedRequests.push(p.errorText);
    });

    await openPage(cdp, pageUrl, { timeout: PAGE_TIMEOUT });

    // ---- 3.1 首页：脚本跑起来了、按钮都在 ----
    const boot = await waitFor(async () => {
      const r = await cdp.eval(`(() => {
        const api = window.__poseSnake;
        const game = document.getElementById('game');
        return {
          api: !!api,
          canvasW: game ? game.width : 0,
          canvasH: game ? game.height : 0,
          quick: !!document.getElementById('quickPlayBtn'),
          cam: !!document.getElementById('startBtn')
        };
      })()`);
      return r.api && r.canvasW > 300 ? r : null;
    }, { timeout: 15000, label: '首页初始化' });

    // ---- 3.2 点「直接开玩」：进局 ----
    // 这个检查里玩家是一动不动的靶子，AI 压迫档下 1~2 秒就可能撞上来把它咬死，
    // 那属于玩法正常而非故障。给它一个超长无敌期，让断言专注在「主循环在跑」。
    await cdp.eval(`(() => {
      document.getElementById('quickPlayBtn').click();
      const p = window.__poseSnake.game.player;
      if (p) p.immuneUntil = 1e12;
    })()`);

    const play = await waitFor(async () => {
      const r = await cdp.eval(`(() => {
        const a = window.__poseSnake, g = a.game, p = g.player;
        if (p) p.immuneUntil = 1e12;   // 每帧兜底，防止进局瞬间被撞
        return {
          started: a.started,
          state: g.state,
          alive: !!p && p.alive,
          len: p ? p.body.length : 0,
          snakes: g.snakes.length,
          ais: g.brains ? g.brains.length : 0,
          roundLeft: g.roundLeft,
          time: g.time
        };
      })()`);
      return r.state === 'playing' && r.alive && r.snakes === 8 ? r : null;
    }, { timeout: 12000, label: '进入局内' });

    const t1 = play.time;
    // 等 1.6 秒看真实推进：时间在涨、倒计时在减、蛇在动、没有突然报错
    await sleep(1600);
    const later = await cdp.eval(`(() => {
      const g = window.__poseSnake.game, p = g.player;
      const h = p && p.body[0];
      return {
        state: g.state,
        time: g.time,
        roundLeft: g.roundLeft,
        len: p ? p.body.length : 0,
        alive: !!p && p.alive,
        x: h ? h.x : 0,
        y: h ? h.y : 0,
        // NPC 蛇头造型：每局洗牌分配，一局之内 7 只 AI 必须互不重复
        headStyles: g.snakes.filter((s) => !s.isPlayer).map((s) => s.headStyle)
      };
    })()`);

    // ---- 3.3 截图：证明画面不是空白 ----
    mkdirSync(SHOT_DIR, { recursive: true });
    const shotPath = join(SHOT_DIR, `auto-check-${timestamp()}.png`);
    writeFileSync(shotPath, await cdp.screenshot());

    // ---- 3.4 结算舞台：8 条蛇必须压在「屏宽 60%」上并整体居中 ----
    // 顺便验证底部成绩牌跟着一起收窄，8 个格子的中心能一一落在蛇身上。
    const stage = await cdp.eval(`(() => {
      const a = window.__poseSnake;
      a.forceFinish();
      a.skipResultStage();
      const d = a.resultStage;
      const rows = document.getElementById('resultRows');
      const box = rows ? rows.getBoundingClientRect() : null;
      const lanes = d.lanes || [];
      return {
        active: d.active,
        viewW: d.viewW,
        laneSpan: d.laneSpan,
        spanPx: d.spanPx,
        left: lanes.length ? lanes[0].x : 0,
        right: lanes.length ? lanes[lanes.length - 1].x : 0,
        rowsW: box ? box.width : 0
      };
    })()`);

    // ---- 3.4 汇总断言 ----
    const checks = [];
    const ok = (name, pass, detail = '') => checks.push({ name, pass, detail });

    ok('页面加载无未捕获异常', errors.length === 0, errors.slice(0, 3).join(' | '));
    ok('控制台无 error', consoleErrors.length === 0, consoleErrors.slice(0, 3).join(' | '));
    ok('无资源加载失败', failedRequests.length === 0, failedRequests.slice(0, 3).join(' | '));
    ok('调试接口就位', boot.api, '__poseSnake');
    ok('画布尺寸正常', boot.canvasW > 300 && boot.canvasH > 200, `${boot.canvasW}×${boot.canvasH}`);
    ok('首页两个入口都在', boot.quick && boot.cam, '直接开玩 / 开启摄像头');
    ok('点击后进入局内', play.state === 'playing' && play.alive, `state=${play.state}`);
    ok('8 条蛇齐了', play.snakes === 8, `snakes=${play.snakes}`);
    ok('7 个 AI 在跑', play.ais === 7, `brains=${play.ais}`);
    // 造型分配：7 只都拿到、且不重复；玩家不带造型（应为 null / 不在列表里）
    {
      const hs = later.headStyles || [];
      const uniq = new Set(hs.filter(Boolean));
      ok('NPC 蛇头造型不重复', hs.length === 7 && hs.every(Boolean) && uniq.size === 7, hs.join(' · '));
    }
    ok('倒计时在走', later.roundLeft < play.roundLeft, `${play.roundLeft.toFixed(2)} → ${later.roundLeft.toFixed(2)}`);
    ok('模拟时间前进', later.time > t1, `${t1.toFixed(2)}s → ${later.time.toFixed(2)}s`);
    ok('状态机仍是 playing', later.state === 'playing', `state=${later.state}`);
    ok('蛇还活着', later.alive, later.alive ? '' : '玩家已死亡');

    // 结算列宽：首列心 → 末列心 = 屏宽 × laneSpan（大屏 60%），且左右留白对称。
    {
      const ratio = stage.viewW ? stage.spanPx / stage.viewW : 0;
      const mid = (stage.left + stage.right) / 2;
      ok('结算 8 列跨度 = 屏宽 60%',
        Math.abs(ratio - stage.laneSpan) < 0.01 && Math.abs(ratio - 0.6) < 0.01,
        `${(ratio * 100).toFixed(1)}%`);
      ok('结算 8 列整体居中',
        Math.abs(mid - stage.viewW / 2) < 1.5,
        `群中心 ${mid.toFixed(1)} / 屏中 ${(stage.viewW / 2).toFixed(1)}`);
      // 成绩牌 8 个格子要等宽，所以牌宽 = 跨度 × n/(n-1)，格子中心才落在蛇身上
      const wantRowsW = stage.viewW * stage.laneSpan * 8 / 7;
      ok('成绩牌与蛇列对齐',
        Math.abs(stage.rowsW - wantRowsW) < 3,
        `牌宽 ${stage.rowsW.toFixed(1)} / 期望 ${wantRowsW.toFixed(1)}`);
    }
    ok('截图已生成', existsSync(shotPath), shotPath);

    // ---- 3.5 双人模式：分屏五栏 + 双玩家数据 + 举手计时隔离 ----
    // 切到 2 人后场上仍是 8 条蛇（2 真人 + 6 AI）；界面带变五栏，
    // 中间倒计时框只有一个，名次框分列两侧，两个镜像框分居左右。
    const split = await cdp.eval(`(() => {
      const a = window.__poseSnake;
      a.setPlayers(2);
      a.start();
      for (const p of a.game.players) p.immuneUntil = 1e12;

      const box = (sel) => {
        const el = document.querySelector(sel);
        if (!el) return null;
        const r = el.getBoundingClientRect();
        const cs = getComputedStyle(el);
        return {
          cx: r.left + r.width / 2, w: r.width, h: r.height,
          l: r.left, r: r.right,
          vis: cs.display !== 'none' && cs.visibility !== 'hidden' && r.width > 4 && r.height > 4
        };
      };

      // 举手计时必须按人隔离：一个人举满 1 秒，另一个不该被一起带上去
      const now = performance.now();
      a.tracker.slots[0]._raiseStartAt = now - 1300;
      a.tracker.slots[0].raiseTimer = 1.3;
      a.tracker.slots[1]._raiseStartAt = now - 300;
      a.tracker.slots[1].raiseTimer = 0.3;
      const raise = {
        slots: a.tracker.slots.length,
        ok1: a.tracker.raiseConfirmedOf(0, 1.0),
        ok2: a.tracker.raiseConfirmedOf(1, 1.0),
        t1: a.tracker.raiseTimerOf(0),
        t2: a.tracker.raiseTimerOf(1)
      };
      a.tracker.resetRaise();

      return {
        players: a.game.players.length,
        snakes: a.game.snakes.length,
        ais: a.game.brains.length,
        names: a.game.players.map((p) => p.name).join(' / '),
        colors: a.game.players.map((p) => p.color),
        split: document.body.dataset.split,
        hudCount: document.querySelectorAll('#uiBar #hud').length,
        cam1: box('#cam'), cam2: box('#cam2'),
        rank1: box('#rankBlock'), rank2: box('#rankBlock2'),
        hud: box('#hud'),
        innerW: window.innerWidth,
        padMove: (document.getElementById('padMove') || {}).textContent || '',
        raise
      };
    })()`);

    // 双人局也留一张图，方便目检分屏与五栏
    await sleep(500);
    const splitShot = join(SHOT_DIR, `auto-check-split-${timestamp()}.png`);
    writeFileSync(splitShot, await cdp.screenshot());

    ok('双人 = 2 真人 + 6 AI 仍补满 8 蛇',
      split.players === 2 && split.snakes === 8 && split.ais === 6,
      `玩家 ${split.players} / 蛇 ${split.snakes} / AI ${split.ais} · ${split.names}`);
    ok('两位玩家配色不同', new Set(split.colors).size === 2, split.colors.join(' · '));
    ok('布局切到分屏', split.split === '2', `data-split=${split.split}`);
    ok('中间倒计时框只有一个', split.hudCount === 1, `#hud × ${split.hudCount}`);
    ok('双人键位提示区分 1P / 2P',
      split.padMove.includes('1P') && split.padMove.includes('2P'),
      split.padMove.replace(/\s+/g, ' ').trim());
    {
      // 五栏从左到右：镜像框1 → 名次1 → 倒计时 → 名次2 → 镜像框2
      const all = [split.cam1, split.rank1, split.hud, split.rank2, split.cam2];
      const visAll = all.every((b) => b && b.vis);
      const order = visAll
        && split.cam1.cx < split.rank1.cx
        && split.rank1.cx < split.hud.cx
        && split.hud.cx < split.rank2.cx
        && split.rank2.cx < split.cam2.cx;
      ok('五栏齐全且左→右排序正确', visAll && order,
        all.map((b) => (b ? Math.round(b.cx) : '缺失')).join(' < '));
      // 窄窗口最容易把右侧镜像框挤出屏幕，这里守住不溢出
      ok('五栏不溢出视口',
        visAll && split.cam1.l >= -1 && split.cam2.r <= split.innerW + 1,
        `左 ${Math.round(split.cam1.l)} / 右 ${Math.round(split.cam2.r)} / 窗宽 ${split.innerW}`);
    }
    ok('两位玩家举手计时互不干扰',
      split.raise.slots === 2 && split.raise.ok1 && !split.raise.ok2,
      `P1 ${split.raise.t1.toFixed(2)}s→${split.raise.ok1} · P2 ${split.raise.t2.toFixed(2)}s→${split.raise.ok2}`);
    ok('双人分屏截图已生成', existsSync(splitShot), splitShot);

    // ---- 3.6 双人结算：结果行 = 2 位真人，8 列布局不变 ----
    const splitResult = await cdp.eval(`(() => {
      const a = window.__poseSnake;
      a.forceFinish();
      a.skipResultStage();
      const rr = a.roundResult || {};
      const rows = document.querySelectorAll('#resultRows .result-row');
      return {
        players: (rr.players || []).length,
        names: (rr.players || []).map((p) => p.name).join(' / '),
        rows: rows.length,
        avatars: document.querySelectorAll('#resultRows .r-avatar').length,
        spanPx: a.resultStage.spanPx,
        viewW: a.resultStage.viewW,
        laneSpan: a.resultStage.laneSpan
      };
    })()`);
    ok('双人结算含 2 位真人成绩', splitResult.players === 2, splitResult.names);
    ok('双人结算仍是 8 列', splitResult.rows === 8, `rows=${splitResult.rows}`);
    {
      const ratio = splitResult.viewW ? splitResult.spanPx / splitResult.viewW : 0;
      ok('双人结算列宽仍是屏宽 60%',
        Math.abs(ratio - splitResult.laneSpan) < 0.01 && Math.abs(ratio - 0.6) < 0.01,
        `${(ratio * 100).toFixed(1)}% · 头像 ${splitResult.avatars} 个`);
    }

    // ---- 3.7 结算头像：接管视频帧 → 注入 landmarks → 验证裁切链路 ----
    // 无头环境里没有真人，所以自己造一帧「画出来的人脸」：
    // 深色底 + 肤色圆脸 + 两只眼睛。裁出来的方图能直接目检裁切框对没对准头。
    await cdp.eval(`(() => {
      const cv = document.createElement('canvas');
      cv.width = 640;
      cv.height = 480;
      const g = cv.getContext('2d');
      g.fillStyle = '#241633';
      g.fillRect(0, 0, 640, 480);
      g.fillStyle = '#E8C9A0';
      g.beginPath();
      g.arc(320, 200, 70, 0, Math.PI * 2);
      g.fill();
      g.fillStyle = '#12101A';
      g.beginPath(); g.arc(295, 185, 9, 0, Math.PI * 2); g.fill();
      g.beginPath(); g.arc(345, 185, 9, 0, Math.PI * 2); g.fill();
      const v = document.getElementById('video');
      v.srcObject = cv.captureStream(30);
      v.play();
      return true;
    })()`);
    await sleep(400);

    const avatar = await cdp.eval(`(() => {
      const a = window.__poseSnake;
      const v = document.getElementById('video');
      // landmarks 用镜像坐标（和镜像框里看到的口径一致）：
      // 0 鼻子 / 7 左耳 / 8 右耳 / 11 左肩 / 12 右肩
      const mk = (px, py, vv = 0.95) => ({ px, py, v: vv });
      const lm = [];
      for (let i = 0; i < 25; i++) lm.push(mk(0, 0, 0));
      lm[0] = mk(320, 200);
      lm[7] = mk(255, 200);
      lm[8] = mk(385, 200);
      lm[11] = mk(230, 400);
      lm[12] = mk(410, 400);
      a.tracker.signals[0].landmarks = lm;
      const url = a.captureAvatar(0);
      return { len: url.length, vw: v.videoWidth, vh: v.videoHeight, url };
    })()`);

    const avatarPath = join(SHOT_DIR, `avatar-check-${timestamp()}.jpg`);
    ok('结算头像裁切链路可用',
      !!avatar.url && avatar.len > 2000 && avatar.url.startsWith('data:image/jpeg;base64,'),
      `${avatar.vw}×${avatar.vh} 帧 → ${avatar.len} 字节`);
    if (avatar.url && avatar.url.startsWith('data:')) {
      writeFileSync(avatarPath, Buffer.from(avatar.url.split(',')[1], 'base64'));
      ok('头像样张已生成', existsSync(avatarPath), avatarPath);
    }

    const passed = checks.every((c) => c.pass);
    return { passed, checks, shotPath, splitShot, avatarPath, later, play, split };
  } finally {
    await browser.close();
  }
}

// ---------------- 主流程 ----------------
const say = (s = '') => console.log(s);

(async () => {
  const t0 = Date.now();
  say('='.repeat(58));
  say('  Pose Snake · 改动后自动验收');
  say('='.repeat(58));

  // 先确认 Chrome 在，省得白起服务
  if (!findChrome()) {
    say('  ✗ 没找到 chrome.exe');
    process.exitCode = 1;
    return;
  }

  const srv = await ensureServer();
  say(`  ✓ 本地服务 ${srv.reused ? '已存在，复用' : '已启动'}：${BASE}`);

  const results = [];
  const targets = [{ label: 'index.html（开发版）', url: `${BASE}/` }];
  if (CHECK_PLAY) targets.push({ label: 'play.html（单文件版）', url: `${BASE}/play.html` });

  for (const t of targets) {
    try {
      const r = await selfCheck(t.url);
      results.push({ ...t, ...r });
      say('');
      say(`  【${t.label}】${r.passed ? '通过' : '失败'}`);
      for (const c of r.checks) {
        say(`    ${c.pass ? '✓' : '✗'} ${c.name}${c.detail ? `  · ${c.detail}` : ''}`);
      }
      say(`    画面：${r.shotPath}`);
      if (r.splitShot) say(`    分屏：${r.splitShot}`);
      if (r.avatarPath && existsSync(r.avatarPath)) say(`    头像：${r.avatarPath}`);
    } catch (e) {
      results.push({ ...t, passed: false, error: e.message });
      say('');
      say(`  【${t.label}】失败：${e.message}`);
    }
  }

  // 给你看的那一扇窗
  const allPass = results.every((r) => r.passed);
  if (OPEN && allPass) {
    const o = openInChrome(`${BASE}/`);
    say('');
    say(o.ok ? '  ✓ 已在 Chrome 打开，可以直接开玩' : `  ! 打开 Chrome 失败：${o.reason}`);
  } else if (OPEN) {
    say('');
    say('  ! 自检未通过，先不打开窗口');
  }

  say('');
  say(`  ${allPass ? '结论：可运行 ✓' : '结论：有问题 ✗'}  ·  用时 ${((Date.now() - t0) / 1000).toFixed(1)}s`);
  say('='.repeat(58));

  process.exitCode = allPass ? 0 : 1;

  // 服务怎么处置：
  //   要给你玩（OPEN）→ 留着，否则页面刷新就断了；脱离父进程避免随终端退出
  //   只做自检        → 收掉，不留后台进程
  if (srv.child) {
    if (OPEN) {
      srv.child.unref();
      say(`  服务保持运行：${BASE}（关闭对应的 python 窗口即可停止）`);
    } else {
      try { srv.child.kill(); } catch {}
    }
  }
})().catch((e) => {
  console.error('验收脚本自身出错：', e);
  process.exitCode = 1;
});
