using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using PoseSnake.Config;
using UnityEngine;

namespace PoseSnake.Input
{
    /// <summary>
    /// 体感日志 35 列的列名与中文说明（唯一真相源：与 `pose-snake/js/poselog.js` 的 COLUMNS 逐条对齐）。
    /// 玩法职责：给 CSV 表头、JSON 的 columns 对象和文档共用同一份顺序 / 文案，避免导出后列名对不上。
    /// </summary>
    public static class PoseLogSchema
    {
        /// <summary>列数（35，顺序即 CSV 列顺序）。</summary>
        public const int ColumnCount = 35;

        // 顺序必须与 poselog.js 的对象字面量一致：表头取首条记录 key，列错位会让整份日志不可读。
        private static readonly string[] s_keys =
        {
            "t", "f", "state", "seen", "hold", "ctrl", "kb", "hand", "reason", "useHips", "ct",
            "vLS", "vRS", "vLH", "vRH", "vElb", "vWri",
            "cx", "cy", "wx", "wy", "ex", "ey", "torso", "distN",
            "dead", "angle", "heading", "diff", "spd", "spdRaw", "raised", "raiseT", "fps", "score"
        };

        private static readonly string[] s_labels =
        {
            "相对开局的毫秒数",
            "主循环帧号",
            "游戏状态 ready/playing",
            "本帧是否检测到人 1/0",
            "是否沿用旧方向 1/0",
            "本帧是否给蛇控制量 1/0",
            "本帧方向是否来自键盘兜底 1/0（1 表示不是体感输入，分析识别时要排除）",
            "实际控制手 auto/right / right / left",
            "姿态不可用原因 no-pose / low-shoulder / low-arm / 空",
            "腰部基准是否用了髋点 1/0，0 = 上半身降级（用肩宽估腰）",
            "圆心刻度 0=脖子(双肩中点) / 0.35=胸口 / 0.5=旧版躯干正中 / 1=腰(双髋中点)",
            "左肩可见性",
            "右肩可见性",
            "左髋可见性",
            "右髋可见性",
            "控制手肘可见性",
            "控制手腕可见性",
            "插值后的圆心 x（镜像后像素）",
            "插值后的圆心 y",
            "手腕 x",
            "手腕 y",
            "手肘 x",
            "手肘 y",
            "躯干基准长度（像素）",
            "手腕离圆心的归一化距离",
            "是否通过死区 1/0（0 = 方向角没更新）",
            "体感目标角度（度，屏幕坐标）",
            "蛇头当前朝向（度）",
            "目标角度与蛇头的差（度，绝对值）",
            "手腕距离映射出的速度倍率（已平滑，默认 0.80~1.20）",
            "平滑前的目标速度倍率",
            "是否判定为举手 1/0",
            "举手已保持秒数",
            "主循环帧率（realDt 钳制后）",
            "当前分数"
        };

        /// <summary>35 个列名（按 CSV / JSON records 的顺序）。</summary>
        public static IReadOnlyList<string> Keys
        {
            get { return s_keys; }
        }

        /// <summary>与 Keys 一一对应的中文说明。</summary>
        public static IReadOnlyList<string> Labels
        {
            get { return s_labels; }
        }

        /// <summary>取某列的中文说明；未知列返回空串（不抛异常，避免导出时因为一个坏列名整份失败）。</summary>
        public static string LabelOf(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            for (int i = 0; i < s_keys.Length; i++)
            {
                if (s_keys[i] == key) return s_labels[i];
            }
            return "";
        }
    }

    /// <summary>
    /// 一帧「世界侧摘要」：体感日志自己看不到的列（游戏状态 / 是否给控制量 / 蛇头朝向 / 帧率 / 分数）由 Boot 每帧填进来。
    /// 玩法职责：把日志模块与 GameWorld / HUD 解耦；未知的朝向 / 帧率填 NaN，未维护的分数留 null，日志对应列输出 null。
    /// </summary>
    public struct PoseLogWorld
    {
        /// <summary>游戏状态常量字符串："ready" / "playing" / "finished"（传静态字符串，不要每帧 new）。</summary>
        public string State;

        /// <summary>本帧是否真的给蛇控制量（原型 extra.controlUsed = seen || hold）。</summary>
        public bool ControlUsed;

        /// <summary>蛇头当前朝向（度）；NaN = 不知道，日志的 heading / diff 输出 null。</summary>
        public float HeadingDeg;

        /// <summary>主循环帧率（realDt 钳制后）；NaN = 不知道，日志的 fps 输出 null。</summary>
        public float Fps;

        /// <summary>当前分数（本工程不维护积分制；null = 没有这个读数）。</summary>
        public int? Score;

        /// <summary>常用构造：只填必须项，朝向 / 帧率 / 分数默认未知。</summary>
        public static PoseLogWorld Create(string state, bool controlUsed, float headingDeg, float fps, int? score)
        {
            PoseLogWorld w = new PoseLogWorld();
            w.State = state;
            w.ControlUsed = controlUsed;
            w.HeadingDeg = headingDeg;
            w.Fps = fps;
            w.Score = score;
            return w;
        }
    }

    /// <summary>
    /// 体感日志的一行（35 列，与 poselog.js 的 record 字段一一对应）。
    /// 玩法职责：只存已定稿的读数（该取整的已取整、相机几何保留原始 float），采样时不再做二次格式化。
    /// 可空列用 null 表示原型里的 null（NaN / 没有该读数），导出成 JSON 的 null、CSV 的空字段。
    /// </summary>
    public struct PoseLogRecord
    {
        /// <summary>相对开局的毫秒数（保留 1 位）。</summary>
        public double T;

        /// <summary>日志自己的采样帧号（每次 Sample 递增，含被节流丢弃的帧）。</summary>
        public int F;

        /// <summary>游戏状态 ready / playing / finished。</summary>
        public string State;

        /// <summary>本帧是否检测到人（1/0）。</summary>
        public int Seen;

        /// <summary>是否沿用旧方向（1/0）。</summary>
        public int Hold;

        /// <summary>本帧是否给蛇控制量（1/0）。</summary>
        public int Ctrl;

        /// <summary>方向是否来自键盘兜底（1/0）。</summary>
        public int Kb;

