#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.Editor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 层 2（2026-10 asmdef 互操作批次）：CS0246 编译归因。
    /// 归因核心逻辑（快照读写/查找、CS0246 提取、归因消息、去重、静默降级）经内部 API
    /// 直接驱动——真实编译触发路径会引发域重载，无法放进同步测试运行器
    /// （无头 AntlrTestRunner 与交互 Test Runner 都会被重载打断），端到端由活编辑器实测覆盖。
    /// </summary>
    [TestFixture]
    public class AsmdefCompileDiagnosticsTests
    {
        private readonly List<(string condition, LogType type)> _logs = new();

        [SetUp]
        public void SetUp()
        {
            AsmdefCompileDiagnostics.ResetForTests();
            AsmdefCompileDiagnostics.SnapshotPathOverride = TempSnapshotPath();
            if (File.Exists(TempSnapshotPath())) File.Delete(TempSnapshotPath());
            _logs.Clear();
            // 图不可用 → 归因走修复前的名字归因（既有用例的基线）；新用例按需注入
            AssemblyGraphProvider.OverrideForTest = () => null;
            Application.logMessageReceived += Capture;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= Capture;
            AssemblyGraphProvider.OverrideForTest = null;
            AsmdefCompileDiagnostics.SnapshotPathOverride = null;
            AsmdefCompileDiagnostics.ResetForTests();
            if (File.Exists(TempSnapshotPath())) File.Delete(TempSnapshotPath());
        }

        private void Capture(string condition, string stackTrace, LogType type) => _logs.Add((condition, type));

        private static string TempSnapshotPath()
            => Path.Combine(Path.GetTempPath(), "unityuse-lastgoodtypes-test.json");

        // 注：CompilerMessage 的 severity 字段 2022.3 不存在（2023+ 才有），测试只填稳定字段
        private static CompilerMessage Cs0246(string typeName) => new CompilerMessage
        {
            message =
                $"Assets/Probe.cs(3,12): error CS0246: The type or namespace name '{typeName}' could not be found " +
                "(are you missing a using directive or an assembly reference?)",
            file = "Assets/Probe.cs",
            line = 3,
            column = 12,
        };

        private List<string> CapturedErrors =>
            _logs.Where(l => l.type == LogType.Error).Select(l => l.condition).ToList();

        /// <summary>LogAssert.Expect 消化故意触发的 LogError；反射直跑 runner 无日志作用域时跳过注册。</summary>
        private static void ExpectErrorLog()
        {
            try
            {
                LogAssert.Expect(LogType.Error, new Regex(@"\[UnityUse\]\[asmdef\]"));
            }
            catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope"))
            {
            }
        }

        [Test]
        public void Snapshot_SaveLoad_RoundTrip()
        {
            var lookup = new Dictionary<string, List<string>>
            {
                ["Assembly-CSharp"] = new List<string> { "Game.AtpDriver", "PlainType" },
                ["BioSim.Runtime"] = new List<string> { "BioSim.Core.Engine" },
            };
            AsmdefCompileDiagnostics.SaveSnapshot(lookup, TempSnapshotPath());

            var loaded = AsmdefCompileDiagnostics.LoadSnapshotFromPath(TempSnapshotPath());
            Assert.IsNotNull(loaded, "落盘文件应能读回");
            Assert.AreEqual(2, loaded!.Count);
            CollectionAssert.AreEquivalent(new[] { "Game.AtpDriver", "PlainType" }, loaded["Assembly-CSharp"]);
        }

        [Test]
        public void SnapshotLookup_FullName_AndShortSuffix()
        {
            var lookup = new Dictionary<string, List<string>>
            {
                ["Assembly-CSharp"] = new List<string> { "Game.AtpDriver", "Game.Nested+Inner" },
            };

            Assert.AreEqual("Assembly-CSharp",
                AsmdefCompileDiagnostics.FindSnapshotSourceAssembly(lookup, "Game.AtpDriver"), "全名精确匹配");
            Assert.AreEqual("Assembly-CSharp",
                AsmdefCompileDiagnostics.FindSnapshotSourceAssembly(lookup, "AtpDriver"), "CS0246 短名 → .短名 后缀匹配");
            Assert.AreEqual("Assembly-CSharp",
                AsmdefCompileDiagnostics.FindSnapshotSourceAssembly(lookup, "Inner"), "嵌套类型 +短名 匹配");
            Assert.IsNull(AsmdefCompileDiagnostics.FindSnapshotSourceAssembly(lookup, "Missing"));
        }

        [Test]
        public void SnapshotLookup_ToleratesNullFullNameEntries()
        {
            // 旧单结果版缺 IsNullOrEmpty(fullName) 守卫（candidates 版有）：快照列表里的 null 全名
            // 会让查找 NRE，被 HandleAssemblyCompilationFinished 的总 catch 吞掉后整轮归因静默失效。
            // 收敛到单一实现（candidates 版带守卫）后，null 条目被跳过、查找照常命中。
            var lookup = new Dictionary<string, List<string>>
            {
                ["A"] = new List<string> { null!, "Game.AtpDriver" },
            };
            Assert.AreEqual("A", AsmdefCompileDiagnostics.FindSnapshotSourceAssembly(lookup, "AtpDriver"),
                "null 全名条目必须被跳过而不是 NRE");
            Assert.AreEqual("A", AsmdefCompileDiagnostics.FindSnapshotSourceCandidates(lookup, "AtpDriver")[0].Assembly);
        }

        [Test]
        public void ExtractCs0246TypeNames_FiltersAndDedupes()
        {
            var messages = new[]
            {
                Cs0246("Foo"),
                Cs0246("Foo"),
                new CompilerMessage
                {
                    message = "Assets/Probe.cs(9,1): warning CS0105: Using directive is unnecessary",
                },
                new CompilerMessage
                {
                    message = "Assets/Probe.cs(10,1): error CS1002: ; expected",
                },
            };

            CollectionAssert.AreEqual(new[] { "Foo" },
                AsmdefCompileDiagnostics.ExtractCs0246TypeNames(messages),
                "只提取 CS0246 的类型名且去重（CS0246 只有错误级，按消息文本判定）");
        }

        [Test]
        public void Attribution_MissingTypeInSnapshot_LogsTaggedError()
        {
            SaveDefaultSnapshot();
            AsmdefCompileDiagnostics.ResetForTests(); // 清缓存，强制走落盘文件

            ExpectErrorLog();
            AsmdefCompileDiagnostics.HandleAssemblyCompilationFinished(
                "Library/ScriptAssemblies/BioSim.Runtime.dll", new[] { Cs0246("AtpDriver") });

            var errors = CapturedErrors;
            Assert.AreEqual(1, errors.Count, "应恰好报一条归因");
            StringAssert.Contains("[UnityUse][asmdef]", errors[0]);
            StringAssert.Contains("AtpDriver", errors[0]);
            StringAssert.Contains("Assembly-CSharp", errors[0], "归因应指出类型上次所在的程序集");
            StringAssert.Contains("BioSim.Runtime", errors[0], "归因应指出编译失败的 asmdef 程序集");
            StringAssert.Contains("references", errors[0], "修复步骤应指向 .asmdef references");
        }

        [Test]
        public void Attribution_SameAssemblyAndType_DedupedWithinCycle()
        {
            SaveDefaultSnapshot();

            ExpectErrorLog();
            AsmdefCompileDiagnostics.HandleAssemblyCompilationFinished(
                "Library/ScriptAssemblies/BioSim.Runtime.dll", new[] { Cs0246("AtpDriver") });
            AsmdefCompileDiagnostics.HandleAssemblyCompilationFinished(
                "Library/ScriptAssemblies/BioSim.Runtime.dll", new[] { Cs0246("AtpDriver") });

            Assert.AreEqual(1, CapturedErrors.Count, "同编译周期内同 (程序集, 类型) 只报一次");
        }

        [Test]
        public void Attribution_NoSnapshotFile_SilentDegradation()
        {
            // SetUp 已删除快照文件且未写入 → 无快照，必须静默
            AsmdefCompileDiagnostics.HandleAssemblyCompilationFinished(
                "Library/ScriptAssemblies/BioSim.Runtime.dll", new[] { Cs0246("AtpDriver") });

            Assert.AreEqual(0, CapturedErrors.Count, "无快照时不得归因（首次/清库场景）");
        }

        [Test]
        public void Attribution_TypeNotInSnapshot_NoNoise()
        {
            SaveDefaultSnapshot();

            AsmdefCompileDiagnostics.HandleAssemblyCompilationFinished(
                "Library/ScriptAssemblies/BioSim.Runtime.dll", new[] { Cs0246("BrandNewType") });

            Assert.AreEqual(0, CapturedErrors.Count,
                "快照中不存在的类型（拼写错误/新类型）不得归因，避免噪音");
        }

        [Test]
        public void Attribution_PredefinedFailingAssembly_Skipped()
        {
            SaveDefaultSnapshot();

            AsmdefCompileDiagnostics.HandleAssemblyCompilationFinished(
                "Library/ScriptAssemblies/Assembly-CSharp.dll", new[] { Cs0246("AtpDriver") });

            Assert.AreEqual(0, CapturedErrors.Count,
                "Assembly-CSharp 系没有 asmdef 引用语义，其 CS0246 是普通缺 using/拼写问题");
        }

        [Test]
        public void Attribution_NonCs0246Errors_Skipped()
        {
            SaveDefaultSnapshot();

            AsmdefCompileDiagnostics.HandleAssemblyCompilationFinished(
                "Library/ScriptAssemblies/BioSim.Runtime.dll",
                new[]
                {
                    new CompilerMessage
                    {
                        message = "Assets/Probe.cs(10,1): error CS1002: ; expected",
                    },
                });

            Assert.AreEqual(0, CapturedErrors.Count, "非 CS0246 错误不归因");
        }

        #region 归因先查程序集图（NU-56，2026-11-25 UnitySandbox 复现）

        private const string Failing = "_Nu56.P2";

        private static AssemblyNodeInput Node(string name, params string[] references) => new()
        {
            Name = name,
            RawReferences = new List<string>(references),
        };

        private static AssemblyGraph GraphOf(params AssemblyNodeInput[] nodes) =>
            AssemblyGraph.Build(nodes, new Dictionary<string, string>(), new HashSet<string>());

        private static AsmdefCompileDiagnostics.SourceCandidate Candidate(string assembly, string fullName) =>
            new() { Assembly = assembly, FullName = fullName };

        private static string MessageFor(string typeName, AssemblyGraph? graph, params AsmdefCompileDiagnostics.SourceCandidate[] candidates) =>
            AsmdefCompileDiagnostics.BuildAttributionMessage(Failing, typeName, candidates, graph);

        [Test]
        public void Attribution_ReferenceAlreadyPresent_GivesUsingLine_NotMissingReference()
        {
            // asmdef 的 references 里明写着源程序集，真实原因是缺 using——旧文案仍断言"缺引用"
            AsmdefCompileDiagnostics.SaveSnapshot(
                new Dictionary<string, List<string>> { ["_Nu56.SourceA"] = new() { "Nu56.Ns.Nu56MarkerB" } },
                TempSnapshotPath());
            AssemblyGraphProvider.OverrideForTest = () =>
                GraphOf(Node(Failing, "_Nu56.SourceA"), Node("_Nu56.SourceA"));

            ExpectErrorLog();
            AsmdefCompileDiagnostics.HandleAssemblyCompilationFinished(
                "Library/ScriptAssemblies/_Nu56.P2.dll", new[] { Cs0246("Nu56MarkerB") });

            var message = CapturedErrors.Single();
            StringAssert.Contains("already references '_Nu56.SourceA'", message);
            StringAssert.Contains("the assembly reference is NOT the problem", message);
            StringAssert.Contains("using Nu56.Ns;", message);
            StringAssert.Contains("'Nu56.Ns.Nu56MarkerB'", message);
            StringAssert.DoesNotContain("missing a reference", message);
            StringAssert.DoesNotContain("Check the references of recently changed .asmdef files", message);
        }

        [Test]
        public void ReferenceExists_GlobalNamespace_SaysNoUsingNeeded()
        {
            var graph = GraphOf(Node(Failing, "S"), Node("S"));
            var message = MessageFor("PlainType", graph, Candidate("S", "PlainType"));
            StringAssert.Contains("already references 'S'", message);
            StringAssert.Contains("global namespace", message);
            StringAssert.Contains("generic", message);
        }

        [Test]
        public void ReferenceExists_NestedType_QualifiesThroughOuterType()
        {
            var graph = GraphOf(Node(Failing, "S"), Node("S"));
            var message = MessageFor("Inner", graph, Candidate("S", "Game.Outer+Inner"));
            StringAssert.Contains("using Game;", message);
            StringAssert.Contains("'Game.Outer.Inner'", message);
        }

        [Test]
        public void ReferenceExists_NamespacedOuterNested_TakesWholeNamespace()
        {
            // 命名空间是最外层类型名之前的全部点分段——首测里 NamespaceOf 只取到第一个点（"using Nu56;"）
            var graph = GraphOf(Node(Failing, "S"), Node("S"));
            var message = MessageFor("Inner", graph, Candidate("S", "A.B.Outer+Inner"));
            StringAssert.Contains("using A.B;", message);
            StringAssert.DoesNotContain("using A;", message);
            StringAssert.Contains("'A.B.Outer.Inner'", message);
        }

        [Test]
        public void ReferenceExists_DeepNamespace_UsingLineIsComplete()
        {
            var graph = GraphOf(Node(Failing, "S"), Node("S"));
            var message = MessageFor("MarkerB", graph, Candidate("S", "Nu56.Ns.MarkerB"));
            StringAssert.Contains("using Nu56.Ns;", message);
            StringAssert.DoesNotContain("using Nu56;", message, "截断的 using 行本身就是一个新的编译错误");
        }

        [Test]
        public void AmbiguousShortName_ListsEveryOwner_InsteadOfFirstMatch()
        {
            var graph = GraphOf(Node(Failing), Node("A"), Node("B"));
            var message = MessageFor("Nu56Dup", graph, Candidate("A", "Nu56Dup"), Candidate("B", "Other.Nu56Dup"));

            StringAssert.Contains("2 types", message);
            StringAssert.Contains("'Nu56Dup' in 'A'", message);
            StringAssert.Contains("'Other.Nu56Dup' in 'B'", message, "second-match 所有者必须出现");
            StringAssert.Contains("namespace and owner, not by the name alone", message);
        }

        [Test]
        public void AmbiguousWithObstacle_MarksWhichCandidateCannotBeReferenced()
        {
            var editorSource = Node("Ed"); editorSource.IsEditorOnly = true;
            var graph = GraphOf(Node(Failing), Node("A"), editorSource);
            var message = MessageFor("Dup", graph, Candidate("Ed", "Dup"), Candidate("A", "Ns.Dup"));

            StringAssert.Contains("'Dup' in 'Ed' (cannot be referenced: 'Ed' is Editor-only", message);
            StringAssert.Contains("'Ns.Dup' in 'A'", message);
        }

        [Test]
        public void SingleAddableCandidate_KeepsMissingReferenceWording()
        {
            var graph = GraphOf(Node(Failing), Node("S"));
            var message = MessageFor("MarkerA", graph, Candidate("S", "MarkerA"));
            StringAssert.Contains($"'{Failing}' is missing a reference to 'S'", message);
            StringAssert.DoesNotContain("already references", message);
        }

        [Test]
        public void SourceDependsOnFailing_SaysCircular_CannotBeFixedByReference()
        {
            var graph = GraphOf(Node(Failing), Node("S", Failing));
            var message = MessageFor("Shared", graph, Candidate("S", "Shared"));

            StringAssert.Contains("cannot fix this by adding an assembly reference", message);
            StringAssert.Contains("circular", message);
            StringAssert.DoesNotContain("missing a reference", message);
        }

        [Test]
        public void EditorOnlySourceIntoRuntimeAssembly_WarnsPlayerBreak()
        {
            var editorSource = Node("Lib.Editor"); editorSource.IsEditorOnly = true;
            var graph = GraphOf(Node(Failing), editorSource);
            var message = MessageFor("EditorOnlyType", graph, Candidate("Lib.Editor", "Ns.EditorOnlyType"));

            StringAssert.Contains("is Editor-only while '_Nu56.P2' builds for all platforms", message);
            StringAssert.Contains("break Player builds", message);
            StringAssert.DoesNotContain("missing a reference", message);
        }

        [Test]
        public void EditorOnlySourceIntoEditorAssembly_IsAddable()
        {
            var editorSource = Node("Lib.Editor"); editorSource.IsEditorOnly = true;
            var editorFailing = Node(Failing); editorFailing.IsEditorOnly = true;
            var graph = GraphOf(editorFailing, editorSource);
            var message = MessageFor("EditorOnlyType", graph, Candidate("Lib.Editor", "Ns.EditorOnlyType"));

            StringAssert.Contains("is missing a reference to 'Lib.Editor'", message, "Editor → Editor 无边界问题");
        }

        [Test]
        public void TestAssemblySourceIntoProduction_SaysMoveType()
        {
            var tests = Node("Lib.Tests"); tests.IsTestAssembly = true;
            var graph = GraphOf(Node(Failing), tests);
            var message = MessageFor("TestHelper", graph, Candidate("Lib.Tests", "Ns.TestHelper"));

            StringAssert.Contains("is a test assembly", message);
            StringAssert.Contains("non-test assembly", message);
        }

        [Test]
        public void FailingReferencesUnknown_FallsBackToNameAttribution()
        {
            var unknown = Node(Failing, "S"); unknown.ReferencesUnknown = true;
            var message = MessageFor("X", GraphOf(unknown, Node("S")), Candidate("S", "Ns.X"));

            StringAssert.Contains("missing a reference to 'S'", message, "引用集不完整：不下'已引用'的肯定结论");
            StringAssert.DoesNotContain("already references", message);
        }

        [Test]
        public void FailingNotInGraph_OrGraphNull_FallsBackToNameAttribution()
        {
            var candidates = new[] { Candidate("Assembly-CSharp", "Game.AtpDriver") };
            StringAssert.Contains("predefined assembly",
                MessageFor("AtpDriver", GraphOf(Node("Unrelated")), candidates));
            StringAssert.Contains("predefined assembly", MessageFor("AtpDriver", null, candidates));
        }

        [Test]
        public void PredefinedSource_KeepsPredefinedWording_UnderKnownGraph()
        {
            var graph = GraphOf(Node(Failing));
            var message = MessageFor("AtpDriver", graph, Candidate("Assembly-CSharp", "Game.AtpDriver"));
            StringAssert.Contains("the type existed in 'Assembly-CSharp'", message);
            StringAssert.Contains("give the target code its own asmdef", message);
        }

        [Test]
        public void SnapshotCandidates_ReturnEveryOwnerInSnapshotOrder()
        {
            var lookup = new Dictionary<string, List<string>>
            {
                ["A"] = new() { "Nu56Dup" },
                ["B"] = new() { "Other.Nu56Dup", "Game.Outer+Inner" },
            };

            var dup = AsmdefCompileDiagnostics.FindSnapshotSourceCandidates(lookup, "Nu56Dup");
            CollectionAssert.AreEqual(new[] { "A", "B" }, dup.Select(c => c.Assembly));
            Assert.AreEqual("Other.Nu56Dup", dup[1].FullName);

            var nested = AsmdefCompileDiagnostics.FindSnapshotSourceCandidates(lookup, "Inner");
            Assert.AreEqual(1, nested.Count);
            Assert.AreEqual("Game.Outer+Inner", nested[0].FullName);

            Assert.IsEmpty(AsmdefCompileDiagnostics.FindSnapshotSourceCandidates(lookup, "Missing"));
        }

        #endregion

        private void SaveDefaultSnapshot()
        {
            AsmdefCompileDiagnostics.SaveSnapshot(
                new Dictionary<string, List<string>>
                {
                    ["Assembly-CSharp"] = new List<string> { "Game.AtpDriver", "Game.Other" },
                    ["BioSim.Shared"] = new List<string> { "BioSim.Shared.Molecule" },
                },
                TempSnapshotPath());
        }
    }
}
