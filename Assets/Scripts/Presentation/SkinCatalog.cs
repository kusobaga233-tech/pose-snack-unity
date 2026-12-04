using System.Collections.Generic;
using UnityEngine;

namespace PoseSnake.Presentation
{
    /// <summary>六款图鉴角色及第七款经典蛇。经典作为显式选择，与 2P 未选（跟随）分别保存。</summary>
    public static class SkinCatalog
    {
        public const string ResourcePath = "Baked/skins";
        public const string DefaultId = "default";
        private static string[] _ids = new string[0], _names = new string[0], _avatars = new string[0];
        private static Color[] _colors = new Color[0];
        private static Dictionary<string, string> _legacy = new Dictionary<string, string>();
        private static bool _loaded;

        public static int Count { get { EnsureLoaded(); return _ids.Length; } }
        public static int TotalCount { get { return Count; } }
        public static string DefaultName { get { return NameOf(DefaultId); } }
        public static string DefaultAvatarPath { get { return AvatarPathAt(IndexOf(DefaultId)); } }
        public static string IdAt(int i) { return i >= 0 && i < Count ? _ids[i] : null; }
        public static string NameAt(int i) { return i >= 0 && i < Count ? _names[i] : string.Empty; }
        public static Color BodyColorAt(int i) { return i >= 0 && i < Count ? _colors[i] : Color.white; }
        public static string AvatarPathAt(int i) { return i >= 0 && i < Count ? _avatars[i] : null; }
        public static int IndexOf(string id) { EnsureLoaded(); return System.Array.IndexOf(_ids, id); }
        public static bool Contains(string id) { return IndexOf(id) >= 0; }
        public static string NameOf(string id) { return NameAt(IndexOf(id)); }
        public static Color BodyColorOf(string id) { return BodyColorAt(IndexOf(id)); }

        // 两个座位、所有步进入口都只在真实目录上循环。
        public static int StepIndex(string id, int delta)
        {
            int count = Count;
            if (count == 0) return -1;
            int index = (IndexOf(id) + delta) % count;
            return index < 0 ? index + count : index;
        }

        /// <summary>保留现有角色（含经典），映射以前的皮肤 ID，未知项回退经典。</summary>
        public static string ResolveId(string savedId, string fallback = DefaultId)
        {
            if (Contains(savedId)) return savedId;
            string replacement;
            return savedId != null && _legacy.TryGetValue(savedId, out replacement) ? replacement : fallback;
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;   // 先置位：加载过程本身失败也不再重试（每帧查 Count 不会反复 I/O）

            TextAsset asset = null;
            try
            {
                asset = Resources.Load<TextAsset>(ResourcePath);
            }
            catch (System.Exception e)
            {
                Warn("Resources.Load 抛异常 · " + e.GetType().Name + ": " + e.Message);
                return;
            }
            if (asset == null)
            {
                Warn("找不到 Resources/" + ResourcePath + ".json");
                return;
            }

            LoadText(asset.text);
        }

        private static void LoadText(string text)
        {
            List<string> ids = new List<string>(7);
            List<string> names = new List<string>(16);
            List<Color> colors = new List<Color>(16);
            List<string> avatars = new List<string>(16);
            Dictionary<string, string> legacy = new Dictionary<string, string>();
            if (!TryParse(text, ids, names, colors, avatars, legacy))
            {
                Warn("JSON 解析失败（" + (text != null ? text.Length : 0) + " 字符）");
                return;
            }
            if (ids.Count != 7 || ids[6] != DefaultId)
            {
                Warn("七角色目录数据错误：" + ids.Count);
                return;
            }

            _ids = ids.ToArray();
            _names = names.ToArray();
            _colors = colors.ToArray();
            _avatars = avatars.ToArray();
            _legacy = legacy;
        }

        private static void Warn(string reason)
        {
            Debug.LogWarning("[SkinCatalog] 角色目录不可用：" + reason
                + "；无法载入角色表。");
        }