        /// <summary>实际控制手 auto/right / right / left（空串 = 不知道）。</summary>
        public string Hand;

        /// <summary>姿态不可用原因（空串 = 正常帧）。</summary>
        public string Reason;

        /// <summary>腰部是否用髋点：1 = 全身，0 = 上半身降级，null = 没有姿态。</summary>
        public int? UseHips;

        /// <summary>圆心刻度（保留 2 位）。</summary>
        public float? Ct;

        /// <summary>左肩可见性（保留 2 位）。</summary>
        public float? VLS;

        /// <summary>右肩可见性（保留 2 位）。</summary>
        public float? VRS;

        /// <summary>左髋可见性（保留 2 位）。</summary>
        public float? VLH;

        /// <summary>右髋可见性（保留 2 位）。</summary>
        public float? VRH;

        /// <summary>控制手手肘可见性（保留 2 位）。</summary>
        public float? VElb;

        /// <summary>控制手腕可见性（保留 2 位）。</summary>
        public float? VWri;

        /// <summary>圆心 x（镜像后像素）。</summary>
        public float? Cx;

        /// <summary>圆心 y（镜像后像素）。</summary>
        public float? Cy;

        /// <summary>手腕 x（镜像后像素）。</summary>
        public float? Wx;

        /// <summary>手腕 y（镜像后像素）。</summary>
        public float? Wy;

        /// <summary>手肘 x（镜像后像素）。</summary>
        public float? Ex;

        /// <summary>手肘 y（镜像后像素）。</summary>
        public float? Ey;

        /// <summary>躯干基准长度（像素）。</summary>
        public float? Torso;

        /// <summary>手腕离圆心的归一化距离。</summary>
        public float? DistN;

        /// <summary>是否通过死区（1/0）。</summary>
        public int Dead;

        /// <summary>体感目标角度（度，保留 1 位）。</summary>
        public float? Angle;

        /// <summary>蛇头当前朝向（度，保留 1 位）。</summary>
        public float? Heading;

        /// <summary>目标角度与蛇头的差（度，保留 1 位）。</summary>
        public float? Diff;

        /// <summary>平滑后的速度倍率（保留 3 位）。</summary>
        public float? Spd;

        /// <summary>平滑前的目标速度倍率（保留 3 位）。</summary>
        public float? SpdRaw;

        /// <summary>是否判定为举手（1/0）。</summary>
        public int Raised;

        /// <summary>举手已保持秒数（保留 2 位）。</summary>
        public float? RaiseT;

        /// <summary>主循环帧率（保留 1 位）。</summary>
        public float? Fps;

        /// <summary>当前分数（本工程没有积分制时为 null）。</summary>
        public int? Score;
    }

    /// <summary>
    /// 体感日志的汇总统计（对应 poselog.js 的 summary()，14 项：13 项指标 + 会话 id）。
    /// 玩法职责：一眼看出识别率 / 丢帧 / 死区是否挡住方向 / 角度有没有真的在变；只在导出或显式调用时计算。
    /// </summary>
    public sealed class PoseLogSummary
    {
        /// <summary>记录条数。</summary>
        public int Records;

        /// <summary>会话时长（秒，首尾记录差，至少 1 秒，保留 1 位）。</summary>
        public double DurationSec;

        /// <summary>seen = 1 的占比（%）。</summary>
        public double SeenRatePct;

        /// <summary>hold = 1 的占比（%）。</summary>
        public double HoldRatePct;

        /// <summary>dead = 1 的占比（%）。</summary>
        public double DeadzonePassPct;

        /// <summary>useHips = 0 的占比（%，上半身降级）。</summary>
        public double UpperBodyFallbackPct;

        /// <summary>本次会话出现过的圆心刻度（去重升序）。</summary>
        public List<float> CenterTValues;

        /// <summary>连续丢失的次数（从 seen 变 false 的那一条开始算一次）。</summary>
        public int LostEvents;

        /// <summary>最长连续丢失的采样条数。</summary>
        public int MaxLostSamples;

        /// <summary>丢失原因 → 条数（按原因字符串去重）。</summary>
        public Dictionary<string, int> LostReasons;

        /// <summary>角度累计变化量（度，只统计相邻两条都 seen 的采样）。</summary>
        public double AngleTravelDeg;

        /// <summary>每秒角度累计变化量（度/秒）。</summary>
        public double AngleTravelDegPerSec;

        /// <summary>记录是否发生过超上限丢弃（一旦置 true 不会自动复位，Start/Clear 才清）。</summary>
        public bool Truncated;

        /// <summary>本次录制的会话 id（ISO 8601 UTC）。</summary>
        public string SessionId;
    }

    /// <summary>
    /// 一次导出落盘的结果（对应 poselog.js download() 返回的 { name, records, bytes }）。
    /// 玩法职责：让 UI 能提示「导出了哪个文件、多少条、多少字节」，不用自己再查文件系统。
    /// </summary>
    public struct PoseLogExport
    {
        /// <summary>文件名（pose-snake-log-YYYYMMDD-HHMMSS.json / .csv）。</summary>
        public string Name;

        /// <summary>完整落盘路径（默认在 Application.persistentDataPath 下）。</summary>
        public string Path;

        /// <summary>导出的记录条数。</summary>
        public int Records;

        /// <summary>文件字节数。</summary>
        public long Bytes;
    }

    /// <summary>
    /// 体感输入日志（pose-snake/js/poselog.js 的 C# 复刻）：20Hz 常规采样 + 状态指纹跳变强制补记，环形上限 30000 条，
    /// 导出 JSON / CSV 到 Application.persistentDataPath。
    /// 玩法职责：把「识别到底有没有工作、方向有没有跟手」变成可事后分析的数据；不参与任何判定，不读设备，不推进世界时间。
    /// 时间口径：Start / Sample 用真实时间（Stopwatch / 未缩放），绝不用物理 dt；Sample 的显式 nowMs 重载只给离线断言 / 回放用。
    /// </summary>
    public sealed class PoseLog
    {
        // 与 poselog.js 的 cfg.sampleMs / cfg.maxRecords 默认值同源（GameConfig.PoseLog）。
        private const float DefaultSampleMs = GameConfig.PoseLog.SampleMs;
        private const int DefaultMaxRecords = GameConfig.PoseLog.MaxRecords;

