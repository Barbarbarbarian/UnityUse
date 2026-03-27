#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.Test.Dummies;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// Executor 序列化集成测试
    /// 验证脚本执行器在编辑器模式下通过 SerializedObject 进行属性读写的行为
    /// </summary>
    [TestFixture]
    public class ExecutorSerializationTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region 成员赋值序列化

        [Test]
        public void MemberAssignment_PublicField_Persists()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono.PublicField = \"Modified\";" +
                "mono.PublicField;"
            );
            Assert.That(result, Is.EqualTo("Modified"));
        }

        [Test]
        public void MemberAssignment_PrivateSerializeField_Persists()
        {
            // [SerializeField] 私有字段可通过 SerializedObject 正常读写
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono._privateSerializedField = \"ScriptModified\";" +
                "mono._privateSerializedField;"
            );
            Assert.That(result, Is.EqualTo("ScriptModified"));
        }

        #endregion

        #region 成员读取序列化

        [Test]
        public void MemberRead_NullObjectReference_ReturnsNull()
        {
            // _nullableRef 初始值为 null，TryGetProperty 区分"未找到"和"值为 null"
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono._nullableRef;"
            );
            Assert.That(result, Is.Null);
        }

        [Test]
        public void MemberRead_PrivateSerializeField_ReturnsValue()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono._privateSerializedField;"
            );
            Assert.That(result, Is.EqualTo("Private SerializedField"));
        }

        #endregion

        #region 索引赋值序列化（public 字段）

        [Test]
        public void IndexerAssignment_OnPublicList_ModifiesElement()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono.StringList[0] = \"modified\";" +
                "mono.StringList[0];"
            );
            Assert.That(result, Is.EqualTo("modified"));
        }

        [Test]
        public void IndexerAssignment_OnPublicList_MiddleElement()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono.StringList[1] = \"second\";" +
                "mono.StringList[1];"
            );
            Assert.That(result, Is.EqualTo("second"));
        }

        [Test]
        public void IndexerAssignment_OnPublicList_DoesNotAffectOtherElements()
        {
            var result0 = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono.StringList[1] = \"changed\";" +
                "mono.StringList[0];"
            );
            Assert.That(result0, Is.EqualTo("Apple"));

            var result2 = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono.StringList[1] = \"changed\";" +
                "mono.StringList[2];"
            );
            Assert.That(result2, Is.EqualTo("Orange"));
        }

        [Test]
        public void IndexerRead_OnPublicList_ReturnsElement()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono.StringList[2];"
            );
            Assert.That(result, Is.EqualTo("Orange"));
        }

        #endregion

        #region 私有成员访问应报错

        [Test]
        public void DirectAccess_PrivateListField_ThrowsError()
        {
            // 直接访问私有 List 字段应抛异常，提示使用 PropUtils
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(
                    "var go = new GameObject(\"Test\");" +
                    "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                    "mono._stringListSerializeField[0];"
                )
            );
            Assert.That(ex.Message, Does.Contain("Cannot access member").Or.Contain("_stringListSerializeField"));
        }

        [Test]
        public void DirectRead_PrivateField_ThrowsError()
        {
            // 直接读取不可序列化的私有字段应抛异常
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(
                    "var go = new GameObject(\"Test\");" +
                    "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                    "mono._privateField;"
                )
            );
            Assert.That(ex.Message, Does.Contain("Cannot access member").Or.Contain("_privateField"));
        }

        [Test]
        public void DirectWrite_PrivateField_ThrowsError()
        {
            // 直接写入不可序列化的私有字段应抛异常
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(
                    "var go = new GameObject(\"Test\");" +
                    "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                    "mono._privateField = \"hacked\";"
                )
            );
            Assert.That(ex.Message, Does.Contain("Cannot access member").Or.Contain("_privateField"));
        }

        #endregion

        #region 序列化路径端到端验证

        [Test]
        public void WriteAndRead_PrivateSerializeField_RoundTrip()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono._privateSerializedField = \"RoundTrip\";" +
                "mono._privateSerializedField;"
            );
            Assert.That(result, Is.EqualTo("RoundTrip"));
        }

        [Test]
        public void WriteAndRead_PublicListIndexer_RoundTrip()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "mono.StringList[2] = \"last\";" +
                "mono.StringList[2];"
            );
            Assert.That(result, Is.EqualTo("last"));
        }

        #endregion
    }
}
#endif
