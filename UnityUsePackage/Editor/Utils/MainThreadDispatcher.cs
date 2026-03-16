using System;
using System.Collections.Concurrent;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// 主线程调度器，用于从后台线程安全地调度操作到主线程
    /// </summary>
    [InitializeOnLoad]
    public static class MainThreadDispatcher
    {
        private static readonly ConcurrentQueue<Action> _actionQueue = new();
        private static readonly int _mainThreadId;

        static MainThreadDispatcher()
        {
            _mainThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
            EditorApplication.update += ProcessQueue;
        }

        /// <summary>
        /// 检查当前是否在主线程
        /// </summary>
        public static bool IsMainThread => System.Threading.Thread.CurrentThread.ManagedThreadId == _mainThreadId;

        /// <summary>
        /// 在主线程执行操作
        /// </summary>
        public static void Dispatch(Action action)
        {
            if (IsMainThread)
            {
                action?.Invoke();
            }
            else
            {
                _actionQueue.Enqueue(action);
            }
        }

        private static void ProcessQueue()
        {
            while (_actionQueue.TryDequeue(out var action))
            {
                try
                {
                    action?.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }
    }
}