#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityUse.Editor;

namespace UnityUse.Test
{
    /// <summary>
    /// 编译错误台账单元测试（D9 假绿防线，2026-10-30 评测；D9-R1 同日改为 Library 文件
    /// 持久化——跨域重载与编辑器重启，防"重启清态 + 陈旧 dll"的带数字假绿）。
    /// 通过 StorePathOverride 注入临时文件；事件订阅路径（dll 路径归一化、真实编译事件）
    /// 由活编辑器验收覆盖（2026-10-30 sandbox 实测）。
    /// </summary>
    [TestFixture]
    public class CompileErrorLedgerTests
    {
        private const string ProbeAsm = "ZLedgerProbe.Tests";
        private string _storePath = "";

        [SetUp]
        public void Reset()
        {
            _storePath = Path.Combine(Path.GetTempPath(), $"ledger-test-{System.Guid.NewGuid():N}.json");
            CompileErrorLedger.StorePathOverride = _storePath;
            if (File.Exists(_storePath)) File.Delete(_storePath);
            CompileErrorLedger.ResetRoundForTest();
            AssemblyGraphProvider.OverrideForTest = null;
        }

        [TearDown]
        public void Cleanup()
        {
            CompileErrorLedger.Clear(ProbeAsm);
            foreach (var name in new[] { RootAsm, MidAsm, LeafAsm, IndepAsm }) CompileErrorLedger.Clear(name);
            CompileErrorLedger.ResetRoundForTest();
            AssemblyGraphProvider.OverrideForTest = null;
            CompileErrorLedger.StorePathOverride = null;
            if (File.Exists(_storePath)) File.Delete(_storePath);
        }

        [Test]
        public void Record_Then_TryGet_RoundTrips()
        {
            CompileErrorLedger.Record(ProbeAsm, 3, "error CS0246: The type or namespace name 'Boom' could not be found");
            Assert.IsTrue(CompileErrorLedger.TryGet(ProbeAsm, out var count, out var first), "recorded assembly must resolve");
            Assert.AreEqual(3, count);
            StringAssert.Contains("CS0246", first);
            Assert.IsTrue(CompileErrorLedger.AssembliesWithErrors().Contains(ProbeAsm), "must appear in the list");
        }

        [Test]
        public void Persistence_Survives_FreshRead_EveryCall()
        {
            // 文件存储的每个查询都是独立读盘（等价于"重启后"）——记录后无需任何重载即跨"会话"可见
            CompileErrorLedger.Record(ProbeAsm, 1, "boom");
            Assert.IsTrue(CompileErrorLedger.TryGet(ProbeAsm, out _, out _), "file-backed store must resolve on a fresh read");
            Assert.IsTrue(File.Exists(_storePath), "store file must exist on disk");
        }

        [Test]
        public void TryGet_Unrecorded_ReturnsFalse()
        {
            Assert.IsFalse(CompileErrorLedger.TryGet(ProbeAsm, out _, out _), "unrecorded assembly must not resolve");
        }

        [Test]
        public void Clear_Removes_Record_And_List_Entry()
        {
            CompileErrorLedger.Record(ProbeAsm, 1, "msg");
            CompileErrorLedger.Clear(ProbeAsm);
            Assert.IsFalse(CompileErrorLedger.TryGet(ProbeAsm, out _, out _), "cleared assembly must not resolve");
            Assert.IsFalse(CompileErrorLedger.AssembliesWithErrors().Contains(ProbeAsm), "cleared assembly must leave the list");
        }

        [Test]
        public void CorruptedStore_FailsOpen_AsEmpty()
        {
            File.WriteAllText(_storePath, "{ not valid json !!");
            Assert.IsFalse(CompileErrorLedger.TryGet(ProbeAsm, out _, out _), "corrupted store must read as empty, never throw");
        }

        [Test]
        public void PruneStale_Removes_GoneAssembly()
        {
            // 探针名不在当前编译清单、Library/ScriptAssemblies 无其 dll → PruneStale 应剔除
            CompileErrorLedger.Record(ProbeAsm, 1, "msg");
            Assert.IsTrue(CompileErrorLedger.AssembliesWithErrors().Contains(ProbeAsm));
            CompileErrorLedger.PruneStale();
            Assert.IsFalse(CompileErrorLedger.AssembliesWithErrors().Contains(ProbeAsm),
                "deleted assembly (no compile entry, no dll) must be pruned");
        }

