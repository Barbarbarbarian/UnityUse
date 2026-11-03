#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// refresh_assets 响应的脚本编译裁决组装（2026-10-31 BioMed 误判事故）：编译实际已成功
    /// （dll 02:21:06 已含修复），agent 用记忆中的墙钟时刻当新鲜度阈值判"陈旧"，盲循环 20 分钟。
    /// 关系式判定（源文件 mtime vs dll mtime）只有编辑器能可靠执行——这里在响应面把事实直接
    /// 交给 agent，掐死失败链第 1-2 环（"不知道要问什么"与"手搓错误判据"）。
    /// 纯函数（headless 单测锁定），事实采集在 SceneCommands.RefreshAssets wire handler（响应
    /// 在 Enqueue 后立即返回，实际刷新在后续 update tick——pre-state 语义恰好正确：stale 列表
    /// 就是本次刷新将要编译的程序集）。
    /// 纪律：只陈述 mtime 关系事实，不猜测 agent 意图；内容相同的编辑（git checkout/touch）也会
    /// 触发 stale——此局限必须披露在 stale 变体里（Bee 内容哈希驱动，"stale 但刷新无效"的二号
    /// 循环形态靠这句话拆弹）。runInBackground 不进 note：RefreshAssets 无条件先退 Play 模式，
    /// play-paused 态在刷新流程中不可达（该事实由 pair/status 的 run_in_background 字段承载）。
    /// </summary>
    public static class RefreshCompileNote
    {
        public const string StateUpToDate = "up_to_date";
        public const string StateStale = "stale";
        public const string StateNever = "never";
        public const string StateFailed = "failed";
        public const string StateUnavailable = "unavailable";

        private const int MaxFirstErrorLength = 220;

        /// <summary>台账里带错误记录的程序集（composer 输入，plain 数据便于单测注入）。</summary>
        public sealed class FailedCompile
        {
            public string Assembly = "";
            public int ErrorCount;
            public string FirstError = "";
        }

        /// <summary>裁决结果（Newtonsoft 物理字段名，wire snake_case 惯例，同 TestRunResultData.duration_ms）。
        /// 三个列表恒填原始事实（机器可读），state/note 才是头条选择。</summary>
        [Serializable]
        public class ScriptCompileVerdict
        {
            public string state = "";
            public string note = "";
            public List<string> stale_assemblies = new();
            public List<string> never_assemblies = new();
            public List<string> failed_assemblies = new();
            public string first_error = "";
        }

        /// <summary>
        /// 状态优先级：failed &gt; stale &gt; never &gt; up_to_date。失败是头条（stale 是失败的必然
        /// 推论——失败不重写 dll）；never 与 failed 可并存（首次编译即失败），note 按 failed 报。
        /// 后台诊断后缀只挂在"编译尚未发生"的两态（stale/never）——失败态编译已经跑过，与焦点无关。
        /// 失焦不是显式编译的统一闸门；提示应引导检查主循环、模态、导入/编译状态、Play 和重载锁。
        /// </summary>
        public static ScriptCompileVerdict Compose(
            List<string>? staleAssemblies,
            List<string>? neverAssemblies,
            List<FailedCompile>? failedAssemblies,
            bool editorFocused,
            string? newestDllMtime,
            bool preState = true)
        {
            staleAssemblies ??= new List<string>();
            neverAssemblies ??= new List<string>();
            failedAssemblies ??= new List<FailedCompile>();

            var v = new ScriptCompileVerdict
            {
                stale_assemblies = staleAssemblies,
                never_assemblies = neverAssemblies,
                failed_assemblies = failedAssemblies.Select(f => f.Assembly).ToList(),
            };

            const string backgroundDiagnostics =
                " editor is unfocused; do not assume compilation is waiting for focus. If it does not start, " +
                "check for a modal dialog or blocked main loop, import/compile activity, Play state, and assembly-reload locks.";

            if (failedAssemblies.Count > 0)
            {
                v.state = StateFailed;
                var first = failedAssemblies[0];
                v.first_error = Truncate(first.FirstError);
                var list = string.Join(", ", failedAssemblies.Select(f =>
                    f.ErrorCount > 0 ? $"{f.Assembly} ({f.ErrorCount} errors)" : f.Assembly));
                v.note = $"last compile FAILED for: {list} — dlls were not rewritten; read the errors " +
                         $"(get_logs --level=error) and refresh again after fixing. first: {v.first_error}";
                return v;
            }

            if (staleAssemblies.Count > 0)
            {
                v.state = StateStale;
                v.note = $"{staleAssemblies.Count} assemblies have script sources newer than their compiled dlls: " +
                         $"{string.Join(", ", staleAssemblies)} — compile requested as part of this refresh. " +
                         "(mtime-based check: a content-identical edit, e.g. git checkout/touch, also trips this — " +
                         "if the dlls do not change after this refresh, content was already current.)";
                if (!editorFocused) v.note += backgroundDiagnostics;
                return v;
            }

            if (neverAssemblies.Count > 0)
            {
                v.state = StateNever;
                v.note = $"no compiled dll yet for: {string.Join(", ", neverAssemblies)} — first compile pending.";
                if (!editorFocused) v.note += backgroundDiagnostics;
                return v;
            }

            v.state = StateUpToDate;
            var dllRef = string.IsNullOrEmpty(newestDllMtime) ? "" : $" (newest dll {newestDllMtime})";
            v.note = $"no imported script sources newer than the compiled dlls{dllRef} — nothing to compile " +
                     "among assets known to the compilation pipeline.";
            if (preState)
            {
                v.note += " Files created/deleted but not yet imported are invisible to this check; " +
                          "the task completion carries the post-import verdict.";
            }
            return v;
        }

        /// <summary>
        /// 刀 3（幂等 refresh 温和提示，2026-10-31 设计）：连续第 N 次 "nothing to compile" 时
        /// 追加的指针。第 2 次起、第 3 次止——第 1 次是合法探测；连两轮不理会的 agent 第 3 轮
        /// 也不会理会，再重复只产噪音（pipe-storm stop rule 同款纪律）。计数归零由调用方
        /// （RefreshTaskCoordinator）在非 up_to_date 时执行，重启清零是 SessionState 的正确语义。
        /// null = 本轮不加话。
        /// </summary>
        public static string? NoOpPointer(int consecutiveStreak)
        {
            if (consecutiveStreak < 2 || consecutiveStreak > 3) return null;
            return $" (refresh #{consecutiveStreak} in a row with nothing to compile — " +
                   "if you expected new code to compile, run status instead of re-refreshing)";
        }

        private static string Truncate(string s)
        {
            s = (s ?? "").Replace('\n', ' ').Replace('\r', ' ');
            return s.Length <= MaxFirstErrorLength ? s : s[..MaxFirstErrorLength] + "…";
        }
    }
}
