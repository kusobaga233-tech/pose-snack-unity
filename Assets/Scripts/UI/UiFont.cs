using System;
using UnityEngine;

namespace PoseSnake.UI
{
    /// <summary>
    /// 中文动态字体解析（Unity 侧）：从系统字体创建 Font，失败逐级回退，最后退到引擎内置字体。
    /// 玩法职责：Unity 内置的 LegacyRuntime.ttf 不含 CJK，直接写中文就是方块；
    /// 这里先用 Font.GetOSInstalledFontNames() 探明系统里有哪几款字体，再按 <see cref="UiFontPolicy"/> 的
    /// 候选链挑一款创建动态字体（Microsoft YaHei → Noto Sans CJK → 思源 → PingFang → SimHei → …），
    /// 一个都创建失败才退回内置字体（拉丁字母仍可读，中文会缺字）。
    /// 不引入任何字体资源文件：真实设备上用的是系统自带字体。
    /// 平台风险（Android 电视）：部分电视的系统字体名单为空或只有通用族名，
    /// CreateDynamicFontFromOSFont 在找不到指定名字时可能**静默替换**成别的字体（不返回 null、也不保证有中文字形），
    /// 所以先查名单再创建；名单为空时才退化为「按候选链逐个试创建」。
    /// </summary>
    public static class UiFont
    {
        private static Font _main;
        private static bool _tried;
        private static string _chosenName = string.Empty;
        private static string _trace = string.Empty;
        private static int _chosenIndex = -1;

        /// <summary>标题 / HUD / 结算共用的中文字体（首次访问时解析并缓存）。</summary>
        public static Font Main
        {
            get
            {
                if (!_tried) ResolveMain();
                return _main;
            }
        }

        /// <summary>实际采用的字名；退回内置字体时为空串。</summary>
        public static string ChosenName
        {
            get
            {
                if (!_tried) ResolveMain();
                return _chosenName;
            }
        }

        /// <summary>候选链的挑选轨迹（诊断用；例如「Microsoft YaHei(缺) → SimHei(用)」）。</summary>
        public static string Trace
        {
            get
            {
                if (!_tried) ResolveMain();
                return _trace;
            }
        }

        /// <summary>采用的字在候选链里的下标；-1 = 用了内置字体。</summary>
        public static int ChosenIndex
        {
            get
            {
                if (!_tried) ResolveMain();
                return _chosenIndex;
            }
        }

        /// <summary>
        /// 可注入的解析入口（离线断言 / 换字体时用）：create 负责真正创建 Font，installed 负责回答「系统里有没有这款」，
        /// builtin 负责最后兜底。永远返回非 null（builtin 也失败时返回 null，调用方需容错）。
        /// </summary>
        public static Font Resolve(Func<string, Font> create, Func<string, bool> installed, Func<Font> builtin,
            out string chosenName, out string trace, out int chosenIndex)
        {
            chosenName = string.Empty;
            chosenIndex = -1;
            trace = UiFontPolicy.Trace(installed);

            int start = UiFontPolicy.Pick(installed);
            if (start >= 0 && create != null)
            {
                Font first = TryCreate(create, UiFontPolicy.Candidates[start]);
                if (first != null)
                {
                    chosenIndex = start;
                    chosenName = UiFontPolicy.Candidates[start];
                    return first;
                }
            }

            // 名单里一款都没命中（或命中的创建失败）：按候选链逐个试。
            // 有些平台（Android）的通用族名 sans-serif 能拿到系统兜底字形，这是电视机型最可能成功的一档。
            if (create != null)
            {
                for (int i = 0; i < UiFontPolicy.Candidates.Length; i++)
                {
                    if (i == start) continue;
                    Font f = TryCreate(create, UiFontPolicy.Candidates[i]);
                    if (f != null)
                    {
                        chosenIndex = i;
                        chosenName = UiFontPolicy.Candidates[i];
                        trace = trace + " → 逐个试创建命中：" + chosenName;
                        return f;
                    }
                }
            }

            Font fallback = builtin != null ? builtin() : null;
            trace = trace + " → 内置兜底：" + UiFontPolicy.BuiltinFallbackName;
            return fallback;
        }

        private static Font TryCreate(Func<string, Font> create, string name)
        {
            try
            {
                return create(name);
            }
            catch (Exception)
            {
                // 某些平台在字体名非法时会抛异常；按缺失处理，继续下一档。
                return null;
            }
        }

        private static void ResolveMain()
        {
            _tried = true;
            string[] installed = null;
            try
            {
                installed = Font.GetOSInstalledFontNames();
            }
            catch (Exception)
            {
                installed = null;
            }

            Func<string, bool> probe = delegate(string candidate)
            {
                return UiFontPolicy.FindInstalled(candidate, installed) != null;
            };

            _main = Resolve(
                delegate(string name) { return Font.CreateDynamicFontFromOSFont(name, 32); },
                probe,
                delegate { return Resources.GetBuiltinResource<Font>(UiFontPolicy.BuiltinFallbackName); },
                out _chosenName,
                out _trace,
                out _chosenIndex);

            if (_main == null)
            {
                // 极端兜底：连内置字体都拿不到时也要让 UI 有东西可用（Unity 内置字体通常一定存在）。
                _main = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            if (_main != null)
            {
                _main.hideFlags = HideFlags.DontSave;
            }
            else
            {
                Debug.LogError("[UI] 拿不到任何字体（系统字体与内置字体都失败），中文会显示为空白。");
            }
        }

        /// <summary>把系统字体名列表做成一句诊断（供 Boot 打印；不影响解析结果）。</summary>
        public static string DescribeInstalled()
        {
            string[] names = null;
            try
            {
                names = Font.GetOSInstalledFontNames();
            }
            catch (Exception)
            {
                names = null;
            }
            if (names == null || names.Length == 0) return "（系统字体名单为空）";
            int cjk = 0;
            for (int i = 0; i < names.Length; i++)
            {
                string n = names[i];
                if (string.IsNullOrEmpty(n)) continue;
                for (int c = 0; c < UiFontPolicy.Candidates.Length; c++)
                {
                    if (UiFontPolicy.Matches(UiFontPolicy.Candidates[c], n)) { cjk++; break; }
                }
            }
            return "系统字体 " + names.Length + " 款（命中候选 " + cjk + " 款）";
        }
    }
}

