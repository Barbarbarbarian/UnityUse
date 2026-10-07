using System;
using UnityEditor;
using UnityEngine;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 脚本执行器设置（持久化存储）
    /// </summary>
    public static class ExecutorSettings
    {
        #region 设置键名

        private const string KeyTimeoutMs = "UnityUse.Executor.TimeoutMs";
        private const string KeyMaxLoopCount = "UnityUse.Executor.MaxLoopCount";
        private const string KeyMaxObjectCreateCount = "UnityUse.Executor.MaxObjectCreateCount";
        private const string KeySlowStatementThresholdMs = "UnityUse.Executor.SlowStatementThresholdMs";

        #endregion

        #region 默认值

        public const int DefaultTimeoutMs = 5000;
        public const int DefaultMaxLoopCount = 10000;
        // 与 Runtime 侧 ExecutionContext.MaxObjectCreateCount 字面量保持同步（Control Panel 的 EditorPrefs 默认值）
        public const int DefaultMaxObjectCreateCount = 512;
        public const int DefaultSlowStatementThresholdMs = 100;

        #endregion

        #region 设置属性

        /// <summary>
        /// 超时时间（毫秒）
        /// </summary>
        public static int TimeoutMs
        {
            get => EditorPrefs.GetInt(KeyTimeoutMs, DefaultTimeoutMs);
            set => EditorPrefs.SetInt(KeyTimeoutMs, value);
        }

        /// <summary>
        /// 最大循环次数
        /// </summary>
        public static int MaxLoopCount
        {
            get => EditorPrefs.GetInt(KeyMaxLoopCount, DefaultMaxLoopCount);
            set => EditorPrefs.SetInt(KeyMaxLoopCount, value);
        }

        /// <summary>
        /// 最大对象创建数
        /// </summary>
        public static int MaxObjectCreateCount
        {
            get => EditorPrefs.GetInt(KeyMaxObjectCreateCount, DefaultMaxObjectCreateCount);
            set => EditorPrefs.SetInt(KeyMaxObjectCreateCount, value);
        }

        /// <summary>
        /// 慢语句警告阈值（毫秒），0 表示禁用
        /// </summary>
        public static int SlowStatementThresholdMs
        {
            get => EditorPrefs.GetInt(KeySlowStatementThresholdMs, DefaultSlowStatementThresholdMs);
            set => EditorPrefs.SetInt(KeySlowStatementThresholdMs, value);
        }

        #endregion

        #region 辅助方法

        /// <summary>
        /// 重置为默认值
        /// </summary>
        public static void ResetToDefaults()
        {
            TimeoutMs = DefaultTimeoutMs;
            MaxLoopCount = DefaultMaxLoopCount;
            MaxObjectCreateCount = DefaultMaxObjectCreateCount;
            SlowStatementThresholdMs = DefaultSlowStatementThresholdMs;
        }

        /// <summary>
        /// 应用设置到执行上下文
        /// </summary>
        public static void ApplyToContext(ExecutionContext context)
        {
            if (context == null) return;

            context.TimeoutMs = TimeoutMs;
            context.MaxLoopCount = MaxLoopCount;
            context.MaxObjectCreateCount = MaxObjectCreateCount;
            context.SlowStatementThresholdMs = SlowStatementThresholdMs;
        }

        #endregion
    }
}
