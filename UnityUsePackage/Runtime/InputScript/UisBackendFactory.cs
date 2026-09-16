#nullable enable
using System;
using UnityEngine.EventSystems;

namespace UnityUse.InputScript
{
    /// <summary>
    /// 后端工厂 + 能力探测。注入后端在条件编译程序集（UnityUse.InputScript.Injection，
    /// define UNITYUSE_INPUTSYSTEM）里，Runtime 主程序集不能编译期引用——反射发现，
    /// 不存在则优雅退化 dispatch（能力探测如实上报，UISInputScript.md §13）。
    /// </summary>
    public static class UisBackendFactory
    {
        private const string InjectedTypeName =
            "UnityUse.InputScript.Injection.UisBackendInjected, UnityUse.InputScript.Injection";

        public static bool InjectedAvailable() => Type.GetType(InjectedTypeName) != null;

        /// <summary>
        /// 创建后端。preference：auto（默认）/ dispatch / injected（不可用时报错）。
        ///
        /// auto 启发式（2026-09-16，狗食反馈：legacy StandaloneInputModule 工程上 auto=injected
        /// 导致拖拽"发生了但 UI 看不见"）：
        /// - 脚本含键盘动词（key/tap/hold/type）→ injected（唯一能喂键盘的后端）
        /// - 否则看场景 EventSystem 的活动输入模块：InputSystemUIInputModule → injected
        ///   （真实管线，游戏轮询与 UI 事件都可见）；legacy/无模块 → dispatch（uGUI 事件直达）
        /// </summary>
        public static IUisBackend Create(string? preference, bool needsKeyboard, out string backendName, out string? error)
        {
            preference = (preference ?? "auto").ToLowerInvariant();
            var injectedAvailable = InjectedAvailable();

            if (preference is "auto" or "injected")
            {
                if (injectedAvailable && (preference == "injected" || needsKeyboard || SceneUsesInputSystemUI()))
                {
                    var type = Type.GetType(InjectedTypeName)!;
                    backendName = "injected";
                    error = null;
                    return (IUisBackend)Activator.CreateInstance(type)!;
                }
                if (preference == "injected")
                {
                    // 显式点名 injected 但不可用：拒绝（键盘动词 + 不可用的 auto 场景
                    // 落到 dispatch 选择，由命令层的动词能力检查产出替代指引后拒绝）
                    backendName = "injected";
                    error = "injected backend unavailable: project does not reference the Input System package " +
                            "(com.unity.inputsystem) — conditional assembly not compiled";
                    return null!;
                }
            }
            else if (preference != "dispatch")
            {
                backendName = preference;
                error = $"unknown backend '{preference}' (expected auto / dispatch / injected)";
                return null!;
            }

            backendName = "dispatch";
            error = null;
            return new UisBackendDispatch();
        }

        /// <summary>场景 EventSystem 的活动输入模块是否为 InputSystemUIInputModule。</summary>
        public static bool SceneUsesInputSystemUI()
        {
            foreach (var es in UnityEngine.Object.FindObjectsOfType<EventSystem>())
            {
                var active = es.currentInputModule;
                if (active != null)
                    return active.GetType().Name == "InputSystemUIInputModule";
                foreach (var mod in es.GetComponents<BaseInputModule>())
                    if (mod != null && mod.enabled && mod.GetType().Name == "InputSystemUIInputModule")
                        return true;
            }
            return false;
        }
    }
}
