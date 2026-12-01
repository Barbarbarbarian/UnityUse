#nullable enable
#if UNITY_EDITOR
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityUse.Editor.Commands;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-128：run_tests 的任务终态摘要（status --task-id 能看到的 result）此前只有计数，
    /// 失败明细只在 legacy marker 一行超长日志里。锁定：失败明细前几条随终态携带
    /// （封顶 + full_list 指针）、绿跑无 failures 键、多行 message 单行化截断、
    /// note/warning 只在有值时出现。
    /// </summary>
    [TestFixture]
    public class TestCommandsRunSummaryTests
    {
        private static TestRunResultData Data(int failed, List<TestFailureData>? failures)
        {
            return new TestRunResultData
            {
                task_id = "run_tests_t",
                passed = failed == 0 ? 3 : 0,
                failed = failed,
                skipped = 0,
                total = failed == 0 ? 3 : failed,
                duration_ms = 12.5,
                failures = failures,
            };
        }

        private static TestFailureData Failure(string name, string message, string stack) => new()
        {
            name = name,
            message = message,
            stack_trace = stack,
            result_state = "Failed",
        };

        [Test]
        public void GreenRun_HasNoFailuresKey()
        {
            var summary = JObject.FromObject(TestCommands.RunSummary(Data(0, null)));
            Assert.IsFalse(summary.ContainsKey("failures"), "绿跑不得出现 failures 键（含 null 也不行）");
            Assert.IsFalse(summary.ContainsKey("full_list"));
            Assert.AreEqual(3, (int)summary["passed"]!);
            Assert.AreEqual(12.5, (double)summary["duration_ms"]!, 0.001);
        }

        [Test]
        public void Failures_CarriedBounded_WithPointerWhenTruncated()
        {
            var failures = new List<TestFailureData>();
            for (var i = 0; i < 7; i++)
                failures.Add(Failure($"Case{i}", $"boom {i}", "at A.B()"));
            var summary = JObject.FromObject(TestCommands.RunSummary(Data(7, failures)));
            var arr = (JArray)summary["failures"]!;
            Assert.AreEqual(5, arr.Count, "明细封顶 5 条");
            Assert.AreEqual("Case0", (string)arr[0]!["name"]!);
            Assert.AreEqual("Failed", (string)arr[0]!["result_state"]!);
            Assert.IsTrue(((string)summary["full_list"]!).Contains("2 more"), "截断数量并入指针");
            Assert.IsTrue(((string)summary["full_list"]!).Contains("run_tests finished"), "指针指向 legacy marker 取全量");
        }

        [Test]
        public void Failures_NotTruncated_NoPointer()
        {
            var failures = new List<TestFailureData> { Failure("Case0", "boom", "at A.B()") };
            var summary = JObject.FromObject(TestCommands.RunSummary(Data(1, failures)));
            Assert.AreEqual(1, ((JArray)summary["failures"]!).Count);
            Assert.IsFalse(summary.ContainsKey("full_list"));
        }

        [Test]
        public void MultilineMessage_CollapsedToOneLine_AndCapped()
        {
            var longMsg = "first line\nsecond\tline  with  runs";
            var longStack = "at A.B()\n" + new string('x', 250);
            var failures = new List<TestFailureData>
            {
                Failure("Case0", longMsg + new string('x', 400), longStack),
            };
            var summary = JObject.FromObject(TestCommands.RunSummary(Data(1, failures)));
            var f = (JObject)((JArray)summary["failures"]!)[0]!;
            var message = (string)f["message"]!;
            Assert.IsFalse(message.Contains("\n"), "message 单行化");
            Assert.IsFalse(message.Contains("  "), "连续空白折叠");
            StringAssert.Contains("first line second line with runs", message);
            StringAssert.EndsWith("…", message, "超长 message 截断");
            var stack = (string)f["stack_trace"]!;
            Assert.IsFalse(stack.Contains("\n"), "stack 单行化");
            StringAssert.EndsWith("…", stack, "超长 stack 截断（完整原文在 marker）");
        }

        [Test]
        public void NoteAndWarning_PresentOnlyWhenSet()
        {
            var withNote = Data(0, null);
            withNote.note = "scope note";
            withNote.warning = "0 tests matched";
            var summary = JObject.FromObject(TestCommands.RunSummary(withNote));
            Assert.AreEqual("scope note", (string)summary["note"]!);
            Assert.AreEqual("0 tests matched", (string)summary["warning"]!);

            var bare = JObject.FromObject(TestCommands.RunSummary(Data(0, null)));
            Assert.IsFalse(bare.ContainsKey("note"));
            Assert.IsFalse(bare.ContainsKey("warning"));
        }
    }
}
#endif
