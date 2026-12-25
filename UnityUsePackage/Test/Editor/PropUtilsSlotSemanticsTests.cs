#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEditor;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// 槽类型感知写入四连（run3n 复盘批次）：
	/// NU-157 向量槽分量字符串（"x,y,z,w"——m_RaycastPadding/m_margin 家族）、
	/// NU-159 数值槽受控转换（数字串是合法形态、不可解析输入定向报错点名槽类型；
	/// String 槽对任意标量 ToString，"0" 串/0 int 双向都落 "0"）、
	/// NU-152 enum 槽数字串按成员 VALUE 写（run3n：m_ClearFlags 期望 2 落成 3——
	/// 数字被当成员序号）+ 双解释警告、
	/// NU-154 SetProperties echo：Apply 后逐字段回读，valueSet 标记落值偏差。
	/// </summary>
	[TestFixture]
	public class PropUtilsSlotSemanticsTests
	{
		private readonly TestHelper _testHelper = new();

		// 序号空间与值空间刻意错位（index 2 = Special，value 2 = On）——NU-152 的分歧载体
		public enum Nu152Mode { Off = 1, On = 2, Special = 5 }

		public class NuSlotComponent : MonoBehaviour
		{
			public int count = 7;
			public float rate = 1.5f;
			public string label = "orig";
			public bool flag = false;
			public Vector2 offset2;
			public Vector3 offset3;
			public Vector4 padding4;
			public char marker = '*';
			public Nu152Mode mode = Nu152Mode.Off;
		}

		// LogAssert 需要 log scope——headless 反射 runner 没有时跳过（ExecuteCodeDiagnosticsTests 同款）
		private static void ExpectWarning(System.Text.RegularExpressions.Regex pattern)
		{
			try { LogAssert.Expect(LogType.Warning, pattern); }
			catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
		}

		// ── NU-157：向量槽分量字符串 ──

		[Test]
		public void VectorSlots_AcceptComponentStrings()
		{
			var go = new GameObject("nuslot-v");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				UnityUse.Editor.PropUtils.SetProperty(c, "offset2", "1.5, 2.5");
				UnityUse.Editor.PropUtils.SetProperty(c, "offset3", "1,2,3");
				UnityUse.Editor.PropUtils.SetProperty(c, "padding4", "4,3,2,1");   // run3n 的 Vector4 缺口本体
				using var so = new SerializedObject(c);
				Assert.AreEqual(new Vector2(1.5f, 2.5f), so.FindProperty("offset2").vector2Value);
				Assert.AreEqual(new Vector3(1f, 2f, 3f), so.FindProperty("offset3").vector3Value);
				Assert.AreEqual(new Vector4(4f, 3f, 2f, 1f), so.FindProperty("padding4").vector4Value);
			}
			finally { Object.DestroyImmediate(go); }
		}

		[Test]
		public void VectorSlot_WrongArity_NonNumeric_GiveTargetedErrors()
		{
			var go = new GameObject("nuslot-ve");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				var arity = Assert.Throws<System.InvalidOperationException>(() =>
					UnityUse.Editor.PropUtils.SetProperty(c, "offset2", "1,2,3"));
				StringAssert.Contains("Vector2", arity.Message);
				StringAssert.Contains("expected 2 comma-separated numbers", arity.Message);

				var nan = Assert.Throws<System.InvalidOperationException>(() =>
					UnityUse.Editor.PropUtils.SetProperty(c, "padding4", "1,2,x,4"));
				StringAssert.Contains("'x' is not a number", nan.Message);
				StringAssert.Contains("Vector4", nan.Message);
			}
			finally { Object.DestroyImmediate(go); }
		}

		// ── NU-159：数值槽受控转换 ──

		[Test]
		public void NumericSlots_AcceptNumericStrings_IntSlotUpsideKept()
		{
			var go = new GameObject("nuslot-n");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				UnityUse.Editor.PropUtils.SetProperty(c, "count", "0");       // int 槽收数字串：既有上行
				UnityUse.Editor.PropUtils.SetProperty(c, "rate", "2.5");
				UnityUse.Editor.PropUtils.SetProperty(c, "flag", "true");
				UnityUse.Editor.PropUtils.SetProperty(c, "label", 0);         // String 槽收被强制转换成 int 的 "0"（run3n m_text 形态）
				using var so = new SerializedObject(c);
				Assert.AreEqual(0, so.FindProperty("count").intValue);
				Assert.AreEqual(2.5f, so.FindProperty("rate").floatValue, 1e-6f);
				Assert.IsTrue(so.FindProperty("flag").boolValue);
				Assert.AreEqual("0", so.FindProperty("label").stringValue, "String 槽：数值进来落其字符串形态，不丢");
			}
			finally { Object.DestroyImmediate(go); }
		}

		[Test]
		public void NumericSlot_UnparseableInput_NamesSlotTypeInError()
		{
			var go = new GameObject("nuslot-ne");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				var ex = Assert.Throws<System.InvalidOperationException>(() =>
					UnityUse.Editor.PropUtils.SetProperty(c, "count", "abc"));
				StringAssert.Contains("Integer slot", ex.Message, "此前泄漏裸 FormatException，现在点名槽类型");
				StringAssert.Contains("\"abc\"", ex.Message);
			}
			finally { Object.DestroyImmediate(go); }
		}

		// ── NU-152：enum 槽数字串 = VALUE 语义 ──

		[Test]
		public void EnumSlot_NumericString_WritesMemberValue_NotIndex()
		{
			var go = new GameObject("nuslot-e1");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				// 值 2 = On；序号 2 = Special——run3n m_ClearFlags 形态。写值 + 双解释警告
				ExpectWarning(new System.Text.RegularExpressions.Regex(
					@".*VALUE of member 'On'.*INDEX it would select 'Special'.*"));
				UnityUse.Editor.PropUtils.SetProperty(c, "mode", "2");
				using var so = new SerializedObject(c);
				Assert.AreEqual((int)Nu152Mode.On, so.FindProperty("mode").intValue,
					"数字串按成员 VALUE 写（与 int 实参同通道），绝不按序号");
			}
			finally { Object.DestroyImmediate(go); }
		}

		[Test]
		public void EnumSlot_IntChannel_Unchanged_NameChannel_Unchanged()
		{
			var go = new GameObject("nuslot-e2");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				UnityUse.Editor.PropUtils.SetProperty(c, "mode", 5);
				Assert.AreEqual((int)Nu152Mode.Special,
					new SerializedObject(c).FindProperty("mode").intValue, "int 实参=VALUE（既有，不变）");

				UnityUse.Editor.PropUtils.SetProperty(c, "mode", "Off");
				Assert.AreEqual((int)Nu152Mode.Off,
					new SerializedObject(c).FindProperty("mode").intValue, "成员名写入（既有，不变）");

				// 值命中且序号空间无他指（5 超出 3 成员的序号范围）：写值、无警告
				UnityUse.Editor.PropUtils.SetProperty(c, "mode", "5");
				Assert.AreEqual((int)Nu152Mode.Special,
					new SerializedObject(c).FindProperty("mode").intValue);
			}
			finally { Object.DestroyImmediate(go); }
		}

		[Test]
		public void EnumSlot_NumericString_MatchesNothing_RejectedWithMemberValues()
		{
			var go = new GameObject("nuslot-e3");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				var ex = Assert.Throws<System.InvalidOperationException>(() =>
					UnityUse.Editor.PropUtils.SetProperty(c, "mode", "42"));
				StringAssert.Contains("matches no member value", ex.Message);
				StringAssert.Contains("Off=1, On=2, Special=5", ex.Message, "报错枚举成员值，runner 同轮自纠");
				// 落值不变（拒绝而非乱写）
				Assert.AreEqual((int)Nu152Mode.Off, new SerializedObject(c).FindProperty("mode").intValue);
			}
			finally { Object.DestroyImmediate(go); }
		}

		// ── NU-154：SetProperties echo ──

		[Test]
		public void SetProperties_EchoFields_ValueSetFlagsLandedDeviations()
		{
			var go = new GameObject("nuslot-echo2");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				var r = UnityUse.Editor.PropUtils.SetProperties(
					c, "count", 42, "rate", 2.75, "label", "batched");
				Assert.AreEqual(3, r.count, "旧确认面保留为 count 字段");
				Assert.AreEqual(3, r.fields.Count);
				Assert.IsTrue(r.fields[0].valueSet, "int 落 int");
				Assert.IsTrue(r.fields[1].valueSet, "double 2.75 落 float 2.75（数值族容差）");
				Assert.IsTrue(r.fields[2].valueSet, "string 落 string");
				Assert.AreEqual(42, r.fields[0].readBack);
				Assert.IsNull(r.fields[0].warning);

				// 静默偏移家族的暴露面：Integer 槽写 1.7 → Convert 取整落 2——echo 标记 valueSet=false
				var deviated = UnityUse.Editor.PropUtils.SetProperties(c, "count", 1.7);
				Assert.IsFalse(deviated.fields[0].valueSet, "落值(2)≠请求(1.7)必须可见");
				Assert.AreEqual(2, deviated.fields[0].readBack);
				Assert.AreEqual(1.7, deviated.fields[0].requested);
			}
			finally { Object.DestroyImmediate(go); }
		}

		[Test]
		public void SetProperties_Echo_CarriesEnumDualInterpretationWarning()
		{
			var go = new GameObject("nuslot-echo3");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				ExpectWarning(new System.Text.RegularExpressions.Regex(@".*'On'.*'Special'.*"));
				var r = UnityUse.Editor.PropUtils.SetProperties(c, "mode", "2");
				Assert.IsTrue(r.fields[0].valueSet, "值语义写入，落值与请求等价");
				StringAssert.Contains("VALUE of member 'On'", r.fields[0].warning,
					"语义警告进 echo——响应侧可见（run3n 只能从 console 猜的对照）");
				StringAssert.Contains("INDEX it would select 'Special'", r.fields[0].warning);
			}
			finally { Object.DestroyImmediate(go); }
		}

		[Test]
		public void Ucmd_SetPropertiesResult_IsScriptReadable()
		{
			// UCMD 侧读 echo：fields[0].valueSet / readBack（NU-154 的 agent 消费形态）
			var result = _testHelper.ExecuteScript(
				"var go = new GameObject(\"nuslot-echo4\");\n" +
				"var c = go.AddComponent(\"NuSlotComponent\");\n" +
				"var r = PropUtils.SetProperties(c, \"count\", 42, \"mode\", \"2\");\n" +
				"var first = r.fields[0];\n" +
				"var w = r.fields[1].warning;\n" +
				"var out_ = \"\" + r.count + \"|\" + first.valueSet + \"|\" + first.readBack + \"|\" + (w != null);\n" +
				"UnityEngine.Object.DestroyImmediate(go);\n" +
				"return out_;");
			// AddComponent("NuSlotComponent") 按类型名找测试组件——运行时程序集可见（同测试域）
			Assert.IsNotNull(result, "NuSlotComponent 在 Runtime 测试域不可见则此测无效");
			StringAssert.IsMatch(@"2\|True\|42\|True", (string)result!);
		}

		// ── NU-199：Character 槽 ──

		[Test]
		public void CharacterSlot_AcceptsChar_SingleCharString_Code()
		{
			var go = new GameObject("nuslot-c");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				UnityUse.Editor.PropUtils.SetProperty(c, "marker", '#');    // char 本体
				UnityUse.Editor.PropUtils.SetProperty(c, "marker", "@");    // 单字符字符串（票面形态）
				UnityUse.Editor.PropUtils.SetProperty(c, "marker", 42);     // 整数字符码（读侧可比形态）
				// 三连写完应是最后一次的值：42 == '*'。读侧 boxedValue 在 2022.3 装箱的是
				// 字符码本体（int 形态，Enum 的 D17 同款），经 Convert 比较不依赖装箱形态
				Assert.AreEqual(42, System.Convert.ToInt32(UnityUse.Editor.PropUtils.GetProperty(c, "marker")));
				using var so = new SerializedObject(c);
				Assert.AreEqual(42, so.FindProperty("marker").intValue);

				UnityUse.Editor.PropUtils.SetProperty(c, "marker", "Z");
				Assert.AreEqual((int)'Z', System.Convert.ToInt32(UnityUse.Editor.PropUtils.GetProperty(c, "marker")));
			}
			finally { Object.DestroyImmediate(go); }
		}

		[Test]
		public void CharacterSlot_BadInput_NamesSlotType()
		{
			var go = new GameObject("nuslot-ce");
			try
			{
				var c = go.AddComponent<NuSlotComponent>();
				var ex = Assert.Throws<System.InvalidOperationException>(() =>
					UnityUse.Editor.PropUtils.SetProperty(c, "marker", "ab"));
				StringAssert.Contains("Character slot 'marker'", ex.Message);
				StringAssert.Contains("single-character string", ex.Message);
			}
			finally { Object.DestroyImmediate(go); }
		}

		[Test]
		public void StaticCall_ExceptionUnwrapped_NotBareTargetInvocation()
		{
			// NU-199 异常形态：脚本里的静态调用（PropUtils.SetProperty 一族）抛出真实异常，
			// 不再以裸 TargetInvocationException 的 "target of an invocation" 文案透传
			try
			{
				BuiltinFunctions.InvokeStaticMethod(
					typeof(UnityUse.Editor.PropUtils), "SetProperty",
					new object[] { null, "x", 1 }, null);
				Assert.Fail("应抛出（target 为 null）");
			}
			catch (System.Reflection.TargetInvocationException)
			{
				Assert.Fail("裸 TargetInvocationException 逃逸——解包缺失（NU-199）");
			}
			catch (System.InvalidOperationException ex)
			{
				StringAssert.Contains("target is null", ex.Message);
			}
		}
	}
}
#endif
