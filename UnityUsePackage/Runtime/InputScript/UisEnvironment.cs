#nullable enable
using System;
using System.Collections.Generic;
using UnityUse.Runtime.Utils;
using UnityEngine;

namespace UnityUse.InputScript
{
    /// <summary>
    /// 运行环境抽象：调度器保持纯 C#（可单测、可双宿主），时钟/激活查询/日志钩子由此提供。
    /// 时钟用 Stopwatch（编辑态/播放态/测试手动 Tick 全部确定）。
    /// </summary>
    public interface IUisEnvironment : IDisposable
    {
        double NowSeconds();
        /// <summary>目标出现 = 解析成功且激活（SceneAddress 统一寻址，scene:/DDOL 可寻址）。</summary>
        bool IsTargetActive(string path);
        bool LogContains(string filter, double sinceSeconds);
    }

    /// <summary>每次运行创建：自起点捕获 Unity 日志（Editor/Player 同一实现），用完 Dispose。</summary>
    public sealed class UisRunEnvironment : IUisEnvironment, IDisposable
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly List<(double t, string msg)> _logs = new();
        private readonly object _logLock = new();

        private UisRunEnvironment()
        {
            Application.logMessageReceived += OnLog;
        }

        public static UisRunEnvironment Create() => new();

        public void Dispose()
        {
            Application.logMessageReceived -= OnLog;
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            lock (_logLock)
            {
                _logs.Add((_clock.Elapsed.TotalSeconds, condition));
                if (_logs.Count > 2000) _logs.RemoveAt(0);   // 防跑飞（长跑脚本日志量大时丢最旧）
            }
        }

        public double NowSeconds() => _clock.Elapsed.TotalSeconds;

        public bool IsTargetActive(string path)
        {
            try
            {
                return SceneAddress.Resolve(path) is { activeInHierarchy: true };
            }
            catch
            {
                return false;   // 未知 scheme 等寻址异常：视为未出现（谓词不抛）
            }
        }

        public bool LogContains(string filter, double sinceSeconds)
        {
            lock (_logLock)
            {
                for (var i = _logs.Count - 1; i >= 0; i--)
                {
                    if (_logs[i].t < sinceSeconds) break;
                    if (_logs[i].msg.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return false;
        }
    }
}
