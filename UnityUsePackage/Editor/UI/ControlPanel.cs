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
    public class ControlPanel : EditorWindow
    {
        private const string MenuPath = "Tools/NovaUnityUse/Control Panel";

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
        private int _timeoutMs;
        private int _maxLoopCount;
        private int _maxObjectCreateCount;
        private int _slowStatementThresholdMs;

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
            _timeoutMs = ExecutorSettings.TimeoutMs;
            _maxLoopCount = ExecutorSettings.MaxLoopCount;
            _maxObjectCreateCount = ExecutorSettings.MaxObjectCreateCount;
            _slowStatementThresholdMs = ExecutorSettings.SlowStatementThresholdMs;
        }

        private void SaveSettings()
        {
            ExecutorSettings.TimeoutMs = _timeoutMs;
            ExecutorSettings.MaxLoopCount = _maxLoopCount;
            ExecutorSettings.MaxObjectCreateCount = _maxObjectCreateCount;
            ExecutorSettings.SlowStatementThresholdMs = _slowStatementThresholdMs;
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
            EditorGUILayout.LabelField("服务状态", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // 服务状态（无状态模式下始终运行）
            EditorGUILayout.BeginHorizontal();
            DrawStatusIndicator(_serviceRunning ? Color.green : Color.gray);
            EditorGUILayout.LabelField(_serviceRunning ? "运行中" : "已停止", _statusLabelStyle);
            EditorGUILayout.EndHorizontal();

            // 命名管道
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("命名管道:", GUILayout.Width(80));
            EditorGUILayout.SelectableLabel(_pipeName, EditorStyles.textField, GUILayout.Height(20));
            EditorGUILayout.EndHorizontal();

            // 最近活动时间
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("最近活动:", GUILayout.Width(80));
            EditorGUILayout.LabelField(_lastActivityTime.ToString("HH:mm:ss"), _statusLabelStyle);
            EditorGUILayout.EndHorizontal();

            // 通信日志开关
            EditorGUILayout.Space(5);
            var newLogState = EditorGUILayout.ToggleLeft("启用通信日志", _enableCommunicationLogs, GUILayout.Width(120));
            if (newLogState != _enableCommunicationLogs)
            {
                _enableCommunicationLogs = newLogState;
                UnityUseService.Instance.EnableCommunicationLogs = _enableCommunicationLogs;
            }

            // 后台运行开关（BackgroundRunManager：编辑器失焦不节流 + Play Mode 失焦继续）
            EditorGUILayout.Space(5);
            var newBgRun = EditorGUILayout.ToggleLeft("允许后台运行", BackgroundRunManager.Enabled, GUILayout.Width(120));
            if (newBgRun != BackgroundRunManager.Enabled)
            {
                var applied = BackgroundRunManager.SetEnabled(newBgRun);
                if (!applied)
                    AddLog("后台运行: 偏好已写入，重启编辑器后完全生效", LogType.Warning);
                else
                    AddLog(newBgRun
                        ? $"后台运行已开启: 编辑器失焦不节流 + Play Mode 失焦继续运行（{BackgroundRunManager.PlatformScopeNote}）"
                        : "后台运行已关闭: 已恢复原 Interaction Mode 与 runInBackground", LogType.Success);
            }
            // 实际状态不良时的显眼警告——开关未开启，或用户在原生偏好窗口手动改掉导致漂移，都会触发；
            // 反之编辑器已被手动调成 No Throttling + runInBackground 时不误报
            var modeThrottled = BackgroundRunManager.CurrentModeId != "no_throttling";
            var playPauseRisk = !Application.runInBackground;
            if (modeThrottled || playPauseRisk)
            {
                var problems = new List<string>(2);
                if (modeThrottled)
                    problems.Add("编辑器失焦时可能无法刷新（后台命令变慢/超时）");
                if (playPauseRisk)
                    problems.Add("Play Mode 失焦即暂停（采样/自动化拿到冻结数据）");
                EditorGUILayout.HelpBox($"后台运行未生效：{string.Join("；", problems)}", MessageType.Warning);
            }
            EditorGUILayout.LabelField(
                $"编辑器刷新: {BackgroundRunManager.CurrentModeLabel} / runInBackground={Application.runInBackground}",
                EditorStyles.miniLabel);
            EditorGUILayout.LabelField(BackgroundRunManager.PlatformScopeNote, EditorStyles.miniLabel);
            EditorGUILayout.LabelField(
                "机器级设置（影响本机所有 Unity 项目）；开启时失焦的编辑器持续占用 CPU",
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
            EditorGUILayout.LabelField("脚本执行限制", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("重置默认", GUILayout.Width(70)))
            {
                _timeoutMs = ExecutorSettings.DefaultTimeoutMs;
                _maxLoopCount = ExecutorSettings.DefaultMaxLoopCount;
                _maxObjectCreateCount = ExecutorSettings.DefaultMaxObjectCreateCount;
                _slowStatementThresholdMs = ExecutorSettings.DefaultSlowStatementThresholdMs;
                SaveSettings();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // 超时时间
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("超时时间 (ms):", GUILayout.Width(120));
            var newTimeout = EditorGUILayout.IntField(_timeoutMs, GUILayout.Width(80));
            if (newTimeout != _timeoutMs)
            {
                _timeoutMs = Mathf.Max(100, newTimeout);
                SaveSettings();
            }
            EditorGUILayout.EndHorizontal();

            // 最大循环次数
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("最大循环次数:", GUILayout.Width(120));
            var newLoopCount = EditorGUILayout.IntField(_maxLoopCount, GUILayout.Width(80));
            if (newLoopCount != _maxLoopCount)
            {
                _maxLoopCount = Mathf.Max(100, newLoopCount);
                SaveSettings();
            }
            EditorGUILayout.EndHorizontal();

            // 最大对象创建数
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("最大对象创建数:", GUILayout.Width(120));
            var newObjCount = EditorGUILayout.IntField(_maxObjectCreateCount, GUILayout.Width(80));
            if (newObjCount != _maxObjectCreateCount)
            {
                _maxObjectCreateCount = Mathf.Max(1, newObjCount);
                SaveSettings();
            }
            EditorGUILayout.EndHorizontal();

            // 慢语句警告阈值
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("慢语句阈值 (ms):", GUILayout.Width(120));
            var newThreshold = EditorGUILayout.IntField(_slowStatementThresholdMs, GUILayout.Width(80));
            if (newThreshold != _slowStatementThresholdMs)
            {
                _slowStatementThresholdMs = Mathf.Max(0, newThreshold);
                SaveSettings();
            }
            EditorGUILayout.LabelField("(0=禁用)", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        private void DrawLogSection()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("通信日志", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("清空", GUILayout.Width(60)))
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
            AddLog("服务已启动", LogType.Success);
            Repaint();
        }

        private void OnServiceStopped()
        {
            _serviceRunning = false;
            AddLog("服务已停止", LogType.Info);
            Repaint();
        }

        private void OnMessageReceived(string message)
        {
            if (!_enableCommunicationLogs) return;
            _lastActivityTime = DateTime.Now;
            AddLog($"收到: {TruncateMessage(message)}", LogType.Info);
            Repaint();
        }

        private void OnMessageSent(string message)
        {
            if (!_enableCommunicationLogs) return;
            _lastActivityTime = DateTime.Now;
            AddLog($"发送: {TruncateMessage(message)}", LogType.Info);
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
