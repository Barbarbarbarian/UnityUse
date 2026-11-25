#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.Editor;

namespace UnityUse.Test
{
    /// <summary>
    /// 程序集依赖图（NU-56 归因修复）：asmdef references 解析（名字 / GUID / 预编译 DLL / 悬空）、
    /// 预定义程序集对 autoReferenced 的自动引用、传递依赖、引用未知标记。
    /// Unity 采集（CompilationPipeline + AssetDatabase）由沙箱活体验收覆盖——这里只锁纯函数。
    /// </summary>
    [TestFixture]
    public class AssemblyDependencyGraphTests
    {
        private static AssemblyNodeInput Asmdef(string name, params string[] references) => new()
        {
            Name = name,
            RawReferences = new List<string>(references),
        };

        private static AssemblyNodeInput Predefined(string name) => new() { Name = name, IsPredefined = true };

        private static readonly Dictionary<string, string> NoGuids = new();
        private static readonly HashSet<string> NoExternal = new();

        [Test]
        public void DirectAndTransitive_Dependencies()
        {
            var graph = AssemblyGraph.Build(
                new[] { Asmdef("A", "B"), Asmdef("B", "C"), Asmdef("C") }, NoGuids, NoExternal);

            Assert.IsTrue(graph.ReferencesDirectly("A", "B"));
            Assert.IsFalse(graph.ReferencesDirectly("A", "C"), "传递依赖不是直接引用——C# 使用类型需要直接引用");
            Assert.IsTrue(graph.DependsTransitively("A", "C"));
            Assert.IsTrue(graph.DependsTransitively("B", "C"));
            Assert.IsFalse(graph.DependsTransitively("C", "A"));
            Assert.IsFalse(graph.DependsTransitively("A", "A"), "自己不算依赖自己");
            Assert.IsFalse(graph.ReferencesDirectly("X", "A"), "图外程序集的否定结论为 false");
        }

        [Test]
        public void Cycle_DoesNotHang_AndReportsBothDirections()
        {
            var graph = AssemblyGraph.Build(
                new[] { Asmdef("A", "B"), Asmdef("B", "A") }, NoGuids, NoExternal);

            Assert.IsTrue(graph.DependsTransitively("A", "B"));
            Assert.IsTrue(graph.DependsTransitively("B", "A"));
        }

        [Test]
        public void Predefined_AutoReferencesAutoReferencedAsmdefsOnly()
        {
            var hidden = Asmdef("Hidden.Runtime");
            hidden.AutoReferenced = false;
            var graph = AssemblyGraph.Build(
                new[] { Predefined("Assembly-CSharp"), Predefined("Assembly-CSharp-Editor"), Asmdef("Lib.Runtime"), hidden },
                NoGuids, NoExternal);

            Assert.IsTrue(graph.ReferencesDirectly("Assembly-CSharp", "Lib.Runtime"));
            Assert.IsTrue(graph.ReferencesDirectly("Assembly-CSharp-Editor", "Lib.Runtime"));
            Assert.IsFalse(graph.ReferencesDirectly("Assembly-CSharp", "Hidden.Runtime"),
                "autoReferenced=false 的程序集对预定义程序集不可见——这正是 Agent 新建 asmdef 后 Assembly-CSharp 报 CS0246 的成因");
        }

        [Test]
        public void References_ResolveByNameGuidAndExternal()
        {
            var guidToName = new Dictionary<string, string> { ["guid-lib"] = "Lib.Runtime" };
            var external = new HashSet<string> { "Newtonsoft.Json" };
            var graph = AssemblyGraph.Build(
                new[] { Asmdef("App", "Lib.Runtime", "GUID:guid-lib", "Newtonsoft.Json"), Asmdef("Lib.Runtime") },
                guidToName, external);

            Assert.IsTrue(graph.ReferencesDirectly("App", "Lib.Runtime"));
            Assert.IsFalse(graph.ReferencesUnknown("App"), "预编译 DLL 引用是合法外部引用，不算未知");
        }

        [Test]
        public void DanglingReference_MarksReferencesUnknown()
        {
            var graph = AssemblyGraph.Build(
                new[] { Asmdef("App", "Lib.Runtime", "NoSuch.Asmdef", "GUID:gone"), Asmdef("Lib.Runtime") },
                NoGuids, NoExternal);

            Assert.IsTrue(graph.ReferencesUnknown("App"),
                "悬空名字/GUID 引用意味着引用集不完整——消费方不得据此断言'没有引用 X'");
            Assert.IsFalse(graph.ReferencesUnknown("Lib.Runtime"));
        }

