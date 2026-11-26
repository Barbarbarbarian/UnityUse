#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityUse.Editor.Commands;
using UnityEngine;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 文本分析报告落盘（Editor 侧）。受众是 agent：wire JSON 有剪枝（平铺榜 top 10、
    /// 无全量表），dump 提供更全的数据（top 50 榜 + 全量 marker 聚合表），让 agent
    /// 在摘要不够定位时对文件做 grep/分段深读。人类分析直接看 Profiler 窗口即可。
    /// 格式为 token 经济性服务：不做人类向的列对齐填充。
    /// 路径沙箱：只允许项目根内；"auto" 落在 Logs/ 下按时间戳命名。
    /// 落盘失败不抛出——写回 result.dump_error，主结果照常返回。
    /// </summary>
    internal static class ProfileDumpWriter
    {
        public const string AutoKeyword = "auto";
        /// <summary>dump 平铺榜深度（比管道 JSON 的 top 10 更全）。</summary>
        public const int DumpFlatTopN = 50;

        /// <summary>
        /// 解析并校验 dump 路径。input 为 null/空/"auto" → Logs/ 时间戳自动名；
        /// 相对路径按项目根解析；任何形式解析后必须位于项目根内，否则拒绝。
        /// </summary>
        public static bool TryResolveDumpPath(string? input, out string absPath, out string? error)
        {
            absPath = "";
            error = null;
            var projectRoot = ProjectRoot();

            // 显式 input == null 前置（而非 input?.Trim()）：让流分析确认走到下方
            // input.Trim() 时非空——行为与原 null 条件调用一致（CS8602，2026-10-19）
            if (input == null || string.IsNullOrWhiteSpace(input) ||
                string.Equals(input.Trim(), AutoKeyword, StringComparison.OrdinalIgnoreCase))
            {
                absPath = Path.Combine(projectRoot, "Logs",
                    $"profile_analyze_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                return true;
            }

            string full;
            try
            {
                var trimmed = input.Trim();
                full = Path.IsPathRooted(trimmed)
                    ? Path.GetFullPath(trimmed)
                    : Path.GetFullPath(Path.Combine(projectRoot, trimmed));
            }
            catch (Exception)
            {
                error = $"invalid dump_path: {input}";
                return false;
            }

            if (!IsInsideProject(full, projectRoot))
            {
                error = $"dump_path escapes the project root (must stay inside): {input}";
                return false;
            }

            absPath = full;
            return true;
        }

        /// <summary>渲染完整文本报告（纯函数，测试直接调；对空字段安全）。</summary>
        public static string RenderReport(ProfileAnalyzeResult result)
        {
            var sb = new StringBuilder();
            sb.AppendLine("════════════════════════════════════════════════");
            sb.AppendLine(" NovaUnityUse Profile Analyze Report");
            sb.AppendLine("════════════════════════════════════════════════");
            // InvariantCulture:"HH:mm:ss" 的 ":" 是文化敏感时间分隔符(fi-FI 输出 "."),
            // 报告要可被 grep/对拍——与 i18n 批次的 locale-independence 约定一致
            sb.AppendLine($"Generated  : {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");

            if (result.capture != null)
            {
                sb.AppendLine($"Unity      : {result.capture.unity_version}   (Profiler recording: {(result.capture.is_recording ? "yes" : "no")})");
                sb.AppendLine($"Scan window: {result.capture.frames_scanned} frames  [{result.capture.first_frame} .. {result.capture.last_frame}]");
            }
            if (result.window != null)
            {
                sb.AppendLine($"Frame(ms)  : min {Fmt(result.window.min_ms)} | avg {Fmt(result.window.avg_ms)} | max {Fmt(result.window.max_ms)}");
            }
            sb.AppendLine($"Truncated  : {(result.truncated ? "yes (scan budget exhausted or buffer rolled over, stopped early)" : "no")}");

            var frames = result.worst_frames ?? new List<FrameDetail>();
            for (var i = 0; i < frames.Count; i++)
            {
                var f = frames[i];
                sb.AppendLine();
                sb.AppendLine($"──────── Worst frame #{i + 1}/{frames.Count} · frame {f.frame_index} · {Fmt(f.total_ms)}ms · gpu {Fmt(f.gpu_ms)}ms ────────");

                if (f.wait_dominant)
                {
                    sb.AppendLine($"⚠ Presentation wait dominant (wait {Fmt(f.wait_ms)}ms / {Fmt(f.wait_pct_of_frame)}%): " +
                                  "if the immediately preceding frame is the spike, the culprit is that frame (one-off CPU submission); a wait spread across the whole window is what means GPU bound.");
                }

                if (f.neighbor_frames.Count > 0)
                {
                    sb.AppendLine("■ Neighbor frames (±" + ProfilerFrameAnalyzer.NeighborRadius + " frames)");
                    sb.AppendLine("  " + string.Join("  ", f.neighbor_frames
                        .Select(n => $"{n.frame_index}:{Fmt(n.ms)}")));
                }

                if (f.user_markers.Count > 0)
                {
                    sb.AppendLine("■ User code hotspots (non-Unity/system assemblies, total desc)");
                    foreach (var m in f.user_markers)
                        sb.AppendLine($"  {m.marker} | calls {m.count} | total {Fmt(m.total_ms)}ms | self {Fmt(m.self_ms)}ms | gc {FmtBytes(m.gc_bytes)}");
                }

                if (f.render_markers.Count > 0)
                {
                    sb.AppendLine($"■ Render thread ({Fmt(f.render_thread_ms)}ms, self desc) — while the main thread sits in WaitForPresent, this is where the real work happens (texture uploads etc.)");
                    AppendFlatList(sb, f.render_markers);
                }

                if (f.frame_logs.Count > 0 || f.frame_logs_total > 0)
                {
                    sb.AppendLine($"■ Frame logs (preview {f.frame_logs.Count} / {f.frame_logs_total} total; exact join via LogEntry.frame)");
                    foreach (var log in f.frame_logs)
                    {
                        sb.AppendLine($"  [{log.level}] {log.message}");
                        if (log.stack_trace is { Length: > 0 } trace)
                        {
                            var firstLine = trace.Split('\n').FirstOrDefault(l => l.Trim().Length > 0);
                            if (firstLine != null) sb.AppendLine($"      at {firstLine.Trim()}");
                        }
                    }
                    if (f.frame_logs_total > f.frame_logs.Count)
                        sb.AppendLine($"  ...(remaining {f.frame_logs_total - f.frame_logs.Count} entries via get_logs)");
                }

                sb.AppendLine("■ Hot path (descend heaviest child first; total includes children)");
                foreach (var p in f.hot_path)
                    sb.AppendLine(
                        $"  [{p.depth}] {p.marker} | total {Fmt(p.total_ms)}ms | self {Fmt(p.self_ms)}ms | {Fmt(p.pct_of_frame)}%");

                var bySelf = (f.all_markers ?? new List<MarkerStat>())
                    .OrderByDescending(m => m.self_ms)
                    .ThenBy(m => m.marker, StringComparer.Ordinal)
                    .ToList();
                sb.AppendLine($"■ Self-Time Top {Math.Min(DumpFlatTopN, bySelf.Count)} (attribute by self first)");
                AppendFlatList(sb, bySelf.Take(DumpFlatTopN));

                var byGc = (f.all_markers ?? new List<MarkerStat>())
                    .Where(m => m.gc_bytes > 0)
                    .OrderByDescending(m => m.gc_bytes)
                    .ThenBy(m => m.marker, StringComparer.Ordinal)
                    .ToList();
                if (byGc.Count > 0)
                {
                    sb.AppendLine($"■ GC allocations Top {Math.Min(DumpFlatTopN, byGc.Count)}");
                    AppendFlatList(sb, byGc.Take(DumpFlatTopN));
                }
            }

            var all = frames.SelectMany(f => f.all_markers ?? new List<MarkerStat>())
                .GroupBy(m => m.marker, StringComparer.Ordinal)
                .Select(g => new MarkerStat
                {
                    marker = g.Key,
                    count = g.Sum(m => m.count),
                    total_ms = g.Sum(m => m.total_ms),
                    self_ms = g.Sum(m => m.self_ms),
                    gc_bytes = g.Sum(m => m.gc_bytes)
                })
                .OrderByDescending(m => m.total_ms)
                .ThenBy(m => m.marker, StringComparer.Ordinal)
                .ToList();

            sb.AppendLine();
            sb.AppendLine($"──────── Appendix: full marker aggregate table (worst frames merged, total desc, {all.Count} entries; format: marker|calls|total_ms|self_ms|gc) ────────");
            for (var i = 0; i < all.Count; i++)
            {
                var m = all[i];
                sb.AppendLine($"{i + 1}|{m.marker}|{m.count}|{Fmt(m.total_ms)}|{Fmt(m.self_ms)}|{FmtBytes(m.gc_bytes)}");
            }

            sb.AppendLine();
            sb.AppendLine("Reading guide:");
            sb.AppendLine("- total includes child time, so parent/child entries overlap; attribute \"who consumed the time\" by self first.");
            sb.AppendLine("- calls = number of samples of this marker in the frame (summed across tree positions).");
            sb.AppendLine("- When presentation wait dominates (WaitForPresent/Semaphore): the previous frame being the spike → culprit is that frame's CPU submission; wait spread across the whole window → GPU bound.");
            sb.AppendLine("- Editor data cannot be extrapolated to the device; use it for relative ranking/attribution only.");
            sb.AppendLine("- This report is for agent deep-reading: the full table can be long; prefer grep/sectioned lookup over loading it whole; for human analysis the Profiler window is more intuitive.");
            return sb.ToString();
        }

        /// <summary>落盘；成功写回 result.dump_path，失败写回 result.dump_error（不抛出）。</summary>
        public static void TryWriteDump(string input, ProfileAnalyzeResult result)
        {
            if (!TryResolveDumpPath(input, out var absPath, out var resolveError))
            {
                result.dump_error = resolveError;
                return;
            }
            try
            {
                var dir = Path.GetDirectoryName(absPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(absPath, RenderReport(result));
                result.dump_path = absPath;
            }
            catch (Exception ex)
            {
                result.dump_error = $"failed to write dump: {ex.Message}";
            }
        }

        /// <summary>项目根目录（Assets 的上级；测试断言路径沙箱用）。
        /// 唯一实现在 BuiltinFunctions.GetProjectRoot——与 IO 白名单/装载器路径校验同一工程根定义，
        /// 此前是第三份同式推导。</summary>
        public static string ProjectRoot() => UnityUse.ScriptExecutor.BuiltinFunctions.GetProjectRoot();

        private static void AppendFlatList(StringBuilder sb, IEnumerable<MarkerStat> list)
        {
            var i = 1;
            foreach (var m in list)
            {
                sb.AppendLine($"{i}|{m.marker}|calls {m.count}|self {Fmt(m.self_ms)}ms|total {Fmt(m.total_ms)}ms|gc {FmtBytes(m.gc_bytes)}");
                i++;
            }
        }

        private static bool IsInsideProject(string path, string root)
        {
            var normPath = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var normRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(normPath, normRoot, StringComparison.OrdinalIgnoreCase)
                || normPath.StartsWith(normRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static string Fmt(double v)
        {
            return v.ToString("0.0##", CultureInfo.InvariantCulture);
        }

        private static string FmtBytes(double bytes)
        {
            if (bytes >= 1024 * 1024) return (bytes / 1024 / 1024).ToString("0.0#", CultureInfo.InvariantCulture) + " MB";
            if (bytes >= 1024) return (bytes / 1024).ToString("0.0#", CultureInfo.InvariantCulture) + " KB";
            return ((long)bytes).ToString(CultureInfo.InvariantCulture) + " B";
        }
    }
}
