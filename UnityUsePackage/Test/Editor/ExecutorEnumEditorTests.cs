#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.Test;
using UnityEditor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UnityEditor 程序集枚举的成员求值测试（须 Editor 测试程序集——Runtime 测试引用不到 UnityEditor）。
    ///
    /// 背景 bug 复盘（agent 实战）：
    ///   PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Complete, InteractionMode.AutomatedAction)
    ///   → "Object of type 'StaticMemberReference' cannot be converted to type 'PrefabUnpackMode'"
    /// 真实根因：PrefabUnpackMode 的成员是 Completely 而非 Complete（拼写错误）——GetField 正确返回
    /// null，求值静默产出 StaticMemberReference 占位，方法绑定时报出误导性的类型转换错误。
    /// 修复：枚举成员统一 Enum.Parse（member access 两处 + TryResolveStaticMemberValue）；
    /// 不存在的枚举成员立即报清晰错误并列出可用成员（枚举不可能有方法/属性成员）。
    /// Runtime 侧的 ExecutorEnumTests 用 DummyEnum 覆盖绑定路径。
    /// </summary>
    [TestFixture]
    public class ExecutorEnumEditorTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        [Test]
        public void Executor_EditorEnum_PrefabUnpackMode_MemberResolvesToValue()
        {
            // 短名 + using（与用户脚本同构），正确成员名 Completely
            var result = _testHelper.ExecuteScript("using UnityEditor;\nPrefabUnpackMode.Completely;");
            Assert.AreEqual(PrefabUnpackMode.Completely, result);
        }

        [Test]
        public void Executor_EditorEnum_InteractionMode_MemberResolvesToValue()
        {
            var result = _testHelper.ExecuteScript("using UnityEditor;\nInteractionMode.AutomatedAction;");
            Assert.AreEqual(InteractionMode.AutomatedAction, result);
        }

        [Test]
        public void Executor_EditorEnum_FullyQualified_MemberResolvesToValue()
        {
            // 全限定名写法（不依赖 using）也应命中 Enum.Parse 路径
            var result = _testHelper.ExecuteScript("UnityEditor.PrefabUnpackMode.Completely;");
            Assert.AreEqual(PrefabUnpackMode.Completely, result);
        }

        [Test]
        public void Executor_EditorEnum_CastIntToRealEnum()
        {
            // int→enum 强转（写法 2），用真实 UnityEditor 枚举钉住 cast 修复
            var result = _testHelper.ExecuteScript("using UnityEditor;\n(PrefabUnpackMode)1;");
            Assert.AreEqual((PrefabUnpackMode)1, result);
        }

        [Test]
        public void Executor_EditorEnum_WrongMemberName_ThrowsWithAvailableMembers()
        {
            // 拼错成员名（Complete ≠ Completely）：期望立即报清晰错误并列出可用成员，
            // 而不是静默产出 StaticMemberReference、在方法绑定时报误导性转换错误
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("using UnityEditor;\nPrefabUnpackMode.Complete;"));
            StringAssert.Contains("Completely", ex.Message);
            StringAssert.Contains("OutermostRoot", ex.Message);
        }
    }
}
#endif
