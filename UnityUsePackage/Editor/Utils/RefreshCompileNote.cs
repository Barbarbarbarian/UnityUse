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
    /// 纪律：只陈述 mtime 关系事实，不猜测 agent 意图。截止线来自 CompileWindowLedger（产出/验证
    /// 当前 dll 那次构建的起点，2026-11-06）：内容相同的编辑（git checkout/touch）在下一次构建确认
    /// 前仍判 stale——披露句保留，但"stale 但刷新无效"的二号循环已由台账消除（Bee 早截断不重写
    /// dll，台账照样记下确认）。runInBackground 不进 note：RefreshAssets 无条件先退 Play 模式，
    /// play-paused 态在刷新流程中不可达（该事实由 pair/status 的 run_in_background 字段承载）。
    /// </summary>
    internal static class RefreshCompileNote
    {
        public const string StateUpToDate = "up_to_date";
        public const string StateStale = "stale";
        public const string StateNever = "never";
        public const string StateFailed = "failed";
        public const string StateUnavailable = "unavailable";

        private const int MaxFirstErrorLength = 220;
        private const int MaxRacedFiles = 20;
        private const int MaxRacedFilesInNote = 3;

        /// <summary>台账里带错误记录的程序集（composer 输入，plain 数据便于单测注入）。</summary>
        public sealed class FailedCompile
        {
            public string Assembly = "";
            public int ErrorCount;
            public string FirstError = "";
        }

        /// <summary>本轮未被编译的程序集——被上游根因（FailedCompile）阻塞（NU-56）。</summary>
        public sealed class BlockedCompile
        {
            public string Assembly = "";
            public List<string> BlockedBy = new();
        }

        /// <summary>裁决结果（Newtonsoft 物理字段名，wire snake_case 惯例，同 TestRunResultData.duration_ms）。
        /// 列表恒填原始事实（机器可读），state/note 才是头条选择。raced_* 是 stale 的子集：源文件在
        /// 产出当前 dll 的那次编译进行中被改动——dll 比文件新却不含该编辑（CompileWindowLedger）。
        /// blocked_*（NU-56）：上一轮失败、本轮因上游失败被跳过的程序集——它们的失败是历史，不是当前。</summary>
        [Serializable]
        public class ScriptCompileVerdict
        {
            public string state = "";
            public string note = "";
            public List<string> stale_assemblies = new();
            public List<string> never_assemblies = new();
            public List<string> failed_assemblies = new();
            public string first_error = "";
            public List<string> raced_assemblies = new();
            public List<string> raced_files = new();
            public List<string> blocked_assemblies = new();
            /// <summary>被跳过程序集 → 阻塞它的本轮失败根因。</summary>
            public Dictionary<string, List<string>> blocked_by = new();
            /// <summary>本次刷新真正重建了的程序集（dll 的 LastWriteTimeUtc 不早于任务起点，NU-118）。
            /// pre-state 时未知、恒为空；完成裁决里由 RefreshTaskCoordinator 填。</summary>
            public List<string> compiled_assemblies = new();
            /// <summary>NU-87：完成时仍不在编辑器编译集里的 Packages/ 包（"包名 (原因)" 条目，
            /// 采集见 PackageResolutionScan）。非空 = 本轮编译不含它们的脚本/测试程序集——
            /// 紧随的 run_tests 会缺整个测试程序集（D20 假绿），note 同步披露。</summary>
            public List<string> missing_packages = new();
        }

        /// <summary>
        /// 状态优先级：failed &gt; stale &gt; never &gt; up_to_date。失败是头条（stale 是失败的必然
        /// 推论——失败不重写 dll）；never 与 failed 可并存（首次编译即失败），note 按 failed 报。
        /// 后台诊断后缀只挂在"编译尚未发生"的两态（stale/never）——失败态编译已经跑过，与焦点无关。
        /// 失焦不是显式编译的统一闸门；提示应引导检查主循环、模态、导入/编译状态、Play 和重载锁。
        /// blocked（NU-56）：本轮因上游失败被跳过的程序集不进 failed；有下游被跳过的失败（根因）排
        /// 最前，first_error 取自它——否则 first_error 是台账字典序首项（任意历史顺序）。
        /// </summary>
        public static ScriptCompileVerdict Compose(
            List<string>? staleAssemblies,
            List<string>? neverAssemblies,
            List<FailedCompile>? failedAssemblies,
            bool editorFocused,
            string? newestDllMtime,
            bool preState = true,
            Dictionary<string, List<string>>? racedFiles = null,
            List<BlockedCompile>? blockedAssemblies = null)
        {
            staleAssemblies ??= new List<string>();
            neverAssemblies ??= new List<string>();
            failedAssemblies ??= new List<FailedCompile>();
            racedFiles ??= new Dictionary<string, List<string>>();
            blockedAssemblies ??= new List<BlockedCompile>();

            // 被阻塞者不是当前失败：调用方正常不会把它放进 failed（Status() 已分流），这里防御性剔除
            var blockedSet = new HashSet<string>(
                blockedAssemblies.Select(b => b.Assembly), StringComparer.Ordinal);
            failedAssemblies = failedAssemblies.Where(f => !blockedSet.Contains(f.Assembly)).ToList();

            // 根因优先（NU-56）：有下游被跳过的失败排最前，first_error 取自它——否则 first_error 是
            // 台账字典序首项（任意历史顺序），agent 被一个叶子失败带偏离真正的阻塞点
            var roots = new HashSet<string>(
                blockedAssemblies.SelectMany(b => b.BlockedBy), StringComparer.Ordinal);
            failedAssemblies = failedAssemblies.OrderByDescending(f => roots.Contains(f.Assembly)).ToList();

            var v = new ScriptCompileVerdict
            {
                stale_assemblies = staleAssemblies,
                never_assemblies = neverAssemblies,
                failed_assemblies = failedAssemblies.Select(f => f.Assembly).ToList(),
                blocked_assemblies = blockedAssemblies.Select(b => b.Assembly).ToList(),
                blocked_by = blockedAssemblies.ToDictionary(b => b.Assembly, b => b.BlockedBy, StringComparer.Ordinal),
                raced_assemblies = racedFiles.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                raced_files = racedFiles.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .SelectMany(kv => kv.Value).Take(MaxRacedFiles).ToList(),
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
                if (blockedAssemblies.Count > 0)
                {
                    var blockedText = string.Join("; ", blockedAssemblies.Select(b =>
                        $"{b.Assembly} (upstream {string.Join("/", b.BlockedBy)} failed)"));
                    v.note = $"last compile FAILED for: {list}. NOT compiled this round — skipped because an " +
                             $"upstream dependency failed: {blockedText}. Their earlier errors are stale: fix the " +
                             $"failed assemblies above first and do not edit the skipped ones for this. dlls were not " +
                             $"rewritten; read the errors (get_logs --level=error) and refresh again after fixing — " +
                             $"errors logged before this compile belong to earlier rounds. first: {v.first_error}";
                }
                return v;
            }

            if (staleAssemblies.Count > 0)
            {
                v.state = StateStale;
                v.note = $"{staleAssemblies.Count} assemblies have script sources newer than their last compile: " +
                         string.Join(", ", staleAssemblies);
                if (v.raced_assemblies.Count > 0)
                {
                    var shown = string.Join(", ", v.raced_files.Take(MaxRacedFilesInNote));
                    var total = racedFiles.Values.Sum(files => files.Count);
                    var more = total > MaxRacedFilesInNote ? $" +{total - MaxRacedFilesInNote} more" : "";
                    v.note += $" — RACED: {string.Join(", ", v.raced_assemblies)} had sources saved WHILE that compile " +
                              $"was running ({shown}{more}); it read the old content, so the dll lacks those edits even " +
                              "though the dll file is newer";
                }
                v.note += preState
                    ? " — compile requested as part of this refresh."
                    : v.raced_assemblies.Count > 0
                        ? " — refresh again to compile them."
                        : " — still newer after this refresh's compile: most likely saved during the compile or the " +
                          "domain reload; refresh again to compile them.";
                v.note += " (mtime-based check: a content-identical edit, e.g. git checkout/touch, also trips this " +
                          "until a compile confirms it — Bee then rebuilds to identical output without rewriting " +
                          "the dll, and the verdict clears.)";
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

        /// <summary>dll mtime 早于任务起点多少以内仍算"本次重建"：吸收文件系统时间戳粒度与时钟微调。
        /// 必须小于 RefreshTaskCoordinator 的编译后静默窗（2 s）——否则紧跟着上一次真编译的重刷会把
        /// 那次编译的 dll 算到自己头上。</summary>
        internal const int CompiledSlackSeconds = 1;
        private const int MaxCompiledInNote = 8;

        /// <summary>
        /// NU-118：哪些程序集在本次刷新里真的被重建了——dll 的 LastWriteTimeUtc 不早于任务起点即算。
        /// pre-state 对磁盘上尚未导入的新文件是盲的（新建 asmdef 时 pre 与 post 都是 up_to_date），
        /// 只看 pre/post 会把一次真编译判成空刷。dll 是否被重写不依赖 AssetDatabase 的可见性：Bee 对
        /// 相同输出早切、不重写 dll，所以真·空刷这里恒为空；新程序集的 dll 一定出现在这里。
        /// 纯函数（候选由调用方采集，headless 单测用临时文件锁定时间边界）。
        /// </summary>
        internal static List<string> CompiledSince(DateTime taskStartedUtc, IEnumerable<(string Assembly, string DllPath)> dlls)
        {
            var threshold = taskStartedUtc.ToUniversalTime();
            if (threshold.Ticks > CompiledSlackSeconds * TimeSpan.TicksPerSecond)
                threshold = threshold.AddSeconds(-CompiledSlackSeconds);
            var compiled = new List<string>();
            foreach (var (assembly, dllPath) in dlls)
            {
                try
                {
                    if (System.IO.File.Exists(dllPath) && System.IO.File.GetLastWriteTimeUtc(dllPath) >= threshold)
                        compiled.Add(assembly);
                }
                catch (Exception ex) when (
                    ex is System.IO.IOException ||
                    ex is System.UnauthorizedAccessException)
                {
                    // 单个 dll 的 IO 故障不拖垮裁决（与 SafeVerdict 的 fail-open 一致）。
                    // 只收口文件系统的现实故障集——其余异常不掩盖，让它炸出来
                    //（Refrain broad_catch 裁决，2026-11-28；File.Exists 已排除无效路径）
                }
            }
            compiled.Sort(StringComparer.Ordinal);
            return compiled;
        }

        /// <summary>
        /// up_to_date 且本次刷新确有重建时的 note（NU-118）。原文案"nothing to compile"紧跟在一次
        /// 真编译之后，读起来像编译没发生；这里改为陈述编译了什么。完整列表在 compiled_assemblies。
        /// </summary>
        public static string CompiledRefreshNote(List<string> compiledAssemblies)
        {
            var shown = string.Join(", ", compiledAssemblies.Take(MaxCompiledInNote));
            var more = compiledAssemblies.Count > MaxCompiledInNote
                ? $" +{compiledAssemblies.Count - MaxCompiledInNote} more (full list: compiled_assemblies)"
                : "";
            return $"this refresh compiled {compiledAssemblies.Count} " +
                   $"{(compiledAssemblies.Count == 1 ? "assembly" : "assemblies")}: {shown}{more} — " +
                   "no script sources remain newer than their dlls.";
        }

        private const int MaxMissingInNote = 3;

        /// <summary>
        /// NU-87：完成裁决里"包不在本轮编译集"的披露（catch-up 补刷后仍缺失时追加）。此时刷新
        /// 本身成功、state 多为 up_to_date，但被测包的整个测试程序集不在编译集——紧随的
        /// run_tests 全绿是假绿（D20）。纯函数，headless 单测锁定。
        /// </summary>
        public static string MissingPackagesNote(List<string> missingPackages)
        {
            var shown = string.Join("; ", missingPackages.Take(MaxMissingInNote));
            var more = missingPackages.Count > MaxMissingInNote
                ? $" (+{missingPackages.Count - MaxMissingInNote} more)"
                : "";
            return $"{missingPackages.Count} package(s) under Packages/ are NOT part of the editor's compile set: " +
                   $"{shown}{more} — their scripts and test assemblies are missing, so a green run_tests right now " +
                   "would not include them (full list: missing_packages). Refresh again; if this persists, check the " +
                   "package (valid package.json and asmdef) or restart the editor.";
        }

        private static string Truncate(string s)
        {
            s = (s ?? "").Replace('\n', ' ').Replace('\r', ' ');
            return s.Length <= MaxFirstErrorLength ? s : s[..MaxFirstErrorLength] + "…";
        }
    }
}
