using System.Collections.Generic;
using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    internal static partial class BuiltinFunctions
    {
        /// <summary>
        /// Debug 静态方法拦截（DebugWrapper 退役的迁移点，2026-08）：Log/LogWarning/LogError
        /// 双写——进 Console 同时进脚本结果 output（execute_script 返回给 agent 的可见输出）。
        /// 其余成员（LogFormat/Assert/Break 等）由通用反射路径透传。
        /// </summary>
        private static object InvokeDebugMethod(ExecutionContext context, string methodName, object[] args)
        {
            // context 实参透传（Debug.Log(message, contextObj) 影响 Console 中的 ping 关联）
            var logContext = args != null && args.Length > 1 && args[1] is UnityEngine.Object ctx ? ctx : null;
            switch (methodName)
            {
                case "Log":
                    if (args.Length > 0)
                    {
                        context.AddOutput(args[0]?.ToString() ?? "null");
                    }
                    UnityEngine.Debug.Log(args.Length > 0 ? args[0] : null, logContext);
                    return null;

                case "LogWarning":
                    if (args.Length > 0)
                    {
                        context.AddOutput($"[Warning] {args[0]}");
                    }
                    UnityEngine.Debug.LogWarning(args.Length > 0 ? args[0] : null, logContext);
                    return null;

                case "LogError":
                    if (args.Length > 0)
                    {
                        context.AddOutput($"[Error] {args[0]}");
                    }
                    UnityEngine.Debug.LogError(args.Length > 0 ? args[0] : null, logContext);
                    return null;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// UnityEngine.Object 静态方法中"通用反射给不出等价行为"的特例（2026-09 拦截器瘦身，
        /// 纯转发拦截器已删除、由 FindBestMethod 统一处理）：
        /// - Destroy/DestroyImmediate：编辑器非播放模式改调 Undo.DestroyObjectImmediate 以支持撤销
        /// - Instantiate：泛型方法且脚本通常不写显式 &lt;T&gt;，通用反射空类型实参时无法实例化泛型定义
        /// 其余 Object 静态成员（含 FindObjectOfType/FindObjectsOfType，含 bool includeInactive）
        /// 由通用反射路径按实参匹配，using 消费走 MethodResolution 的既有关路径。
        /// </summary>
        private static object InvokeObjectStaticMethod(string methodName, object[] args)
        {
            switch (methodName)
            {
                case "Destroy":
                    // 参数校验（2026-10 静默审计）：无参/非 Object 实参此前静默 no-op、脚本"成功"
                    if (args == null || args.Length == 0)
                        throw new ScriptRuntimeException(
                            "Destroy requires a UnityEngine.Object argument (none given; C#: CS7036).");
                    if (args[0] == null)
                        return null;   // Destroy(null) 与 Unity 语义一致：合法 no-op
                    if (args[0] is not UnityEngine.Object obj)
                        throw new ScriptRuntimeException(
                            $"Destroy expects a UnityEngine.Object, got {args[0].GetType().Name} — " +
                            "e.g. Destroy(go.name) passes the name string; destroy the object itself. (C#: CS1503.)");

                    // Object.Destroy(obj, float t = 0)：延迟秒数透传，不再静默丢弃
                    var delay = GetFloatArg(args, 1);
#if UNITY_EDITOR
                    // 编辑器模式：使用 Undo.DestroyObjectImmediate 以支持撤销
                    if (!Application.isPlaying)
                    {
                        UnityEditor.Undo.DestroyObjectImmediate(obj);
                    }
                    else
#endif
                    {
                        UnityEngine.Object.Destroy(obj, delay);
                    }
                    return null;

                case "DestroyImmediate":
                    // 参数校验同 Destroy（2026-10 静默审计）
                    if (args == null || args.Length == 0)
                        throw new ScriptRuntimeException(
                            "DestroyImmediate requires a UnityEngine.Object argument (none given; C#: CS7036).");
                    if (args[0] == null)
                        return null;   // 与 Unity 语义一致：null 为合法 no-op
                    if (args[0] is not UnityEngine.Object objImmediate)
                        throw new ScriptRuntimeException(
                            $"DestroyImmediate expects a UnityEngine.Object, got {args[0].GetType().Name}. (C#: CS1503.)");

                    // Object.DestroyImmediate(obj, bool allowDestroyingAssets = false)：实参透传
                    var allowDestroyingAssets = args.Length > 1 && args[1] is bool allow && allow;
#if UNITY_EDITOR
                    if (!Application.isPlaying)
                    {
                        UnityEditor.Undo.DestroyObjectImmediate(objImmediate);
                    }
                    else
#endif
                    {
                        // 运行时：使用标准 DestroyImmediate
                        UnityEngine.Object.DestroyImmediate(objImmediate, allowDestroyingAssets);
                    }
                    return null;

                case "Instantiate":
                    return InstantiateOverload(args);
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// Object.Instantiate 的全部 5 个重载分发。此前只实现 1 参形式，
        /// position/rotation/parent 会被静默丢弃、实例落到原点；现按实参形态完整透传，
        /// 不匹配任何重载时返回 MethodNotHandled 走通用报错，不再静默降级。
        /// </summary>
        private static object InstantiateOverload(object[] args)
        {
            if (args != null && args.Length > 0 && args[0] is UnityEngine.Object original)
            {
                if (args.Length == 1)
                    return CreatedWithUndo(UnityEngine.Object.Instantiate(original));

                if (args.Length == 2 && args[1] is Transform parent)
                    return CreatedWithUndo(UnityEngine.Object.Instantiate(original, parent));

                if (args.Length == 3 && args[1] is Transform parentWithStays && args[2] is bool worldPositionStays)
                    return CreatedWithUndo(UnityEngine.Object.Instantiate(original, parentWithStays, worldPositionStays));

                if (args.Length == 3 && args[1] is Vector3 position && args[2] is Quaternion rotation)
                    return CreatedWithUndo(UnityEngine.Object.Instantiate(original, position, rotation));

                if (args.Length == 4 && args[1] is Vector3 positionWithParent &&
                    args[2] is Quaternion rotationWithParent && args[3] is Transform parent4)
                    return CreatedWithUndo(UnityEngine.Object.Instantiate(original, positionWithParent, rotationWithParent, parent4));
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 编辑器非播放模式下为脚本新建的实例注册撤销（Ctrl+Z 一次移除整个创建）；
        /// Play 模式与运行时直返（瞬态，无 Undo 域）。
        /// </summary>
        private static UnityEngine.Object CreatedWithUndo(UnityEngine.Object created)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.Undo.RegisterCreatedObjectUndo(created, $"Instantiate {created.name}");
#endif
            return created;
        }

        /// <summary>
        /// 取数值实参（float/double/int 均可），越界或非数值返回 0f。
        /// </summary>
        private static float GetFloatArg(object[] args, int index)
        {
            if (args == null || args.Length <= index || args[index] == null) return 0f;
            if (args[index] is float f) return f;
            if (args[index] is double d) return (float)d;
            if (args[index] is int i) return i;
            return 0f;
        }
    }
}
