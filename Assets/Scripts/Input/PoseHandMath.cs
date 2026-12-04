using System;

namespace PoseSnake.Input
{
    /// <summary>
    /// 选角屏的「手腕 → 格子」与「握拳 → 确定」的**纯数学层**（不依赖 UnityEngine，可离线编译断言）。
    /// 玩法职责：
    ///   · 手腕归一化坐标（x,y ∈ [0,1]，镜像后画面坐标、左上原点）→ 4 列 × 2 行，共 7 个角色格：
    ///     x ∈ [0,1] → 列 0..3，y ∈ [0,1] → 行 0..1（纯线性，格子外自动夹到最近一列 / 一行）；
    ///   · **平滑**：一阶低通（与帧率无关，tau = <see cref="SmoothTauSec"/>），消掉体感抖动；
    ///   · **迟滞**：换列 / 换行必须越过格子边界 <see cref="HysteresisN"/> 这么多（归一化），
    ///     贴着边界来回晃时不会左右横跳；
    ///   · **握拳判据**（21 个手部关键点，MediaPipe / Youdoo SDK 的 HandJoint 布局）：
    ///       palm      = 四个掌指关节（MCP 5/9/13/17）的均值
    ///       palmWidth = (|MCP5 - MCP17| + |MCP9 - MCP13|) / 2
    ///       tipDist   = 四个指尖（8/12/16/20）到 palm 的距离均值
    ///       ratio     = tipDist / palmWidth
    ///     张开手 ratio ≈ 1.5~2.0，握拳 ratio ≈ 0.5~0.8；判据 = ratio &lt; <see cref="FistEnterRatio"/>
    ///     且保持 <see cref="FistHoldSec"/>（0.45s）→ 确定。松手要回到 <see cref="FistExitRatio"/> 以上
    ///     并保持 <see cref="FistReleaseSec"/>（0.15s）才允许下一次确定；
    ///   · 双判据取或：SDK 的 `HandStateType.Fist` **或** ratio 判据都算握拳，但两路都要求
    ///     手腕可见度 &gt; <see cref="FistMinVisibility"/>（NaN = 放行）；两路都没数据（ratio=NaN 且无 SDK 手态）
    ///     一律不判确定；
    ///   · 进选角屏后 <see cref="ConfirmGraceSec"/>（0.8s）内忽略握拳（防止「举手准备」被当成确认）；
    ///   · 阈值都可以在外部覆盖（<see cref="SetFistThresholds"/>），真机实测后只改一次。
    /// 本文件不做 UI、不读输入、不持有状态；状态机在 <see cref="PoseGridCursor"/> / <see cref="PoseFistState"/>。
    /// </summary>
    public static class PoseHandMath
    {
        /// <summary>选角网格列数。</summary>
        public const int GridCols = 4;

        /// <summary>选角网格行数，右下角留空。</summary>
        public const int GridRows = 2;

        /// <summary>可选角色格总数（4 + 3）。</summary>
        public const int CellCount = 7;

        /// <summary>手腕平滑的时间常数（秒）：越小越跟手、越大越稳。</summary>
        public const float SmoothTauSec = 0.09f;

        /// <summary>
        /// **自由光标**的平滑时间常数（秒）：只要「轻微平滑」，跟手优先（吸附光标 0.09s 太黏）。
        /// 自由光标不做迟滞、不做吸附，连续跟随手腕；见 <see cref="PoseFreeCursor"/>。
        /// </summary>
        public const float FreeSmoothTauSec = 0.05f;

        /// <summary>迟滞带宽（归一化）：换格必须越过边界 2% 画面宽度。</summary>
        public const float HysteresisN = 0.02f;

        /// <summary>握拳进入阈值（ratio 低于它 = 拳）。</summary>
        public const float FistEnterRatio = 0.82f;

        /// <summary>松拳退出阈值（ratio 高于它 = 张开；与进入阈值之间的带就是迟滞）。</summary>
        public const float FistExitRatio = 1.02f;

        /// <summary>
        /// 握拳保持秒数（到点才算「确定」，消掉擦手 / 甩手误触）。
        /// 2026-11-25 用户口径：0.25s 太短（真机「稍微一握就确定」的误触），改成 0.45s。
        /// </summary>
        public const float FistHoldSec = 0.45f;

        /// <summary>
        /// 松拳判定秒数：确认之后必须**张开手**（ratio &gt; <see cref="FistExitRatio"/>）并稳定这么久，
        /// 才允许下一次确认。2026-11-25 用户口径：0.08s 太松，改成 0.15s（连握两次不会被吞成一次）。
        /// </summary>
        public const float FistReleaseSec = 0.15f;

        /// <summary>
        /// 进选角屏后的握拳忽略时长（秒）：刚进页面时「举手 / 调整手位」的手势不算确认。
        /// </summary>
        public const float ConfirmGraceSec = 0.80f;

        /// <summary>
        /// 握拳判据要求的手腕可见度门槛（严格大于）。真机手腕最低可见度 0.26，所以 0.20 只挡「几乎看不见」的帧，
        /// 不会把正常手挡掉；NaN（没有可见度数据）= 放行，与 <see cref="PoseHandRange"/> 的量程口径一致。
        /// </summary>
        public const float FistMinVisibility = 0.20f;

        // ---- 运行期可覆盖的阈值（默认 = 上面的常量；真机标定只在 UiRoot 初始化时调一次）----
        private static float _enterRatio = FistEnterRatio;
        private static float _exitRatio = FistExitRatio;
        private static float _holdSec = FistHoldSec;

        /// <summary>当前生效的握拳进入阈值。</summary>
        public static float EnterRatio
        {
            get { return _enterRatio; }
        }

        /// <summary>当前生效的松拳退出阈值。</summary>
        public static float ExitRatio
        {
            get { return _exitRatio; }
        }

