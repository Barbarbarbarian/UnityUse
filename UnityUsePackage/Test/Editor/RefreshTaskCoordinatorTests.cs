#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Test.Editor
{
    [TestFixture]
    public class RefreshTaskCoordinatorTests
    {
        private DateTime _now;

        [SetUp]
        public void SetUp()
        {
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            RefreshStallWatchdog.ClearForTest();
            EditorCompileGate.ClearForTest();
            SessionState.SetInt("UnityUse.Refresh.NoOpStreak", 0);
            _now = new DateTime(2026, 11, 2, 3, 14, 22, DateTimeKind.Utc);
            RefreshTaskCoordinator.UtcNowOverrideForTest = () => _now;
            RefreshTaskCoordinator.VerdictOverrideForTest = () => Verdict(RefreshCompileNote.StateUpToDate);
            RefreshTaskCoordinator.IsCompilingOverrideForTest = false;
            RefreshTaskCoordinator.IsUpdatingOverrideForTest = false;
            RefreshTaskCoordinator.PlayingOverrideForTest = false;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = false;
            RefreshTaskCoordinator.ImportOverrideForTest = null;
            RefreshTaskCoordinator.CompiledAssembliesOverrideForTest = _ => new List<string>();
            SceneCommands.PlayModeOverrideForTest = null;
            RefreshTaskCoordinator.SetRecoveryForTest(true);
            PackageResolutionScan.ResultOverrideForTest = () => new List<string>();
        }

        [TearDown]
        public void TearDown()
        {
            RefreshTaskCoordinator.VerdictOverrideForTest = null;
            RefreshTaskCoordinator.CompiledAssembliesOverrideForTest = null;
            RefreshTaskCoordinator.UtcNowOverrideForTest = null;
            RefreshTaskCoordinator.IsCompilingOverrideForTest = null;
            RefreshTaskCoordinator.IsUpdatingOverrideForTest = null;
            RefreshTaskCoordinator.PlayingOverrideForTest = null;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = null;
            RefreshTaskCoordinator.ImportOverrideForTest = null;
            SceneCommands.PlayModeOverrideForTest = null;
            RefreshTaskCoordinator.SetRecoveryForTest(true);
            PackageResolutionScan.ResultOverrideForTest = null;
            RefreshStallWatchdog.ClearForTest();
            EditorCompileGate.ClearForTest();
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            SessionState.SetInt("UnityUse.Refresh.NoOpStreak", 0);
        }

        [Test]
        public void NoCompile_CompletesWithPostVerdict()
        {
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");

            RefreshTaskCoordinator.BeforePendingTick();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, record.status);
            Assert.AreEqual("no_compile", record.result!["reason"]!.Value<string>());
            Assert.AreEqual(RefreshCompileNote.StateUpToDate,
                record.result["script_compile"]!["state"]!.Value<string>());
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
        }

        [Test]
        public void StopForRefresh_WaitsForStableEditBeforeImporting()
        {
            var payload = RefreshTaskCoordinator.CreatePayload(RefreshCompileNote.StateUpToDate, "playing");
            var id = NewStartedTask(payload);
            var imports = 0;
            RefreshTaskCoordinator.ImportOverrideForTest = () => imports++;
            RefreshTaskCoordinator.PlayingOverrideForTest = true;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var intent = PendingActionQueue.GetIntent(id)!;

            Assert.IsTrue(RefreshTaskCoordinator.Execute(intent));
            Assert.AreEqual(0, imports, "退出过渡期间不得 import");
            Assert.AreEqual("waiting_for_edit", TaskRegistry.Get(id)!.phase);

            RefreshTaskCoordinator.PlayingOverrideForTest = false;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = false;
            RefreshTaskCoordinator.BeforePendingTick();

            Assert.AreEqual(1, imports, "EnteredEditMode 后才允许 import");
            Assert.AreEqual("compile", TaskRegistry.Get(id)!.phase);
        }

        [Test]
        public void StopForRefresh_ExitReloadKeepsIdAndDoesNotFail()
        {
            var payload = RefreshTaskCoordinator.CreatePayload(RefreshCompileNote.StateUpToDate, "playing");
            var id = NewStartedTask(payload);
            var imports = 0;
            RefreshTaskCoordinator.ImportOverrideForTest = () => imports++;
            RefreshTaskCoordinator.PlayingOverrideForTest = true;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            RefreshTaskCoordinator.Execute(PendingActionQueue.GetIntent(id)!);

            RefreshTaskCoordinator.PlayingOverrideForTest = false;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = false;
            SimulateDomainReload();

            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusWorking, task.status);
            Assert.AreEqual(id, task.task_id);
            Assert.AreEqual(1, imports);
        }

        [Test]
        public void StopForRefresh_TimeoutFailsWithoutImport()
        {
            var payload = RefreshTaskCoordinator.CreatePayload(RefreshCompileNote.StateUpToDate, "playing");
            var id = NewStartedTask(payload);
            var imports = 0;
            RefreshTaskCoordinator.ImportOverrideForTest = () => imports++;
            RefreshTaskCoordinator.PlayingOverrideForTest = true;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var intent = PendingActionQueue.GetIntent(id)!;
            var state = JsonConvert.DeserializeObject<Dictionary<string, object>>(intent.payloadJson!)!;
            state["exitRequestedUtc"] = "2026-11-02T03:12:21.0000000Z";
            state["exitRequested"] = true;
            PendingActionQueue.UpdatePayload(id, JsonConvert.SerializeObject(state));

            RefreshTaskCoordinator.BeforePendingTick();

            Assert.AreEqual(0, imports);
            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, task.status);
            Assert.AreEqual("stop_play_timeout", task.error!["type"]!.Value<string>());
            Assert.AreEqual(false, task.result!["will_resume"]!.Value<bool>());
        }

        [Test]
        public void RefreshActive_BlocksPlayModeEnter()
        {
            var refreshId = TaskRegistry.Schedule(SceneCommands.KindRefreshAssets);
            var result = PlayModeCommands.SetPlayMode("{\"action\":\"enter\"}");

            Assert.IsFalse(result.success);
            Assert.AreEqual("busy", result.status);
            Assert.AreEqual(refreshId, result.blocking_task_id);
        }

        [Test]
        public void PendingPlayEnter_BlocksRefresh()
        {
            var playId = TaskRegistry.Schedule("play_mode");
            SceneCommands.PlayModeOverrideForTest = true;

            var result = SceneCommands.RefreshAssets();

            Assert.IsFalse(result.success);
            Assert.AreEqual("busy", result.status);
            Assert.AreEqual(playId, result.blocking_task_id);
        }

        [Test]
        public void NoCompileStreak_MovesToRealTerminalPath()
        {
            var first = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            var second = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();

            var note = TaskRegistry.Get(second)!.result!["script_compile"]!["note"]!.Value<string>();
            StringAssert.Contains("#2", note);
            Assert.AreEqual(TaskRegistry.StatusCompleted, TaskRegistry.Get(first)!.status);

            var third = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            StringAssert.Contains("#3", TaskRegistry.Get(third)!.result!["script_compile"]!["note"]!.Value<string>());
            var fourth = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            StringAssert.DoesNotContain("in a row with nothing to compile",
                TaskRegistry.Get(fourth)!.result!["script_compile"]!["note"]!.Value<string>());
        }

        [Test]
        public void RealCompileAfterNoOps_ResetsStreakInsteadOfCountingReloadAsNoOp()
        {
            var first = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            var second = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            Assert.AreEqual(2, SessionState.GetInt("UnityUse.Refresh.NoOpStreak", 0));

            var real = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}",
                RefreshCompileNote.StateStale);
            RefreshTaskCoordinator.OnCompilationFinished(new[] { real });
            SimulateDomainReload();

            Assert.AreEqual(0, SessionState.GetInt("UnityUse.Refresh.NoOpStreak", 0));
            StringAssert.DoesNotContain("in a row with nothing to compile",
                TaskRegistry.Get(real)!.result!["script_compile"]!["note"]!.Value<string>());
        }

        [Test]
        public void CompileFailure_CompletesWithoutWaitingForReload()
        {
            RefreshTaskCoordinator.VerdictOverrideForTest = () => Verdict(RefreshCompileNote.StateFailed);
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}");

            RefreshTaskCoordinator.OnCompilationFinished(new[] { id });

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual("compile_failed", record.error!["type"]!.Value<string>());
        }

        [Test]
        public void ExpectedReload_RecoversSameIdAndCompletesPostState()
        {
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}");
            RefreshTaskCoordinator.OnCompilationFinished(new[] { id });
            Assert.AreEqual(TaskRegistry.StatusWorking, TaskRegistry.Get(id)!.status);

            SimulateDomainReload();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, record.status);
            Assert.AreEqual("reloaded", record.result!["reason"]!.Value<string>());
            Assert.AreEqual(id, record.task_id);
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            Assert.AreEqual(1, SessionState.GetInt("UnityUse.Refresh.NoOpStreak", 0),
                "pre/post up_to_date 的 ILPP 空 reload 同样算 no-op");
            CollectionAssert.IsEmpty(
                record.result!["script_compile"]!["compiled_assemblies"]!.ToObject<string[]>(),
                "没有 dll 被重建——这个空列表正是它算 no-op 的依据（NU-118）");
        }

        [Test]
        public void NewAssemblyCompiled_PreAndPostUpToDate_ResetsStreakInsteadOfCountingNoOp()
        {
            var first = NewStartedTask(NoOpPayload);
            RefreshTaskCoordinator.BeforePendingTick();
            var second = NewStartedTask(NoOpPayload);
            RefreshTaskCoordinator.BeforePendingTick();
            Assert.AreEqual(2, SessionState.GetInt("UnityUse.Refresh.NoOpStreak", 0));

            // NU-118：磁盘上新建的程序集对 pre-state 不可见 → pre/post 都是 up_to_date，但 dll 确被重建
            RefreshTaskCoordinator.CompiledAssembliesOverrideForTest = _ => new List<string> { "Nu118Probe" };
            var real = NewStartedTask(NoOpPayload);
            RefreshTaskCoordinator.OnCompilationFinished(new[] { real });
            SimulateDomainReload();

            var record = TaskRegistry.Get(real)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, record.status);
            Assert.AreEqual(0, SessionState.GetInt("UnityUse.Refresh.NoOpStreak", 0), "真编译必须清零计数");
            var note = record.result!["script_compile"]!["note"]!.Value<string>();
            StringAssert.DoesNotContain("in a row with nothing to compile", note);
            StringAssert.Contains("this refresh compiled 1 assembly: Nu118Probe", note);
            CollectionAssert.AreEqual(new[] { "Nu118Probe" },
                record.result["script_compile"]["compiled_assemblies"]!.ToObject<string[]>());
        }

        [Test]
        public void CompiledAssemblies_AreDisclosedEvenWhenPreStateWasStale()
        {
            RefreshTaskCoordinator.CompiledAssembliesOverrideForTest = _ => new List<string> { "Game.Runtime", "Game.Tests" };
            var real = NewStartedTask(NoOpPayload, RefreshCompileNote.StateStale);
            RefreshTaskCoordinator.OnCompilationFinished(new[] { real });
            SimulateDomainReload();

            var scriptCompile = TaskRegistry.Get(real)!.result!["script_compile"]!;
            StringAssert.Contains("this refresh compiled 2 assemblies: Game.Runtime, Game.Tests",
                scriptCompile["note"]!.Value<string>());
            CollectionAssert.AreEqual(new[] { "Game.Runtime", "Game.Tests" },
                scriptCompile["compiled_assemblies"]!.ToObject<string[]>());
        }

        [Test]
        public void Execute_RecordsTaskStartBeforeImportAndCompileRequestAfterIt()
        {
            var id = TaskRegistry.Schedule(SceneCommands.KindRefreshAssets);
            TaskRegistry.Start(id);
            PendingActionQueue.Enqueue(id, SceneCommands.KindRefreshAssets,
                RefreshTaskCoordinator.CreatePayload(RefreshCompileNote.StateUpToDate, "edit"),
                PendingActionQueue.PolicyPreserve, SceneCommands.MarkerRefreshTriggered);
            var intent = PendingActionQueue.GetIntent(id)!;
            intent.status = PendingActionQueue.StatusStarted;
            PendingActionQueue.UpdatePayload(id, intent.payloadJson!);
            RefreshTaskCoordinator.ImportOverrideForTest = () => _now = _now.AddSeconds(5);

            Assert.IsTrue(RefreshTaskCoordinator.Execute(intent));

            // 必须走类型化的反序列化（同生产 ReadState）：JObject.Parse 再强转 string 会把 ISO 时间戳
            // 变成 "11/02/2026 03:14:22"——那是 JObject 路径的行为，不是 payload 的真实内容
            var state = JsonConvert.DeserializeObject<Dictionary<string, string>>(
                PendingActionQueue.GetIntent(id)!.payloadJson!)!;
            Assert.AreEqual("2026-11-02T03:14:22.0000000Z", state["taskStartedUtc"],
                "起点必须取 import 之前：import 本身就可能触发编译并重写 dll");
            Assert.AreEqual("2026-11-02T03:14:27.0000000Z", state["compileRequestedUtc"]);
        }

        [Test]
        public void SceneCommandsCollector_OnlyListsAssembliesWithARewrittenDll()
        {
            // 真实磁盘采集的冒烟：不依赖具体程序集，只约束形状与边界
            var projectRoot = System.IO.Directory.GetParent(UnityEngine.Application.dataPath)!.FullName;
            var sinceNow = SceneCommands.AssembliesCompiledSince(DateTime.UtcNow);
            CollectionAssert.IsEmpty(sinceNow, "此刻没有任何 dll 是在'现在之后'写的");

            var sinceEpoch = SceneCommands.AssembliesCompiledSince(DateTime.MinValue);
            Assert.IsNotNull(sinceEpoch);
            CollectionAssert.AreEquivalent(sinceEpoch.OrderBy(n => n, StringComparer.Ordinal).ToList(), sinceEpoch,
                "结果按 Ordinal 排序，便于阅读与对比");
            foreach (var name in sinceEpoch)
                Assert.IsTrue(System.IO.File.Exists(System.IO.Path.Combine(projectRoot, "Library", "ScriptAssemblies", name + ".dll")),
                    $"{name}: 列表里的程序集必须有 dll");
        }

        private const string NoOpPayload = "{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}";

        [Test]
        public void PostReloadStale_Raced_NamesRaceAndSaysRefreshAgain()
        {
            var racedVerdict = Verdict(RefreshCompileNote.StateStale);
            racedVerdict.raced_assemblies.Add("AtomViz.Runtime");
            RefreshTaskCoordinator.VerdictOverrideForTest = () => racedVerdict;
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}",
                RefreshCompileNote.StateStale);
            RefreshTaskCoordinator.OnCompilationFinished(new[] { id });

            SimulateDomainReload();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual("post_reload_stale", record.error!["type"]!.Value<string>(),
                "reason/type unchanged — the race is disclosed additively");
            var message = record.error["message"]!.Value<string>();
            StringAssert.Contains("raced: AtomViz.Runtime", message);
            StringAssert.Contains("Refresh again", message);
            StringAssert.DoesNotContain("Sources remain newer than compiled dlls", message,
                "the old wording read as 'the compile did not take effect' and drove the BioMed touch loop");
            CollectionAssert.AreEqual(new[] { "AtomViz.Runtime" },
                record.result!["script_compile"]!["raced_assemblies"]!.ToObject<string[]>());
        }

        [Test]
        public void PostReloadStale_NotRaced_AttributesToEditsDuringRefresh()
        {
            var message = RefreshTaskCoordinator.PostReloadStaleMessage(Verdict(RefreshCompileNote.StateStale));
            StringAssert.Contains("saved during the compile or the domain reload", message);
            StringAssert.Contains("Refresh again", message);
        }

        [Test]
        public void CompilationWithoutReload_CompletesAfterQuietWindow()
        {
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}");
            RefreshTaskCoordinator.OnCompilationFinished(new[] { id });
            _now = _now.AddSeconds(3);

            RefreshTaskCoordinator.BeforePendingTick();

            Assert.AreEqual("no_reload", TaskRegistry.Get(id)!.result!["reason"]!.Value<string>());
        }

        [Test]
        public void UnexpectedReload_FailsInsteadOfReplayingImport()
        {
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}");
            PendingActionQueue.ClearMemoryForTest();
            TaskRegistry.ClearMemoryForTest();
            PendingActionQueue.RecoverForTest();
            TaskRegistry.RestoreForTest();
            RefreshTaskCoordinator.SetRecoveryForTest(false);

            RefreshTaskCoordinator.BeforePendingTick();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual("domain_reload", record.error!["type"]!.Value<string>());
        }

        [Test]
        public void StalledCompile_EndsWithSingleTimeout()
        {
            RefreshTaskCoordinator.VerdictOverrideForTest = () => Verdict(RefreshCompileNote.StateStale);
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:12:21.0000000Z\"}");

            RefreshTaskCoordinator.BeforePendingTick();
            var completedAt = TaskRegistry.Get(id)!.completed_at;
            RefreshTaskCoordinator.BeforePendingTick();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual("timeout", record.error!["type"]!.Value<string>());
            Assert.AreEqual(completedAt, record.completed_at);
        }

        private static string NewStartedTask(string payload, string preState = RefreshCompileNote.StateUpToDate)
        {
            if (!payload.Contains("preState"))
                payload = payload.Replace("{", "{\"preState\":\"" + preState + "\",");
            var id = TaskRegistry.Schedule(SceneCommands.KindRefreshAssets);
            TaskRegistry.Start(id);
            PendingActionQueue.Enqueue(
                id, SceneCommands.KindRefreshAssets, payload,
                PendingActionQueue.PolicyPreserve, SceneCommands.MarkerRefreshTriggered);
            var intent = PendingActionQueue.GetIntent(id)!;
            intent.status = PendingActionQueue.StatusStarted;
            PendingActionQueue.UpdatePayload(id, payload);
            return id;
        }

        private void SimulateDomainReload()
        {
            PendingActionQueue.ClearMemoryForTest();
            TaskRegistry.ClearMemoryForTest();
            PendingActionQueue.RecoverForTest();
            TaskRegistry.RestoreForTest();
            RefreshTaskCoordinator.SetRecoveryForTest(false);
            RefreshTaskCoordinator.BeforePendingTick();
        }

        // ── NU-87：完成前缺包对账（Packages/ 包不在编译集 → 同任务 catch-up 补刷一轮；仍缺则披露）──

        [Test]
        public void MissingPackages_OnFirstCompletion_RunCatchUpImportInsteadOfCompleting()
        {
            var id = NewStartedTask(NoOpPayload);
            var imports = 0;
            RefreshTaskCoordinator.ImportOverrideForTest = () => imports++;
            PackageResolutionScan.ResultOverrideForTest = () =>
                new List<string> { "com.zbn.probe (resolved but not in this compile)" };

            RefreshTaskCoordinator.BeforePendingTick();

            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusWorking, task.status, "缺包未处理完不得收口——D20 的假绿正是收口太早");
            Assert.AreEqual(1, imports, "catch-up 补刷了一轮 import");
            Assert.AreEqual("compile", task.phase, "补刷后回到编译阶段");

            // 包进编译集后正常收口（第二轮编译完成 + 静默）
            PackageResolutionScan.ResultOverrideForTest = () => new List<string>();
            MarkCompileFinishedAndSettled(id);
            RefreshTaskCoordinator.BeforePendingTick();

            Assert.AreEqual(TaskRegistry.StatusCompleted, TaskRegistry.Get(id)!.status);
        }

        [Test]
        public void MissingPackages_AfterCatchUpStillMissing_CompletesWithDisclosure()
        {
            var id = NewStartedTask(NoOpPayload);
            var imports = 0;
            RefreshTaskCoordinator.ImportOverrideForTest = () => imports++;
            var alwaysMissing = new List<string> { "com.zbn.probe (present under Packages/ but not resolved)" };
            PackageResolutionScan.ResultOverrideForTest = () => alwaysMissing;

            RefreshTaskCoordinator.BeforePendingTick();      // catch-up 一轮
            MarkCompileFinishedAndSettled(id);
            RefreshTaskCoordinator.BeforePendingTick();      // 仍缺 → 收口 + 披露（不再补刷）

            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, task.status, "补过一轮仍缺不阻塞完成——披露而非卡死");
            Assert.AreEqual(1, imports, "catch-up 每任务至多一次，不循环");
            var verdict = task.result!["script_compile"]!;
            CollectionAssert.AreEqual(alwaysMissing, verdict["missing_packages"]!.ToObject<string[]>());
            StringAssert.Contains("NOT part of the editor's compile set", verdict["note"]!.Value<string>());
            StringAssert.Contains("green run_tests", verdict["note"]!.Value<string>(), "D20 假绿的直接警告");
            StringAssert.DoesNotContain("in a row with nothing to compile", verdict["note"]!.Value<string>(),
                "有缺包披露不是干净空刷——no-op 指针会把 agent 引离补包动作");
        }

        /// <summary>把 payload 标记为"编译已完成且已过静默窗"（_now=03:14:22，静默窗 2s）。</summary>
        private static void MarkCompileFinishedAndSettled(string id)
        {
            var intent = PendingActionQueue.GetIntent(id)!;
            var state = JsonConvert.DeserializeObject<Dictionary<string, object>>(intent.payloadJson!)!;
            state["compileFinished"] = true;
            state["compileFinishedUtc"] = "2026-11-02T03:14:20.0000000Z";
            PendingActionQueue.UpdatePayload(id, JsonConvert.SerializeObject(state));
        }

        private static RefreshCompileNote.ScriptCompileVerdict Verdict(string state) => new()
        {
            state = state,
            note = state,
            first_error = state == RefreshCompileNote.StateFailed ? "CS1002: test compile error" : "",
        };
    }
}
#endif
