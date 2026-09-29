#nullable enable
using UnityEditor;
using UnityEngine;
using UnityUse.InputScript;

namespace UnityUse.InputScript.Editor
{
    /// <summary>
    /// 录制设置（EditorPrefs 惯例，跟人走不进版本库）。边界：可调的是归纳口味与输出行为；
    /// 执行帧语义/严重度/坐标约定是契约不可调（UISInputScript.md §17）。
    /// </summary>
    public static class UisRecorderSettings
    {
        public enum AfterStopMode { Reveal, OpenScript, None }

        private const string Prefix = "UnityUse.InputRecorder.";

        // ── Generalization ──
        public static float ClickMaxDriftPx { get => Get(Prefix + "ClickMaxDriftPx", 10f); set => Set(Prefix + "ClickMaxDriftPx", value); }
        public static float TapHoldThresholdMs { get => Get(Prefix + "TapHoldThresholdMs", 300f); set => Set(Prefix + "TapHoldThresholdMs", value); }
        public static float WaitThresholdMs { get => Get(Prefix + "WaitThresholdMs", 200f); set => Set(Prefix + "WaitThresholdMs", value); }
        public static bool WaitUnitFrames { get => EditorPrefs.GetBool(Prefix + "WaitUnitFrames", false); set => EditorPrefs.SetBool(Prefix + "WaitUnitFrames", value); }

        // ── Capture ──
        public static bool RecordMouseMoves { get => EditorPrefs.GetBool(Prefix + "RecordMouseMoves", false); set => EditorPrefs.SetBool(Prefix + "RecordMouseMoves", value); }
        public static float MoveSettleMs { get => Get(Prefix + "MoveSettleMs", 400f); set => Set(Prefix + "MoveSettleMs", value); }

        // ── Output ──
        public static string OutputDir
        {
            get => EditorPrefs.GetString(Prefix + "OutputDir", UisRecorder.DefaultOutputDir);
            set => EditorPrefs.SetString(Prefix + "OutputDir", string.IsNullOrEmpty(value) ? UisRecorder.DefaultOutputDir : value);
        }
        public static AfterStopMode AfterStop { get => (AfterStopMode)EditorPrefs.GetInt(Prefix + "AfterStop", (int)AfterStopMode.Reveal); set => EditorPrefs.SetInt(Prefix + "AfterStop", (int)value); }

        // ── Execution defaults ──
        public static string DefaultBackend
        {
            get => EditorPrefs.GetString(Prefix + "DefaultBackend", "auto");
            set => EditorPrefs.SetString(Prefix + "DefaultBackend", string.IsNullOrEmpty(value) ? "auto" : value);
        }

        public static UisGeneralizationSettings ToGeneralization() => new()
        {
            ClickMaxDriftPx = ClickMaxDriftPx,
            TapHoldThresholdMs = TapHoldThresholdMs,
            WaitThresholdMs = WaitThresholdMs,
            WaitUnitFrames = WaitUnitFrames,
            RecordMouseMoves = RecordMouseMoves,
            MoveSettleMs = MoveSettleMs,
        };

        public static void ResetToDefaults()
        {
            ClickMaxDriftPx = 10f; TapHoldThresholdMs = 300f; WaitThresholdMs = 200f;
            WaitUnitFrames = false; RecordMouseMoves = false; MoveSettleMs = 400f;
            OutputDir = UisRecorder.DefaultOutputDir; AfterStop = AfterStopMode.Reveal; DefaultBackend = "auto";
        }

        private static float Get(string key, float def) => EditorPrefs.GetFloat(key, def);
        private static void Set(string key, float v) => EditorPrefs.SetFloat(key, Mathf.Max(0.01f, v));
    }
}
