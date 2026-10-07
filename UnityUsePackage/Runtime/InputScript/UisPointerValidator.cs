#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityUse.InputScript
{
    /// <summary>
    /// 指针目标共享验证：解析 + 射线（dispatch 与 injected 后端同一套语义，UISInputScript.md §6）。
    /// 验证分级：
    /// - 目标完全不在命中列表 → Warning（默认记录在案，! 升级失败）
    /// - 目标在列表但射线顶不是目标链 → 遮挡 Warning（真实点击只落在顶层）
    /// - 编辑模式/无 EventSystem → 跳过（环境 note；! 失败关闭）
    /// </summary>
    public static class UisPointerValidator
    {
        public readonly struct Result
        {
            public readonly bool Ok;
            public readonly GameObject? Go;          // 解析出的目标（裸坐标为 null）
            public readonly Vector2 Pos;
            public readonly string? Warning;
            public readonly string? RaycastTop;
            public readonly string? FailMsg;

            private Result(bool ok, GameObject? go, Vector2 pos, string? warning, string? raycastTop, string? failMsg)
            {
                Ok = ok; Go = go; Pos = pos; Warning = warning; RaycastTop = raycastTop; FailMsg = failMsg;
            }

            public void Deconstruct(out bool ok, out GameObject? go, out Vector2 pos,
                out string? warning, out string? raycastTop, out string? failMsg) =>
                (ok, go, pos, warning, raycastTop, failMsg) = (Ok, Go, Pos, Warning, RaycastTop, FailMsg);

            public static Result Fail(string msg) => new(false, null, default, null, null, msg);
            public static Result Pass(GameObject? go, Vector2 pos, string? warning, string? top) =>
                new(true, go, pos, warning, top, null);
        }

        /// <summary>解析 + 射线验证。事件分发对象由后端决定（dispatch 用 Go；injected 只用 Pos 做状态写入）。</summary>
        public static Result Prepare(UisTarget target, PointerEventData ped)
        {
            if (!UisTargetResolver.TryResolve(target, out var pos, out var go, out var error, out var context))
                return Result.Fail(context != null ? $"{error} ({context})" : error ?? "resolve failed");

            if (go == null)
                return Result.Pass(null, pos, null, null);   // 裸坐标：无验证对象，injected 仍可用 Pos

            ped.position = pos;

            var es = EventSystem.current;
            if (es == null)
                es = Object.FindObjectsOfType<EventSystem>().Length > 0 ? Object.FindObjectsOfType<EventSystem>()[0] : null;
            if (es == null || !Application.isPlaying)
                return Result.Pass(go, pos,
                    (es == null ? "raycast skipped: no EventSystem in scene" : "raycast skipped: edit mode") +
                    " — occlusion unverifiable here; manual play-mode behavior may differ",
                    null);

            var hits = new List<RaycastResult>();
            es.RaycastAll(ped, hits);
            var topName = hits.Count > 0 ? hits[0].gameObject.name : null;

            if (hits.Count == 0)
                return Result.Pass(go, pos,
                    $"raycast at ({pos.x:F0},{pos.y:F0}) hit nothing — target may be off-screen, hidden, " +
                    "or its Canvas lacks a GraphicRaycaster; a real user could NOT click it " +
                    "(manual behavior may differ from this scripted result)",
                    null);

            if (!HitChainContainsTarget(hits, go))
                return Result.Pass(go, pos,
                    $"raycast at ({pos.x:F0},{pos.y:F0}) did not hit target (top: {topName}); " +
                    "target may be off-screen, inactive, or covered — a real user's input would NOT " +
                    "reach it (manual behavior may differ from this scripted result)",
                    topName);

            if (!TopChainContainsTarget(hits[0].gameObject, go))
                return Result.Pass(go, pos,
                    $"target occluded (raycast top: {topName}) — a real user's click would land on " +
                    $"'{topName}', not this target (manual behavior may differ from this scripted result; " +
                    "use '!' to require a clean hit)",
                    topName);

            return Result.Pass(go, pos, null, topName);
        }

        private static bool HitChainContainsTarget(List<RaycastResult> hits, GameObject target)
        {
            foreach (var hit in hits)
            {
                var t = hit.gameObject.transform;
                while (t != null)
                {
                    if (t.gameObject == target) return true;
                    t = t.parent;
                }
                t = target.transform;
                while (t != null)
                {
                    if (t.gameObject == hit.gameObject) return true;
                    t = t.parent;
                }
            }
            return false;
        }

        /// <summary>顶部命中是否属于目标链（top 是目标、目标的祖先、或目标的子孙——如 Button 内的 Text）。</summary>
        private static bool TopChainContainsTarget(GameObject top, GameObject target)
        {
            var t = top.transform;
            while (t != null) { if (t.gameObject == target) return true; t = t.parent; }
            t = target.transform;
            while (t != null) { if (t.gameObject == top) return true; t = t.parent; }
            return false;
        }
    }
}
