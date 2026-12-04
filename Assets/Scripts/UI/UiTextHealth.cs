using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace PoseSnake.UI
{
    /// <summary>
    /// UGUI 文字健康看门狗（诊断 + 自愈）。
    /// 玩法职责：长会话（几十次进出 Play + 域重载）之后曾出现「所有 Text 都不渲染、Image / RawImage / 滑条 / Toggle 全正常」。
    /// 现场证据是 Text 组件、font / text / color 全都在，强制 SetAllDirty、换字体、换材质都无效 ——
    /// 说明坏掉的不是文本内容，而是**字形图集这条渲染链**：动态字体的图集贴图被重建 / 释放后，
    /// Text 要么拿不到字形（characterCountVisible &lt;= 0，画不出顶点），要么拿着过期 UV（顶点有、UV 全塌成一个点 → 采样到图集空白区）。
    /// 所以这里只做两件事：
    ///   1) <see cref="Scan"/>：定期抽查所有 Text，按「字形数 / UV 展开 / 字体图集纹理是否还在」三项判定是否整屏失效；
    ///   2) 三级递进自愈：重请求字形并重建 → 重挂字体（重建 FontUpdateTracker 订阅）→ 换一份新字体对象。
    /// 真机走**同一份**逻辑（不是 #if UNITY_EDITOR 绕过问题；只在编辑器里打日志，真机静默）。
    /// 判定要经得起「还没渲染过」这一关：Text 在第一次画布重建之前 characterCountVisible 是 -1，
    /// 所以见 <see cref="_everGood"/> / <see cref="_firstSeen"/> —— 只有「画得出来过、现在画不出来」或
    /// 「给了 GraceSec 秒还是画不出来」才算坏，避免把正常 UI 误判成故障（误判会触发无谓重绘）。
    /// </summary>
    public static class UiTextHealth
    {
        // ------------------------------------------------------------------
        // 策略常量
        // ------------------------------------------------------------------

        /// <summary>判「整屏失效」的最小条数：个别文本空串 / 故意透明 / 被裁掉不算故障。</summary>
        private const int BrokenMin = 3;

        /// <summary>两次自愈之间的最短间隔（秒）：避免反复重挂字体把画布重建打爆。</summary>
        private const float RepairCooldown = 1.2f;

        /// <summary>编辑器里的抽查间隔（秒）：要能在失效瞬间抓到证据，所以比真机密一点。</summary>
        public const float AuditIntervalEditor = 2f;

        /// <summary>真机的抽查间隔（秒）：只做自愈，不需要证据。</summary>
        public const float AuditIntervalDevice = 3f;

        /// <summary>健康心跳日志间隔（秒，仅编辑器）：长会话里约 30 秒一行，翻日志能看出是哪一次 Play 开始坏的。</summary>
        private const float HeartbeatInterval = 30f;

        /// <summary>新文本「等多久还没有字形」才判坏（秒）：跨过第一次画布重建与字号自适应。</summary>
        private const float GraceSec = 3f;

        // ------------------------------------------------------------------
        // 状态
        // ------------------------------------------------------------------

        private static readonly List<Text> _broken = new List<Text>(64);
        private static readonly HashSet<int> _everGood = new HashSet<int>();
        private static readonly Dictionary<int, float> _firstSeen = new Dictionary<int, float>(256);
        private static Font _standbyFont;
        private static UiTextWatch _watch;
        private static float _nextRepairTime;
        private static int _repairLevel;
        private static int _lastBrokenLogged = -1;
        private static int _fontRebuilds;
        private static bool _rebuildHooked;
        private static float _heartbeatIn = HeartbeatInterval;

        /// <summary>累计自愈次数。</summary>
        public static int Repairs { get; private set; }

        /// <summary>累计抽查次数。</summary>
        public static int Audits { get; private set; }

        /// <summary>上一次抽查里「有内容但画不出来」的条数（并集）。</summary>
        public static int LastBroken { get; private set; }

        /// <summary>上一次抽查里「可见、非空、已排版」的 Text 条数（分母）。</summary>
        public static int LastNonEmpty { get; private set; }

        /// <summary>上一次抽查里场景中的 Text 总数（含未激活 / 隐藏层）。</summary>
        public static int LastTotal { get; private set; }

        /// <summary>上一次抽查里 characterCountVisible == 0（生成过但一个字形都没有）的条数。</summary>
        public static int LastZeroGlyph { get; private set; }

        /// <summary>上一次抽查里 characterCountVisible &lt; 0（从未生成 / 生成失败）的条数。</summary>
        public static int LastNoGen { get; private set; }

        /// <summary>上一次抽查里顶点有了但 UV 塌成一个点的条数。</summary>
        public static int LastFlatUv { get; private set; }

        /// <summary>上一次抽查里字体 / 材质 / 图集贴图缺失的条数。</summary>
        public static int LastNoAtlas { get; private set; }

        /// <summary>当前是否挂了看门狗（诊断 / 断言用）。</summary>
        public static bool Attached
        {
            get { return _watch != null; }
        }

        /// <summary>字体图集重建次数（诊断：文字坏掉前是否刚好发生过 rebuild）。</summary>
        public static int FontRebuilds
        {
            get { return _fontRebuilds; }
        }

        // ------------------------------------------------------------------
        // 字体入口（UiKit.MainFont 走这里）
        // ------------------------------------------------------------------

        /// <summary>
        /// 给所有 Text 用的中文字体：优先 <see cref="UiFont.Main"/>；
        /// 万一那个 Font 对象被释放（fake null）就退到本类自建的一份，保证「永远拿得到字体」。
        /// 注意：这里**不**给自建字体加 <c>HideFlags.DontSave</c> —— DontSave 含 DontUnloadUnusedAsset，
        /// 会让它跨 Play 会话留活（每进一次 Play 多一份字体 + 图集），正是长会话里要避免的累积。
        /// </summary>
        public static Font CurrentFont
        {
            get
            {
                Font f = UiFont.Main;
                if (f != null) return f;
                if (_standbyFont == null) _standbyFont = CreateFontObject();
                if (_standbyFont != null) return _standbyFont;
                return f;
            }
        }

        // ------------------------------------------------------------------
        // 挂载 / 周期抽查
        // ------------------------------------------------------------------

        /// <summary>在 UI 根节点上挂看门狗（UiRoot.Build 末尾一行；重复调用幂等）。</summary>
        public static void Attach(RectTransform root)
        {
            HookFontEvents();
            MakeMainFontCollectable();
            int purged = PurgeStaleFonts();
            if (root == null) return;
            UiTextWatch watch = root.GetComponent<UiTextWatch>();
            if (watch == null) watch = root.gameObject.AddComponent<UiTextWatch>();
            _watch = watch;
            _lastBrokenLogged = -1;
            _heartbeatIn = 4f;      // 第一份心跳快照放到第一次画布重建之后（之前 characterCountVisible 还是 -1）
            Log("[UIText] 看门狗挂载 · 字体 " + FontBrief() + " · 内存里 Font 对象 "
                + (Resources.FindObjectsOfTypeAll<Font>() == null ? 0 : Resources.FindObjectsOfTypeAll<Font>().Length) + " 份"
                + " · 回收上一次 Play 的半死字体 " + purged + " 份");
        }

        /// <summary>
        /// 把 <see cref="UiFont.Main"/> 的 <c>DontUnloadUnusedAsset</c> 去掉。
        /// 为什么：UiFont 给字体设的是 <c>HideFlags.DontSave</c>，它含 <c>DontUnloadUnusedAsset</c> ——
        /// 退出 Play 时 Unity 的 UnloadUnusedAssets 会回收本场会话建的材质 / 图集贴图，却**跳过字体对象本身**，
        /// 于是每进一次 Play 就在编辑器里多留一份「字体还在、材质与图集已经没了」的半死字体（长会话实测 35 份），
        /// 这堆半死对象正是文字链路在长会话里唯一跨 Play 会话累积的东西。去掉这个标志后，字体随会话一起被回收。
        /// 内置字体（LegacyRuntime）是引擎资源，不动它。
        /// </summary>
        private static void MakeMainFontCollectable()
        {
            Font f = UiFont.Main;
            if (f == null) return;
            if (IsBuiltinFont(f)) return;
            HideFlags want = f.hideFlags & ~HideFlags.DontUnloadUnusedAsset;
            if (f.hideFlags != want) f.hideFlags = want;
        }

        /// <summary>
        /// 回收上一次 Play 留下的半死动态字体（编辑器里才有多份；真机正常只有 1 份，这里直接早退）。
        /// 判定「半死」= 动态字体，且字体材质或图集贴图已经没了 —— 这种字体已经画不出任何字，
        /// 留在内存里只会让动态字体对象越攒越多。**仍被任何 Text 引用的、内置的、材质图集都好的，一律不碰。**
        /// </summary>
        private static int PurgeStaleFonts()
        {
            Font cur = UiFont.Main;
            Font[] all = Resources.FindObjectsOfTypeAll<Font>();
            if (all == null || all.Length <= 2) return 0;

            HashSet<int> inUse = new HashSet<int>();
            Text[] texts = Resources.FindObjectsOfTypeAll<Text>();
            if (texts != null)
            {
                for (int i = 0; i < texts.Length; i++)
                {
                    Text t = texts[i];
                    if (t == null || t.font == null) continue;
                    inUse.Add(t.font.GetInstanceID());
                }
            }

            int purged = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Font f = all[i];
                if (f == null) continue;
                if (f == cur) continue;
                if (!f.dynamic) continue;
                if (IsBuiltinFont(f)) continue;
                if (inUse.Contains(f.GetInstanceID())) continue;
                Material m = f.material;
                if (m != null && m.mainTexture != null) continue;   // 还活着，别动
                UnityEngine.Object.Destroy(f);
                purged++;
            }
            return purged;
        }

        private static bool IsBuiltinFont(Font f)
        {
            if (f == null) return false;
            try
            {
                Font builtin = Resources.GetBuiltinResource<Font>(UiFontPolicy.BuiltinFallbackName);
                if (builtin != null && builtin == f) return true;
            }
            catch (Exception)
            {
            }
            return false;
        }

        /// <summary>
        /// 订阅字体图集重建事件（只做计数 + 一行日志，异常一律吞掉：这个回调是 UGUI 的公共路径，
        /// 在这里抛一次就会让「重建后重画」整条链断掉，得不偿失）。
        /// </summary>
        private static void HookFontEvents()
        {
            if (_rebuildHooked) return;
            _rebuildHooked = true;
            Font.textureRebuilt += OnFontRebuilt;
        }

        private static void OnFontRebuilt(Font f)
        {
            _fontRebuilds++;
            if (!Application.isEditor) return;
            try
            {
                string id = f == null ? "null" : ("#" + f.GetInstanceID());
                Material m = f != null ? f.material : null;
                Log("[UIText] font.textureRebuilt 第 " + _fontRebuilds + " 次 · font=" + id + " · "
                    + TextureBrief(m != null ? m.mainTexture : null));
            }
            catch (Exception)
            {
            }
        }

        /// <summary>看门狗每拍调一次。repair = false 时只诊断不回填（定位阶段用）。</summary>
        public static void Tick(float seconds, bool repair)
        {
            Audit(repair);
            if (!Application.isEditor) return;
            _heartbeatIn -= seconds;
            if (_heartbeatIn <= 0f)
            {
                _heartbeatIn = HeartbeatInterval;
                Log(Dump("beat"));
            }
        }

        // ------------------------------------------------------------------
        // 抽查
        // ------------------------------------------------------------------

        /// <summary>抽查一次并返回坏掉的条数；repair = true 时顺带按三级递进自愈。</summary>
        public static int Audit(bool repair)
        {
            Audits++;
            Scan();
            if (repair) TryRepair();
            else if (_broken.Count == 0) _repairLevel = 0;
            ReportChange();
            return LastBroken;
        }

        /// <summary>立刻自愈一次（不看冷却，诊断 / 断言用）。</summary>
        public static void RepairNow()
        {
            Scan();
            if (_broken.Count <= 0)
            {
                Log("[UIText] repair: 没有失效文本，不用修（" + LastNonEmpty + " 条已排版非空）");
                return;
            }
            _nextRepairTime = 0f;
            DoRepair();
            Log(Dump("after-repair-L" + _repairLevel));
        }

        /// <summary>
        /// 扫一遍所有 Text 填 <see cref="_broken"/> 与各项计数（Audit / Dump 共用，避免两套判定走偏）。
        /// 判定顺序：字体图集缺失 → 字形数（含「从没生成过」的宽限）→ UV 展幅。
        /// </summary>
        private static void Scan()
        {
            Text[] all = Resources.FindObjectsOfTypeAll<Text>();
            _broken.Clear();

            int total = 0, nonEmpty = 0, zero = 0, noGen = 0, flat = 0, noAtlas = 0;
            float now = Time.realtimeSinceStartup;

            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    Text t = all[i];
                    if (t == null) continue;
                    total++;
                    if (!t.enabled || !t.gameObject.activeInHierarchy) continue;
                    if (IsBlank(t.text)) continue;

                    // 还没排版（宽/高为 0）的文本不该要求有字形：布局是第一帧才跑的
                    Rect r = t.rectTransform.rect;
                    if (r.width < 1f || r.height < 1f) continue;
                    nonEmpty++;

                    bool bad = false;
                    Font f = t.font;
                    Material fm = f != null ? f.material : null;
                    Texture ft = fm != null ? fm.mainTexture : null;
                    if (f == null || fm == null || ft == null)
                    {
                        noAtlas++;
                        bad = true;
                    }

                    TextGenerator g = t.cachedTextGenerator;
                    int vis = g != null ? g.characterCountVisible : -1;
                    int id = t.GetInstanceID();
                    if (vis > 0)
                    {
                        _everGood.Add(id);
                        _firstSeen.Remove(id);
                        if (g != null && IsUvFlat(g))
                        {
                            flat++;
                            bad = true;
                        }
                    }
                    else
                    {
                        if (vis == 0) zero++;
                        else noGen++;

                        if (_everGood.Contains(id))
                        {
                            bad = true;                          // 画得出来过、现在画不出来
                        }
                        else
                        {
                            float seenAt;
                            if (!_firstSeen.TryGetValue(id, out seenAt)) _firstSeen[id] = now;
                            else if (now - seenAt >= GraceSec) bad = true;   // 宽限用完还是没有字形
                        }
                    }

                    if (bad) _broken.Add(t);
                }
            }

            LastTotal = total;
            LastNonEmpty = nonEmpty;
            LastBroken = _broken.Count;
            LastZeroGlyph = zero;
            LastNoGen = noGen;
            LastFlatUv = flat;
            LastNoAtlas = noAtlas;
        }

        private static void ReportChange()
        {
            if (!Application.isEditor) return;
            if (_broken.Count == _lastBrokenLogged) return;
            _lastBrokenLogged = _broken.Count;
            if (_broken.Count == 0)
            {
                if (Repairs > 0) Log("[UIText] 抽查恢复：已排版非空 " + LastNonEmpty + " 条全部有字形（累计自愈 " + Repairs + " 次）");
                return;
            }
            LogWarn("[UIText] 抽查异常：坏 " + _broken.Count + "/" + LastNonEmpty
                + "（零字形 " + LastZeroGlyph + " · 未生成 " + LastNoGen + " · UV 零展 " + LastFlatUv
                + " · 无图集 " + LastNoAtlas + "）");
        }

        // ------------------------------------------------------------------
        // 自愈（三级递进）
        // ------------------------------------------------------------------

        private static void TryRepair()
        {
            if (_broken.Count < BrokenMin)
            {
                if (_broken.Count == 0) _repairLevel = 0;
                return;
            }
            if (Time.realtimeSinceStartup < _nextRepairTime) return;
            DoRepair();
        }

        /// <summary>
        /// 三级递进自愈：每升一级立刻重算并复查，救回来就停（一次调用内跑完，不让玩家盯着三秒空屏）。
        /// 顺序是按「代价从小到大」排的：重请求字形 → 重挂字体 → 换新字体对象。
        /// </summary>
        private static void DoRepair()
        {
            _nextRepairTime = Time.realtimeSinceStartup + RepairCooldown;
            Repairs++;
            int before = _broken.Count;
            string probe = CharProbe();

            for (int level = 1; level <= 3; level++)
            {
                _repairLevel = level;
                if (level == 1) RepairRequestGlyphs();
                else if (level == 2) RepairRebindFont();
                else RepairSwapFont();

                Canvas.ForceUpdateCanvases();
                Scan();

                if (_broken.Count == 0)
                {
                    LogWarn("[UIText] 文字自愈 L" + level + " 生效：坏 " + before + "/" + LastNonEmpty
                        + "（零字形 " + LastZeroGlyph + " · 未生成 " + LastNoGen + " · UV 零展 " + LastFlatUv
                        + " · 无图集 " + LastNoAtlas + "）→ 0 · 第 " + Repairs + " 次 · 字体 " + FontBrief()
                        + " · " + probe);
                    return;
                }
            }

            LogWarn("[UIText] 文字自愈三级都没救回来：仍坏 " + _broken.Count + "/" + LastNonEmpty
                + "（零字形 " + LastZeroGlyph + " · 未生成 " + LastNoGen + " · UV 零展 " + LastFlatUv
                + " · 无图集 " + LastNoAtlas + "）· 第 " + Repairs + " 次 · 字体 " + FontBrief() + " · " + probe);
        }

        /// <summary>L1：把每个失效 Text 的整串字符重新烘进图集，再重算网格（最轻的一档，正常情况到这里就好了）。</summary>
        private static void RepairRequestGlyphs()
        {
            for (int i = 0; i < _broken.Count; i++)
            {
                Text t = _broken[i];
                if (t == null) continue;
                RequestGlyphs(t);
                TextGenerator g = t.cachedTextGenerator;
                if (g != null) g.Invalidate();
                t.SetAllDirty();
            }
        }

        /// <summary>L2：把 font 摘下来再挂回去 —— 顺带重建 FontUpdateTracker 的订阅（图集重建事件丢失时靠这档）。</summary>
        private static void RepairRebindFont()
        {
            for (int i = 0; i < _broken.Count; i++)
            {
                Text t = _broken[i];
                if (t == null) continue;
                Font f = t.font;
                t.font = null;
                t.font = f;
                RequestGlyphs(t);
                t.SetAllDirty();
            }
        }

        /// <summary>L3：前两档都没救回来 → 换一份**新的** Font 对象（旧对象 / 旧图集彻底不用了）。</summary>
        private static void RepairSwapFont()
        {
            Font fresh = CreateFontObject();
            if (fresh != null) _standbyFont = fresh;
            if (_standbyFont == null) return;
            for (int i = 0; i < _broken.Count; i++)
            {
                Text t = _broken[i];
                if (t == null) continue;
                t.font = _standbyFont;
                RequestGlyphs(t);
                t.SetAllDirty();
            }
        }

        /// <summary>把整串字符请求进字体图集（静态字体没有这张可写图集，跳过；失败不抛）。</summary>
        private static void RequestGlyphs(Text t)
        {
            Font f = t.font;
            if (f == null || !f.dynamic) return;
            string s = t.text;
            if (IsBlank(s)) return;
            try
            {
                f.RequestCharactersInTexture(s, t.fontSize, t.fontStyle);
            }
            catch (Exception)
            {
                // 字体对象半死（native 侧已释放）时这里会抛，按「救不了」处理，交给下一级
            }
        }

        /// <summary>
        /// 探一下「字体本身还有没有这个字形」：Face 有字形但图集里没有 → 问题在图集 / 光栅化（改 Text 没用）；
        /// Face 都没有 → 字体对象本身就是坏的（换字体才有用）。这是区分两类根因的关键一行。
        /// </summary>
        private static string CharProbe()
        {
            for (int i = 0; i < _broken.Count; i++)
            {
                Text t = _broken[i];
                if (t == null || t.font == null || string.IsNullOrEmpty(t.text)) continue;
                char ch = ' ';
                for (int c = 0; c < t.text.Length; c++)
                {
                    char cc = t.text[c];
                    if (cc != ' ' && cc != '\t' && cc != '\r' && cc != '\n') { ch = cc; break; }
                }
                if (ch == ' ') continue;
                bool has = false;
                try
                {
                    has = t.font.HasCharacter(ch);
                }
                catch (Exception)
                {
                }
                TextGenerator g = t.cachedTextGenerator;
                int vis = g != null ? g.characterCountVisible : -1;
                return "探针='" + ch + "' HasCharacter=" + (has ? 1 : 0) + " 该Text字形=" + vis;
            }
            return "探针=n/a";
        }

        // ------------------------------------------------------------------
        // 诊断 dump
        // ------------------------------------------------------------------

        /// <summary>打一份当前文字链路快照（编辑器里写日志，真机只返回字符串）。</summary>
        public static string Dump(string tag)
        {
            Scan();

            HashSet<int> matIds = new HashSet<int>();
            HashSet<int> texIds = new HashSet<int>();
            List<Text> bad = new List<Text>(4);
            Text okSample = null;

            Text[] all = Resources.FindObjectsOfTypeAll<Text>();
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    Text t = all[i];
                    if (t == null) continue;
                    if (!t.enabled || !t.gameObject.activeInHierarchy) continue;
                    if (IsBlank(t.text)) continue;
                    Font f = t.font;
                    Material fm = f != null ? f.material : null;
                    Texture ft = fm != null ? fm.mainTexture : null;
                    if (fm != null) matIds.Add(fm.GetInstanceID());
                    if (ft != null) texIds.Add(ft.GetInstanceID());

                    bool isBad = _broken.Contains(t);
                    if (isBad) { if (bad.Count < 4) bad.Add(t); }
                    else if (okSample == null) okSample = t;
                }
            }

            Font[] fonts = Resources.FindObjectsOfTypeAll<Font>();
            int fontCount = fonts == null ? 0 : fonts.Length;

            StringBuilder sb = new StringBuilder(256);
            sb.Append("[UIText] dump ").Append(tag)
              .Append(" | play=").Append(Application.isPlaying ? 1 : 0)
              .Append(" total=").Append(LastTotal)
              .Append(" nonEmpty=").Append(LastNonEmpty)
              .Append(" broken=").Append(LastBroken)
              .Append(" zeroGlyph=").Append(LastZeroGlyph)
              .Append(" noGen=").Append(LastNoGen)
              .Append(" flatUv=").Append(LastFlatUv)
              .Append(" noAtlas=").Append(LastNoAtlas)
              .Append(" mats=").Append(matIds.Count)
              .Append(" texs=").Append(texIds.Count)
              .Append(" fonts=").Append(fontCount)
              .Append(" rebuilds=").Append(_fontRebuilds)
              .Append(" repair=").Append(Repairs)
              .Append(" gate=").Append(_watch != null && _watch.repairEnabled ? 1 : 0)
              .Append(" L=").Append(_repairLevel);
            Log(sb.ToString());

            // 字体清单：只打前 6 份（长会话里 fonts= 会随进出 Play 增长，是「每会话新建一份动态字体」的直接证据）
            if (fontCount > 0)
            {
                StringBuilder fs = new StringBuilder(256);
                fs.Append("[UIText] fonts ").Append(fontCount).Append(" =");
                int shown = 0;
                for (int i = 0; i < fonts.Length && shown < 6; i++)
                {
                    Font f = fonts[i];
                    if (f == null) continue;
                    fs.Append(" #").Append(f.GetInstanceID()).Append(':').Append(SafeName(f.name));
                    fs.Append(f.dynamic ? "(动态" : "(静态");
                    Material m = f.material;
                    Texture tx = m != null ? m.mainTexture : null;
                    fs.Append(' ').Append(m == null ? "mat=null" : "mat=ok");
                    fs.Append(' ').Append(TextureBrief(tx));
                    fs.Append(')');
                    shown++;
                }
                if (fontCount > shown) fs.Append(" …");
                Log(fs.ToString());
            }

            if (okSample != null) Log("[UIText] sample ok: " + TextBrief(okSample));
            for (int i = 0; i < bad.Count; i++) Log("[UIText] sample BAD: " + TextBrief(bad[i]));
            return sb.ToString();
        }

        /// <summary>一条 Text 的关键链路：字数 / 字形 / 顶点 / UV 展幅 / 材质 / 图集贴图。</summary>
        private static string TextBrief(Text t)
        {
            StringBuilder sb = new StringBuilder(160);
            sb.Append(SafeName(t.name));
            string s = t.text == null ? "(null)" : t.text;
            if (s.Length > 12) s = s.Substring(0, 12) + "…";
            sb.Append(" text=\"").Append(s).Append('"');
            sb.Append(" size=").Append(t.fontSize);
            sb.Append(" a=").Append(t.color.a.ToString("0.00"));
            sb.Append(" on=").Append(t.enabled && t.gameObject.activeInHierarchy ? 1 : 0);
            Rect r = t.rectTransform.rect;
            sb.Append(" rect=").Append(r.width.ToString("0")).Append('x').Append(r.height.ToString("0"));
            TextGenerator g = t.cachedTextGenerator;
            if (g == null)
            {
                sb.Append(" gen=null");
            }
            else
            {
                sb.Append(" len=").Append(t.text == null ? 0 : t.text.Length);
                sb.Append(" vis=").Append(g.characterCountVisible);
                sb.Append(" verts=").Append(g.vertexCount);
                sb.Append(" uv=").Append(UvSpan(g).ToString("0.###"));
            }
            Font f = t.font;
            sb.Append(" font=").Append(f == null ? "null" : ("#" + f.GetInstanceID()));
            Material fm = f != null ? f.material : null;
            sb.Append(" fontMat=").Append(fm == null ? "null" : ("#" + fm.GetInstanceID()));
            sb.Append(" atlas=").Append(TextureBrief(fm != null ? fm.mainTexture : null));
            Material own = t.material;
            sb.Append(" textMat=").Append(own == null ? "null" : ("#" + own.GetInstanceID()));
            Material used = t.canvasRenderer != null ? t.canvasRenderer.GetMaterial() : null;
            sb.Append(" crMat=").Append(used == null ? "null" : ("#" + used.GetInstanceID()));
            return sb.ToString();
        }

        private static string TextureBrief(Texture tx)
        {
            if (tx == null) return "tex=null";
            return "tex=" + tx.width + "x" + tx.height + "#" + tx.GetInstanceID();
        }

        private static string FontBrief()
        {
            Font f = UiFont.Main;
            if (f == null) return "Main=null";
            Material m = f.material;
            Texture t = m != null ? m.mainTexture : null;
            return "#" + f.GetInstanceID() + " " + TextureBrief(t);
        }

        private static string SafeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "(无名)";
            return s.Length <= 20 ? s : s.Substring(0, 20);
        }

        // ------------------------------------------------------------------
        // 判定 helpers
        // ------------------------------------------------------------------

        /// <summary>空串或全空白（这种 Text 本来就不该有字形，不算失效）。</summary>
        private static bool IsBlank(string s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != ' ' && c != '\t' && c != '\r' && c != '\n') return false;
            }
            return true;
        }

        /// <summary>UV 展开幅度（0 = 所有顶点采同一个图集像素 → 画出来是空的）。</summary>
        private static float UvSpan(TextGenerator g)
        {
            IList<UIVertex> v = g.verts;
            if (v == null) return 0f;
            int n = v.Count;
            if (n < 4) return 0f;
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                Vector4 uv = v[i].uv0;
                if (uv.x < minU) minU = uv.x;
                if (uv.x > maxU) maxU = uv.x;
                if (uv.y < minV) minV = uv.y;
                if (uv.y > maxV) maxV = uv.y;
            }
            float du = maxU - minU;
            float dv = maxV - minV;
            return du > dv ? du : dv;
        }

        private static bool IsUvFlat(TextGenerator g)
        {
            return UvSpan(g) < 0.00001f;
        }

        // ------------------------------------------------------------------
        // 字体创建（只在 UiFont 那份失效 / 自愈 L3 时用）
        // ------------------------------------------------------------------

        private static Font CreateFontObject()
        {
            Font f = TryCreateOsFont(UiFont.ChosenName);
            if (f != null) return f;

            string[] names = UiFontPolicy.Candidates;
            for (int i = 0; i < names.Length; i++)
            {
                f = TryCreateOsFont(names[i]);
                if (f != null) return f;
            }
            try
            {
                return Resources.GetBuiltinResource<Font>(UiFontPolicy.BuiltinFallbackName);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Font TryCreateOsFont(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try
            {
                return Font.CreateDynamicFontFromOSFont(name, 32);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ------------------------------------------------------------------
        // 日志（真机静默：真机上这条链路只做自愈，不写日志）
        // ------------------------------------------------------------------

        private static void Log(string msg)
        {
            if (!Application.isEditor) return;
            Debug.Log(msg);
        }

        private static void LogWarn(string msg)
        {
            if (!Application.isEditor) return;
            Debug.LogWarning(msg);
        }
    }
}