        /// <summary>超上限时一次性丢弃的最旧条数（poselog.js 的 splice(0, 500)）。</summary>
        public const int TruncateBatch = 500;

        /// <summary>导出 JSON 的格式版本（与 poselog.js 的 version: 1 对齐）。</summary>
        public const int FormatVersion = 1;

        private readonly float _sampleMs;
        private readonly PoseLogRecord[] _records;

        private int _head;
        private int _count;
        private int _frame;
        private bool _started;
        private bool _enabled;
        private bool _truncated;
        private bool _hasFingerprint;

        private double _sessionStartMs;
        private double _lastSampleAtMs;
        private string _sessionId;
        private Fingerprint _lastFingerprint;

        // 导出才用到的复用缓冲；采样路径不碰它们，避免每帧产生字符串垃圾。
        private readonly StringBuilder _json = new StringBuilder(64 * 1024);
        private readonly StringBuilder _csv = new StringBuilder(64 * 1024);
        private readonly StringBuilder _recordJson = new StringBuilder(1024);
        private readonly StringBuilder _recordCsv = new StringBuilder(512);

        /// <summary>按 GameConfig.PoseLog 的默认值构造（默认开启，但需要显式 Start 才开始录制）。</summary>
        public PoseLog()
            : this(DefaultSampleMs, DefaultMaxRecords, GameConfig.PoseLog.Enabled)
        {
        }

        /// <summary>按指定采样间隔 / 上限构造（默认开启）；参数非法时夹到安全值。</summary>
        public PoseLog(float sampleMs, int maxRecords)
            : this(sampleMs, maxRecords, true)
        {
        }

        /// <summary>按指定采样间隔 / 上限 / 开关构造（离线断言与设置面板用）。</summary>
        public PoseLog(float sampleMs, int maxRecords, bool enabled)
        {
            _sampleMs = (sampleMs > 0f && !float.IsInfinity(sampleMs)) ? sampleMs : DefaultSampleMs;
            int capacity = maxRecords > 0 ? maxRecords : DefaultMaxRecords;
            _records = new PoseLogRecord[capacity];
            _enabled = enabled;
            _sessionId = "";
        }

        /// <summary>是否正在录制（false = 暂停：Sample 直接返回，不推进帧号也不写记录）。</summary>
        public bool Enabled
        {
            get { return _enabled; }
            set { _enabled = value; }
        }

        /// <summary>是否已经 Start 过（Stop 之后为 false；导出仍可读上一次的记录）。</summary>
        public bool Started
        {
            get { return _started; }
        }

        /// <summary>当前记录条数（0..Capacity）。</summary>
        public int Count
        {
            get { return _count; }
        }

        /// <summary>环形缓冲容量（默认 30000）。</summary>
        public int Capacity
        {
            get { return _records.Length; }
        }

        /// <summary>常规采样间隔（毫秒，默认 50ms = 20Hz）。</summary>
        public float SampleMs
        {
            get { return _sampleMs; }
        }

        /// <summary>采样帧号（每次 Sample 递增；被 50ms 节流丢弃的帧也计数）。</summary>
        public int Frame
        {
            get { return _frame; }
        }

        /// <summary>是否发生过超上限丢弃（一次丢 500 条）。</summary>
        public bool Truncated
        {
            get { return _truncated; }
        }

        /// <summary>本次录制的会话 id（ISO 8601 UTC；Start 时生成）。</summary>
        public string SessionId
        {
            get { return _sessionId; }
        }

        /// <summary>开新一段录制：清空记录 / 截断标记 / 帧号 / 指纹，会话计时从现在开始（摄像头就绪 / Clear 时调用）。</summary>
        public void Start()
        {
            Start(NowMs());
        }

        /// <summary>以指定的真实毫秒时间戳开新会话（离线断言 / 回放用；正常运行请调无参 Start）。</summary>
        public void Start(double nowMs)
        {
            _head = 0;
            _count = 0;
            _truncated = false;
            _hasFingerprint = false;
            _lastFingerprint = default(Fingerprint);
            _frame = 0;
            _lastSampleAtMs = double.NegativeInfinity;
            _sessionStartMs = nowMs;
            _started = true;
            _sessionId = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        }

        /// <summary>停止录制（保留已有记录，导出 / 统计仍可读；再次 Start 会开新会话）。</summary>
        public void Stop()
        {
            _started = false;
        }

        /// <summary>清空当前会话并重开录制（等价 poselog.js 的 clear() → start()，不改变 Enabled）。</summary>
        public void Clear()
        {
            Start();
        }

        /// <summary>
        /// 每帧调用一次（由 Boot 在输入采样之后调）：常规 50ms 记一条，8 段状态指纹变化时立即补记一条。
        /// dbg 来自 PoseRouter / PoseSourceBase 的 Debug；world 提供状态 / 控制量 / 朝向 / 帧率 / 分数。
        /// </summary>
        public void Sample(PoseDebug dbg, PoseLogWorld world)
        {
            Sample(dbg, world, NowMs());
        }

        /// <summary>
        /// 指定真实毫秒时间戳的采样重载（离线断言 / 回放用）。
        /// 节流口径与原型一致：指纹没变且距上一条不足 SampleMs 时丢弃（仍推进帧号）；
        /// 指纹变化则不论间隔立即记一条，保证「识别断掉的那一帧」一定在日志里。
        /// </summary>
        public void Sample(PoseDebug dbg, PoseLogWorld world, double nowMs)
        {
            if (!_enabled || !_started) return;

            _frame++;

            Fingerprint current = CaptureFingerprint(dbg, world.State);
            bool changed = !_hasFingerprint || !current.SameAs(_lastFingerprint);
            _lastFingerprint = current;
            _hasFingerprint = true;

            if (!changed && nowMs - _lastSampleAtMs < _sampleMs) return;

            _lastSampleAtMs = nowMs;
            PoseLogRecord rec = BuildRecord(dbg, world, nowMs);
            Add(rec);
        }

