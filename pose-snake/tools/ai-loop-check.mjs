/**
 * 离线校验：AI 还会不会「绕着小圈把自己咬死」，以及转向是否还抖。
 * ------------------------------------------------------------
 * 用项目自己的 Snake + Brain 跑纯 Node 仿真（不需要浏览器）：
 *   · 场景 A：食物固定在蛇头正后方 120px —— 这是现场最容易触发绕圈的摆位
 *     （目标永远在侧后方、几何上需要 U 型机动，旧的「只按距离选目标」会一直转）
 *   · 场景 B：食物在正前方 800px —— 对照组，应该顺利吃到附近
 *
 * 指标：
 *   died      40 秒内是否自撞身亡
 *   moved     终点到起点的净位移（绕圈时接近 0）
 *   turned    累计转角（度）
 *   reversals 每秒转向方向反转次数（抖动指标）
 *   perFrame  平均每帧转角（度，越贴近上限说明越常满舵）
 *
 * 用法：node tools/ai-loop-check.mjs
 */

import { CONFIG, TUNING, WORLD } from '../js/config.js';
import { Snake } from '../js/snake.js';
import { Brain } from '../js/ai.js';

const DT = 1 / 60;
const SECONDS = 40;

/** 跑一个场景，返回统计 */
function simulate({ segments, foodDx, foodDy, seconds = SECONDS }) {
  const s = new Snake({ id: 1, isPlayer: false, color: '#ffffff', name: 'AI' });
  s.reset(WORLD.w / 2, WORLD.h / 2, 0, segments);
  s.freezeUntil = 0;

  const brain = new Brain(s);
  brain.setStyle(null);   // 中性风格，只考察基础决策

  // 假 game：场上放 3 个食物轮流被吃 —— 至少要有一个「备选目标」，
  // 否则放弃黑名单之后 findFood 无货可选，测不出真实的换目标行为
  const FOODS = 3;
  const game = {
    worldW: WORLD.w,
    worldH: WORLD.h,
    tuning: { ...TUNING, aiLevel: 0.85, aiMistake: 0 },
    foods: [],
    snakes: [s],
    hazards: [],
    time: 0
  };
  /** 撒一个食物在蛇头周围一定范围内 */
  const scatter = (f, dx, dy) => {
    if (f) {
      f.x = WORLD.w / 2 + (Math.random() - 0.5) * 1200;
      f.y = WORLD.h / 2 + (Math.random() - 0.5) * 900;
    } else {
      game.foods.push({ x: WORLD.w / 2 + dx, y: WORLD.h / 2 + dy, big: false });
    }
  };
  scatter(null, foodDx, foodDy);
  for (let i = 1; i < FOODS; i++) scatter(null, (Math.random() - 0.5) * 1200, (Math.random() - 0.5) * 900);

  const start = { x: s.body[0].x, y: s.body[0].y };
  let turned = 0;          // 累计转角（绝对值，弧度）
  let prevHeading = s.heading;
  let prevTurn = 0;        // 上一帧转向的符号
  let reversals = 0;
  let frames = 0;
  let died = false;
  let eaten = 0;
  const trail = [];        // 最近若干帧的状态，出事时打印

  const steps = Math.round(seconds / DT);
  for (let i = 0; i < steps; i++) {
    const control = brain.think(game, DT, game.time);
    s.update(DT, control, game.tuning);
    game.time += DT;
    frames++;

    // 记录状态：航向 / 转向倍率 / 是否是绕圈脱离期
    trail.push({
      t: +game.time.toFixed(2),
      h: Math.round((s.heading * 180) / Math.PI),
      mul: +s.turnMul.toFixed(2),
      esc: game.time < brain.escapeUntil ? 1 : 0,
      hit: brain.escapeHits
    });
    if (trail.length > 60) trail.shift();

    // 吃食判定（与游戏内 eatPadding 同量级，简化成固定半径）
    for (const f of game.foods) {
      if (Math.hypot(f.x - s.body[0].x, f.y - s.body[0].y) < 26) {
        eaten++;
        brain.forgetTarget(f);
        scatter(f);   // 原地换个新位置，食物总数不变
        break;
      }
    }

    const d = Math.atan2(
      Math.sin(s.heading - prevHeading),
      Math.cos(s.heading - prevHeading)
    );
    turned += Math.abs(d);
    // 转向方向反转：只有超过 0.5° 的帧才算，滤掉极小的抖动
    if (Math.abs(d) > 0.0087) {
      const sign = Math.sign(d);
      if (prevTurn !== 0 && sign !== prevTurn) reversals++;
      prevTurn = sign;
    }
    prevHeading = s.heading;

    // AI 用自己的宽容判定（与 game.js 里 resolveCollisions 一致）
    if (s.hitSelf(CONFIG.ai.selfHit.skip, CONFIG.ai.selfHit.radiusMul)) {
      died = true;
      break;
    }
  }

  const head = s.body[0];
  return {
    segments,
    food: `${foodDx},${foodDy}`,
    died,
    trail,
    survivedSec: (frames * DT).toFixed(1),
    moved: Math.round(Math.hypot(head.x - start.x, head.y - start.y)),
    turned: Math.round((turned * 180) / Math.PI),
    reversals: +(reversals / (frames * DT)).toFixed(2),
    perFrame: +((turned / frames) * 180 / Math.PI).toFixed(2),
    eaten,
    escapeHits: brain.escapeHits,
    escapeStuck: brain.escapeStuck,
    loopTriggers: brain.loopTriggers
  };
}

