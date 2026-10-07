using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// 位运算符与隐式/显式转换支持测试（2026-09 枚举与转换批次）。
	///
	/// P1 语法层 + 求值层：| &amp; ^ ~（枚举按底层计算回填、整数、bool 非短路）；
	/// P2 binder 层：方法参数匹配失败时按 op_Implicit 隐式转换（LayerMask→int）；
	/// P3 cast 语法：枚举↔数值 + 用户定义转换运算符；
	/// P4 诊断：泛型类型实参解析失败的报错给出 findType 定位的 using 建议。
	/// 约束：枚举间 + / - 保持拒绝（C# 正确行为，不做放宽）。
	/// </summary>
	[TestFixture]
	public class ExecutorBitwiseConversionTests {
		private readonly TestHelper _testHelper = new TestHelper();

		#region P1 位运算

		[Test]
		public void Executor_Bitwise_Enum_Flags_Combine_And_Mask() {
			// BindingFlags.Instance=4, NonPublic=32, Public=16
			var result = _testHelper.ExecuteScript(@"
using System.Reflection;
var flags = BindingFlags.NonPublic | BindingFlags.Instance;
var masked = flags & ~BindingFlags.Instance;
return (int)flags == 36 && (int)masked == 32;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Bitwise_Enum_Tilde() {
			var result = _testHelper.ExecuteScript(@"
using System.Reflection;
var f = ~BindingFlags.Public;
return (int)f == -17;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Bitwise_Integers() {
			var result = _testHelper.ExecuteScript(@"
return (5 | 3) == 7 && (5 & 3) == 1 && (5 ^ 3) == 6 && (~5) == -6;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Bitwise_Bool_NonShortCircuit_Logic() {
			var result = _testHelper.ExecuteScript(@"
return (true & false | true) && (true ^ true) == false && (true & true);
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Bitwise_Precedence_AndTighterThanXor_TighterThanOr() {
			// C# 优先级：& > ^ > | —— 1 ^ 3 & 1 == 1 ^ (3 & 1) == 0；若按 (1^3)&1 == 1 则错
			var result = _testHelper.ExecuteScript(@"
var a = 1 ^ 3 & 1;
var b = 1 | 2 ^ 2;
return a == 0 && b == 1;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Bitwise_FloatOperand_Rejected() {
			// 浮点操作数不做位运算（与 C# 一致），必须显式报错而非静默
			Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("1.5f | 2;"));
			Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("~2.5f;"));
		}

		[Test]
		public void Executor_Bitwise_EnumPlusMinus_StillRejected() {
			// C# 中枚举间 +/- 不合法——保持拒绝（回归约束，不是缺陷）
			Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript(@"
using System.Reflection;
var x = BindingFlags.Public + BindingFlags.NonPublic;
"));
		}

		#endregion

		#region P2 隐式转换命中重载

		[Test]
		public void Executor_ImplicitOperator_LayerMaskToInt_MethodArgument() {
			// LayerMask 定义了 implicit operator int —— Mathf.Max(int, int) 应经 op_Implicit 命中
			var result = _testHelper.ExecuteScript(@"
using UnityEngine;
var m = new LayerMask();
m.value = 8;
var r = Mathf.Max(3, m);
return r == 8;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_ImplicitOperator_EnumToUnderlying_MethodArgument() {
			// 宽松规则（C# 为显式）：int 参数接收枚举值，经底层值转换
			var result = _testHelper.ExecuteScript(@"
using System.Reflection;
var r = Mathf.Max(0, BindingFlags.NonPublic);
return r == 32;
");
			Assert.IsTrue((bool)result);
		}

		#endregion

		#region P3 显式转换

		[Test]
		public void Executor_Cast_LayerMaskToInt_ViaImplicitOperator() {
			var result = _testHelper.ExecuteScript(@"
using UnityEngine;
var m = new LayerMask();
m.value = 5;
var n = (int)m;
return n == 5;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Cast_EnumToInt_And_IntToEnum() {
			var result = _testHelper.ExecuteScript(@"
using System.Reflection;
var combined = BindingFlags.Public | BindingFlags.NonPublic;
var asInt = (int)combined;
var back = (BindingFlags)asInt;
return asInt == 48 && (int)back == 48;
");
			Assert.IsTrue((bool)result);
		}

		#endregion

		#region P4 泛型实参诊断

		[Test]
		public void Executor_Equality_NumericCrossType_Coerces() {
			// C# 数值提升语义：装箱 Equals 按精确类型比较会得 false，必须显式协变
			var result = _testHelper.ExecuteScript(@"
var f = 32f;
return (f == 32) && (32 == 32f) && (1.5 == 1.5f) && (2 != 3f);
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_As_GenericType_WithUsing_Resolves() {
			// as 泛型实参走 using 感知路径（上轮修复已覆盖，此处锁定）
			var result = _testHelper.ExecuteScript(@"
using System.Collections.Generic;
using UnityUse.Test.Dummies;
var l = new List<EnumDummy>();
var o = l as List<EnumDummy>;
return o != null;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_As_GenericType_UniqueShortSuffix_Resolves() {
			// 2026-10 唯一后缀兜底：缺 using 的裸短名，只要全局唯一即可解析（此前必须 using/全名）。
			// 探针在 Dummies 测试程序集内——batch 域里 UnityEditor 模块的加载集不保证
			// （EditorBuildSettingsScene 实测其模块未加载，解析不了），引擎/编辑器类型做探针不稳定
			var result = _testHelper.ExecuteScript(@"
var l = new System.Collections.Generic.List<UnityUse.Test.Dummies.SuffixOk.UniqueShortProbe>();
var o = l as System.Collections.Generic.List<UniqueShortProbe>;
return o != null;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_As_GenericType_AmbiguousShortName_ListsCandidates() {
			// 同名歧义必须拒绝解析，且报错列出全部候选（AmbGenericTwin 在两个 Dummies 命名空间各有一个；
			// FindTypeInAssemblies 的 first-match 单一答案在歧义时会误导）
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript(@"
var l = new System.Collections.Generic.List<int>();
var o = l as System.Collections.Generic.List<AmbGenericTwin>;
return o != null;
"));
			StringAssert.Contains("ambiguous", ex.Message);
			StringAssert.Contains("UnityUse.Test.Dummies.SuffixAmbA.AmbGenericTwin", ex.Message);
			StringAssert.Contains("UnityUse.Test.Dummies.SuffixAmbB.AmbGenericTwin", ex.Message);
		}

		#endregion
	}
}
