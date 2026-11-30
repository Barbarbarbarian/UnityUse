#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using UnityUse.Runtime.Utils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;

namespace UnityUse.Runtime.Commands
{
    /// <summary>
    /// 模拟输入命令处理器（Editor / Runtime Player 通用）。
    ///
    /// click_ui 采用事件分发后端（dispatch）：定位目标 → 计算屏幕点 → 射线验证 →
    /// 按 PointerEnter/Down/Up/Click 序列经 ExecuteEvents 分发。
    /// 覆盖监听器链路 + 射线遮挡检测，但不经过输入模块（StandaloneInputModule/
    /// InputSystemUIInputModule），也不驱动在 Update 里轮询 Input.mousePosition 的逻辑——
    /// 那需要后续的 --real 注入后端（backend: "injected"）。
    /// </summary>
    internal static class InputCommands
    {
        /// <summary>
        /// 点击 UI 元素。参数：path / instance_id / pos(x,y)、button、no_raycast、require_hit、real、space。
        /// </summary>
        public static ClickUiResult ClickUi(string? parametersJson)
        {
            var result = new ClickUiResult();

            // ── 参数解析 ──
            string? path = null;
            int? instanceId = null;
            float? posX = null, posY = null;
            var button = PointerEventData.InputButton.Left;
            var buttonName = "left";
            var noRaycast = false;
            var requireHit = false;
            var space = "ui";

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<ClickUiParams>(parametersJson!);
                    if (parsed != null)
                    {
                        path = parsed.path;
                        instanceId = parsed.instance_id;
                        posX = parsed.x;
                        posY = parsed.y;
                        buttonName = (parsed.button ?? "left").ToLowerInvariant();
                        noRaycast = parsed.no_raycast;
                        requireHit = parsed.require_hit;
                        space = (parsed.space ?? "ui").ToLowerInvariant();

                        if (parsed.real)
                        {
                            // P2：--real = 注入后端，糖化为单行 click 时间线经调度器（异步、跨 2 帧）
                            return SubmitRealClick(parsed, posX, posY, path, instanceId, buttonName, requireHit);
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.success = false;
                    result.error = $"Invalid parameters: {ex.Message}";
                    return result;
                }
            }

            if (space != "ui" && space != "auto")
            {
                result.success = false;
                result.error = $"space '{space}' is not yet supported. Only 'ui' is currently available.";
                return result;
            }

            switch (buttonName)
            {
                case "left": button = PointerEventData.InputButton.Left; break;
                case "right": button = PointerEventData.InputButton.Right; break;
                case "middle": button = PointerEventData.InputButton.Middle; break;
                default:
                    result.success = false;
                    result.error = $"Unknown button '{buttonName}'. Supported: left, right, middle.";
                    return result;
            }

            // ── 屏幕点：--pos 显式坐标优先，否则按目标 RectTransform 计算 ──
            Vector2 screenPos;
            GameObject? go = null;

            if (posX.HasValue && posY.HasValue)
            {
                screenPos = new Vector2(posX.Value, posY.Value);
            }
            else
            {
                go = ResolveTarget(path, instanceId, out var resolveError);
                if (go == null)
                {
                    result.success = false;
                    result.error = resolveError;
                    return result;
                }
                result.target_path = GetPath(go.transform);

                if (!TryGetScreenPoint(go, out screenPos, out var spError))
                {
                    result.success = false;
                    result.error = spError;
                    return result;
                }
            }
            result.screen_pos = new[] { screenPos.x, screenPos.y };

            // ── 射线验证 ──
            // EventSystem.current 在编辑模式下可能为 null（非 ExecuteAlways，OnEnable 不触发），
            // 回退到场景查找——这也让 click_ui 在 Editor 非 Play 状态下可用。
            // 但编辑模式下 Canvas 不驱动布局/渲染，GraphicRaycaster 无法命中——
            // 因此射线验证只在 Play 模式启用；编辑模式明确降级（raycast_validation 字段说明），
            // 绝不把"未验证"误报为 "blocked=false"。
            var eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                var systems = UnityEngine.Object.FindObjectsOfType<EventSystem>();
                if (systems.Length > 0) eventSystem = systems[0];
            }
            var raycastAvailable = eventSystem != null && Application.isPlaying;
            var ped = new PointerEventData(eventSystem) { position = screenPos, button = button };