        /// <summary>当前生效的握拳保持秒数。</summary>
        public static float HoldSec
        {
            get { return _holdSec; }
        }

        /// <summary>覆盖握拳阈值（非法值忽略；退出阈值必须大于进入阈值，否则自动 +0.05）。</summary>
        public static void SetFistThresholds(float enter, float exit, float holdSec)
        {
            if (enter > 0.05f && enter < 5f) _enterRatio = enter;
            if (exit > _enterRatio + 0.01f && exit < 8f) _exitRatio = exit;
            else _exitRatio = _enterRatio + 0.05f;
            if (holdSec >= 0.05f && holdSec <= 1.5f) _holdSec = holdSec;
        }

        // ------------------------------------------------------------------
        // 坐标 → 格子
        // ------------------------------------------------------------------

        /// <summary>(列, 行) → 0..6 的格子编号（行优先：左上 = 0）。越界自动夹住。</summary>
        public static int CellIndex(int col, int row)
        {
            if (col < 0) col = 0;
            else if (col >= GridCols) col = GridCols - 1;
            if (row < 0) row = 0;
            else if (row >= GridRows) row = GridRows - 1;
            return Math.Min(row * GridCols + col, CellCount - 1);
        }

        /// <summary>
        /// 纯线性映射（无平滑 / 无迟滞，调试面板与离线断言读它）：
        /// x ∈ [0,1] → 列（&lt;0.25 = 0，…，≥0.75 = 3），y ∈ [0,1] → 行（&lt;0.5 = 0，≥0.5 = 1）；右下留空归到同行末格。
        /// </summary>
        public static int CellFromPoint(float x, float y)
        {
            if (float.IsNaN(x) || float.IsNaN(y)) return 0;
            int col = (int)Math.Floor(Clamp01(x) * GridCols);
            int row = (int)Math.Floor(Clamp01(y) * GridRows);
            return CellIndex(col, row);
        }

        /// <summary>某个格子中心点的归一化坐标（x,y ∈ [0,1]）—— 映射表的反向对照 / 自测用。</summary>
        public static void CellCenter(int cell, out float x, out float y)
        {
            int c = cell % GridCols;
            int r = cell / GridCols;
            x = (c + 0.5f) / GridCols;
            y = (r + 0.5f) / GridRows;
        }

        /// <summary>
        /// 单帧判定：把 (x,y) 换算成 (列, 行)，带迟滞 —— 只有**落入新格且离边界足够远**才换。
        /// 返回 true = 这一帧格子号变了（调用方要重画光标）。
        /// </summary>
        public static bool StepCell(float x, float y, ref int col, ref int row)
        {
            int oldCol = col;
            int oldRow = row;
            if (col < 0) col = 0;
            else if (col >= GridCols) col = GridCols - 1;
            if (row < 0) row = 0;
            else if (row >= GridRows) row = GridRows - 1;

            float cx = Clamp01(x);
            float cy = Clamp01(y);

            int wantCol = (int)Math.Floor(cx * GridCols);
            if (wantCol > GridCols - 1) wantCol = GridCols - 1;
            if (wantCol != col)
            {
                // 新格的左右边界（归一化）；必须离边界 >= HysteresisN 才换
                float left = wantCol / (float)GridCols + HysteresisN;
                float right = (wantCol + 1) / (float)GridCols - HysteresisN;
                if (cx >= left && cx <= right) col = wantCol;
            }

            int wantRow = (int)Math.Floor(cy * GridRows);
            if (wantRow > GridRows - 1) wantRow = GridRows - 1;
            if (wantRow != row)
            {
                float top = wantRow / (float)GridRows + HysteresisN;
                float bottom = (wantRow + 1) / (float)GridRows - HysteresisN;
                if (cy >= top && cy <= bottom) row = wantRow;
            }

            col = CellIndex(col, row) % GridCols;
            return col != oldCol || row != oldRow;
        }

        // ------------------------------------------------------------------
        // 自由光标：连续坐标（选角屏「跟随手腕自由移动的光标」）
        // 与上面的「格到格吸附」完全分开：这里没有迟滞、没有吸附、没有取整，
        // 只做 (0..1)² → **网格矩形内**的线性映射 + 一个点是否落在某格里的命中判定。
        // 缝隙 / 网格外 → 返回 -1，由调用方保持上一次有效的格（高亮框不闪）。
        // ------------------------------------------------------------------

        /// <summary>
        /// 归一化手腕坐标 (0..1)² → 网格矩形内的设计稿像素点（**只映射进网格区域，不是全屏**）。
        /// x / y 先夹到 [0,1]；<paramref name="inset"/> = 网格四周留白（px），
        /// 保证光标中心只在网格内跑、不会贴着格线外侧飘出去。纯线性，无吸附。
        /// </summary>
        public static void FreeCursorPoint(float nx, float ny, float gridX, float gridY, float gridW, float gridH,
            float inset, out float x, out float y)
        {
            float w = gridW - inset * 2f;
            float h = gridH - inset * 2f;
            if (w < 1f) w = 1f;
            if (h < 1f) h = 1f;
            x = gridX + inset + Clamp01(nx) * w;
            y = gridY + inset + Clamp01(ny) * h;
        }

        /// <summary>
        /// 命中判定：设计稿像素点 → 格子编号（0..6）。
        /// **落在格间缝隙、右下留空区域或网格外，返回 -1**（调用方据此「保持上一格」，不闪烁）。
        /// 点正好压在格边 / 格角上算**命中**（>= 左/上，&lt; 右/下），这样贴着格边的光标不会突然丢失高亮。
        /// </summary>
        public static int CellAtPoint(float x, float y, float gridX, float gridY, float cellSize, float gap)
        {
            if (float.IsNaN(x) || float.IsNaN(y)) return -1;
            float step = cellSize + gap;
            if (step <= 0f || cellSize <= 0f) return -1;

            float lx = x - gridX;
            float ly = y - gridY;
            if (lx < 0f || ly < 0f) return -1;

            int col = (int)Math.Floor(lx / step);
            int row = (int)Math.Floor(ly / step);
            if (col < 0 || col >= GridCols || row < 0 || row >= GridRows) return -1;

            if (lx - col * step >= cellSize) return -1;   // 横向缝隙
            if (ly - row * step >= cellSize) return -1;   // 纵向缝隙
            int index = row * GridCols + col;
            return index < CellCount ? index : -1;
        }

