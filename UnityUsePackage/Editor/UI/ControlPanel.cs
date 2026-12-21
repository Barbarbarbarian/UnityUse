#nullable enable
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor.UI
{
    /// <summary>
    /// UnityUse 控制面板
    /// </summary>
    internal class ControlPanel : EditorWindow
    {
        private const string MenuPath = "Tools/UnityUse/Control Panel";

        private Vector2 _logScrollPosition;
        private readonly List<LogEntry> _logs = new();
        private const int MaxLogEntries = 100;

        // 服务状态
        private bool _serviceRunning;
        private string _pipeName = "";
        private DateTime _lastActivityTime;

        // 设置
        private bool _enableCommunicationLogs = false;

        // 执行限制设置（本地缓存）
        private int _maxLoopCount;
        private int _maxObjectCreateCount;
        private int _slowStatementThresholdMs;
        private int _maxReturnedSequenceLength;
        private int _maxScratchWriteBytes;
        private int _maxScratchWriteBytesPerScript;

        // 样式
        private GUIStyle? _statusLabelStyle;
        private GUIStyle? _logAreaStyle;

        [MenuItem(MenuPath)]
        public static void ShowWindow()
        {
            var window = GetWindow<ControlPanel>("Unity Use");
            window.minSize = new Vector2(400, 300);
            window.Show();
        }

        private void OnEnable()
        {
            var service = UnityUseService.Instance;
            _pipeName = service.PipeName;
            _serviceRunning = service.IsRunning;
            _enableCommunicationLogs = service.EnableCommunicationLogs;
            _lastActivityTime = DateTime.Now;

            // 加载执行限制设置
            LoadSettings();

            // 订阅事件
            service.OnServiceStarted += OnServiceStarted;
            service.OnServiceStopped += OnServiceStopped;
            service.OnMessageReceived += OnMessageReceived;
            service.OnMessageSent += OnMessageSent;

            AddLog("Control panel opened", LogType.Info);
        }

        private void LoadSettings()
        {
            _maxLoopCount = ExecutorSettings.MaxLoopCount;
            _maxObjectCreateCount = ExecutorSettings.MaxObjectCreateCount;
            _slowStatementThresholdMs = ExecutorSettings.SlowStatementThresholdMs;
            _maxReturnedSequenceLength = ExecutorSettings.MaxReturnedSequenceLength;
            _maxScratchWriteBytes = ExecutorSettings.MaxScratchWriteBytes;
            _maxScratchWriteBytesPerScript = ExecutorSettings.MaxScratchWriteBytesPerScript;
        }

        private void SaveSettings()
        {
            ExecutorSettings.MaxLoopCount = _maxLoopCount;
            ExecutorSettings.MaxObjectCreateCount = _maxObjectCreateCount;
            ExecutorSettings.SlowStatementThresholdMs = _slowStatementThresholdMs;
            ExecutorSettings.MaxReturnedSequenceLength = _maxReturnedSequenceLength;
            ExecutorSettings.MaxScratchWriteBytes = _maxScratchWriteBytes;
            ExecutorSettings.MaxScratchWriteBytesPerScript = _maxScratchWriteBytesPerScript;
        }

        private void OnDisable()
        {
            var service = UnityUseService.Instance;
            service.OnServiceStarted -= OnServiceStarted;
            service.OnServiceStopped -= OnServiceStopped;
            service.OnMessageReceived -= OnMessageReceived;
            service.OnMessageSent -= OnMessageSent;
        }

        private void OnGUI()
        {
            InitializeStyles();

            EditorGUILayout.Space(10);

            // 状态区域
            DrawStatusSection();

            EditorGUILayout.Space(10);

            // 执行限制设置区域
            DrawLimitsSection();

            EditorGUILayout.Space(10);

            // 日志区域
            DrawLogSection();
        }

        private void InitializeStyles()
        {
            if (_statusLabelStyle == null)
            {
                _statusLabelStyle = new GUIStyle(EditorStyles.label)
                {
                    fontSize = 12,
                    padding = new RectOffset(5, 5, 5, 5)
                };
            }

            if (_logAreaStyle == null)
            {
                _logAreaStyle = new GUIStyle(EditorStyles.textArea)
                {
                    font = EditorStyles.boldFont,
                    fontSize = 11
                };
            }
        }

        private void DrawStatusSection()
        {
            EditorGUILayout.LabelField("Service Status", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // 服务状态（无状态模式下始终运行）
            EditorGUILayout.BeginHorizontal();
            DrawStatusIndicator(_serviceRunning ? Color.green : Color.gray);
            EditorGUILayout.LabelField(_serviceRunning ? "Running" : "Stopped", _statusLabelStyle);
            EditorGUILayout.EndHorizontal();

            // 命名管道
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Named Pipe:", GUILayout.Width(95));
            EditorGUILayout.SelectableLabel(_pipeName, EditorStyles.textField, GUILayout.Height(20));
            EditorGUILayout.EndHorizontal();

            // 最近活动时间
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Last Activity:", GUILayout.Width(100));
            EditorGUILayout.LabelField(_lastActivityTime.ToString("HH:mm:ss"), _statusLabelStyle);
            EditorGUILayout.EndHorizontal();

            // 通信日志开关
            EditorGUILayout.Space(5);
            var newLogState = EditorGUILayout.ToggleLeft("Enable Comm Log", _enableCommunicationLogs, GUILayout.Width(130));
            if (newLogState != _enableCommunicationLogs)
            {
                _enableCommunicationLogs = newLogState;
                UnityUseService.Instance.EnableCommunicationLogs = _enableCommunicationLogs;
            }

            // 后台运行开关（前台 Editor 更新率偏好 + Play Mode 失焦继续）
            EditorGUILayout.Space(5);
            var newBgRun = EditorGUILayout.ToggleLeft("Allow Background Run", BackgroundRunManager.Enabled, GUILayout.Width(155));
            if (newBgRun != BackgroundRunManager.Enabled)
            {
                var applied = BackgroundRunManager.SetEnabled(newBgRun);
                if (!applied)
                    AddLog("Background run: preference saved, takes full effect after editor restart", LogType.Warning);
                else
                    AddLog(newBgRun
                        ? $"Background run enabled: foreground Editor updates are unthrottled and unpaused Play Mode keeps running unfocused; unfocused EditMode still runs at a reduced rate ({BackgroundRunManager.PlatformScopeNote})"
                        : "Background run disabled: original Interaction Mode and runInBackground restored", LogType.Success);
            }
            // 检查前台更新率偏好与 Play 后台设置是否漂移；失焦 EditMode 在任何模式下都会降频。
            var modeThrottled = BackgroundRunManager.CurrentModeId != "no_throttling";
            var playPauseRisk = !Application.runInBackground;
            if (modeThrottled || playPauseRisk)
            {
                var problems = new List<string>(2);
                if (modeThrottled)
                    problems.Add("foreground Editor updates are throttled by Interaction Mode (unfocused EditMode is throttled in every mode)");
                if (playPauseRisk)
                    problems.Add("Play Mode pauses on focus loss (profiling/automation gets frozen data)");
                EditorGUILayout.HelpBox($"Background/run-rate preferences not fully applied: {string.Join("; ", problems)}", MessageType.Warning);
            }
            EditorGUILayout.LabelField(
                $"Editor update preference: {BackgroundRunManager.CurrentModeLabel} / runInBackground={Application.runInBackground}",
                EditorStyles.miniLabel);
            EditorGUILayout.LabelField(BackgroundRunManager.PlatformScopeNote, EditorStyles.miniLabel);
            EditorGUILayout.LabelField(
                "Interaction Mode is machine-level (affects all Unity projects); No Throttling can increase foreground CPU use, and background Play also consumes CPU",
                EditorStyles.miniLabel);

            EditorGUILayout.EndVertical();
        }

        private void DrawStatusIndicator(Color color)
        {
            var rect = GUILayoutUtility.GetRect(12, 12, GUILayout.Width(12), GUILayout.Height(12));
            var center = rect.center;
            var radius = 6f;

            Handles.color = color;
            Handles.DrawSolidDisc(center, Vector3.forward, radius);
        }

        private void DrawLimitsSection()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Execution Limits", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Reset", GUILayout.Width(70)))
            {
                _maxLoopCount = ExecutorSettings.DefaultMaxLoopCount;
                _maxObjectCreateCount = ExecutorSettings.DefaultMaxObjectCreateCount;
                _slowStatementThresholdMs = ExecutorSettings.DefaultSlowStatementThresholdMs;
                _maxReturnedSequenceLength = ExecutorSettings.DefaultMaxReturnedSequenceLength;
                _maxScratchWriteBytes = ExecutorSettings.DefaultMaxScratchWriteBytes;
                _maxScratchWriteBytesPerScript = ExecutorSettings.DefaultMaxScratchWriteBytesPerScript;
                SaveSettings();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // 最大循环次数
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Max Loop Count:", GUILayout.Width(120));
            var newLoopCount = EditorGUILayout.IntField(_maxLoopCount, GUILayout.Width(80));
            if (newLoopCount != _maxLoopCount)
            {
                _maxLoopCount = Mathf.Max(100, newLoopCount);
                SaveSettings();
            }
            EditorGUILayout.EndHorizontal();

            // 最大对象创建数
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Max Object Creates:", GUILayout.Width(130));
            var newObjCount = EditorGUILayout.IntField(_maxObjectCreateCount, GUILayout.Width(80));
            if (newObjCount != _maxObjectCreateCount)
            {
                _maxObjectCreateCount = Mathf.Max(1, newObjCount);
                SaveSettings();
            }
            EditorGUILayout.EndHorizontal();

            // 慢语句警告阈值
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Slow Stmt Threshold (ms):", GUILayout.Width(150));
            var newThreshold = EditorGUILayout.IntField(_slowStatementThresholdMs, GUILayout.Width(80));
            if (newThreshold != _slowStatementThresholdMs)
            {
                _slowStatementThresholdMs = Mathf.Max(0, newThreshold);
                SaveSettings();
            }
            EditorGUILayout.LabelField("(0 = off)", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            // 返回值里每个序列（数组 / 列表）的元素上限：防止大结果撑爆 agent 上下文。
            // 超限的脚本会报错并指路分页——agent 被告知"请用户调高"，调整权在用户手里
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Max Returned Sequence:", GUILayout.Width(150));
            var newReturnedSequence = EditorGUILayout.IntField(_maxReturnedSequenceLength, GUILayout.Width(80));
            if (newReturnedSequence != _maxReturnedSequenceLength)
            {
                _maxReturnedSequenceLength = Mathf.Max(1, newReturnedSequence);
                SaveSettings();
            }
            EditorGUILayout.LabelField("(elements per array/list)", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            // scratch 文件写预算（NU-182 v1）：writeText/writeBytes 的单次/脚本累计字节上限——
            // 沙箱护栏，调整权在用户手里（脚本侧自抬会被封）
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Max Scratch Write (bytes):", GUILayout.Width(160));
            var newScratchWrite = EditorGUILayout.IntField(_maxScratchWriteBytes, GUILayout.Width(90));
            if (newScratchWrite != _maxScratchWriteBytes)
            {
                _maxScratchWriteBytes = Mathf.Max(1, newScratchWrite);
                SaveSettings();
            }
            EditorGUILayout.LabelField("(per writeText/writeBytes call)", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Max Scratch Write Per Script:", GUILayout.Width(160));
            var newScratchPerScript = EditorGUILayout.IntField(_maxScratchWriteBytesPerScript, GUILayout.Width(90));
            if (newScratchPerScript != _maxScratchWriteBytesPerScript)
            {
                _maxScratchWriteBytesPerScript = Mathf.Max(1, newScratchPerScript);
                SaveSettings();
            }
            EditorGUILayout.LabelField("(cumulative bytes)", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        private void DrawLogSection()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Comm Log", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Clear", GUILayout.Width(60)))
            {
                _logs.Clear();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginVertical(EditorStyles.textArea, GUILayout.ExpandHeight(true));

            _logScrollPosition = EditorGUILayout.BeginScrollView(_logScrollPosition, GUILayout.ExpandHeight(true));

            foreach (var log in _logs)
            {
                var color = log.Type switch
                {
                    LogType.Warning => Color.yellow,
                    LogType.Error => Color.red,
                    LogType.Success => Color.green,
                    _ => Color.white
                };

                var oldColor = GUI.color;
                GUI.color = color;
                EditorGUILayout.LabelField($"[{log.Time:HH:mm:ss}] {log.Message}", _logAreaStyle);
                GUI.color = oldColor;
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        #region 事件处理

        private void OnServiceStarted()
        {
            _serviceRunning = true;
            AddLog("Service started", LogType.Success);
            Repaint();
        }

        private void OnServiceStopped()
        {
            _serviceRunning = false;
            AddLog("Service stopped", LogType.Info);
            Repaint();
        }

        private void OnMessageReceived(string message)
        {
            if (!_enableCommunicationLogs) return;
            _lastActivityTime = DateTime.Now;
            AddLog($"Recv: {TruncateMessage(message)}", LogType.Info);
            Repaint();
        }

        private void OnMessageSent(string message)
        {
            if (!_enableCommunicationLogs) return;
            _lastActivityTime = DateTime.Now;
            AddLog($"Sent: {TruncateMessage(message)}", LogType.Info);
            Repaint();
        }

        #endregion

        private void AddLog(string message, LogType type)
        {
            _logs.Add(new LogEntry
            {
                Time = DateTime.Now,
                Message = message,
                Type = type
            });

            // 限制日志数量
            while (_logs.Count > MaxLogEntries)
            {
                _logs.RemoveAt(0);
            }

            // 滚动到底部
            _logScrollPosition.y = float.MaxValue;
        }

        private static string TruncateMessage(string message, int maxLength = 100)
        {
            if (message.Length <= maxLength) return message;
            return message.Substring(0, maxLength) + "...";
        }

        private enum LogType
        {
            Info,
            Warning,
            Error,
            Success
        }

        private class LogEntry
        {
            public DateTime Time;
            public string Message = string.Empty;
            public LogType Type;
        }
    }
}
