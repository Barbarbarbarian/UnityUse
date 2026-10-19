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
    public static class ProfileDumpWriter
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
            sb.AppendLine(" NovaUnityUse Profile Analyze 报告");
            sb.AppendLine("════════════════════════════════════════════════");
            sb.AppendLine($"生成时间   : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            if (result.capture != null)
            {
                sb.AppendLine($"Unity      : {result.capture.unity_version}   (Profiler 录制中: {(result.capture.is_recording ? "是" : "否")})");
                sb.AppendLine($"扫描窗口   : {result.capture.frames_scanned} 帧  [{result.capture.first_frame} .. {result.capture.last_frame}]");
            }
            if (result.window != null)
            {
                sb.AppendLine($"帧时间(ms) : min {Fmt(result.window.min_ms)} | avg {Fmt(result.window.avg_ms)} | max {Fmt(result.window.max_ms)}");
            }
            sb.AppendLine($"窗口截断   : {(result.truncated ? "是（扫描预算超限或缓冲滚动，提前停止）" : "否")}");

            var frames = result.worst_frames ?? new List<FrameDetail>();
            for (var i = 0; i < frames.Count; i++)
            {
                var f = frames[i];
                sb.AppendLine();
                sb.AppendLine($"──────── 最差帧 #{i + 1}/{frames.Count} · frame {f.frame_index} · {Fmt(f.total_ms)}ms · gpu {Fmt(f.gpu_ms)}ms ────────");

                if (f.wait_dominant)
                {
                    sb.AppendLine($"⚠ 呈现等待主导（wait {Fmt(f.wait_ms)}ms / {Fmt(f.wait_pct_of_frame)}%）：" +
                                  "若相邻前一帧是耗时高峰，元凶在前一帧（CPU 一次性提交）；整个窗口普遍等待才是 GPU bound。");
                }

                if (f.neighbor_frames.Count > 0)
                {
                    sb.AppendLine("■ 邻域帧时间（±" + ProfilerFrameAnalyzer.NeighborRadius + " 帧）");
                    sb.AppendLine("  " + string.Join("  ", f.neighbor_frames
                        .Select(n => $"{n.frame_index}:{Fmt(n.ms)}")));
                }

                if (f.user_markers.Count > 0)
                {
                    sb.AppendLine("■ 用户代码热点（非 Unity/系统程序集，total 降序）");
                    foreach (var m in f.user_markers)
                        sb.AppendLine($"  {m.marker} | calls {m.count} | total {Fmt(m.total_ms)}ms | self {Fmt(m.self_ms)}ms | gc {FmtBytes(m.gc_bytes)}");
                }

                if (f.render_markers.Count > 0)
                {
                    sb.AppendLine($"■ 渲染线程（{Fmt(f.render_thread_ms)}ms，self 降序）——主线程 WaitForPresent 时，这里才是真正干活的一方（纹理上传等）");
                    AppendFlatList(sb, f.render_markers);
                }

                if (f.frame_logs.Count > 0 || f.frame_logs_total > 0)
                {
                    sb.AppendLine($"■ 该帧日志（预览 {f.frame_logs.Count} / 共 {f.frame_logs_total} 条；按 LogEntry.frame 精确 join）");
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
                        sb.AppendLine($"  ...（其余 {f.frame_logs_total - f.frame_logs.Count} 条见 get_logs）");
                }

                sb.AppendLine("■ 最热路径（沿最重子级下钻；total 含子级）");
                foreach (var p in f.hot_path)
                    sb.AppendLine(
                        $"  [{p.depth}] {p.marker} | total {Fmt(p.total_ms)}ms | self {Fmt(p.self_ms)}ms | {Fmt(p.pct_of_frame)}%");

                var bySelf = (f.all_markers ?? new List<MarkerStat>())
                    .OrderByDescending(m => m.self_ms)
                    .ThenBy(m => m.marker, StringComparer.Ordinal)
                    .ToList();
                sb.AppendLine($"■ Self-Time Top {Math.Min(DumpFlatTopN, bySelf.Count)}（归因以 self 为主）");
                AppendFlatList(sb, bySelf.Take(DumpFlatTopN));

                var byGc = (f.all_markers ?? new List<MarkerStat>())
                    .Where(m => m.gc_bytes > 0)
                    .OrderByDescending(m => m.gc_bytes)
                    .ThenBy(m => m.marker, StringComparer.Ordinal)
                    .ToList();
                if (byGc.Count > 0)
                {
                    sb.AppendLine($"■ GC 分配 Top {Math.Min(DumpFlatTopN, byGc.Count)}");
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
            sb.AppendLine($"──────── 附录：全量 Marker 聚合表（最差帧合并，按 total 降序，共 {all.Count} 项；格式: marker|calls|total_ms|self_ms|gc） ────────");
            for (var i = 0; i < all.Count; i++)
            {
                var m = all[i];
                sb.AppendLine($"{i + 1}|{m.marker}|{m.count}|{Fmt(m.total_ms)}|{Fmt(m.self_ms)}|{FmtBytes(m.gc_bytes)}");
            }

            sb.AppendLine();
            sb.AppendLine("读榜提示：");
            sb.AppendLine("- total 含子级时间，父子条目会重叠；定位\"谁吃的时间\"以 self 为主。");
            sb.AppendLine("- calls = 该 marker 在此帧内的采样次数（跨树位置合计）。");
            sb.AppendLine("- 呈现等待主导（WaitForPresent/Semaphore）时：相邻前一帧是耗时高峰 → 元凶在前一帧的 CPU 提交；整个窗口普遍等待 → 才是 GPU bound。");
            sb.AppendLine("- Editor 数据不可外推真机，仅做相对排名归因。");
            sb.AppendLine("- 本报告供 agent 深读：全量表可能很长，建议 grep/分段定位而非全文载入；人类分析直接看 Profiler 窗口更直观。");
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

        /// <summary>项目根目录（Assets 的上级；测试断言路径沙箱用）。</summary>
        public static string ProjectRoot()
        {
            return Directory.GetParent(Application.dataPath)!.FullName;
        }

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