            List<RaycastResult>? hits = null;
            if (!noRaycast)
            {
                if (raycastAvailable)
                {
                    result.raycast_validation = "ok";
                    hits = new List<RaycastResult>();
                    eventSystem!.RaycastAll(ped, hits);
                    if (hits.Count > 0)
                    {
                        result.raycast_top = hits[0].gameObject.name;
                        result.raycast_top_path = GetPath(hits[0].gameObject.transform);
                    }

                    if (go != null)
                    {
                        result.raycast_hit_target = ContainsInHierarchy(hits, go);
                        result.blocked = !result.raycast_hit_target;
                        if (result.blocked)
                        {
                            var msg = $"raycast at ({screenPos.x:F0},{screenPos.y:F0}) did not hit target " +
                                      $"(top: {result.raycast_top ?? "none"}). Target may be off-screen, inactive, or covered.";
                            if (requireHit)
                            {
                                result.success = false;
                                result.error = msg + " (--require-hit)";
                                return result;
                            }
                            result.warning = msg + " Dispatched anyway.";
                        }
                    }
                }
                else
                {
                    result.raycast_validation = eventSystem == null
                        ? "skipped: no EventSystem in scene"
                        : "skipped: edit mode (UI raycast requires play mode)";

                    if (requireHit)
                    {
                        result.success = false;
                        result.error = $"Cannot satisfy --require-hit: raycast validation unavailable ({result.raycast_validation}).";
                        return result;
                    }
                }
            }

            if (go == null)
            {
                // --pos 模式：点坐标但不指定目标 → 对射线顶部分发（依赖射线，编辑模式不可用）
                if (!raycastAvailable)
                {
                    result.success = false;
                    result.error = "--pos requires raycast, which is unavailable in edit mode or without an EventSystem. " +
                                   "Target a path/--id instead, or enter play mode.";
                    return result;
                }
                if (hits == null)
                {
                    hits = new List<RaycastResult>();
                    eventSystem!.RaycastAll(ped, hits);
                }
                if (hits.Count == 0)
                {
                    result.success = false;
                    result.error = $"No UI element at ({screenPos.x:F0},{screenPos.y:F0}).";
                    return result;
                }
                go = hits[0].gameObject;
                result.target_path = GetPath(go.transform);
            }

            // ── 事件序列分发 ──
            DispatchClickSequence(go, ped, eventSystem, result);

            result.success = true;
            return result;
        }