        /// <summary>取第 index 条记录（0 = 最旧；环形缓冲按时间顺序给出）；越界返回 default。</summary>
        public PoseLogRecord GetRecord(int index)
        {
            if (index < 0 || index >= _count) return default(PoseLogRecord);
            int slot = _head + index;
            if (slot >= _records.Length) slot -= _records.Length;
            return _records[slot];
        }

        /// <summary>
        /// 汇总统计（对应 poselog.js summary()）：识别率 / hold 率 / 死区通过率 / 上半身降级率、
        /// 圆心刻度集合、连续丢失、角度累计变化、截断标记与会话 id。只在导出或显式调用时计算。
        /// </summary>
        public PoseLogSummary Summary()
        {
            PoseLogSummary s = new PoseLogSummary();
            s.Records = _count;
            s.CenterTValues = new List<float>();
            s.LostReasons = new Dictionary<string, int>(StringComparer.Ordinal);
            s.SessionId = _sessionId;
            s.Truncated = _truncated;

            if (_count == 0) return s;

            int seen = 0;
            int hold = 0;
            int dead = 0;
            int hipsFallback = 0;
            int lostEvents = 0;
            int maxLost = 0;
            int currentLost = 0;

            double firstT = 0;
            double lastT = 0;
            double travel = 0;
            bool hasLastAngle = false;
            bool lastSeen = false;
            float lastAngle = 0f;

            for (int i = 0; i < _count; i++)
            {
                PoseLogRecord r = GetRecord(i);

                if (i == 0) firstT = r.T;
                if (i == _count - 1) lastT = r.T;

                if (r.Seen != 0) seen++;
                if (r.Hold != 0) hold++;
                if (r.Dead != 0) dead++;
                if (r.UseHips.HasValue && r.UseHips.Value == 0) hipsFallback++;

                if (r.Ct.HasValue)
                {
                    bool exists = false;
                    for (int k = 0; k < s.CenterTValues.Count; k++)
                    {
                        if (s.CenterTValues[k] == r.Ct.Value) { exists = true; break; }
                    }
                    if (!exists)
                    {
                        s.CenterTValues.Add(r.Ct.Value);
                    }
                }

                if (r.Seen == 0)
                {
                    currentLost++;
                    if (currentLost == 1) lostEvents++;
                    if (currentLost > maxLost) maxLost = currentLost;
                    if (!string.IsNullOrEmpty(r.Reason))
                    {
                        int n;
                        s.LostReasons.TryGetValue(r.Reason, out n);
                        s.LostReasons[r.Reason] = n + 1;
                    }
                }
                else
                {
                    currentLost = 0;
                }

                // 角度累计变化量只统计相邻两条都 seen 的采样；单条没角度就断开累计链。
                if (r.Seen != 0 && r.Angle.HasValue)
                {
                    if (lastSeen && hasLastAngle) travel += AngleGap(lastAngle, r.Angle.Value);
                    lastAngle = r.Angle.Value;
                    hasLastAngle = true;
                    lastSeen = true;
                }
                else
                {
                    lastSeen = false;
                }
            }

            if (s.CenterTValues.Count > 1) s.CenterTValues.Sort();

            double dur = Math.Max(1.0, lastT - firstT);
            double durSec = dur / 1000.0;

            s.DurationSec = Round1(durSec);
            s.SeenRatePct = Round1(seen * 100.0 / _count);
            s.HoldRatePct = Round1(hold * 100.0 / _count);
            s.DeadzonePassPct = Round1(dead * 100.0 / _count);
            s.UpperBodyFallbackPct = Round1(hipsFallback * 100.0 / _count);
            s.LostEvents = lostEvents;
            s.MaxLostSamples = maxLost;
            s.AngleTravelDeg = Round1(travel);
            s.AngleTravelDegPerSec = Round1(travel / durSec);
            return s;
        }

        /// <summary>完整 JSON 字符串：app / version / sessionId / exportedAt / columns / config / summary / records。</summary>
        public string ToJson()
        {
            _json.Length = 0;
            StringBuilder sb = _json;
            PoseLogSummary summary = Summary();

            sb.Append("{\n");
            sb.Append("  \"app\": ");
            AppendJsonString(sb, "Pose Snake 体感输入日志");
            sb.Append(",\n  \"version\": ").Append(FormatVersion);
            sb.Append(",\n  \"sessionId\": ");
            AppendJsonString(sb, _sessionId);
            sb.Append(",\n  \"exportedAt\": ");
            AppendJsonString(sb, UtcNowIso());
            sb.Append(",\n  \"columns\": {\n");
            for (int i = 0; i < PoseLogSchema.ColumnCount; i++)
            {
                sb.Append("    ");
                AppendJsonString(sb, PoseLogSchema.Keys[i]);
                sb.Append(": ");
                AppendJsonString(sb, PoseLogSchema.Labels[i]);
                sb.Append(i + 1 < PoseLogSchema.ColumnCount ? ",\n" : "\n");
            }
            sb.Append("  },\n  \"config\": {\n");
            AppendConfig(sb);
            sb.Append("  },\n  \"summary\": ");
            AppendSummaryJson(sb, summary);
            sb.Append(",\n  \"records\": [");

            for (int i = 0; i < _count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("\n    ");
                AppendRecordJson(sb, GetRecord(i));
            }
            if (_count > 0) sb.Append("\n  ");
            sb.Append("]\n}");
            return sb.ToString();
        }

        /// <summary>
        /// CSV 字符串：表头 + 每条记录一行（UTF-8 BOM、\r\n、含逗号 / 引号 / 换行的字段加引号并双写引号）。
        /// 无记录时返回空串（与 poselog.js 的 toCSV 一致）。
        /// </summary>
        public string ToCsv()
        {
            if (_count == 0) return "";
            _csv.Length = 0;
            StringBuilder sb = _csv;

            sb.Append('\uFEFF');
            for (int i = 0; i < PoseLogSchema.ColumnCount; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(PoseLogSchema.Keys[i]);
            }

            for (int i = 0; i < _count; i++)
            {
                sb.Append("\r\n");
                AppendRecordCsv(sb, GetRecord(i));
            }
            return sb.ToString();
        }

        /// <summary>导出 JSON 到指定目录（默认 Application.persistentDataPath），返回文件名 / 路径 / 条数 / 字节数。</summary>
        public PoseLogExport ExportJson(string directory = null)
        {
            return Export(directory, "json", ToJson());
        }

