using System;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 类型引用（用于静态成员访问）
    /// </summary>
    internal class TypeReference
    {
        public Type Type { get; }

        public TypeReference(Type type)
        {
            Type = type;
        }

        // 兜底防御：此类流入运行时（拼接/打印）说明成员解析或访问已失败——
        // 给出带指引的文本，不再退化为裸类型名（历史上曾静默输出 "StaticMemberReference"）。
        // 执行器在 '+' 拼接处有前置检查（带精确指引的响亮错误），此处覆盖其余 ToString 消费路径。
        public override string ToString() =>
            $"[type reference: {Type.Name} — cannot be used as a value (concatenation/print). Access a member, e.g. {Type.Name}.SomeMember]";
    }
}