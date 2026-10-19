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
            Application.logMessageReceived += Capture;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= Capture;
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
