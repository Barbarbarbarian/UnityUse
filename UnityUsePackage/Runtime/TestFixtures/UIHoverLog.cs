#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityUse.Runtime.TestFixtures
{
    /// <summary>
    /// 演练场 Slot 悬停日志（挂在与 UIDragDrop 同级的物体上）：
    /// 进入 → "enter"；保持 → 每 30 帧一条心跳（带累计帧数，避免刷屏）；
    /// 退出 → "exit after Nf"。日志统一 [UISlotHover] 前缀，get_logs --filter 可断言。
    /// Hovered/HoverFrames 公开字段 + TickFrame() 供单测断言/驱动（编辑模式 Update 不跑）。
    /// </summary>
    public class UIHoverLog : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private const int HeartbeatIntervalFrames = 30;

        public bool Hovered { get; private set; }
        public int HoverFrames { get; private set; }

        public void OnPointerEnter(PointerEventData eventData)
        {
            Hovered = true;
            HoverFrames = 0;
            Debug.Log($"[UISlotHover] {name}: enter");
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (!Hovered) return;
            Debug.Log($"[UISlotHover] {name}: exit after {HoverFrames}f");
            Hovered = false;
        }

        private void Update() => TickFrame();

        /// <summary>
        /// 推进一帧（Update 的直调入口）。编辑模式引擎不驱动 Update，测试需手动调用。
        /// 不能用 SendMessage("Update") 代替——编辑态会触发 Unity 引擎的
        /// "ShouldRunBehaviour()" 断言错误，真实 Test Runner 按未预期日志判测试失败。
        /// </summary>
        public void TickFrame()
        {
            if (!Hovered) return;
            HoverFrames++;
            if (HoverFrames % HeartbeatIntervalFrames == 0)
                Debug.Log($"[UISlotHover] {name}: hovering {HoverFrames}f");
        }

        private void OnDisable()
        {
            // 悬停中被禁用（如对话框关闭、父级隐藏）：真实输入模块会补发 exit，
            // 这里兜底保证成对，否则心跳会在不可见状态下永久刷屏
            if (!Hovered) return;
            Debug.Log($"[UISlotHover] {name}: exit after {HoverFrames}f (disabled)");
            Hovered = false;
        }
    }
}
