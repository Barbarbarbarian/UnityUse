using System;
using UnityEditor;
using UnityEngine;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 脚本执行器设置（持久化存储）
    /// </summary>
    internal static class ExecutorSettings
    {
        #region 设置键名

        private const string KeyMaxLoopCount = "UnityUse.Executor.MaxLoopCount";
        private const string KeyMaxObjectCreateCount = "UnityUse.Executor.MaxObjectCreateCount";
        private const string KeySlowStatementThresholdMs = "UnityUse.Executor.SlowStatementThresholdMs";

        #endregion

        #region 默认值

        // 没有墙钟超时（2026-11-10 移除）：它拦不住单条长调用，却把合法批处理拦腰截断
        // （前半已生效不可回滚）；失控防线是确定性护栏（循环/调用深度/对象创建）+ 取消进度条。
        public const int DefaultMaxLoopCount = 10000;
        // 与 Runtime 侧 ExecutionContext.MaxObjectCreateCount 字面量保持同步（Control Panel 的 EditorPrefs 默认值）
        public const int DefaultMaxObjectCreateCount = 512;
        public const int DefaultSlowStatementThresholdMs = 100;

        #endregion

        #region 设置属性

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

            context.MaxLoopCount = MaxLoopCount;
            context.MaxObjectCreateCount = MaxObjectCreateCount;
            context.SlowStatementThresholdMs = SlowStatementThresholdMs;
        }

        #endregion
    }
}
