#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityUse.Runtime.TestFixtures
{
    /// <summary>
    /// 演练场 Slot 悬停日志（挂在与 UIDragDrop 同级的物体上）：
    /// 进入 → "enter"；保持 → 每 30 帧一条心跳（带累计帧数，避免刷屏）；
    /// 退出 → "exit after Nf"。日志统一 [UISlotHover] 前缀，get_logs --filter 可断言。
    /// Hovered/HoverFrames 公开字段供单测断言（编辑模式 Update 不跑，手动驱动）。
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

        private void Update()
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