        /// <summary>网格区域尺寸（设计稿 px）。纯算术，给调用方算矩形用。</summary>
        public static void GridRectSize(int cols, int rows, float cellSize, float gap, out float width, out float height)
        {
            int c = cols < 1 ? 1 : cols;
            int r = rows < 1 ? 1 : rows;
            width = c * cellSize + (c - 1) * gap;
            height = r * cellSize + (r - 1) * gap;
        }

        // ------------------------------------------------------------------
        // 手腕原始值 → 归一化（防御「SDK 给的不是 0..1」）
        // ------------------------------------------------------------------

        /// <summary>
        /// 把「可能不是 0..1」的手腕原始值归一化到 0..1。
        /// 口径（真机排查顺序）：
        ///   · 已经是 0..1（含轻微越界的 -0.02 / 1.03，SDK 边缘点会这样）→ 原样返回，只夹到 [0,1]；
        ///   · 明显超出（|v| &gt; 1.001，例如图像像素 0..1920 / 0..1000）→ 除以帧尺寸；
        ///   · 帧尺寸无效（0 / NaN）时按 <see cref="FallbackUnit"/> = 1000 兜底（SDK 的 0..1000 口径）。
        /// NaN 原样保留（调用方用它判「这一帧没有手腕」）。
        /// </summary>
        public static void NormalizeWrist(float rawX, float rawY, float frameWidth, float frameHeight,
            out float nx, out float ny)
        {
            nx = NormalizeWristAxis(rawX, frameWidth);
            ny = NormalizeWristAxis(rawY, frameHeight);
        }

        /// <summary>单轴版本（<see cref="NormalizeWrist"/> 的口径）。</summary>
        public static float NormalizeWristAxis(float raw, float frameSize)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return float.NaN;
            if (raw >= -1.001f && raw <= 1.001f) return Clamp01(raw);
            float unit = (frameSize > 1f && !float.IsInfinity(frameSize) && !float.IsNaN(frameSize))
                ? frameSize
                : FallbackUnit;
            return Clamp01(raw / unit);
        }

        /// <summary>没有帧尺寸时的兜底除数（SDK 的 0..1000 口径）。</summary>
        public const float FallbackUnit = 1000f;

        // ------------------------------------------------------------------
        // 握拳比例
        // ------------------------------------------------------------------

        /// <summary>
        /// 由 21 个手部关键点（x / y 两个等长数组，归一化坐标）算 指尖距 / 掌宽：
        ///   palm      = mean(MCP 5, 9, 13, 17)
        ///   palmWidth = mean(|MCP5-MCP17|, |MCP9-MCP13|)
        ///   tipDist   = mean(|Tip8-palm|, |Tip12-palm|, |Tip16-palm|, |Tip20-palm|)
        ///   ratio     = tipDist / palmWidth
        /// 数据不足 / 掌宽退化 → NaN（调用方按「不可用」处理，不能当成 0 = 拳）。
        /// </summary>
        public static float FistRatio(float[] xs, float[] ys)
        {
            if (xs == null || ys == null) return float.NaN;
            if (xs.Length < 21 || ys.Length < 21) return float.NaN;

            float mcpX = (xs[5] + xs[9] + xs[13] + xs[17]) * 0.25f;
            float mcpY = (ys[5] + ys[9] + ys[13] + ys[17]) * 0.25f;

            float w1 = Dist(xs[5], ys[5], xs[17], ys[17]);
            float w2 = Dist(xs[9], ys[9], xs[13], ys[13]);
            float palmWidth = (w1 + w2) * 0.5f;
            if (float.IsNaN(palmWidth) || palmWidth < 0.0005f) return float.NaN;

            float tipSum = Dist(xs[8], ys[8], mcpX, mcpY)
                + Dist(xs[12], ys[12], mcpX, mcpY)
                + Dist(xs[16], ys[16], mcpX, mcpY)
                + Dist(xs[20], ys[20], mcpX, mcpY);
            float ratio = (tipSum * 0.25f) / palmWidth;
            if (float.IsNaN(ratio) || float.IsInfinity(ratio)) return float.NaN;
            return ratio;
        }

        /// <summary>欧氏距离。</summary>
        public static float Dist(float ax, float ay, float bx, float by)
        {
            float dx = ax - bx;
            float dy = ay - by;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>夹到 [0,1]（NaN → 0）。</summary>
        public static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 0f;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        /// <summary>与帧率无关的一阶低通系数：dt 越大越接近 1（首帧 dt=0 → 1 = 直接落到目标）。</summary>
        public static float SmoothAlpha(float dtSec, float tauSec)
        {
            if (dtSec <= 0f || tauSec <= 0f) return 1f;
            return (float)(1.0 - Math.Exp(-dtSec / tauSec));
        }
    }

    /// <summary>
    /// 一个玩家的格子光标（平滑 + 迟滞）。每帧喂原始手腕坐标，输出格子编号；
    /// 没有可用手腕时调用 <see cref="Hold"/>（保持不动，不让光标乱跳）。
    /// </summary>
    public sealed class PoseGridCursor
    {
        private int _col;
        private int _row;
        private float _sx;
        private float _sy;
        private bool _has;

        /// <summary>当前格子编号（0..5）。</summary>
        public int Cell
        {
            get { return PoseHandMath.CellIndex(_col, _row); }
        }

