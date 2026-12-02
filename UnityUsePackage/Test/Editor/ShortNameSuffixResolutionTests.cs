#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 层 3（2026-10 asmdef 互操作批次）：短名唯一后缀兜底 + 解析失败路径诊断。
    /// 探针类型在本文件底部：UcmdSuffixProbeUnique（带命名空间但短名全局唯一，
    /// 应命中后缀兜底）、SuffixAmbA/SuffixAmbB.UcmdSuffixAmbTwin（同名歧义，
    /// 应拒绝解析并在报错里列出全部候选）。
    /// </summary>
    [TestFixture]
    public class ShortNameSuffixResolutionTests
    {
        [Test]
        public void UniqueSuffix_ShortName_Resolves()
        {
            var resolved = ReflectionHelper.ResolveType("UcmdSuffixProbeUnique");
            Assert.IsNotNull(resolved, "全局唯一短名应经唯一后缀兜底解析成功");
            Assert.AreEqual("UnityUse.Test.Editor.UcmdSuffixProbeUnique", resolved!.FullName);
        }

        [Test]
        public void AmbiguousSuffix_ShortName_ReturnsNull()
        {
            Assert.IsNull(ReflectionHelper.ResolveType("UcmdSuffixAmbTwin"),
                "歧义短名不得静默选边——必须由报错路径列出候选");
        }

        [Test]
        public void SameFullNameDistinctTypes_Reindex_DedupesInstancesKeepsBothTypes()
        {
            // NU-65（run3k-MCP S1）：同全名、不同程序集的两个真实类型定义（原始现场为
            // Unity 2022 中 UnityEditor 与 UnityEditor.CoreModule 各有一份
            // UnityEditor.SearchService.Scene；2021 仅有一份，故改用自建跨程序集探针
            // UnityUse.Test.SameFullNameProbe.UcmdSameFullNameTwin，Runtime.Tests 与
            // Editor.Tests 各定义一份 internal 类，全版本确定性复现）。
            // 旧去重守卫 `fullNameCache[FullName] == type` 在此双向失效：两者轮流顶替全名
            // 缓存槽，守卫恒 false，重跑 Preload 后各进两次，歧义报错把同一候选列两遍。
            // 回归锁两层语义：
            //   ① 去重：重跑 Preload 后每个（类型, 程序集）只出现一次；
            //   ② 不吞歧义：同全名的两个不同类型都必须保留（按全名去重会把它压成
            //      first-match 静默错绑——这正是本修复第一版的错误形态，实测证伪后纠正）
            var preloadedField = typeof(ReflectionHelper).GetField("_isPreloaded",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(preloadedField, "ReflectionHelper._isPreloaded not found (implementation changed)");

            const string probeFullName = "UnityUse.Test.SameFullNameProbe.UcmdSameFullNameTwin";
            var before = ReflectionHelper.FindTypesByShortName("UcmdSameFullNameTwin");
            Assert.AreEqual(2, before.Count,
                "前提：Runtime.Tests 与 Editor.Tests 的两个同全名探针类型均应在场，实际："
                + string.Join(" ; ", before.Select(c => c.AssemblyQualifiedName)));

            // 强制重跑 Preload——制造"同类型再次枚举"的条件（E3 探针也会触发，但测试顺序不可依赖）
            preloadedField!.SetValue(null, false);
            ReflectionHelper.PreloadAllTypes();
            var after = ReflectionHelper.FindTypesByShortName("UcmdSameFullNameTwin").ToList();

            // ① 去重：同一实例不得出现两次
            for (var i = 0; i < after.Count; i++)
                for (var j = i + 1; j < after.Count; j++)
                    Assert.AreNotSame(after[i], after[j],
                        $"重跑 Preload 后同一类型实例被重复索引：{after[i].AssemblyQualifiedName}");

            // ② 不吞歧义：同全名的不同类型都要在，且数量与重跑前一致（没有多也没有少）
            var distinctTwins = after.Where(c => c.FullName == probeFullName)
                .Select(c => c.AssemblyQualifiedName).Distinct().ToList();
            Assert.AreEqual(2, distinctTwins.Count,
                "同全名的不同类型（Runtime.Tests / Editor.Tests 各一个）必须都保留为真歧义候选，实际："
                + string.Join(" ; ", distinctTwins));
            Assert.AreEqual(after.Count, before.Count,
                "重跑 Preload 前后候选集必须一致（幂等）");
        }

        [Test]
        public void AmbiguousSuffix_Diagnostics_ListsAllCandidates()
        {
            var candidates = ReflectionHelper.FindTypesByShortName("UcmdSuffixAmbTwin");
            Assert.AreEqual(2, candidates.Count, "应恰好找到两个后缀命中");

            var message = UnityMethodInvoker.BuildTypeNotFoundErrorMessage("GetComponent", "UcmdSuffixAmbTwin");
            StringAssert.Contains("ambiguous", message);
            StringAssert.Contains("UnityUse.Test.Editor.SuffixAmbA.UcmdSuffixAmbTwin", message);
            StringAssert.Contains("UnityUse.Test.Editor.SuffixAmbB.UcmdSuffixAmbTwin", message);
            StringAssert.Contains("fully qualified name", message);
            // 反向锁（NU-65 条件化）：class 候选的歧义不带 PropUtils 提示——那条指路只对
            // "枚举值写进序列化字段"成立；Scene/Image 类类型歧义每条报错白带三行是噪声
            //（run3k-MCP S1 实测）
            StringAssert.DoesNotContain("PropUtils.SetProperty", message);
        }

        [Test]
        public void AmbiguousEnumCandidates_Diagnostics_CarryPropUtilsBypass()
        {
            // 正向锁（2026-11-17 run3e ISSUE-6 的原意，NU-65 条件化后由枚举探针承担）：
            // FontStyle 双候选实战——候选含枚举时，序列化字段直写的 UCMD 最短路径必须在场
            var candidates = ReflectionHelper.FindTypesByShortName("UcmdSuffixAmbEnumTwin");
            Assert.IsTrue(candidates.Count >= 2 && candidates.All(c => c.IsEnum),
                "前提：两个枚举歧义探针在场且均为枚举");

            var message = UnityMethodInvoker.BuildTypeNotFoundErrorMessage("GetComponent", "UcmdSuffixAmbEnumTwin");
            StringAssert.Contains("ambiguous", message);
            StringAssert.Contains("PropUtils.SetProperty", message,
                "枚举候选的歧义必须带序列化字段直写指路（NU-25 的原始诉求）");
        }

        [Test]
        public void SameFullNameCandidates_Diagnostics_ExplainIndistinguishability()
        {
            // NU-65（run3k-MCP S1）：两个程序集各有同全名真实定义（Runtime.Tests 与 Editor.Tests 的
            // UcmdSameFullNameTwin），全限定名相同——候选对 agent 不可区分。报错必须点明并给出
            // 真能区分的路（getType 的程序集限定名形态）
            var message = UnityMethodInvoker.BuildTypeNotFoundErrorMessage("GetComponent", "UcmdSameFullNameTwin");
            StringAssert.Contains("share a fully-qualified name", message,
                "同全名候选存在时必须说明全限定名无法区分");
            StringAssert.Contains("getType(", message);
            StringAssert.Contains("AssemblyName", message);
            StringAssert.DoesNotContain("PropUtils.SetProperty", message,
                "候选无枚举——不得带序列化字段直写提示");
        }

        [Test]
        public void Hint_NonExistentShortName_ReturnsNull()
        {
            Assert.IsNull(ReflectionHelper.BuildShortNameResolutionHint("NoSuchTypeAnywhere12345"),
                "真正不存在的类型名不应制造诊断噪音");
        }

        [Test]
        public void PredefinedAssemblyNote_Contains_FixGuidance()
        {
            var note = ReflectionHelper.BuildPredefinedAssemblyNote("Foo", "Game.Foo", "Assembly-CSharp");
            StringAssert.Contains("predefined assembly 'Assembly-CSharp'", note);
            StringAssert.Contains("fully qualified name", note);
            StringAssert.Contains("silently dropped", note);
            StringAssert.Contains("give that code its own asmdef", note);
        }

        [Test]
        public void PredefinedAssemblyName_Detection()
        {
            Assert.IsTrue(ReflectionHelper.IsPredefinedScriptAssemblyName("Assembly-CSharp"));
            Assert.IsTrue(ReflectionHelper.IsPredefinedScriptAssemblyName("Assembly-CSharp-Editor"));
            Assert.IsTrue(ReflectionHelper.IsPredefinedScriptAssemblyName("assembly-csharp")); // 大小写不敏感
            Assert.IsFalse(ReflectionHelper.IsPredefinedScriptAssemblyName("Assembly-CSharpExtra"));
            Assert.IsFalse(ReflectionHelper.IsPredefinedScriptAssemblyName("UnityMcp.Runtime"));
        }

        // ---- 执行器端到端 ----

        [Test]
        public void Script_UniqueShortName_StaticAccess_Succeeds()
        {
            var path = WriteTempScript("suffix_probe_ok.ucmd",
                "UcmdSuffixProbeUnique.MarkerValue;\n");
            var result = ScriptCommands.ExecuteScript(ParamsJson(path));
            Assert.IsTrue(result.success, "唯一短名应经后缀兜底解析为 TypeReference，静态字段读取成功："
                + string.Join("; ", result.errors?.Select(e => e.message) ?? new List<string>()));
        }

        [Test]
        public void Script_AmbiguousShortName_ErrorListsCandidates()
        {
            var path = WriteTempScript("suffix_probe_amb.ucmd",
                "UcmdSuffixAmbTwin.MarkerValue;\n");
            ExpectFailureLog();
            var result = ScriptCommands.ExecuteScript(ParamsJson(path));
            Assert.IsFalse(result.success, "歧义短名解析失败，脚本应报错");
            var text = string.Join("\n", result.errors?.Select(e => e.message) ?? new List<string>());
            StringAssert.Contains("ambiguous", text);
            StringAssert.Contains("SuffixAmbA", text);
            StringAssert.Contains("SuffixAmbB", text);
        }

        private static string WriteTempScript(string name, string content)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            var path = Path.Combine(projectRoot, "Temp", name);
            File.WriteAllText(path, content);
            return $"Temp/{name}";
        }

        private static string ParamsJson(string scriptPath)
            => "{\"script_path\":\"" + scriptPath + "\"}";

        // 与 ScriptCommandsHintTests 相同的守卫：故意失败的脚本会落 Debug.LogError，
        // 需 LogAssert.Expect 消化；AntlrTestRunner（反射直跑）没有日志作用域时跳过注册
        private static void ExpectFailureLog()
        {
            try
            {
                LogAssert.Expect(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
            }
            catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope"))
            {
            }
        }
    }
}

