#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UCMD 隐式类型别名的脚本可达性契约（internal-by-design 设计锁定）。
    ///
    /// PropUtils / DebugUtils / TmpUtils / BackgroundRunManager 自 2026-11-21 起为 internal：
    /// 用户程序集不得 C# 直调（防意外依赖），UCMD 脚本经隐式别名 / 全限定名反射调用不受影响
    /// （类型解析走 GetTypes() 全量索引、成员经 Public 标志枚举，均与类型可见性无关）。
    /// 该脚本通道是"文档化 API 依赖实现细节"——本fixture把细节变成显式契约：任何重构若改变
    /// 可达性（如 GetExportedTypes / IsVisible 过滤、隐式别名映射漂移），这里先行失败，
    /// 而不是内嵌文档教用户写的脚本静默死亡。设计取舍见 DesignDecisions.md 决策记录 2026-11-21。
    /// </summary>
    [TestFixture]
    public class ScriptAliasVisibilityTests
    {
        [Test]
        public void PropUtils_ImplicitAlias_Callable_From_Ucmd()
        {
            var r = ScriptRunner.DoString(
                "var go = new GameObject(\"alias_proputils_probe\");\n" +
                "var ok = PropUtils.HasProperty(go, \"m_IsActive\");\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return ok;");
            Assert.IsTrue(r.success, r.error != null ? $"{r.error.message}" : "DoString failed");
            Assert.IsTrue(r.result != null && r.result.return_value is bool ok && ok,
                $"HasProperty(m_IsActive) 应为 true，实得 {r.result?.return_value}");
        }

        [Test]
        public void DebugUtils_ImplicitAlias_Callable_From_Ucmd()
        {
            // 探针类来自测试程序集（跨程序集解析 + 公共成员枚举一并覆盖）
            var r = ScriptRunner.DoString(
                "var probe = new UnityUse.Test.Editor.AliasProbe();\n" +
                "return DebugUtils.HasField(probe, \"x\");");
            Assert.IsTrue(r.success, r.error != null ? $"{r.error.message}" : "DoString failed");
            Assert.IsTrue(r.result != null && r.result.return_value is bool ok && ok,
                $"HasField(x) 应为 true，实得 {r.result?.return_value}");
        }

        [Test]
        public void TmpUtils_ImplicitAlias_Callable_From_Ucmd()
        {
            // 只断言"可解析可调用返回 bool"，不断言 TmpRenderable 值——是否可渲染由
            // TMP Essentials 决定（见 TmpUtilsTests 的 Assume 策略），与本契约无关
            var r = ScriptRunner.DoString("return TmpUtils.TmpRenderable;");
            Assert.IsTrue(r.success, r.error != null ? $"{r.error.message}" : "DoString failed");
            Assert.IsTrue(r.result != null && r.result.return_value is bool,
                $"TmpRenderable 应返回 bool，实得 {r.result?.return_value}");
        }

        [Test]
        public void BackgroundRunManager_FullyQualifiedName_Callable_From_Ucmd()
        {
            // SKILL.md 字面命令形态（全限定名）；只读 Enabled getter，不改 EditorPrefs
            var r = ScriptRunner.DoString("return UnityUse.Editor.BackgroundRunManager.Enabled;");
            Assert.IsTrue(r.success, r.error != null ? $"{r.error.message}" : "DoString failed");
            Assert.IsTrue(r.result != null && r.result.return_value is bool,
                $"Enabled 应返回 bool，实得 {r.result?.return_value}");
        }
    }

    /// <summary>DebugUtils 别名探针：唯一目的是让脚本经跨程序集解析命中一个公共字段。</summary>
    public class AliasProbe
    {
        public int x = 42;
    }
}
#endif
