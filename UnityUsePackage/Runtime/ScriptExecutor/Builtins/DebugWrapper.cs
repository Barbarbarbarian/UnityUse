using UnityEngine;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// Debug 包装器
    /// </summary>
    public class DebugWrapper
    {
        private readonly ExecutionContext _context;

        public DebugWrapper(ExecutionContext context)
        {
            _context = context;
        }

        public void Log(object message)
        {
            _context.Result.output.Add(message?.ToString() ?? "null");
            UnityEngine.Debug.Log(message);
        }

        public void LogWarning(object message)
        {
            _context.Result.output.Add($"[Warning] {message}");
            UnityEngine.Debug.LogWarning(message);
        }

        public void LogError(object message)
        {
            _context.Result.output.Add($"[Error] {message}");
            UnityEngine.Debug.LogError(message);
        }
    }
}
