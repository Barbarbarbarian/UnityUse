#nullable enable
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// ProfilerFrameAnalyzer 纯聚合逻辑测试：合成树直接喂入，不依赖 Profiler 有数据。
    /// </summary>
    [TestFixture]
    public class ProfilerFrameAnalyzerTests
    {
        // N：无 GC/calls 的普通节点；NG：带 gc/calls 的节点（子节点始终是 params 尾参，避免错绑）
        private static NodeRecord N(string name, double total, double self, params NodeRecord[] children)
        {
            return new NodeRecord
            {
                name = name, total_ms = total, self_ms = self, calls = 1,
                children = children.ToList()
            };
        }

        private static NodeRecord NG(string name, double total, double self, double gc, long calls, params NodeRecord[] children)
        {
            return new NodeRecord
            {
                name = name, total_ms = total, self_ms = self, gc_bytes = gc, calls = calls,
                children = children.ToList()
            };
        }

        private static FrameRecord Frame(double frameMs, NodeRecord root, int frameIndex = 100)
        {
            return new FrameRecord { frame_index = frameIndex, frame_ms = frameMs, gpu_ms = 1.0, root = root };
        }

        [Test]
        public void HotPath_PicksHeaviestChildAtEachDepth()
        {
            var root = N("Main Thread", 100, 0.5,
                N("Player.Update", 70, 1,
                    N("AI.Think", 50, 48),
                    N("Physics.Simulate", 18, 17)),
                N("Render", 25, 2));

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(100, root));

            Assert.AreEqual(3, detail.hot_path.Count);
            Assert.AreEqual("Main Thread", detail.hot_path[0].marker);
            Assert.AreEqual("Player.Update", detail.hot_path[1].marker);
            Assert.AreEqual("AI.Think", detail.hot_path[2].marker);
            Assert.AreEqual(50.0, detail.hot_path[2].total_ms, 1e-9);
            // pct 以根 total 为分母
            Assert.AreEqual(70.0, detail.hot_path[1].pct_of_frame, 0.01);
        }

        [Test]
        public void HotPath_RespectsDepthCap()
        {
            NodeRecord node = N("leaf", 1, 1);
            for (var i = 0; i < 60; i++)
                node = N($"level{i}", 1, 0, node);

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(1, node));

            // 深度 0..HotPathMaxDepth
            Assert.AreEqual(ProfilerFrameAnalyzer.HotPathMaxDepth + 1, detail.hot_path.Count);
        }

        [Test]
        public void TopSelfTime_PruneBelowThreshold()
        {
            // 帧 100ms → 阈值 max(0.5, 1.0) = 1.0ms
            var root = N("Main Thread", 100, 0.2,
                N("Big.Work", 80, 40),
                N("Small.Noise", 5, 0.9),   // 低于 1.0ms → 被滤
                N("Mid.Work", 10, 2));

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(100, root));

            var names = detail.top_self_time.Select(m => m.marker).ToList();
            Assert.IsTrue(names.Contains("Big.Work"));
            Assert.IsTrue(names.Contains("Mid.Work"));
            Assert.IsFalse(names.Contains("Small.Noise"));
            Assert.IsFalse(names.Contains("Main Thread")); // self 0.2 也低于阈值
        }

        [Test]
        public void TopSelfTime_FallbackWhenAllBelowFloor()
        {
            // 帧 10ms → 阈值 0.5ms；全部 self 0.1 → 兜底取原始 top 3
            var root = N("Main Thread", 10, 0.1,
                N("A", 3, 0.1),
                N("B", 2, 0.1),
                N("C", 1, 0.1),
                N("D", 0.5, 0.1));

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(10, root));

            Assert.AreEqual(ProfilerFrameAnalyzer.FallbackTopN, detail.top_self_time.Count);
            Assert.AreEqual("Main Thread", detail.top_self_time[0].marker); // 总耗时最高
        }

        [Test]
        public void Aggregate_SumsAcrossTreePositions()
        {
            var root = N("Main Thread", 100, 1,
                NG("Foo", 30, 10, 1000, 1),
                N("Bar", 20, 5),
                NG("Foo", 20, 8, 256, 7));

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(100, root));
            var foo = detail.all_markers.First(m => m.marker == "Foo");

            // 两个树位置合并：calls 1 + 7，self/total、gc 累加
            Assert.AreEqual(8, foo.count);
            Assert.AreEqual(50.0, foo.total_ms, 1e-9);
            Assert.AreEqual(18.0, foo.self_ms, 1e-9);
            Assert.AreEqual(1256.0, foo.gc_bytes, 1e-9);
        }

        [Test]
        public void TopGc_OnlyPositive_SortedByBytes()
        {
            var root = N("Main Thread", 100, 1,
                NG("A", 10, 1, 100, 1),
                NG("B", 10, 1, 4096, 1),
                N("C", 10, 1));

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(100, root));

            Assert.AreEqual(2, detail.top_gc_alloc.Count);
            Assert.AreEqual("B", detail.top_gc_alloc[0].marker);
            Assert.AreEqual("A", detail.top_gc_alloc[1].marker);
        }

        [Test]
        public void TopSelfTime_CappedAtFlatTopN()
        {
            var children = Enumerable.Range(0, 30)
                .Select(i => N($"m{i}", 5, 5))
                .ToArray();
            var root = N("Main Thread", 100, 1, children);

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(100, root), flatTopN: 10);

            Assert.AreEqual(10, detail.top_self_time.Count);
        }

        [Test]
        public void WorstFrames_TopKByMsDesc_TieBreakByFrameIndex()
        {
            var frames = new List<FrameBrief>
            {
                new() { frame_index = 1, ms = 10 },
                new() { frame_index = 2, ms = 50 },
                new() { frame_index = 3, ms = 30 },
                new() { frame_index = 4, ms = 50 }, // 与 frame 2 平分，帧号靠后者排后
            };

            var worst = ProfilerFrameAnalyzer.SelectWorstFrames(frames, 3);

            Assert.AreEqual(new[] { 2, 4, 3 }, worst.Select(f => f.frame_index).ToArray());
        }

        [Test]
        public void WindowStats_MinAvgMax()
        {
            var frames = new List<FrameBrief>
            {
                new() { frame_index = 1, ms = 10 },
                new() { frame_index = 2, ms = 30 },
                new() { frame_index = 3, ms = 20 },
            };

            var stats = ProfilerFrameAnalyzer.ComputeWindowStats(frames);

            Assert.AreEqual(10, stats.min_ms, 1e-9);
            Assert.AreEqual(30, stats.max_ms, 1e-9);
            Assert.AreEqual(20, stats.avg_ms, 1e-9);
        }

        [Test]
        public void AllMarkers_CappedAtRowLimit()
        {
            var children = Enumerable.Range(0, ProfilerFrameAnalyzer.AllMarkersRowLimit + 100)
                .Select(i => N($"marker_{i}", 1, 0.5))
                .ToArray();
            var root = N("Main Thread", 100, 1, children);

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(100, root));

            Assert.AreEqual(ProfilerFrameAnalyzer.AllMarkersRowLimit, detail.all_markers.Count);
            Assert.IsTrue(detail.markers_truncated);
        }

        [Test]
        public void EmptyInput_DoesNotThrow()
        {
            Assert.AreEqual(0, ProfilerFrameAnalyzer.SelectWorstFrames(new List<FrameBrief>(), 3).Count);

            var stats = ProfilerFrameAnalyzer.ComputeWindowStats(new List<FrameBrief>());
            Assert.AreEqual(0, stats.min_ms, 1e-9);

            // root 为 null（无树）：不炸、脊柱为空（FrameRecord.root 声明非空但 analyzer 有 null
            // 分支——null! 标注测试意图；把 root 改成可空属生产类型修正，归 1.1）
            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(new FrameRecord { frame_ms = 10, root = null! });
            Assert.AreEqual(0, detail.hot_path.Count);
        }

        [Test]
        public void WaitDominant_FlaggedWhenPresentWaitDominates()
        {
            // 实战形态：干活帧之后的等待帧——WaitForPresent/Semaphore 吃掉绝大头
            var root = N("Main Thread", 2000, 0.1,
                N("Gfx.WaitForPresentOnGfxThread", 1950, 5,
                    N("Semaphore.WaitForSignal", 1945, 1945)),
                N("EditorLoop", 30, 30));

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(2000, root));

            // 两级 wait marker 的 self 都计入（外层 5 + 内层 1945）
            Assert.AreEqual(1950.0, detail.wait_ms, 1e-9);
            Assert.AreEqual(97.5, detail.wait_pct_of_frame, 0.01);
            Assert.IsTrue(detail.wait_dominant);
        }

        [Test]
        public void WaitDominant_NotFlaggedForNormalFrame()
        {
            var root = N("Main Thread", 50, 1,
                N("EditorLoop", 40, 40));

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(50, root));

            Assert.AreEqual(0, detail.wait_ms, 1e-9);
            Assert.IsFalse(detail.wait_dominant);
        }

        [Test]
        public void UserMarkers_FiltersUnityAndSystemAssemblies()
        {
            var root = N("Main Thread", 100, 1,
                N("Assembly-CSharp.dll!Modules.Foo::Bar.Update() [Invoke]", 20, 10),
                N("UnityEngine.CoreModule.dll!UnityEngine::X.Y() [Invoke]", 60, 5),
                N("Unity.Cinemachine.dll!Cinemachine::Z.W() [Invoke]", 10, 2),
                N("mscorlib.dll!System::VirtFunc() [Invoke]", 5, 1),
                N("EditorLoop", 3, 3)); // 无 .dll! 前缀的非 script marker

            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(Frame(100, root));

            Assert.AreEqual(1, detail.user_markers.Count);
            Assert.AreEqual("Assembly-CSharp.dll!Modules.Foo::Bar.Update() [Invoke]", detail.user_markers[0].marker);
        }

        [Test]
        public void BuildNeighbors_RadiusClampedAtWindowEdges()
        {
            var frames = Enumerable.Range(1, 10)
                .Select(i => new FrameBrief { frame_index = i, ms = i })
                .ToList();

            // 窗口中部：±5 全取
            var mid = ProfilerFrameAnalyzer.BuildNeighbors(frames, 5);
            Assert.AreEqual(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 },
                mid.Select(n => n.frame_index).ToArray());

            // 窗口边缘：自然截断
            var edge = ProfilerFrameAnalyzer.BuildNeighbors(frames, 1);
            Assert.AreEqual(new[] { 1, 2, 3, 4, 5, 6 }, edge.Select(n => n.frame_index).ToArray());
        }

        [Test]
        public void AggregateTopSelf_SortedAndExcludesThreadRoot()
        {
            // 渲染线程典型形态：根(线程) + UploadTexture + 其他
            var root = N("Render Thread", 50, 0.1,
                N("Gfx.UploadTexture", 30, 30),
                N("RenderLoop.Execute", 15, 10,
                    N("Inner.Draw", 5, 5)),
                N("Tiny", 0.1, 0.1));

            var top = ProfilerFrameAnalyzer.AggregateTopSelf(root, 5);

            // 线程根被排除；按 self 降序
            Assert.AreEqual("Gfx.UploadTexture", top[0].marker);
            Assert.AreEqual(30.0, top[0].self_ms, 1e-9);
            Assert.IsFalse(top.Any(m => m.marker == "Render Thread"));
            // 截断生效
            var top2 = ProfilerFrameAnalyzer.AggregateTopSelf(root, 2);
            Assert.AreEqual(2, top2.Count);
        }

        [Test]
        public void SelectFrameLogs_FiltersByFrame_PreservesOrder_Truncates()
        {
            LogCommands.LogEntry E(string msg, int? frame) =>
                new() { timestamp = "t", level = "Log", message = msg, frame = frame };

            var source = new List<LogCommands.LogEntry>
            {
                E("a", 100), E("b", null), E("c", 101), E("d", 100), E("e", 100), E("f", null), E("g", 100)
            };

            // 精确按帧过滤、保持存储顺序
            var logs = ProfilerFrameAnalyzer.SelectFrameLogs(source, 100, 15, out var total);
            Assert.AreEqual(4, total);
            Assert.AreEqual(new[] { "a", "d", "e", "g" }, logs.Select(l => l.message).ToArray());

            // limit 截断：预览 2 条但 total 仍是全量 4
            var capped = ProfilerFrameAnalyzer.SelectFrameLogs(source, 100, 2, out var totalCapped);
            Assert.AreEqual(2, capped.Count);
            Assert.AreEqual(4, totalCapped);

            // 无匹配帧：total=0、空列表（久远帧日志被滚出环的正常形态）
            var none = ProfilerFrameAnalyzer.SelectFrameLogs(source, 999, 15, out var totalNone);
            Assert.AreEqual(0, totalNone);
            Assert.AreEqual(0, none.Count);
        }

        [Test]
        public void DumpRender_FrameLogsSection_WithPreviewAndTruncationNote()
        {
            var detail = new FrameDetail
            {
                frame_index = 41297,
                total_ms = 87.3,
                gpu_ms = 0,
                frame_logs_total = 91
            };
            for (var i = 0; i < 3; i++)
            {
                detail.frame_logs.Add(new LogCommands.LogEntry
                {
                    timestamp = "t", level = "Warning",
                    message = $"TMP warning #{i} (missing glyph)"
                });
            }
            var errEntry = new LogCommands.LogEntry
            {
                timestamp = "t", level = "Error",
                message = "boom",
                stack_trace = "at Foo.Bar() in Assets/X.cs:line 1"
            };
            detail.frame_logs.Add(errEntry);

            var result = new ProfileAnalyzeResult
            {
                success = true,
                worst_frames = new List<FrameDetail> { detail }
            };

            var text = ProfileDumpWriter.RenderReport(result);

            StringAssert.Contains("■ Frame logs (preview 4 / 91 total", text);
            StringAssert.Contains("TMP warning #1 (missing glyph)", text);
            // Error 条目带 stack trace 首行
            StringAssert.Contains("at Foo.Bar() in Assets/X.cs:line 1", text);
            // 截断提示
            StringAssert.Contains("remaining 87 entries", text);
        }
    }

    /// <summary>
    /// ProfileDumpWriter 的路径沙箱与文本渲染测试。
    /// 落盘用例在项目 Logs/ 下建唯一名字的临时文件并在 TearDown 清理。
    /// </summary>
    [TestFixture]
    public class ProfileDumpWriterTests
    {
#nullable enable
        private string? _fileToCleanup;
#nullable restore

        [TearDown]
        public void TearDown()
        {
            if (_fileToCleanup != null)
            {
                try { if (File.Exists(_fileToCleanup)) File.Delete(_fileToCleanup); }
                catch (Exception) { /* 清理失败不影响后续测试 */ }
                _fileToCleanup = null;
            }
        }

        [Test]
        public void Resolve_AutoPath_FallsIntoLogsFolder()
        {
            var ok = ProfileDumpWriter.TryResolveDumpPath("auto", out var absPath, out var error);

            Assert.IsTrue(ok, error);
            StringAssert.StartsWith(ProfileDumpWriter.ProjectRoot(), absPath);
            StringAssert.Contains($"{Path.DirectorySeparatorChar}Logs{Path.DirectorySeparatorChar}", absPath);
            StringAssert.StartsWith("profile_analyze_", Path.GetFileName(absPath));
        }

        [Test]
        public void Resolve_RelativePathInsideProject_Ok()
        {
            var ok = ProfileDumpWriter.TryResolveDumpPath("Logs" + Path.DirectorySeparatorChar + "x.txt", out var absPath, out var error);

            Assert.IsTrue(ok, error);
            StringAssert.StartsWith(ProfileDumpWriter.ProjectRoot(), absPath);
        }

        [Test]
        public void Resolve_AbsolutePathInsideProject_Ok()
        {
            var inside = Path.Combine(ProfileDumpWriter.ProjectRoot(), "Logs", "abs_dump.txt");

            Assert.IsTrue(ProfileDumpWriter.TryResolveDumpPath(inside, out _, out var error), error);
        }

        [Test]
        public void Resolve_DotDotEscape_Rejected()
        {
            Assert.IsFalse(ProfileDumpWriter.TryResolveDumpPath("..\\evil.txt", out _, out var error));
            Assert.IsNotNull(error);
            StringAssert.Contains("escapes", error);
        }

        [Test]
        public void Resolve_AbsolutePathOutsideProject_Rejected()
        {
            var outside = Path.Combine(Path.GetTempPath(), "evil_dump.txt");

            Assert.IsFalse(ProfileDumpWriter.TryResolveDumpPath(outside, out _, out var error));
            StringAssert.Contains("escapes", error);
        }

        [Test]
        public void Render_ContainsSectionsAndFullTable()
        {
            var root = N2("Main Thread", 100, 0.5,
                N2("Player.LateUpdate", 80, 1,
                    NG("EnemyAI.Repath", 44, 41, 786432, 1)));
            var detail = ProfilerFrameAnalyzer.AnalyzeFrame(new FrameRecord
            {
                frame_index = 41297,
                frame_ms = 100,
                gpu_ms = 12,
                root = root
            });

            var result = new ProfileAnalyzeResult
            {
                success = true,
                capture = new ProfileCaptureInfo
                {
                    frames_scanned = 10, first_frame = 1, last_frame = 10,
                    unity_version = "test", is_recording = true
                },
                window = new ProfileWindowStats { min_ms = 10, avg_ms = 20, max_ms = 100 },
                worst_frames = new List<FrameDetail> { detail }
            };

            var text = ProfileDumpWriter.RenderReport(result);

            StringAssert.Contains("Hot path", text);
            StringAssert.Contains("Player.LateUpdate", text);
            StringAssert.Contains("Self-Time Top", text);
            StringAssert.Contains("GC allocations", text);
            StringAssert.Contains("full marker aggregate table", text);
            StringAssert.Contains("Reading guide", text);
            StringAssert.Contains("EnemyAI.Repath", text);
        }

        [Test]
        public void Write_CreatesFileAndSetsDumpPath()
        {
            _fileToCleanup = Path.Combine(ProfileDumpWriter.ProjectRoot(), "Logs",
                "unit_test_dump_" + Guid.NewGuid().ToString("N") + ".txt");
            var relInput = "Logs/" + Path.GetFileName(_fileToCleanup);

            var result = new ProfileAnalyzeResult { success = true };
            ProfileDumpWriter.TryWriteDump(relInput, result);

            Assert.IsNull(result.dump_error, result.dump_error);
            Assert.AreEqual(_fileToCleanup, result.dump_path);
            Assert.IsTrue(File.Exists(_fileToCleanup));
        }

        [Test]
        public void Write_EscapingPath_SetsErrorDoesNotThrow()
        {
            var result = new ProfileAnalyzeResult { success = true };

            Assert.DoesNotThrow(() => ProfileDumpWriter.TryWriteDump("../evil.txt", result));
            Assert.IsNull(result.dump_path);
            Assert.IsNotNull(result.dump_error);
        }

        private static NodeRecord N2(string name, double total, double self, params NodeRecord[] children)
        {
            return new NodeRecord
            {
                name = name, total_ms = total, self_ms = self, calls = 1,
                children = children.ToList()
            };
        }

        private static NodeRecord NG(string name, double total, double self, double gc, long calls, params NodeRecord[] children)
        {
            return new NodeRecord
            {
                name = name, total_ms = total, self_ms = self, gc_bytes = gc, calls = calls,
                children = children.ToList()
            };
        }
    }
}
#endif
