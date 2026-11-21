#nullable enable
using System;

namespace UnityUse.Usl
{
    /// <summary>
    /// Runtime → Editor 的反转依赖钩子（Runtime 程序集不能引用 Editor 程序集）。
    /// Editor 宿主（UslEditorHost，[InitializeOnLoad]）在加载时订阅；Player 下恒为 null。
    /// </summary>
    internal static class UslEditorHooks
    {
        /// <summary>脚本即将提交（TrySubmit 之前）：Editor 播放态清除外来暂停——
        /// 暂停冻结 player loop 会饿死调度器（§8），上个脚本的 pause_on_finish 也靠此解除。</summary>
        public static Action? ScriptStarting;

        /// <summary>脚本提交成功后（path 与 task_id 供域重载登记）。</summary>
        public static Action<string?, string?>? ScriptStarted;

        /// <summary>脚本到达终态（快照 + pause_on_finish 意愿）。</summary>
        public static Action<UslRunSnapshot, bool>? ScriptFinished;

        /// <summary>全局上限：最大时长秒（UslSettings；null = Runtime 常量）。</summary>
        public static Func<int>? GetMaxDurationSec;

        /// <summary>录制归纳设置（面板/EditorPrefs；null = 默认值）。</summary>
        public static Func<UslGeneralizationSettings>? GetRecorderSettings;

        /// <summary>录制输出目录（相对工程根；null = 默认 InputRecordings）。</summary>
        public static Func<string?>? GetRecorderOutputDir;

        /// <summary>run_usl 的默认后端（面板/EditorPrefs；null = auto）。</summary>
        public static Func<string?>? GetDefaultBackend;

        /// <summary>全局上限：最大事件数。</summary>
        public static Func<int>? GetMaxEvents;

        /// <summary>
        /// 动作动词执行入口（2026-10 批次）：动词名 + 已解析的参数值，返回 Ok/Fail 走调度器
        /// 既有 Apply 严重度分流。Editor 宿主接线 pause_editor/stop_play/screenshot/profiler_*；
        /// Player 下恒 null（调度器按 editor-only 失败收口，`?` 可容忍）。log 不经此（UnityEngine 直达）。
        /// 参数约定（按动词校验层保证）：
        ///   pause_editor: args[0]=bool（缺省 true）
        ///   stop_play:    无参
        ///   screenshot:  args[0]=string?（输出路径，相对工程根/绝对）
        ///   profiler_record: args[0]=string?（会话 .data 路径）
        ///   profiler_stop:  无参
        /// </summary>
        public static Func<string, object?[], UslResult>? RunEditorAction;
    }
}
