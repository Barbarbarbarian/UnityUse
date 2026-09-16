#nullable enable
using UnityUse.Runtime.Models;
using UnityEngine;

namespace UnityUse.Runtime.Utils
{
    /// <summary>
    /// 屏幕几何计算的唯一来源（UISInputScript.md §9.1）。
    ///
    /// CanvasScaler/渲染模式/相机这条换算链只活在这里——click_ui、get_object 的
    /// screen_rect/screen_pos、将来的输入脚本执行器四处同源，LLM 永远不做这个换算。
    /// 坐标约定：屏幕像素，左下原点，y 向上。
    /// </summary>
    public static class UiScreenGeom
    {
        /// <summary>
        /// UI 元素（RectTransform）的屏幕矩形。世界四角 → WorldToScreenPoint → 轴对齐 min/max
        /// （旋转矩形的投影是诚实的外接矩形）。非 Overlay 画布用 worldCamera。
        /// </summary>
        public static bool TryGetUiScreenRect(RectTransform rt, out Vector4 rect, out Vector2 center, out string? error)
        {
            rect = default;
            center = default;
            error = null;

            var canvas = rt.GetComponentInParent<Canvas>();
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

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (var c in corners)
            {
                var s = RectTransformUtility.WorldToScreenPoint(cam, c);
                min = Vector2.Min(min, s);
                max = Vector2.Max(max, s);
            }

            rect = new Vector4(min.x, min.y, max.x - min.x, max.y - min.y);
            center = (min + max) * 0.5f;
            return true;
        }

        /// <summary>
        /// 3D 物体（Collider/Renderer bounds）的屏幕中心与外接矩形：包围盒八角投影。
        /// 默认 Camera.main；全部或部分角在相机背后时不给值（投影不稳定），以 note 说明。
        /// </summary>
        public static bool TryGetWorldScreenPos(GameObject go, out Vector2 center, out Vector4 rect, out Camera? camera, out string? error)
        {
            center = default;
            rect = default;

            // "不适用"信号（无边界可投影）先于环境错误（无相机）判定——空物体不算失败
            var bounds = CalculateBounds(go);
            if (!bounds.HasValue)
            {
                camera = null;
                error = "Target has no Collider or Renderer to project (3D screen_pos requires bounds).";
                return false;
            }

            camera = Camera.main;
            if (camera == null)
            {
                error = "3D screen projection failed: no camera tagged MainCamera in scene.";
                return false;
            }
            error = null;

            // 相机背后检查：bounds 中心在视口空间 z <= 0 时整体放弃
            var centerViewport = camera.WorldToViewportPoint(bounds.Value.center);
            if (centerViewport.z <= 0f)
            {
                error = $"Target is behind camera '{camera.name}'.";
                return false;
            }

            var corners = new Vector3[8];
            var b = bounds.Value;
            var i = 0;
            for (var dx = -1; dx <= 1; dx += 2)
                for (var dy = -1; dy <= 1; dy += 2)
                    for (var dz = -1; dz <= 1; dz += 2)
                        corners[i++] = new Vector3(
                            dx < 0 ? b.min.x : b.max.x,
                            dy < 0 ? b.min.y : b.max.y,
                            dz < 0 ? b.min.z : b.max.z);

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            var behindCount = 0;
            foreach (var c in corners)
            {
                var v = camera.WorldToViewportPoint(c);
                if (v.z <= 0f) { behindCount++; continue; }
                var s = new Vector2(v.x * Screen.width, v.y * Screen.height);
                min = Vector2.Min(min, s);
                max = Vector2.Max(max, s);
            }

            if (behindCount > 0)
            {
                // 部分角在背后：中心可见但外接矩形不可信——只给中心并说明
                var cv = camera.WorldToViewportPoint(b.center);
                center = new Vector2(cv.x * Screen.width, cv.y * Screen.height);
                error = $"Bounds partially behind camera '{camera.name}' ({behindCount}/8 corners); rect omitted, center only.";
                return false;
            }

            rect = new Vector4(min.x, min.y, max.x - min.x, max.y - min.y);
            center = (min + max) * 0.5f;
            return true;
        }

        /// <summary>
        /// 给 get_object 响应填充屏幕几何计算字段（Editor/Runtime 共用）。
        /// 附属信息——计算失败不改变 get_object 的成败，原因写进 screen_geometry_note。
        /// 跳过未实例化的 prefab 资产（几何无意义）。
        /// </summary>
        public static void FillScreenGeometry(GameObjectInfo info, GameObject obj)
        {
#if UNITY_EDITOR
            // prefab 资产（未实例化）的几何无意义；HideAndDontSave 的运行时对象不是资产，仍计算
            if (UnityEditor.EditorUtility.IsPersistent(obj)) return;
#else
            if (!obj.scene.IsValid()) return;
#endif

            if (obj.transform is RectTransform rt)
            {
                if (TryGetUiScreenRect(rt, out var rect, out var center, out var error))
                {
                    info.screen_pos = new[] { center.x, center.y };
                    info.screen_rect = new[] { rect.x, rect.y, rect.z, rect.w };
                    info.screen_size = new[] { Screen.width, Screen.height };
                }
                else
                {
                    info.screen_geometry_note = error;
                    return;
                }
            }
            else
            {
                if (!TryGetWorldScreenPos(obj, out var center, out _, out var cam, out var error))
                {
                    // 无 Collider/Renderer 的普通物体（层级分组节点等）不适用而非失败，静默跳过；
                    // 其余失败（无相机/相机背后）把原因记进 note
                    if (error != null && !error.StartsWith("Target has no Collider"))
                        info.screen_geometry_note = error;
                    return;
                }

                info.screen_pos = new[] { center.x, center.y };
                info.screen_size = new[] { Screen.width, Screen.height };
                if (cam != null) info.screen_camera = cam.name;
            }

#if UNITY_EDITOR
            // 编辑模式降级标注（照 raycast_validation 惯例）：Canvas 布局不驱动，值是尽力而为
            if (!UnityEngine.Application.isPlaying)
                info.screen_geometry_note = "edit mode: layout not driven, value is best-effort";
#endif
        }

        private static Bounds? CalculateBounds(GameObject go)
        {
            Bounds? bounds = null;
            var collider = go.GetComponent<Collider>();
            if (collider != null)
                bounds = collider.bounds;
            else
            {
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                {
                    bounds = bounds == null ? r.bounds : Wrap(bounds.Value, r.bounds);
                }
            }
            return bounds;
        }

        private static Bounds Wrap(Bounds a, Bounds b)
        {
            a.Encapsulate(b);
            return a;
        }
    }
}
