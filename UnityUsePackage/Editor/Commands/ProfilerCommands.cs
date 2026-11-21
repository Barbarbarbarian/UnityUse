#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json;
using UnityUse.Editor.Utils;
using UnityEditor.Profiling;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// 性能分析命令（仅 Editor；Runtime Player 不注册）。
    /// 定位：Profiler 缓冲的"LLM 阅读器"——采样时机由人工决定（人在 Profiler 窗口录制），
    /// 本命令只读：扫描最近 N 帧主线程帧时间，输出窗口摘要 + 最差 K 帧归因详情。
    /// 不控制采集、不写 PendingActionQueue：纯同步读，与 get_logs 同级。
    /// </summary>
    internal static class ProfilerCommands
    {
        private const int DefaultFrames = 120;
        private const int MaxFrames = 300;
        private const int DefaultTop = 3;
        private const int MaxTop = 5;
        /// <summary>管道 JSON 的平铺榜长度（dump 里更深，见 ProfileDumpWriter）。</summary>
        private const int WireFlatTopN = 10;
        /// <summary>扫描预算：超时提前停止——命令在主线程跑，不能久卡编辑器循环。</summary>
        private const int ScanBudgetMs = 500;
        /// <summary>单帧树读取的节点硬上限（防御异常巨大的帧）。</summary>
        private const int MaxNodesPerFrame = 200_000;

        /// <summary>
        /// profile_analyze：读取 Profiler 缓冲，返回窗口统计与最差 K 帧详情。
        /// </summary>
        public static ProfileAnalyzeResult ProfileAnalyze(string? parametersJson)
        {
            var frames = DefaultFrames;
            var top = DefaultTop;
            string? dumpPath = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<ProfileAnalyzeParams>(parametersJson!);
                    if (parsed != null)
                    {
                        if (parsed.frames > 0) frames = Math.Min(parsed.frames, MaxFrames);
                        if (parsed.top > 0) top = Math.Min(parsed.top, MaxTop);
                        dumpPath = parsed.dump_path;
                    }
                }
                catch
                {
                    // 参数解析失败用默认值（GetLogs 同款约定）
                }
            }

            try
            {
                return Analyze(frames, top, dumpPath);
            }
            catch (ProfilerApiException ex)
            {
                return new ProfileAnalyzeResult
                {
                    success = false,
                    error = $"Profiler API unavailable: {ex.Message}. " +
                            "This command depends on UnityEditorInternal.ProfilerDriver (2019.1+); the current Unity version may be incompatible."
                };
            }
            catch (Exception ex)
            {
                return new ProfileAnalyzeResult { success = false, error = $"profile_analyze failed: {ex.Message}" };
            }
        }

        private static ProfileAnalyzeResult Analyze(int frames, int top, string? dumpPath)
        {
            if (!ProfilerDriverAdapter.TryGetBufferRange(out var firstFrame, out var lastFrame))
            {
                return new ProfileAnalyzeResult
                {
                    success = false,
                    error = "No frame data in the Profiler buffer. This is a semi-automatic flow: ask the user to enable recording in Unity's Profiler window " +
                            "(Record button) and reproduce the target scenario, then re-invoke this command — sampling timing is a human decision, this command is read-only."
                };
            }

            // 第一步：逐帧只读帧时间（不 walk 树），带预算护栏与缓冲滚动兜底
            var start = Math.Max(firstFrame, lastFrame - frames + 1);
            var briefs = new List<FrameBrief>(lastFrame - start + 1);
            var truncated = false;
            var sw = Stopwatch.StartNew();

            for (var f = start; f <= lastFrame; f++)
            {
                HierarchyFrameDataView view;
                try
                {
                    view = ProfilerDriverAdapter.GetMainThreadView(f);
                }
                catch (ProfilerApiException)
                {
                    // 中途滚出缓冲：保留已扫到的部分并如实报告
                    truncated = true;
                    break;
                }

                using (view)
                {
                    briefs.Add(new FrameBrief
                    {
                        frame_index = f,
                        ms = view.frameTimeMs,
                        gpu_ms = view.frameGpuTimeMs
                    });
                }

                if (sw.ElapsedMilliseconds > ScanBudgetMs && f < lastFrame)
                {
                    truncated = true;
                    break;
                }
            }

            if (briefs.Count == 0)
            {
                return new ProfileAnalyzeResult
                {
                    success = false,
                    error = "Frame data in the Profiler buffer is unreadable (hierarchy view invalid). Re-record and try again."
                };
            }

            var result = new ProfileAnalyzeResult
            {
                success = true,
                truncated = truncated,
                capture = new ProfileCaptureInfo
                {
                    frames_scanned = briefs.Count,
                    first_frame = briefs[0].frame_index,
                    last_frame = briefs[briefs.Count - 1].frame_index,
                    unity_version = UnityEngine.Application.unityVersion,
                    is_recording = ProfilerDriverAdapter.IsRecording,
                    // Editor 里 GPU Profiler 模块未开时 frameGpuTimeMs 恒为 0——
                    // 用"窗口内是否有非零 GPU 时间"区分"没测到"与"真的是 0"
                    gpu_time_available = briefs.Any(b => b.gpu_ms > 0)
                },
                window = ProfilerFrameAnalyzer.ComputeWindowStats(briefs)
            };

            // 第二步：只对最差 K 帧走树出详情（单帧读失败跳过，不拖垮整个结果）。
            // 日志快照取一次循环外复用（帧级 join 按 LogEntry.frame 精确匹配）
            var logSnapshot = LogCommands.SnapshotEntries();
            foreach (var brief in ProfilerFrameAnalyzer.SelectWorstFrames(briefs, top))
            {
                HierarchyFrameDataView view;
                try
                {
                    view = ProfilerDriverAdapter.GetMainThreadView(brief.frame_index);
                }
                catch (ProfilerApiException)
                {
                    continue;
                }

                using (view)
                {
                    var record = ReadFrameRecord(view, brief);
                    var detail = ProfilerFrameAnalyzer.AnalyzeFrame(record, WireFlatTopN);
                    detail.neighbor_frames = ProfilerFrameAnalyzer.BuildNeighbors(briefs, brief.frame_index);
                    ReadRenderThread(brief.frame_index, detail);
                    detail.frame_logs = ProfilerFrameAnalyzer.SelectFrameLogs(
                        logSnapshot, brief.frame_index, ProfilerFrameAnalyzer.FrameLogsLimit, out var frameLogsTotal);
                    detail.frame_logs_total = frameLogsTotal;
                    result.worst_frames.Add(detail);
                }
            }

            // 第三步：可选 dump（失败只写 dump_error，不影响主结果）
            if (dumpPath is { Length: > 0 })
                ProfileDumpWriter.TryWriteDump(dumpPath, result);

            return result;
        }

        /// <summary>
        /// 渲染线程侧读：主线程 wait_dominant 时，渲染线程才是真正干活的一方（纹理上传等）。
        /// 线程枚举或视图不可用（API 漂移/无渲染线程）只置 available=false，不影响主结果。
        /// </summary>
        private static void ReadRenderThread(int frameIndex, FrameDetail detail)
        {
            if (!ProfilerDriverAdapter.TryFindRenderThreadIndex(frameIndex, out var threadIndex, out var probeNote))
            {
                // 未找到渲染线程：把探测过程挂出去，供诊断（线程名差异/索引越界行为等）
                if (!string.IsNullOrEmpty(probeNote))
                    detail.render_thread_note = probeNote;
                return;
            }
            detail.render_thread_note = null;

            try
            {
                using var view = ProfilerDriverAdapter.GetThreadView(frameIndex, threadIndex);
                detail.render_thread_available = true;
                detail.render_thread_ms = view.frameTimeMs;
                var root = ReadNodeTree(view, view.GetRootItemID());
                detail.render_markers = ProfilerFrameAnalyzer.AggregateTopSelf(root, WireFlatTopN);
            }
            catch (ProfilerApiException)
            {
                // 单帧渲染线程读失败：保持 available=false
            }
        }

        /// <summary>把主线程层级视图读成 FrameRecord（迭代建树，深树不递归）。</summary>
        private static FrameRecord ReadFrameRecord(HierarchyFrameDataView view, FrameBrief brief)
        {
            var rootId = view.GetRootItemID();
            var root = ReadNodeTree(view, rootId);
            return new FrameRecord
            {
                frame_index = brief.frame_index,
                frame_ms = view.frameTimeMs,
                gpu_ms = view.frameGpuTimeMs,
                root = root
            };
        }

        private static NodeRecord ReadNodeTree(HierarchyFrameDataView view, int rootId)
        {
            var nodes = new Dictionary<int, NodeRecord>();
            var root = CreateNode(view, rootId);
            nodes[rootId] = root;

            var stack = new Stack<int>();
            stack.Push(rootId);

            while (stack.Count > 0)
            {
                var id = stack.Pop();
                var node = nodes[id];

                // GetItemChildren 的列表复用语义未知，每次新列表最稳
                var childIds = new List<int>();
                view.GetItemChildren(id, childIds);
                foreach (var childId in childIds)
                {
                    if (nodes.Count >= MaxNodesPerFrame) return root;

                    var child = CreateNode(view, childId);
                    nodes[childId] = child;
                    node.children.Add(child);
                    stack.Push(childId);
                }
            }
            return root;
        }

        private static NodeRecord CreateNode(HierarchyFrameDataView view, int id)
        {
            return new NodeRecord
            {
                name = view.GetItemName(id),
                total_ms = view.GetItemColumnDataAsFloat(id, HierarchyFrameDataView.columnTotalTime),
                self_ms = view.GetItemColumnDataAsFloat(id, HierarchyFrameDataView.columnSelfTime),
                gc_bytes = view.GetItemColumnDataAsFloat(id, HierarchyFrameDataView.columnGcMemory),
                calls = Math.Max(1, (long)view.GetItemColumnDataAsFloat(id, HierarchyFrameDataView.columnCalls))
            };
        }
    }

    // 命令模型放命名空间级（Utils 的 ProfileDumpWriter 与测试都要引用，
    // 不学 LogCommands 的嵌套写法）
    [Serializable]
    internal class ProfileAnalyzeParams
    {
        public int frames;
        public int top;
        public string? dump_path;
    }

    [Serializable]
    internal class ProfileAnalyzeResult
    {
        public bool success;
        public ProfileCaptureInfo? capture;
        public ProfileWindowStats? window;
        public List<FrameDetail> worst_frames = new();
        public bool truncated;
        public string? dump_path;
        public string? dump_error;
        public string? error;
    }

    [Serializable]
    internal class ProfileCaptureInfo
    {
        public int frames_scanned;
        public int first_frame;
        public int last_frame;
        public string unity_version = "";
        public bool is_recording;

        /// <summary>false = GPU 时间未测（GPU Profiler 模块未开等），此时各帧 gpu_ms=0 只表示不可用。</summary>
        public bool gpu_time_available;
    }
}
