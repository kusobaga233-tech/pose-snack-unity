/**
 * 极简 CDP 客户端 + 无头 Chrome 启动器
 * ------------------------------------------------------------
 * 为什么不用 Playwright：项目只需要「打开页面 / 求值 / 截图 / 收异常」这四件事，
 * Node 22 自带 WebSocket，直接连 Chrome DevTools Protocol 就够了，零依赖、秒启动。
 * 供 tools/chrome-check.mjs（自动验收）与 tools/shot.mjs（截图对比）共用。
 */
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';

export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** 找 Chrome：优先环境变量，其次三个标准安装路径 */
export function findChrome() {
  const cands = [
    process.env.CHROME_PATH,
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    join(process.env.LOCALAPPDATA || '', 'Google\\Chrome\\Application\\chrome.exe')
  ].filter(Boolean);
  return cands.find((p) => existsSync(p)) || null;
}

/** 轮询直到 fn() 返回真值（或超时） */
export async function waitFor(fn, { timeout = 15000, interval = 150, label = '条件' } = {}) {
  const t0 = Date.now();
  let lastErr;
  while (Date.now() - t0 < timeout) {
    try {
      const v = await fn();
      if (v) return v;
    } catch (e) {
      lastErr = e;
    }
    await sleep(interval);
  }
  throw new Error(`等待超时（${timeout}ms）：${label}${lastErr ? ` · ${lastErr.message}` : ''}`);
}

/** DevTools Protocol 的最小实现：send / on / eval */
export class CDP {
  constructor(ws) {
    this.ws = ws;
    this.id = 0;
    this.pending = new Map();
    this.handlers = new Map();
    ws.addEventListener('message', (ev) => {
      const msg = JSON.parse(ev.data);
      if (msg.id && this.pending.has(msg.id)) {
        const { resolve, reject } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        msg.error ? reject(new Error(msg.error.message)) : resolve(msg.result);
        return;
      }
      if (msg.method) {
        for (const fn of this.handlers.get(msg.method) || []) fn(msg.params);
      }
    });
  }

  static async connect(wsUrl) {
    const ws = new WebSocket(wsUrl);
    await new Promise((resolve, reject) => {
      ws.addEventListener('open', resolve, { once: true });
      ws.addEventListener('error', () => reject(new Error('CDP 连接失败')), { once: true });
    });
    return new CDP(ws);
  }

  send(method, params = {}) {
    const id = ++this.id;
    this.ws.send(JSON.stringify({ id, method, params }));
    return new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject });
      setTimeout(() => {
        if (this.pending.delete(id)) reject(new Error(`CDP 超时：${method}`));
      }, 15000);
    });
  }

  on(method, fn) {
    if (!this.handlers.has(method)) this.handlers.set(method, []);
    this.handlers.get(method).push(fn);
  }

  /** 在页面里求值，返回纯数据 */
  async eval(expression) {
    const r = await this.send('Runtime.evaluate', {
      expression,
      returnByValue: true,
      awaitPromise: true
    });
    if (r.exceptionDetails) {
      throw new Error(r.exceptionDetails.exception?.description || '页面求值抛错');
    }
    return r.result.value;
  }

  /** 截图并返回 PNG buffer */
  async screenshot() {
    const shot = await this.send('Page.captureScreenshot', { format: 'png' });
    return Buffer.from(shot.data, 'base64');
  }

  close() {
    try { this.ws.close(); } catch {}
  }
}

/**
 * 起一个无头 Chrome 并连接它的页面 target
 * @param {{debugPort?: number, width?: number, height?: number}} opts
 * @returns {Promise<{cdp: CDP, close: () => Promise<void>}>}
 */
export async function launchHeadless({ debugPort = 9333, width = 1600, height = 900, extraArgs = [] } = {}) {
  const exe = findChrome();
  if (!exe) throw new Error('没找到 Chrome，无法自检');

  const profile = join(tmpdir(), `posesnake-check-${Date.now()}`);
  mkdirSync(profile, { recursive: true });

  const chrome = spawn(exe, [
    '--headless=new',
    `--remote-debugging-port=${debugPort}`,
    `--user-data-dir=${profile}`,
    '--no-first-run',
    '--no-default-browser-check',
    '--disable-extensions',
    '--disable-background-networking',
    '--disable-sync',
    // 无头环境没有真摄像头：给个假设备，保证 getUserMedia 这条路径也能走通
    '--use-fake-ui-for-media-stream',
    '--use-fake-device-for-media-stream',
    '--autoplay-policy=no-user-gesture-required',
    `--window-size=${width},${height}`,
    '--hide-scrollbars',
    ...extraArgs,
    'about:blank'
  ], { stdio: ['ignore', 'ignore', 'ignore'], windowsHide: true });

  let cdp;
  try {
    const target = await waitFor(async () => {
      const r = await fetch(`http://127.0.0.1:${debugPort}/json/list`, {
        signal: AbortSignal.timeout(1000)
      });
      const list = await r.json();
      return list.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
    }, { timeout: 15000, label: 'Chrome 调试端口' });

    cdp = await CDP.connect(target.webSocketDebuggerUrl);
  } catch (e) {
    try { chrome.kill(); } catch {}
    throw e;
  }

  return {
    cdp,
    async close() {
      cdp?.close();
      try { chrome.kill(); } catch {}
      await sleep(250);
      try { rmSync(profile, { recursive: true, force: true }); } catch {}
    }
  };
}

/** 打开页面 + 常用域（Runtime / Page / Network） */
export async function openPage(cdp, url, { timeout = 20000 } = {}) {
  await cdp.send('Runtime.enable');
  await cdp.send('Page.enable');
  await cdp.send('Network.enable');
  const loaded = new Promise((resolve) => cdp.on('Page.loadEventFired', resolve));
  await cdp.send('Page.navigate', { url });
  await Promise.race([loaded, sleep(timeout)]);
}

/** 时间戳文件名：20261110-145123 */
export function timestamp() {
  const d = new Date();
  const p = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}${p(d.getMonth() + 1)}${p(d.getDate())}-${p(d.getHours())}${p(d.getMinutes())}${p(d.getSeconds())}`;
}
