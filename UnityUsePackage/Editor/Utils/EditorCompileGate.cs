#nullable enable
using System;
using System.Diagnostics;
using UnityEditor;
using UnityEditor.Compilation;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 编译沉降闸门：让"紧接着 refresh_assets 的 run_tests / scan_test"等待编译与
    /// 域重载落定后再启动，避免读到旧程序集（agent 反馈：编译完成后立即 run_tests
    /// 跑出旧程序集的用例数，需再跑一次）。
    ///
    /// 三个信号合并判断"正在沉降"：
    ///   1. EditorApplication.isCompiling / isUpdating（编译已开始）
    ///   2. CompilationPipeline.RequestScriptCompilation 已发出但编译尚未开始
    ///      （refresh_assets 的执行器在调用 RequestScriptCompilation 前打标）——
    ///      这关闭了"同一批 Tick 内 refresh 先执行、isCompiling 尚未置位、
    ///      run_tests 随即启动"的同帧竞态窗口
    ///   3. 标记老化（默认 10s）：编译请求永远不启动（无变更且管线跳过）时不无限阻塞
    ///
    /// compilationFinished 时清除标记：编译结束后要么域重载（静态量清零，闸门自然复位），
    /// 要么程序集已是最新，可以放行。
    /// </summary>
    public static class EditorCompileGate
    {
        private static readonly Stopwatch RequestAge = new();
        private static bool _requested;

        /// <summary>标记老化上限：超过后视为"请求未被管线响应"，不再阻塞等待。</summary>
        private static readonly TimeSpan RequestStaleAfter = TimeSpan.FromSeconds(10);

        /// <summary>RunWhenSettled 的等待上限。</summary>
        private static readonly TimeSpan DeferTimeout = TimeSpan.FromSeconds(120);

        static EditorCompileGate()
        {
            CompilationPipeline.compilationFinished += _ =>
            {
                // ② 生命周期测量（refresh 三段之二）：请求打标 → 编译完成的时长。
                // compilationFinished 在域重载之前触发（主线程存活，落环即持久）；
                // 仅在本包发起过编译请求时记录（worker/自动编译不带标，不记）。
                if (_requested)
                    UnityEngine.Debug.Log($"[UnityUse] script compile completed in {RequestAge.ElapsedMilliseconds}ms (compile requested)");
                _requested = false;
            };
        }

        /// <summary>在调用 CompilationPipeline.RequestScriptCompilation 之前打标。</summary>
        public static void MarkRequested()
        {
            _requested = true;
            RequestAge.Restart();
        }

        /// <summary>编译请求标记当前是否仍挂起（未被 compilationFinished 清除）。</summary>
        public static bool RequestPending => _requested;

        /// <summary>
        /// D18 停滞警报判据（2026-10-30 管线停摆事故）：编译请求已发出但管线至今未接手
        /// （未在编译/导入），且已持续至少 after。与 IsSettling 的分工：老化后的未响应请求
        /// 在 IsSettling 里已放行（防无限阻塞），这里把它作为"从未被调度"的信号暴露给
        /// RefreshStallWatchdog——注意单用此信号不构成警报（无变更的空转 refresh 同样
        /// 无人接手），看门狗会再与"源新于 dll"求合取。
        /// </summary>
        public static bool RequestUnansweredForAtLeast(TimeSpan after) =>
            _requested &&
            !EditorApplication.isCompiling &&
            !EditorApplication.isUpdating &&
            RequestAge.Elapsed >= after;

        /// <summary>编译/导入/待生效的编译请求任一存在时为 true。</summary>
        public static bool IsSettling =>
            EditorApplication.isCompiling ||
            EditorApplication.isUpdating ||
            (_requested && RequestAge.Elapsed < RequestStaleAfter);

        /// <summary>
        /// 沉降后执行 action。已沉降则同步执行；否则每帧轮询，沉降后执行；
        /// 超时（120s）后执行 onTimeout（缺省仍执行 action，尽最大努力）。
        /// 等待期间发生域重载：本静态类随域销毁，回调自然消失——
        /// 调用方（PendingActionQueue 意图）由恢复矩阵输出 abort marker 终态。
        /// </summary>
        public static void RunWhenSettled(Action action, Action? onTimeout = null)
        {
            if (!IsSettling)
            {
                action();
                return;
            }

            var waited = Stopwatch.StartNew();
            EditorApplication.CallbackFunction? tick = null;
            tick = () =>
            {
                if (IsSettling && waited.Elapsed < DeferTimeout) return;

                EditorApplication.update -= tick;
                if (IsSettling)
                {
                    UnityEngine.Debug.LogWarning(
                        "[UnityUse] deferred action waited >120s for compilation to settle; proceeding anyway");
                    (onTimeout ?? action)();
                    return;
                }

                action();
            };
            EditorApplication.update += tick;
        }
    }
}
