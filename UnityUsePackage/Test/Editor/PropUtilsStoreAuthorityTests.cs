#nullable enable
#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityUse.Editor;
using UnityUse.ScriptExecutor;
using UnityUse.Test;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 名字猜测命中的权威存储校验回归（2026-12-24 教学场景实测两处静默失效）。
    /// FindPropertyAuto 按属性名猜 m_ 字段，只看字段名是否存在：
    ///   · RectTransform.localPosition：x/y 由 m_AnchoredPosition 派生，写 m_LocalPosition 只剩 z；
    ///   · TMP_Text.color：重写后读写 m_fontColor，猜测却命中基类 Graphic.m_Color——读写同源，读回骗人。
    /// 另：obj.Prop.x = v（属性返回的 struct）此前对任何对象都是静默空操作。
    /// </summary>
    [TestFixture]
    public class PropUtilsStoreAuthorityTests
    {
        private readonly TestHelper _testHelper = new();

        /// <summary>基类持有 m_Color、color 读写它（同声明类型：照旧走序列化通道）。</summary>
        public class StoreAuthorityBase : MonoBehaviour
        {
            [SerializeField] protected Color m_Color = Color.white;

            public virtual Color color { get { return m_Color; } set { m_Color = value; } }
        }

        /// <summary>
        /// 派生类重写 color 并改用另一存储——TMP_Text.color 之于 Graphic.m_Color 的同构形状
        /// （名字猜测 color → m_Color 命中基类字段，写进去的是没人读的那个）。无 TMP 的宿主也能测。
        /// </summary>
        public class StoreAuthorityDerived : StoreAuthorityBase
        {
            [SerializeField] private Color m_Tint = Color.white;
            [SerializeField] private int m_Count = 1;

            public override Color color { get { return m_Tint; } set { m_Tint = value; } }

            // 整数槽：给"setter 之后的序列化项失败"的批量用例当失败项（值不解析）
            public int count => m_Count;

            // 值类型字段 + 返回自身/返回 struct 的方法：给"链根不是变量"的成员写入用例用
            public Vector3 vec = new Vector3(1f, 2f, 3f);
            public int selfCalls;

            public StoreAuthorityDerived Self()
            {
                selfCalls++;
                return this;
            }

            public Vector3 Vec() => vec;
        }

        [SetUp]
        public void SetUp()
        {
            PropUtils.ClearStoreVerdictsForTest();
            PropUtils.PlayModeOverrideForTest = null;
        }

        [TearDown]
        public void TearDown() => PropUtils.ClearStoreVerdictsForTest();

        private static RectTransform NewRect(string name, Vector2 anchored)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rt.anchoredPosition = anchored;
            return rt;
        }

        private static void Destroy(string name)
        {
            var go = GameObject.Find(name);
            if (go != null) UnityEngine.Object.DestroyImmediate(go);
        }

        private static Vector3 StoredLocal(RectTransform rt) =>
            new SerializedObject(rt).FindProperty("m_LocalPosition").vector3Value;

        private static object Member(object target, string name)
        {
            for (var t = target.GetType(); t != null; t = t.BaseType)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                var field = t.GetField(name, flags);
                if (field != null) return field.GetValue(target);
                var property = t.GetProperty(name, flags);
                if (property != null) return property.GetValue(target);
            }
            throw new InvalidOperationException($"no member '{name}' on {target.GetType().Name}");
        }

        #region RectTransform.localPosition（原生属性，靠动态校验）

        [Test]
        public void RectTransform_LocalPosition_AnchoredAtOrigin_LandsThroughWriteBackCheck()
        {
            // 锚点在原点：m_LocalPosition 与 getter 此刻一致，读路径判不了——只有写后回读
            // 才能发现"写进字段了、属性没变"
            var rt = NewRect("AuthorityRTOrigin", Vector2.zero);
            try
            {
                var requested = new Vector3(4.73f, 21.9f, -3.7f);
                Assert.IsTrue(PropUtils.TryGetProperty(rt, "localPosition", out _),
                    "前置：此刻序列化值与 getter 一致，读路径仍走序列化通道");

                Assert.IsTrue(PropUtils.TrySetProperty(rt, "localPosition", requested));
                Assert.AreEqual(requested, rt.localPosition, "x/y 不能再丢");
                Assert.AreEqual(requested, StoredLocal(rt), "派生后的存储值随真实 setter 同步");
                Assert.IsTrue(PropUtils.IsNonAuthoritativeForTest(typeof(RectTransform), "localPosition"), "判定入缓存");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rt.gameObject);
            }
        }

        [Test]
        public void RectTransform_LocalPosition_AnchoredElsewhere_WriteBackCheckCatchesDerivedXY()
        {
            // 锚点不在原点：内存里的 m_LocalPosition 与 getter 是同步的（Unity 写 anchoredPosition 时一并刷新），
            // 读路径同样无从判别；但写 m_LocalPosition 会被锚点重新派生回 (30,40,z)——写后回读发现、还原、走真实 setter
            var rt = NewRect("AuthorityRTAnchored", new Vector2(30f, 40f));
            try
            {
                Assert.IsTrue(PropUtils.TryGetProperty(rt, "localPosition", out var before));
                Assert.AreEqual(new Vector3(30f, 40f, 0f), before, "前置：存储值与 getter 同步，读路径判不了");

                var requested = new Vector3(4.73f, 21.9f, -3.7f);
                Assert.IsTrue(PropUtils.TrySetProperty(rt, "localPosition", requested));
                Assert.AreEqual(requested, rt.localPosition, "x/y 不能被锚点派生回去");
                Assert.AreEqual(requested, StoredLocal(rt));
                Assert.IsTrue(PropUtils.IsNonAuthoritativeForTest(typeof(RectTransform), "localPosition"), "判定入缓存");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rt.gameObject);
            }
        }

        [Test]
        public void RectTransform_LocalPosition_SingleUndoRestores()
        {
            // 锚点在原点走的是"试写 → 回读判负 → 还原 → 真实 setter"：必须合并成一条 Undo
            var rt = NewRect("AuthorityRTUndo", Vector2.zero);
            try
            {
                Undo.ClearUndo(rt);
                Assert.IsTrue(PropUtils.TrySetProperty(rt, "localPosition", new Vector3(1f, 2f, 3f)));
                Assert.AreEqual(new Vector3(1f, 2f, 3f), rt.localPosition);

                Undo.PerformUndo();
                Assert.AreEqual(Vector3.zero, rt.localPosition, "一次 Undo 回到写前");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rt.gameObject);
            }
        }

        [Test]
        public void RectTransform_SecondWrite_UsesCachedVerdict()
        {
            // 首次写入后判定已入缓存：之后的写入不再试写（否则每次都在派生字段上来回写一遍）
            var rt = NewRect("AuthorityRTTwice", Vector2.zero);
            try
            {
                PropUtils.TrySetProperty(rt, "localPosition", new Vector3(1f, 2f, 3f));
                var second = new Vector3(7f, 8f, 9f);
                Assert.IsTrue(PropUtils.TrySetProperty(rt, "localPosition", second));
                Assert.AreEqual(second, rt.localPosition);
                Assert.AreEqual(second, StoredLocal(rt));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rt.gameObject);
            }
        }

        [Test]
        public void PlainTransform_LocalPosition_StaysOnSerializedChannel()
        {
            var go = new GameObject("AuthorityPlainTransform");
            try
            {
                var requested = new Vector3(4.73f, 21.9f, -3.7f);
                Assert.IsTrue(PropUtils.TrySetProperty(go.transform, "localPosition", requested));
                Assert.AreEqual(requested, go.transform.localPosition);
                Assert.IsFalse(PropUtils.IsNonAuthoritativeForTest(typeof(Transform), "localPosition"),
                    "普通 Transform 的 m_LocalPosition 就是存储，不得被误判");
                Assert.IsTrue(PropUtils.TryGetProperty(go.transform, "localPosition", out var read));
                Assert.AreEqual(requested, read, "读也照旧走序列化通道");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RectTransform_OtherMembers_StayOnSerializedChannel()
        {
            var rt = NewRect("AuthorityRTOther", Vector2.zero);
            try
            {
                Assert.IsTrue(PropUtils.TrySetProperty(rt, "anchoredPosition", new Vector2(5f, 6f)));
                Assert.IsTrue(PropUtils.TrySetProperty(rt, "sizeDelta", new Vector2(120f, 40f)));
                Assert.IsTrue(PropUtils.TrySetProperty(rt, "pivot", new Vector2(0f, 1f)));
                Assert.AreEqual(new Vector2(5f, 6f), rt.anchoredPosition);
                Assert.AreEqual(new Vector2(120f, 40f), rt.sizeDelta);
                Assert.AreEqual(new Vector2(0f, 1f), rt.pivot);
                foreach (var member in new[] { "anchoredPosition", "sizeDelta", "pivot" })
                {
                    Assert.IsFalse(PropUtils.IsNonAuthoritativeForTest(typeof(RectTransform), member), member);
                    Assert.IsTrue(PropUtils.TryGetProperty(rt, member, out _), $"{member} 的读仍走序列化通道");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rt.gameObject);
            }
        }

        [Test]
        public void Executor_RectTransform_LocalPosition_AssignmentThenCompoundAssignment()
        {
            try
            {
                // 复现脚本原形 + 验收要求的 rt.localPosition += v（读、写必须同源，否则起点就是错的）
                var result = _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecRT\", typeof(RectTransform));\n" +
                    "var rt = go.GetComponent<RectTransform>();\n" +
                    "rt.anchoredPosition = new Vector2(30f, 40f);\n" +
                    "rt.localPosition = new Vector3(4.73f, 21.9f, -3.7f);\n" +
                    "var a = rt.localPosition;\n" +
                    "rt.localPosition += new Vector3(1f, 1f, 1f);\n" +
                    "return a.ToString(\"F2\") + \" | \" + rt.localPosition.ToString(\"F2\");");
                Assert.AreEqual("(4.73, 21.90, -3.70) | (5.73, 22.90, -2.70)", result);
            }
            finally
            {
                Destroy("AuthorityExecRT");
            }
        }

        [Test]
        public void LayerMaskSlot_RepresentationOnlyDifference_KeepsSerializedChannel()
        {
            // LayerMask 属性的序列化槽读回来是 int（实测 GraphicRaycaster.blockingMask）：同一个值的
            // 两种写法不是"存错字段"，读写不得因此改道（否则读返回类型会从 int 变成 LayerMask）
            var go = new GameObject("AuthorityRepresentation", typeof(RectTransform));
            try
            {
                var raycaster = go.AddComponent<UnityEngine.UI.GraphicRaycaster>();

                Assert.IsTrue(PropUtils.TrySetProperty(raycaster, "blockingMask", 5));
                Assert.AreEqual(5, raycaster.blockingMask.value);
                Assert.IsFalse(PropUtils.IsNonAuthoritativeForTest(raycaster.GetType(), "blockingMask"));
                Assert.IsTrue(PropUtils.TryGetProperty(raycaster, "blockingMask", out var mask), "读仍走序列化通道，返回类型不变");
                Assert.AreEqual(5, mask);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        #endregion

        #region 重写属性 + 基类同名字段（托管成员，靠静态裁决）

        [Test]
        public void OverriddenProperty_BaseField_RoutesToPropertyAccessors()
        {
            var go = new GameObject("AuthorityDerived");
            try
            {
                var derived = go.AddComponent<StoreAuthorityDerived>();
                Assert.IsTrue(PropUtils.TrySetProperty(derived, "color", Color.red));
                Assert.AreEqual(Color.red, derived.color, "写入必须落到属性的存储");
                Assert.AreEqual(Color.red, (Color)Member(derived, "m_Tint"), "属性的真实存储");
                Assert.AreEqual(Color.white, (Color)Member(derived, "m_Color"), "基类同名字段不得被顺手写过");
                Assert.IsTrue(PropUtils.IsNonAuthoritativeForTest(typeof(StoreAuthorityDerived), "color"));
                Assert.IsFalse(PropUtils.TryGetProperty(derived, "color", out _), "读回不再走那个错字段");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BaseInstance_SameDeclaration_StaysOnSerializedChannel()
        {
            var go = new GameObject("AuthorityBase");
            try
            {
                var baseComponent = go.AddComponent<StoreAuthorityBase>();
                Assert.IsTrue(PropUtils.TrySetProperty(baseComponent, "color", Color.red));
                Assert.AreEqual(Color.red, baseComponent.color);
                Assert.AreEqual(Color.red, (Color)Member(baseComponent, "m_Color"));
                Assert.IsFalse(PropUtils.IsNonAuthoritativeForTest(typeof(StoreAuthorityBase), "color"),
                    "属性与字段同在基类：静态规则不判负");
                Assert.IsTrue(PropUtils.TryGetProperty(baseComponent, "color", out var read));
                Assert.AreEqual(Color.red, read);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ExplicitFieldNameWrite_IsNotRerouted()
        {
            // 用户直接写字段名 = 明确要写序列化字段，校验只管"猜"来的命中
            var go = new GameObject("AuthorityExplicit");
            try
            {
                var derived = go.AddComponent<StoreAuthorityDerived>();
                Assert.IsTrue(PropUtils.TrySetProperty(derived, "m_Color", Color.blue));
                Assert.AreEqual(Color.blue, (Color)Member(derived, "m_Color"));
                Assert.AreEqual(Color.white, derived.color, "派生类的 color 另有存储，不受影响");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BulkSet_OverriddenProperty_GoesThroughSetterOthersStaySerialized()
        {
            var go = new GameObject("AuthorityBulk");
            try
            {
                var derived = go.AddComponent<StoreAuthorityDerived>();
                var written = PropUtils.SetProperties(derived, "color", Color.red, "m_Color", Color.blue);

                Assert.AreEqual(2, written.count);
                Assert.AreEqual(Color.red, derived.color, "猜来的名字走属性 setter");
                Assert.AreEqual(Color.red, (Color)Member(derived, "m_Tint"), "属性的真实存储");
                Assert.AreEqual(Color.blue, (Color)Member(derived, "m_Color"), "同批里的显式字段名照旧走序列化通道");
                Assert.IsTrue(written.fields.TrueForAll(f => f.valueSet), "echo 逐字段：走 setter 的按属性回读");
                Assert.AreEqual("color", written.fields[0].path, "走属性 setter 的项按调用方给的名字回报");
                Assert.AreEqual("m_Color", written.fields[1].path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BulkSet_RespectsArgumentOrder_AroundPropertySetter()
        {
            // 参数顺序即生效顺序：走 setter 的项在它所处的位置执行，不越过前后的显式字段写入
            var go = new GameObject("AuthorityBulkOrder");
            try
            {
                var derived = go.AddComponent<StoreAuthorityDerived>();

                PropUtils.SetProperties(derived, "color", Color.red, "m_Tint", Color.green);
                Assert.AreEqual(Color.green, derived.color, "排在后面的显式字段写入后生效");

                PropUtils.SetProperties(derived, "m_Tint", Color.blue, "color", Color.red);
                Assert.AreEqual(Color.red, derived.color, "排在后面的属性写入后生效");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BulkSet_FailureAfterASetterPair_DisclosesThatEarlierPairsAlreadyApplied()
        {
            // 走属性 setter 的项无法在写入前校验：它后面的序列化项失败时它已经落地——错误必须如实说明
            var go = new GameObject("AuthorityBulkPartial");
            try
            {
                var derived = go.AddComponent<StoreAuthorityDerived>();

                var partial = Assert.Throws<InvalidOperationException>(() =>
                    PropUtils.SetProperties(derived, "color", Color.red, "count", "notANumber"));
                StringAssert.Contains("pair 2 ('count') failed", partial!.Message);
                StringAssert.Contains("Other pairs were already applied or will not be applied.", partial.Message);
                Assert.AreEqual(Color.red, derived.color, "排在失败项之前的属性写入已经落地（如实披露，不是回滚）");
                Assert.AreEqual(1, derived.count, "失败项自己没有写入");

                // 对照：全是序列化项的批次失败仍是零写入，消息不带这句
                var atomic = Assert.Throws<InvalidOperationException>(() =>
                    PropUtils.SetProperties(derived, "m_Color", Color.blue, "count", "notANumber"));
                StringAssert.Contains("pair 2 ('count') failed", atomic!.Message);
                StringAssert.DoesNotContain("already applied", atomic.Message);
                Assert.AreEqual(Color.white, (Color)Member(derived, "m_Color"), "零写入");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Executor_OverriddenProperty_WriteLandsInPropertyStorage()
        {
            try
            {
                var result = _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecDerived\");\n" +
                    "var d = go.AddComponent(getType(\"StoreAuthorityDerived\"));\n" +
                    "d.color = Color.red;\n" +
                    "return d.color.ToString(\"F2\");");
                Assert.AreEqual("RGBA(1.00, 0.00, 0.00, 1.00)", result);

                var derived = GameObject.Find("AuthorityExecDerived")!.GetComponent<StoreAuthorityDerived>();
                Assert.AreEqual(Color.red, (Color)Member(derived, "m_Tint"), "脚本写入必须落到属性的真实存储");
                Assert.AreEqual(Color.white, (Color)Member(derived, "m_Color"), "基类同名字段不得被写过");
            }
            finally
            {
                Destroy("AuthorityExecDerived");
            }
        }

        #endregion

        #region TextMeshPro（宿主装了 TMP 才跑）

        private static Type? TmpUguiType() => Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");

        private static Color32? FirstVertexColor(object tmp)
        {
            tmp.GetType().GetMethod("ForceMeshUpdate", new[] { typeof(bool), typeof(bool) })!
                .Invoke(tmp, new object[] { true, true });
            var meshes = (Array)Member(Member(tmp, "textInfo"), "meshInfo");
            if (meshes.Length == 0) return null;
            var colors = (Array)Member(meshes.GetValue(0)!, "colors32");
            return colors.Length == 0 ? (Color32?)null : (Color32)colors.GetValue(0)!;
        }

        [Test]
        public void TextMeshPro_Color_ReachesFontColorStorageAndVertices()
        {
            var tmpType = TmpUguiType();
            if (tmpType == null)
            {
                Assert.Ignore("TextMeshPro not present in host project; TMP color routing untestable here");
                return; // Assert.Ignore 不被空值分析视为 throw——显式收口
            }

            var canvas = new GameObject("AuthorityTMPCanvas", typeof(Canvas));
            var go = new GameObject("AuthorityTMP", typeof(RectTransform));
            go.transform.SetParent(canvas.transform, false);
            var tmp = go.AddComponent(tmpType);
            try
            {
                tmpType.GetProperty("text")!.SetValue(tmp, "probe");
                tmpType.GetProperty("fontSize")!.SetValue(tmp, 24f);
                var before = FirstVertexColor(tmp);

                Assert.IsTrue(PropUtils.TrySetProperty(tmp, "color", Color.red));

                var colorProperty = tmpType.GetProperty("color")!;
                Assert.AreEqual(Color.red, (Color)colorProperty.GetValue(tmp), "读回一致");
                Assert.AreEqual(Color.red, (Color)Member(tmp, "m_fontColor"), "TMP 真正生效的存储");
                Assert.AreEqual(Color.white, (Color)Member(tmp, "m_Color"), "基类 Graphic.m_Color 不得被写过");
                Assert.IsTrue(PropUtils.IsNonAuthoritativeForTest(tmpType, "color"));
                Assert.IsFalse(PropUtils.TryGetProperty(tmp, "color", out _), "读不再从 m_Color 读");

                var after = FirstVertexColor(tmp);
                if (before != null)
                {
                    Assert.AreEqual(new Color32(255, 0, 0, 255), after!.Value, "网格顶点色必须跟着变");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvas);
            }
        }

        [Test]
        public void Executor_TextMeshPro_ColorWrite_ReachesFontColorStorage()
        {
            var tmpType = TmpUguiType();
            if (tmpType == null)
            {
                Assert.Ignore("TextMeshPro not present in host project; TMP color routing untestable here");
                return; // Assert.Ignore 不被空值分析视为 throw——显式收口
            }

            try
            {
                var result = _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecTMP\", typeof(RectTransform));\n" +
                    "var t = go.AddComponent(getType(\"TMPro.TextMeshProUGUI\"));\n" +
                    "t.text = \"probe\";\n" +
                    "t.color = Color.red;\n" +
                    "return t.color.ToString(\"F2\");");
                Assert.AreEqual("RGBA(1.00, 0.00, 0.00, 1.00)", result);

                var tmp = GameObject.Find("AuthorityExecTMP")!.GetComponent(tmpType);
                Assert.AreEqual(Color.red, (Color)Member(tmp, "m_fontColor"), "脚本写入必须落到 TMP 的真实存储");
                Assert.AreEqual(Color.white, (Color)Member(tmp, "m_Color"));
            }
            finally
            {
                Destroy("AuthorityExecTMP");
            }
        }

        #endregion

        #region obj.Prop.x = v：属性返回的 struct 不是变量

        // 无参 [Test] ×2 而非 [TestCase]：headless 运行器只反射无参 [Test]（参数化用例会被无声丢弃）
        private void AssertStructMemberThroughPropertyThrows(string statement)
        {
            try
            {
                var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecCS1612\", typeof(RectTransform));\n" +
                    "var rt = go.GetComponent<RectTransform>();\n" +
                    statement + "\n" +
                    "return rt.localPosition.x;"));
                StringAssert.Contains("CS1612", ex!.Message);
                StringAssert.Contains("RectTransform.localPosition", ex.Message);
                StringAssert.Contains("obj.localPosition", ex.Message, "给出整值替换写法");
            }
            finally
            {
                Destroy("AuthorityExecCS1612");
            }
        }

        [Test]
        public void Executor_StructMemberThroughProperty_ThrowsCS1612InsteadOfSilentNoOp()
            => AssertStructMemberThroughPropertyThrows("rt.localPosition.x = 1f;");

        [Test]
        public void Executor_StructMemberThroughProperty_CompoundAssign_ThrowsCS1612Too()
            => AssertStructMemberThroughPropertyThrows("rt.localPosition.x += 1f;");

        [Test]
        public void Executor_StructMemberThroughProperty_PlainTransformToo()
        {
            // 不是 RectTransform 特有：此前任何对象上 obj.Prop.x = v 都是对副本赋值后静默丢弃
            try
            {
                var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var t = new GameObject(\"AuthorityExecCS1612Plain\").transform;\n" +
                    "t.localPosition.x = 1f;\n" +
                    "return t.localPosition.x;"));
                StringAssert.Contains("CS1612", ex!.Message);
                StringAssert.Contains("Transform.localPosition", ex.Message);
            }
            finally
            {
                Destroy("AuthorityExecCS1612Plain");
            }
        }

        [Test]
        public void Executor_StructMemberThroughField_ReadModifiesWritesBack()
        {
            // 值类型字段是变量：C# 允许原地修改（d.publicVector.x = 42 合法），读-改-写回
            try
            {
                var result = _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecField\");\n" +
                    "var d = go.AddComponent(getType(\"UnityUse.Test.Dummies.DummyMonoBehaviour\"));\n" +
                    "d.publicVector.x = 42f;\n" +
                    "d.publicVector.z += 5f;\n" +
                    "return d.publicVector.ToString(\"F1\");");
                Assert.AreEqual("(42.0, 2.0, 8.0)", result);

                var dummy = GameObject.Find("AuthorityExecField")!.GetComponent<Dummies.DummyMonoBehaviour>();
                Assert.AreEqual(new Vector3(42f, 2f, 8f), dummy.publicVector, "序列化字段本身被写回");
            }
            finally
            {
                Destroy("AuthorityExecField");
            }
        }

        [Test]
        public void Executor_StructMemberThroughProperty_CallRootedChain_ThrowsCS1612()
        {
            // 链根是方法调用（agent 最常写的形态）：go.GetComponent<RectTransform>().localPosition.x = 1f
            // 此前落到"整条求值后对副本赋值"，静默丢弃
            try
            {
                var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecCallRoot\", typeof(RectTransform));\n" +
                    "go.GetComponent<RectTransform>().localPosition.x = 1f;\n" +
                    "return 0;"));
                StringAssert.Contains("CS1612", ex!.Message);
                StringAssert.Contains("RectTransform.localPosition", ex.Message);
            }
            finally
            {
                Destroy("AuthorityExecCallRoot");
            }
        }

        [Test]
        public void Executor_StructMemberThroughField_CallRootedChain_ReadModifiesWritesBack_EvaluatingRootOnce()
        {
            // 字段根 + 调用根 + 自增：读-改-写回；链根（宿主）只求值一次，副作用不翻倍
            try
            {
                var result = _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecCallField\");\n" +
                    "var d = go.AddComponent(getType(\"StoreAuthorityDerived\"));\n" +
                    "d.Self().vec.x = 42f;\n" +
                    "d.Self().vec.y += 5f;\n" +
                    "d.vec.z++;\n" +
                    "return d.vec.ToString(\"F0\") + \" calls=\" + d.selfCalls;");
                Assert.AreEqual("(42, 7, 4) calls=2", result);
            }
            finally
            {
                Destroy("AuthorityExecCallField");
            }
        }

        [Test]
        public void Executor_StructMemberThroughProperty_Increment_ThrowsCS1612()
        {
            // 自增/自减走同一条路：此前 rt.localPosition.x++ 对副本自增后静默丢弃
            try
            {
                var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecIncr\", typeof(RectTransform));\n" +
                    "var rt = go.GetComponent<RectTransform>();\n" +
                    "rt.localPosition.x++;\n" +
                    "return 0;"));
                StringAssert.Contains("CS1612", ex!.Message);
                StringAssert.Contains("RectTransform.localPosition", ex.Message);
            }
            finally
            {
                Destroy("AuthorityExecIncr");
            }
        }

        [Test]
        public void Executor_ComputedStructRoot_MemberWrite_ThrowsCS1612()
        {
            // 链根本身就是计算出来的 struct（方法返回值 / 字典索引器的副本）：C# 都是 CS1612
            try
            {
                var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecStructRoot\");\n" +
                    "var d = go.AddComponent(getType(\"StoreAuthorityDerived\"));\n" +
                    "d.Vec().x = 9f;\n" +
                    "return 0;"));
                StringAssert.Contains("CS1612", ex!.Message);
                StringAssert.Contains("Vector3", ex.Message);

                var indexer = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var dict = new Dictionary<string, Vector3>();\n" +
                    "dict[\"a\"] = Vector3.one;\n" +
                    "dict[\"a\"].x = 5f;\n" +
                    "return 0;"));
                StringAssert.Contains("CS1612", indexer!.Message);
            }
            finally
            {
                Destroy("AuthorityExecStructRoot");
            }
        }

        [Test]
        public void Executor_StructVariable_MemberWrite_StillAssignsInPlace()
        {
            // 回归锁：链根是持有 struct 的变量时，成员写入照旧落到变量上
            var result = _testHelper.ExecuteScript(
                "var v = new Vector3(1f, 2f, 3f);\n" +
                "v.x = 10f;\n" +
                "v.y++;\n" +
                "return v.ToString(\"F0\");");
            Assert.AreEqual("(10, 3, 3)", result);
        }

        [Test]
        public void Executor_ReferenceMemberChain_StillAssignsThroughChain()
        {
            // 回归锁：引用类型中间成员的链式赋值照旧（不是本次修复面）
            try
            {
                var result = _testHelper.ExecuteScript(
                    "var go = new GameObject(\"AuthorityExecChain\");\n" +
                    "var child = new GameObject(\"AuthorityExecChainChild\");\n" +
                    "child.transform.SetParent(go.transform, false);\n" +
                    "child.transform.parent.name = \"AuthorityRenamed\";\n" +
                    "return GameObject.Find(\"AuthorityRenamed\") != null;");
                Assert.AreEqual(true, result);
            }
            finally
            {
                Destroy("AuthorityRenamed");
            }
        }

        #endregion
    }
}
#endif