namespace UnityUse.Test.Editor
{
    /// <summary>后缀兜底探针：短名全局唯一（带命名空间），裸短名必须解析成功。</summary>
    public class UcmdSuffixProbeUnique
    {
        public static int MarkerValue = 42;
    }
}

namespace UnityUse.Test.Editor.SuffixAmbA
{
    /// <summary>歧义探针 A：与 SuffixAmbB 同短名。</summary>
    public class UcmdSuffixAmbTwin
    {
        public static int MarkerValue = 1;
    }
}

namespace UnityUse.Test.Editor.SuffixAmbB
{
    /// <summary>歧义探针 B：与 SuffixAmbA 同短名。</summary>
    public class UcmdSuffixAmbTwin
    {
        public static int MarkerValue = 2;
    }
}

// 枚举歧义孪生（NU-65 条件化的正向锁）：FontStyle/FontStyles 双候选实战的复刻——
// 候选均为枚举时，歧义报错才携带 PropUtils 序列化字段直写指路
namespace UnityUse.Test.Editor.SuffixAmbEnumA
{
    public enum UcmdSuffixAmbEnumTwin { A = 0, B = 1 }
}

namespace UnityUse.Test.Editor.SuffixAmbEnumB
{
    public enum UcmdSuffixAmbEnumTwin { X = 0, Y = 1 }
}

// 同全名跨程序集探针（Editor.Tests 侧）：与 Test/Runtime/TestHelper.cs 里的同名 internal 类配对
namespace UnityUse.Test.SameFullNameProbe
{
    internal class UcmdSameFullNameTwin { }
}
