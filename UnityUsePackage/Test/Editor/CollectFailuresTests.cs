#nullable enable
#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.TestTools.TestRunner.Api;
using UnityUse.Editor.Commands;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-133：夹具自身的 OneTimeSetUp/TearDown 失败（ResultState 带
    /// Error(TearDown) 之类标签、message 是真实异常）是独立的一条失败——
    /// 旧实现把这类套件与"仅因子测试失败而 Failed 的聚合套件"混为一谈
    /// （判断前剥了标签无法区分），子树有失败时整条丢弃：夹具级失败被同夹具
    /// 的红测试遮住，修红后反而"多出"一个一直存在的错误。锁定：带自身失败的
    /// 套件照收、聚合套件照旧不收（防重复计数）、叶子路径不变。
    /// </summary>
    [TestFixture]
    public class CollectFailuresTests
    {
        /// <summary>ITestResultAdaptor 最小桩：只填 CollectFailures 读的成员。</summary>
        private sealed class FakeResult : ITestResultAdaptor
        {
            public FakeResult(string name, string resultState, string message = "", string stackTrace = "",
                FakeResult[]? children = null,
                int passed = 0, int failed = 0, int skipped = 0)
            {
                Name = name;
                FullName = name;
                ResultState = resultState;
                Message = message;
                StackTrace = stackTrace;
                Children = children ?? System.Array.Empty<FakeResult>();
                HasChildren = children is { Length: > 0 };
                PassCount = passed;
                FailCount = failed;
                SkipCount = skipped;
            }

            public ITestAdaptor Test => null!;
            public string Name { get; }
            public string FullName { get; }
            public string ResultState { get; }
            public TestStatus TestStatus => default;
            public double Duration => 0;
            public System.DateTime StartTime => default;
            public System.DateTime EndTime => default;
            public string Message { get; }
            public string StackTrace { get; }
            public int AssertCount => 0;
            public int FailCount { get; }
            public int PassCount { get; }
            public int SkipCount { get; }
            public int InconclusiveCount => 0;
            public bool HasChildren { get; }
            public IEnumerable<ITestResultAdaptor> Children { get; }
            public string Output => "";
            public NUnit.Framework.Interfaces.TNode ToXml() => null!;
        }

        private const string AggregateMessage = "One or more child tests had errors";

        [Test]
        public void FixtureTearDownFailure_CollectedAlongsideChildFailure()
        {
            // BioMed 实录形态：夹具 OneTimeTearDown 抛异常（Failed:Error(TearDown)）
            // 且同夹具有一个普通断言失败——两条都必须在 failures 里
            var fixture = new FakeResult("AtpDemo.Tests.AtpDemoSceneTests", "Failed:Error(TearDown)",
                "TearDown : System.ArgumentException : Scene file not found: ''.",
                children: new[]
                {
                    new FakeResult("A.Demo.TestA", "Passed", passed: 1),
                    new FakeResult("A.Demo.TestB", "Failed", "Expected: 1 But was: 2", failed: 1),
                });

            var failures = TestCommands.CollectFailures(fixture);

            Assert.AreEqual(2, failures.Count, "夹具自身失败 + 子测试失败各一条");
            Assert.AreEqual("A.Demo.TestB", failures[0].name, "递归先叶子后自身——子测试条目在前");
            StringAssert.Contains("Error(TearDown)", failures[1].result_state, "夹具条目随后");
            StringAssert.Contains("Scene file not found", failures[1].message);
        }

        [Test]
        public void AggregateSuiteWithFailedChildren_DoesNotDoubleCount()
        {
            // 纯聚合套件（NUnit message 固定文案）在子测试已收集时照旧不收——防重复计数
            var suite = new FakeResult("Namespace.Fixture", "Failed", AggregateMessage,
                children: new[]
                {
                    new FakeResult("F.TestA", "Passed", passed: 1),
                    new FakeResult("F.TestB", "Failed", "Expected: True But was: False", failed: 1),
                });

            var failures = TestCommands.CollectFailures(suite);

            Assert.AreEqual(1, failures.Count, "只收子测试，套件聚合条目不重复");
            Assert.AreEqual("F.TestB", failures[0].name);
        }

        [Test]
        public void FixtureSetUpFailureWithoutChildren_Collected()
        {
            var fixture = new FakeResult("Namespace.BrokenFixture", "Failed:SetUp",
                "SetUp : System.TypeInitializationException : ...");

            var failures = TestCommands.CollectFailures(fixture);

            Assert.AreEqual(1, failures.Count, "叶子路径不变：无子的夹具失败照收");
            StringAssert.Contains("Failed:SetUp", failures[0].result_state);
        }

        [Test]
        public void AllGreenTreeWithNoSelfFailure_NoFailures()
        {
            var fixture = new FakeResult("Namespace.Fine", "Passed", passed: 2,
                children: new[]
                {
                    new FakeResult("F.TestA", "Passed", passed: 1),
                    new FakeResult("F.TestB", "Passed", passed: 1),
                });

            var failures = TestCommands.CollectFailures(fixture);

            Assert.AreEqual(0, failures.Count);
        }
    }
}
#endif
