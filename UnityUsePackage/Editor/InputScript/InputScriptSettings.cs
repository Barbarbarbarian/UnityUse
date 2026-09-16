#nullable enable
using UnityEditor;
using UnityEngine;

namespace UnityUse.InputScript.Editor
{
    /// <summary>
    /// UIS 全局限额（仿 ExecutorSettings 的 EditorPrefs 模式，§5.4）：
    /// 调用级 timeout_sec 之外的第二层——脚本级最大时长与事件数上限（跑飞 repeat 的掐死阀）。
    /// </summary>
    public static class InputScriptSettings
    {
        private const string MaxDurationKey = "UnityUse.InputScript.MaxDurationSec";
        private const string MaxEventsKey = "UnityUse.InputScript.MaxEvents";

        private const int DefaultMaxDurationSec = 600;
        private const int DefaultMaxEvents = 10000;

        public static int MaxDurationSec
        {
            get
            {
                var v = EditorPrefs.GetInt(MaxDurationKey, DefaultMaxDurationSec);
                return v < 1 ? DefaultMaxDurationSec : v;
            }
            set => EditorPrefs.SetInt(MaxDurationKey, Mathf.Max(1, value));
        }

        public static int MaxEvents
        {
            get
            {
                var v = EditorPrefs.GetInt(MaxEventsKey, DefaultMaxEvents);
                return v < 1 ? DefaultMaxEvents : v;
            }
            set => EditorPrefs.SetInt(MaxEventsKey, Mathf.Max(1, value));
        }

        public static void ResetToDefaults()
        {
            EditorPrefs.DeleteKey(MaxDurationKey);
            EditorPrefs.DeleteKey(MaxEventsKey);
        }
    }
}
