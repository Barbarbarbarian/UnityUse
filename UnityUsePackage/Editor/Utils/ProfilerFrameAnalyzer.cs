#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace UnityUse.Editor.Utils
{
    #region 数据类型

    /// <summary>扫描阶段的最小帧信息（只读帧时间，不 walk 树）。</summary>
    [Serializable]
    internal class FrameBrief
    {
        public int frame_index;
        public double ms;
        public double gpu_ms;
    }

    [Serializable]
    internal class ProfileWindowStats
    {
        public double min_ms;
        public double avg_ms;
        public double max_ms;
    }

    /// <summary>
    /// 帧树快照的节点（与 HierarchyFrameDataView 解耦，测试直接构造合成树）。
    /// total_ms 含子级（父子会重叠）；self_ms 为自身耗时；gc_bytes 为该节点 GC 分配。
    /// </summary>
    internal class NodeRecord
    {
        public string name = "";
        public double total_ms;
        public double self_ms;
        public double gc_bytes;
        public long calls = 1;
        public List<NodeRecord> children = new();
    }

    /// <summary>单帧完整快照（主线程）。</summary>
    internal class FrameRecord
    {
        public int frame_index;
        public double frame_ms;
        public double gpu_ms;
        public NodeRecord root = new();
    }

    /// <summary>最热路径脊柱上的一个节点。</summary>
    [Serializable]
    internal class PathNode
    {
        public int depth;
        public string marker = "";
        public double total_ms;
        public double self_ms;
        public double pct_of_frame;
    }

    /// <summary>按 marker 名跨树聚合的统计（total 含子级会重复计，归因以 self 为主）。</summary>
    [Serializable]
    internal class MarkerStat
    {
        public string marker = "";
        public long count;
        public double total_ms;
        public double self_ms;
        public double gc_bytes;
    }

    /// <summary>邻域帧时间点（最差帧 ±N 帧的形态上下文）。</summary>
    [Serializable]
    internal class FrameTimePoint
    {
        public int frame_index;
        public double ms;
    }

    /// <summary>单帧归因详情。</summary>
    [Serializable]
    internal class FrameDetail
    {
        public int frame_index;
        public double total_ms;
        public double gpu_ms;

        /// <summary>呈现等待类 marker（WaitForPresent/Semaphore）的 self 合计与占比。
        /// wait_dominant=true 时的正确读法：若相邻前一帧是耗时高峰，元凶在前一帧
        /// （CPU 一次性提交大量工作，下一帧付账）；整个窗口普遍等待才是真 GPU bound。</summary>
        public double wait_ms;
        public double wait_pct_of_frame;
        public bool wait_dominant;

        public List<PathNode> hot_path = new();
        public List<MarkerStat> top_self_time = new();
        public List<MarkerStat> top_gc_alloc = new();

        /// <summary>用户程序集热点（过滤 Unity/系统程序集后的 top 5，按 total 降序）。
        /// self 往往很小排不进平铺榜，但直接回答"我的哪些函数参与了这个帧"。</summary>
        public List<MarkerStat> user_markers = new();

        /// <summary>最差帧 ±5 帧的帧时间序列——尖刺形态（单帧尖刺 or 持续抬升）一眼可见。</summary>
        public List<FrameTimePoint> neighbor_frames = new();

        /// <summary>渲染线程侧读（主线程 WaitForPresent 时真正干活的一方）：
        /// available=false 表示线程枚举/视图不可用，此时 ms 为 0、列表为空。
        /// note 记录线程探测过程（"1:Render Thread 2:invalid ..."），仅诊断用。</summary>
        public bool render_thread_available;
        public double render_thread_ms;
        public List<MarkerStat> render_markers = new();
        public string? render_thread_note;

        /// <summary>该帧吐出的日志（按 LogEntry.frame == frame_index 精确 join，非时钟估算）。
        /// 预览上限见 FrameLogsLimit；frame_logs_total 为该帧全部条数（截断可由差值判断）。
        /// 日志环只有 1000 条——久远帧的日志可能已被滚掉（total=0 属正常）。</summary>
        public List<UnityUse.Editor.Commands.LogCommands.LogEntry> frame_logs = new();
        public int frame_logs_total;

        /// <summary>全量聚合表（按 total 降序）——dump 专属，不进管道 JSON。</summary>
        [JsonIgnore]
        public List<MarkerStat> all_markers = new();

        [JsonIgnore]
        public bool markers_truncated;
    }

    #endregion

    /// <summary>
    /// 纯聚合逻辑：最差 K 帧选取、窗口统计、单帧归因（最热路径 / self 榜 / GC 榜 / 全量表）。
    /// 不触碰任何 Unity API —— 单元测试喂合成树即可覆盖。
    /// </summary>
    internal static class ProfilerFrameAnalyzer
    {
        /// <summary>平铺榜入榜阈值：self ≥ max(0.5ms, 帧时间 1%)。</summary>
        public const double SelfTimeFloorMs = 0.5;
        public const double SelfTimeFrameRatio = 0.01;
        public const int HotPathMaxDepth = 32;
        public const int AllMarkersRowLimit = 5000;
        /// <summary>全在阈值下（极快的帧）时的兜底榜长度。</summary>
        public const int FallbackTopN = 3;

        /// <summary>frame_logs 预览上限（全量走日志缓冲/get_logs）。</summary>
        public const int FrameLogsLimit = 15;

        /// <summary>
        /// 帧级日志 join（纯函数，可单测）：按 LogEntry.frame == frameIndex 精确匹配，
        /// 保持存储顺序，total 返回该帧全部条数（预览截断可由 total 与条数差判断）。
        /// </summary>
        public static List<UnityUse.Editor.Commands.LogCommands.LogEntry> SelectFrameLogs(
            List<UnityUse.Editor.Commands.LogCommands.LogEntry> source, int frameIndex, int limit, out int total)
        {
            var matched = new List<UnityUse.Editor.Commands.LogCommands.LogEntry>();
            foreach (var e in source)
            {
                if (e.frame == frameIndex) matched.Add(e);
            }
            total = matched.Count;
            return matched.Take(Math.Max(1, limit)).ToList();
        }

        /// <summary>选取窗口内主线程耗时最高的 K 帧（ms 降序，帧号升序破平）。</summary>
        public static List<FrameBrief> SelectWorstFrames(List<FrameBrief> frames, int top)        {
            if (frames.Count == 0) return new List<FrameBrief>();
            return frames
                .OrderByDescending(f => f.ms)
                .ThenBy(f => f.frame_index)
                .Take(Math.Max(1, top))
                .ToList();
        }

        public static ProfileWindowStats ComputeWindowStats(List<FrameBrief> frames)
        {
            if (frames.Count == 0) return new ProfileWindowStats();
            return new ProfileWindowStats
            {
                min_ms = frames.Min(f => f.ms),
                avg_ms = frames.Average(f => f.ms),
                max_ms = frames.Max(f => f.ms)
            };
        }

        /// <summary>聚合单帧：脊柱 + 平铺榜（默认线上 top N）+ 全量表（dump 用）。</summary>
        public static FrameDetail AnalyzeFrame(FrameRecord frame, int flatTopN = 10)
        {
            var detail = new FrameDetail
            {
                frame_index = frame.frame_index,
                total_ms = frame.frame_ms,
                gpu_ms = frame.gpu_ms
            };
            if (frame.root == null) return detail;

            detail.hot_path = BuildHotPath(frame.root, frame.frame_ms);

            // 按 marker 名跨树聚合（同名的多个树位置合并到一条）
            var agg = new Dictionary<string, MarkerStat>(StringComparer.Ordinal);
            AggregateTree(frame.root, agg);

            // 全量表按 total 降序（dump 附录），行数护栏
            detail.all_markers = agg.Values
                .OrderByDescending(m => m.total_ms)
                .ThenBy(m => m.marker, StringComparer.Ordinal)
                .ToList();
            if (detail.all_markers.Count > AllMarkersRowLimit)
            {
                detail.all_markers = detail.all_markers.GetRange(0, AllMarkersRowLimit);
                detail.markers_truncated = true;
            }

            // self 榜：先按阈值滤噪，再取 top N；全在阈值下时退回兜底（极快帧也要有榜可看）
            // 线程根（如 "Main Thread"）的 total/gc 是全帧累计值，进平铺榜只是噪声 → 排除
            var rootName = frame.root.name;
            var bySelf = agg.Values
                .Where(m => m.marker != rootName)
                .OrderByDescending(m => m.self_ms)
                .ThenBy(m => m.marker, StringComparer.Ordinal)
                .ToList();
            var floor = Math.Max(SelfTimeFloorMs, frame.frame_ms * SelfTimeFrameRatio);
            var notable = bySelf.Where(m => m.self_ms >= floor).ToList();
            if (notable.Count == 0)
            {
                // 全在阈值下（极快的帧）：兜底按总耗时给一小段（all_markers 已是 total 降序）
                detail.top_self_time = detail.all_markers
                    .Take(Math.Min(FallbackTopN, Math.Max(1, flatTopN)))
                    .ToList();
            }
            else
            {
                detail.top_self_time = notable.Take(Math.Max(1, flatTopN)).ToList();
            }

            detail.top_gc_alloc = agg.Values
                .Where(m => m.gc_bytes > 0 && m.marker != rootName)
                .OrderByDescending(m => m.gc_bytes)
                .ThenBy(m => m.marker, StringComparer.Ordinal)
                .Take(Math.Max(1, flatTopN))
                .ToList();

            // 呈现等待占比：wait 主导时元凶常在相邻前一帧（见 FrameDetail.wait_ms 注释）
            detail.wait_ms = agg.Values
                .Where(m => IsPresentWaitMarker(m.marker))
                .Sum(m => m.self_ms);
            detail.wait_pct_of_frame = frame.frame_ms > 0 ? detail.wait_ms * 100.0 / frame.frame_ms : 0;
            detail.wait_dominant = detail.wait_pct_of_frame >= WaitDominantPct;

            // 用户程序集热点：script marker 形如 "Assembly.dll!Namespace::Method [Invoke]"
            detail.user_markers = agg.Values
                .Where(m => IsUserAssemblyMarker(m.marker))
                .OrderByDescending(m => m.total_ms)
                .ThenBy(m => m.marker, StringComparer.Ordinal)
                .Take(UserMarkersTopN)
                .ToList();

            return detail;
        }

        /// <summary>wait 主导判定阈值（self 占比 ≥ 50%）。</summary>
        public const double WaitDominantPct = 50.0;
        public const int UserMarkersTopN = 5;
        public const int NeighborRadius = 5;

        /// <summary>呈现等待类 marker（主线程在等渲染线程/GPU 的一族）。</summary>
        public static bool IsPresentWaitMarker(string marker)
        {
            return marker.IndexOf("WaitForPresent", StringComparison.Ordinal) >= 0
                || marker == "Semaphore.WaitForSignal";
        }

        /// <summary>用户程序集 marker：带 "Asm.dll!" 前缀且程序集不属于 Unity/系统/Mono。</summary>
        public static bool IsUserAssemblyMarker(string marker)
        {
            var idx = marker.IndexOf(".dll!", StringComparison.Ordinal);
            if (idx < 0) return false;
            var asm = marker.Substring(0, idx);
            // "Unity" 前缀同时覆盖 Unity.Cinemachine / Unity.TextMeshPro 等包程序集
            return !asm.StartsWith("Unity", StringComparison.Ordinal)
                && !asm.StartsWith("System", StringComparison.Ordinal)
                && !asm.StartsWith("Mono", StringComparison.Ordinal)
                && asm != "mscorlib"
                && asm != "netstandard";
        }

        /// <summary>取指定帧 ±radius 帧的帧时间序列（窗口边界自然截断）。</summary>
        public static List<FrameTimePoint> BuildNeighbors(List<FrameBrief> frames, int frameIndex, int radius = NeighborRadius)
        {
            return frames
                .Where(f => Math.Abs(f.frame_index - frameIndex) <= radius)
                .Select(f => new FrameTimePoint { frame_index = f.frame_index, ms = f.ms })
                .ToList();
        }

        /// <summary>按 marker 名跨树聚合后取 self 榜 top N（用于渲染线程等轻量侧读，无阈值滤噪）。</summary>
        public static List<MarkerStat> AggregateTopSelf(NodeRecord root, int topN)
        {
            var agg = new Dictionary<string, MarkerStat>(StringComparer.Ordinal);
            AggregateTree(root, agg);
            return agg.Values
                .Where(m => m.marker != root.name) // 线程根的全帧累计值是噪声
                .OrderByDescending(m => m.self_ms)
                .ThenBy(m => m.marker, StringComparer.Ordinal)
                .Take(Math.Max(1, topN))
                .ToList();
        }

        /// <summary>最热路径：从根沿"最重子级"下钻（深度上限防异常深树）。</summary>
        private static List<PathNode> BuildHotPath(NodeRecord root, double frameMs)
        {
            var path = new List<PathNode>();
            var rootTotal = root.total_ms > 0 ? root.total_ms : frameMs;
            var node = root;
            for (var depth = 0; node != null && depth <= HotPathMaxDepth; depth++)
            {
                path.Add(new PathNode
                {
                    depth = depth,
                    marker = node.name,
                    total_ms = node.total_ms,
                    self_ms = node.self_ms,
                    pct_of_frame = rootTotal > 0 ? node.total_ms * 100.0 / rootTotal : 0
                });
                node = node.children.Count > 0
                    ? node.children.OrderByDescending(c => c.total_ms).First()
                    : null;
            }
            return path;
        }

        /// <summary>迭代遍历（深调用栈下递归会栈溢出），同名节点跨位置累加。</summary>
        private static void AggregateTree(NodeRecord root, Dictionary<string, MarkerStat> agg)
        {
            var stack = new Stack<NodeRecord>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (!agg.TryGetValue(node.name, out var stat))
                    agg[node.name] = stat = new MarkerStat { marker = node.name };
                stat.count += Math.Max(1, node.calls);
                stat.total_ms += node.total_ms;
                stat.self_ms += node.self_ms;
                stat.gc_bytes += node.gc_bytes;
                foreach (var child in node.children) stack.Push(child);
            }
        }
    }
}
