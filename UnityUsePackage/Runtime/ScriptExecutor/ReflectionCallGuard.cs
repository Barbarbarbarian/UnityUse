#nullable enable
using System;
using System.Collections.Generic;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 反射调用守卫（2026-09 能力分面重构）：按"能力"而非"拼写"划界——
    /// 读侧（元数据 + GetValue）放行，写侧（SetValue）与任意方法调用（Invoke/InvokeMember）拦截。
    /// <para>
    /// 边界矩阵：
    /// - 放行：Type 的 Get*/元数据 API、FieldInfo/PropertyInfo/MethodInfo 的只读成员与 GetValue、
    ///   typeof(T)、obj.GetType()（这些与 DebugUtils.GetFieldValue 等价暴露，拦截无安全增益）
    /// - 拦截：FieldInfo/PropertyInfo.SetValue（写走指定写通道：PropUtils=Undo+持久化 /
    ///   DebugUtils=纯 C# 对象、非序列化字段、Player 端）、MethodInfo/ConstructorInfo.Invoke、
    ///   Type.InvokeMember（任意私有方法调用，编辑器稳定性风险）、Assembly.Load 系（另由
    ///   SafetyChecker 静态层拦截）
    /// </para>
    /// </summary>
    internal static class ReflectionCallGuard
    {
        /// <summary>反射对象上属于"写/调用/装载"能力的方法名——唯一被拦截的成员面。</summary>
        private static readonly HashSet<string> BlockedReflectionMembers = new HashSet<string>(StringComparer.Ordinal)
        {
            "SetValue",      // FieldInfo/PropertyInfo 写
            "Invoke",        // MethodInfo/ConstructorInfo 任意方法调用
            "InvokeMember",  // Type.InvokeMember（读写字段+调方法三合一）
            // MethodInfo→委托：把"只读元数据"变成"调用能力"——2026-10-23 实弹逃脱链的
            // 铸造点（CreateDelegate 后经直呼/传参走私调起任意方法）。真委托封禁后铸造
            // 产物虽已是惰性数据，但铸造本身无正当用途，源头即拦、报错更局部
            "CreateDelegate",
            // Assembly 装载面：静态层拦文本 `Assembly.Load`，这里拦绕行形态
            // （typeof(X).Assembly.Load(...)——Type.Assembly 属性取到的实例走运行时守卫）
            "Load", "LoadFrom", "LoadFile", "LoadModule", "UnsafeLoadFrom", "CreateInstance", "GetObject",
        };

        /// <summary>判断 target.methodName 是否落在拦截面上（写/任意调用）。</summary>
        public static bool IsBlockedReflectionCall(object? target, string methodName)
        {
            if (target == null) return false;

            // Type 实例上：InvokeMember 是唯一的写/调用入口（GetField/GetMethod 等读 API 已放行）
            if (target is Type)
            {
                return methodName == "InvokeMember";
            }

            // System.Reflection 实例（FieldInfo/PropertyInfo/MethodInfo/ConstructorInfo...）：
            // 只拦 SetValue/Invoke；Name/FieldType/GetValue 等只读面放行
            var runtimeTypeName = target.GetType().Namespace;
            if (runtimeTypeName != null &&
                runtimeTypeName.StartsWith("System.Reflection", StringComparison.Ordinal))
            {
                return BlockedReflectionMembers.Contains(methodName);
            }

            return false;
        }

        /// <summary>若是被拦截的写/调用则抛出对应文案的异常，否则什么都不做。</summary>
        public static void ThrowIfBlockedReflectionCall(object? target, string methodName, int line, int column)
        {
            if (!IsBlockedReflectionCall(target, methodName)) return;

            throw new ScriptRuntimeException(line, column, methodName == "SetValue"
                ? BuildWriteMessage()
                : BuildInvokeMessage(methodName));
        }

        /// <summary>
        /// 写文案 = 决策树：按目标与字段性质路由到正确的写入口。
        /// </summary>
        internal static string BuildWriteMessage()
        {
            return "Reflection writes are not allowed in UCMD ('SetValue'). " +
                   "Use the right channel instead:\n" +
                   "  - Unity object with serialized field (e.g. [SerializeField] private, public on a Component): " +
                   "PropUtils.SetProperty(obj, \"fieldName\", value) — Undo support and persisted via SerializedObject (Editor).\n" +
                   "  - Plain C# object, non-serialized runtime field, or Player builds: " +
                   "DebugUtils.SetFieldValue(obj, \"fieldName\", value).\n" +
                   "Tip: raw reflection writes bypass Undo and the modified-tracking pipeline — the value may look applied but " +
                   "is not persisted (the scene/asset is not marked modified, so it is lost on reload) and can be silently " +
                   "overwritten by later serialization passes or stale Inspector views; that is why they are routed through " +
                   "the supported write APIs.";
        }

        /// <summary>调用文案：任意私有方法调用不支持。</summary>
        internal static string BuildInvokeMessage(string methodName)
        {
            return $"Arbitrary method invocation via reflection is not supported in UCMD ('{methodName}'). " +
                   "Calling private/internal APIs can destabilize the editor. " +
                   "Alternatives: call public methods directly; for private serialized state use PropUtils (Editor) / DebugUtils (any object).";
        }

        #region 兼容别名（既有调用方）

        /// <summary>旧入口兼容：等价于 IsBlockedReflectionCall。</summary>
        public static bool IsReflectionCall(object? target, string methodName)
            => IsBlockedReflectionCall(target, methodName);

        #endregion
    }
}