        /// <summary>导出 CSV 到指定目录（默认 Application.persistentDataPath），返回文件名 / 路径 / 条数 / 字节数。</summary>
        public PoseLogExport ExportCsv(string directory = null)
        {
            return Export(directory, "csv", ToCsv());
        }

        // ------------------------------------------------------------------
        // 采样内部
        // ------------------------------------------------------------------

        private struct Fingerprint
        {
            public int Seen;
            public int Hold;
            public int Keyboard;
            public int Deadzone;
            public string Hand;
            public string Reason;
            public float CenterT;
            public string State;

            public bool SameAs(Fingerprint other)
            {
                if (Seen != other.Seen) return false;
                if (Hold != other.Hold) return false;
                if (Keyboard != other.Keyboard) return false;
                if (Deadzone != other.Deadzone) return false;
                if (CenterT != other.CenterT && !(float.IsNaN(CenterT) && float.IsNaN(other.CenterT))) return false;
                if (!string.Equals(Hand, other.Hand, StringComparison.Ordinal)) return false;
                if (!string.Equals(Reason, other.Reason, StringComparison.Ordinal)) return false;
                if (!string.Equals(State, other.State, StringComparison.Ordinal)) return false;
                return true;
            }
        }

        private static Fingerprint CaptureFingerprint(PoseDebug dbg, string state)
        {
            Fingerprint f = new Fingerprint();
            f.Seen = dbg.Seen ? 1 : 0;
            f.Hold = dbg.Hold ? 1 : 0;
            f.Keyboard = dbg.Keyboard ? 1 : 0;
            f.Deadzone = dbg.DeadzonePass ? 1 : 0;
            f.Hand = dbg.Hand ?? "";
            f.Reason = dbg.Reason ?? "";
            f.CenterT = float.IsNaN(dbg.CenterT) || float.IsInfinity(dbg.CenterT) ? float.NaN : Round2(dbg.CenterT);
            f.State = state ?? "";
            return f;
        }

        private PoseLogRecord BuildRecord(PoseDebug dbg, PoseLogWorld world, double nowMs)
        {
            PoseLogRecord r = new PoseLogRecord();
            r.T = Round1(nowMs - _sessionStartMs);
            r.F = _frame;
            r.State = world.State ?? "";
            r.Seen = dbg.Seen ? 1 : 0;
            r.Hold = dbg.Hold ? 1 : 0;
            r.Ctrl = world.ControlUsed ? 1 : 0;
            r.Kb = dbg.Keyboard ? 1 : 0;
            r.Hand = dbg.Hand ?? "";
            r.Reason = dbg.Reason ?? "";

            // 原型丢帧时 debug.useHips = null；只有「有姿态」的帧才参与上半身降级率。
            r.UseHips = dbg.HasPose ? (dbg.UseHips ? 1 : 0) : (int?)null;
            r.Ct = FiniteOrNull(Round2(dbg.CenterT));

            r.VLS = FiniteOrNull(Round2(dbg.VisLeftShoulder));
            r.VRS = FiniteOrNull(Round2(dbg.VisRightShoulder));
            r.VLH = FiniteOrNull(Round2(dbg.VisLeftHip));
            r.VRH = FiniteOrNull(Round2(dbg.VisRightHip));
            r.VElb = FiniteOrNull(Round2(dbg.VisElbow));
            r.VWri = FiniteOrNull(Round2(dbg.VisWrist));

            // 几何与原型一样保留原始像素读数，不在这里取整（HUD / 复盘要看亚像素级抖动）。
            r.Cx = FiniteOrNull(dbg.Center.x);
            r.Cy = FiniteOrNull(dbg.Center.y);
            r.Wx = FiniteOrNull(dbg.Wrist.x);
            r.Wy = FiniteOrNull(dbg.Wrist.y);
            r.Ex = FiniteOrNull(dbg.Elbow.x);
            r.Ey = FiniteOrNull(dbg.Elbow.y);
            r.Torso = FiniteOrNull(dbg.TorsoPx);
            r.DistN = FiniteOrNull(dbg.DistN);

            r.Dead = dbg.DeadzonePass ? 1 : 0;
            r.Angle = FiniteOrNull(Round1(dbg.AngleDeg));
            r.Heading = FiniteOrNull(Round1(world.HeadingDeg));
            if (r.Angle.HasValue && r.Heading.HasValue)
            {
                r.Diff = FiniteOrNull(Round1(AngleGap(r.Angle.Value, r.Heading.Value)));
            }
            else
            {
                r.Diff = null;
            }

            // 原型 signal.speedScale ?? 1：没有读数时按 1 记录，而不是 null。
            r.Spd = FiniteOrNull(Round3(float.IsNaN(dbg.SpeedScale) || float.IsInfinity(dbg.SpeedScale) ? 1f : dbg.SpeedScale));
            r.SpdRaw = FiniteOrNull(Round3(dbg.SpeedTarget));
            r.Raised = dbg.Raised ? 1 : 0;
            r.RaiseT = FiniteOrNull(Round2(dbg.RaiseTimerSec));
            r.Fps = FiniteOrNull(Round1(world.Fps));
            r.Score = world.Score;
            return r;
        }

        private void Add(PoseLogRecord rec)
        {
            if (_count == _records.Length)
            {
                int drop = TruncateBatch < _records.Length ? TruncateBatch : _records.Length;
                _head += drop;
                if (_head >= _records.Length) _head -= _records.Length;
                _count -= drop;
                _truncated = true;
            }

            int slot = _head + _count;
            if (slot >= _records.Length) slot -= _records.Length;
            _records[slot] = rec;
            _count++;
        }

        // ------------------------------------------------------------------
        // 导出内部
        // ------------------------------------------------------------------

        private PoseLogExport Export(string directory, string extension, string payload)
        {
            string dir = ResolveDirectory(directory);
            Directory.CreateDirectory(dir);

            string name = "pose-snake-log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "." + extension;
            string path = Path.Combine(dir, name);

            // CSV 的 BOM 已经在 ToCsv() 的字符串里；这里统一用不带 BOM 的编码，避免写两次 BOM。
            File.WriteAllText(path, payload, new UTF8Encoding(false));

            PoseLogExport result = new PoseLogExport();
            result.Name = name;
            result.Path = path;
            result.Records = _count;
            result.Bytes = new FileInfo(path).Length;
            return result;
        }