        /// <summary>
        /// 轻量 JSON 解析：只认本文件用到的形状 —— 根是对象数组，每个对象有
        /// `id` / `name` / `avatar` / `legacyIds`（字符串）与 `bodyColor`（[r,g,b] 数字）；
        /// 其它字段（如 headFrac）整体跳过。
        /// 任何语法错误都返回 false（调用方降级为空目录），绝不在半个目录上继续。
        /// </summary>
        private static bool TryParse(string text, List<string> ids, List<string> names, List<Color> colors,
            List<string> avatars, Dictionary<string, string> legacy)
        {
            if (string.IsNullOrEmpty(text) || ids == null || names == null || colors == null
                || avatars == null || legacy == null) return false;

            Cursor cur = new Cursor();
            cur.Text = text;
            cur.Pos = 0;
            // 有些导出工具会带 UTF-8 BOM，而 TextAsset.text 不保证已经剥掉：显式跳过（BOM 不是 JSON 空白）
            if (text.Length > 0 && text[0] == '\uFEFF') cur.Pos = 1;

            if (!cur.Expect('[')) return false;

            int parsed = 0;
            while (true)
            {
                cur.SkipWhitespace();
                if (cur.End) return false;
                if (cur.Current == ']')
                {
                    cur.Pos++;
                    break;   // 合法的空数组 / 正常收尾
                }
                if (parsed > 0 && !cur.Expect(',')) return false;
                if (!cur.Expect('{')) return false;

                string id = null;
                string name = null;
                string avatar = null;
                string aliases = null;
                int r = 255;
                int g = 255;
                int b = 255;
                bool firstMember = true;
                while (true)
                {
                    cur.SkipWhitespace();
                    if (cur.End) return false;
                    if (cur.Current == '}')
                    {
                        cur.Pos++;
                        break;
                    }
                    if (!firstMember && !cur.Expect(',')) return false;
                    firstMember = false;

                    string key = cur.ParseString();
                    if (key == null) return false;
                    if (!cur.Expect(':')) return false;

                    if (key == "id")
                    {
                        id = cur.ParseString();
                        if (id == null) return false;
                    }
                    else if (key == "name")
                    {
                        name = cur.ParseString();
                        if (name == null) return false;
                    }
                    else if (key == "avatar")
                    {
                        avatar = cur.ParseString();
                        if (avatar == null) return false;
                    }
                    else if (key == "legacyIds")
                    {
                        aliases = cur.ParseString();
                        if (aliases == null) return false;
                    }
                    else if (key == "bodyColor")
                    {
                        if (!cur.ParseColorTriple(out r, out g, out b)) return false;
                    }
                    else if (!cur.SkipValue())
                    {
                        return false;
                    }
                }

                if (string.IsNullOrEmpty(id) || ids.Contains(id) || string.IsNullOrEmpty(name)
                    || string.IsNullOrEmpty(avatar)) return false;
                ids.Add(id);
                names.Add(name);
                avatars.Add(avatar);
                colors.Add(PresColor.Rgba(ClampByte(r), ClampByte(g), ClampByte(b), 1f));
                if (!string.IsNullOrEmpty(aliases))
                    foreach (string oldId in aliases.Split('|'))
                    {
                        if (legacy.ContainsKey(oldId)) return false;
                        legacy.Add(oldId, id);
                    }
                parsed++;
                if (parsed > 4096) return false;   // 防御坏数据把内存打爆
            }

            return true;
        }

        private static int ClampByte(int value)
        {
            if (value < 0) return 0;
            if (value > 255) return 255;
            return value;
        }

        private static int HexDigit(char ch)
        {
            if (ch >= '0' && ch <= '9') return ch - '0';
            if (ch >= 'a' && ch <= 'f') return ch - 'a' + 10;
            if (ch >= 'A' && ch <= 'F') return ch - 'A' + 10;
            return -1;
        }

        /// <summary>字符游标：所有解析方法失败时只返回 false / null，不抛异常。</summary>
        private sealed class Cursor
        {
            public string Text;
            public int Pos;

            public bool End { get { return Pos >= Text.Length; } }

            public char Current { get { return Text[Pos]; } }

            public void SkipWhitespace()
            {
                while (Pos < Text.Length && char.IsWhiteSpace(Text[Pos])) Pos++;
            }