        /// <summary>是否已经有过一帧有效手腕（false = 光标还没定位）。</summary>
        public bool HasPoint
        {
            get { return _has; }
        }

        /// <summary>平滑后的归一化坐标（诊断 / 截图日志用）。</summary>
        public float SmoothX
        {
            get { return _sx; }
        }

        /// <summary>平滑后的归一化坐标。</summary>
        public float SmoothY
        {
            get { return _sy; }
        }

        /// <summary>清状态（切页 / 重新开始选角时调）。</summary>
        public void Reset()
        {
            _col = 0;
            _row = 0;
            _sx = 0f;
            _sy = 0f;
            _has = false;
        }

        /// <summary>直接指定格子（遥控器 DPAD / 开发调试用）。</summary>
        public void SetCell(int cell)
        {
            _col = cell % PoseHandMath.GridCols;
            _row = cell / PoseHandMath.GridCols;
            PoseHandMath.CellCenter(cell, out _sx, out _sy);
            _has = true;
        }

        /// <summary>
        /// 喂一帧手腕（归一化坐标）：平滑 → 迟滞 → 格子。返回 true = 这一帧格子变了。
        /// </summary>
        public bool Update(float x, float y, float dtSec)
        {
            if (float.IsNaN(x) || float.IsNaN(y)) return false;
            x = PoseHandMath.Clamp01(x);
            y = PoseHandMath.Clamp01(y);

            if (!_has)
            {
                _sx = x;
                _sy = y;
                _has = true;
                _col = 0;
                _row = 0;
                PoseHandMath.StepCell(_sx, _sy, ref _col, ref _row);
                return true;   // 第一次落点 = 光标从 0 号格跳到真实位置，要重画
            }

            float a = PoseHandMath.SmoothAlpha(dtSec, PoseHandMath.SmoothTauSec);
            _sx += (x - _sx) * a;
            _sy += (y - _sy) * a;
            return PoseHandMath.StepCell(_sx, _sy, ref _col, ref _row);
        }

        /// <summary>没有手腕数据的一帧：光标停在原地（不清 _has，回来时接着用）。</summary>
        public void Hold()
        {
        }
    }

    /// <summary>
    /// 一个玩家的**自由光标**（选角屏：跟随右手腕连续移动的小光标）。
    /// 职责边界：
    ///   · 只把归一化手腕坐标做一次 0.05s 的一阶低通（<see cref="PoseHandMath.FreeSmoothTauSec"/>），
    ///     **不吸附、不迟滞、不取整** —— 光标停在手腕指的位置，哪怕那里是两格之间的缝隙；
    ///   · 归一化 → 网格矩形像素的映射在 <see cref="PoseHandMath.FreeCursorPoint"/>，
    ///     点 → 命中格在 <see cref="PoseHandMath.CellAtPoint"/>，本类只持有「连续坐标」这一个状态；
    ///   · 与 <see cref="PoseGridCursor"/> 并行存在：吸附光标继续服务 DPAD 与诊断读数，
    ///     两者互不调用、互不改写，吸附逻辑一行都没动。
    /// </summary>
    public sealed class PoseFreeCursor
    {
        private float _x;
        private float _y;
        private bool _has;

        /// <summary>是否已经有过一帧有效坐标（false = 还没定位，不要画）。</summary>
        public bool Has
        {
            get { return _has; }
        }

        /// <summary>平滑后的归一化 x（0 = 网格左，1 = 网格右）。</summary>
        public float X
        {
            get { return _x; }
        }

        /// <summary>平滑后的归一化 y（0 = 网格上，1 = 网格下）。</summary>
        public float Y
        {
            get { return _y; }
        }

        /// <summary>清状态（切页 / 新会话时调）。</summary>
        public void Reset()
        {
            _x = 0f;
            _y = 0f;
            _has = false;
        }

        /// <summary>直接落点（遥控器 / 编辑器截图夹具用）：不平滑，下一帧起从这一点继续。</summary>
        public void SetPoint(float x, float y)
        {
            _x = PoseHandMath.Clamp01(x);
            _y = PoseHandMath.Clamp01(y);
            _has = true;
        }

        /// <summary>
        /// 喂一帧手腕（归一化坐标）：首帧直接落点（不从上一次位置滑过去），之后一阶低通。
        /// 返回 true = 这一帧坐标可用；false = NaN 输入，调用方保持原状。
        /// </summary>
        public bool Update(float x, float y, float dtSec)
        {
            if (float.IsNaN(x) || float.IsNaN(y)) return false;
            x = PoseHandMath.Clamp01(x);
            y = PoseHandMath.Clamp01(y);
            if (!_has)
            {
                _x = x;
                _y = y;
                _has = true;
                return true;
            }
            float a = PoseHandMath.SmoothAlpha(dtSec, PoseHandMath.FreeSmoothTauSec);
            _x += (x - _x) * a;
            _y += (y - _y) * a;
            return true;
        }
    }

