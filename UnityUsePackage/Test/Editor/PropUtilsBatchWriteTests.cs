#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-60-A（run3j-CLI S2 的结构性解）：PropUtils.SetProperties 批量写入。
    /// 锁定四层：①批量落盘（新 SerializedObject 回读）；②原子性——解析期失败
    /// （路径不存在）与写入期失败（引用槽类型不符）都必须零部分写入（run3j 的
    /// 教训就是"部分生效 + 静默"）；③分派矩阵——Boolean 槽传 int 1 直接工作
    ///（run3j 反事实：同样的值、正路 API）；④UCMD 双调用形态——变长平铺
    ///（binder ParamArray 打包，Format 探针已证）与预构建 object[]。
    /// </summary>
    [TestFixture]
    public class PropUtilsBatchWriteTests
    {
        private readonly TestHelper _testHelper = new();

        public class Nu61BatchComponent : MonoBehaviour
        {
            public int count = 7;
            public float rate = 1.5f;
            public string label = "orig";
            public bool flag = false;
            public Material mat;
        }

        [Test]
        public void BatchThreeFields_PersistsInOneCall()
        {
            var go = new GameObject("nu61a");
            try
            {
                var c = go.AddComponent<Nu61BatchComponent>();
                var written = UnityUse.Editor.PropUtils.SetProperties(
                    c, "count", 42, "rate", 2.75, "label", "batched");
                Assert.AreEqual(3, written.count, "返回写入计数（确认面，NU-154 起为 result.count）");
                Assert.AreEqual(3, written.fields.Count, "echo 逐字段回读（NU-154）");
                Assert.IsTrue(written.fields[0].valueSet);
                using var so = new UnityEditor.SerializedObject(c);
                Assert.AreEqual(42, so.FindProperty("count").intValue);
                Assert.AreEqual(2.75f, so.FindProperty("rate").floatValue, 1e-6f);
                Assert.AreEqual("batched", so.FindProperty("label").stringValue);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ResolvePhaseFailure_NothingWritten()
        {
            var go = new GameObject("nu61b");
            try
            {
                var c = go.AddComponent<Nu61BatchComponent>();
                var ex = Assert.Throws<System.InvalidOperationException>(() =>
                    UnityUse.Editor.PropUtils.SetProperties(c, "count", 42, "no_such_field_xyz", 1));
                StringAssert.Contains("pair 2", ex.Message, "报错必须点名第几对");
                StringAssert.Contains("no_such_field_xyz", ex.Message);
                using var so = new UnityEditor.SerializedObject(c);
                Assert.AreEqual(7, so.FindProperty("count").intValue,
                    "解析期失败：第 1 对也不得写入（零部分写入）");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void WritePhaseFailure_NothingWritten()
        {
            // 写入期失败（DEF-3 引用槽校验）： SerializedObject 未 Apply 的写入随
            // dispose 丢弃——先写的对不落地（原子性的后半）
            var go = new GameObject("nu61c");
            var mat = new Material(Shader.Find("Standard"));
            try
            {
                var c = go.AddComponent<Nu61BatchComponent>();
                var ex = Assert.Throws<System.InvalidOperationException>(() =>
                    UnityUse.Editor.PropUtils.SetProperties(c, "count", 42, "mat", go));
                StringAssert.Contains("pair 2", ex.Message);
                using var so = new UnityEditor.SerializedObject(c);
                Assert.AreEqual(7, so.FindProperty("count").intValue,
                    "写入期失败：先成功写入的对也必须回滚到未落地状态");
                // 正确类型照常可写（防御性校验不误伤）
                Assert.DoesNotThrow(() =>
                    UnityUse.Editor.PropUtils.SetProperties(c, "count", 42, "mat", mat));
                Assert.AreEqual(42, new UnityEditor.SerializedObject(c).FindProperty("count").intValue);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(mat);
            }
        }

        [Test]
        public void MalformedPairs_ThrowLoudly()
        {
            var go = new GameObject("nu61d");
            try
            {
                var c = go.AddComponent<Nu61BatchComponent>();
                var odd = Assert.Throws<System.InvalidOperationException>(() =>
                    UnityUse.Editor.PropUtils.SetProperties(c, "count", 1, "label"));
                StringAssert.Contains("odd count", odd.Message);
                var empty = Assert.Throws<System.InvalidOperationException>(() =>
                    UnityUse.Editor.PropUtils.SetProperties(c));
                StringAssert.Contains("no path/value pairs", empty.Message);
                var nonString = Assert.Throws<System.InvalidOperationException>(() =>
                    UnityUse.Editor.PropUtils.SetProperties(c, 123, 1));
                StringAssert.Contains("non-string path", nonString.Message);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void Ucmd_VariadicCallForm_Works()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"nu61e\");\n" +
                "var l = go.AddComponent(\"Light\");\n" +
                "PropUtils.SetProperties(l, \"m_Intensity\", 2.5, \"m_BounceIntensity\", 0.5);\n" +
                "var r = \"\" + l.intensity + \"|\" + l.bounceIntensity;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return r;");
            Assert.AreEqual("2.5|0.5", result, "变长平铺调用（binder ParamArray 打包）必须通");
        }

        [Test]
        public void Ucmd_PrebuiltArrayCallForm_Works()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"nu61f\");\n" +
                "var l = go.AddComponent(\"Light\");\n" +
                "var pairs = new object[] { \"m_Intensity\", 3.5 };\n" +
                "PropUtils.SetProperties(l, pairs);\n" +
                "var r = \"\" + l.intensity;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return r;");
            Assert.AreEqual("3.5", result, "预构建 object[] 调用形态（2 实参对 2 形参直配）必须通");
        }

        [Test]
        public void Ucmd_BooleanSlotFromInt_TheRun3jCounterfactual()
        {
            // run3j 反事实：同样的值（1）、正路 API——Boolean 槽经分派 Convert.ToBoolean
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"nu61g\");\n" +
                "var l = go.AddComponent(\"Light\");\n" +
                "l.enabled = false;\n" +
                "PropUtils.SetProperties(l, \"m_Enabled\", 1, \"m_Intensity\", 1.25);\n" +
                "var r = l.enabled;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return r;");
            Assert.AreEqual(true, result, "Boolean 槽传 int 1 必须经分派工作（手搓 intValue 的静默拒收对照）");
        }
    }
}
#endif
