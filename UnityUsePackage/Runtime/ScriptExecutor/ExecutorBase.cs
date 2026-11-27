#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 执行器基类 - 包含共享的表达式求值和辅助方法
    /// </summary>
    public abstract partial class ExecutorBase : IExpressionVisitor<object>
    {
        /// <summary>
        /// 受保护的执行上下文
        /// </summary>
        protected ExecutionContext _context = null!;

        /// <summary>
        /// 最近一次执行的上下文（供调用方在 Execute 返回后读取运行期信息，
        /// 如 RuntimeHints——Find 落空等只有执行时才知道的提示，2026-10-12）
        /// </summary>
        public ExecutionContext? LastContext => _context;

        /// <summary>
        /// 当前执行上下文的公开访问通道。消费者：ScriptLambda（闭包捕获/生命周期闩锁）、
        /// 调试工具（debug_* 命令经 SteppableExecutor 读会话状态）。
        /// 2026-10-19：由 internal 提升并收编 SteppableExecutor 的同名隐藏属性（CS0108——
        /// 两份定义各返回同一 _context，双份只会漂移不会分叉）。
        /// </summary>
        public ExecutionContext Context => _context;

        /// <summary>
        /// 获取语句执行委托（由子类提供具体的语句执行逻辑）
        /// </summary>
        protected abstract Action<Statement> ExecuteStatementForCall { get; }

        /// <summary>
        /// 循环超限错误消息（统一模板）：脚本没有墙钟超时（2026-11-10 移除），循环护栏成了
        /// 唯一的"中途停止"路径——消息必须如实披露"到此为止的语句已生效且不回滚"，
        /// 否则 agent 会把中途停止当"未执行"盲目重跑（重复副作用）。
        /// 尾部指路（NU-105）：去哪调、怎么绕。BioMed 实测 8 次撞限，每次都靠自己摸出
        /// "换原生聚合"的路；上限是控制面板设置，脚本自己改不了（护栏成员封禁）。
        /// </summary>
        protected static string LoopLimitMessage(ExecutionContext ctx) =>
            $"Loop iteration limit exceeded ({ctx.MaxLoopCount} cumulative across all loops) — " +
            "statements executed before this point already took effect and are NOT rolled back; " +
            "verify the current state (get_object / find_objects) instead of re-running. " +
            "To fit: do bulk work with native calls instead of element-wise loops (.Count() / .Max() / .Min() / " +
            ".Sum() / .Where(...).ToList(), array .Length, mesh.triangles.Length iterate inside C# and do not " +
            "count as loop iterations), or ask the user to raise 'Max Loop Count' in Tools > NovaUnityUse > " +
            "Control Panel (Execution Limits) — scripts cannot change it.";


        #region Context Setup (Shared)

        /// <summary>
        /// 设置上下文物体（gameObject 和 transform）
        /// </summary>
        protected void SetupContextObject(string? contextObjectPath)
        {
            if (string.IsNullOrEmpty(contextObjectPath)) return;

            var contextObj = GameObject.Find(contextObjectPath);
            if (contextObj == null)
            {
                // 静默回退会让脚本带着 success 去操作"编辑器当前选中物"——错误目标比报错更糟。
                // GameObject.Find 看不见 inactive 物体,提示里说明替代寻址方式
                throw new ScriptRuntimeException(
                    $"context_object_path '{contextObjectPath}' not found. Note: GameObject.Find only sees " +
                    "ACTIVE objects — inactive ones are invisible to it (use find_objects or scene:-qualified " +
                    "paths to locate them, or address the object by instance_id). " +
                    "Refusing to silently fall back to the editor's current selection.");
            }

            _context.BuiltinVariables["gameObject"] = contextObj;
            _context.BuiltinVariables["transform"] = contextObj.transform;
        }

        /// <summary>
        /// 初始化执行上下文
        /// </summary>
        protected void InitializeContext(string? contextObjectPath)
        {
            _context = new ExecutionContext
            {
                StartTime = DateTime.Now,
                ContextObjectPath = contextObjectPath
            };

            // 应用配置回调（用于 Editor 层注入设置）
            OnContextInitialized?.Invoke(_context);

            // 先注册默认值(gameObject/transform = 编辑器选中物/Player 为 null),
            // 再应用显式 context_object_path——顺序反了的话 RegisterVariables 会把
            // 显式路径解析出的对象覆盖回选中物(--context 从未真正生效的根因)
            BuiltinFunctions.RegisterVariables(_context);
            SetupContextObject(contextObjectPath);
        }

        /// <summary>
        /// 上下文初始化回调（用于外部注入配置）
        /// </summary>
        public static Action<ExecutionContext>? OnContextInitialized;

        #endregion

        #region Exception Handling (Shared)

        /// <summary>
        /// 解包异常，获取真实的错误信息和调用栈
        /// </summary>
        protected (string message, string stackTrace) UnwrapException(Exception ex)
        {
            var message = ex.Message;
            var stackTrace = ex.StackTrace;

            // 解包 TargetInvocationException 等包装异常
            var current = ex;
            while (current.InnerException != null)
            {
                current = current.InnerException;
                // 使用内部异常的消息（更具体）
                message = current.Message;
                // 只使用内部异常的调用栈（不合并解释器内部的栈）
                if (!string.IsNullOrEmpty(current.StackTrace))
                {
                    stackTrace = current.StackTrace;
                }
            }

            // 过滤掉解释器内部的调用栈帧
            stackTrace = FilterStackTrace(stackTrace);

            return (message, stackTrace);
        }

        /// <summary>
        /// 过滤掉脚本解释器内部的调用栈帧
        /// </summary>
        protected string FilterStackTrace(string stackTrace)
        {
            if (string.IsNullOrEmpty(stackTrace)) return stackTrace;

            var lines = stackTrace.Split('\n');
            var filtered = new List<string>();

            foreach (var line in lines)
            {
                // 只过滤掉解释器内部的调用栈帧
                if (line.Contains("UnityUse.ScriptExecutor"))
                    continue;
                filtered.Add(line);
            }

            return string.Join("\n", filtered);
        }

        #endregion
    }
}
