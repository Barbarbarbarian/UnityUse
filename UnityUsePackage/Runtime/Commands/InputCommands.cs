#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.EventSystems;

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
    public static class InputCommands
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
                            result.success = false;
                            result.error = "backend 'injected' (--real) is not yet implemented. " +
                                           "Omit --real to use the dispatch backend (ExecuteEvents).";
                            return result;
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
                var go = GameObject.Find(path!);
                if (go != null) return go;
                error = $"Object not found at path: {path} (GameObject.Find 找不到 inactive 物体)";
                return null;
            }

            error = "path or instance_id is required (or use --pos to click a screen point)";
            return null;
        }

        /// <summary>计算 UI 元素的屏幕中心点（处理 Canvas 三种渲染模式）。</summary>
        private static bool TryGetScreenPoint(GameObject go, out Vector2 screenPos, out string? error)
        {
            screenPos = default;
            error = null;

            if (go.transform is not RectTransform rt)
            {
                error = $"Target '{go.name}' is not a UI element (no RectTransform). space 'world' is not yet supported.";
                return false;
            }

            var canvas = go.GetComponentInParent<Canvas>();
            Camera? cam = null;
            if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                cam = canvas.worldCamera;
                if (cam == null)
                {
                    error = $"Canvas '{canvas.name}' renderMode={canvas.renderMode} but worldCamera is null.";
                    return false;
                }
            }

            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            var center = (corners[0] + corners[2]) * 0.5f;
            screenPos = RectTransformUtility.WorldToScreenPoint(cam, center);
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
        public class ClickUiResult
        {
            public bool success;
            public string? error;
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
