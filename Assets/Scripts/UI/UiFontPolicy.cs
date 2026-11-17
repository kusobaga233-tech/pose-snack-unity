using System;

namespace PoseSnake.UI
{
    /// <summary>
    /// 中文字体的候选链与挑选规则（纯 C#，不依赖 UnityEngine，方便离线断言「拿不到雅黑时退到黑体」）。
    /// 玩法职责：Unity 内置的 LegacyRuntime.ttf 不含 CJK，直接写中文会显示方块；
    /// 这里定义「优先哪几款、装没装怎么判断、一个都没有时退到哪里」的规则，
    /// 真正的 Font 对象由 <see cref="UiFont"/> 用系统字体 API 创建。
    /// 目标平台是 Android 电视：系统字体名单可能很窄（常见只有 Noto Sans CJK / Droid Sans Fallback /
    /// sans-serif 这类通用族名），所以列表同时包含 Windows / macOS / Android 的常见名字与通用族名。
    /// </summary>
    public static class UiFontPolicy
    {
        /// <summary>候选字体名（按优先级）。同一款字体在不同语言系统里的别名也列出来。</summary>
        public static readonly string[] Candidates =
        {
            "Microsoft YaHei",
            "微软雅黑",
            "Microsoft YaHei UI",
            "Noto Sans CJK SC",
            "Noto Sans SC",
            "Source Han Sans SC",
            "思源黑体",
            "PingFang SC",
            "Hiragino Sans GB",
            "SimHei",
            "黑体",
            "DengXian",
            "Droid Sans Fallback",
            "Noto Sans CJK TC",
            "sans-serif",
            "Arial Unicode MS"
        };

        /// <summary>拿不到任何中文系统字体时的兜底说明（Unity 内置字体只保证拉丁字母与数字）。</summary>
        public const string BuiltinFallbackName = "LegacyRuntime.ttf";

        /// <summary>
        /// 在候选链里挑第一个「系统里有」的字体，返回下标；一个都没有返回 -1。
        /// isInstalled 由调用方注入（真实环境用 Font.GetOSInstalledFontNames() 建索引，测试里可以随便造假）。
        /// </summary>
        public static int Pick(Func<string, bool> isInstalled)
        {
            if (isInstalled == null) return -1;
            for (int i = 0; i < Candidates.Length; i++)
            {
                if (isInstalled(Candidates[i])) return i;
            }
            return -1;
        }

        /// <summary>候选链的挑选轨迹，例如「Microsoft YaHei(缺) → SimHei(用)」，写进诊断与 UI_NOTES。</summary>
        public static string Trace(Func<string, bool> isInstalled)
        {
            if (isInstalled == null) return "（没有字体探测入口）→ " + BuiltinFallbackName;

            int picked = Pick(isInstalled);
            System.Text.StringBuilder sb = new System.Text.StringBuilder(96);
            int last = picked >= 0 ? picked : Candidates.Length - 1;
            for (int i = 0; i <= last; i++)
            {
                if (i > 0) sb.Append(" → ");
                sb.Append(Candidates[i]);
                if (i == picked) sb.Append("(用)");
                else sb.Append("(缺)");
            }
            if (picked < 0)
            {
                sb.Append(" → 全部缺失 → ");
                sb.Append(BuiltinFallbackName);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 字体名匹配：忽略大小写与首尾空格，并允许「系统名包含候选名」
        /// （如 Microsoft YaHei UI 命中 Microsoft YaHei、黑体-简 命中 黑体 —— 系统里常带 Bold / UI / -简 之类的后缀）。
        /// 只要求 installName 比候选名长，不做模糊缩写匹配：避免 "Sans" 这种短词误吃一长串无关字体。
        /// </summary>
        public static bool Matches(string candidate, string installedName)
        {
            if (string.IsNullOrEmpty(candidate) || string.IsNullOrEmpty(installedName)) return false;
            candidate = candidate.Trim();
            installedName = installedName.Trim();
            if (installedName.Length < candidate.Length) return false;
            return installedName.IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>在系统字体名单里找候选名，返回命中的那个系统名；没命中返回 null。</summary>
        public static string FindInstalled(string candidate, string[] installedNames)
        {
            if (installedNames == null || installedNames.Length == 0) return null;
            for (int i = 0; i < installedNames.Length; i++)
            {
                if (Matches(candidate, installedNames[i])) return installedNames[i];
            }
            return null;
        }
    }
}
