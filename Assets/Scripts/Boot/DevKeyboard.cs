#if UNITY_EDITOR
using PoseSnake.Input;
using PoseSnake.UI;

namespace PoseSnake.Boot
{
    /// <summary>
    /// 编辑器专属的键盘兜底工厂 —— 整个文件包在 <c>#if UNITY_EDITOR</c> 里，**打包后这个类型不存在**。
    /// 玩法职责：
    ///   · 产品路径（Android TV / 打包）只有 SDK 骨骼一条输入：SDK 不可用就显示失败卡片 + 遥控器「重新尝试」；
    ///   · 开发者自测（编辑器里没接摄像头、或另一个 agent 要截图）仍然能一键落到键盘：
    ///     标题页「先用方向键玩」/ 启动层同名按钮 / 启动 2.5s 没 Provider 时的开发兜底；
    ///   · 开关走 <see cref="UiDevPolicy.KeyboardFallbackAllowed"/>（默认开，设 false 就复现产品行为）；
    ///   · 这里只碰 KeyboardPoseSource 一个类型，BootFlow 通过 <see cref="Allowed"/> / <see cref="Create"/> 使用，
    ///     所以「产品路径有没有键盘」在源码层是一条 #if 边界，离线断言能直接验。
    /// </summary>
    internal static class DevKeyboard
    {
        /// <summary>键盘兜底当前是否允许（编辑器构建 + 显式开关）。</summary>
        public static bool Allowed
        {
            get { return UiDevPolicy.KeyboardFallbackAllowed; }
        }

        /// <summary>为一个槽位建键盘输入源（调用方必须先用 <see cref="Allowed"/> 把门）。</summary>
        public static PoseSourceBase Create(int slotIndex, int slotCount)
        {
            return new KeyboardPoseSource(slotIndex, slotCount);
        }

        /// <summary>开发键盘模式的提示文案（只出现在编辑器里）。</summary>
        public static string HintText(int slotCount)
        {
            if (slotCount >= 2)
            {
                return "编辑器开发键盘（打包后没有）：1P = WASD + 左Shift 满速 + Space 举手 · 2P = 方向键 + 右Shift + Enter";
            }
            return "编辑器开发键盘（打包后没有）：WASD 或方向键移动 · 按住 Shift 满速 · Space 举手";
        }
    }
}
#endif
