using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityEngine;
using UnityEngine.UI;

namespace UnityUse.Test
{
    /// <summary>
    /// new GameObject(name, params Type[]) 组件参数回归测试。
    ///
    /// 背景 bug（2026-09-16 输入演练场狗食发现）：Executor 对 new GameObject 的特判只转发
    /// name 参数、静默丢弃 typeof(...) 组件列表——GameObject 创建成功但组件缺失，
    /// 后续 GetComponent 返回 null、赋值报"setter threw an exception"，全程无任何提示。
    /// 修复后：组件列表转发到 Unity 构造器；非 Type 参数显式报错（绝不静默丢弃）。
    /// </summary>
    [TestFixture]
    public class ExecutorGameObjectCtorTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        [Test]
        public void Ctor_WithSingleComponent_ComponentExists()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"CtorCanvas\", typeof(Canvas)); return go.GetComponent<Canvas>();");

            Assert.IsInstanceOf<Canvas>(result, "typeof(Canvas) 组件应随构造创建");
        }

        [Test]
        public void Ctor_WithMultipleComponents_AllExist()
        {
            var result = _testHelper.ExecuteScript(@"using UnityEngine.UI;
var go = new GameObject(""CtorBtn"", typeof(RectTransform), typeof(Image), typeof(Button));
var img = go.GetComponent<Image>();
var btn = go.GetComponent<Button>();
return img != null && btn != null;");

            Assert.AreEqual(true, result, "typeof 列表中的每个组件都应随构造创建");
        }

        [Test]
        public void Ctor_NameOnly_StillWorks()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"CtorPlain\"); return go.name;");

            Assert.AreEqual("CtorPlain", result);
        }

        [Test]
        public void Ctor_NoArgs_StillWorks()
        {
            Assert.DoesNotThrow(() => _testHelper.ExecuteScript("new GameObject();"));
        }

        [Test]
        public void Ctor_NonTypeArg_ThrowsExplicitError()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var go = new GameObject(\"CtorBad\", 42);"));

            StringAssert.Contains("must be a Type", ex!.Message,
                "非 Type 参数应显式报错而非静默丢弃");
        }

        [TearDown]
        public void TearDown()
        {
            // 测试创建的物体会留在（无场景持久化要求的）当前场景，统一清理
            foreach (var name in new[] { "CtorCanvas", "CtorBtn", "CtorPlain", "CtorBad" })
            {
                var go = GameObject.Find(name);
                if (go != null) Object.DestroyImmediate(go);
            }
        }
    }
}
