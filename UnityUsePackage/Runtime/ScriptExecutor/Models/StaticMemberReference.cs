using System;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 静态成员引用
    /// </summary>
    internal class StaticMemberReference
    {
        public Type Type { get; }
        public string MemberName { get; }

        public StaticMemberReference(Type type, string memberName)
        {
            Type = type;
            MemberName = memberName;
        }

        // 兜底防御：此类流入运行时（拼接/打印）说明成员解析或访问已失败——
        // 给出带指引的文本，不再退化为 "StaticMemberReference"（历史上的静默字面量 bug）。
        // 执行器在 '+' 拼接处有前置检查（带精确指引的响亮错误），此处覆盖其余 ToString 消费路径。
        public override string ToString() =>
            $"[static member reference: {Type.Name}.{MemberName} — unresolved; cannot be used as a value (concatenation/print). The type may be sandboxed or not reachable through the active usings — use a different access path]";
    }
}