#nullable enable
using System;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityUse.Editor;
using Freshness = UnityUse.Editor.CompileWindowLedger.SourceFreshness;

namespace UnityUse.Test
{
    /// <summary>
    /// 编译窗口台账的时间线单测——时刻原样回放 2026-11-06 UnitySandbox 活体实验：
    /// A 内容相同的 touch（早截断、dll 不重写）、B 编辑落在 Csc 读源之后/dll 复制之前、
    /// B2 下一次构建自愈、C 改坏后恢复原样（错误台账早截断剪枝）。
    /// 事件订阅路径（compilationStarted → 逐程序集 Finished/NotRequired → compilationFinished 的
    /// 真实触发）由活编辑器验收覆盖；这里锁定分类纯函数、构建结果并入、记录校验与跨台账剪枝。
    /// </summary>
    [TestFixture]
    public class CompileWindowLedgerTests
    {
        private const string Asm = "ZWindowProbe";
        private string _windowStore = "";
        private string _errorStore = "";

        private static DateTime T(string time) =>
            DateTime.SpecifyKind(
                DateTime.ParseExact("2026-11-06 " + time, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                DateTimeKind.Utc);

        private static readonly string[] None = new string[0];

        [SetUp]
        public void SetUp()
        {
            _windowStore = Path.Combine(Path.GetTempPath(), $"windows-test-{Guid.NewGuid():N}.json");
            _errorStore = Path.Combine(Path.GetTempPath(), $"errors-test-{Guid.NewGuid():N}.json");
            CompileWindowLedger.StorePathOverride = _windowStore;
            CompileErrorLedger.StorePathOverride = _errorStore;
        }

        [TearDown]
        public void TearDown()
        {
            CompileWindowLedger.StorePathOverride = null;
            CompileErrorLedger.StorePathOverride = null;
            if (File.Exists(_windowStore)) File.Delete(_windowStore);
            if (File.Exists(_errorStore)) File.Delete(_errorStore);
        }

        [Test]
        public void ExpA_ContentIdenticalTouch_ConfirmedByEarlyCutoffBuild_IsCompiled()
        {
            var dll = T("03:02:15.647");
            var touched = T("03:02:56.448");
            Assert.AreEqual(Freshness.Stale, CompileWindowLedger.Classify(touched, null, dll),
                "baseline: the dll-mtime relation flags the touch (correct until a compile confirms it)");

            // Csc 重跑得到相同产物 → 早截断，dll 不重写 → 只收到 NotRequired
            CompileWindowLedger.ApplyBuild(T("03:02:57.821"), T("03:02:58.052"), None, new[] { Asm },
                buildFailed: false, _ => dll);

            Assert.AreEqual(Freshness.Compiled,
                CompileWindowLedger.Classify(touched, CompileWindowLedger.LoadAll()[Asm], dll),
                "the early-cutoff build confirmed the content — it must not stay stale forever (BioMed post_reload_stale loop)");
        }

        [Test]
        public void ExpB_EditSavedMidCompile_IsRaced_EvenThoughDllIsNewer()
        {
            var edit = T("03:05:37.471");
            var dll = T("03:05:37.940");
            Assert.AreEqual(Freshness.Compiled, CompileWindowLedger.Classify(edit, null, dll),
                "baseline: the dll-mtime relation is fooled — the false up_to_date this ledger exists for");

            CompileWindowLedger.ApplyBuild(T("03:05:37.009"), T("03:05:38.081"), new[] { Asm }, None,
                buildFailed: false, _ => dll);

            Assert.AreEqual(Freshness.Raced,
                CompileWindowLedger.Classify(edit, CompileWindowLedger.LoadAll()[Asm], dll));
        }

        [Test]
        public void ExpB2_NextBuildAfterRace_CompilesTheRacedEdit()
        {
            var edit = T("03:05:37.471");
            CompileWindowLedger.ApplyBuild(T("03:05:37.009"), T("03:05:38.081"), new[] { Asm }, None,
                false, _ => T("03:05:37.940"));
            var dll2 = T("03:06:20.841");
            CompileWindowLedger.ApplyBuild(T("03:06:19.950"), T("03:06:21.083"), new[] { Asm }, None,
                false, _ => dll2);

            Assert.AreEqual(Freshness.Compiled,
                CompileWindowLedger.Classify(edit, CompileWindowLedger.LoadAll()[Asm], dll2));
        }

        [Test]
        public void EditAfterWindowClosed_IsPlainStale_NotRaced()
        {
            var dll = T("03:05:37.940");
            CompileWindowLedger.ApplyBuild(T("03:05:37.009"), T("03:05:38.081"), new[] { Asm }, None, false, _ => dll);

            Assert.AreEqual(Freshness.Stale,
                CompileWindowLedger.Classify(T("03:05:45.000"), CompileWindowLedger.LoadAll()[Asm], dll),
                "saved after the build finished (e.g. during the domain reload) — stale, but not a race");
        }

        [Test]
        public void SourceUnchangedSinceBeforeWindow_IsCompiled()
        {
            var dll = T("03:05:37.940");
            CompileWindowLedger.ApplyBuild(T("03:05:37.009"), T("03:05:38.081"), new[] { Asm }, None, false, _ => dll);

            Assert.AreEqual(Freshness.Compiled,
                CompileWindowLedger.Classify(T("03:04:54.865"), CompileWindowLedger.LoadAll()[Asm], dll));
        }

        [Test]
        public void NoRecord_FallsBackToDllMtimeRelation()
        {
            var dll = T("10:00:00.000");
            Assert.AreEqual(Freshness.Compiled, CompileWindowLedger.Classify(T("09:59:59.000"), null, dll));
            Assert.AreEqual(Freshness.Stale, CompileWindowLedger.Classify(T("10:00:01.000"), null, dll));
            Assert.AreEqual(dll, CompileWindowLedger.Cutoff(null, dll));
        }

        [Test]
        public void DllRewrittenByUnobservedCompile_InvalidatesRecord()
        {
            CompileWindowLedger.ApplyBuild(T("03:02:57.821"), T("03:02:58.052"), None, new[] { Asm },
                false, _ => T("03:02:15.647"));
            var record = CompileWindowLedger.LoadAll()[Asm];
            var rewritten = T("04:00:00.000");

            Assert.IsFalse(CompileWindowLedger.IsValid(record, rewritten));
            Assert.AreEqual(rewritten, CompileWindowLedger.Cutoff(record, rewritten),
                "unknown window — fall back to the old relation, never worse than before");
            Assert.AreEqual(Freshness.Stale, CompileWindowLedger.Classify(T("04:00:01.000"), record, rewritten));
        }

        [Test]
        public void FailedBuild_NotRequiredIsNotVerification_ButRebuiltAssemblyIs()
        {
            const string downstream = "ZWindowProbe.Downstream";
            var oldDll = T("01:00:00.000");
            CompileWindowLedger.ApplyBuild(T("00:59:00.000"), T("00:59:01.000"), new[] { downstream }, None,
                false, _ => oldDll);

            CompileWindowLedger.ApplyBuild(T("02:00:00.000"), T("02:00:02.000"), new[] { Asm }, new[] { downstream },
                buildFailed: true, name => name == Asm ? T("02:00:01.500") : oldDll);

            var all = CompileWindowLedger.LoadAll();
            Assert.AreEqual(T("00:59:00.000"), all[downstream].start,
                "NotRequired inside a failed build may mean 'skipped because upstream failed' — keep the old window");
            Assert.AreEqual(T("02:00:00.000"), all[Asm].start,
                "an assembly rebuilt and copied is verified even when another assembly failed");
        }

        [Test]
        public void ExpC_RevertToIdenticalContent_PrunesErrorLedgerOnEarlyCutoffSuccess()
        {
            CompileErrorLedger.Record(Asm, 1, "error CS0103: The name 'RACE_MARKER_v5_undefined' does not exist");

            CompileWindowLedger.ApplyBuild(T("03:08:18.000"), T("03:08:19.800"), None, new[] { Asm },
                buildFailed: false, _ => T("03:06:20.841"));

            Assert.IsFalse(CompileErrorLedger.TryGet(Asm, out _, out _),
                "a successful build reporting NotRequired proves the current sources compile — the entry must go " +
                "(otherwise run_tests refuses forever although the dll is correct)");
        }

        [Test]
        public void FailedBuild_DoesNotPruneErrorLedger()
        {
            CompileErrorLedger.Record(Asm, 1, "error CS0103: boom");

            CompileWindowLedger.ApplyBuild(T("03:08:18.000"), T("03:08:19.800"), None, new[] { Asm },
                buildFailed: true, _ => T("03:06:20.841"));

            Assert.IsTrue(CompileErrorLedger.TryGet(Asm, out _, out _),
                "NotRequired in a failed build is ambiguous (blocked downstream) — never prune on it");
        }

        [Test]
        public void StoreRoundTrip_PreservesTicksExactly()
        {
            // 校验锚是对活 dll mtime 的精确 Ticks 相等——JSON 往返必须保住全部 7 位小数
            var dll = new DateTime(638_979_903_376_499_440, DateTimeKind.Utc);
            CompileWindowLedger.ApplyBuild(dll.AddMilliseconds(-931), dll.AddMilliseconds(141), new[] { Asm }, None,
                false, _ => dll);

            Assert.IsTrue(CompileWindowLedger.IsValid(CompileWindowLedger.LoadAll()[Asm], dll));
        }

        [Test]
        public void CorruptedStore_FailsOpenAsEmpty()
        {
            File.WriteAllText(_windowStore, "{ not json");
            Assert.AreEqual(0, CompileWindowLedger.LoadAll().Count, "corrupted store reads as empty — verdicts fall back to dll mtime");
        }

        [Test]
        public void PlayerDomainEvents_TempOutputPaths_AreIgnoredByBothLedgers()
        {
            // 2026-11-10 UnitySandbox 实证：PlayerBuildInterface.CompilePlayerScripts 与编辑器编译共用
            // CompilationPipeline 事件，实参是 Player 输出目录（Temp/<out>/Foo.dll），isCompiling 同为 true。
            // Editor-only 程序集在 Player 构建里必然 NotRequired——若记入窗口，会把窗口起点刷成
            // Player 构建时刻，隐藏"源已改、编辑器未编"的真实 stale（假 up_to_date → run_tests 假绿）。
            var playerErr = new[] { new UnityEditor.Compilation.CompilerMessage { type = UnityEditor.Compilation.CompilerMessageType.Error, message = "CS0103: ThisTypeDoesNotExist" } };
            CompileWindowLedger.OnCompilationStarted(null!);
            CompileWindowLedger.OnAssemblyFinished("Temp/PBuildProbeOut/" + Asm + ".dll", playerErr);
            CompileWindowLedger.OnAssemblyNotRequired("Temp/PBuildProbeOut/" + Asm + ".Editor.dll");
            CompileWindowLedger.OnCompilationFinished(null!);

            Assert.IsFalse(CompileWindowLedger.LoadAll().ContainsKey(Asm), "player-domain Finished must not open a window");
            Assert.IsFalse(CompileWindowLedger.LoadAll().ContainsKey(Asm + ".Editor"), "player-domain NotRequired must not 'verify' an Editor-only assembly");

            CompileErrorLedger.Handle("Temp/PBuildProbeOut/" + Asm + ".dll", playerErr);
            Assert.IsFalse(CompileErrorLedger.TryGet(Asm, out _, out _),
                "a player-defines error (which the editor domain never even compiles) must not pollute the editor error ledger");
        }

        [Test]
        public void EditorDomainEvents_ScriptAssembliesPaths_StillRecorded()
        {
            // 真实程序集名（headless 工程的 ScriptAssemblies 下存在 dll），否则 Merge 的 dll 锚查询会跳过
            const string real = "UnityMcp.Runtime";
            CompileWindowLedger.OnCompilationStarted(null!);
            CompileWindowLedger.OnAssemblyNotRequired("Library/ScriptAssemblies/" + real + ".dll");
            CompileWindowLedger.OnCompilationFinished(null!);
            Assert.IsTrue(CompileWindowLedger.LoadAll().ContainsKey(real),
                "editor-domain NotRequired (the early-cutoff confirmation) must keep opening a window");

            var err = new[] { new UnityEditor.Compilation.CompilerMessage { type = UnityEditor.Compilation.CompilerMessageType.Error, message = "CS1002" } };
            CompileErrorLedger.Handle("Library/ScriptAssemblies/" + real + ".dll", err);
            Assert.IsTrue(CompileErrorLedger.TryGet(real, out _, out _),
                "editor-domain errors must still be recorded");
            CompileErrorLedger.Clear(real);
        }

        /// <summary>
        /// 事件实参以反斜杠分隔时（IsEditorScriptAssemblyEvent 已按 '/' 归一化放行），两个台账都必须
        /// 归到裸程序集名。错误台账原先自带一份只认 '/' 的剥目录实现：守卫放行了反斜杠路径，随后的
        /// 剥目录却不生效，整条路径被当成程序集名入账——与按裸名查询的 TryGet / PruneStale / Status
        /// 全部对不上，留下一条匹配不上的幽灵条目。既有用例全喂正斜杠，从未覆盖。
        /// </summary>
        [Test]
        public void BackslashSeparatedAssemblyPaths_NormalizeToBareNameInBothLedgers()
        {
            Assert.AreEqual("Foo", CompileWindowLedger.NormalizeAssemblyName(@"Library\ScriptAssemblies\Foo.dll"));
            Assert.AreEqual("Foo", CompileWindowLedger.NormalizeAssemblyName("Library/ScriptAssemblies/Foo.dll"));
            // 无 .dll 后缀同样只取文件名（不是原串）
            Assert.AreEqual("Foo", CompileWindowLedger.NormalizeAssemblyName(@"Library\ScriptAssemblies\Foo"));

            // 真实程序集名：窗口台账的 Merge 会查 ScriptAssemblies 下的 dll 锚
            const string real = "UnityMcp.Runtime";
            CompileWindowLedger.OnCompilationStarted(null!);
            CompileWindowLedger.OnAssemblyNotRequired(@"Library\ScriptAssemblies\" + real + ".dll");
            CompileWindowLedger.OnCompilationFinished(null!);
            Assert.IsTrue(CompileWindowLedger.LoadAll().ContainsKey(real),
                "反斜杠路径的 NotRequired 必须以裸程序集名开窗");

            var err = new[] { new UnityEditor.Compilation.CompilerMessage { type = UnityEditor.Compilation.CompilerMessageType.Error, message = "CS1002" } };
            CompileErrorLedger.Handle(@"Library\ScriptAssemblies\" + real + ".dll", err);
            Assert.IsTrue(CompileErrorLedger.TryGet(real, out _, out _),
                "反斜杠路径的错误必须以裸程序集名入账，否则 TryGet/PruneStale 永远匹配不上");
            CompileErrorLedger.Clear(real);
        }
    }
}