// 单次结果随机性很大（食物位置、AI 个体技能都随机），
// 所以每个场景跑 RUNS 次，统计「自撞次数」与平均反转率。
const RUNS = 5;
const rows = [];
for (const seg of [16, 60, 100, 140]) {
  for (const [dx, dy] of [[-120, 0], [800, 0]]) {
    const runs = [];
    for (let i = 0; i < RUNS; i++) runs.push(simulate({ segments: seg, foodDx: dx, foodDy: dy }));
    rows.push({
      segments: seg,
      food: `${dx},${dy}`,
      died: runs.filter((r) => r.died).length,       // 自撞次数（0~RUNS）
      survivedSec: (runs.reduce((a, r) => a + Number(r.survivedSec), 0) / RUNS).toFixed(1),
      moved: Math.round(runs.reduce((a, r) => a + r.moved, 0) / RUNS),
      turned: Math.round(runs.reduce((a, r) => a + r.turned, 0) / RUNS),
      reversals: +(runs.reduce((a, r) => a + r.reversals, 0) / RUNS).toFixed(2),
      perFrame: +(runs.reduce((a, r) => a + r.perFrame, 0) / RUNS).toFixed(2),
      escapeHits: Math.round(runs.reduce((a, r) => a + r.escapeHits, 0) / RUNS),
      escapeStuck: Math.round(runs.reduce((a, r) => a + r.escapeStuck, 0) / RUNS),
      loopTriggers: +(runs.reduce((a, r) => a + r.loopTriggers, 0) / RUNS).toFixed(1),
      trail: runs[0].trail
    });
  }
}

console.log(`节数  食物(x,y)   自撞/${RUNS}  均存活  净位移  累计转角  反转/秒  每帧转角  避让  全堵  绕圈`);
console.log('--------------------------------------------------------------------------------');
for (const r of rows) {
  console.log(
    `${String(r.segments).padStart(4)}  ${r.food.padEnd(10)}  ` +
    `${String(r.died).padStart(4)}    ${r.survivedSec.padStart(6)}   ` +
    `${String(r.moved).padStart(6)}  ${String(r.turned).padStart(7)}°  ` +
    `${String(r.reversals).padStart(6)}  ${String(r.perFrame).padStart(7)}°  ` +
    `${String(r.escapeHits).padStart(4)}  ${String(r.escapeStuck).padStart(4)}  ${String(r.loopTriggers).padStart(4)}`
  );
}

// 死亡场景打印最后 12 帧，用来判断是「转不动」「被避让带着走」还是别的
for (const r of rows.filter((x) => x.died > 0)) {
  console.log(`\n[${r.segments} 节 ${r.food}] 死亡前轨迹（t / 航向° / turnMul / 脱离期 / 避让累计）`);
  for (const p of r.trail.slice(-12)) {
    console.log(`   ${String(p.t).padStart(6)}  ${String(p.h).padStart(5)}°  ${String(p.mul).padStart(5)}  ${p.esc}  ${p.hit}`);
  }
}

// 判据：40 秒内不该自撞；每秒方向反转不超过 3 次（超过就是肉眼可见的抽搐）
const bad = rows.filter((r) => r.died > 0 || r.reversals > 3);
console.log('');
if (bad.length === 0) {
  console.log(`结论：${RUNS} 次 × 8 场景全部未自撞，转向反转均 ≤ 3 次/秒 ✓`);
} else {
  console.log(`结论：${bad.length} 个场景仍有问题 ✗`);
  for (const r of bad) {
    console.log(`  · ${r.segments} 节 ${r.food} → 自撞=${r.died} 反转=${r.reversals}/s 位移=${r.moved}`);
  }
  process.exitCode = 1;
}
