#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.Editor;
using UnityUse.Test;
using UnityUse.Test.Dummies;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    [TestFixture]
    public class PropUtilsTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region SetProperty 测试

        [Test]
        public void PropUtils_SetProperty_SetsPrivateSerializeField()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act
                var result = PropUtils.SetProperty(mono, "_privateSerializedField", "ModifiedValue");

                // Assert
                Assert.That(result, Is.True);
                var value = PropUtils.GetProperty(mono, "_privateSerializedField");
                Assert.That(value, Is.EqualTo("ModifiedValue"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_SetProperty_SetsPublicField()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act
                var result = PropUtils.SetProperty(mono, "PublicField", "NewPublicValue");

                // Assert
                Assert.That(result, Is.True);
                var value = PropUtils.GetProperty(mono, "PublicField");
                Assert.That(value, Is.EqualTo("NewPublicValue"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_SetProperty_SetsIntegerField()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act
                var result = PropUtils.SetProperty(mono, "PublicField", 123);

                // Assert - should convert to string since PublicField is string type
                Assert.That(result, Is.True);
                var value = PropUtils.GetProperty(mono, "PublicField");
                Assert.That(value, Is.EqualTo("123"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        #endregion

        #region GetProperty 测试

        [Test]
        public void PropUtils_GetProperty_GetsPrivateSerializeField()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act
                var value = PropUtils.GetProperty(mono, "_privateSerializedField");

                // Assert
                Assert.That(value, Is.EqualTo("Private SerializedField"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_GetProperty_GetsPublicField()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act
                var value = PropUtils.GetProperty(mono, "PublicField");

                // Assert
                Assert.That(value, Is.EqualTo("Public Field"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_GetProperty_ReturnsNullForNonExistentProperty()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act
                var value = PropUtils.GetProperty(mono, "NonExistentProperty");

                // Assert
                Assert.That(value, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_GetProperty_ReturnsNullForNullTarget()
        {
            // Act
            var value = PropUtils.GetProperty(null, "AnyProperty");

            // Assert
            Assert.That(value, Is.Null);
        }

        #endregion

        #region HasProperty 测试

        [Test]
        public void PropUtils_HasProperty_ReturnsTrueForExistingField()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act & Assert
                Assert.That(PropUtils.HasProperty(mono, "PublicField"), Is.True);
                Assert.That(PropUtils.HasProperty(mono, "_privateSerializedField"), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_HasProperty_ReturnsFalseForNonExistentField()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act & Assert
                Assert.That(PropUtils.HasProperty(mono, "NonExistentField"), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_HasProperty_ReturnsFalseForNullTarget()
        {
            // Act & Assert
            Assert.That(PropUtils.HasProperty(null, "AnyProperty"), Is.False);
        }

        #endregion

        #region TryGetProperty 测试

        [Test]
        public void PropUtils_TryGetProperty_NullObjectReference_ReturnsTrue()
        {
            var go = new GameObject("TestObject");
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
        public void PropUtils_TryGetProperty_NonExistent_ReturnsFalse()
        {
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                bool found = PropUtils.TryGetProperty(mono, "NonExistentProperty", out var value);
                Assert.That(found, Is.False);
                Assert.That(value, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_TryGetProperty_NullTarget_ReturnsFalse()
        {
            bool found = PropUtils.TryGetProperty(null, "AnyProperty", out var value);
            Assert.That(found, Is.False);
            Assert.That(value, Is.Null);
        }

        [Test]
        public void PropUtils_TryGetProperty_ExistingField_ReturnsValue()
        {
            var go = new GameObject("TestObject");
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

        #region TrySetArrayElement 测试

        [Test]
        public void PropUtils_TrySetArrayElement_SetsStringElement()
        {
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                bool result = PropUtils.TrySetArrayElement(mono, "_stringListSerializeField", 1, "modified");
                Assert.That(result, Is.True);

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
        public void PropUtils_TrySetArrayElement_OutOfRange_ReturnsFalse()
        {
            var go = new GameObject("TestObject");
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
        public void PropUtils_TrySetArrayElement_NullTarget_ReturnsFalse()
        {
            bool result = PropUtils.TrySetArrayElement(null, "field", 0, "value");
            Assert.That(result, Is.False);
        }

        [Test]
        public void PropUtils_TrySetArrayElement_NonExistentField_ReturnsFalse()
        {
            var go = new GameObject("TestObject");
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

        #region GetPropertyType 测试

        [Test]
        public void PropUtils_GetPropertyType_ReturnsCorrectType()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act
                var propType = PropUtils.GetPropertyType(mono, "PublicField");

                // Assert
                Assert.That(propType, Is.EqualTo("String"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_GetPropertyType_ReturnsNullForNonExistentProperty()
        {
            // Arrange
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                // Act
                var propType = PropUtils.GetPropertyType(mono, "NonExistentProperty");

                // Assert
                Assert.That(propType, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        #endregion

        #region 通过脚本调用测试

        [Test]
        public void PropUtils_Script_SetProperty_SetsPrivateField()
        {
            // 使用完全限定类型名通过脚本调用
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "UnityUse.Editor.PropUtils.SetProperty(mono, \"_privateSerializedField\", \"ScriptValue\");" +
                "UnityUse.Editor.PropUtils.GetProperty(mono, \"_privateSerializedField\");"
            );

            Assert.That(result, Is.EqualTo("ScriptValue"));
        }

        [Test]
        public void PropUtils_Script_HasProperty_ReturnsTrue()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");" +
                "var mono = go.AddComponent(\"UnityUse.Test.Dummies.DummyMonoBehaviour\");" +
                "UnityUse.Editor.PropUtils.HasProperty(mono, \"PublicField\");"
            );

            Assert.That(result, Is.True);
        }

        #endregion
    }
}
#endif