/**
 * 画一块视口里的世界
 * ------------------------------------------------------------
 * 单人时 px/pxW 就是整块画布；双人分屏时左右各调一次，各用各的相机。
 * 世界坐标下做视口裁剪，屏幕空间叠加交给 drawViewOverlay。
 * @param {number} px 视口左上角（设备像素）
 * @param {number} py
 * @param {number} pxW 视口宽（设备像素）
 * @param {number} pxH
 * @param {number} idx 相机 / 玩家下标
 */
function drawWorldView(px, py, pxW, pxH, idx) {
  const camObj = cams[idx] || cams[0];
  const vp = viewRectFor(pxW, pxH);
  const scale = Math.min(pxW / vp.w, pxH / vp.h) * fx.zoom;
  const ox = px + pxW / 2 - camObj.x * scale + fx.shakeX * scale;
  const oy = py + pxH / 2 - camObj.y * scale + fx.shakeY * scale;
  ctx.setTransform(scale, 0, 0, scale, ox, oy);

  // 实际可见的世界矩形：按像素反算，和相机夹取口径完全一致
  const view = {
    x: camObj.x - (pxW / scale) / 2,
    y: camObj.y - (pxH / scale) / 2,
    w: pxW / scale,
    h: pxH / scale
  };

  ctx.save();
  ctx.beginPath();
  ctx.rect(view.x, view.y, view.w, view.h);
  ctx.clip();

  // ---- 背景 ----
  bg.draw(ctx, view);

  // ---- 世界边界（用这条视口主人的蛇算危险预警）----
  drawWorldWalls(ctx, view, game.players[idx] || game.player);

  // ---- 食物（视口裁剪）----
  const fm = 70;
  const camD2 = 760 * 760;
  for (let i = 0; i < game.foods.length; i++) {
    const f = game.foods[i];
    if (f.x < view.x - fm || f.x > view.x + view.w + fm) continue;
    if (f.y < view.y - fm || f.y > view.y + view.h + fm) continue;
    const detail = dist2(f.x, f.y, camObj.x, camObj.y) < camD2;
    drawFood(ctx, f, timeAcc, detail);
  }

  // ---- 蛇（视口裁剪；AI 在远处时简化绘制）----
  for (const s of game.snakes) {
    if (!s.alive || s.body.length < 2) continue;
    if (!snakeVisible(s, view)) continue;
    const h = s.body[0];
    const detail = s.isPlayer || dist2(h.x, h.y, camObj.x, camObj.y) < 1000 * 1000;
    drawSnake(ctx, s, timeAcc, detail);
  }

  // ---- 道具（视口裁剪；画在蛇之上，快被拾取时不会被身体挡住）----
  const pm = 90;
  for (let i = 0; i < game.powerups.length; i++) {
    const p = game.powerups[i];
    if (p.x < view.x - pm || p.x > view.x + view.w + pm) continue;
    if (p.y < view.y - pm || p.y > view.y + view.h + pm) continue;
    drawPowerup(ctx, p, timeAcc);
  }

  // ---- 粒子 / 飘字 ----
  // 层次和原来一致：蛇身 → 碎片 / 火花 / 爆炸星 → 飘字。
  // 特效统一盖在蛇头之上，不做「蛇头置顶」补画 —— 头从碎片里穿出来才符合
  // 吃食物爆开的前后关系；连吃时靠 fx.headClarity 收敛玩家进食特效来保持
  // 头部可辨，而不是把蛇头强行提到最上层。
  fx.drawWorld(ctx);

  ctx.restore();
}