    /// <summary>
    /// 一只手的**量程**（归一化坐标下的 [min,max]），把「玩家自然挥手走过的那一小段」映射到**整个 3×2 网格**。
    /// 为什么要这一层：SDK 的手腕是**整帧归一化坐标**，但玩家站在电视前挥手时手只走过画面里很窄的一条
    /// （真机实测：静止 x 0.84~0.98；挥手时大约 0.30~0.65）。把 [0,1] 直接线性铺到网格上，
    /// 光标就只在一块 2×2 格的小矩形里动、四角格（01/04/09/12）永远到不了 —— 2026-11-25 用户实测的 bug。
    /// 规则：
    ///   · **扩张即时**：样本超出当前量程 → 那一侧立刻跟到样本（1 帧，不拖影）；
    ///   · **按「挥手」重贴（主路径）**：连着动了 <see cref="SweepSec"/> 秒、且包络跨度 &gt;= <see cref="SweepSpan"/>
    ///     才算一次「挥手」，这时量程**双向**贴到这次挥手的实测包络 ± <see cref="ConvergeMargin"/>
    ///     —— 这是秒级重贴，旧的手位（比如刚进门时手垂在 0.9）不会被当成有效量程一直粘着；
    ///     静止的手**永远不触发**（行程不足），所以不会「手放着一动不动把量程啃成一个点」；
    ///   · **空闲慢收缩（副路径）**：样本稳定待在量程内圈时，边界按每分钟最多 <see cref="ShrinkPerMinute"/>
    ///     量程往内挪一点点；只做细微贴合，不做主收敛（5%/分钟单靠它要 20 分钟才收得动，真机等不起，
    ///     所以主收敛放在上面的「挥手重贴」上）；
    ///   · **外侧 3% 死区**（<see cref="DeadZone"/>）：实测 [min,max] 映射到网格 0.028~0.972，
    ///     四角格照样命中，但极值抖动不会把光标顶到网格矩形外面；
    ///   · 手腕**可见度 &lt;= 0.5** 或**速度异常**（跳变 / 误检 &gt; <see cref="MaxSpeedN"/>）的帧不参与量程；
    ///   · **丢手超过 <see cref="ReleaseSec"/>** → 量程回默认并重新等挥手（换人 / 手放下了，旧量程不再可信）；
    ///   · 每轴独立（x 与 y 的量程互不影响），双人各持一个实例、互不影响。
    /// 纯数学：不引用 UnityEngine、不读输入；离线断言可以直接喂坐标数组。
    /// </summary>
    public sealed class PoseHandRange
    {
        /// <summary>
        /// 默认量程（没有实测数据时的初值，**每轴独立**）。2026-11-25 真机实测（594 条 1Hz，镜像后归一化手腕）：
        /// 整段 x 0.36~0.99 / y 0.13~0.61；静止时 x 0.84~0.96 / y 0.45~0.61。
        /// 所以初值取实测范围各留一点余量：x 0.32~1.00、y 0.10~0.65 —— 开局光标就铺满整块网格，
        /// 不会先被一个 0.25~0.75 的宽初值裁一下。
        /// </summary>
        public const float DefaultMinX = 0.32f;

        /// <summary>默认量程上限 x（见 <see cref="DefaultMinX"/>）。</summary>
        public const float DefaultMaxX = 1.00f;

        /// <summary>默认量程下限 y（见 <see cref="DefaultMinX"/>）。</summary>
        public const float DefaultMinY = 0.10f;

        /// <summary>默认量程上限 y（见 <see cref="DefaultMinX"/>）。</summary>
        public const float DefaultMaxY = 0.65f;

        /// <summary>x 轴的默认下限（等价 <see cref="DefaultMinX"/>，给只关心一维的调用方）。</summary>
        public const float DefaultMin = DefaultMinX;

        /// <summary>x 轴的默认上限（等价 <see cref="DefaultMaxX"/>）。</summary>
        public const float DefaultMax = DefaultMaxX;

        /// <summary>量程外侧死区比例 3%：实测极值映射到网格 0.028 / 0.972（不到绝对边，抖动不越界）。</summary>
        public const float DeadZone = 0.03f;

        /// <summary>重贴量程时在实测 min/max 外再留 10% 余量（玩家下一挥手比这一次大一点也不会顶死）。</summary>
        public const float ConvergeMargin = 0.10f;

        /// <summary>「一次挥手」至少持续的秒数（重贴之后重新计时）。</summary>
        public const float SweepSec = 0.8f;

        /// <summary>
        /// 「一次挥手」的位移门槛（归一化）：窗口内**包络跨度**（max-min）至少这么大才算真的在挥手。
        /// 为什么不用「累计行程」而用「跨度」：手腕抖动 / 检测噪声每帧都能累积出行程
        /// （0.005 × 30fps ≈ 0.15/s，会误判成挥手），但撑不开包络跨度 —— 只有真的挥出去才有跨度。
        /// </summary>
        public const float SweepSpan = 0.10f;

        /// <summary>量程最小跨度：手真的只抖了一点点时也不让量程小于它（否则呼吸都能扫过整块网格）。</summary>
        public const float MinSpan = 0.18f;

        /// <summary>量程最大跨度（输入本身 0..1，留一点余量给死区）。</summary>
        public const float MaxSpan = 1f;

        /// <summary>空闲慢收缩速率上限：每分钟最多缩 5% 量程。</summary>
        public const float ShrinkPerMinute = 0.05f;

        /// <summary>
        /// 参与量程的手腕可见度门槛（0.15）。真机实测 18 关节右手腕的 confidence 常在 0.2~0.4（例如 0.26），
        /// 门槛按原来的 0.5 会让量程**永远不更新**；噪声由「速度上限 + 包络跨度」两道闸挡住，不靠这个门槛。
        /// NaN（没有可见度数据）= 放行。
        /// </summary>
        public const float MinVisibility = 0.15f;

        /// <summary>速度上限（归一化 / 秒）：超过它当作跳变 / 误检，整帧丢弃。</summary>
        public const float MaxSpeedN = 6f;

        /// <summary>丢手这么久之后量程回默认（秒）。</summary>
        public const float ReleaseSec = 0.6f;

        private float _minX;
        private float _maxX;
        private float _minY;
        private float _maxY;

        // 一次「挥手」的实测包络 + 已持续时间 / 累计行程
        private float _envMinX;
        private float _envMaxX;
        private float _envMinY;
        private float _envMaxY;
        private bool _hasEnv;
        private float _sweepSec;
        private float _sweepPath;

        // 帧间：上一帧样本（算速度）+ 丢手计时
        private float _lastX;
        private float _lastY;
        private bool _hasLast;
        private float _lostSec;

        private int _snaps;

        /// <summary>构造：量程回默认（真机实测初值 x 0.32~1.00 / y 0.10~0.65），等第一段挥手。</summary>
        public PoseHandRange()
        {
            Reset();
        }

