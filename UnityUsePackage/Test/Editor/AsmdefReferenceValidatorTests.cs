#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.Editor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 层 1（2026-10 asmdef 互操作批次）：.asmdef references 导入校验。
    /// 纯文本校验逻辑直接驱动；另含一个真实导入用例（写入临时 .asmdef → Refresh →
    /// 断言 LogError 出现；合法 asmdef 不报警）。
    /// 真实导入用例用 LockReloadAssemblies 包住——新增 asmdef 会触发脚本重编译/域重载，
    /// 无头 runner 会在测试同步结束后直接 Exit（不泵 update，无重载）；交互 Test Runner
    /// 下用例结束时临时资产已删除、程序集布局复原，与既有 runner 差异记录同类（见 AGENTS.md）。
    /// </summary>
    [TestFixture]
    public class AsmdefReferenceValidatorTests
    {
        private readonly List<(string condition, LogType type)> _logs = new();

        [SetUp]
        public void SetUp()
        {
            _logs.Clear();
            Application.logMessageReceived += Capture;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= Capture;
        }

        private void Capture(string condition, string stackTrace, LogType type) => _logs.Add((condition, type));

        private List<string> CapturedErrors =>
            _logs.Where(l => l.type == LogType.Error).Select(l => l.condition).ToList();

        /// <summary>LogAssert.Expect 消化故意触发的 LogError；反射直跑 runner 无日志作用域时跳过注册。</summary>
        private static void ExpectErrorLog(int count = 1)
        {
            try
            {
                for (int i = 0; i < count; i++)
                {
                    LogAssert.Expect(LogType.Error, new Regex(@"\[UnityUse\]\[asmdef\]"));
                }
            }
            catch (System.InvalidOperationException)
            {
            }
        }

        [Test]
        public void ValidateText_PredefinedReference_Flagged()
        {
            var errors = AsmdefReferenceValidator.ValidateAsmdefText(
                "Assets/Probe/Bad.asmdef",
                "{\"name\":\"Probe.Bad\",\"references\":[\"Assembly-CSharp\"]}");

            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("[UnityUse][asmdef]", errors[0]);
            StringAssert.Contains("Bad.asmdef", errors[0]);
            StringAssert.Contains("Assembly-CSharp", errors[0]);
            StringAssert.Contains("CS0246", errors[0], "应预告孤立 CS0246 症状");
            StringAssert.Contains("silently dropped", errors[0], "报错文案为英文");
            StringAssert.Contains("own asmdef", errors[0], "应给出修复步骤");
        }

        [Test]
        public void ValidateText_PredefinedEditorVariant_Flagged()
        {
            var errors = AsmdefReferenceValidator.ValidateAsmdefText(
                "Assets/Probe/BadEditor.asmdef",
                "{\"name\":\"Probe.BadEditor\",\"references\":[\"Assembly-CSharp-Editor\"]}");

            Assert.AreEqual(1, errors.Count, "Assembly-CSharp-Editor 同属预定义程序集");
        }

        [Test]
        public void ValidateText_MissingNameReference_Flagged()
        {
            var errors = AsmdefReferenceValidator.ValidateAsmdefText(
                "Assets/Probe/Missing.asmdef",
                "{\"name\":\"Probe.Missing\",\"references\":[\"NoSuchAssemblyZZZ\"]}");

            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("NoSuchAssemblyZZZ", errors[0]);
            StringAssert.Contains("[UnityUse][asmdef]", errors[0]);
            StringAssert.Contains("optional dependency", errors[0],
                "应提示可选依赖（有意悬空引用）可忽略，避免误报吓退用户");
        }

        [Test]
        public void ValidateText_ExistingNameReference_NoError()
        {
            // UnityMcp.Runtime 是本包已有 asmdef 程序集，合法名字引用不得报警
            var errors = AsmdefReferenceValidator.ValidateAsmdefText(
                "Assets/Probe/Good.asmdef",
                "{\"name\":\"Probe.Good\",\"references\":[\"UnityMcp.Runtime\"]}");

            Assert.AreEqual(0, errors.Count);
        }

        [Test]
        public void ValidateText_BadGuidReference_Flagged()
        {
            var errors = AsmdefReferenceValidator.ValidateAsmdefText(
                "Assets/Probe/Guid.asmdef",
                "{\"name\":\"Probe.Guid\",\"references\":[\"GUID:0123456789abcdef0123456789abcdef\"]}");

            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("GUID", errors[0]);
            StringAssert.Contains("0123456789abcdef0123456789abcdef", errors[0]);
        }

        [Test]
        public void ValidateText_NoReferences_Empty()
        {
            var errors = AsmdefReferenceValidator.ValidateAsmdefText(
                "Assets/Probe/Bare.asmdef",
                "{\"name\":\"Probe.Bare\"}");

            Assert.AreEqual(0, errors.Count, "无 references 的 asmdef 不报警");
        }

        // ── 路径门控（2026-10-08 Unity Recorder 误报修复）：包供应商的悬空引用是合法可选依赖 ──

        [Test]
        public void ValidateText_PackagePath_DanglingRefs_Skipped()
        {
            // Unity Recorder 实测场景：引用未安装的 HDRP/collections 等可选依赖——
            // Packages/ 与 Library/PackageCache/ 下的 asmdef 不做名字/GUID 校验
            var json = "{\"name\":\"Unity.Recorder.Editor\",\"references\":[" +
                       "\"Unity.RenderPipelines.HighDefinition.Runtime\"," +
                       "\"Unity.RenderPipelines.HighDefinition.Editor\"," +
                       "\"Unity.OpenImageIO\"," +
                       "\"Unity.Collections\"]}";
            var errors = AsmdefReferenceValidator.ValidateAsmdefText(
                "Library/PackageCache/com.unity.recorder@5.1.0/Editor/Unity.Recorder.Editor.asmdef", json);

            Assert.AreEqual(0, errors.Count, "包 asmdef 的可选依赖悬空引用不报警");

            var embedded = AsmdefReferenceValidator.ValidateAsmdefText(
                "Packages/com.some.vendor/Editor/Some.Editor.asmdef",
                "{\"name\":\"Some.Editor\",\"references\":[\"NoSuchOptionalDep\"]}");
            Assert.AreEqual(0, embedded.Count, "嵌入式包（Packages/ 下）同样跳过");
        }

        [Test]
        public void ValidateText_PackagePath_PredefinedRef_StillFlagged()
        {
            // 预定义程序集引用对任何路径都是真错误（固定字面量，零误报），不受门控限制
            var errors = AsmdefReferenceValidator.ValidateAsmdefText(
                "Packages/com.some.vendor/Editor/Some.Editor.asmdef",
                "{\"name\":\"Some.Editor\",\"references\":[\"Assembly-CSharp\"]}");

            Assert.AreEqual(1, errors.Count, "包 asmdef 引用预定义程序集仍应报错");
        }

        [Test]
        public void Import_InvalidAsmdef_LogsTaggedError_ValidAsmdef_Silent()
        {
            // 每个 asmdef 独占子目录：同目录多个 asmdef 会让 Unity 自身打
            // [Error] "Folder ... contains multiple asmdef files"（未登记的 LogError
            // 在真实 TestRunner 下判失败——2026-10-09 run_tests 8 败之一）
            const string relDir = "Assets/UnityUseAsmdefProbe";
            var absDir = Path.Combine(Application.dataPath, "UnityUseAsmdefProbe");

            EditorApplication.LockReloadAssemblies();
            try
            {
                var badDir = Path.Combine(absDir, "Bad");
                var goodDir = Path.Combine(absDir, "Good");
                Directory.CreateDirectory(badDir);
                Directory.CreateDirectory(goodDir);
                File.WriteAllText(Path.Combine(badDir, "ProbeBad.asmdef"),
                    "{\"name\":\"UnityUse.Probe.Bad\",\"references\":[\"Assembly-CSharp\"]}");
                File.WriteAllText(Path.Combine(goodDir, "ProbeGood.asmdef"),
                    "{\"name\":\"UnityUse.Probe.Good\",\"references\":[\"UnityMcp.Runtime\"]}");

                ExpectErrorLog();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var asmdefErrors = CapturedErrors.Where(c => c.Contains("[UnityUse][asmdef]")).ToList();
                Assert.AreEqual(1, asmdefErrors.Count,
                    "只有坏 asmdef 应报一条；合法引用不得报警。实际：" +
                    string.Join(" | ", asmdefErrors));
                StringAssert.Contains("Assembly-CSharp", asmdefErrors[0]);
                StringAssert.Contains("ProbeBad.asmdef", asmdefErrors[0]);
            }
            finally
            {
                // 先删临时资产并刷新（仍锁着重载），复原程序集布局后再解锁
                if (Directory.Exists(absDir)) Directory.Delete(absDir, true);
                var dirMeta = absDir + ".meta";
                if (File.Exists(dirMeta)) File.Delete(dirMeta);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                EditorApplication.UnlockReloadAssemblies();
            }
        }
    }
}
