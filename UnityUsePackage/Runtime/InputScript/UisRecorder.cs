#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace UnityUse.InputScript
{
    /// <summary>
    /// 录制器单例（三入口共享：命令/热键/面板）。状态机 Idle → Recording ⇄ Paused →
    /// （Stop 保存 / Discard 丢弃 / 退出 Play 自动保存）。时钟为净捕获时钟（暂停窗口扣除）；
    /// 暂停期间捕获层不采样——暂停间隔在归纳层天然拼接（不记 wait）。
    /// 捕获组件（Input System）在 Injection 程序集，经反射创建——无包工程 Start 即报能力错误。
    /// </summary>
    public sealed class UisRecorder
    {
        private const string CaptureTypeName =
            "UnityUse.InputScript.Injection.UisRecorderCapture, UnityUse.InputScript.Injection";

        public static readonly UisRecorder Instance = new();

        public string State { get; private set; } = "idle";     // idle | recording | paused
        public UisRecorderContext Context { get; private set; } = new();
        public UisRecorderCompiler? Compiler { get; private set; }
        /// <summary>最近一次完成（保存/丢弃）的输出路径（面板 Reveal 用）。</summary>
        public string? LastOutputPath { get; private set; }

        /// <summary>最近一次动作的失败原因（面板 idle 态显示——能力错误等不再只进 console）。</summary>
        public string? LastError { get; private set; }

        private readonly Stopwatch _clock = new();
        private double _pausedAtMs;
        private GameObject? _captureHost;
        private string? _hotkeyFilterJson;

        private UisRecorder() { }

        public bool IsActive => State != "idle";
        public double NetMs => State == "idle" ? 0 : (_clock.IsRunning ? _clock.Elapsed.TotalMilliseconds : _pausedAtMs);

        /// <summary>热键组合过滤（编辑器侧从 ShortcutManager 读实际绑定后注入；空 = 无过滤）。</summary>
        public void SetHotkeyFilter(string[]? keys) => _hotkeyFilterJson = keys is { Length: > 0 }
            ? string.Join("\u0001", keys) : null;

        public bool ShouldFilterSample(string[] pressedKeys)
        {
            if (_hotkeyFilterJson == null || pressedKeys == null) return false;
            var filter = _hotkeyFilterJson.Split('\u0001');
            if (pressedKeys.Length != filter.Length) return false;
            var set = new System.Collections.Generic.HashSet<string>(pressedKeys);
            foreach (var k in filter) if (!set.Contains(k)) return false;
            return true;
        }

        /// <summary>开始录制（仅 Play 模式；Input System 捕获组件经反射创建）。</summary>
        public string? Start(UisGeneralizationSettings settings)
        {
            string? Fail(string msg) { LastError = msg; return msg; }
            if (IsActive) return Fail("recorder is already active");
            if (!Application.isPlaying)
                return Fail("recording requires play mode (game input pipeline is inactive in edit mode)");
            if (Type.GetType(CaptureTypeName) == null)
                return Fail("recording requires the Input System package (com.unity.inputsystem) — " +
                       "the capture assembly is not compiled in this project");

            var captureType = Type.GetType(CaptureTypeName)!;
            var host = new GameObject("UisRecorderCaptureHost");
            UnityEngine.Object.DontDestroyOnLoad(host);
            _captureHost = host;
            host.AddComponent(captureType);

            Context = new UisRecorderContext
            {
                RecordedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Scene = ActiveSceneName(),
                Viewport = $"{Screen.width}x{Screen.height}",
                Module = ModuleName(),
            };
            Compiler = new UisRecorderCompiler(settings, Context);
            _clock.Restart();
            State = "recording";
            LastError = null;
            Debug.Log("input_record started");
            return null;
        }

        public string? Pause()
        {
            if (State != "recording") { LastError = "not recording"; return "not recording"; }
            State = "paused";
            _clock.Stop();
            _pausedAtMs = _clock.Elapsed.TotalMilliseconds;
            Debug.Log("input_record paused");
            return null;
        }

        public string? Resume()
        {
            if (State != "paused") { LastError = "not paused"; return "not paused"; }
            State = "recording";
            _clock.Start();   // 续走：净时钟自然扣除暂停窗口
            Debug.Log("input_record resumed");
            return null;
        }

        /// <summary>结束并保存。返回 (错误, 脚本文本)；outputDir 相对工程根。</summary>
        public (string? error, string? script, string path) Stop(string outputDir, string? trailingNote = null)
        {
            if (!IsActive) return ("not active", null, "");
            var (script, _) = FinalizeCommon(trailingNote);

            var dir = ResolveDir(outputDir);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"recorded_{DateTime.Now:yyyyMMdd_HHmmss}.usl");
            File.WriteAllText(path, script);
            LastOutputPath = path;
            Debug.Log($"input_record finished path={path} actions={Compiler?.Actions.Count ?? 0} " +
                      $"frames={Context.Frames} (~{Context.NetDurationMs / 1000:F1}s)");
            return (null, script, path);
        }

        /// <summary>结束不保存（演示搞砸了扔掉）。</summary>
        public string? Discard()
        {
            if (!IsActive) return "not active";
            FinalizeCommon(null);
            Debug.Log("input_record discarded");
            return null;
        }

        /// <summary>录制中退出 Play：自动保存（录到多少存多少，注明原因）。Editor 宿主调用。</summary>
        public void NotifyExitingPlay()
        {
            if (!IsActive) return;
            // 输出目录跟面板设置（UisEditorHost 已接线）；宿主未接（Player/无编辑器）回落默认
            var dir = UisEditorHooks.GetRecorderOutputDir?.Invoke() ?? DefaultOutputDir;
            Stop(dir, "stopped by play mode exit");
        }

        /// <summary>
        /// 部分转储（不 flush 挂起状态，可周期调用）：编辑器宿主周期落盘，域重载（播放中
        /// 脚本重编译）后据此恢复——静态单例状态不跨重载，无此机制则整段录制静默丢失。
        /// 非录制态返回 null。
        /// </summary>
        public string? DumpPartial() => IsActive && Compiler != null ? Compiler.DumpPartial() : null;

        public void Accept(UisSample sample)
        {
            if (State != "recording" || Compiler == null) return;
            sample.TimeMs = NetMs;
            Compiler.Feed(sample);
        }

        private (string script, UisRecorderCompiler compiler) FinalizeCommon(string? trailingNote)
        {
            if (State == "paused") Resume();   // paused → 收尾前让时钟语义闭合（不再采样，仅状态一致）
            _clock.Stop();
            State = "idle";
            if (_captureHost != null)
            {
                UnityEngine.Object.Destroy(_captureHost);
                _captureHost = null;
            }
            var compiler = Compiler!;
            var script = compiler.Finalize(trailingNote);
            Compiler = null;
            return (script, compiler);
        }

        public const string DefaultOutputDir = "InputRecordings";

        private static string ResolveDir(string outputDir)
        {
            if (string.IsNullOrEmpty(outputDir)) outputDir = DefaultOutputDir;
            return Path.IsPathRooted(outputDir)
                ? outputDir
                : Path.Combine(Path.GetDirectoryName(Application.dataPath)!, outputDir);
        }

        private static string ActiveSceneName()
        {
            var name = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            return string.IsNullOrEmpty(name) ? "(unnamed)" : name;
        }

        private static string ModuleName()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            var module = es != null ? es.currentInputModule : null;
            return module != null ? module.GetType().Name : "none";
        }
    }
}
