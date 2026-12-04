using PoseSnake.Presentation;

namespace PoseSnake.Core
{
    /// <summary>昵称只显示本局真实角色；同款顺延数字，账号名和排名规则不参与。</summary>
    public static class SnakeNames
    {
        public const string DefaultName = "小蛇";

        public static void Assign(string[] ids, int first, int count, string[] names)
        {
            for (int i = first; i < first + count; i++)
            {
                string name = SkinCatalog.NameOf(ids[i]);
                if (string.IsNullOrEmpty(name)) name = DefaultName;
                int ordinal = 1;
                for (int j = first; j < i; j++) if (ids[j] == ids[i]) ordinal++;
                names[i] = ordinal == 1 ? name : name + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// 这一段名字是否两两不同且都非空（开局日志「互不重复=是」与离线断言共用这一条口径）。
        /// </summary>
        public static bool AllUnique(string[] namesBySnakeId, int firstIndex, int count)
        {
            if (count <= 1) return true;
            if (namesBySnakeId == null) return false;
            for (int i = 0; i < count; i++)
            {
                int a = firstIndex + i;
                if (a < 0 || a >= namesBySnakeId.Length) return false;
                if (string.IsNullOrEmpty(namesBySnakeId[a])) return false;
                for (int j = i + 1; j < count; j++)
                {
                    int b = firstIndex + j;
                    if (b < 0 || b >= namesBySnakeId.Length) return false;
                    if (string.Equals(namesBySnakeId[a], namesBySnakeId[b], System.StringComparison.Ordinal)) return false;
                }
            }
            return true;
        }

    }
}
