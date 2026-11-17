/**
 * 启动耗时剖析：把「点开始 → 能玩」这段拆成可归因的几段
 * ------------------------------------------------------------
 * 用法：
 *   node tools/boot-timing.mjs                      # 本机 8443（改代码后的基线）
 *   node tools/boot-timing.mjs --url=<隧道地址>      # 真实公网条件
 *   node tools/boot-timing.mjs --runs=2             # 连跑两次，第二次看缓存命中
 *
 * 输出四块：
 *   1) 页面加载：导航 → load 事件
 *   2) 关键资源：wasm / 模型 / js 各自的耗时、传输量、是否命中浏览器缓存
 *   3) 模型初始化：识别库 / WASM 编译 / 模型创建（tracker.stageLog）
 *   4) 总账：点「开始游戏」到 body.ready-phase 的墙钟时间
 */
import { launchHeadless, openPage, sleep, waitFor, timestamp } from './cdp.mjs';

const args = Object.fromEntries(
  process.argv.slice(2).map((a) => {
    const [k, ...v] = a.replace(/^--/, '').split('=');
    return [k, v.length ? v.join('=') : true];
  })
);
const TARGET = args.url || 'https://127.0.0.1:8443/';
const RUNS = Number(args.runs || 1);
const VW = Number(args.w || 390);
const VH = Number(args.h || 844);
// 在标题画面停留多久再点开始。真实玩家要读规则、选人数，通常 2~5 秒，
// 这段时间正是资源预取的窗口；设 0 可以测"一打开就点"的最坏情况。
const IDLE = Number(args.idle ?? 3000);

const sec = (ms) => (ms / 1000).toFixed(2) + 's';

/** 跑一轮，返回这一轮的计时结果 */
async function oneRun(idx) {
  const { cdp, close } = await launchHeadless({
    width: VW, height: VH, debugPort: 9400 + idx,
    // 本机 8443 是自签证书，无头 Chrome 默认拒；隧道地址是真证书不受影响
    extraArgs: ['--ignore-certificate-errors', '--allow-insecure-localhost']
  });

  const req = new Map();   // requestId → { url, t0, status, fromCache }
  const timeline = [];     // 关键资源的完成记录

  cdp.on('Network.requestWillBeSent', (p) => {
    req.set(p.requestId, { url: p.request.url, t0: p.timestamp, type: p.type });
  });
  cdp.on('Network.responseReceived', (p) => {
    const r = req.get(p.requestId);
    if (!r) return;
    r.status = p.response.status;
    r.fromCache = !!p.response.fromDiskCache || !!p.response.fromMemoryCache;
    r.encoding = p.response.headers['content-encoding'] || '';
    r.length = Number(p.response.headers['content-length'] || 0);
    r.headers = p.response.headers;
  });
  cdp.on('Network.loadingFinished', (p) => {
    const r = req.get(p.requestId);
    if (!r) return;
    const dur = (p.timestamp - r.t0) * 1000;
    timeline.push({ ...r, dur });
  });

  try {
    await cdp.send('Emulation.setDeviceMetricsOverride', {
      width: VW, height: VH, deviceScaleFactor: 3, mobile: true
    });
    await cdp.send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 5 });

    const tNav = Date.now();
    await openPage(cdp, TARGET);
    const navMs = Date.now() - tNav;

    // 等页面初始化完成
    await waitFor(() => cdp.eval('!!window.__poseSnake'), { timeout: 15000, label: '__poseSnake' });

    // 模拟玩家在标题画面停留（这段时间用来预取资源）
    if (IDLE > 0) await sleep(IDLE);
    // 记录预热进度：命中缓存的话这里会显示已完成
    const warm = await cdp.eval(`(() => {
      const e = performance.getEntriesByType('resource')
        .filter(x => /\\.(task|wasm)$/.test(x.name))
        .map(x => ({ n: x.name.split('/').pop(), dur: Math.round(x.duration), size: x.transferSize }));
      return e;
    })()`);

    // 点「开始游戏」，量到进入举手准备（= 摄像头 + 模型都就绪）
    const tClick = Date.now();
    await cdp.eval(`document.getElementById('startBtn').click()`);
    await waitFor(() => cdp.eval(`document.body.classList.contains('ready-phase')`), {
      timeout: 90000, interval: 100, label: 'ready-phase'
    });
    const bootMs = Date.now() - tClick;

    const stageLog = await cdp.eval('__poseSnake.tracker.stageLog');
    const source = await cdp.eval('__poseSnake.tracker.assetSource');
    // 页面自己记的那份启动账（用户报"慢"时要看的就是这条）
    const lastBoot = await cdp.eval('JSON.stringify(__poseSnake.lastBoot)');

    // 页面侧的资源计时（含 DNS / 排队，和 CDP 的 loadingFinished 互为校验）
    const res = await cdp.eval(`(() => performance.getEntriesByType('resource').map(e => ({
      name: e.name.split('/').slice(-1)[0], start: Math.round(e.startTime), dur: Math.round(e.duration), size: e.transferSize
    })))()`);

    return { navMs, bootMs, timeline, stageLog, source, res, warm, lastBoot };
  } finally {
    await close();
  }
}