        /// <summary>当前量程下限 x（诊断日志读它）。</summary>
        public float MinX
        {
            get { return _minX; }
        }

        /// <summary>当前量程上限 x。</summary>
        public float MaxX
        {
            get { return _maxX; }
        }

        /// <summary>当前量程下限 y。</summary>
        public float MinY
        {
            get { return _minY; }
        }

        /// <summary>当前量程上限 y。</summary>
        public float MaxY
        {
            get { return _maxY; }
        }

        /// <summary>已经按实测挥手重贴过几次量程（0 = 还在用默认初值；诊断日志读它）。</summary>
        public int Snaps
        {
            get { return _snaps; }
        }

        /// <summary>是否已经按实测挥手重贴过量程（false = 还在用默认初值）。</summary>
        public bool Converged
        {
            get { return _snaps > 0; }
        }

        /// <summary>清状态：回默认量程 + 重新等挥手（新会话 / 换人时调）。</summary>
        public void Reset()
        {
            _minX = DefaultMinX;
            _maxX = DefaultMaxX;
            _minY = DefaultMinY;
            _maxY = DefaultMaxY;
            _envMinX = 0f;
            _envMaxX = 0f;
            _envMinY = 0f;
            _envMaxY = 0f;
            _hasEnv = false;
            _sweepSec = 0f;
            _sweepPath = 0f;
            _lastX = 0f;
            _lastY = 0f;
            _hasLast = false;
            _lostSec = 0f;
            _snaps = 0;
        }

        /// <summary>直接指定量程（夹具 / 标定用）：非法值忽略，跨度自动夹到 [MinSpan, MaxSpan]。</summary>
        public void SetRange(float minX, float maxX, float minY, float maxY)
        {
            if (!float.IsNaN(minX) && !float.IsNaN(maxX)) { _minX = minX; _maxX = maxX; }
            if (!float.IsNaN(minY) && !float.IsNaN(maxY)) { _minY = minY; _maxY = maxY; }
            ClampSpan(ref _minX, ref _maxX, DefaultMinX, DefaultMaxX);
            ClampSpan(ref _minY, ref _maxY, DefaultMinY, DefaultMaxY);
        }

        /// <summary>只映射、不改量程（诊断 / 截图夹具要「这个量程下 raw 会落在网格哪」时用）。</summary>
        public void Map(float x, float y, out float mx, out float my)
        {
            mx = MapAxis(x, _minX, _maxX);
            my = MapAxis(y, _minY, _maxY);
        }

        /// <summary>
        /// 推进一帧并输出**网格归一化坐标**（0 = 网格左/上，1 = 网格右/下）。
        /// 返回 true = 这一帧参与了量程更新（可见度够、速度正常）；
        /// false = 被拒（NaN / 可见度低 / 跳变），但 <paramref name="mx"/>/<paramref name="my"/> 仍按当前量程给出，
        /// 调用方照常用（拒的只是「不拿来改量程」）。
        /// </summary>
        public bool Step(float x, float y, float dtSec, float visibility, out float mx, out float my)
        {
            if (dtSec < 0f) dtSec = 0f;

            // 可见度：NaN = 没有可见度数据（例如手模型口径）→ 放行；有值就必须 >= MinVisibility。
            bool visOk = float.IsNaN(visibility) || visibility >= MinVisibility;
            bool usable = !float.IsNaN(x) && !float.IsNaN(y) && visOk;

            float speed = 0f;
            if (usable && _hasLast && dtSec > 1e-5f)
            {
                speed = PoseHandMath.Dist(x, y, _lastX, _lastY) / dtSec;
            }
            if (usable && speed > MaxSpeedN) usable = false;   // 跳变 / 误检：整帧丢弃

            if (!usable)
            {
                Hold(dtSec);
                Map(x, y, out mx, out my);
                return false;
            }

            float step = _hasLast ? PoseHandMath.Dist(x, y, _lastX, _lastY) : 0f;
            _lastX = x;
            _lastY = y;
            _hasLast = true;
            _lostSec = 0f;

            if (!_hasEnv)
            {
                _envMinX = x;
                _envMaxX = x;
                _envMinY = y;
                _envMaxY = y;
                _hasEnv = true;
            }
            else
            {
                if (x < _envMinX) _envMinX = x;
                if (x > _envMaxX) _envMaxX = x;
                if (y < _envMinY) _envMinY = y;
                if (y > _envMaxY) _envMaxY = y;
            }

            // 扩张即时：新极值立刻吃进量程（不拖影；旧量程再离谱，光标也不会被顶在外面出不来）
            if (x < _minX) _minX = x;
            if (x > _maxX) _maxX = x;
            if (y < _minY) _minY = y;
            if (y > _maxY) _maxY = y;

            // 凑够「一次挥手」（够久 + 包络真的张开）→ 量程双向重贴到这次挥手的包络；
            // 静止的手撑不开包络（抖动只累积行程、不累积跨度），永远不会走到这里
            _sweepSec += dtSec;
            _sweepPath += step;
            bool wideEnough = (_envMaxX - _envMinX) >= SweepSpan || (_envMaxY - _envMinY) >= SweepSpan;
            if (_sweepSec >= SweepSec && wideEnough)
            {
                SnapToEnvelope();
            }
            else
            {
                ShrinkSlowly(x, y, dtSec, step);
            }
            ClampSpan(ref _minX, ref _maxX, DefaultMinX, DefaultMaxX);
            ClampSpan(ref _minY, ref _maxY, DefaultMinY, DefaultMaxY);

            Map(x, y, out mx, out my);
            return true;
        }