        /// <summary>
        /// 填充输入框文本（fill_inputfield，UISUsl.md §12，P0 单发命令）。
        ///
        /// arrange 语义：程序化赋值绕过字符校验器与长度上限（validator 在键盘事件处理里跑、
        /// characterLimit 钳制在 Append 里，setter 都不走）——测试需要"字段已有该值"的前置状态时用它；
        /// 要验证游戏对输入的处理（act，走真实逐字符路径）等输入脚本系统的 type 动词。
        ///
        /// 事件语义：text setter 触发 onValueChanged（两类输入框均有 SetTextWithoutNotify 作为
        /// 显式退出口，即为 setter 会通知的证据）；onEndEdit/onSubmit 不随赋值触发——
        /// submit=true 时补发，大量游戏在 end-edit（失焦/回车）提交值。
        /// </summary>
        public static FillInputFieldResult FillInputField(string? parametersJson)
        {
            var result = new FillInputFieldResult();

            // ── 参数解析 ──
            string? path = null;
            int? instanceId = null;
            string? value = null;
            var submit = false;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<FillInputFieldParams>(parametersJson!);
                    if (parsed != null)
                    {
                        path = parsed.path;
                        instanceId = parsed.instance_id;
                        value = parsed.value;
                        submit = parsed.submit;
                    }
                }
                catch (Exception ex)
                {
                    result.success = false;
                    result.error = $"Invalid parameters: {ex.Message}";
                    return result;
                }
            }

            if (value == null)
            {
                result.success = false;
                result.error = "value is required.";
                return result;
            }

            var go = ResolveTarget(path, instanceId, out var resolveError);
            if (go == null)
            {
                result.success = false;
                result.error = resolveError;
                return result;
            }
            result.target_path = GetPath(go.transform);

            // ── 类型探测：TMP 优先（现代工程主流，反射探测无硬依赖），legacy 兜底 ──
            var tmpType = Type.GetType("TMPro.TMP_InputField, Unity.TextMeshPro");
            Component? field = null;
            if (tmpType != null)
                field = go.GetComponent(tmpType);
            if (field == null)
                field = go.GetComponent<UnityEngine.UI.InputField>();
            if (field == null)
            {
                result.success = false;
                result.error = $"'{go.name}' has no TMP_InputField or InputField component. " +
                               "fill_inputfield targets an input field; for general UI use click_ui.";
                return result;
            }
            result.field_type = tmpType != null && field.GetType() == tmpType ? "tmp" : "legacy";
            result.value = value;

            // ── 读现值；相同值不重设（setter 对相同值早退、不触发事件） ──
            var fieldType = field.GetType();
            var textProp = fieldType.GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
            if (textProp == null || textProp.GetSetMethod() == null)
            {
                result.success = false;
                result.error = $"Field type '{fieldType.Name}' has no settable 'text' property.";
                return result;
            }

            var previous = textProp.GetValue(field) as string;
            result.previous_value = previous;

            if (previous == value)
            {
                result.value_changed = false;
                result.note = "value unchanged (identical to current text) — no events fired.";
                result.success = true;
                return result;
            }

            // ── 赋值：Editor 侧先 Undo.RecordObject（Undo 支持；setter 本身触发 onValueChanged） ──
#if UNITY_EDITOR
            UnityEditor.Undo.RecordObject(field, "fill_inputfield");
