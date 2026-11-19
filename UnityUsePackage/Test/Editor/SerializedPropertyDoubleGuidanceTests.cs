#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-5（run3g/h 两轮复踩）：2022.3 的 SerializedPropertyType 无 Double 成员——
    /// runner 按 Double 比较报 "has no member"，错误曾无版本语义指引。现在点名
    /// "double 字段以 Float 暴露"。附带锁定 PropUtils 对 double 值写 Float 槽的
    /// 自动转换（修复方向②的"已工作"部分——实测 SetPropertyValue 走 Convert.ToSingle）。
    /// </summary>
    [TestFixture]
    public class SerializedPropertyDoubleGuidanceTests
    {
        private readonly TestHelper _testHelper = new();

        [Test]
        public void EnumMemberMissing_SerializedPropertyTypeDouble_PointerToFloat()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(
                    "var go = new GameObject(\"nu5\");\n" +
                    "var p = new SerializedObject(go.GetComponent<Transform>()).FindProperty(\"m_LocalPosition.x\");\n" +
                    "var isDouble = p.propertyType == SerializedPropertyType.Double;\n" +
                    "UnityEngine.Object.DestroyImmediate(go); return isDouble;"));
            StringAssert.Contains("has no member 'Double'", ex.Message);
            StringAssert.Contains("exposes double fields as Float", ex.Message,
                "版本差异指引必须在场——这是 NU-5 的核心诉求");
            StringAssert.Contains("floatValue", ex.Message);
        }

        [Test]
        public void PropUtils_DoubleValue_ToFloatSlot_AutoConverts()
        {
            var go = new GameObject("nu5b");
            try
            {
                var tr = go.GetComponent<Transform>();
                // double 字面量（无后缀 = UCMD double）写 Float 槽——Convert.ToSingle 通道
                Assert.DoesNotThrow(() =>
                    UnityUse.Editor.PropUtils.SetProperty(tr, "m_LocalPosition.x", 2.75));
                Assert.AreEqual(2.75f, tr.localPosition.x, 1e-6f);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
#endif