        /// <summary>
        /// 这一帧没有可用手腕（丢帧 / 可见度低）：累计丢手时间，超过 <see cref="ReleaseSec"/> 量程回默认，
        /// 这样「手放下再举起来（或换了个人）」不会沿用上一次的量程。
        /// </summary>
        public void Hold(float dtSec)
        {
            if (dtSec < 0f) dtSec = 0f;
            _hasLast = false;
            _lostSec += dtSec;
            if (_lostSec < ReleaseSec) return;
            _lostSec = 0f;
            _hasEnv = false;
            _sweepSec = 0f;
            _sweepPath = 0f;
            _minX = DefaultMinX;
            _maxX = DefaultMaxX;
            _minY = DefaultMinY;
            _maxY = DefaultMaxY;
        }

        /// <summary>
        /// 按「这次挥手」重贴量程：量程 = 实测包络 ± <see cref="ConvergeMargin"/>（双向，可收可放）。
        /// 这一步**不受** <see cref="ShrinkPerMinute"/> 限制 —— 触发条件（连续动满 <see cref="SweepSec"/> 秒
        /// 且包络跨度 &gt;= <see cref="SweepSpan"/>）本身就排除了「静止锁死」，所以允许秒级到位。
        /// </summary>
        private void SnapToEnvelope()
        {
            float padX = (_envMaxX - _envMinX) * ConvergeMargin;
            float padY = (_envMaxY - _envMinY) * ConvergeMargin;
            _minX = _envMinX - padX;
            _maxX = _envMaxX + padX;
            _minY = _envMinY - padY;
            _maxY = _envMaxY + padY;
            ClampSpan(ref _minX, ref _maxX, DefaultMinX, DefaultMaxX);
            ClampSpan(ref _minY, ref _maxY, DefaultMinY, DefaultMaxY);
            _snaps++;
            _sweepSec = 0f;
            _sweepPath = 0f;
            // 下一段挥手从当前样本重新观察
            _envMinX = _lastX;
            _envMaxX = _lastX;
            _envMinY = _lastY;
            _envMaxY = _lastY;
            _hasEnv = true;
        }

        /// <summary>
        /// 空闲慢收缩：样本稳定待在量程内圈（离边界 &gt; 20% 量程）时才允许把那边界往内挪一点，
        /// 速率上限 = 每轴每分钟 5% 量程。只做细微贴合（主收敛在 <see cref="SnapToEnvelope"/>），
        /// 贴边抖动吃不掉量程。
        /// </summary>
        private void ShrinkSlowly(float x, float y, float dtSec, float step)
        {
            const float InnerBand = 0.20f;
            float spanX = _maxX - _minX;
            float spanY = _maxY - _minY;
            // 每轴每分钟最多缩 ShrinkPerMinute×量程 → 这一帧的额度 = dt/60 × 5% × 量程
            float budgetX = dtSec * ShrinkPerMinute * spanX / 60f;
            float budgetY = dtSec * ShrinkPerMinute * spanY / 60f;
            // 静止帧不收缩：一帧都没动的时候 x/y 就是同一个点，收下去会把量程锁死
            if (step < 1e-5f) return;

            if (x - _minX > InnerBand * spanX) _minX += budgetX;
            if (_maxX - x > InnerBand * spanX) _maxX -= budgetX;
            if (y - _minY > InnerBand * spanY) _minY += budgetY;
            if (_maxY - y > InnerBand * spanY) _maxY -= budgetY;
        }

        /// <summary>单轴映射：实测 [min,max] → 网格 0.028~0.972（外侧 3% 死区），结果夹在 [0,1]。</summary>
        private static float MapAxis(float v, float min, float max)
        {
            if (float.IsNaN(v)) return 0.5f;
            float span = max - min;
            if (span < 1e-5f) return 0.5f;
            float pad = DeadZone * span;
            float lo = min - pad;
            float hi = max + pad;
            float den = hi - lo;
            if (den < 1e-5f) return 0.5f;
            return PoseHandMath.Clamp01((v - lo) / den);
        }

        /// <summary>单轴跨度夹到 [<see cref="MinSpan"/>, <see cref="MaxSpan"/>]，围绕中心缩放。</summary>
        private static void ClampSpan(ref float min, ref float max, float defMin, float defMax)
        {
            if (float.IsNaN(min) || float.IsNaN(max))
            {
                min = defMin;
                max = defMax;
                return;
            }
            if (max < min)
            {
                float t = min;
                min = max;
                max = t;
            }
            float span = max - min;
            if (span < MinSpan)
            {
                float c = (min + max) * 0.5f;
                min = c - MinSpan * 0.5f;
                max = c + MinSpan * 0.5f;
            }
            else if (span > MaxSpan)
            {
                float c = (min + max) * 0.5f;
                min = c - MaxSpan * 0.5f;
                max = c + MaxSpan * 0.5f;
            }
            // 留出死区余量，但不许跑到荒谬的坐标上
            if (min < -0.25f) min = -0.25f;
            if (max > 1.25f) max = 1.25f;
        }
    }

    /// <summary>
    /// 握拳 → 「确定」的边沿状态机（0.45s 保持 + 双判据取或 + 可见度门槛 + 单次确认 + 松手复位）。
    /// 每帧喂 (可用 / SDK 拳状态 / ratio / 手腕可见度)，<see cref="Step"/> 返回 true = 这一帧产生了一次「确定」边沿。
    /// 规则（2026-11-25 用户口径）：
    ///   · 握拳 = `SDK HandStateType.Fist` **或** `ratio &lt; FistEnterRatio`，两路都要求
    ///     `VisWrist &gt; FistMinVisibility`（NaN 放行）；两路都没数据 → 不判确定；
    ///   · 保持满 <see cref="PoseHandMath.FistHoldSec"/>（0.45s）才发出一次边沿；**同一次握拳只发一次**
    ///     （`_confirmed` 锁住，保持期间不会连触发）；
    ///   · 确认后必须看到「张开」的正证据 `ratio &gt; FistExitRatio` 并稳定 <see cref="PoseHandMath.FistReleaseSec"/>
    ///     （0.15s）才解锁下一次确认；中途短暂张开（&lt;0.15s）不复位；
    ///   · 进选角屏后的 <see cref="PoseHandMath.ConfirmGraceSec"/>（0.8s）内完全忽略握拳。
    /// </summary>
    public sealed class PoseFistState
    {
        private float _holdSec;
        private float _releaseSec;
        private float _graceSec;
        private bool _raw;
        private bool _confirmed;