/** 一块视口的屏幕空间叠加（边缘暗角 / 准备提示 / 复活倒计时 / 玩家标号） */
function drawViewOverlay(px, py, pxW, pxH, idx) {
  const p = game.players[idx] || game.player;
  const cssW = pxW / dpr;
  const cssH = pxH / dpr;
  // 变换到「这块视口的 CSS 像素」坐标系：本地 0,0 就是视口左上角
  ctx.setTransform(dpr, 0, 0, dpr, px, py);

  // 只画战场带自身的画面边缘反馈（四角取景框 + 暗角）
  const buffed = p && p.alive && (p.hasBuff('boost') || p.hasBuff('magnet')) ? 1 : 0;
  drawArenaOverlay(ctx, cssW, cssH, timeAcc, buffed);

  // 双人分屏：每半屏左上角标 1P / 2P，玩的人一眼知道自己是哪半屏
  if (game.players.length > 1) {
    ctx.save();
    ctx.font = '900 26px "Segoe UI","PingFang SC","Microsoft YaHei",sans-serif';
    ctx.textAlign = 'left';
    ctx.textBaseline = 'top';
    ctx.lineWidth = 6;
    ctx.strokeStyle = 'rgba(4,10,20,0.72)';
    const tag = (idx + 1) + 'P';
    ctx.strokeText(tag, 30, 26);
    ctx.fillStyle = idx === 0 ? 'rgba(182,255,87,0.95)' : 'rgba(255,122,217,0.95)';
    ctx.fillText(tag, 30, 26);
    ctx.restore();
  }

  // 准备提示
  if (game.state === 'ready' && started) {
    if (game.players.length > 1) {
      drawCenterTip(ctx, cssW / 2, cssH / 2,
        '举手准备',
        poseReady ? '举起任意一只手满 1 秒开始 · 两人都举' : '按空格开始 · 1P 方向键 / 2P WASD');
    } else {
      // 以前只写"站进画面 → 自动开始"，识别不到人时玩家不知道还能按键盘，
      // 屏幕上也没有任何按钮，看起来就像卡死。这里明确给出两条入口。
      drawCenterTip(ctx, cssW / 2, cssH / 2,
        '举手 1 秒开始',
        poseReady ? '举起任意一只手 · 也可按空格 / 方向键' : '方向键控制方向 · 右上角可一键开玩');
    }
  }

  // 复活倒计时（每位真人各画各的半屏）
  if (game.state === 'playing' && p && !p.alive) {
    drawRespawn(ctx, p, cssW, cssH);
  }
}

/** 世界渲染：单人一整屏，双人左右分屏 */
function render(sigs) {
  // 结算演出接管整块画布：不画游戏世界、不画小地图、不画暂停遮罩，
  // 避免 8 条比高的蛇被残留的食物 / 粒子 / HUD 干扰。
  if (resultStage.active) {
    resultStage.draw(ctx, viewW, viewH, dpr);
    syncResultLaneSpan();
    return;
  }
  const cw = canvas.width;
  const ch = canvas.height;

  // 全屏底色（letterbox 区域）
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.fillStyle = '#050c16';
  ctx.fillRect(0, 0, cw, ch);

  const n = Math.max(1, game.players.length);
  const halfW = Math.floor(cw / 2);

  if (n === 1) {
    drawWorldView(0, 0, cw, ch, 0);
  } else {
    drawWorldView(0, 0, halfW, ch, 0);
    drawWorldView(halfW, 0, cw - halfW, ch, 1);
    // 分屏接缝：一条发光竖线，明确「这是两块屏」
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    const lw = Math.max(2, Math.round(cw * 0.0018));
    const g = ctx.createLinearGradient(0, 0, 0, ch);
    g.addColorStop(0, 'rgba(86,232,255,0.85)');
    g.addColorStop(0.5, 'rgba(230,251,255,0.95)');
    g.addColorStop(1, 'rgba(86,232,255,0.85)');
    ctx.fillStyle = g;
    ctx.fillRect(halfW - lw / 2, 0, lw, ch);
  }

  // ---------------- 屏幕空间 ----------------
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  fx.drawFlash(ctx, cw, ch);

  for (let i = 0; i < n; i++) {
    const px = i === 0 ? 0 : halfW;
    const pxW = n === 1 ? cw : (i === 0 ? halfW : cw - halfW);
    drawViewOverlay(px, 0, pxW, ch, i);
  }

  // 暂停遮罩盖满整块战场（分屏时不该出现两个「已暂停」）
  if (paused) {
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.fillStyle = 'rgba(6,2,14,0.72)';
    ctx.fillRect(0, 0, viewW, viewH);
    ctx.fillStyle = '#E8DFFF';
    ctx.font = `900 ${Math.min(viewW, viewH) * 0.08}px "Segoe UI","PingFang SC","Microsoft YaHei",sans-serif`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText('已暂停', viewW / 2, viewH / 2);
    ctx.font = `600 ${Math.min(viewW, viewH) * 0.028}px "PingFang SC","Microsoft YaHei",sans-serif`;
    ctx.fillStyle = 'rgba(232,223,255,0.6)';
    ctx.fillText('按 P 继续', viewW / 2, viewH / 2 + Math.min(viewW, viewH) * 0.07);
  }
}

