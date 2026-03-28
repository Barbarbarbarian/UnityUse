using System;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 类型引用（用于静态成员访问）
    /// </summary>
    public class TypeReference
    {
        public Type Type { get; }

        public TypeReference(Type type)
        {
            Type = type;
        }
    }
}