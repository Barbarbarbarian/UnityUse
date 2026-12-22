#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// FindObjectsOfType / FindObjectOfType 空结果的运行期核实（NU-95；NU-91 误诊的防复发）。
    /// Unity 的 Object.FindObjectsOfType 不返回带 HideFlags.DontSave 的对象（文档行为，C# 同）。
    /// 编辑模式下程序化生成、不入场景序列化的内容常整批带该标志，于是"找场景中的对象"稳定得到
    /// 空集——原会话把它读成"UCMD 不可靠"并误报了产品缺陷。结果为空时核实一次：所查类型在已加载
    /// 场景里确有带 DontSave 的实例才追加提示——此时空集对该意图而言就是真漏报，零误报由构造保证。
    /// 排除按实例自身的 hideFlags 判定（UnitySandbox 实测，2022.3：只给组件设 DontSave 时该组件
    /// 不被返回，而其 GameObject 的 Transform 照常返回；在 GameObject 上设会传播到它的全部组件）。
    /// </summary>
    internal static partial class BuiltinFunctions
    {
        internal const string HintFindObjectsDontSave = HintCodes.FindObjectsDontSaveHidden;

        private static bool IsSceneObjectFinder(Type type, string methodName) =>
            (type == typeof(UnityEngine.Object) || type == typeof(GameObject)) &&
            (methodName == "FindObjectsOfType" || methodName == "FindObjectOfType");

        /// <summary>
        /// 诊断自身永不影响调用结果：异常只记警告，调用返回值不变（提示缺席 = 退回修复前）。
        /// </summary>
        private static void AddDontSaveHiddenHint(
            ExecutionContext context, MethodInfo method, string methodName, object[]? args, object? invokeResult)
        {
            try
            {
                var empty = invokeResult == null || (invokeResult is Array array && array.Length == 0);
                if (!empty) return;

                // 非泛型重载：实参里的 System.Type；泛型重载：已构造的 T（FindObjectOfType&lt;T&gt;() 返回
                // null 时无法从结果取类型，只能从 MethodInfo 取）
                var queried = method.IsGenericMethod
                    ? method.GetGenericArguments()[0]
                    : args?.OfType<Type>().FirstOrDefault();
                if (queried == null) return;
                if (queried != typeof(GameObject) && !typeof(Component).IsAssignableFrom(queried)) return;
                if (!context.DontSaveFindProbed.Add(queried)) return; // 每脚本每类型只核实一次

                var scenes = new List<string>();
                var count = 0;
                foreach (var instance in Resources.FindObjectsOfTypeAll(queried))
                {
                    if (instance == null || (instance.hideFlags & HideFlags.DontSave) == 0) continue;
                    var owner = instance as GameObject ?? (instance as Component)?.gameObject;
                    if (owner == null || !owner.scene.IsValid() || !owner.scene.isLoaded) continue;
                    count++;
                    var sceneName = owner.scene.name;
                    if (!scenes.Contains(sceneName)) scenes.Add(sceneName);
                }
                if (count == 0) return;

                var typeName = ScriptTypeName(queried);
                var sceneList = string.Join("', '", scenes.Take(3));
                if (scenes.Count > 3) sceneList += $" (+{scenes.Count - 3} more)";
                var returned = methodName == "FindObjectOfType" ? "null" : "an empty array";
                context.RuntimeHints.Add(new LlmHint
                {
                    code = HintFindObjectsDontSave,
                    message =
                        $"Object.{methodName} returned {returned} for '{typeName}', but {count} " +
                        $"{(count == 1 ? "instance" : "instances")} of it {(count == 1 ? "exists" : "exist")} in loaded " +
                        $"scene(s) '{sceneList}' with HideFlags.DontSave. FindObjectsOfType never returns " +
                        "objects whose own hideFlags include HideFlags.DontSave (documented Unity behavior — the same " +
                        "call in C# returns the same result); such objects are usually procedurally generated content " +
                        "that is not serialized into the scene. The empty result does not mean the scene has none.",
                    suggestion =
                        $"To reach them: use the find_objects tool (it walks the hierarchy — find_objects -t {typeName}); " +
                        $"in a script use Resources.FindObjectsOfTypeAll(typeof({typeName})) filtered by " +
                        "gameObject.scene, or walk transforms from SceneManager.GetSceneAt(i).GetRootGameObjects().",
                });
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UnityUse] DontSave check for {methodName} failed (call result unaffected): {ex.Message}");
            }
        }

        /// <summary>脚本里可写的类型名：全名不含嵌套/泛型记号时用全名，否则退回短名。</summary>
        private static string ScriptTypeName(Type type)
        {
            var fullName = type.FullName ?? "";
            return fullName.Length > 0 && fullName.IndexOfAny(new[] { '+', '`', ',' }) < 0 ? fullName : type.Name;
        }
    }
}
