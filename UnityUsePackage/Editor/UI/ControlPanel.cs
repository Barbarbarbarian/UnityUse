using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor.UI
{
    /// <summary>
    /// UnityUse 控制面板
    /// </summary>
    public class ControlPanel : EditorWindow
    {
        private const string MenuPath = "Tools/Unity Use/Control Panel";

        private Vector2 _logScrollPosition;
        private readonly List<LogEntry> _logs = new();
        private const int MaxLogEntries = 100;

        // 服务状态
        private bool _serviceRunning;
        private string _pipeName = "";
        private DateTime _lastActivityTime;

        // 设置
        private bool _enableCommunicationLogs = true;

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

            // 订阅事件
            service.OnServiceStarted += OnServiceStarted;
            service.OnServiceStopped += OnServiceStopped;
            service.OnMessageReceived += OnMessageReceived;
            service.OnMessageSent += OnMessageSent;

            AddLog("Control panel opened", LogType.Info);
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
