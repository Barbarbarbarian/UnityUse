using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.Runtime;

namespace UnityUse.Test
{
    [TestFixture]
    public class DebugUtilsTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region 字段操作测试

        [Test]
        public void DebugUtils_GetFieldValue_GetsPrivateField()
        {
            // 使用完全限定类型名创建对象，然后获取私有字段
            var result = _testHelper.ExecuteScript(
                "var obj = new UnityUse.Test.Dummies.PureCsharpClass();" +
                "UnityUse.Runtime.DebugUtils.GetFieldValue(obj, \"_privateField\");"
            );

            Assert.That(result, Is.EqualTo("Private Field"));
        }

        [Test]
        public void DebugUtils_GetFieldValue_GetsPublicField()
        {
            var result = _testHelper.ExecuteScript(
                "var obj = new UnityUse.Test.Dummies.PureCsharpClass();" +
                "UnityUse.Runtime.DebugUtils.GetFieldValue(obj, \"PublicField\");"
            );

            Assert.That(result, Is.EqualTo("Public Field"));
        }

        [Test]
        public void DebugUtils_SetFieldValue_UpdatesPrivateField()
        {
            var result = _testHelper.ExecuteScript(
                "var obj = new UnityUse.Test.Dummies.PureCsharpClass();" +
                "UnityUse.Runtime.DebugUtils.SetFieldValue(obj, \"_privateField\", \"Modified\");" +
                "UnityUse.Runtime.DebugUtils.GetFieldValue(obj, \"_privateField\");"
            );

            Assert.That(result, Is.EqualTo("Modified"));
        }

        #endregion

        #region 属性操作测试

        [Test]
        public void DebugUtils_GetPropertyValue_GetsPropertyValue()
        {
            var result = _testHelper.ExecuteScript(
                "var obj = new UnityUse.Test.Dummies.PureCsharpClass();" +
                "UnityUse.Runtime.DebugUtils.GetPropertyValue(obj, \"PrivateFieldProp\");"
            );

            Assert.That(result, Is.EqualTo("Private Field"));
        }

        [Test]
        public void DebugUtils_SetPropertyValue_UpdatesProperty()
        {
            var result = _testHelper.ExecuteScript(
                "var obj = new UnityUse.Test.Dummies.PureCsharpClass();" +
                "UnityUse.Runtime.DebugUtils.SetPropertyValue(obj, \"PrivateFieldProp\", \"NewPropValue\");" +
                "UnityUse.Runtime.DebugUtils.GetPropertyValue(obj, \"PrivateFieldProp\");"
            );

            Assert.That(result, Is.EqualTo("NewPropValue"));
        }

        #endregion

        #region 类型信息测试

        [Test]
        public void DebugUtils_HasField_ReturnsTrue()
        {
            var result = _testHelper.ExecuteScript(
                "var obj = new UnityUse.Test.Dummies.PureCsharpClass();" +
                "UnityUse.Runtime.DebugUtils.HasField(obj, \"_privateField\");"
            );

            Assert.That(result, Is.True);
        }

        [Test]
        public void DebugUtils_HasField_ReturnsFalse()
        {
            var result = _testHelper.ExecuteScript(
                "var obj = new UnityUse.Test.Dummies.PureCsharpClass();" +
                "UnityUse.Runtime.DebugUtils.HasField(obj, \"NonExistentField\");"
            );

            Assert.That(result, Is.False);
        }

        #endregion
    }
}