        [Test]
        public void PruneStale_Removes_Entry_WhoseReferencedFileWasDeleted()
        {
            // R1b 死锁边（2026-10-30 消费侧验收）：删坏文件且无内容变更 → Bee 空转 →
            // 永无成功编译事件 → 台账永驻 → run_tests 永久拒绝。引用文件已删 → 查询时剪枝
            CompileErrorLedger.Record(ProbeAsm, 1, "error CS0246: boom", "Assets/ZLedgerProbe.cs");
            CompileErrorLedger.PruneStale();
            Assert.IsFalse(CompileErrorLedger.AssembliesWithErrors().Contains(ProbeAsm),
                "entry whose referenced file no longer exists on disk must be pruned");
        }

        #region 归因新鲜度（NU-56，2026-11-25）

        // 用真实程序集名：PruneStale 规则①会剔除"不在编译清单且无 dll"的条目（无头测试工程里
        // 没有 Assembly-CSharp——asmdef 之外无脚本）。真实引用关系无关紧要：图是注入的合成图。
        private const string RootAsm = "UnityMcp.Runtime";
        private const string MidAsm = "UnityMcp.Editor";
        private const string LeafAsm = "UnityMcp.Editor.Tests";
        private const string IndepAsm = "UnityMcp.Runtime.Tests";

        private static AssemblyNodeInput Node(string name, params string[] references) => new()
        {
            Name = name,
            RawReferences = new List<string>(references),
        };

        /// <summary>链：Leaf → Mid → Root；Indep 独立。</summary>
        private static AssemblyGraph ChainGraph(bool indepReferencesUnknown = false)
        {
            var indep = Node(IndepAsm);
            indep.ReferencesUnknown = indepReferencesUnknown;
            return AssemblyGraph.Build(
                new[] { Node(RootAsm), Node(MidAsm, RootAsm), Node(LeafAsm, MidAsm), indep },
                new Dictionary<string, string>(), new HashSet<string>());
        }

        /// <summary>第 1 轮某程序集失败；第 2 轮根因失败、下游无事件（Bee 跳过）。</summary>
        private static void TwoRounds(string staleAssembly, string staleError)
        {
            CompileErrorLedger.OnCompilationStarted(null!);
            CompileErrorLedger.Record(staleAssembly, 1, staleError);
            CompileErrorLedger.OnCompilationStarted(null!);
            CompileErrorLedger.Record(RootAsm, 1, "Assets/Runtime/Broken.cs(1,1): error CS1002: ; expected");
        }

        private static List<string> Names(IEnumerable<CompileErrorLedger.FailureInfo> failures) =>
            failures.Select(f => f.Assembly).ToList();

        [Test]
        public void Status_DependentSkippedByUpstream_IsBlocked_NotFailed()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph();
            TwoRounds(LeafAsm, "Assets/Tests/Old.cs(1,22): error CS0246: 'X'");

            var status = CompileErrorLedger.Status();

            CollectionAssert.AreEqual(new[] { RootAsm }, Names(status.Failed), "本轮的失败只有根因");
            Assert.AreEqual(1, status.Blocked.Count);
            Assert.AreEqual(LeafAsm, status.Blocked[0].Assembly);
            CollectionAssert.AreEqual(new[] { RootAsm }, status.Blocked[0].BlockedBy);
        }

        [Test]
        public void Status_TransitiveChain_NamesRootThroughIntermediate()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph();
            TwoRounds(LeafAsm, "old");

