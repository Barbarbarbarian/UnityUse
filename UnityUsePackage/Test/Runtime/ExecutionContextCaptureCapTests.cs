using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.Test
{
    /// <summary>
    /// ExecutionContext.AddOutput/AddObject 捕获上限测试（2026-09 截断可见性契约）：
    /// 超限丢弃并计数（output_truncated/objects_truncated），脚本执行本身不受影响。
    /// </summary>
    [TestFixture]
    public class ExecutionContextCaptureCapTests
    {
        [Test]
        public void OutputEntryCap_DropsAndCounts()
        {
            var context = new ExecutionContext();

            for (var i = 0; i < ScriptResultData.MaxOutputEntries + 100; i++)
                context.AddOutput($"line {i}");

            Assert.That(context.Result.output.Count, Is.EqualTo(ScriptResultData.MaxOutputEntries));
            Assert.That(context.Result.output_truncated, Is.EqualTo(100));
        }

        [Test]
        public void OutputCharBudget_DropsWholeLineAndCounts()
        {
            var context = new ExecutionContext();

            context.AddOutput(new string('a', ScriptResultData.MaxOutputTotalChars - 1000)); // 占掉大部分预算
            context.AddOutput(new string('b', 2000)); // 超预算：整行丢弃
            context.AddOutput("tail");                 // 预算内：正常捕获

            Assert.That(context.Result.output.Count, Is.EqualTo(2), "超预算行整行丢弃，不截半行");
            Assert.That(context.Result.output_truncated, Is.EqualTo(1));
            Assert.That(context.Result.output[1], Is.EqualTo("tail"));
        }

        [Test]
        public void ObjectTrackingCap_DropsAndCounts()
        {
            var context = new ExecutionContext();

            for (var i = 0; i < ScriptResultData.MaxObjectEntries + 5; i++)
                context.AddObject(new ScriptObjectInfo { name = $"go{i}", path = $"go{i}", instance_id = i });

            Assert.That(context.Result.objects.Count, Is.EqualTo(ScriptResultData.MaxObjectEntries));
            Assert.That(context.Result.objects_truncated, Is.EqualTo(5));
        }

        [Test]
        public void UnderCaps_NoTruncationCounters()
        {
            var context = new ExecutionContext();

            context.AddOutput("hello");
            context.AddObject(new ScriptObjectInfo { name = "n", path = "p", instance_id = 1 });

            Assert.That(context.Result.output_truncated, Is.EqualTo(0));
            Assert.That(context.Result.objects_truncated, Is.EqualTo(0));
        }
    }
}
