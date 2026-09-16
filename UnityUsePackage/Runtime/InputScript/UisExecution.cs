#nullable enable
using System;
using System.Collections.Generic;
using UnityUse.Runtime.Utils;
using UnityEngine;

namespace UnityUse.InputScript
{
    /// <summary>目标：编译期保留未解析形态，执行期在 Unity 侧解析（换算链只活在一处，UISInputScript.md §3.3）。</summary>
    public sealed class UisTarget
    {
        public string? Path;                    // 路径形态（单段路径以 IDENT 语义传入）
        public bool HasCoord;                   // 裸屏幕坐标形态
        public double X, Y;
        public bool HasOffset;                  // @path ±dx,±dy
        public double OffX, OffY;
    }

    /// <summary>后端操作结果：Error = 失败（严重度裁决在调度器）；Warning = 告警（遮挡/降级）；RaycastTop = 遮挡者。</summary>
    public readonly struct UisResult
    {
        public readonly string? Error;
        public readonly string? Warning;
        public readonly string? RaycastTop;

        private UisResult(string? error, string? warning, string? raycastTop)
        {
            Error = error; Warning = warning; RaycastTop = raycastTop;
        }

        public static UisResult Ok(string? warning = null, string? raycastTop = null) => new(null, warning, raycastTop);
        public static UisResult Fail(string error) => new(error, null, null);
    }

    /// <summary>输入后端：消费时间线产生的输入事件。dispatch（ExecuteEvents）/ injected（Input System，P2）同檐。</summary>
    public interface IUisBackend
    {
        string Name { get; }
        /// <summary>dispatch 后端 P1 不支持键盘（key/tap/hold/type 需要注入，提交期即拒绝）。</summary>
        bool SupportsKeyboard { get; }

        UisResult MoveTo(UisTarget target);
        UisResult PointerDown(UisTarget target, int button);
        UisResult PointerUp(UisTarget target, int button);
        UisResult DragBegin(UisTarget target, int button);
        UisResult DragMoveTo(double screenX, double screenY);
        UisResult DragEnd();
        UisResult KeyDown(string keyName);
        UisResult KeyUp(string keyName);

        /// <summary>退出清理不变量：释放所有按下的键/按钮（任何终态路径都调用，UISInputScript.md §5.3）。</summary>
        void ReleaseAllHeld();

        int EventsDispatched { get; }
    }

    /// <summary>
    /// 目标解析：路径/坐标 → 屏幕像素（左下原点）。UI 走 UiScreenGeom；3D 走 bounds 投影。
    /// 解析失败的上下文救济（父节点实际子物体列表）在这里构造——修正往往就在错误信息里（§10.4）。
    /// </summary>
    public static class UisTargetResolver
    {
        public static bool TryResolve(UisTarget t, out Vector2 pos, out UnityEngine.GameObject? go,
            out string? error, out string? context)
        {
            pos = default; go = null; error = null; context = null;

            if (t.HasCoord && t.Path == null)
            {
                pos = new Vector2((float)t.X, (float)t.Y);
                return true;
            }

            if (string.IsNullOrEmpty(t.Path))
            {
                error = "target has no path or coordinate";
                return false;
            }

            var resolved = ResolveGameObject(t.Path!, out var depthReached);
            if (resolved == null)
            {
                // 上下文救济：全部前缀都在、只差最后一段时，列出父节点的实际子物体——修正往往就在错误里
                var segments = t.Path!.Split('/');
                if (depthReached == segments.Length)
                {
                    var parentPath = string.Join("/", segments, 0, segments.Length - 1);
                    var parent = GameObject.Find(parentPath);
                    if (parent != null)
                    {
                        var names = new List<string>();
                        foreach (Transform child in parent.transform)
                            names.Add(child.name);
                        context = $"'{segments[^1]}' not found under {parentPath}; children: [{string.Join(", ", names)}]";
                    }
                }
                error = $"target not found at path: {t.Path} (GameObject.Find 找不到 inactive 物体)";
                return false;
            }

            Vector2 center;
            if (resolved.transform is RectTransform rt)
            {
                if (!UiScreenGeom.TryGetUiScreenRect(rt, out var rect, out center, out var geomError))
                {
                    error = geomError;
                    return false;
                }
            }
            else
            {
                if (!UiScreenGeom.TryGetWorldScreenPos(resolved, out center, out _, out _, out var geomError))
                {
                    error = geomError;
                    return false;
                }
            }

            if (t.HasOffset)
                center += new Vector2((float)t.OffX, (float)t.OffY);

            pos = center;
            go = resolved;
            return true;
        }

        /// <summary>逐段全路径解析（GameObject.Find 不认 inactive；失败深度用于上下文救济定位父节点）。depthReached = 失败段序号（1-based）。</summary>
        private static GameObject? ResolveGameObject(string path, out int depthReached)
        {
            var segments = path.Split('/');
            GameObject? current = null;
            for (var i = 0; i < segments.Length; i++)
            {
                var hit = GameObject.Find(string.Join("/", segments, 0, i + 1));
                if (hit == null) { depthReached = i + 1; return null; }
                current = hit;
            }
            depthReached = segments.Length;
            return current;
        }
    }
}
