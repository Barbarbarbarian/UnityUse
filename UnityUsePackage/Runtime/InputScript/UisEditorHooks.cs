#nullable enable
using System;

namespace UnityUse.InputScript
{
    /// <summary>
    /// Runtime → Editor 的反转依赖钩子（Runtime 程序集不能引用 Editor 程序集）。
    /// Editor 宿主（UisEditorHost，[InitializeOnLoad]）在加载时订阅；Player 下恒为 null。
    /// </summary>
    public static class UisEditorHooks
    {
        /// <summary>脚本即将提交（TrySubmit 之前）：Editor 播放态清除外来暂停——
        /// 暂停冻结 player loop 会饿死调度器（§8），上个脚本的 pause_on_finish 也靠此解除。</summary>
        public static Action? ScriptStarting;

        /// <summary>脚本提交成功后（path 供域重载登记）。</summary>
        public static Action<string?>? ScriptStarted;

        /// <summary>脚本到达终态（快照 + pause_on_finish 意愿）。</summary>
        public static Action<UisRunSnapshot, bool>? ScriptFinished;

        /// <summary>全局上限：最大时长秒（InputScriptSettings；null = Runtime 常量）。</summary>
        public static Func<int>? GetMaxDurationSec;

        /// <summary>录制归纳设置（面板/EditorPrefs；null = 默认值）。</summary>
        public static Func<UisGeneralizationSettings>? GetRecorderSettings;

        /// <summary>录制输出目录（相对工程根；null = 默认 InputRecordings）。</summary>
        public static Func<string?>? GetRecorderOutputDir;

        /// <summary>run_input_script 的默认后端（面板/EditorPrefs；null = auto）。</summary>
        public static Func<string?>? GetDefaultBackend;

        /// <summary>全局上限：最大事件数。</summary>
        public static Func<int>? GetMaxEvents;
    }
}