        private static string ResolveDirectory(string directory)
        {
            if (!string.IsNullOrEmpty(directory)) return directory;
            return DefaultDirectory();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string DefaultDirectory()
        {
            return Application.persistentDataPath;
        }

        private void AppendConfig(StringBuilder sb)
        {
            PoseSettings pose = PoseSettingsStore.Current;

            sb.Append("    \"pose\": {");
            AppendKeyFloat(sb, "centerT", pose.CenterT);
            AppendKeyFloat(sb, "centerTMin", GameConfig.Pose.CenterTMin);
            AppendKeyFloat(sb, "centerTMax", GameConfig.Pose.CenterTMax);
            sb.Append(",\n      \"centerX\": {");
            AppendKeyBool(sb, "auto", pose.CenterXAuto);
            AppendKeyFloat(sb, "maxShift", GameConfig.Pose.CenterX.MaxShift);
            AppendKeyFloat(sb, "learn", GameConfig.Pose.CenterX.Learn);
            AppendKeyFloat(sb, "decay", GameConfig.Pose.CenterX.Decay);
            AppendKeyInt(sb, "minSamples", GameConfig.Pose.CenterX.MinSamples);
            AppendKeyFloat(sb, "minSpan", GameConfig.Pose.CenterX.MinSpan);
            AppendKeyFloat(sb, "manual", pose.CenterXManual);
            AppendKeyFloat(sb, "manualMin", GameConfig.Pose.CenterX.ManualMin);
            AppendKeyFloat(sb, "manualMax", GameConfig.Pose.CenterX.ManualMax);
            sb.Append("},\n      \"speed\": {");
            AppendKeyFloat(sb, "min", pose.SpeedMin);
            AppendKeyFloat(sb, "max", pose.SpeedMax);
            AppendKeyFloat(sb, "near", pose.SpeedNear);
            AppendKeyFloat(sb, "far", pose.SpeedFar);
            AppendKeyFloat(sb, "smooth", pose.SpeedSmooth);
            AppendKeyFloat(sb, "slew", pose.SpeedSlew);
            AppendKeyFloat(sb, "minLimit", GameConfig.Pose.Speed.MinLimit);
            AppendKeyFloat(sb, "minCeil", GameConfig.Pose.Speed.MinCeil);
            AppendKeyFloat(sb, "maxFloor", GameConfig.Pose.Speed.MaxFloor);
            AppendKeyFloat(sb, "maxLimit", GameConfig.Pose.Speed.MaxLimit);
            AppendKeyFloat(sb, "nearMin", GameConfig.Pose.Speed.NearMin);
            AppendKeyFloat(sb, "nearMax", GameConfig.Pose.Speed.NearMax);
            AppendKeyFloat(sb, "farMin", GameConfig.Pose.Speed.FarMin);
            AppendKeyFloat(sb, "farMax", GameConfig.Pose.Speed.FarMax);
            AppendKeyFloat(sb, "smoothMax", GameConfig.Pose.Speed.SmoothMax);
            sb.Append("},\n      ");
            AppendKeyFloat(sb, "lostTimeoutMs", GameConfig.Pose.LostTimeoutMs);
            AppendKeyFloat(sb, "raiseToStart", GameConfig.Pose.RaiseToStart);
            AppendKeyFloat(sb, "raiseHoldSec", GameConfig.Pose.RaiseHoldSec);
            AppendKeyFloat(sb, "autoStartSec", GameConfig.Pose.AutoStartSec);
            AppendKeyFloat(sb, "raiseWaitMaxSec", GameConfig.Pose.RaiseWaitMaxSec);
            AppendKeyFloat(sb, "forceStartSec", GameConfig.Pose.ForceStartSec);
            AppendKeyInt(sb, "camWidth", GameConfig.Pose.CamWidth);
            AppendKeyInt(sb, "camHeight", GameConfig.Pose.CamHeight);
            AppendKeyFloat(sb, "minConfidence", GameConfig.Pose.MinConfidence);
            AppendKeyFloat(sb, "minVisibility", GameConfig.Pose.MinVisibility);
            AppendKeyFloat(sb, "hipVisibility", GameConfig.Pose.HipVisibility);
            AppendKeyString(sb, "hand", HandName(pose.Hand));
            AppendKeyFloat(sb, "inferStaleMs", GameConfig.Pose.InferStaleMs);
            AppendKeyFloat(sb, "deadzone", GameConfig.Pose.Deadzone);
            sb.Append("},\n");

            sb.Append("    \"turn\": {");
            AppendKeyFloat(sb, "rate", GameConfig.Turn.Rate);
            AppendKeyFloat(sb, "rateMin", GameConfig.Turn.RateMin);
            AppendKeyFloat(sb, "rateMax", GameConfig.Turn.RateMax);
            AppendKeyFloat(sb, "reverseBoost", GameConfig.Turn.ReverseBoost);
            sb.Append("},\n");

            sb.Append("    \"slowdown\": {");
            AppendKeyFloat(sb, "strength", GameConfig.Slowdown.Strength);
            AppendKeyFloat(sb, "strengthMin", GameConfig.Slowdown.StrengthMin);
            AppendKeyFloat(sb, "strengthMax", GameConfig.Slowdown.StrengthMax);
            AppendKeyFloat(sb, "scale", GameConfig.Slowdown.Scale);
            AppendKeyFloat(sb, "scaleMin", GameConfig.Slowdown.ScaleMin);
            AppendKeyFloat(sb, "scaleMax", GameConfig.Slowdown.ScaleMax);
            sb.Append("},\n");

            sb.Append("    \"poseLog\": {");
            AppendKeyBool(sb, "enabled", _enabled);
            AppendKeyFloat(sb, "sampleMs", _sampleMs);
            AppendKeyInt(sb, "maxRecords", _records.Length);
            sb.Append("}\n");
        }

        private static void AppendSummaryJson(StringBuilder sb, PoseLogSummary s)
        {
            sb.Append('{');
            AppendRawKeyInt(sb, "records", s.Records);
            AppendRawKeyDouble(sb, "durationSec", s.DurationSec);
            AppendRawKeyDouble(sb, "seenRatePct", s.SeenRatePct);
            AppendRawKeyDouble(sb, "holdRatePct", s.HoldRatePct);
            AppendRawKeyDouble(sb, "deadzonePassPct", s.DeadzonePassPct);
            AppendRawKeyDouble(sb, "upperBodyFallbackPct", s.UpperBodyFallbackPct);
            AppendSeparator(sb);
            sb.Append("\"centerTValues\":[");
            for (int i = 0; i < s.CenterTValues.Count; i++)
            {
                if (i > 0) sb.Append(',');
                AppendNumber(sb, s.CenterTValues[i]);
            }
            sb.Append(']');
            AppendRawKeyInt(sb, "lostEvents", s.LostEvents);
            AppendRawKeyInt(sb, "maxLostSamples", s.MaxLostSamples);
            sb.Append(",\"lostReasons\":{");
            bool firstReason = true;
            List<string> reasons = new List<string>(s.LostReasons.Keys);
            reasons.Sort(StringComparer.Ordinal);
            for (int i = 0; i < reasons.Count; i++)
            {
                if (!firstReason) sb.Append(',');
                firstReason = false;
                AppendJsonString(sb, reasons[i]);
                sb.Append(':').Append(s.LostReasons[reasons[i]]);
            }
            sb.Append('}');
            AppendRawKeyDouble(sb, "angleTravelDeg", s.AngleTravelDeg);
            AppendRawKeyDouble(sb, "angleTravelDegPerSec", s.AngleTravelDegPerSec);
            sb.Append(",\"truncated\":").Append(s.Truncated ? "true" : "false");
            AppendRawKeyString(sb, "sessionId", s.SessionId);
            sb.Append('}');
        }

        private void AppendRecordJson(StringBuilder sb, PoseLogRecord r)
        {
            _recordJson.Length = 0;
            StringBuilder o = _recordJson;
            o.Append('{');
            bool first = true;
            JsonField(o, ref first, "t", r.T);
            JsonField(o, ref first, "f", r.F);
            JsonField(o, ref first, "state", r.State);
            JsonField(o, ref first, "seen", r.Seen);
            JsonField(o, ref first, "hold", r.Hold);
            JsonField(o, ref first, "ctrl", r.Ctrl);
            JsonField(o, ref first, "kb", r.Kb);
            JsonField(o, ref first, "hand", r.Hand);
            JsonField(o, ref first, "reason", r.Reason);
            JsonField(o, ref first, "useHips", r.UseHips);
            JsonField(o, ref first, "ct", r.Ct);
            JsonField(o, ref first, "vLS", r.VLS);
            JsonField(o, ref first, "vRS", r.VRS);
            JsonField(o, ref first, "vLH", r.VLH);
            JsonField(o, ref first, "vRH", r.VRH);
            JsonField(o, ref first, "vElb", r.VElb);
            JsonField(o, ref first, "vWri", r.VWri);
            JsonField(o, ref first, "cx", r.Cx);
            JsonField(o, ref first, "cy", r.Cy);
            JsonField(o, ref first, "wx", r.Wx);
            JsonField(o, ref first, "wy", r.Wy);
            JsonField(o, ref first, "ex", r.Ex);
            JsonField(o, ref first, "ey", r.Ey);
            JsonField(o, ref first, "torso", r.Torso);
            JsonField(o, ref first, "distN", r.DistN);
            JsonField(o, ref first, "dead", r.Dead);
            JsonField(o, ref first, "angle", r.Angle);
            JsonField(o, ref first, "heading", r.Heading);
            JsonField(o, ref first, "diff", r.Diff);
            JsonField(o, ref first, "spd", r.Spd);
            JsonField(o, ref first, "spdRaw", r.SpdRaw);
            JsonField(o, ref first, "raised", r.Raised);
            JsonField(o, ref first, "raiseT", r.RaiseT);
            JsonField(o, ref first, "fps", r.Fps);
            JsonField(o, ref first, "score", r.Score);
            o.Append('}');
            sb.Append(o);
        }

        private void AppendRecordCsv(StringBuilder sb, PoseLogRecord r)
        {
            _recordCsv.Length = 0;
            StringBuilder o = _recordCsv;
            CsvDouble(o, r.T); o.Append(',');
            CsvInt(o, r.F); o.Append(',');
            CsvString(o, r.State); o.Append(',');
            CsvInt(o, r.Seen); o.Append(',');
            CsvInt(o, r.Hold); o.Append(',');
            CsvInt(o, r.Ctrl); o.Append(',');
            CsvInt(o, r.Kb); o.Append(',');
            CsvString(o, r.Hand); o.Append(',');
            CsvString(o, r.Reason); o.Append(',');
            CsvInt(o, r.UseHips); o.Append(',');
            CsvFloat(o, r.Ct); o.Append(',');
            CsvFloat(o, r.VLS); o.Append(',');
            CsvFloat(o, r.VRS); o.Append(',');
            CsvFloat(o, r.VLH); o.Append(',');
            CsvFloat(o, r.VRH); o.Append(',');
            CsvFloat(o, r.VElb); o.Append(',');
            CsvFloat(o, r.VWri); o.Append(',');
            CsvFloat(o, r.Cx); o.Append(',');
            CsvFloat(o, r.Cy); o.Append(',');
            CsvFloat(o, r.Wx); o.Append(',');
            CsvFloat(o, r.Wy); o.Append(',');
            CsvFloat(o, r.Ex); o.Append(',');
            CsvFloat(o, r.Ey); o.Append(',');
            CsvFloat(o, r.Torso); o.Append(',');
            CsvFloat(o, r.DistN); o.Append(',');
            CsvInt(o, r.Dead); o.Append(',');
            CsvFloat(o, r.Angle); o.Append(',');
            CsvFloat(o, r.Heading); o.Append(',');
            CsvFloat(o, r.Diff); o.Append(',');
            CsvFloat(o, r.Spd); o.Append(',');
            CsvFloat(o, r.SpdRaw); o.Append(',');
            CsvInt(o, r.Raised); o.Append(',');
            CsvFloat(o, r.RaiseT); o.Append(',');
            CsvFloat(o, r.Fps); o.Append(',');
            CsvInt(o, r.Score);
            sb.Append(o);
        }

        // ------------------------------------------------------------------
        // 格式化 / 序列化小工具
        // ------------------------------------------------------------------

        private static double NowMs()
        {
            // Stopwatch 是单调真实时间，与 Time.timeScale 无关；等价 performance.now()。
            return Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency);
        }

