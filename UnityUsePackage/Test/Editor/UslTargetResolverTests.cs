#nullable enable
#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityUse.Usl;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UslTargetResolver 寻址统一测试（2026-09：GameObject.Find → SceneAddress）。
    /// 覆盖：无前缀普通路径兼容、前导斜杠容忍、找到但未激活的精确错误、
    /// 未找到 + 上下文救济（父节点子物体列表）、未知 scheme 带指引报错。
    /// scene: 限定与 DDOL 解析需要命名场景/播放态——headless 匿名场景无法覆盖
    /// （SceneAddressTests 同款限制），由 MyGame 狗食验证。
    /// </summary>
    [TestFixture]
    public class UslTargetResolverTests
    {
#nullable enable
        private GameObject? _root;
        private GameObject? _child;
#nullable restore

        [SetUp]
        public void SetUp()
        {
            // 不用 HideAndDontSave：该标志的根不进场景根列表，SceneAddress 枚举不到
            //（与 SceneAddressTests 同款惯例：普通对象 + TearDown 销毁）
            _root = new GameObject("ResolverRoot");
            _child = new GameObject("Child", typeof(RectTransform));
            _child.transform.SetParent(_root!.transform, false);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private static UslTarget Path(string p) => new() { Path = p };

        [Test]
        public void PlainPath_NoPrefix_Resolves()
        {
            var ok = UslTargetResolver.TryResolve(Path("ResolverRoot/Child"),
                out _, out var go, out var error, out _);
            Assert.IsTrue(ok, error);
            Assert.IsNotNull(go);
            Assert.AreEqual("Child", go!.name);
        }

        [Test]
        public void LeadingSlash_Resolves()
        {
            // get_object/list_hierarchy 的 path 字段带前导斜杠——复制即用，不踩空
            var ok = UslTargetResolver.TryResolve(Path("/ResolverRoot/Child"),
                out _, out var go, out var error, out _);
            Assert.IsTrue(ok, error);
            Assert.IsNotNull(go);
        }

        [Test]
        public void InactiveTarget_FailsWithPreciseError()
        {
            _child!.SetActive(false);
            var ok = UslTargetResolver.TryResolve(Path("ResolverRoot/Child"),
                out _, out _, out var error, out _);

            Assert.IsFalse(ok, "交互动词要求 activeInHierarchy——点不到看不见的 UI");
            StringAssert.Contains("found but inactive", error!);
            StringAssert.Contains("wait-until-active", error!, "错误应给出补救指向");
        }

        [Test]
        public void MissingTarget_NotFound_WithChildrenRemediation()
        {
            var ok = UslTargetResolver.TryResolve(Path("ResolverRoot/Nope"),
                out _, out _, out var error, out var context);

            Assert.IsFalse(ok);
            StringAssert.Contains("not found", error!);
            StringAssert.Contains("children: [Child]", context!, "上下文救济应列出父节点实际子物体");
        }

        [Test]
        public void UnknownScheme_ErrorsWithGuidance()
        {
            var ok = UslTargetResolver.TryResolve(Path("asset:Some/Thing"),
                out _, out _, out var error, out _);

            Assert.IsFalse(ok);
            StringAssert.Contains("Unsupported path scheme", error!);
            StringAssert.Contains("scene:", error!, "报错应指向正确的 scheme");
        }

        [Test]
        public void CoordinateTarget_BypassesResolution()
        {
            var ok = UslTargetResolver.TryResolve(new UslTarget { HasCoord = true, X = 100, Y = 200 },
                out var pos, out var go, out _, out _);
            Assert.IsTrue(ok);
            Assert.IsNull(go);
            Assert.AreEqual(100f, pos.x, 0.01f);
            Assert.AreEqual(200f, pos.y, 0.01f);
        }
    }
}
#endif
