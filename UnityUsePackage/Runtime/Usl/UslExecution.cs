#nullable enable
using System;
using System.Collections.Generic;
using UnityUse.Runtime.Utils;
using UnityEngine;

namespace UnityUse.Usl
{
    /// <summary>目标：编译期保留未解析形态，执行期在 Unity 侧解析（换算链只活在一处，UISUsl.md §3.3）。</summary>
    public sealed class UslTarget
    {
        public string? Path;                    // 路径形态（单段路径以 IDENT 语义传入）
        public bool HasCoord;                   // 裸屏幕坐标形态
        public double X, Y;
        public bool HasOffset;                  // @path ±dx,±dy
        public double OffX, OffY;
        public bool Quoted;                     // 引号路径形态（"Scroll View" 等含空格名字）
    }

    /// <summary>后端操作结果：Error = 失败（严重度裁决在调度器）；Warning = 告警（遮挡/降级）；
    /// RaycastTop = 遮挡者；Detail = 信息性回执（NU-137：screenshot 的输出路径/捕获任务号），
    /// 进快照 note，不参与严重度裁决。</summary>
    public readonly struct UslResult
    {
        public readonly string? Error;
        public readonly string? Warning;
        public readonly string? RaycastTop;
        public readonly string? Detail;

        private UslResult(string? error, string? warning, string? raycastTop, string? detail)
        {
            Error = error; Warning = warning; RaycastTop = raycastTop; Detail = detail;
        }

        public static UslResult Ok(string? warning = null, string? raycastTop = null, string? detail = null)
            => new(null, warning, raycastTop, detail);
        public static UslResult Fail(string error) => new(error, null, null, null);
    }

    /// <summary>输入后端：消费时间线产生的输入事件。dispatch（ExecuteEvents）/ injected（Input System，P2）同檐。</summary>
    public interface IUslBackend
    {
        string Name { get; }
        /// <summary>dispatch 后端 P1 不支持键盘（key/tap/hold/type 需要注入，提交期即拒绝）。</summary>
        bool SupportsKeyboard { get; }

        UslResult MoveTo(UslTarget target);
        UslResult PointerDown(UslTarget target, int button);
        UslResult PointerUp(UslTarget target, int button);
        UslResult DragBegin(UslTarget target, int button);
        UslResult DragMoveTo(double screenX, double screenY);
        UslResult DragEnd();
        UslResult KeyDown(string keyName);
        UslResult KeyUp(string keyName);
        /// <summary>
        /// type 动词的单字符映射：返回键名（Unity KeyCode 风格，供 KeyDown/KeyUp 分帧驱动）+
        /// 是否需要 Shift 组合；不可映射字符返回 null（调度器按严重度裁决，提示改用 fill_inputfield）。
        /// </summary>
        string? MapTypeChar(char ch, out bool needShift);

        /// <summary>
        /// type 的文本通道：为刚按下的键补发字符事件（injected = QueueTextEvent）——真实打字中
        /// 键状态与文本事件成对出现；TMP/InputField 等 onTextInput/Input.inputString 消费者靠它收字，
        /// 只写键盘状态它们看不见。与 KeyDown 同帧调用（up 次帧）。
        /// </summary>
        UslResult TypeChar(char ch);
        /// <summary>滚轮：目标可选（null = 当前指针处）；notches = 刻度（正=向上/内容上移）。</summary>
        UslResult Scroll(UslTarget? target, int notches);

        /// <summary>退出清理不变量：释放所有按下的键/按钮（任何终态路径都调用，UISUsl.md §5.3）。</summary>
        void ReleaseAllHeld();

        int EventsDispatched { get; }
    }

    /// <summary>
    /// 目标解析：路径/坐标 → 屏幕像素（左下原点）。UI 走 UiScreenGeom；3D 走 bounds 投影。
    /// 路径经 SceneAddress 统一寻址（与 get_object/list_hierarchy 同一语义：scene: 限定
    /// 含 DDOL、前导斜杠容忍、多场景同名根逐一尝试）；解析与激活正交——交互动词要求
    /// activeInHierarchy（点不到看不见的 UI），错误分类区分"未找到"与"找到但未激活"。
    /// 解析失败的上下文救济（父节点实际子物体列表）在这里构造——修正往往就在错误信息里（§10.4）。
    /// </summary>
    public static class UslTargetResolver
    {
        public static bool TryResolve(UslTarget t, out Vector2 pos, out UnityEngine.GameObject? go,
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

            // SceneAddress 对未知 scheme（asset: 等）抛异常——转为带指引的错误返回
            GameObject? resolved;
            try
            {
                resolved = SceneAddress.Resolve(t.Path!);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            if (resolved == null)
            {
                // 上下文救济：全部前缀都在、只差最后一段时，列出父节点的实际子物体——修正往往就在错误里
                var segments = t.Path!.Split('/');
                if (segments.Length > 1)
                {
                    var parentPath = string.Join("/", segments, 0, segments.Length - 1);
                    GameObject? parent = null;
                    try { parent = SceneAddress.Resolve(parentPath); }
                    catch { /* 父路径本身带 scheme 错误时救济静默跳过，主错误已就位 */ }
                    if (parent != null)
                    {
                        var names = new List<string>();
                        foreach (Transform child in parent.transform)
                            names.Add(child.name);
                        context = $"'{segments[^1]}' not found under {parentPath}; children: [{string.Join(", ", names)}]";
                    }
                }
                error = $"target not found at path: {t.Path}";
                return false;
            }

            if (!resolved.activeInHierarchy)
            {
                error = $"target '{t.Path}' found but inactive — interaction targets must be activeInHierarchy; " +
                        "wait for it (wait-until-active) or activate it first";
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
                if (!UiScreenGeom.TryGetWorldScreenPos(resolved, out center, out _, out _, out var geomError, out _))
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
    }
}
