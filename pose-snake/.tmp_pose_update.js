  update(nowMs) {
    if (!this.ready) return this.signal;
    const cfg = this.cfg;

    // 同一帧视频只推理一次；但 currentTime 长时间不动的摄像头也必须继续推理，
    // 否则那种设备会永远返回同一份旧信号，看起来像"识别死了"
    const stale = nowMs - this._lastInferAt >= cfg.inferStaleMs;
    if (this.video.currentTime === this._lastVideoTime && !stale) return this.signal;
    this._lastVideoTime = this.video.currentTime;
    this._lastInferAt = nowMs;
    this._frame++;

    let result = null;
    try {
      result = this.landmarker.detectForVideo(this.video, nowMs);
    } catch (e) {
      // 偶发的推理异常不应打断游戏
      for (const slot of this.slots) {
        this._markLostSlot(slot, nowMs, 'infer-error:' + (e?.message || 'unknown'));
      }
      return this.signal;
    }

    const raws = (result?.landmarks || []).filter((r) => r && r.length >= 25);

    // ---- 单人模式：只认第一个人 ----
    if (this.slots.length === 1) {
      if (raws.length) this._processPose(this.slots[0], raws[0], nowMs);
      else this._markLostSlot(this.slots[0], nowMs, 'no-pose');
      return this.signal;
    }

    // ---- 双人模式：按「镜像后的肩中点横坐标」分左右 ----
    // 镜像坐标 x 小 = 玩家在画面里看到的左侧 = 左边那块分屏。
    // 于是两人各控一半屏幕；互换站位时控制权跟着换，和分屏画面的逻辑一致。
    const scored = raws.map((raw) => ({
      raw,
      mx: 1 - (raw[LM.L_SHOULDER].x + raw[LM.R_SHOULDER].x) / 2
    })).sort((a, b) => a.mx - b.mx);

    const used = [false, false];
    for (const it of scored) {
      const idx = it.mx < 0.5 ? 0 : 1;
      // 两个人挤在同一侧：第二个人忽略，避免抢同一半屏
      if (used[idx]) continue;
      used[idx] = true;
      this._processPose(this.slots[idx], it.raw, nowMs);
    }
    for (let i = 0; i < 2; i++) {
      if (!used[i]) {
        this._markLostSlot(this.slots[i], nowMs, raws.length ? 'one-person' : 'no-pose');
      }
    }
    return this.signal;
  }

  /**
   * 处理一个人的一帧姿态，写进他专属的槽位
   * ------------------------------------------------------------
   * 原 update() 的主体原样搬进来，只是把「记住上一次」的状态全部从 this
   * 移到 slot：两个人各有各的方向角、速度平滑、举手计时、圆心学习，
   * 否则一个人举手会把另一个人也判成举手，速度也会互相覆盖。
   * @param {object} slot 槽位（见 _makeSlot）
   * @param {Array} raw MediaPipe 原始关键点（未镜像的归一化坐标）
   * @param {number} nowMs 单调时间戳
   */
  _processPose(slot, raw, nowMs) {
    const cfg = this.cfg;
    const s = slot.signal;
    const W = this.frameW;
    const H = this.frameH;

    // ---- 转成镜像坐标 + 像素坐标 ----
    const pts = raw.map((p) => ({
      nx: 1 - p.x,          // 镜像
      ny: p.y,
      px: (1 - p.x) * W,    // 镜像后的像素坐标
      py: p.y * H,
      v: p.visibility ?? 1
    }));

    // 选控制手臂（不再硬编码 16 号腕，见 pickArm）
    const arm = this.pickArm(slot, pts);
    const shoulder = pts[arm.ids[0]];
    const elbow = pts[arm.ids[1]];
    const wrist = pts[arm.ids[2]];
    const ls = pts[LM.L_SHOULDER];
    const rs = pts[LM.R_SHOULDER];
    const lh = pts[LM.L_HIP];
    const rh = pts[LM.R_HIP];

    // ---- 可见性分级 ----
    // 旧逻辑要求双肩+双髋四点全部可见，坐在桌前只露上半身时髋点不可用，
    // 整帧直接判死、蛇只直行 —— 这是"识别失效"最常见的现场。
    // 现在：肩必须有；髋缺失就降级；腕/肘太差则保持旧方向，不用坏坐标乱转。
    const shoulderVis = Math.min(ls.v, rs.v);
    const hipVis = Math.min(lh.v, rh.v);
    const armVis = Math.min(shoulder.v, elbow.v, wrist.v);
    if (shoulderVis < cfg.minVisibility) { this._markLostSlot(slot, nowMs, 'low-shoulder'); return; }
    if (armVis < cfg.minVisibility) { this._markLostSlot(slot, nowMs, 'low-arm'); return; }
    const useHips = hipVis >= cfg.hipVisibility;

    // ---- 圆心与归一化尺度 ----
    // 刻度定义：neck = 双肩中点（刻度 0，约颈窝），waist = 双髋中点（刻度 1，腰）。
    // 圆心 = neck + (waist - neck) × centerT。
    // t = 0.5 时展开正好是 (ls+rs+lh+rh)/4，与旧版四点平均完全一致，
    // 因此把滑块拉到 0.5 就能一比一复现改造前的手感，方便 A/B 对照。
    const neckX = (ls.px + rs.px) / 2;
    const neckY = (ls.py + rs.py) / 2;
    let waistX, waistY, torsoPx;
    if (useHips) {
      waistX = (lh.px + rh.px) / 2;
      waistY = (lh.py + rh.py) / 2;
      // 归一化尺度沿用旧算法（两侧肩→髋长度的平均），不改它，
      // 保证这次只动了"圆心位置"这一个变量，死区与举手阈值的行为可预期
      torsoPx = Math.max(40, (
        Math.hypot(ls.px - lh.px, ls.py - lh.py) +
        Math.hypot(rs.px - rh.px, rs.py - rh.py)
      ) / 2);
    } else {
      // 髋点不可见：用肩宽估出腰部位置。
      // 旧版把"双肩中点 + 0.75 肩宽"当作躯干中心（即 t=0.5），
      // 所以这里反推 waist = 1.5 肩宽，让降级模式下 t=0.5 也严格等价。
      const shoulderW = Math.max(40, Math.hypot(ls.px - rs.px, ls.py - rs.py));
      waistX = neckX;
      waistY = neckY + shoulderW * 1.5;
      torsoPx = shoulderW * 1.35;
    }
    // 单一真相源：CONFIG.pose.centerT，页面滑块直接改它，不再另设副本
    const centerT = this.centerT;
    const cxBase = neckX + (waistX - neckX) * centerT;
    const cy = neckY + (waistY - neckY) * centerT;

    // ---- 圆心横向：移到「右手左右伸展极限的中点」----
    // 人体骨骼左右不对称：右臂向同侧外展能伸到接近满臂长，向跨身体方向受躯干
    // 阻挡只剩一半多。圆心若死守躯干中线，右手往外侧更容易达到满速、往内侧几乎
    // 加不起来速，两侧手感就不对称。
    // 这里持续观测手腕相对中线的归一化横向位置（右为正），取左右极值的中点作为
    // 偏移量；只在手腕已经离开死区时采样，避免手停在身前晃动把范围学窄。
    const wristRelXN = (wrist.px - cxBase) / torsoPx;
    const preDistN = Math.hypot(wrist.px - cxBase, wrist.py - cy) / torsoPx;
    const shiftN = preDistN >= cfg.deadzone
      ? this._learnCenterX(slot, wristRelXN)
      : slot._cxShift;
    // 手动微调：页面上拖动滑块时叠加在自动值上，0 = 完全自动
    const manualN = Number.isFinite(this.cfg.centerX?.manual) ? this.cfg.centerX.manual : 0;
    const shiftTotalN = shiftN + manualN;
    const cx = cxBase + shiftTotalN * torsoPx;

    // ---- 方向：手腕相对圆心 ----
    // deadzone 必须来自 CONFIG.pose（this.cfg），早期误放在 CONFIG.turn 里，
    // 读到 undefined 会让这个分支永远不成立，方向角锁死在 0°。
    const dx = wrist.px - cx;
    const dy = wrist.py - cy;
    const dist = Math.hypot(dx, dy);
    const distN = dist / torsoPx;
    const deadzonePass = distN >= cfg.deadzone;
    if (deadzonePass) {
      // canvas 的 y 轴向下，atan2(dy, dx) 直接就是屏幕上的视觉角度
      slot.lastAngle = Math.atan2(dy, dx);
    }
    const angle = slot.lastAngle ?? 0;

    // ---- 距离 → 速度倍率 ----
    // distN = 手腕离圆心的距离 / 躯干基准长度，已按玩家体型归一化：
    // 高矮胖瘦、离摄像头远近不同，用的是同一套刻度。
    const SP = cfg.speed;
    if (deadzonePass) {
      // 只有死区外的坐标才可信；手贴在胸口附近时保持上一帧目标，速度不乱跳。
      // near/far 已收进真人一次伸手就能跨完的区间（默认 0.30~0.85），
      // 所以手臂从自然弯曲到伸直即可跑满 min→max，不再需要把胳膊拉到极限。
      const span = Math.max(0.05, SP.far - SP.near);
      const tSpeed = clamp((distN - SP.near) / span, 0, 1);
      slot.speedTarget = SP.min + (SP.max - SP.min) * tSpeed;
    }
    // 防抖 1：与帧率无关的一阶低通（smooth 是时间常数，秒）
    const dtSec = slot._lastSpeedAt === -Infinity
      ? 0
      : clamp((nowMs - slot._lastSpeedAt) / 1000, 0, 0.1);
    slot._lastSpeedAt = nowMs;
    const alpha = SP.smooth > 0 && dtSec > 0 ? 1 - Math.exp(-dtSec / SP.smooth) : 1;
    let nextSpeed = slot.smSpeed + (slot.speedTarget - slot.smSpeed) * alpha;
    // 防抖 2：变化率限制。左右手切换 / 髋点降级会让距离瞬间跳一大截，
    // 这里把跳变压成每秒最多 slew 的平滑过渡。
    const maxStep = SP.slew * dtSec;
    if (maxStep > 0) {
      nextSpeed = clamp(nextSpeed, slot.smSpeed - maxStep, slot.smSpeed + maxStep);
    }
    // 防抖 3：最终夹在用户设定的上下限内，滑块怎么拖都不会跑出承诺范围
    slot.smSpeed = clamp(nextSpeed, Math.min(SP.min, SP.max), Math.max(SP.min, SP.max));

    // ---- 举手判定（用于开始 / 重开）----
    const raiseRatio = (cy - wrist.py) / torsoPx;
    const raised = raiseRatio > cfg.raiseToStart;
    if (raised) {
      if (slot._raiseStartAt === null) slot._raiseStartAt = nowMs;
    } else {
      slot._raiseStartAt = null;
    }
    slot.raiseTimer = slot._raiseStartAt === null ? 0 : (nowMs - slot._raiseStartAt) / 1000;

    // ---- 组装输出 ----
    s.seen = true;
    s.hold = false;
    s.angle = angle;
    s.speedScale = slot.smSpeed;
    s.raised = raised;
    s.landmarks = pts;
    s.center = { x: cx, y: cy };
    s.neck = { x: neckX, y: neckY };
    s.waist = { x: waistX, y: waistY };
    s.wrist = { x: wrist.px, y: wrist.py };
    s.elbow = { x: elbow.px, y: elbow.py };
    slot.lastSeenAt = nowMs;
    slot._lostReason = '';
    if (slot._seenSince === null) slot._seenSince = nowMs;

    // 实时诊断数据：HUD 与体感日志共用同一份，避免两边各算一套
    s.debug = {
      frame: this._frame,
      hand: arm.label,
      armIds: arm.ids,
      useHips,
      // 顺序固定：左肩/右肩/左髋/右髋/肘/腕
      vis: [ls.v, rs.v, lh.v, rh.v, elbow.v, wrist.v],
      torsoPx: Math.round(torsoPx),
      distN: +distN.toFixed(3),
      speedScale: +slot.smSpeed.toFixed(3),
      speedTarget: +slot.speedTarget.toFixed(3),
      deadzonePass,
      angleDeg: +(angle * 180 / Math.PI).toFixed(1),
      raiseRatio: +raiseRatio.toFixed(3),
      centerT: +centerT.toFixed(2),
      // 圆心横向偏移（归一化）：auto = 学到的自动值，manual = 滑块微调，total = 实际生效
      centerX: +shiftTotalN.toFixed(3),
      centerXAuto: +shiftN.toFixed(3),
      centerXManual: +manualN.toFixed(3),
      centerXRange: [
        Number.isFinite(slot._cxState.min) ? +slot._cxState.min.toFixed(3) : null,
        Number.isFinite(slot._cxState.max) ? +slot._cxState.max.toFixed(3) : null
      ],
      center: { x: Math.round(cx), y: Math.round(cy) },
      neck: { x: Math.round(neckX), y: Math.round(neckY) },
      waist: { x: Math.round(waistX), y: Math.round(waistY) },
      wrist: { x: Math.round(wrist.px), y: Math.round(wrist.py) },
      elbow: { x: Math.round(elbow.px), y: Math.round(elbow.py) },
      size: [W, H],
      reason: ''
    };
  }

  /**
   * 本帧这个人的姿态不可用：清标记，并在 lostTimeoutMs 内沿用旧方向
   * reason 会进日志，用来区分"模型没检出人 / 肩不可见 / 手臂被遮挡 / 只识别到一个人"
   */
  _markLostSlot(slot, nowMs, reason) {
    const s = slot.signal;
    slot._lostReason = reason;
    s.seen = false;
    s.hold = nowMs - slot.lastSeenAt < this.cfg.lostTimeoutMs && slot.lastAngle !== null;
    // 短暂丢帧不打断自动开局计时，只有真的失去信号才归零
    if (!s.hold) slot._seenSince = null;
    s.debug = {
      frame: this._frame,
      hand: slot._armLabel,
      armIds: null,
      useHips: null,
      vis: null,
      distN: null,
      // 丢帧期间速度倍率保持上一帧的值，日志里也照实记，方便分析「保持」行为
      speedScale: +slot.smSpeed.toFixed(3),
      speedTarget: +slot.speedTarget.toFixed(3),
      deadzonePass: false,
      angleDeg: +((slot.lastAngle ?? 0) * 180 / Math.PI).toFixed(1),
      raiseRatio: null,
      centerT: +this.centerT.toFixed(2),
      reason,
      size: [this.frameW, this.frameH]
    };
    // 举手计时必须跟着断：人都不在画面里了，不能继续累积
    if (!s.hold) {
      slot._raiseStartAt = null;
      slot.raiseTimer = 0;
      s.landmarks = null;
      s.center = null;
      s.neck = null;
      s.waist = null;
      s.wrist = null;
      s.elbow = null;
    }
  }

