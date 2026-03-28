using System;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 静态成员引用
    /// </summary>
    public class StaticMemberReference
    {
        public Type Type { get; }
        public string MemberName { get; }

        public StaticMemberReference(Type type, string memberName)
        {
            Type = type;
            MemberName = memberName;
        }
    }
}