#endif
            textProp.SetValue(field, value);
            result.value_changed = true;
            result.events_fired.Add("onValueChanged");

            // ── submit：补发 onEndEdit / onSubmit（成员不存在则跳过并注明） ──
            if (submit)
            {
                foreach (var memberName in new[] { "onEndEdit", "onSubmit" })
                {
                    if (InvokeStringEvent(field, memberName, value))
                        result.events_fired.Add(memberName);
                    else
                        result.note = (result.note == null ? "" : result.note + " ") +
                                      $"{memberName} not present on {fieldType.Name}; skipped.";
                }
            }

            result.success = true;
            return result;
        }

        /// <summary>查找并调用字段/属性形式的 UnityEvent&lt;string&gt; 成员。返回是否实际调用。</summary>
        private static bool InvokeStringEvent(Component target, string memberName, string value)
        {
            var type = target.GetType();
            MemberInfo? member =
                (MemberInfo?)type.GetField(memberName, BindingFlags.Public | BindingFlags.Instance)
                ?? type.GetProperty(memberName, BindingFlags.Public | BindingFlags.Instance);
            if (member == null) return false;

            object? evt = member is FieldInfo f ? f.GetValue(target) : ((PropertyInfo)member).GetValue(target);
            if (evt is not UnityEvent<string> stringEvent) return false;

            stringEvent.Invoke(value);
            return true;
        }

        /// <summary>--real 分支：构造 UslTarget 并经调度器以注入后端执行单行 click（P2 糖化）。</summary>
        private static ClickUiResult SubmitRealClick(ClickUiParams parsed, float? posX, float? posY,
            string? path, int? instanceId, string buttonName, bool requireHit)
        {
            var target = new Usl.UslTarget();
            if (posX.HasValue && posY.HasValue)
            {
                target.HasCoord = true;
                target.X = posX.Value;
                target.Y = posY.Value;
            }
            else if (instanceId.HasValue && instanceId.Value != 0)
            {
                var byId = ResolveTarget(null, instanceId, out var idError);
                if (byId == null)
                    return new ClickUiResult { success = false, error = idError };
                target.Path = GetPath(byId.transform);
            }
            else if (!string.IsNullOrEmpty(path))
            {
                target.Path = path;
            }
            else
            {
                return new ClickUiResult { success = false, error = "--real requires a target (path / instance_id / pos)" };
            }

            var buttonIdx = buttonName switch { "right" => 1, "middle" => 2, _ => 0 };
            var quick = Usl.UslCommands.SubmitQuickClick(target, buttonIdx, requireHit);
            var quickResult = (Usl.UslCommands.RunUslResult)quick;

            var r = new ClickUiResult { backend = "injected (async)" };
            r.success = quickResult.success;
            r.error = quickResult.error;
            r.task_id = quickResult.task_id;
            if (r.success)
            {
                r.warning = quickResult.message;
                r.handlers_invoked.Add("(dispatched by input module)");
            }
            return r;
        }

        /// <summary>PointerEnter → Down → Up → Click 序列，记录实际接手的 handler。</summary>
        private static void DispatchClickSequence(GameObject go, PointerEventData ped, EventSystem? eventSystem, ClickUiResult result)
        {
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerEnterHandler) != null)
                result.handlers_invoked.Add("pointerEnter");
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerDownHandler) != null)
                result.handlers_invoked.Add("pointerDown");
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerUpHandler) != null)
                result.handlers_invoked.Add("pointerUp");
            if (ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerClickHandler) != null)
                result.handlers_invoked.Add("pointerClick");

            // NU-57：零接手 = 点击没送到任何 handler——此前 success=true + 空 handlers_invoked
            // 静默返回，agent 无法判断点没点上，对着没 wired 的物体反复重试。警告与
            // UslBackendDispatch 的 "drag delivered nowhere"（NU-132）同一诚实派发口径。
            // 追加而非覆盖：遮挡容忍路径（"Dispatched anyway"）可能已占 warning 位
            if (result.handlers_invoked.Count == 0)
            {
                var deliveredNowhere = "click delivered nowhere: no pointer handler (Button / IPointerClickHandler) " +
                                       "on the target or its parents responded. The click did nothing — wire the handler " +
                                       "(add Button or an IPointerClickHandler) or drive the handler method directly " +
                                       "via execute_code.";
                result.warning = string.IsNullOrEmpty(result.warning)
                    ? deliveredNowhere
                    : result.warning + " | " + deliveredNowhere;
            }

            // 贴近真实点击：同步选中态
            if (eventSystem != null)
                eventSystem.SetSelectedGameObject(go, ped);
        }

        /// <summary>按路径或 instance_id 解析目标 GameObject。</summary>
        private static GameObject? ResolveTarget(string? path, int? instanceId, out string? error)
        {
            error = null;

            if (instanceId.HasValue && instanceId.Value != 0)
            {
#if UNITY_EDITOR
                var obj = UnityEditor.EditorUtility.InstanceIDToObject(instanceId.Value);
                if (obj is GameObject goById) return goById;
#else
                // Runtime 无 InstanceIDToObject 公开 API：退化为全场景扫描（含 inactive）
                var all = UnityEngine.Object.FindObjectsOfType<GameObject>(true);
                foreach (var candidate in all)
                {
                    if (candidate.GetInstanceID() == instanceId.Value) return candidate;
                }
#endif
                error = $"Object not found with instance_id: {instanceId}";
                return null;
            }

            if (!string.IsNullOrEmpty(path))
            {
                // SceneAddress 统一寻址（与 get_object 等 / UIS 目标同一语义：scene: 限定、
                // DDOL、前导斜杠容忍）；交互动词要求激活——错误分类区分未找到/未激活
                GameObject? go = null;
                try
                {
                    go = SceneAddress.Resolve(path!);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return null;
                }
                if (go == null)
                {
                    error = $"Object not found at path: {path}";
                    return null;
                }
                if (!go.activeInHierarchy)
                {
                    error = $"Object found but inactive at path: {path} — interaction targets must be " +
                            "activeInHierarchy; activate it first or wait for it (input script wait-until-active)";
                    return null;
                }
                return go;
            }

            error = "path or instance_id is required (or use --pos to click a screen point)";
            return null;
        }

        /// <summary>计算 UI 元素的屏幕中心点（换算链唯一来源 UiScreenGeom，处理 Canvas 三种渲染模式）。</summary>
        private static bool TryGetScreenPoint(GameObject go, out Vector2 screenPos, out string? error)
        {
            screenPos = default;
            error = null;

            if (go.transform is not RectTransform rt)
            {
                error = $"Target '{go.name}' is not a UI element (no RectTransform). space 'world' is not yet supported.";
                return false;
            }

            if (!UiScreenGeom.TryGetUiScreenRect(rt, out _, out screenPos, out error))
                return false;

            return true;
        }

        /// <summary>射线命中列表中是否包含目标或其祖先（子物体命中视为命中目标链）。</summary>
        private static bool ContainsInHierarchy(List<RaycastResult> hits, GameObject target)
        {
            foreach (var hit in hits)
            {
                var t = hit.gameObject.transform;
                while (t != null)
                {
                    if (t.gameObject == target) return true;
                    t = t.parent;
                }
                // 目标的子孙被命中也算（如 Button 内的 Text）
                t = target.transform;
                while (t != null)
                {
                    if (t.gameObject == hit.gameObject) return true;
                    t = t.parent;
                }
            }
            return false;
        }

        private static string GetPath(Transform t)
        {
            var path = t.name;
            while (t.parent != null)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }
            return path;
        }

        #region Models

        [Serializable]
        private class ClickUiParams
        {
            public string? path;
            public int? instance_id;
            public float? x;
            public float? y;
            public string? button;
            public bool no_raycast;
            public bool require_hit;
            public bool real;
            public string? space;
        }

        [Serializable]
        private class FillInputFieldParams
        {
            public string? path;
            public int? instance_id;
            public string? value;
            public bool submit;
        }

        [Serializable]
        public class FillInputFieldResult
        {
            public bool success;
            public string? error;
            public string? target_path;
            /// <summary>"tmp"（TMP_InputField）/ "legacy"（UnityEngine.UI.InputField）。</summary>
            public string? field_type;
            public string? previous_value;
            /// <summary>实际写入的值（与请求一致，回显便于断言）。</summary>
            public string? value;
            /// <summary>false = 与原值相同，未赋值、未触发任何事件。</summary>
            public bool value_changed;
            /// <summary>实际触发的事件：onValueChanged（setter 触发）；submit 时补发的 onEndEdit/onSubmit。</summary>
            public List<string> events_fired = new();
            public string? note;
        }

        [Serializable]
        public class ClickUiResult
        {
            public bool success;
            public string? error;
            public string task_id = "";
            public string backend = "dispatch";
            public string? target_path;
            public float[]? screen_pos;
            /// <summary>"ok"（Play 模式执行了射线验证）/ "skipped: ..."（编辑模式或无 EventSystem，未验证）。</summary>
            public string? raycast_validation;
            public string? raycast_top;
            public string? raycast_top_path;
            public bool raycast_hit_target;
            public bool blocked;
            public List<string> handlers_invoked = new();
            public string? warning;
        }

        #endregion
    }
}