        /// <summary>当前是否处于「已确定」（握拳保持满后为 true，张开满 <see cref="PoseHandMath.FistReleaseSec"/> 后回 false）。</summary>
        public bool Confirmed
        {
            get { return _confirmed; }
        }

        /// <summary>当前原始判据是否成立（未计保持时间）。</summary>
        public bool Raw
        {
            get { return _raw; }
        }

        /// <summary>已保持秒数（0..HoldSec 左右，诊断 / 进度环用）。</summary>
        public float HoldSec
        {
            get { return _holdSec; }
        }

        /// <summary>最近一帧的 ratio（NaN = 无手部数据）。</summary>
        public float Ratio
        {
            get { return _ratio; }
        }

        private float _ratio = float.NaN;

        /// <summary>进度 0..1（= 保持时间 / <see cref="PoseHandMath.FistHoldSec"/>），光标进度环读它。</summary>
        public float Progress
        {
            get
            {
                if (_holdSec <= 0f) return 0f;
                float p = _holdSec / PoseHandMath.HoldSec;
                return p > 1f ? 1f : p;
            }
        }

        /// <summary>已经张开多少秒（确认后的解锁计时，诊断用）。</summary>
        public float ReleaseSec
        {
            get { return _releaseSec; }
        }

        /// <summary>进选角屏后剩余的忽略秒数（诊断用；0 = 已过保护期）。</summary>
        public float GraceSec
        {
            get { return _graceSec; }
        }

        /// <summary>清状态（立即处于可判状态，没有保护期）。</summary>
        public void Reset()
        {
            _holdSec = 0f;
            _releaseSec = 0f;
            _graceSec = 0f;
            _raw = false;
            _confirmed = false;
            _ratio = float.NaN;
        }

        /// <summary>
        /// 进选角屏时调用：清状态 + 打开 <see cref="PoseHandMath.ConfirmGraceSec"/> 保护期。
        /// 每次 <c>Show</c> 都要调（回准备页再进选角也算「刚进页面」）。
        /// </summary>
        public void ArmGrace()
        {
            Reset();
            _graceSec = PoseHandMath.ConfirmGraceSec;
        }

        /// <summary>旧签名（没有可见度数据）：等价于 visWrist = NaN（放行）。</summary>
        public bool Step(bool tracked, bool sdkFist, float ratio, float dtSec)
        {
            return Step(tracked, sdkFist, ratio, float.NaN, dtSec);
        }

        /// <summary>
        /// 推进一帧。<paramref name="tracked"/> = 本帧有 21 点手部数据；<paramref name="sdkFist"/> = SDK 报的静态度；
        /// <paramref name="ratio"/> = 指尖距 / 掌宽（NaN = 算不出）；<paramref name="visWrist"/> = 手腕可见度
        /// （NaN = 没有可见度数据，放行）。返回 true = 这一帧刚好完成「确定」（同一次握拳只返回一次）。
        /// </summary>
        public bool Step(bool tracked, bool sdkFist, float ratio, float visWrist, float dtSec)
        {
            _ratio = ratio;
            if (dtSec < 0f) dtSec = 0f;

            // 进选角屏后的忽略窗口：按墙钟走（没有手部数据的帧也要倒计时）。
            if (_graceSec > 0f)
            {
                _graceSec -= dtSec;
                if (_graceSec < 0f) _graceSec = 0f;
                _raw = false;
                _holdSec = 0f;
                _releaseSec = 0f;
                return false;
            }

            bool visOk = float.IsNaN(visWrist) || visWrist > PoseHandMath.FistMinVisibility;
            bool ratioValid = tracked && !float.IsNaN(ratio);
            bool sdkFistNow = tracked && sdkFist;
            bool fist = visOk && (sdkFistNow || (ratioValid && ratio < PoseHandMath.EnterRatio));
            // 两路都不给数据（ratio = NaN 且没有 SDK 手态）→ 不判确定。
            if (!ratioValid && !sdkFistNow) fist = false;

            // 迟滞：进入用 FistEnterRatio，退出必须 ratio > FistExitRatio（SDK 拳态取或时保持拳）。
            if (_raw)
            {
                if (!visOk) _raw = false;   // 可见度不够：本帧判据失效（不拿不可信的帧保持握拳）
                else if (!sdkFistNow && (!ratioValid || ratio > PoseHandMath.ExitRatio)) _raw = false;
            }
            else if (fist)
            {
                _raw = true;
            }

            if (_raw)
            {
                _releaseSec = 0f;
                _holdSec += dtSec;
                if (!_confirmed && _holdSec >= PoseHandMath.HoldSec)
                {
                    _confirmed = true;
                    return true;
                }
                return false;
            }

            _holdSec = 0f;
            if (!_confirmed) return false;

            // 确认后：必须看到「张开」的正证据（ratio > ExitRatio）并稳定 FistReleaseSec 才解锁。
            // 没数据（ratio = NaN 且无 SDK 拳）不算张开，保持「已确认」，避免手被遮挡时二次确认。
            bool open = visOk && ratioValid && ratio > PoseHandMath.ExitRatio;
            if (open)
            {
                _releaseSec += dtSec;
                if (_releaseSec >= PoseHandMath.FistReleaseSec)
                {
                    _releaseSec = 0f;
                    _confirmed = false;
                }
            }
            else
            {
                _releaseSec = 0f;
            }
            return false;
        }
    }
}