function report(r, idx) {
  console.log(`\n──────── 第 ${idx + 1} 轮 ────────`);
  console.log(`  页面加载（导航 → load）：${sec(r.navMs)}`);

  if (r.warm && r.warm.length) {
    console.log(`  标题画面期间预取（停顿 ${sec(IDLE)}）：` +
      r.warm.map((w) => `${w.n} ${sec(w.dur)}`).join(' · '));
  } else {
    console.log(`  标题画面期间预取：未发生（停顿 ${sec(IDLE)}）`);
  }

  const key = r.timeline
    .filter((t) => /\.(wasm|task|js|css)$/.test(t.url))
    .sort((a, b) => b.dur - a.dur)
    .slice(0, 8);
  if (key.length) {
    console.log('  耗时最长的资源（* = 缓存命中）：');
    for (const t of key) {
      const name = t.url.split('/').pop();
      // content-length 是压缩后的头部值，缓存命中时也会照原样出现，
      // 判断有没有真的走网络必须看 fromDiskCache / fromMemoryCache
      const tag = t.fromCache ? '缓存命中' : `${Math.round(t.length / 1024)}KB 走网络`;
      console.log(`    ${name.padEnd(34)} ${sec(t.dur).padStart(7)}  ${tag}`);
    }
  }

  console.log(`  模型初始化：${(r.stageLog || []).join(' → ') || '（无记录）'}`);
  console.log(`  资源来源：${r.source || '未知'}`);
  console.log(`  ▶ 点开始 → 可玩：${sec(r.bootMs)}`);
  if (r.lastBoot) {
    const lb = typeof r.lastBoot === 'string' ? JSON.parse(r.lastBoot) : r.lastBoot;
    console.log(`  页面自记（__poseSnake.lastBoot）：${sec(lb.ms)} · ${(lb.stages || []).join(' → ')}`);
  }
  return r.bootMs;
}

const results = [];
for (let i = 0; i < RUNS; i++) {
  results.push(report(await oneRun(i), i));
}

console.log('\n──────── 汇总 ────────');
results.forEach((ms, i) => console.log(`  第 ${i + 1} 轮启动：${sec(ms)}`));
if (results.length > 1) {
  const first = results[0];
  const later = results.slice(1);
  const avg = later.reduce((a, b) => a + b, 0) / later.length;
  console.log(`  首次 ${sec(first)} → 之后平均 ${sec(avg)}（缓存省下 ${sec(first - avg)}）`);
}
console.log(`\n  测试地址：${TARGET}`);
console.log(`  截图时间：${timestamp()}`);
