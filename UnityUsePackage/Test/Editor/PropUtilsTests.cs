#if UNITY_EDITOR
using System.Linq;
using NUnit.Framework;
using UnityUse.Editor;
using UnityUse.ScriptExecutor;
using UnityUse.Test;
using UnityUse.Test.Dummies;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    [TestFixture]
    public class PropUtilsTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        [SetUp]
        public void ResetPlayCapture()
        {
            PropUtils.PlayModeOverrideForTest = null;
            PropUtils.BeginPlayWriteCapture();
            PropUtils.ConsumePlaySceneWrite();
        }

        [TearDown]
        public void ClearPlayCapture() => ResetPlayCapture();

        [Test]
        public void PlaySceneWrite_IsReportedOncePerCapture()
        {
            var go = new GameObject("PlayWriteScene");
            try
            {
                PropUtils.PlayModeOverrideForTest = true;
                PropUtils.BeginPlayWriteCapture();
                Assert.IsTrue(PropUtils.SetProperty(go, "name", "After"));
                Assert.IsTrue(PropUtils.ConsumePlaySceneWrite());
                Assert.IsFalse(PropUtils.ConsumePlaySceneWrite(), "提示只消费一次，不重复刷屏");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PlayAssetWrite_IsNotReportedAsSceneSessionOnly()
        {
            var asset = ScriptableObject.CreateInstance<ScriptableObject>();
            try
            {
                PropUtils.PlayModeOverrideForTest = true;
                PropUtils.BeginPlayWriteCapture();
                Assert.IsTrue(PropUtils.SetProperty(asset, "name", "AssetAfter"));
                Assert.IsFalse(PropUtils.ConsumePlaySceneWrite());
            }
            finally
            {
                Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void EditSceneWrite_DoesNotProducePlayNotice()
        {
            var go = new GameObject("EditWriteScene");
            try
            {
                PropUtils.PlayModeOverrideForTest = false;
                PropUtils.BeginPlayWriteCapture();
                Assert.IsTrue(PropUtils.SetProperty(go, "name", "EditAfter"));
                Assert.IsFalse(PropUtils.ConsumePlaySceneWrite());
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        #region SetProperty 失败诊断（2026-09 LLM-feedback 批次）

        [Test]
        public void PropUtils_SetProperty_NotFound_HintsSerializedNameAndRuntimeProperty()
        {
            // 事故形态：按运行时属性名（font）写入，实际序列化字段是 m_fontAsset——
            // 报错必须同时给出两条线索（运行时属性存在 + did you mean 序列化名）
            var go = new GameObject("DiagTest");
            var mono = go.AddComponent<DummyMonoBehaviour>();
            try
            {
                var ex = Assert.Throws<System.InvalidOperationException>(
                    () => PropUtils.SetProperty(mono, "font", "Arial"));
                StringAssert.Contains("not found on DummyMonoBehaviour", ex.Message);
                StringAssert.Contains("runtime property 'font'", ex.Message);
                StringAssert.Contains("did you mean 'm_fontAsset'", ex.Message);

                // 顺着提示重试成功（这是诊断的最终目的）
                Assert.That(PropUtils.SetProperty(mono, "m_fontAsset", "Arial"), Is.True);
                Assert.That(mono.font, Is.EqualTo("Arial"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // ── Round-3 P2：内建组件（native 序列化字段）的 did-you-mean ──

        [Test]
        public void PropUtils_SetProperty_BuiltinComponent_WrongName_HintsNativeField()
        {
            // Rigidbody.m_Mass 是 native 序列化字段，托管反射不可见——此前候选恒为空、
            // 提示永不触发（用户脚本托管字段不受影响，故旧测试全绿但真实场景失效）
            var go = new GameObject("R3_rb");
            var rb = go.AddComponent<Rigidbody>();
            try
            {
                var ex = Assert.Throws<System.InvalidOperationException>(
                    () => PropUtils.SetProperty(rb, "massa", 1f));
                StringAssert.Contains("'massa' not found on Rigidbody", ex.Message);
                StringAssert.Contains("m_Mass", ex.Message, "SerializedObject 候选应命中 native 字段");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_GetProperty_BuiltinCamera_WrongName_HintsNativeField()
        {
            var go = new GameObject("R3_cam2", typeof(Camera));
            try
            {
                var ex = Assert.Throws<System.InvalidOperationException>(
                    () => PropUtils.SetProperty(go.GetComponent<Camera>(), "nearclipplane", 0.5f));
                // Camera 的序列化树给显示名（"near clip plane"），归一化剥空格后包含命中
                StringAssert.Contains("near clip plane", ex.Message,
                    "SerializedObject 候选应命中 Camera 的 native 序列化字段（显示名带空格）");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_SetProperty_BuiltinComponent_FuzzyTier_StrongHint()
        {
            // 模糊档：maass 与 m_Mass 剥前缀后 maass/mass 距离 1、唯一 → 并入 did-you-mean
            var go = new GameObject("R3_rb2");
            var rb = go.AddComponent<Rigidbody>();
            try
            {
                var ex = Assert.Throws<System.InvalidOperationException>(
                    () => PropUtils.SetProperty(rb, "maass", 2f));
                StringAssert.Contains("m_Mass", ex.Message);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_SetProperty_NotFound_NoFalseHints()
        {
            // 完全无关的名字：不产生误导性提示（基础报错保留）
            var go = new GameObject("DiagTest2");
            var mono = go.AddComponent<DummyMonoBehaviour>();
            try
            {
                var ex = Assert.Throws<System.InvalidOperationException>(
                    () => PropUtils.SetProperty(mono, "zzz_nosuch", 1));
                StringAssert.Contains("'zzz_nosuch' not found", ex.Message);
                Assert.IsFalse(ex.Message.Contains("did you mean"), ex.Message);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        #endregion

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
        public void PropUtils_GetProperty_Enum_ReturnsBoxedEnumNotInt()
        {
            // D17（2026-10-14）：Unity 2022.3 的 SerializedProperty.boxedValue 对 Enum 属性
            // 返回底层 System.Int32——light.type.ToString() 得 "0"、按枚举名校验全部误判。
            // 修复后经字段/属性反射还原枚举类型（原生组件走 m_ 剥前缀的属性回退）。
            var go = new GameObject("EnumReadProbe");
            var light = go.AddComponent<Light>();

            try
            {
                var value = PropUtils.GetProperty(light, "type");
                Assert.IsNotNull(value);
                Assert.That(value, Is.InstanceOf<LightType>(), "enum reads must be boxed enums, not raw ints");

                // 脚本级语义（经执行器读取路由）：ToString 出名、相等比较成立
                var scriptResult = _testHelper.ExecuteScript(
                    "var l = GameObject.Find(\"EnumReadProbe\").GetComponent(Light);" +
                    "return l.type.ToString() + \"|\" + (l.type == UnityEngine.LightType.Point);");
                Assert.That(scriptResult, Is.EqualTo("Point|True"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_SetProperty_Enum_BoxedEnumValue_WritesRawValue()
        {
            // D5（2026-10-29 评测）：装箱枚举直赋（agent 首选写法）此前在写路径
            // Convert.ToInt32(装箱枚举) 抛 InvalidCastException——修复后经底层原始值通道写入
            var go = new GameObject("EnumWriteProbe");
            var light = go.AddComponent<Light>();
            try
            {
                // C# 直调（装箱枚举值）
                PropUtils.SetProperty(light, "type", LightType.Spot);
                Assert.AreEqual(LightType.Spot, light.type, "boxed enum write must land via the raw-value channel");

                // 脚本级（执行器 → PropUtils，agent 的真实踩坑路径）
                var scriptResult = _testHelper.ExecuteScript(
                    "var l = GameObject.Find(\"EnumWriteProbe\").GetComponent(Light);" +
                    "PropUtils.SetProperty(l, \"type\", UnityEngine.LightType.Point); return l.type.ToString();");
                Assert.That(scriptResult, Is.EqualTo("Point"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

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

        #region 内联 class 置 null / 集合读取 / Object 引用置 null（agent 反馈）

        [Test]
        public void PropUtils_SetProperty_InlineClass_SetNull_ThrowsClearError()
        {
            // agent 反馈：对内联 [SerializeField] class 字段 SetProperty(..., null) 静默失败。
            // Unity 序列化不支持内联 class 为 null，必须响亮报错并说明替代方案。
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                var ex = Assert.Throws<System.InvalidOperationException>(() =>
                    PropUtils.SetProperty(mono, "_inlineConfig", null));
                Assert.That(ex!.Message, Does.Contain("_inlineConfig"));
                Assert.That(ex.Message, Does.Contain("SerializeReference"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_SetProperty_ObjectReference_SetNull_Succeeds()
        {
            // Object 引用字段置 null 是合法的，必须成功
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                Assert.That(PropUtils.SetProperty(mono, "_nullableRef", null), Is.True);
                Assert.That(PropUtils.GetProperty(mono, "_nullableRef"), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropUtils_GetProperty_ListField_ReturnsElementList()
        {
            // agent 反馈：读 List<T>/数组字段时 boxedValue 内部异常，返回 null 被误读为"字段为空"。
            // 期望：枚举元素返回 IList
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();

            try
            {
                var value = PropUtils.GetProperty(mono, "_stringListSerializeField");
                Assert.That(value, Is.InstanceOf<System.Collections.IList>());
                var list = (System.Collections.IList)value!;
                Assert.That(list.Count, Is.EqualTo(3));
                Assert.That(list[0], Is.EqualTo("alpha"));
                Assert.That(list[2], Is.EqualTo("gamma"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        #endregion

        #region 重载解析报错信息（agent 反馈：误导致"方法不存在"）

        [Test]
        public void PropUtils_Script_GetProperty_WrongTargetType_ExplainsMismatch()
        {
            // agent 反馈：PropUtils.GetProperty(plainCsharpObj, ...) 报"Method not found"，
            // 实际是"第一个参数类型不匹配"。报错应说明重载存在但参数类型不匹配，并给出候选签名。
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "var plain = new UnityUse.Test.Dummies.PureCsharpClass();" +
                "UnityUse.Editor.PropUtils.GetProperty(plain, \"PublicField\");"
            ));

            Assert.That(ex!.Message, Does.Contain("GetProperty"));
            Assert.That(ex.Message, Does.Contain("PureCsharpClass"));
            // 候选签名中应能看到期望的参数类型（UnityEngine.Object），帮助用户理解为何不匹配
            Assert.That(ex.Message, Does.Contain("Object"));
        }

        #endregion

        #region Prefab 实例 override 检测（赋值区分 prefab override）

        private const string TempPrefabPath = "Assets/PropUtilsOverrideTest_tmp.prefab";

        /// <summary>用独立的 SerializedObject 查询属性当前是否为 prefab override</summary>
        private static bool IsPrefabOverride(UnityEngine.Object obj, string propertyPath)
        {
            using var so = new UnityEditor.SerializedObject(obj);
            var prop = so.FindProperty(propertyPath);
            return prop != null && prop.propertyPath == propertyPath && prop.prefabOverride;
        }

        [Test]
        public void PropUtils_SetProperty_OnPrefabInstance_CreatesOverrideAndLogs()
        {
            var src = new GameObject("Src");
            src.AddComponent<DummyMonoBehaviour>();
            var logs = new System.Collections.Generic.List<string>();
            void OnLog(string condition, string stackTrace, LogType type) => logs.Add(condition);
            Application.logMessageReceived += OnLog;

            GameObject instance = null;
            try
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(src, TempPrefabPath);
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                var instanceMono = instance.GetComponent<DummyMonoBehaviour>();

                var result = PropUtils.SetProperty(instanceMono, "PublicField", "Overridden");

                Assert.That(result, Is.True);
                Assert.That(IsPrefabOverride(instanceMono, "PublicField"), Is.True,
                    "对 prefab 实例写入后，属性应成为 override");
                Assert.That(logs.Any(m => m.Contains("[PropUtils] prefab override created")), Is.True,
                    "应输出 override 创建日志，实际日志: " + string.Join(" | ", logs));
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                if (instance != null) Object.DestroyImmediate(instance);
                Object.DestroyImmediate(src);
                AssetDatabase.DeleteAsset(TempPrefabPath);
            }
        }

        [Test]
        public void PropUtils_SetProperty_OnPrefabInstance_SecondWrite_LogsUpdatedOverride()
        {
            var src = new GameObject("Src");
            src.AddComponent<DummyMonoBehaviour>();
            var logs = new System.Collections.Generic.List<string>();
            void OnLog(string condition, string stackTrace, LogType type) => logs.Add(condition);
            Application.logMessageReceived += OnLog;

            GameObject instance = null;
            try
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(src, TempPrefabPath);
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                var instanceMono = instance.GetComponent<DummyMonoBehaviour>();

                PropUtils.SetProperty(instanceMono, "PublicField", "Overridden");
                Assert.That(IsPrefabOverride(instanceMono, "PublicField"), Is.True);
                logs.Clear();

                // 已是 override 的属性再次写入偏离值 → 应报告 updated 而非 created
                var result = PropUtils.SetProperty(instanceMono, "PublicField", "OverriddenAgain");

                Assert.That(result, Is.True);
                Assert.That(IsPrefabOverride(instanceMono, "PublicField"), Is.True);
                Assert.That(logs.Any(m => m.Contains("[PropUtils] prefab override updated")), Is.True,
                    "二次写入应输出 override 更新日志，实际日志: " + string.Join(" | ", logs));
                Assert.That(logs.Any(m => m.Contains("[PropUtils] prefab override created")), Is.False,
                    "已存在的 override 再次写入不应报告 created，实际日志: " + string.Join(" | ", logs));
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                if (instance != null) Object.DestroyImmediate(instance);
                Object.DestroyImmediate(src);
                AssetDatabase.DeleteAsset(TempPrefabPath);
            }
        }

        [Test]
        public void PropUtils_TrySetArrayElement_OnPrefabInstance_CreatesOverrideAndLogs()
        {
            var src = new GameObject("Src");
            src.AddComponent<DummyMonoBehaviour>();
            var logs = new System.Collections.Generic.List<string>();
            void OnLog(string condition, string stackTrace, LogType type) => logs.Add(condition);
            Application.logMessageReceived += OnLog;

            GameObject instance = null;
            try
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(src, TempPrefabPath);
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                var instanceMono = instance.GetComponent<DummyMonoBehaviour>();

                var result = PropUtils.TrySetArrayElement(instanceMono, "_stringListSerializeField", 0, "modified");

                Assert.That(result, Is.True);
                Assert.That(IsPrefabOverride(instanceMono, "_stringListSerializeField.Array.data[0]"), Is.True,
                    "对 prefab 实例数组元素写入后，该元素应成为 override");
                Assert.That(logs.Any(m => m.Contains("[PropUtils] prefab override created")), Is.True,
                    "应输出 override 创建日志，实际日志: " + string.Join(" | ", logs));
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                if (instance != null) Object.DestroyImmediate(instance);
                Object.DestroyImmediate(src);
                AssetDatabase.DeleteAsset(TempPrefabPath);
            }
        }

        [Test]
        public void PropUtils_SetProperty_OnPlainObject_NoPrefabOverrideLog()
        {
            var go = new GameObject("TestObject");
            var mono = go.AddComponent<DummyMonoBehaviour>();
            var logs = new System.Collections.Generic.List<string>();
            void OnLog(string condition, string stackTrace, LogType type) => logs.Add(condition);
            Application.logMessageReceived += OnLog;

            try
            {
                Assert.That(PropUtils.SetProperty(mono, "PublicField", "NewValue"), Is.True);
                Assert.That(logs.Any(m => m.Contains("[PropUtils] prefab override")), Is.False,
                    "非 prefab 实例的普通写入不应输出 override 日志，实际日志: " + string.Join(" | ", logs));
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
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