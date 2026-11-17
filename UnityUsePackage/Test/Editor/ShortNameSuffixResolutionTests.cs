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
        public void AmbiguousSuffix_Diagnostics_ListsAllCandidates()
        {
            var candidates = ReflectionHelper.FindTypesByShortName("UcmdSuffixAmbTwin");
            Assert.AreEqual(2, candidates.Count, "应恰好找到两个后缀命中");

            var message = UnityMethodInvoker.BuildTypeNotFoundErrorMessage("GetComponent", "UcmdSuffixAmbTwin");
            StringAssert.Contains("ambiguous", message);
            StringAssert.Contains("UnityUse.Test.Editor.SuffixAmbA.UcmdSuffixAmbTwin", message);
            StringAssert.Contains("UnityUse.Test.Editor.SuffixAmbB.UcmdSuffixAmbTwin", message);
            StringAssert.Contains("fully qualified name", message);
            // 序列化字段直写指路（2026-11-17 run3e ISSUE-6）：FontStyle 双候选实战的
            // UCMD 语境最优路径必须出现在歧义报错里
            StringAssert.Contains("PropUtils.SetProperty", message);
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
