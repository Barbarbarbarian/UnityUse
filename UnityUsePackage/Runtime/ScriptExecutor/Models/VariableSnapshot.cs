using System.Collections.Generic;
using System.Linq;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 变量快照
    /// </summary>
    internal class VariableSnapshot
    {
        /// <summary>
        /// 用户变量
        /// </summary>
        public Dictionary<string, object> UserVariables { get; } = new();

        /// <summary>
        /// 内置变量
        /// </summary>
        public Dictionary<string, object> BuiltinVariables { get; } = new();

        /// <summary>
        /// 创建快照
        /// </summary>
        public static VariableSnapshot Create(ExecutionContext context)
        {
            var snapshot = new VariableSnapshot();

            // 复制所有作用域中的用户变量（从内到外，后面的覆盖前面的）
            foreach (var scope in context.ScopeStack.Reverse())
            {
                foreach (var kvp in scope.Variables)
                {
                    snapshot.UserVariables[kvp.Key] = kvp.Value;
                }
            }

            // 复制内置变量
            foreach (var kvp in context.BuiltinVariables)
            {
                snapshot.BuiltinVariables[kvp.Key] = kvp.Value;
            }

            return snapshot;
        }
    }
}