            Assert.IsTrue(CompileErrorLedger.TryGetBlocked(LeafAsm, out var blockedBy));
            CollectionAssert.AreEqual(new[] { RootAsm }, blockedBy, "Leaf 经 Mid 传递依赖 Root");
        }

        [Test]
        public void Status_StaleEntryWithoutUpstreamFailure_StaysFailed()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph();
            TwoRounds(IndepAsm, "old");

            var status = CompileErrorLedger.Status();

            CollectionAssert.AreEquivalent(new[] { RootAsm, IndepAsm }, Names(status.Failed),
                "本轮未刷新又无上游失败解释：按现状上报（fail-closed）");
            Assert.IsEmpty(status.Blocked);
        }

        [Test]
        public void Status_NoRoundStarted_AllEntriesAreCurrentFailures()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph();
            CompileErrorLedger.Record(LeafAsm, 1, "old"); // 轮次未开（编辑器刚启动）
            CompileErrorLedger.Record(RootAsm, 1, "now");

            var status = CompileErrorLedger.Status();

            Assert.AreEqual(2, status.Failed.Count, "轮次未开：全部条目按现状上报为当前失败");
            Assert.IsEmpty(status.Blocked);
        }

        [Test]
        public void Status_GraphUnknown_FailClosed()
        {
            AssemblyGraphProvider.OverrideForTest = () => null;
            TwoRounds(LeafAsm, "old");

            var status = CompileErrorLedger.Status();

            Assert.AreEqual(2, status.Failed.Count, "图不可用：可达性不可判，保留原上报");
            Assert.IsEmpty(status.Blocked);
        }

        [Test]
        public void NotRequired_VerifiedAndUnblocked_IsPruned()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph();
            TwoRounds(IndepAsm, "old");
            CompileErrorLedger.OnNotRequired("Library/ScriptAssemblies/UnityMcp.Runtime.Tests.dll");

            var status = CompileErrorLedger.Status();

            CollectionAssert.AreEqual(new[] { RootAsm }, Names(status.Failed),
                "本轮 NotRequired = 产物与上次成功一致 = 当前源无错 → 历史失败条目剪除");
        }

        [Test]
        public void NotRequired_OnBlockedDependent_IsKeptAsBlocked()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph();
            TwoRounds(LeafAsm, "old");
            CompileErrorLedger.OnNotRequired("Library/ScriptAssemblies/UnityMcp.Editor.Tests.dll");

            var status = CompileErrorLedger.Status();

            Assert.IsEmpty(status.Failed.Where(f => f.Assembly == LeafAsm));
            Assert.AreEqual(1, status.Blocked.Count,
                "被跳过的下游也可能发 NotRequired——阻塞判定优先于'已验证'");
        }

        [Test]
        public void NotRequired_ReferencesUnknown_IsKept()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph(indepReferencesUnknown: true);
            TwoRounds(IndepAsm, "old");
            CompileErrorLedger.OnNotRequired("Library/ScriptAssemblies/UnityMcp.Runtime.Tests.dll");

            var status = CompileErrorLedger.Status();

            Assert.AreEqual(2, status.Failed.Count,
                "引用集不完整 → '未被阻塞'不可判 → 保留条目（防陈旧 dll 上的假绿）");
        }

        [Test]
        public void NotRequired_PlayerBuildPath_IsIgnored()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph();
            TwoRounds(IndepAsm, "old");
            CompileErrorLedger.OnNotRequired("Temp/PlayerBuild/UnityMcp.Runtime.Tests.dll");

            var status = CompileErrorLedger.Status();

            Assert.AreEqual(2, status.Failed.Count, "Player 构建的 NotRequired 不描述编辑器域");
        }

        [Test]
        public void NewRound_WithoutAnyFailure_RevertsToReportAsIs()
        {
            AssemblyGraphProvider.OverrideForTest = () => ChainGraph();
            TwoRounds(LeafAsm, "old");
            CompileErrorLedger.OnCompilationStarted(null!); // 第 3 轮：根因修好并编译通过
            CompileErrorLedger.Clear(RootAsm);

            var status = CompileErrorLedger.Status();

            CollectionAssert.AreEqual(new[] { LeafAsm }, Names(status.Failed),
                "没有本轮失败可解释它：回到按现状上报");
            Assert.IsEmpty(status.Blocked);
        }

        #endregion

        [Test]
        public void Record_Message_IsSingleLine()
        {
            CompileErrorLedger.Record(ProbeAsm, 1, "line1\nline2\r\nline3");
            Assert.IsTrue(CompileErrorLedger.TryGet(ProbeAsm, out _, out var first));
            StringAssert.DoesNotContain("\n", first);
        }
    }
}
