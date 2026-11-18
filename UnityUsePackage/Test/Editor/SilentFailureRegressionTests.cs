#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// P0 静默失败族回归（run3f/run3h 反馈，2026-11-18）：
    /// DEF-2 = 字典方括号缺键曾静默返 null（.NET 非泛型 IDictionary 显式实现的宽容语义
    ///         ——Dictionary&lt;K,V&gt; 只有泛型 this[K] 才抛 KeyNotFound；UCMD 恰走非泛型接口，
    ///         C# 语义被悄悄放宽，run3f S2 的 43 次赋值写空"零错误成功"）。
    /// DEF-3 = 错误类型引用写入序列化槽曾静默置 null（Unity 拒收不兼容引用但不抛）。
    /// </summary>
    [TestFixture]
    public class SilentFailureRegressionTests
    {
        private readonly TestHelper _testHelper = new();

        #region DEF-2 字典缺键

        [Test]
        public void Dict_MissingKey_Bracket_ThrowsWithKeyAndExistingKeys()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(
                    "var d = new Dictionary<string, object>();\n" +
                    "d[\"alpha\"] = 1;\n" +
                    "var v = d[\"nosuch\"];\n" +
                    "return v;"));
            StringAssert.Contains("KeyNotFoundException", ex.Message);
            StringAssert.Contains("'nosuch'", ex.Message);
            StringAssert.Contains("alpha", ex.Message, "报错应列出已有键，帮助 agent 定位偏移/拼写");
        }

        [Test]
        public void Dict_PresentKey_Bracket_Unaffected()
        {
            Assert.AreEqual(1, _testHelper.ExecuteScript(
                "var d = new Dictionary<string, object>();\n" +
                "d[\"alpha\"] = 1;\n" +
                "return d[\"alpha\"];"));
        }

        [Test]
        public void Dict_ParseJson_Result_MissingKey_Throws()
        {
            // run3f 实战形态：parseJson 展开的数据用错 key 切片
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(
                    "var m = parseJson(\"{\\\"items\\\": [{\\\"n\\\":\\\"a\\\"}]}\");\n" +
                    "return m[\"itemz\"][0][\"n\"];"));
            StringAssert.Contains("'itemz'", ex.Message);
        }

        #endregion

        #region DEF-3 引用槽类型校验

        [Test]
        public void RefSlot_WrongType_Assign_ReportsIncompatibility()
        {
            // AudioSource.m_OutputAudioMixerGroup 槽声明 AudioMixerGroup——写 Material 应报错
            var go = new GameObject("def3_probe");
            try
            {
                go.AddComponent<AudioSource>();
                var mat = new Material(Shader.Find("Standard"));
                try
                {
                    var ex = Assert.Throws<System.InvalidOperationException>(() =>
                        UnityUse.Editor.PropUtils.SetProperty(
                            go.GetComponent<AudioSource>(), "OutputAudioMixerGroup", mat));
                    StringAssert.Contains("AudioMixerGroup", ex.Message);
                    StringAssert.Contains("Material", ex.Message);
                }
                finally { Object.DestroyImmediate(mat); }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void RefSlot_NullAssign_And_MissingField_StillClear()
        {
            var go = new GameObject("def3_null");
            try
            {
                go.AddComponent<AudioSource>();
                // 显式 null 清槽是合法操作，不受校验影响
                Assert.DoesNotThrow(() =>
                    UnityUse.Editor.PropUtils.SetProperty(
                        go.GetComponent<AudioSource>(), "OutputAudioMixerGroup", null));
            }
            finally { Object.DestroyImmediate(go); }
        }

        #endregion
    }
}
#endif
