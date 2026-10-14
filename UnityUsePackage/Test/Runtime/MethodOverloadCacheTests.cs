using NUnit.Framework;

namespace UnityUse.Test {
    /// <summary>
    /// 测试方法缓存的重载正确性
    /// 验证缓存 key (Type, methodName, paramCount) 在参数类型不同时不会返回错误的重载
    /// </summary>
    [TestFixture]
    public class MethodOverloadCacheTests {
        private readonly TestHelper _testHelper = new TestHelper();

        private const string DummyType = "UnityUse.Test.Dummies.MethodOverloadDummy";

        [Test]
        public void OverloadCache_IntArg_ResolvesCorrectly()
        {
            var result = _testHelper.ExecuteScript($@"
var obj = new {DummyType}();
obj.Echo(42);
");
            Assert.AreEqual("int:42", result);
        }

        [Test]
        public void OverloadCache_StringArg_ResolvesCorrectly()
        {
            var result = _testHelper.ExecuteScript($@"
var obj = new {DummyType}();
obj.Echo(""hello"");
");
            Assert.AreEqual("string:hello", result);
        }

        [Test]
        public void OverloadCache_FloatArg_ResolvesCorrectly()
        {
            var result = _testHelper.ExecuteScript($@"
var obj = new {DummyType}();
obj.Echo(3.14);
");
            Assert.AreEqual("float:3.14", result);
        }

        [Test]
        public void OverloadCache_AlternatingIntAndString_SameExecution()
        {
            // 核心测试：同一脚本中交替调用不同参数类型的重载
            // 验证缓存不会导致第二次调用返回错误的重载
            var result = _testHelper.ExecuteScript($@"
var obj = new {DummyType}();
var a = obj.Echo(42);
var b = obj.Echo(""hello"");
var c = obj.Echo(7);
a + ""|"" + b + ""|"" + c;
");
            Assert.AreEqual("int:42|string:hello|int:7", result);
        }

        [Test]
        public void OverloadCache_AlternatingStringAndFloat_SameExecution()
        {
            var result = _testHelper.ExecuteScript($@"
var obj = new {DummyType}();
var a = obj.Echo(""world"");
var b = obj.Echo(2.5);
var c = obj.Echo(""test"");
a + ""|"" + b + ""|"" + c;
");
            Assert.AreEqual("string:world|float:2.5|string:test", result);
        }

        [Test]
        public void OverloadCache_TwoArgOverloads_AlternatingTypes()
        {
            // 两个参数的重载：Merge(int, int) vs Merge(string, string)
            var result = _testHelper.ExecuteScript($@"
var obj = new {DummyType}();
var a = obj.Merge(3, 4);
var b = obj.Merge(""x"", ""y"");
var c = obj.Merge(10, 20);
a + ""|"" + b + ""|"" + c;
");
            Assert.AreEqual("int:7|string:xy|int:30", result);
        }

        [Test]
        public void OverloadCache_MathMax_IntThenDouble()
        {
            // 用 Math.Max 验证：(int,int) vs (double,double) 同参数数量不同类型。
            // 2026-10-14 起裸 Math 解析为 System.Math（核心短名表移除，旧映射是 UnityEngine.Mathf），
            // double 重载返回 Double——不再硬转型 float（装箱 double 不能 unbox 成 float）
            var result1 = _testHelper.ExecuteScript("Math.Max(1, 2);");
            Assert.AreEqual(2, result1);

            var result2 = _testHelper.ExecuteScript("Math.Max(1.5, 2.5);");
            Assert.AreEqual(2.5, System.Convert.ToDouble(result2), 0.001);

            // 再次调用 int 版本验证缓存没有污染
            var result3 = _testHelper.ExecuteScript("Math.Max(10, 20);");
            Assert.AreEqual(20, result3);
        }

        [Test]
        public void OverloadCache_RepeatedCalls_SameOverload()
        {
            // 重复调用同一重载不应受缓存影响
            var result = _testHelper.ExecuteScript($@"
var obj = new {DummyType}();
var results = new List<string>();
results.Add(obj.Echo(1));
results.Add(obj.Echo(2));
results.Add(obj.Echo(3));
results[0] + "","" + results[1] + "","" + results[2];
");
            Assert.AreEqual("int:1,int:2,int:3", result);
        }
    }
}
