#nullable enable
using System.IO;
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
        }

        [TearDown]
        public void Cleanup()
        {
            CompileErrorLedger.Clear(ProbeAsm);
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

        [Test]
        public void Record_Message_IsSingleLine()
        {
            CompileErrorLedger.Record(ProbeAsm, 1, "line1\nline2\r\nline3");
            Assert.IsTrue(CompileErrorLedger.TryGet(ProbeAsm, out _, out var first));
            StringAssert.DoesNotContain("\n", first);
        }
    }
}
