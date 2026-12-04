using UnityEngine;

namespace PoseSnake.UI
{
    /// <summary>
    /// 文字健康看门狗的驱动器（挂在 UI 根节点上，随 UI 一起建 / 一起销毁）。
    /// 玩法职责：只负责「每 N 秒叫一次 <see cref="UiTextHealth.Tick"/>」，不掺业务判断；
    /// 编辑器 2 秒一拍（要能在失效瞬间抓到证据），真机 3 秒一拍（只做自愈，不写日志）。
    /// 用 <c>Time.realtimeSinceStartup</c> 计时：暂停（timeScale = 0）时也照常抽查，
    /// 否则「暂停界面文字没了」这种最容易被看见的场景反而查不到。
    /// </summary>
    public sealed class UiTextWatch : MonoBehaviour
    {
        /// <summary>
        /// 是否允许自愈（默认开）。关掉后只做诊断抽查（<c>[UIText] 抽查异常</c> 照打，但不动任何 Text）：
        /// 现场排查时用它拿到失效瞬间的原始数据，免得自愈把现场修好了反而看不到差异。
        /// </summary>
        public bool repairEnabled = true;

        /// <summary>诊断开关（默认 0 = 不做事）：>0 时下一拍打一份 <c>[UIText] dump on-demand</c> 快照再归零。</summary>
        public int dumpRequest = 0;

        /// <summary>诊断开关（默认 0 = 不做事）：>0 时下一拍立刻跑一次三级自愈（不等冷却）。</summary>
        public int repairRequest = 0;

        private float _nextAt;
        private float _lastAt;

        private void OnEnable()
        {
            _nextAt = 0f;
            _lastAt = Time.realtimeSinceStartup;
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _nextAt) return;

            float interval = Application.isEditor ? UiTextHealth.AuditIntervalEditor : UiTextHealth.AuditIntervalDevice;
            _nextAt = now + interval;

            float dt = now - _lastAt;
            _lastAt = now;
            if (dt < 0f || dt > 5f) dt = interval;

            if (dumpRequest > 0)
            {
                dumpRequest = 0;
                UiTextHealth.Dump("on-demand");
            }

            if (repairRequest > 0)
            {
                repairRequest = 0;
                UiTextHealth.RepairNow();
            }

            UiTextHealth.Tick(dt, repairEnabled);
        }
    }
}
