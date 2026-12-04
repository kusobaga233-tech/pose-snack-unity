namespace PoseSnake.UI
{
    /// <summary>
    /// 开发后门开关（唯一一份）：决定「键盘能否出现在产品路径上」。
    /// 玩法职责：
    ///   · 目标平台是 Android TV，玩家只有遥控器 —— 键盘只能作为开发者自测手段；
    ///   · <see cref="EditorBuild"/> 是编译期常量：打包后恒为 false，键盘出口在 UI 上根本不会被建出来；
    ///   · <see cref="DevKeyboard"/> 是编辑器里的显式开关（默认开），把它设成 false 就能在编辑器里复现
    ///     「产品行为」：SDK 不可用 → 失败卡片 + 遥控器「重新尝试」，绝不出现键盘；
    ///   · 真正持有键盘源的代码在 <c>Boot/DevKeyboard.cs</c>，整个文件包在 #if UNITY_EDITOR 里，
    ///     所以打包产物里连这个类型都不存在（离线断言会反射扫产物验证这一点）。
    /// </summary>
    public static class UiDevPolicy
    {
#if UNITY_EDITOR
        /// <summary>是否编辑器构建（编译期常量；打包后恒 false）。</summary>
        public const bool EditorBuild = true;

        /// <summary>编辑器里的显式开发键盘开关（默认开；设 false = 复现产品行为）。</summary>
        public static bool DevKeyboard = true;
#else
        /// <summary>是否编辑器构建（编译期常量；打包后恒 false）。</summary>
        public const bool EditorBuild = false;

        /// <summary>打包后恒 false（编辑器专属类型不参与编译，这里只是让配置读起来一致）。</summary>
        public static bool DevKeyboard = false;
#endif

        /// <summary>键盘兜底是否允许出现（只有编辑器构建 + 开关打开才为 true）。</summary>
        public static bool KeyboardFallbackAllowed
        {
            get
            {
#if UNITY_EDITOR
                // 编辑器构建：由显式开关决定（默认开，设 false 可复现产品行为）
                return DevKeyboard;
#else
                // 打包产物：DevKeyboard 类型根本不参与编译，这里恒为 false
                return false;
#endif
            }
        }

        /// <summary>
        /// 菜单页的「测试功能」按钮 ×8 是否建出来（用户口径：**仅开发版显示**）。
        /// 口径 = `#if UNITY_EDITOR || DEVELOPMENT_BUILD`：编辑器与 Development Build 都建，
        /// 正式包（非 development）里整块不建、导航图里也是 Optional 节点，遥控器走不到、也看不见。
        /// 与 <see cref="KeyboardFallbackAllowed"/> 是两件事：那个管"键盘能不能开局"，这个管"开发入口显不显示"。
        /// </summary>
        public static bool TestButtons
        {
            get
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                return true;
#else
                return false;
#endif
            }
        }
    }
}
