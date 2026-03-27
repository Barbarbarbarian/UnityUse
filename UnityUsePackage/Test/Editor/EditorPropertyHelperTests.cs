#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.Editor;
using UnityUse.Test.Dummies;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// PropUtils.TryGetProperty 和 PropUtils.TrySetArrayElement 单元测试
    /// （PropUtils.SetProperty / GetProperty / HasProperty / GetPropertyType 测试见 PropUtilsTests.cs）
    /// </summary>
    [TestFixture]
    public class PropUtilsTryTests
    {
        #region TryGetProperty — null sentinel 修复

        [Test]
        public void TryGetProperty_NullObjectReference_ReturnsTrue()
        {
            // _nullableRef 是一个初始值为 null 的 [SerializeField] GameObject 字段
            // 修复前：TryGetProperty 将 null 值误判为"未找到"，返回 false
            // 修复后：区分"未找到"和"值为 null"，返回 true
            var go = new GameObject("Test");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                bool found = PropUtils.TryGetProperty(mono, "_nullableRef", out var value);
                Assert.That(found, Is.True, "应找到属性，即使值为 null");
                Assert.That(value, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TryGetProperty_NonExistent_ReturnsFalse()
        {
            var go = new GameObject("Test");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                bool found = PropUtils.TryGetProperty(mono, "NonExistentField", out var value);
                Assert.That(found, Is.False);
                Assert.That(value, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TryGetProperty_NullTarget_ReturnsFalse()
        {
            bool found = PropUtils.TryGetProperty(null, "AnyField", out var value);
            Assert.That(found, Is.False);
            Assert.That(value, Is.Null);
        }

        [Test]
        public void TryGetProperty_ExistingField_ReturnsValue()
        {
            var go = new GameObject("Test");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                bool found = PropUtils.TryGetProperty(mono, "PublicField", out var value);
                Assert.That(found, Is.True);
                Assert.That(value, Is.EqualTo("Public Field"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        #endregion

        #region TrySetArrayElement

        [Test]
        public void TrySetArrayElement_SetsStringElement()
        {
            var go = new GameObject("Test");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // 修改 _stringListSerializeField[1] 从 "beta" 到 "modified"
                bool result = PropUtils.TrySetArrayElement(mono, "_stringListSerializeField", 1, "modified");
                Assert.That(result, Is.True);

                // 通过 SerializedObject 读取验证持久化
                bool found = PropUtils.TryGetProperty(mono, "_stringListSerializeField.Array.data[1]", out var value);
                Assert.That(found, Is.True);
                Assert.That(value, Is.EqualTo("modified"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TrySetArrayElement_FirstElement()
        {
            var go = new GameObject("Test");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                bool result = PropUtils.TrySetArrayElement(mono, "_stringListSerializeField", 0, "first");
                Assert.That(result, Is.True);

                bool found = PropUtils.TryGetProperty(mono, "_stringListSerializeField.Array.data[0]", out var value);
                Assert.That(found, Is.True);
                Assert.That(value, Is.EqualTo("first"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TrySetArrayElement_OutOfRange_ReturnsFalse()
        {
            var go = new GameObject("Test");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                bool result = PropUtils.TrySetArrayElement(mono, "_stringListSerializeField", 99, "out");
                Assert.That(result, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TrySetArrayElement_NullTarget_ReturnsFalse()
        {
            bool result = PropUtils.TrySetArrayElement(null, "field", 0, "value");
            Assert.That(result, Is.False);
        }

        [Test]
        public void TrySetArrayElement_NonExistentField_ReturnsFalse()
        {
            var go = new GameObject("Test");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                bool result = PropUtils.TrySetArrayElement(mono, "NonExistentList", 0, "value");
                Assert.That(result, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        #endregion
    }
}
#endif
