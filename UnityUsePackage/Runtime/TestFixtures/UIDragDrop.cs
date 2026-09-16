#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityUse.Runtime.TestFixtures
{
    /// <summary>
    /// 最小可拖拽 UI（演练场靶标）：验证拖拽链路时让物体可见地跟随。
    /// OnDrag 按屏幕 delta 平移自身（折算 Canvas scaleFactor）；OnBeginDrag 置顶
    /// （SetAsLastSibling——被拖物体压在其他格子下面会"看起来消失"）+ 有 CanvasGroup
    /// 时半透明；DropCount 供 get_object 断言"拖放确实发生了"。
    /// 运动由本组件（代表被测游戏逻辑）产生——UIS 后端只喂输入/事件，与真实游戏同构。
    /// </summary>
    public class UIDragDrop : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        /// <summary>完成的拖放次数（get_object 属性断言用）。</summary>
        public int DropCount;

        private RectTransform? _rt;
        private CanvasGroup? _group;
        private Canvas? _canvas;

        // 惰性初始化：编辑模式（无 [ExecuteAlways]）下 AddComponent 不触发 Awake，
        // 缓存依赖 Awake 会让 headless 单测与狗食拿到 null
        private void EnsureRefs()
        {
            if (_rt == null)
            {
                _rt = (RectTransform)transform;
                _group = GetComponent<CanvasGroup>();
                _canvas = GetComponentInParent<Canvas>();
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            EnsureRefs();
            transform.SetAsLastSibling();
            if (_group != null) _group.alpha = 0.6f;
        }

        public void OnDrag(PointerEventData eventData)
        {
            EnsureRefs();
            var scale = _canvas != null ? _canvas.scaleFactor : 1f;
            if (scale <= 0f) scale = 1f;
            _rt!.anchoredPosition += eventData.delta / scale;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            EnsureRefs();
            if (_group != null) _group.alpha = 1f;
            DropCount++;
        }
    }
}
