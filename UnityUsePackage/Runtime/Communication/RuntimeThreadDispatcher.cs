using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// 运行时版主线程调度器（Editor + Player 一体）。
    /// Editor 模式下自动挂载到 EditorApplication.update；
    /// Player 模式下由 MonoBehaviour.Update 调用 ProcessQueue。
    /// </summary>
    public static class RuntimeThreadDispatcher
    {
        private static readonly ConcurrentQueue<Action> _queue = new ConcurrentQueue<Action>();
        private static readonly int _mainThreadId = Thread.CurrentThread.ManagedThreadId;

        /// <summary>
        /// 当前是否在主线程
        /// </summary>
        public static bool IsMainThread => Thread.CurrentThread.ManagedThreadId == _mainThreadId;

        static RuntimeThreadDispatcher()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update += ProcessEditorQueue;
#endif
        }

#if UNITY_EDITOR
        private static void ProcessEditorQueue()
        {
            ProcessQueue();
        }
#endif

        /// <summary>
        /// 在后台线程调用：将任务入队，等待主线程执行
        /// </summary>
        public static void Dispatch(Action action)
        {
            if (action == null) return;
            if (IsMainThread) { action(); return; }
            _queue.Enqueue(action);
        }

        /// <summary>
        /// 在主线程调用：排空所有待执行任务（Player 在 MonoBehaviour.Update 里调，Editor 自动挂载）
        /// </summary>
        public static void ProcessQueue(int maxPerFrame = 20)
        {
            var pending = new List<Action>();
            while (_queue.TryDequeue(out var action) && pending.Count < maxPerFrame)
            {
                pending.Add(action);
            }

            foreach (var action in pending)
            {
                try { action(); }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"[RuntimeThreadDispatcher] Task threw: {ex}");
                }
            }
        }

        /// <summary>
        /// 清空队列（停止服务时调用）
        /// </summary>
        public static void ClearQueue()
        {
            while (_queue.TryDequeue(out _)) { }
        }
    }
}