        private static string UtcNowIso()
        {
            return DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        }

        private static string HandName(PoseHandMode hand)
        {
            if (hand == PoseHandMode.Left) return "left";
            if (hand == PoseHandMode.Right) return "right";
            return "auto";
        }

        private static float? FiniteOrNull(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return null;
            return v;
        }

        private static float AngleGap(float a, float b)
        {
            float d = Math.Abs(a - b) % 360f;
            return d > 180f ? 360f - d : d;
        }

        private static float Round1(double v) { return (float)Math.Round(v, 1, MidpointRounding.AwayFromZero); }
        private static float Round1(float v) { return (float)Math.Round(v, 1, MidpointRounding.AwayFromZero); }
        private static float Round2(float v) { return (float)Math.Round(v, 2, MidpointRounding.AwayFromZero); }
        private static float Round3(float v) { return (float)Math.Round(v, 3, MidpointRounding.AwayFromZero); }

        // ---- JSON ----

        private static void JsonField(StringBuilder sb, ref bool first, string key, double value)
        {
            JsonKey(sb, ref first, key);
            AppendNumber(sb, value);
        }

        private static void JsonField(StringBuilder sb, ref bool first, string key, int value)
        {
            JsonKey(sb, ref first, key);
            sb.Append(value);
        }

        private static void JsonField(StringBuilder sb, ref bool first, string key, int? value)
        {
            JsonKey(sb, ref first, key);
            if (value.HasValue) sb.Append(value.Value); else sb.Append("null");
        }

