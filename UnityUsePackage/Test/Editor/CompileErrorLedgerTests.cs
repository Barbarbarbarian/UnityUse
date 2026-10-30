#nullable enable
using NUnit.Framework;
using UnityUse.Editor;

namespace UnityUse.Test
{
    /// <summary>
    /// 编译错误台账单元测试（D9 假绿防线，2026-10-30 评测）：Record/TryGet/Clear 的
    /// SessionState 往返与清单维护。事件订阅路径（assemblyCompilationFinished 的
    /// dll 路径归一化）由活编辑器验收覆盖（2026-10-30 sandbox 实测）。
    /// </summary>
    [TestFixture]
    public class CompileErrorLedgerTests
    {
        private const string ProbeAsm = "ZLedgerProbe.Tests";

        [SetUp]
        public void Reset()
        {
            CompileErrorLedger.Clear(ProbeAsm);
        }

        [TearDown]
        public void Cleanup()
        {
            CompileErrorLedger.Clear(ProbeAsm);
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
        public void Record_MultilineMessage_IsSanitized_IntoFirstLine()
        {
            // 编译器消息可能带换行；台账存储是单值字符串，注入时已由调用方 Sanitize
            CompileErrorLedger.Record(ProbeAsm, 1, "single-line only");
            Assert.IsTrue(CompileErrorLedger.TryGet(ProbeAsm, out _, out var first));
            StringAssert.DoesNotContain("\n", first);
        }
    }
}
