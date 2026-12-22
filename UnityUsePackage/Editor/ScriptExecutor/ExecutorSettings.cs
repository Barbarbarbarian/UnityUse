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
        // 键名必须保持 "UnityUse.Executor." 前缀：RuntimeTypeGuard.ThrowIfPrefsGuardrailWriteBlocked
        // 按前缀拦截脚本对护栏键的直写
        private const string KeyMaxReturnedSequenceLength = "UnityUse.Executor.MaxReturnedSequenceLength";
        // scratch 写预算（NU-182 v1）——同样必须保持 "UnityUse.Executor." 前缀（键直写嗅探）
        private const string KeyMaxScratchWriteBytes = "UnityUse.Executor.MaxScratchWriteBytes";
        private const string KeyMaxScratchWriteBytesPerScript = "UnityUse.Executor.MaxScratchWriteBytesPerScript";

        #endregion

        #region 默认值

        // 没有墙钟超时（2026-11-10 移除）：它拦不住单条长调用，却把合法批处理拦腰截断
        // （前半已生效不可回滚）；失控防线是确定性护栏（循环/调用深度/对象创建）+ 取消进度条。
        public const int DefaultMaxLoopCount = 10000;
        // 与 Runtime 侧 ExecutionContext.MaxObjectCreateCount 字面量保持同步（Control Panel 的 EditorPrefs 默认值）
        public const int DefaultMaxObjectCreateCount = 512;
        public const int DefaultSlowStatementThresholdMs = 100;
        public const int DefaultMaxReturnedSequenceLength = ExecutionContext.DefaultMaxReturnedSequenceLength;
        // 与 Runtime 侧 ExecutionContext 默认值保持同步（跨编译域无法合一，同 DefaultMaxObjectCreateCount 注）
        public const int DefaultMaxScratchWriteBytes = ExecutionContext.DefaultMaxScratchWriteBytes;
        public const int DefaultMaxScratchWriteBytesPerScript = ExecutionContext.DefaultMaxScratchWriteBytesPerScript;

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

        /// <summary>
        /// 返回值里每个序列（数组 / 列表，任意嵌套深度）的元素上限，最小 1，没有"无限"——
        /// 惰性序列的隐式实体化没有墙钟超时兜底，必须有界。护栏：脚本不得自抬（RuntimeTypeGuard）。
        /// </summary>
        public static int MaxReturnedSequenceLength
        {
            get => Math.Max(1, EditorPrefs.GetInt(KeyMaxReturnedSequenceLength, DefaultMaxReturnedSequenceLength));
            set => EditorPrefs.SetInt(KeyMaxReturnedSequenceLength, Math.Max(1, value));
        }

        /// <summary>
        /// scratch 文件写（writeText/writeBytes）的单次字节上限。护栏：脚本不得自抬
        /// （RuntimeTypeGuard 封属性写 + EditorPrefs 键前缀嗅探）。
        /// </summary>
        public static int MaxScratchWriteBytes
        {
            get => Math.Max(1, EditorPrefs.GetInt(KeyMaxScratchWriteBytes, DefaultMaxScratchWriteBytes));
            set => EditorPrefs.SetInt(KeyMaxScratchWriteBytes, Math.Max(1, value));
        }

        /// <summary>scratch 文件写的脚本累计字节上限（同上，护栏）。</summary>
        public static int MaxScratchWriteBytesPerScript
        {
            get => Math.Max(1, EditorPrefs.GetInt(KeyMaxScratchWriteBytesPerScript, DefaultMaxScratchWriteBytesPerScript));
            set => EditorPrefs.SetInt(KeyMaxScratchWriteBytesPerScript, Math.Max(1, value));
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
            MaxReturnedSequenceLength = DefaultMaxReturnedSequenceLength;
            MaxScratchWriteBytes = DefaultMaxScratchWriteBytes;
            MaxScratchWriteBytesPerScript = DefaultMaxScratchWriteBytesPerScript;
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
            context.MaxReturnedSequenceLength = MaxReturnedSequenceLength;
            context.MaxScratchWriteBytes = MaxScratchWriteBytes;
            context.MaxScratchWriteBytesPerScript = MaxScratchWriteBytesPerScript;
        }

        #endregion
    }
}