        private static void JsonField(StringBuilder sb, ref bool first, string key, float? value)
        {
            JsonKey(sb, ref first, key);
            if (value.HasValue && !float.IsNaN(value.Value) && !float.IsInfinity(value.Value)) AppendNumber(sb, value.Value);
            else sb.Append("null");
        }

        private static void JsonField(StringBuilder sb, ref bool first, string key, string value)
        {
            JsonKey(sb, ref first, key);
            AppendJsonString(sb, value ?? "");
        }

        private static void JsonKey(StringBuilder sb, ref bool first, string key)
        {
            if (!first) sb.Append(',');
            first = false;
            AppendJsonString(sb, key);
            sb.Append(':');
        }

        private static void AppendJsonString(StringBuilder sb, string value)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(value))
            {
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }

        private static void AppendNumber(StringBuilder sb, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) { sb.Append("null"); return; }
            if (value == 0.0) value = 0.0;
            sb.Append(value.ToString("0.######", CultureInfo.InvariantCulture));
        }

        private static void AppendNumber(StringBuilder sb, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) { sb.Append("null"); return; }
            if (value == 0f) value = 0f;
            sb.Append(value.ToString("0.######", CultureInfo.InvariantCulture));
        }

        private static void AppendKeyFloat(StringBuilder sb, string key, float value)
        {
            AppendSeparator(sb);
            AppendJsonString(sb, key);
            sb.Append(':');
            AppendNumber(sb, value);
        }

        private static void AppendKeyInt(StringBuilder sb, string key, int value)
        {
            AppendSeparator(sb);
            AppendJsonString(sb, key);
            sb.Append(':').Append(value);
        }

        private static void AppendKeyBool(StringBuilder sb, string key, bool value)
        {
            AppendSeparator(sb);
            AppendJsonString(sb, key);
            sb.Append(':').Append(value ? "true" : "false");
        }

        private static void AppendKeyString(StringBuilder sb, string key, string value)
        {
            AppendSeparator(sb);
            AppendJsonString(sb, key);
            sb.Append(':');
            AppendJsonString(sb, value);
        }

        private static void AppendRawKeyInt(StringBuilder sb, string key, int value)
        {
            AppendSeparator(sb);
            AppendJsonString(sb, key);
            sb.Append(':').Append(value);
        }

        private static void AppendRawKeyDouble(StringBuilder sb, string key, double value)
        {
            AppendSeparator(sb);
            AppendJsonString(sb, key);
            sb.Append(':');
            AppendNumber(sb, value);
        }

        private static void AppendRawKeyString(StringBuilder sb, string key, string value)
        {
            AppendSeparator(sb);
            AppendJsonString(sb, key);
            sb.Append(':');
            AppendJsonString(sb, value);
        }

        private static void AppendSeparator(StringBuilder sb)
        {
            // 对象/数组刚开：最后一个有效字符是 '{' 或 '['，不加逗号；否则在最后一个有效字符后补逗号。
            // 逗号要插在缩进 / 换行之前，否则会写出 `},\n      ,"key"` 这种非法 JSON。
            int i = sb.Length - 1;
            while (i >= 0 && char.IsWhiteSpace(sb[i])) i--;
            if (i < 0) return;
            char last = sb[i];
            if (last == '{' || last == '[' || last == ',') return;
            sb.Insert(i + 1, ',');
        }

        // ---- CSV ----

        private static void CsvString(StringBuilder sb, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            bool quote = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == ',' || c == '"' || c == '\n' || c == '\r') { quote = true; break; }
            }
            if (!quote) { sb.Append(value); return; }

            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '"') sb.Append("\"\"");
                else sb.Append(c);
            }
            sb.Append('"');
        }

        private static void CsvInt(StringBuilder sb, int value) { sb.Append(value); }

        private static void CsvInt(StringBuilder sb, int? value)
        {
            if (value.HasValue) sb.Append(value.Value);
        }

        private static void CsvFloat(StringBuilder sb, float? value)
        {
            if (!value.HasValue) return;
            AppendNumber(sb, value.Value);
        }

        private static void CsvDouble(StringBuilder sb, double value)
        {
            AppendNumber(sb, value);
        }
    }
}
