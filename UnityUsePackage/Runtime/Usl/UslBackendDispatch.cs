#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UnityUse.Usl
{
    /// <summary>
    /// dispatch 后端：ExecuteEvents 分发，协议与 click_ui 完全同款——验证走共享 UslPointerValidator，
    /// 事件对【路径解析出的目标】分发（射线只做验证，不决定分发对象）。
    /// key/tap/hold/type 需要注入后端：SupportsKeyboard=false，提交期能力检查拒绝。
    /// 每次脚本运行创建新实例（PointerEventData 与拖拽状态随运行隔离）。
    /// </summary>
    internal sealed class UslBackendDispatch : IUslBackend
    {
        public string Name => "dispatch";
        public bool SupportsKeyboard => false;

        private PointerEventData? _ped;
        private GameObject? _dragTarget;
        private readonly UslHoverTracker _hoverTracker = new();
        private bool _buttonHeld;
        // NU-132（A 层披露）：一段 drag 的派发响应记录——begin 是否被承接、move 发出/承接数。
        // DragEnd 据此裁决"拖了个寂寞"（零承接 → 显式失败），不再 completed 假绿；
        // 冒泡语义（把 move 派给父级 handler）是 B 层，另排 1.1
        private bool _dragBeginHandled;
        private int _dragMovesIssued;
        private int _dragMovesHandled;

        public int EventsDispatched { get; private set; }

        private PointerEventData Ped() => _ped ??= new PointerEventData(FindEventSystem());

        /// <summary>current 在编辑模式可能为 null（非 ExecuteAlways 的 OnEnable 不触发），回退场景查找。</summary>
        private static EventSystem? FindEventSystem()
        {
            var es = EventSystem.current;
            if (es == null)
            {
                var systems = Object.FindObjectsOfType<EventSystem>();
                if (systems.Length > 0) es = systems[0];
            }
            return es;
        }

        public UslResult MoveTo(UslTarget target)
        {
            if (!UslTargetResolver.TryResolve(target, out var pos, out _, out var error, out var context))
                return UslResult.Fail(context != null ? $"{error} ({context})" : error ?? "resolve failed");

            var ped = Ped();
            ped.position = pos;
            ped.button = PointerEventData.InputButton.Left;

            // hover 配对：对射线顶部 enter，对先前悬停目标 exit（真实输入模块语义）
            var hits = new System.Collections.Generic.List<RaycastResult>();
            FindEventSystem()?.RaycastAll(ped, hits);
            _hoverTracker.Update(hits.Count > 0 ? hits[0].gameObject : null, ped);
            EventsDispatched++;
            return UslResult.Ok();
        }

        public UslResult PointerDown(UslTarget target, int button)
        {
            var (ok, go, pos, warning, raycastTop, failMsg) = UslPointerValidator.Prepare(target, Ped());
            if (!ok) return UslResult.Fail(failMsg!);
            if (go == null)
                return UslResult.Fail("bare-coordinate clicks (--pos style) rely on raycast top-level dispatch, unavailable in edit mode with the dispatch backend; use a path target, or switch to the injected backend / enter play mode");

            var ped = Ped();
            ped.position = pos;
            ped.button = (PointerEventData.InputButton)button;
            _hoverTracker.Update(go, ped);
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerDownHandler) != null)
                EventsDispatched++;
            _buttonHeld = true;
            return UslResult.Ok(warning, raycastTop);
        }

        public UslResult PointerUp(UslTarget target, int button)
        {
            var (ok, go, pos, warning, raycastTop, failMsg) = UslPointerValidator.Prepare(target, Ped());
            if (!ok) return UslResult.Fail(failMsg!);
            if (go == null)
                return UslResult.Fail("bare-coordinate clicks (--pos style) rely on raycast top-level dispatch, unavailable in edit mode with the dispatch backend; use a path target, or switch to the injected backend / enter play mode");

            var ped = Ped();
            ped.position = pos;
            ped.button = (PointerEventData.InputButton)button;
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerUpHandler) != null)
                EventsDispatched++;
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerClickHandler) != null)
                EventsDispatched++;
            _buttonHeld = false;

            // 贴近真实点击：同步选中态（click_ui 同款）
            EventSystem.current?.SetSelectedGameObject(go, ped);
            return UslResult.Ok(warning, raycastTop);
        }

        public UslResult DragBegin(UslTarget target, int button)
        {
            var (ok, go, pos, warning, raycastTop, failMsg) = UslPointerValidator.Prepare(target, Ped());
            if (!ok) return UslResult.Fail(failMsg!);
            if (go == null)
                return UslResult.Fail("drag requires a path target (the dispatch backend has no bare-coordinate dispatch object)");

            var ped = Ped();
            ped.position = pos;
            ped.button = (PointerEventData.InputButton)button;
            _dragTarget = go;
            ResetDragCounters();
            _hoverTracker.Update(go, ped);
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerDownHandler) != null)
                EventsDispatched++;
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.beginDragHandler) != null)
            {
                EventsDispatched++;
                _dragBeginHandled = true;
            }
            _buttonHeld = true;
            return UslResult.Ok(warning, raycastTop);
        }

        public UslResult DragMoveTo(double screenX, double screenY)
        {
            var ped = Ped();
            var next = new Vector2((float)screenX, (float)screenY);
            ped.delta = next - ped.position;
            ped.position = next;
            if (_dragTarget != null)
            {
                // NU-132：计数只反映真实派发响应——此前的无条件 EventsDispatched++ 让
                // "没有 handler 接收 move"的 drag 也逐次 +1，回执虚高还报 completed
                _dragMovesIssued++;
                if (ExecuteEvents.Execute(_dragTarget, ped, ExecuteEvents.dragHandler))
                {
                    EventsDispatched++;
                    _dragMovesHandled++;
                }
            }
            return UslResult.Ok();
        }

        public UslResult DragEnd()
        {
            var ped = Ped();
            if (_dragTarget != null)
            {
                if (ExecuteEvents.Execute(_dragTarget, ped, ExecuteEvents.endDragHandler))
                    EventsDispatched++;
                if (ExecuteEvents.Execute(_dragTarget, ped, ExecuteEvents.pointerUpHandler))
                    EventsDispatched++;

                // NU-132（A 层披露；B 层 1.1 再修冒泡语义）：move 零承接 = 拖拽未送达任何
                // 处理器——此前照报 completed，agent 在假绿上继续搭积木。按"显式失败"上报
                // （'?' 可容忍），文案按 begin 是否被承接区分根因：begin 走 ExecuteHierarchy
                // 已能冒泡到父级 Slider，move 只打自身——正是 NU-132 实测形态
                if (_dragMovesIssued > 0 && _dragMovesHandled == 0)
                {
                    var targetName = _dragTarget.name;
                    var beginHandled = _dragBeginHandled;
                    var moves = _dragMovesIssued;
                    ResetDragCounters();
                    _dragTarget = null;
                    return UslResult.Fail(
                        "drag delivered nowhere: " +
                        (beginHandled
                            ? "a handler acknowledged the drag begin (likely on a parent)"
                            : $"no IBeginDragHandler on '{targetName}' or its parents") +
                        $", but no dragHandler responded to any of the {moves} move events. The dispatch " +
                        "backend delivers drag moves only to the raycast-hit object itself — parent-hosted " +
                        "handlers (the uGUI Slider/ScrollRect standard pattern) never receive them. Drive the " +
                        "handler from a UCMD script (ExecuteEvents.ExecuteHierarchy(ExecuteEvents." +
                        "GetEventHandler<IBeginDragHandler>(go), ped, ExecuteEvents.dragHandler)) or use " +
                        "click_ui for click semantics; append '?' to this drag line to tolerate.");
                }
                ResetDragCounters();
                _dragTarget = null;
            }
            _buttonHeld = false;
            return UslResult.Ok();
        }

        /// <summary>NU-132：drag 序列的响应记录随每次 DragBegin/正常收尾清零（后端实例本就随运行隔离，
        /// 这里保证嵌套/连续 drag 不串账）。</summary>
        private void ResetDragCounters()
        {
            _dragBeginHandled = false;
            _dragMovesIssued = 0;
            _dragMovesHandled = 0;
        }

        public UslResult KeyDown(string keyName) =>
            UslResult.Fail("keyboard input is not supported by the dispatch backend (requires the injected backend)");

        public UslResult KeyUp(string keyName) =>
            UslResult.Fail("keyboard input is not supported by the dispatch backend (requires the injected backend)");

        public string? MapTypeChar(char ch, out bool needShift)
        {
            needShift = false;
            return null;   // 无键盘能力（type 在提交期已被拒，此入口不可达）
        }

        public UslResult TypeChar(char ch) =>
            UslResult.Fail("keyboard input is not supported by the dispatch backend (requires the injected backend)");

        public UslResult Scroll(UslTarget? target, int notches)
        {
            var ped = Ped();
            GameObject? go = null;

            if (target != null)
            {
                if (!UslTargetResolver.TryResolve(target, out var pos, out var resolvedGo, out var error, out var context))
                    return UslResult.Fail(context != null ? $"{error} ({context})" : error ?? "resolve failed");
                ped.position = pos;
                go = resolvedGo;
            }
            else
            {
                var hits = new System.Collections.Generic.List<RaycastResult>();
                FindEventSystem()?.RaycastAll(ped, hits);
                if (hits.Count > 0) go = hits[0].gameObject;
            }

            if (go == null)
                return UslResult.Fail("scroll without a target requires a raycast hit under the pointer " +
                                      "(unavailable in edit mode / empty UI) — target the ScrollView, e.g. scroll @Canvas/ScrollView +3");

            // ScrollRect 路径：确定性归一化位移（1 刻度 = 可滚范围 10%）。
            // 不走 OnScroll——其位移 = scrollDelta × sensitivity × deltaTime，帧率相关
            //（bridge 狗食实测：60fps 下 5 刻度仅 ~0.8px，"刻度"语义不成立）。
            // injected 后端保持设备级滚动（120/刻度），忠实于真实滚轮——两后端语义差异记录于设计文档。
            var scrollRect = go.GetComponentInParent<ScrollRect>();
            if (scrollRect != null && scrollRect.isActiveAndEnabled)
            {
                if (scrollRect.vertical && scrollRect.content != null)
                {
                    scrollRect.verticalNormalizedPosition = Mathf.Clamp01(
                        scrollRect.verticalNormalizedPosition + notches * 0.1f);
                    EventsDispatched++;
                    return UslResult.Ok();
                }
                if (scrollRect.horizontal && scrollRect.content != null)
                {
                    scrollRect.horizontalNormalizedPosition = Mathf.Clamp01(
                        scrollRect.horizontalNormalizedPosition + notches * 0.1f);
                    EventsDispatched++;
                    return UslResult.Ok();
                }
            }

            // 非 ScrollRect：OnScroll 事件（自定义 IScrollHandler 消费 scrollDelta）
            ped.scrollDelta = new Vector2(0, notches);
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.scrollHandler) != null)
                EventsDispatched++;
            EventsDispatched++;
            return UslResult.Ok();
        }

        public void ReleaseAllHeld()
        {
            if (!_buttonHeld && _dragTarget == null && _hoverTracker.Current == null) return;
            var ped = Ped();
            if (_dragTarget != null)
            {
                if (ExecuteEvents.Execute(_dragTarget, ped, ExecuteEvents.endDragHandler)) EventsDispatched++;
                if (ExecuteEvents.Execute(_dragTarget, ped, ExecuteEvents.pointerUpHandler)) EventsDispatched++;
                _dragTarget = null;
                ResetDragCounters();   // NU-132：终态清理同样清账，防半途 drag 留脏计数
            }
            else
            {
                var receiver = ped.pointerCurrentRaycast.gameObject != null
                    ? ped.pointerCurrentRaycast.gameObject
                    : ped.pointerPress;
                if (receiver != null)
                    ExecuteEvents.ExecuteHierarchy(receiver, ped, ExecuteEvents.pointerUpHandler);
            }
            _buttonHeld = false;
            // 合成指针消失：补发 exit，悬停日志成对收尾
            _hoverTracker.Update(null, ped);
            EventsDispatched++;
        }
        /// <summary>
        /// 合成指针的悬停配对（纯逻辑，可脱离射线单测）：悬停目标变化时对旧目标
        /// exit、对新目标 enter。编辑模式下 GraphicRaycaster 无法命中（Graphic 的
        /// OnEnable 不触发、未注册进 canvas），射线部分不可单测——见 ClickUi 同款边界。
        /// </summary>
        public sealed class UslHoverTracker
        {
            public GameObject? Current { get; private set; }

            public void Update(GameObject? next, PointerEventData ped)
            {
                if (Current == next) return;
                if (Current != null)
                    ExecuteEvents.ExecuteHierarchy(Current, ped, ExecuteEvents.pointerExitHandler);
                if (next != null)
                    ExecuteEvents.ExecuteHierarchy(next, ped, ExecuteEvents.pointerEnterHandler);
                Current = next;
            }
        }
    }
}
