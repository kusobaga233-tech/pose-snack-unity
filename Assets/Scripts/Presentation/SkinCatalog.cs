using System.Collections.Generic;
using UnityEngine;

namespace PoseSnake.Presentation
{
    /// <summary>
    /// 角色皮肤目录（10 个卡通蛇角色）：解析 `Assets/Resources/Baked/skins.json`，供世界层分配、设置面板选择、渲染层取身体主色。
    /// 玩法职责：
    ///   · **唯一真相源**：id / 显示名 / 身体主色只在这里解析一次，其它模块一律经本类查询，不许各存一份；
    ///   · **只读**：不写任何资源、不改 ArenaArt.Source；贴图映射仍是 <see cref="BakedArtSource"/> 的 `skin/&lt;id&gt;` → `Baked/skin_&lt;id&gt;`；
    ///   · **安全降级**：`Resources.Load` 失败 / JSON 坏 / 空数组 → 目录为空 + 一条 Debug.LogWarning，
    ///     游戏照常跑：所有蛇 SkinId = null，走原来的程序化头（与加皮肤之前逐像素一致）；
    ///   · **零依赖**：不引 Newtonsoft（工程里没有这个包），手写一个只认本文件的轻量 JSON 解析器；
    ///     也不用 JsonUtility —— 它在 UnityEngine.JSONSerializeModule 里，离线编译关的引用清单没有这个模块。
    /// 下标口径：`Count` 个条目，`IdAt(0..Count-1)`；越界时 IdAt = null、NameAt = <see cref="DefaultName"/>、
    /// BodyColorAt = white。设置面板因此可以统一写 `NameAt(IndexOf(id))`，-1 自然落到「默认（经典）」。
    /// </summary>
    public static class SkinCatalog
    {
        /// <summary>Resources 路径（不带扩展名）：`Assets/Resources/Baked/skins.json`。</summary>
        public const string ResourcePath = "Baked/skins";

        /// <summary>「默认（经典）」的显示名 = 不用皮肤、走现有程序化头。</summary>
        public const string DefaultName = "默认（经典）";

        private static readonly string[] EmptyStrings = new string[0];
        private static readonly Color[] EmptyColors = new Color[0];

        private static string[] _ids = EmptyStrings;
        private static string[] _names = EmptyStrings;
        private static Color[] _colors = EmptyColors;
        private static bool _loaded;

        /// <summary>目录里有多少个角色（0 = 没加载到，全部走默认经典外观）。</summary>
        public static int Count
        {
            get
            {
                EnsureLoaded();
                return _ids.Length;
            }
        }

        /// <summary>第 index 个角色的 id（越界返回 null）。</summary>
        public static string IdAt(int index)
        {
            EnsureLoaded();
            if (index < 0 || index >= _ids.Length) return null;
            return _ids[index];
        }

        /// <summary>第 index 个角色的显示名（越界返回「默认（经典）」—— 设置面板的 -1 下标直接落到默认项）。</summary>
        public static string NameAt(int index)
        {
            EnsureLoaded();
            if (index < 0 || index >= _names.Length) return DefaultName;
            return _names[index];
        }

        /// <summary>第 index 个角色的身体主色（sRGB 0-255 → Color；越界返回 white）。</summary>
        public static Color BodyColorAt(int index)
        {
            EnsureLoaded();
            if (index < 0 || index >= _colors.Length) return Color.white;
            return _colors[index];
        }

        /// <summary>按 id 查下标（null / 空 / 不认识一律返回 -1 = 默认经典）。</summary>
        public static int IndexOf(string id)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < _ids.Length; i++)
            {
                if (string.Equals(_ids[i], id, System.StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        /// <summary>id 是否在目录里（null / 空 / 未知 = false）。世界层用它做「设置里的旧 id 已失效」的兜底。</summary>
        public static bool Contains(string id)
        {
            return IndexOf(id) >= 0;
        }

        /// <summary>id → 显示名（未知 id 返回「默认（经典）」）。</summary>
        public static string NameOf(string id)
        {
            return NameAt(IndexOf(id));
        }

        /// <summary>id → 身体主色（未知 id 返回 white；调用方应先判 <see cref="Contains"/>）。</summary>
        public static Color BodyColorOf(string id)
        {
            return BodyColorAt(IndexOf(id));
        }

        // ------------------------------------------------------------------
        // 加载
        // ------------------------------------------------------------------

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

            List<string> ids = new List<string>(16);
            List<string> names = new List<string>(16);
            List<Color> colors = new List<Color>(16);
            string text = asset.text;
            if (!TryParse(text, ids, names, colors))
            {
                Warn("JSON 解析失败（" + (text != null ? text.Length : 0) + " 字符）");
                return;
            }
            if (ids.Count == 0)
            {
                Warn("目录为空（0 个角色）");
                return;
            }

            _ids = ids.ToArray();
            _names = names.ToArray();
            _colors = colors.ToArray();
        }

        private static void Warn(string reason)
        {
            Debug.LogWarning("[SkinCatalog] 角色目录不可用：" + reason
                + "；已降级为空目录，所有蛇走「" + DefaultName + "」（程序化头）。");
        }

        /// <summary>
        /// 轻量 JSON 解析：只认本文件用到的形状 —— 根是对象数组，每个对象有
        /// `id`（字符串）/ `name`（字符串）/ `bodyColor`（[r,g,b] 数字）；其它字段（如 headFrac）整体跳过。
        /// 任何语法错误都返回 false（调用方降级为空目录），绝不在半个目录上继续。
        /// </summary>
        private static bool TryParse(string text, List<string> ids, List<string> names, List<Color> colors)
        {
            if (string.IsNullOrEmpty(text) || ids == null || names == null || colors == null) return false;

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
                    else if (key == "bodyColor")
                    {
                        if (!cur.ParseColorTriple(out r, out g, out b)) return false;
                    }
                    else if (!cur.SkipValue())
                    {
                        return false;
                    }
                }

                // 没有 id 的条目没有意义（无法拼 key），直接丢；文件里出现说明烘焙侧写坏了，但仍不打断整条目录
                if (!string.IsNullOrEmpty(id))
                {
                    ids.Add(id);
                    names.Add(string.IsNullOrEmpty(name) ? id : name);
                    colors.Add(PresColor.Rgba(ClampByte(r), ClampByte(g), ClampByte(b), 1f));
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
