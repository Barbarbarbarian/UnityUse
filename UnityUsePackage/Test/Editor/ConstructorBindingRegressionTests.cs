#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

// 模拟 Amplify Shader Editor 的类型形状（2026-11-11 WaterTreatment 事故）：
// 全局命名空间类 + 嵌套同名 struct（无构造函数）。裸名 "Rect" 曾被它以
// _globalTypeCache 短名索引劫持（嵌套类型继承声明类型的 Namespace →
// Namespace==null 条件误收录），静默压过 UnityEngine.Rect。
// 必须在全局命名空间（namespace 外）定义。
public class AseShapeProbe
{
    public struct Rect
    {
        public float Left;
        public float Top;
        public float Right;
        public float Bottom;
    }
}

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 构造绑定与裸名解析回归（2026-11-11 WaterTreatment 事故两缺陷）：
    /// A = 多原生重载类型错绑（Texture2D 三个 4 参构造，宽松 ConvertValue 曾把
    ///     TextureFormat.RGBA32(4) 按值转成 DefaultFormat(4)、false→0 转
    ///     TextureCreationFlags(0)，反射顺序第一个构造被错绑 → fmt=YUY2）。
    ///     修复 = 绑定器两轮制（严格实例匹配优先）+ 枚举目标转换收紧
    ///     （跨枚举/bool/浮点拒绝）+ 多候选诊断日志。
    /// B = 裸名解析被全局类嵌套类型劫持（WindowsUtil+Rect 抢在 using 组合之前）。
    ///     修复 = _globalTypeCache 仅收顶层类型（DeclaringType==null）。
    /// </summary>
    [TestFixture]
    public class ConstructorBindingRegressionTests
    {
        private readonly TestHelper _testHelper = new();

        [Test]
        public void Texture2D_FourArgs_BindsTextureFormatOverload_NotGraphicsFormat()
        {
            var format = _testHelper.ExecuteScript(@"
var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
return t.format;");
            Assert.AreEqual(TextureFormat.RGBA32, format, "多原生重载下必须选中 (int,int,TextureFormat,bool)，不是反射顺序第一个 DefaultFormat/GraphicsFormat 构造");
        }

        [Test]
        public void Texture2D_SetPixelApplyGetPixel_RoundTrips()
        {
            var p0 = _testHelper.ExecuteScript(@"
var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
t.SetPixel(0, 0, Color.red);
t.SetPixel(1, 0, Color.green);
t.Apply();
return t.GetPixel(0, 0);");
            var p1 = _testHelper.ExecuteScript(@"
var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
t.SetPixel(0, 0, Color.red);
t.SetPixel(1, 0, Color.green);
t.Apply();
return t.GetPixel(1, 0);");
            Assert.AreEqual(Color.red, p0, "SetPixel→Apply→GetPixel 必须回写（YUY2 噪声即错绑症状）");
            Assert.AreEqual(Color.green, p1);
        }

        [Test]
        public void Texture2D_EncodeToPNG_SaneSize()
        {
            var len = _testHelper.ExecuteScript(@"
var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
t.SetPixel(0, 0, Color.red);
t.Apply();
return t.EncodeToPNG().Length;");
            var pngLength = (int)len!;
            Assert.That(pngLength, Is.GreaterThan(50).And.LessThan(1000),
                "4x4 双色 PNG 应为百字节级（错绑成 packed 格式后按 RGBA 解码出噪声图）");
        }

        [Test]
        public void BareRect_WithNestedGlobalSameName_ResolvesToUnityEngineRect()
        {
            // 本程序集定义了 AseShapeProbe+Rect（全局类嵌套、无构造）——事故形状
            var fullName = _testHelper.ExecuteScript("return typeof(Rect).FullName;");
            Assert.AreEqual("UnityEngine.Rect", fullName,
                "全局类的嵌套同名类型不得以短名劫持裸名解析（using UnityEngine 默认导入必须先命中）");

            var w = _testHelper.ExecuteScript("var r = new Rect(0f, 0f, 1f, 2f); return r.width;");
            Assert.AreEqual(1f, w);
            var h = _testHelper.ExecuteScript("var r = new Rect(0f, 0f, 1f, 2f); return r.height;");
            Assert.AreEqual(2f, h);
        }

        [Test]
        public void BareRect_StaticCall_MinMaxRect_Works()
        {
            var r = _testHelper.ExecuteScript("return Rect.MinMaxRect(0f, 0f, 2f, 3f).width;");
            Assert.AreEqual(2f, r);
        }

        [Test]
        public void ConstructorMatrix_BasicShapes_RoundTrip()
        {
            // 基础构造形状矩阵：内建分支（Vector3/Color/Quaternion）与 binder 路径
            //（Rect/Color32/GameObject/泛型容量）混编——错绑修复不得破坏任何一支
            Assert.AreEqual(1.5f, _testHelper.ExecuteScript("var v = new Vector3(1.5f, 2f, 3f); return v.x;"));
            Assert.AreEqual(0.5f, _testHelper.ExecuteScript("var c = new Color(0.25f, 0.5f, 0.75f, 1f); return c.g;"));
            Assert.AreEqual(4, _testHelper.ExecuteScript("var c32 = new Color32(1, 2, 3, 4); return c32.a;"));
            Assert.AreEqual(3f, _testHelper.ExecuteScript("var r = new Rect(1f, 2f, 3f, 4f); return r.width;"));
            Assert.AreEqual(1f, _testHelper.ExecuteScript("var q = new Quaternion(0f, 0f, 0f, 1f); return q.w;"));
            Assert.AreEqual("probe_ctor_matrix", _testHelper.ExecuteScript(
                "var go = new GameObject(\"probe_ctor_matrix\"); var n = go.name; UnityEngine.Object.DestroyImmediate(go); return n;"));
            Assert.AreEqual(8, _testHelper.ExecuteScript("var l = new List<int>(8); return l.Capacity;"));
        }
    }
}
#endif
