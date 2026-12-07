#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Models;
using UnityUse.Runtime.Tasks;
using Debug = UnityEngine.Debug;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// 测试命令处理器 — 发现和运行用户项目中的 EditMode NUnit 测试。
    /// 基于 Unity TestRunnerApi v1.x（实例方法：RetrieveTestList / RegisterCallbacks / Execute）。
    /// PlayMode 暂不支持（域重载导致回调丢失）。
    /// </summary>
    internal static class TestCommands
    {
        private const string LogPrefix = "[UnityUse]";
        private const string ScanTestsMarker = "scan_test finished";
        private const string RunTestsMarker = "run_tests finished";

        private static TestRunnerApi CreateApi()
        {
            return ScriptableObject.CreateInstance<TestRunnerApi>();
        }

        /// <summary>Task 终态唯一口：Registry 先落真值，旧 marker 仅首次终态输出。</summary>
        private static void FinishTask(
            string taskId, string markerName, string taskStatus, object summary,
            string fullResultJson, string? errorType = null, string? errorMessage = null)
        {
            var first = TaskRegistry.Get(taskId) == null;
            if (first) PendingActionQueue.Complete(taskId);
            else first = TaskRegistry.Complete(taskId, taskStatus, summary, errorType, errorMessage);
            if (first)
                Debug.Log($"{LogPrefix} ===== {markerName}: {fullResultJson} =====");
        }

        private static object ScanSummary(ScanTestsResult result) => new
        {
            result.success,
            result.error,
            assembly_count = result.assemblies.Count,
            result.total_test_count,
            compile_error_count = result.compile_errors?.Count ?? 0,
        };

        /// <summary>任务终态摘要里携带的失败明细条数上限；完整列表在 legacy marker JSON 里。</summary>
        private const int MaxFailuresInSummary = 5;

        /// <summary>
        /// run_tests 的任务终态摘要（status --task-id / Registry 记录的 result）。
        /// NU-128：终态此前只有计数，失败明细只在 legacy marker 一行超长日志里——
        /// pull twin 应自足，失败明细前几条随终态携带；被截断时给取全量的指针。
        /// JObject 组装以保持"键只在有值时出现"（绿跑无 failures 键，非 null 噪音）。
        /// </summary>
        internal static object RunSummary(TestRunResultData result)
        {
            var summary = new JObject
            {
                ["passed"] = result.passed,
                ["failed"] = result.failed,
                ["skipped"] = result.skipped,
                ["total"] = result.total,
                ["duration_ms"] = result.duration_ms,
            };
            if (!string.IsNullOrEmpty(result.note)) summary["note"] = result.note;
            if (!string.IsNullOrEmpty(result.warning)) summary["warning"] = result.warning;
            if (result.failures is { Count: > 0 })
            {
                var failures = new JArray();
                foreach (var f in result.failures.Take(MaxFailuresInSummary))
                {
                    failures.Add(new JObject
                    {
                        ["name"] = f.name,
                        ["result_state"] = f.result_state,
                        ["message"] = TruncateOneLine(f.message, 300),
                        ["stack_trace"] = TruncateOneLine(f.stack_trace, 200),
                    });
                }
                summary["failures"] = failures;
                if (result.failures.Count > MaxFailuresInSummary)
                    summary["full_list"] = $"{result.failures.Count - MaxFailuresInSummary} more — UnityUse get_logs "
                        + "--count=1 --filter 'run_tests finished' --since <this command's envelope timestamp>";
            }
            return summary;
        }

        /// <summary>摘要用单行化：换行/制表符折空格、连续空白折叠、超长截断（完整原文在 marker JSON）。</summary>
        private static string TruncateOneLine(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var one = text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            while (one.Contains("  ")) one = one.Replace("  ", " ");
            return one.Length <= max ? one : one.Substring(0, max) + "…";
        }

        // ──────────────────────────────────────────────
        // run_tests / scan_test 的异步启动与看门狗机制
        // ──────────────────────────────────────────────

        private const string KindRunTests = "run_tests";
        private const string KindScanTest = "scan_test";

        /// <summary>
        /// 意图统一登记到 PendingActionQueue（域重载后按恢复矩阵处理）。
        /// 不能用 EditorApplication.delayCall：窗口失焦时可能不触发（薛定谔 bug，见 SceneCommands）。
        /// run_tests：执行器真正启动测试运行（异步回调完成时 Complete），域重载按 abort-marker 输出终态。
        /// scan_test：执行器是"看门狗"——扫描由 RetrieveTestList 回调驱动（不经队列），
        /// 意图保持挂起仅为域重载导致回调丢失时能输出 abort marker。
        /// 用 [InitializeOnLoadMethod] 注册：保证首次 update Tick 前执行器必然就绪。
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RegisterPendingExecutors()
        {
            PendingActionQueue.RegisterExecutor(KindRunTests, ExecuteRunTestsIntent);
            PendingActionQueue.RegisterExecutor(KindScanTest, _ => true);
        }

        // ──────────────────────────────────────────────
        // scan_test
        // ──────────────────────────────────────────────

        /// <summary>
        /// 扫描项目中的测试。立即返回 stub，
        /// 实际扫描通过 RetrieveTestList 异步回调执行（帧驱动，不阻塞主线程），
        /// 完成后通过 Debug.Log 输出 marker JSON。
        /// Agent 使用 get_logs --since <响应信封 timestamp> --filter "scan_test finished" 轮询结果。
        /// </summary>
        public static ScanTestsStartedResult ScanTests(string? parametersJson)
        {
            // 解析参数
            string testMode = "edit";
            string? assemblyName = null;
            string? categoryName = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonConvert.DeserializeObject<ScanTestsParams>(parametersJson!);
                if (parsed != null)
                {
                    testMode = (parsed.test_mode ?? "edit").ToLowerInvariant();
                    assemblyName = parsed.assembly_name;
                    categoryName = parsed.category_name;
                }
            }


            // 确定要扫描的模式列表
            var modes = new List<(TestMode unityMode, string label)>();
            switch (testMode)
            {
                case "edit":
                    modes.Add((TestMode.EditMode, "edit"));
                    break;
                case "play":
                    modes.Add((TestMode.PlayMode, "play"));
                    break;
                case "both":
                    modes.Add((TestMode.EditMode, "edit"));
                    modes.Add((TestMode.PlayMode, "play"));
                    break;
                default:
                    return new ScanTestsStartedResult
                    {
                        success = false,
                        status = "error",
                        message = $"Unknown test_mode '{testMode}'. Supported values: edit, play, both.",
                    };
            }

            // RetrieveTestList 的回调是帧驱动异步的（EditorApplication.update 逐帧推进），
            // 回调在之后的某一帧才触发——不能同步等待，会死锁。
            // 正确做法：在回调中完成遍历后打 marker log，让 Agent 通过 get_logs 轮询。
            // 多模式时需要等待所有回调完成后再打一个合并的 marker。
            var pendingModes = modes.Count;
            var partialResults = new List<ScanTestsResult>();
            var markerLock = new object();

            // Task + PAQ 共用 ID；扫描在 handler 内显式 Start（副作用先于 PAQ Tick）。
            var watchdogId = TaskRegistry.Schedule(KindScanTest);
            PendingActionQueue.Enqueue(watchdogId, KindScanTest, parametersJson,
                PendingActionQueue.PolicyAbortMarker, ScanTestsMarker);
            TaskRegistry.Start(watchdogId);
            TaskRegistry.SetPhase(watchdogId, "waiting_for_compile");

            // 等待编译沉降后再 RetrieveTestList：紧跟 refresh_assets 的扫描同样可能
            // 读到旧程序集的测试树（无守卫的旧路径）。超时则尽最大努力照常扫描。
            EditorCompileGate.RunWhenSettled(() =>
            {
                try
                {
                    foreach (var (unityMode, label) in modes)
                    {
                        var capturedLabel = label;
                        var api = CreateApi();
                        api.RetrieveTestList(unityMode, testTree =>
                        {
                        ScanTestsResult partialResult;
                        try
                        {
                            partialResult = WalkTestTree(testTree, assemblyName, categoryName, capturedLabel);
                            partialResult.success = true;
                        }
                        catch (Exception ex)
                        {
                            partialResult = new ScanTestsResult
                            {
                                success = false,
                                error = $"Failed to walk test tree ({capturedLabel}): {ex.Message}",
                            };
                        }

                        lock (markerLock)
                        {
                            partialResults.Add(partialResult);
                            pendingModes--;

                            if (pendingModes == 0)
                            {
                                // 所有模式扫描完毕，合并结果并输出一个 marker
                                var merged = MergeScanResults(partialResults);
                                merged.task_id = watchdogId;
                                var resultJson = JsonConvert.SerializeObject(merged,
                                    new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
                                FinishTask(watchdogId, ScanTestsMarker,
                                    merged.success ? TaskRegistry.StatusCompleted : TaskRegistry.StatusFailed,
                                    ScanSummary(merged), resultJson,
                                    merged.success ? null : "scan_failed", merged.error);
                            }
                        }
                    });
                    }
                }
                catch (Exception ex)
                {
                    // 启动失败也走 marker 终态（stub 可能已返回 started，Agent 靠 marker 拿结果）
                    var failed = new ScanTestsResult
                    {
                        task_id = watchdogId,
                        success = false,
                        error = $"Failed to start test scan: {ex.Message}",
                    };
                    FinishTask(watchdogId, ScanTestsMarker, TaskRegistry.StatusFailed,
                        ScanSummary(failed), JsonConvert.SerializeObject(failed),
                        "scan_start_failed", failed.error);
                }
            });

            var modeLabel = testMode == "both" ? "edit + play" : testMode;
            return new ScanTestsStartedResult
            {
                success = true,
                status = "started",
                task_id = watchdogId,
                completion_marker = $"task completed id={watchdogId}",
                message = $"Test scan started (mode: {modeLabel}). Wait for task completed id={watchdogId} " +
                          "or query status --task-id.",
            };
        }

        /// <summary>
        /// 合并多个模式的 ScanTestsResult 为一个
        /// </summary>
        private static ScanTestsResult MergeScanResults(List<ScanTestsResult> partials)
        {
            var merged = new ScanTestsResult { success = true };

            foreach (var p in partials)
            {
                if (!p.success)
                {
                    merged.success = false;
                    merged.error = (merged.error != null ? merged.error + "; " : "") + p.error;
                }

                foreach (var asm in p.assemblies)
                {
                    merged.assemblies.Add(asm);
                    merged.total_test_count += asm.test_count;
                }
            }

            // D9 假绿防线（2026-10-30 评测）：编译失败的测试程序集被 TestRunner 静默隐藏
            // （真实事故：asmdef 首编失败，scan 列表不含它、无任何提示）。把台账里的
            // 错误程序集附上，与 assemblies 列表互补——"存在但没编出来"从此可见。
            // 先惰性清扫 + 归因分类（NU-56，2026-11-25）：本轮因上游失败被跳过的程序集列为
            // blocked_by=根因、error_count=0——把历史失败报成当前失败，与漏报同样把 agent 带偏。
            var ledgerStatus = CompileErrorLedger.Status();
            if (ledgerStatus.Failed.Count > 0 || ledgerStatus.Blocked.Count > 0)
            {
                merged.compile_errors = new List<ScanCompileErrorInfo>();
                foreach (var failure in ledgerStatus.Failed)
                    merged.compile_errors.Add(new ScanCompileErrorInfo
                    {
                        assembly = failure.Assembly,
                        error_count = failure.Count,
                        first_error = failure.First,
                    });
                foreach (var blocked in ledgerStatus.Blocked)
                    merged.compile_errors.Add(new ScanCompileErrorInfo
                    {
                        assembly = blocked.Assembly,
                        error_count = 0,
                        first_error = "not compiled in the last compile round — skipped because upstream dependency '" +
                                      string.Join("', '", blocked.BlockedBy) + "' failed to compile. Fix that first; " +
                                      "this assembly's own sources were not compiled this round.",
                        blocked_by = string.Join(", ", blocked.BlockedBy),
                    });
            }

            return merged;
        }

        /// <summary>
        /// 遍历 ITestAdaptor 树，构建 ScanTestsResult。
        /// 使用 assemblyName / categoryName 做客户端侧过滤（RetrieveTestList 不支持 Filter）。
        /// </summary>
        private static ScanTestsResult WalkTestTree(ITestAdaptor root, string? assemblyName, string? categoryName, string testModeLabel)
        {
            var result = new ScanTestsResult();
            if (!root.HasChildren) return result;

            foreach (var child in root.Children)
            {
                // 第一层子节点 → 程序集（IsSuite 为 true，包含子节点）
                if (child.IsSuite && child.HasChildren)
                {
                    // 客户端侧过滤：程序集名称（去掉 .dll 后缀比较）
                    if (assemblyName != null)
                    {
                        var nodeName = StripDllSuffix(child.Name);
                        if (!string.Equals(nodeName, assemblyName, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }

                    var asmInfo = WalkAssembly(child, categoryName, testModeLabel);
                    if (asmInfo.test_count > 0 || asmInfo.fixtures.Count > 0)
                    {
                        result.assemblies.Add(asmInfo);
                        result.total_test_count += asmInfo.test_count;
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 剥掉程序集节点名的 .dll 后缀（如 "UnityMcp.Runtime.Tests.dll" → "UnityMcp.Runtime.Tests"）
        /// </summary>
        private static string StripDllSuffix(string name)
        {
            if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                return name.Substring(0, name.Length - 4);
            return name;
        }

        private static ScanTestsAssemblyInfo WalkAssembly(ITestAdaptor assembly, string? categoryName, string testModeLabel)
        {
            var info = new ScanTestsAssemblyInfo
            {
                name = StripDllSuffix(assembly.Name),
                test_mode = testModeLabel,
            };

            if (assembly.HasChildren)
            {
                foreach (var child in assembly.Children)
                {
                    if (child.IsSuite && child.HasChildren)
                    {
                        WalkSuiteForFixtures(child, categoryName, info.fixtures);
                    }
                }
            }

            info.test_count = info.fixtures.Sum(f => f.test_count);
            return info;
        }

        /// <summary>
        /// 递归下钻命名空间 suite 层，找到真正的 fixture。
        /// 判定逻辑：如果某个 suite 节点的 children 中包含非 suite 叶子（IsSuite=false），
        /// 则该节点是 fixture；否则是命名空间，继续向子节点递归。
        /// </summary>
        private static void WalkSuiteForFixtures(ITestAdaptor suite, string? categoryName, List<ScanTestsFixtureInfo> fixtures)
        {
            if (!suite.HasChildren) return;

            // 检查是否包含非 suite 的叶子节点 → 这是 fixture
            bool hasNonSuiteChild = suite.Children.Any(c => !c.IsSuite);

            if (hasNonSuiteChild)
            {
                // Category 过滤
                if (categoryName != null)
                {
                    var cats = suite.Categories ?? Array.Empty<string>();
                    if (!cats.Any(c => string.Equals(c, categoryName, StringComparison.OrdinalIgnoreCase)))
                        return;
                }

                fixtures.Add(WalkFixture(suite));
            }
            else
            {
                // 纯命名空间层 → 继续下钻
                foreach (var child in suite.Children)
                {
                    if (child.IsSuite && child.HasChildren)
                    {
                        WalkSuiteForFixtures(child, categoryName, fixtures);
                    }
                }
            }
        }

        private static ScanTestsFixtureInfo WalkFixture(ITestAdaptor fixture)
        {
            var info = new ScanTestsFixtureInfo
            {
                name = fixture.Name,
                full_name = fixture.FullName ?? fixture.Name,
                test_count = fixture.TestCaseCount,
                categories = (fixture.Categories ?? Array.Empty<string>()).ToList(),
            };

            if (fixture.HasChildren)
            {
                foreach (var child in fixture.Children)
                {
                    // 叶子节点 → 测试用例
                    if (!child.IsSuite && !child.HasChildren)
                    {
                        info.tests.Add(new ScanTestsTestInfo
                        {
                            name = child.Name,
                            full_name = child.FullName ?? child.Name,
                            categories = (child.Categories ?? Array.Empty<string>()).ToList(),
                        });
                    }
                    // 参数化测试的中间节点（有子节点但不是 suite）
                    else if (!child.IsSuite && child.HasChildren)
                    {
                        WalkParameterizedTest(child, info.tests);
                    }
                }
            }

            return info;
        }

        /// <summary>
        /// 处理参数化测试（TestCase/TestCaseSource）的中间节点
        /// </summary>
        private static void WalkParameterizedTest(ITestAdaptor node, List<ScanTestsTestInfo> tests)
        {
            if (!node.HasChildren) return;

            foreach (var child in node.Children)
            {
                if (!child.IsSuite)
                {
                    tests.Add(new ScanTestsTestInfo
                    {
                        name = child.Name,
                        full_name = child.FullName ?? child.Name,
                        categories = (child.Categories ?? Array.Empty<string>()).ToList(),
                    });
                }
            }
        }

        // ──────────────────────────────────────────────
        // run_tests
        // ──────────────────────────────────────────────

        /// <summary>
        /// 运行 EditMode 测试。立即返回 stub，
        /// 意图登记到 PendingActionQueue 后由 EditorApplication.update 空闲时启动（窗口失焦也能触发；
        /// 域重载导致中断时按 abort-marker 输出终态 marker）。
        /// 完成后通过 Debug.Log 输出 marker JSON。
        /// Agent 使用 get_logs --since <响应信封 timestamp> --filter "run_tests finished" 轮询结果。
        /// </summary>
        public static RunTestsResult RunTests(string? parametersJson)
        {
            // 仅解析 test_mode 做校验；完整负载原样入队，由执行器重建 Filter
            string testMode = "edit";

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonConvert.DeserializeObject<RunTestsParams>(parametersJson!);
                if (parsed != null)
                {
                    testMode = (parsed.test_mode ?? "edit").ToLowerInvariant();
                }
            }

            // PlayMode 暂不支持
            if (testMode != "edit")
            {
                return new RunTestsResult
                {
                    success = false,
                    status = "error",
                    message = "PlayMode test support is not yet implemented. Only test_mode=\"edit\" is currently supported.",
                    error_type = "playmode_unsupported",
                };
            }

            // 脏场景预检：UTF 的测试管线里有 SaveModiedSceneTask，会弹阻塞式
            // "保存场景？"对话框（主循环冻结、管道超时、Agent 干等——真实踩坑两次）。
            // UTF 没有关闭该对话框的公开开关，这里在入队前显式拒绝并给出指引，
            // 不替用户决定保存/放弃。如需保存：execute_script 里调
            // EditorSceneManager.SaveOpenScenes()（保存全部打开场景）。
            var activeScene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            if (activeScene.isDirty)
            {
                return new RunTestsResult
                {
                    success = false,
                    status = "error",
                    message = "Active scene '" + activeScene.name + "' has unsaved changes. Unity's test " +
                              "runner would show a BLOCKING save dialog (freezes the editor until a human " +
                              "answers; CLI calls time out). Save or discard the scene first, then retry. " +
                              "To save deliberately: execute_script with " +
                              "\"using UnityEditor.SceneManagement; EditorSceneManager.SaveOpenScenes();\"",
                    error_type = "dirty_scene",
                };
            }


            // 只登记意图，真正的测试启动由 PendingActionQueue 异步执行（立即返回避免阻塞管道通信）
            var taskId = TaskRegistry.Schedule(KindRunTests);
            PendingActionQueue.Enqueue(taskId, KindRunTests, parametersJson,
                PendingActionQueue.PolicyAbortMarker, RunTestsMarker);

            return new RunTestsResult
            {
                success = true,
                status = "started",
                task_id = taskId,
                completion_marker = $"task completed id={taskId}",
                message = $"Test run started (EditMode). Wait for task completed id={taskId} " +
                          "or query status --task-id.",
            };
        }

        /// <summary>run_tests 执行器：从意图负载重建 Filter 并启动测试。返回 true（挂起直到 RunFinished 时 Complete）。</summary>
        private static bool ExecuteRunTestsIntent(PendingActionQueue.PendingIntent intent)
        {
            string? assemblyName = null;
            string? fixtureName = null;
            string? testName = null;
            string? categoryName = null;
            var includeToolTests = false;
            var force = false;

            if (!string.IsNullOrEmpty(intent.payloadJson))
            {
                var parsed = JsonConvert.DeserializeObject<RunTestsParams>(intent.payloadJson!);
                if (parsed != null)
                {
                    assemblyName = parsed.assembly_name;
                    fixtureName = parsed.fixture_name;
                    testName = parsed.test_name;
                    categoryName = parsed.category_name;
                    includeToolTests = parsed.include_tool_tests;
                    force = parsed.force;
                }
            }

            var filter = new Filter
            {
                testMode = TestMode.EditMode,
                assemblyNames = assemblyName != null ? new[] { assemblyName } : null,
                testNames = testName != null ? new[] { testName } : null,
                categoryNames = categoryName != null ? new[] { categoryName } : null,
                groupNames = fixtureName != null ? new[] { $"^{Regex.Escape(fixtureName)}(\\..*)?$" } : null,
            };

            // 默认作用域（2026-10-09）：裸 run_tests（无任何过滤参数且未显式 --include-tool-tests）
            // 排除工具包自有测试程序集——项目侧 agent 不该为工具包自身的环境敏感失败买单
            // （BioMed 实测 333 例中 8 败全是工具包测试的假警报）。显式指定过滤参数 = 知情，不二次过滤。
            string? scopeNote = null;
            var isBareRun = assemblyName == null && fixtureName == null && testName == null && categoryName == null;
            if (isBareRun && !includeToolTests)
            {
                var (includedAssemblies, excludedCount) = BuildProjectScopeAssemblies();
                if (excludedCount > 0)
                {
                    // included 为空（纯工具包工程）时保持 null 默认全量——此时排除毫无意义
                    if (includedAssemblies.Count > 0)
                    {
                        filter.assemblyNames = includedAssemblies.ToArray();
                    }
                    else
                    {
                        excludedCount = 0;
                    }
                }
                if (excludedCount > 0)
                {
                    scopeNote = $"tool package tests excluded ({excludedCount} assemblies) — pass --include-tool-tests to include";
                    Debug.Log($"{LogPrefix} {scopeNote}");
                }
            }

            // 等待编译/域重载沉降后再启动：紧跟 refresh_assets 的运行若在编译前置位
            // 的同帧窗口里启动，会跑出旧程序集的用例（agent 反馈 28 例而非 32 例）。
            // 意图保持挂起（返回 true）；沉降后 ExecuteTestRun 启动、RunFinished 时 Complete。
            // 等待期间若域重载：started+abort-marker 恢复策略输出终态，Agent 重试即可。
            var intentId = intent.id;
            TaskRegistry.SetPhase(intentId, "waiting_for_compile");
            EditorCompileGate.RunWhenSettled(
                () =>
                {
                    // 台账惰性清扫（程序集被删除 + R1b 引用文件被删除的死锁边）+ 归因分类——查询前执行
                    var ledgerStatus = CompileErrorLedger.Status();

                    // NU-56（2026-11-25）：目标程序集若是"本轮因上游失败被跳过"，它自身可能早已修好——
                    // 沿用 "failed to compile" 文案会把 agent 派去改错误的文件。仍然拒绝启动（它的 dll
                    // 是旧的，跑出来的绿不代表当前源码），但指向真正的阻塞点。
                    if (!force && assemblyName != null &&
                        ledgerStatus.Blocked.FirstOrDefault(b => b.Assembly == assemblyName) is { } blockedTarget)
                    {
                        var root = blockedTarget.BlockedBy[0];
                        var rootFirst = CompileErrorLedger.TryGet(root, out _, out var rootFirstErr) ? rootFirstErr : "";
                        var compileFailResult = new TestRunResultData
                        {
                            task_id = intentId,
                            passed = 0,
                            failed = 1,
                            skipped = 0,
                            total = 0,
                            duration_ms = 0,
                            failures = new List<TestFailureData>
                            {
                                new() { name = "<internal>", message = CompileBlockedMessage(assemblyName, root, rootFirst), stack_trace = "" },
                            },
                        };
                        FinishTask(intentId, RunTestsMarker, TaskRegistry.StatusFailed,
                            RunSummary(compileFailResult), JsonConvert.SerializeObject(compileFailResult),
                            "compile_failed", compileFailResult.failures![0].message); // 词表不变：动作仍是"修编译再重试"，区别在文案
                        return;
                    }

                    // D9 假绿防线（2026-10-30 评测）：编译沉降后先查错误台账——目标程序集
                    // 挂了 TestRunner 根本看不见它，total:0 会被当成"全绿"。此处直接报错终态。
                    // --force 为知情逃生口（R1a，2026-10-30 消费侧验收：与 dll 时效守卫同语义）
                    if (!force && assemblyName != null &&
                        ledgerStatus.Failed.FirstOrDefault(f => f.Assembly == assemblyName) is { } failedTarget)
                    {
                        var errCount = failedTarget.Count;
                        var firstErr = failedTarget.First;
                        var compileFailResult = new TestRunResultData
                        {
                            task_id = intentId,
                            passed = 0,
                            failed = 1,
                            skipped = 0,
                            total = 0,
                            duration_ms = 0,
                            failures = new List<TestFailureData>
                            {
                                new() { name = "<internal>", message = $"Test run NOT started: target assembly '{assemblyName}' failed to compile ({errCount} error(s), first: {firstErr}). The runner cannot see it — total:0 would be FAKE GREEN. Fix the compile errors (refresh_assets + get_logs --level=error), then retry — or pass --force to run whatever the runner can still see.", stack_trace = "" },
                            },
                        };
                        FinishTask(intentId, RunTestsMarker, TaskRegistry.StatusFailed,
                            RunSummary(compileFailResult), JsonConvert.SerializeObject(compileFailResult),
                            "compile_failed", compileFailResult.failures![0].message);
                        return;
                    }

                    // D9-R1（2026-10-30 复审热修）：dll 时效守卫——作用域内每个程序集的已编译
                    // dll 不得旧于其任何源文件。堵台账的两个盲区：①编辑器重启清空内存态后
                    // 旧 dll + 坏源码仍在（runner 加载陈旧 dll 跑旧测试，得到带数字的假绿）；
                    // ②后台自动文件发现未发生，或编译/重载被模态、同步任务、锁等阻断。
                    // --force 为知情逃生口。
                    if (!force)
                    {
                        var stale = FindStaleAssemblies(filter.assemblyNames);
                        if (stale.Count > 0)
                        {
                            var staleResult = new TestRunResultData
                            {
                                task_id = intentId,
                                passed = 0,
                                failed = 1,
                                skipped = 0,
                                total = 0,
                                duration_ms = 0,
                                failures = new List<TestFailureData>
                                {
                                    new() { name = "<internal>", message = $"Test run NOT started: compiled dll is older than source files for: {string.Join(", ", stale)}. A compile is pending/failed or an assembly-reload lock is held — the runner would load the STALE dll and report old tests as green. Run refresh_assets, wait for its task to complete, then retry. If refresh stalls, check for a modal dialog, synchronous import, compile activity, Play state, or assembly-reload locks. Pass --force to run the possibly-stale tests anyway.", stack_trace = "" },
                                },
                            };
                            FinishTask(intentId, RunTestsMarker, TaskRegistry.StatusFailed,
                                RunSummary(staleResult), JsonConvert.SerializeObject(staleResult),
                                "stale_dll", staleResult.failures![0].message);
                            return;
                        }
                    }

                    // 启动失败时 ExecuteTestRun 已写 failed 终态；成功则保持挂起等 RunFinished。
                    ExecuteTestRun(filter, intentId, scopeNote);
                },
                onTimeout: () =>
                {
                    var timeoutResult = new TestRunResultData
                    {
                        task_id = intentId,
                        passed = 0,
                        failed = 1,
                        skipped = 0,
                        total = 0,
                        duration_ms = 0,
                        failures = new List<TestFailureData>
                        {
                            new() { name = "<internal>", message = "Test run deferred: compilation did not settle within 120s", stack_trace = "" },
                        },
                    };
                    FinishTask(intentId, RunTestsMarker, TaskRegistry.StatusFailed,
                        RunSummary(timeoutResult), JsonConvert.SerializeObject(timeoutResult),
                        "compile_settle_timeout", timeoutResult.failures![0].message);
                });
            return true;
        }

        /// <summary>
        /// run_tests 编译门禁文案（NU-56）：目标程序集本轮因上游失败被跳过。它自身可能早已修好——
        /// 仍拒绝启动（dll 是旧的，跑出来的绿不代表当前源码），但指向真正的阻塞点。
        /// </summary>
        internal static string CompileBlockedMessage(string assemblyName, string root, string rootFirst) =>
            $"Test run NOT started: target assembly '{assemblyName}' was NOT compiled in the last compile round — " +
            $"it was skipped because its upstream dependency '{root}' failed to compile (first: {rootFirst}). " +
            $"'{assemblyName}' itself may already be fixed. Fix '{root}' first " +
            "(refresh_assets + get_logs --level=error), then retry — or pass --force to run whatever the " +
            "runner can still see (the previously compiled dll).";

        /// <summary>
        /// D9-R1 dll 时效守卫的实现：返回作用域内"有源文件晚于其已编入内容"的程序集名。
        /// 截止线由 CompileWindowLedger 给出（产出/验证当前 dll 那次构建的起点；无有效记录回退
        /// dll mtime）——内容相同的改动经一次构建确认后不再判 stale（Bee 早截断不重写 dll），
        /// 编译进行中落盘的编辑判 stale 而不被更晚的 dll mtime 掩盖。racedFiles 非 null 时收集
        /// "编译进行中被改动"的源文件（程序集名 → 工程相对路径）。
        /// scopeNames 为 null 时检查全部程序集；dll 不存在的程序集跳过（未编译态由台账层负责披露）。
        /// </summary>
        internal static List<string> FindStaleAssemblies(string[]? scopeNames,
            Dictionary<string, List<string>>? racedFiles = null)
        {
            var stale = new List<string>();
            var projectRoot = System.IO.Directory.GetParent(UnityEngine.Application.dataPath)!.FullName;
            var windows = CompileWindowLedger.LoadAll();
            foreach (var asm in UnityEditor.Compilation.CompilationPipeline.GetAssemblies())
            {
                if (scopeNames != null && !scopeNames.Contains(asm.name)) continue;
                var dll = System.IO.Path.Combine(projectRoot, "Library", "ScriptAssemblies", asm.name + ".dll");
                if (!System.IO.File.Exists(dll)) continue;
                var dllTime = System.IO.File.GetLastWriteTimeUtc(dll);
                windows.TryGetValue(asm.name, out var window);
                var isStale = false;
                foreach (var src in asm.sourceFiles)
                {
                    var full = System.IO.Path.Combine(projectRoot, src);
                    if (!System.IO.File.Exists(full)) continue;
                    var freshness = CompileWindowLedger.Classify(System.IO.File.GetLastWriteTimeUtc(full), window, dllTime);
                    if (freshness == CompileWindowLedger.SourceFreshness.Compiled) continue;
                    isStale = true;
                    if (racedFiles == null) break;
                    if (freshness != CompileWindowLedger.SourceFreshness.Raced) continue;
                    if (!racedFiles.TryGetValue(asm.name, out var files))
                        racedFiles[asm.name] = files = new List<string>();
                    files.Add(src);
                }
                if (isStale) stale.Add(asm.name);
            }
            return stale;
        }

        /// <summary>
        /// 默认作用域的程序集清单：全部测试程序集（引用 nunit 的脚本程序集）中排除
        /// 工具包自有的那些。工具包根目录从本程序集自身的源码路径推导（宿主工程的
        /// junction 名各不相同——com.cybermaestro.unityuse / unity_use_package 等，不硬编码）。
        /// 返回 (项目侧程序集名列表, 被排除数量)。
        /// </summary>
        internal static (List<string> included, int excludedCount) BuildProjectScopeAssemblies()
        {
            var scriptAssemblies = UnityEditor.Compilation.CompilationPipeline.GetAssemblies();

            // 工具包根：本类所在程序集的任一源文件 "Packages/<pkg>/..." 前缀
            string? toolRoot = null;
            var selfName = typeof(TestCommands).Assembly.GetName().Name;
            foreach (var asm in scriptAssemblies)
            {
                if (!string.Equals(asm.name, selfName, StringComparison.Ordinal)) continue;
                foreach (var source in asm.sourceFiles)
                {
                    const string packagesPrefix = "Packages/";
                    if (source.StartsWith(packagesPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        // "Packages/<pkg>/rest..." → 保留到第二个 '/'
                        var firstSlash = source.IndexOf('/', packagesPrefix.Length);
                        if (firstSlash > 0)
                        {
                            toolRoot = source.Substring(0, firstSlash);
                        }
                    }
                    else
                    {
                        // 工具包以源码形态不在 Packages 下（理论不发生）：不做排除
                        toolRoot = "";
                    }
                    break;
                }
                break;
            }

            var included = new List<string>();
            var excluded = 0;
            if (string.IsNullOrEmpty(toolRoot)) return (included, 0);

            foreach (var asm in scriptAssemblies)
            {
                // 测试程序集判定：引用 nunit.framework（2022.3 的 Assembly 无 precompiledReferences，
                // allReferences 含被引用程序集的路径/名称，nunit.framework.dll 命中即测试程序集）
                if (asm.allReferences == null ||
                    !asm.allReferences.Any(r => r.EndsWith("nunit.framework.dll", StringComparison.OrdinalIgnoreCase)))
                {
                    continue; // 非测试程序集（不引 nunit）不参与作用域
                }

                if (asm.sourceFiles != null &&
                    asm.sourceFiles.Any(s => s.StartsWith(toolRoot + "/", StringComparison.OrdinalIgnoreCase)))
                {
                    excluded++;
                }
                else
                {
                    included.Add(asm.name);
                }
            }
            return (included, excluded);
        }

        /// <summary>实际启动测试运行。启动成功返回 true（挂起，RunFinished 回调 Complete）；启动异常输出错误 marker 并返回 false。
        /// scopeNote 非空时随完成 marker 输出（默认作用域的排除提示行）。</summary>
        private static bool ExecuteTestRun(Filter filter, string intentId, string? scopeNote = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            TaskRegistry.SetPhase(intentId, "running");
            var api = CreateApi();

            var callbacks = new RunTestsCallbacks(api, (resultData) =>
            {
                try
                {
                    resultData.task_id = intentId;
                    resultData.duration_ms = sw.Elapsed.TotalMilliseconds;
                    resultData.note = scopeNote;
                    // D9 假绿防线（兜底层）：0 匹配不等于全绿——编译失败会把整个程序集从
                    // runner 视野里藏掉。显式 test_name 过滤落空是正常用法，措辞区分两者。
                    if (resultData.total == 0)
                    {
                        resultData.warning = "0 tests matched — NOT a green run. A failed compile hides whole "
                            + "assemblies from the runner (check scan_test compile_errors / get_logs --level=error), "
                            + "or your --test_name/--fixture_name filter simply matched nothing.";
                    }
                    var resultJson = JsonConvert.SerializeObject(resultData,
                        new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
                    // NUnit 用例失败属于测试结果：runner 完成本身是 Task completed。
                    FinishTask(intentId, RunTestsMarker, TaskRegistry.StatusCompleted,
                        RunSummary(resultData), resultJson);
                }
                catch (Exception ex)
                {
                    var processingError = new TestRunResultData
                    {
                        task_id = intentId,
                        passed = 0,
                        failed = 1,
                        total = 0,
                        duration_ms = sw.Elapsed.TotalMilliseconds,
                        failures = new List<TestFailureData>
                        {
                            new() { name = "<internal>", message = $"Test finished but result processing failed: {ex.Message}", stack_trace = ex.StackTrace ?? "" },
                        },
                    };
                    FinishTask(intentId, RunTestsMarker, TaskRegistry.StatusFailed,
                        RunSummary(processingError), JsonConvert.SerializeObject(processingError),
                        "result_processing_failed", ex.Message);
                }
            });

            try
            {
                api.RegisterCallbacks(callbacks);
                api.Execute(new ExecutionSettings(filter));
                return true;
            }
            catch (Exception ex)
            {
                // 出错时也输出 marker，让 Agent 能检测到
                var errorResult = new TestRunResultData
                {
                    task_id = intentId,
                    passed = 0,
                    failed = 1,
                    skipped = 0,
                    total = 0,
                    duration_ms = sw.Elapsed.TotalMilliseconds,
                    failures = new List<TestFailureData>
                    {
                        new() { name = "<internal>", message = $"Test run failed to start: {ex.Message}", stack_trace = ex.StackTrace ?? "" },
                    },
                };
                FinishTask(intentId, RunTestsMarker, TaskRegistry.StatusFailed,
                    RunSummary(errorResult), JsonConvert.SerializeObject(errorResult),
                    "run_start_failed", ex.Message);
                return false;
            }
        }

        // ──────────────────────────────────────────────
        // ICallbacks 实现（inner class）
        // ──────────────────────────────────────────────

        /// <summary>
        /// TestRunnerApi 回调适配器 — 在 RunFinished 时收集结果并通过 Action 通知
        /// </summary>
        private class RunTestsCallbacks : ICallbacks
        {
            private readonly TestRunnerApi _api;
            private readonly Action<TestRunResultData> _onFinished;

            public RunTestsCallbacks(TestRunnerApi api, Action<TestRunResultData> onFinished)
            {
                _api = api;
                _onFinished = onFinished;
            }

            public void RunStarted(ITestAdaptor testsToRun) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                try
                {
                    _api.UnregisterCallbacks(this);
                }
                catch
                {
                    // 忽略注销失败
                }

                var data = WalkResultTree(result);
                if (data.failures == null)
                    data.failures = new List<TestFailureData>();

                _onFinished(data);
            }

            public void TestStarted(ITestAdaptor test) { }

            public void TestFinished(ITestResultAdaptor result)
            {
                // 每个测试完成时不做处理，在 RunFinished 中统一汇总
            }
        }

        /// <summary>
        /// 递归遍历 ITestResultAdaptor 树，收集测试运行结果
        /// </summary>
        private static TestRunResultData WalkResultTree(ITestResultAdaptor root)
        {
            var data = new TestRunResultData
            {
                passed = root.PassCount,
                failed = root.FailCount,
                skipped = root.SkipCount > 0 ? root.SkipCount : (root.InconclusiveCount > 0 ? root.InconclusiveCount : 0),
                total = root.AssertCount > 0 ? root.AssertCount : (root.PassCount + root.FailCount + root.SkipCount + root.InconclusiveCount),
                failures = CollectFailures(root),
            };

            // 按程序集分列用例计数（NU-87/D20 缓解）：根的直接子节点 = 程序集节点，
            // 其聚合计数即子树全量。结果非零但覆盖静默缩水时（被测包程序集没编出来），
            // 程序集级可见性让"少了哪个包"一眼可察
            if (root.HasChildren)
            {
                var assemblies = new List<TestAssemblyCount>();
                foreach (var child in root.Children)
                {
                    assemblies.Add(new TestAssemblyCount
                    {
                        name = child.Name,
                        passed = child.PassCount,
                        failed = child.FailCount,
                        skipped = child.SkipCount > 0 ? child.SkipCount : (child.InconclusiveCount > 0 ? child.InconclusiveCount : 0),
                        total = child.PassCount + child.FailCount + child.SkipCount + child.InconclusiveCount,
                    });
                }
                if (assemblies.Count > 0) data.assemblies = assemblies;
            }

            return data;
        }

        /// <summary>失败明细 message 截断上限（超长截断而非丢弃整条）</summary>
        private const int MaxFailureMessageChars = 2048;

        /// <summary>失败明细 stack_trace 截断上限</summary>
        private const int MaxFailureStackChars = 4096;

        /// <summary>
        /// 收集所有失败节点。NUnit 的 ResultState 形如 "Status[:Label]"——异常失败是
        /// "Failed:Error"、夹具 SetUp/TearDown 失败是 "Failed:SetUp"/"Failed:TearDown"、
        /// 中断是 "Failed:Cancelled"——必须按状态前缀判断；旧实现全等匹配四个字面量，
        /// 导致这些失败计入了 failed 聚合计数、明细却收不进 failures（"failed>0 但
        /// failures 空"的间歇性根源）。
        /// 套件节点（如 fixture SetUp 失败）在自身失败且子树未收集到任何明细时也会被
        /// 收集——只看叶子会丢夹具级失败；子测试已失败时不再收集父套件（防重复计数）。
        /// NU-133：两种套件此前被混为一谈——"仅因子测试失败而 Failed"的聚合套件
        /// （NUnit 的 message 固定为 "One or more child tests had errors"）与"自身另有
        /// 失败"的套件（SetUp/TearDown 异常、取消，message 是真实异常文本）。旧实现
        /// 判断前把 ResultState 剥了标签无法区分，子树有失败时连夹具自身失败一起丢——
        /// 夹具级失败被同夹具的红测试遮住，修红后才"冒出来"。现在聚合套件照旧不收
        /// （防重复计数），带自身失败的套件照收。Inconclusive 叶子一并附上
        /// （result_state 可区分），维持旧有行为但可识别。
        /// </summary>
        internal static List<TestFailureData> CollectFailures(ITestResultAdaptor node)
        {
            var failures = new List<TestFailureData>();

            bool Recurse(ITestResultAdaptor n)
            {
                bool subtreeHasFailure = false;
                foreach (var child in n.Children)
                {
                    if (Recurse(child)) subtreeHasFailure = true;
                }

                var status = n.ResultState ?? "";
                var colon = status.IndexOf(':');
                if (colon >= 0) status = status.Substring(0, colon);

                bool isFailure = string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(status, "Error", StringComparison.OrdinalIgnoreCase);
                bool isInconclusive = string.Equals(status, "Inconclusive", StringComparison.OrdinalIgnoreCase);

                bool aggregateOnly = isFailure && n.HasChildren &&
                                     (n.Message ?? "").StartsWith("One or more child tests had errors",
                                         StringComparison.Ordinal);

                bool collect = isFailure && (!subtreeHasFailure || !n.HasChildren || !aggregateOnly)
                               || (!n.HasChildren && isInconclusive);
                if (collect)
                {
                    failures.Add(new TestFailureData
                    {
                        name = n.FullName ?? n.Name,
                        result_state = n.ResultState ?? "",
                        message = Truncate(n.Message ?? "(no message)", MaxFailureMessageChars),
                        stack_trace = Truncate(n.StackTrace ?? "", MaxFailureStackChars),
                    });
                    return true;
                }

                return subtreeHasFailure;
            }

            Recurse(node);
            return failures;
        }

        private static string Truncate(string s, int maxChars)
        {
            if (s.Length <= maxChars) return s;
            return s.Substring(0, maxChars) + $"…(truncated, {s.Length} chars total)";
        }
    }

    // ──────────────────────────────────────────────
    // Unity 侧参数 / 结果模型（Newtonsoft + [Serializable]）
    // ──────────────────────────────────────────────

    #region Parameter Classes

    [Serializable]
    internal class ScanTestsParams
    {
        public string? test_mode = "edit";
        public string? assembly_name = null;
        public string? category_name = null;
    }

    [Serializable]
    internal class RunTestsParams
    {
        public string? test_mode = "edit";
        public string? assembly_name = null;
        public string? fixture_name = null;
        public string? test_name = null;
        public string? category_name = null;
        /// <summary>
        /// 裸 run_tests 默认排除工具包自有测试程序集（防止项目侧 agent 被无关失败干扰）；
        /// true 恢复全量。显式 --assembly/--fixture/--test/--category 视为知情，不受此开关影响。
        /// </summary>
        public bool include_tool_tests = false;
        /// <summary>
        /// D9-R1（2026-10-30）：true = 跳过 dll 时效守卫（源文件新于已编译 dll 时本会拒绝
        /// 执行——runner 会加载陈旧 dll 把旧测试跑成假绿）。知情逃生口，默认 false。
        /// </summary>
        public bool force = false;
    }

    #endregion

    #region Result Classes (scan_test)

    /// <summary>
    /// scan_test 即时响应（stub）—— 扫描通过 RetrieveTestList 帧驱动异步执行，结果打在 marker log 中
    /// </summary>
    [Serializable]
    internal class ScanTestsStartedResult
    {
        public bool success;
        public string status = "";
        public string task_id = "";
        public string completion_marker = "";
        public string message = "";
    }

    [Serializable]
    internal class ScanTestsResult
    {
        public bool success = false;
        public string task_id = "";
        public string? error = null;
        public List<ScanTestsAssemblyInfo> assemblies = new();
        public int total_test_count = 0;
        /// <summary>编译失败被 runner 静默隐藏的程序集（D9，2026-10-30）。null 时序列化省略。</summary>
        public List<ScanCompileErrorInfo>? compile_errors = null;
    }

    [Serializable]
    internal class ScanCompileErrorInfo
    {
        public string assembly = "";
        public int error_count = 0;
        public string first_error = "";
        /// <summary>NU-56：非空 = 该程序集本轮因上游失败被跳过（列阻塞它的根因），error_count 为 0。</summary>
        public string? blocked_by = null;
    }

    [Serializable]
    internal class ScanTestsAssemblyInfo
    {
        public string name = "";
        public string test_mode = "";
        public int test_count = 0;
        public List<ScanTestsFixtureInfo> fixtures = new();
    }

    [Serializable]
    internal class ScanTestsFixtureInfo
    {
        public string name = "";
        public string full_name = "";
        public int test_count = 0;
        public List<string> categories = new();
        public List<ScanTestsTestInfo> tests = new();
    }

    [Serializable]
    internal class ScanTestsTestInfo
    {
        public string name = "";
        public string full_name = "";
        public List<string> categories = new();
    }

    #endregion

    #region Result Classes (run_tests)

    /// <summary>
    /// run_tests 即时响应（stub）
    /// </summary>
    [Serializable]
    internal class RunTestsResult
    {
        public bool success;
        public string status = "";
        public string task_id = "";
        public string completion_marker = "";
        public string message = "";
        /// <summary>NU-142：同步预检拒绝的类型槽（dirty_scene / playmode_unsupported）。
        /// CLI 信封把它提升为 error.type，与 result.message 一起构成自足拒绝信封；
        /// started 路径留空（nullValueHandling 忽略）。</summary>
        public string? error_type;
    }

    /// <summary>
    /// 测试运行结果数据，嵌入 marker log JSON 中
    /// </summary>
    internal class TestRunResultData
    {
        public string task_id = "";
        public int passed;
        public int failed;
        public int skipped;
        public int total;
        public double duration_ms;
        public List<TestFailureData>? failures;
        /// <summary>作用域说明行（默认作用域排除工具包测试时的提示；全量运行为 null，序列化时省略）。</summary>
        public string? note;
        /// <summary>total==0 时的假绿警告（D9，2026-10-30）：0 匹配 ≠ 全绿。null 时序列化省略。</summary>
        public string? warning;
        /// <summary>按测试程序集分列的用例计数（NU-87/D20 缓解）：结果非零但覆盖静默缩水时
        /// （被测包程序集没编出来），程序集级可见性让"少了哪个包"一眼可察。null 时序列化省略。</summary>
        public List<TestAssemblyCount>? assemblies;
    }

    /// <summary>单个测试程序集的用例计数（NU-87/D20 缓解）。</summary>
    internal class TestAssemblyCount
    {
        public string name = "";
        public int passed;
        public int failed;
        public int skipped;
        public int total;
    }

    [Serializable]
    internal class TestFailureData
    {
        public string name = "";
        public string message = "";
        public string stack_trace = "";

        /// <summary>NUnit ResultState 原文（"Failed"、"Failed:Error"、"Failed:SetUp"、"Inconclusive" 等），
        /// 供使用方区分断言失败 / 异常 / 夹具失败 / 未定。</summary>
        public string result_state = "";
    }

    #endregion
}
