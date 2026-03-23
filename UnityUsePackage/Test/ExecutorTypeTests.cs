using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor.Tests {
    /// <summary>
    /// Executor 类型相关测试
    /// 包含完全限定名、using 语句、泛型实例化等测试
    /// </summary>
    [TestFixture]
    public class ExecutorTypeTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Fully Qualified Type Name Tests

        [Test]
        public void Executor_FullyQualifiedTypeName_ShortName_Vector3()
        {
            // 测试短类型名创建对象
            var result = _testHelper.ExecuteScript("new Vector3(1, 2, 3);");
            Assert.IsNotNull(result);
            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        [Test]
        public void Executor_FullyQualifiedTypeName_FullPath_Vector3()
        {
            // 测试完全限定类型名创建对象
            var result = _testHelper.ExecuteScript("new UnityEngine.Vector3(1, 2, 3);");
            Assert.IsNotNull(result);
            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        [Test]
        public void Executor_FullyQualifiedTypeName_SceneManager_ShortName()
        {
            // 测试 SceneManager 短名称解析为 TypeReference
            var result = _testHelper.ExecuteScript("SceneManager;");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityUse.ScriptExecutor.TypeReference>(result);
            var typeRef = (UnityUse.ScriptExecutor.TypeReference)result;
            Assert.AreEqual(typeof(UnityEngine.SceneManagement.SceneManager), typeRef.Type);
        }

        [Test]
        public void Executor_FullyQualifiedTypeName_SceneManager_FullPath()
        {
            // 测试完全限定类型名解析为 TypeReference
            var result = _testHelper.ExecuteScript("UnityEngine.SceneManagement.SceneManager;");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityUse.ScriptExecutor.TypeReference>(result);
            var typeRef = (UnityUse.ScriptExecutor.TypeReference)result;
            Assert.AreEqual(typeof(UnityEngine.SceneManagement.SceneManager), typeRef.Type);
        }

        #endregion

        #region Using Statement Tests

        [Test]
        public void Executor_UsingStatement_ShortName()
        {
            // 测试 using 导入命名空间后使用短名称
            var result = _testHelper.ExecuteScript(@"
using UnityEngine.SceneManagement;
SceneManager;
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityUse.ScriptExecutor.TypeReference>(result);
            var typeRef = (UnityUse.ScriptExecutor.TypeReference)result;
            Assert.AreEqual(typeof(UnityEngine.SceneManagement.SceneManager), typeRef.Type);
        }

        [Test]
        public void Executor_UsingStatement_CreateObject()
        {
            // 测试 using 后创建对象（假设已导入命名空间）
            var result = _testHelper.ExecuteScript(@"
using UnityEngine;
new Vector3(1, 2, 3);
");
            Assert.IsNotNull(result);
            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        #endregion

        #region Generic Type Instantiation Tests

        [Test]
        public void Executor_GenericType_List_String()
        {
            // 测试 List<string> 实例化
            var result = _testHelper.ExecuteScript("var list = new List<string>(); list.Add(\"hello\"); list.Add(\"world\"); list.Count;");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Executor_GenericType_List_Int()
        {
            // 测试 List<int> 实例化
            var result = _testHelper.ExecuteScript("var list = new List<int>(); list.Add(10); list.Add(20); list.Add(30); list.Count;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_GenericType_Dictionary()
        {
            // 测试 Dictionary<string, int> 实例化
            var result = _testHelper.ExecuteScript("var dict = new Dictionary<string, int>(); dict[\"one\"] = 1; dict[\"two\"] = 2; dict.Count;");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Executor_GenericType_List_WithCapacity()
        {
            // 测试带构造参数的 List 实例化
            var result = _testHelper.ExecuteScript("var list = new List<string>(10); list.Add(\"test\"); list.Count;");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void Executor_GenericType_FullName()
        {
            // 测试使用完全限定名实例化
            var result = _testHelper.ExecuteScript("var list = new System.Collections.Generic.List<string>(); list.Add(\"a\"); list.Count;");
            Assert.AreEqual(1, result);
        }

        #endregion
    }
}