        [Test]
        public void SelfReference_Ignored()
        {
            var graph = AssemblyGraph.Build(new[] { Asmdef("A", "A") }, NoGuids, NoExternal);
            Assert.IsFalse(graph.ReferencesDirectly("A", "A"));
            Assert.IsFalse(graph.DependsTransitively("A", "A"));
        }

        [Test]
        public void Flags_EditorOnlyAndTestAssemblies()
        {
            var editor = Asmdef("Lib.Editor"); editor.IsEditorOnly = true;
            var tests = Asmdef("Lib.Tests", "Lib.Runtime"); tests.IsTestAssembly = true;
            var graph = AssemblyGraph.Build(new[] { Asmdef("Lib.Runtime"), editor, tests }, NoGuids, NoExternal);

            Assert.IsTrue(graph.IsEditorOnly("Lib.Editor"));
            Assert.IsFalse(graph.IsEditorOnly("Lib.Runtime"));
            Assert.IsTrue(graph.IsTestAssembly("Lib.Tests"));
            Assert.IsTrue(graph.Contains("Lib.Runtime"));
            Assert.IsFalse(graph.Contains("Missing"));
        }

        [Test]
        public void ResolveReference_ClassifiesThreeWays()
        {
            var guidToName = new Dictionary<string, string> { ["g1"] = "Lib.Runtime" };
            var asmdefNames = new HashSet<string> { "App", "Lib.Runtime" };
            var external = new HashSet<string> { "Newtonsoft.Json" };

            Assert.AreEqual("Lib.Runtime",
                AssemblyGraph.ResolveReference("Lib.Runtime", guidToName, asmdefNames, external, out var dangling));
            Assert.IsFalse(dangling);
            Assert.AreEqual("Lib.Runtime",
                AssemblyGraph.ResolveReference("GUID:g1", guidToName, asmdefNames, external, out dangling));
            Assert.IsFalse(dangling);
            Assert.IsNull(
                AssemblyGraph.ResolveReference("Newtonsoft.Json", guidToName, asmdefNames, external, out dangling));
            Assert.IsFalse(dangling, "预编译 DLL：不是脚本依赖，也不是悬空");
            Assert.IsNull(AssemblyGraph.ResolveReference("Ghost", guidToName, asmdefNames, external, out dangling));
            Assert.IsTrue(dangling, "既非 asmdef 名也非已加载程序集 → 悬空");
            Assert.IsNull(AssemblyGraph.ResolveReference("GUID:nope", guidToName, asmdefNames, external, out dangling));
            Assert.IsTrue(dangling, "GUID 指向不存在的 asmdef → 悬空");
        }

        [Test]
        public void ParseAsmdefReferences_StringArray_LegacyGuidObjects_AndAutoReferenced()
        {
            var modern = AssemblyGraph.ParseAsmdefReferences(
                "{ \"name\": \"App\", \"references\": [\"Lib.Runtime\", \"GUID:abc123\"], \"autoReferenced\": false }");
            Assert.IsTrue(modern.ok);
            CollectionAssert.AreEqual(new[] { "Lib.Runtime", "GUID:abc123" }, modern.references);
            Assert.IsFalse(modern.autoReferenced);

            var legacy = AssemblyGraph.ParseAsmdefReferences(
                "{ \"references\": [ \"Lib.Runtime\", { \"GUID\": \"abc123\" } ] }");
            Assert.IsTrue(legacy.ok);
            CollectionAssert.AreEqual(new[] { "Lib.Runtime", "GUID:abc123" }, legacy.references);
            Assert.IsTrue(legacy.autoReferenced, "autoReferenced 缺省为 true");
        }

        [Test]
        public void ParseAsmdefReferences_Malformed_ReportsNotOk()
        {
            var broken = AssemblyGraph.ParseAsmdefReferences("{ not json !!");
            Assert.IsFalse(broken.ok, "解析失败必须显式报告——调用方把节点标记为引用未知");
            Assert.IsFalse(AssemblyGraph.ParseAsmdefReferences(null).ok);
            Assert.IsFalse(AssemblyGraph.ParseAsmdefReferences("   ").ok);
        }

        [Test]
        public void UnknownReferences_PropagateToGraph()
        {
            var broken = Asmdef("App", "Lib.Runtime");
            broken.ReferencesUnknown = true;
            var graph = AssemblyGraph.Build(new[] { broken, Asmdef("Lib.Runtime") }, NoGuids, NoExternal);

            Assert.IsTrue(graph.ReferencesUnknown("App"));
            Assert.IsTrue(graph.ReferencesDirectly("App", "Lib.Runtime"), "已知的边仍然可用——未知只禁止否定结论");
        }
    }
}