            /// <summary>跳过空白后要求下一个字符是 c（消费掉）。</summary>
            public bool Expect(char c)
            {
                SkipWhitespace();
                if (Pos < Text.Length && Text[Pos] == c)
                {
                    Pos++;
                    return true;
                }
                return false;
            }

            /// <summary>读一个 JSON 字符串（支持 \" \\ \/ \b \f \n \r \t \uXXXX）；失败返回 null。</summary>
            public string ParseString()
            {
                SkipWhitespace();
                if (Pos >= Text.Length || Text[Pos] != '"') return null;
                Pos++;

                System.Text.StringBuilder sb = new System.Text.StringBuilder(24);
                while (Pos < Text.Length)
                {
                    char ch = Text[Pos++];
                    if (ch == '"') return sb.ToString();
                    if (ch != '\\')
                    {
                        sb.Append(ch);
                        continue;
                    }
                    if (Pos >= Text.Length) return null;
                    char esc = Text[Pos++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (Pos + 4 > Text.Length) return null;
                            int code = 0;
                            for (int i = 0; i < 4; i++)
                            {
                                int digit = HexDigit(Text[Pos + i]);
                                if (digit < 0) return null;
                                code = code * 16 + digit;
                            }
                            Pos += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            return null;
                    }
                }
                return null;
            }

            /// <summary>读 `[r, g, b]`（多余分量跳过不报错）；缺分量 / 不是数组返回 false。</summary>
            public bool ParseColorTriple(out int r, out int g, out int b)
            {
                r = 255;
                g = 255;
                b = 255;
                SkipWhitespace();
                if (Pos >= Text.Length || Text[Pos] != '[') return false;
                Pos++;

                int index = 0;
                while (true)
                {
                    SkipWhitespace();
                    if (Pos < Text.Length && Text[Pos] == ']')
                    {
                        Pos++;
                        return index >= 3;
                    }
                    if (index > 0 && !Expect(',')) return false;

                    int value;
                    if (!TryParseInt(out value)) return false;
                    if (index == 0) r = value;
                    else if (index == 1) g = value;
                    else if (index == 2) b = value;
                    index++;
                    if (index > 16) return false;   // 防御：坏数组不至于死循环
                }
            }

            /// <summary>读一个整数（可选正负号）；失败返回 false。</summary>
            public bool TryParseInt(out int value)
            {
                SkipWhitespace();
                value = 0;

                bool negative = false;
                if (Pos < Text.Length && (Text[Pos] == '-' || Text[Pos] == '+'))
                {
                    negative = Text[Pos] == '-';
                    Pos++;
                }

                long acc = 0;
                int digits = 0;
                while (Pos < Text.Length && Text[Pos] >= '0' && Text[Pos] <= '9')
                {
                    if (acc <= int.MaxValue) acc = acc * 10 + (Text[Pos] - '0');
                    Pos++;
                    digits++;
                }
                if (digits == 0) return false;
                if (acc > int.MaxValue) acc = int.MaxValue;
                value = negative ? -(int)acc : (int)acc;
                return true;
            }

            /// <summary>整体跳过不认识的字段值（字符串 / 数字 / true/false/null / 嵌套对象或数组）。</summary>
            public bool SkipValue()
            {
                SkipWhitespace();
                if (Pos >= Text.Length) return false;

                char first = Text[Pos];
                if (first == '"') return ParseString() != null;
                if (first == '{' || first == '[')
                {
                    int depth = 0;
                    while (Pos < Text.Length)
                    {
                        char c = Text[Pos];
                        if (c == '"')
                        {
                            if (ParseString() == null) return false;
                            continue;
                        }
                        Pos++;
                        if (c == '{' || c == '[') depth++;
                        else if (c == '}' || c == ']')
                        {
                            depth--;
                            if (depth == 0) return true;
                        }
                    }
                    return false;
                }

                // 数字 / 字面量：吃到分隔符为止
                int start = Pos;
                while (Pos < Text.Length)
                {
                    char c = Text[Pos];
                    if (c == ',' || c == '}' || c == ']' || char.IsWhiteSpace(c)) break;
                    Pos++;
                }
                return Pos > start;
            }
        }
    }
}
