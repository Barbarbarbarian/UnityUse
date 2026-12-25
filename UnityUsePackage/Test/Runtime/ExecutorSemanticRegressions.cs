#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.Test
{
	/// <summary>
	/// 执行语义静默失败回归(2026-10 批次二):return 穿透 finally 被覆写、
	/// 非数值自增/构造实参静默零、索引器赋值静默丢弃、构造回退丢实参、
	/// context_object_path 静默回退选中物、编译期降级备注通道。
	/// </summary>
	[TestFixture]
	public class ExecutorSemanticRegressions
	{
		private readonly TestHelper _testHelper = new TestHelper();

		// ── return 穿透 finally:值随 ReturnException 走,不再被 finally 内表达式覆写 ──

		[Test]
		public void ReturnThroughFinally_FunctionKeepsValue()
		{
			var r = _testHelper.ExecuteScript(
				"int Get() {\n" +
				"    try { return 42; } finally { Debug.Log(\"cleanup\"); }\n" +
				"}\n" +
				"return Get();");
			Assert.AreEqual(42, r);
		}

		[Test]
		public void ReturnThroughFinally_TopLevelKeepsValue()
		{
			var r = _testHelper.ExecuteScript(
				"try { return 7; } finally { Debug.Log(\"x\"); }\n" +
				"return 8;");
			Assert.AreEqual(7, r);
		}

		// ── 自增守卫:非数值类型报错,不再静默清零成 1 ──

		[Test]
		public void Increment_NonNumeric_ThrowsInsteadOfZeroing()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var c = 'a';\nc++;\nreturn c;"));
			StringAssert.Contains("Cannot apply '++'", ex!.Message);
		}

		[Test]
		public void Increment_Int_StillWorks()
		{
			Assert.AreEqual(6, _testHelper.ExecuteScript("var i = 5;\ni++;\nreturn i;"));
		}

		// ── Vector/Color 构造实参守卫:非数值不再静默折 0 ──

		[Test]
		public void VectorCtor_NonNumericArg_Throws()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var v = new Vector3(1, \"oops\", 0);\nreturn v;"));
			StringAssert.Contains("Cannot convert argument", ex!.Message);
		}

		[Test]
		public void VectorCtor_NumericArgs_StillWorks()
		{
			var r = _testHelper.ExecuteScript("var v = new Vector3(1, 2, 3);\nreturn v.y;");
			Assert.AreEqual(2f, r);
		}

		// ── 索引器赋值兜底:与读路径对称,不再静默丢弃 ──

		[Test]
		public void IndexerAssign_UnsupportedTarget_Throws()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var s = \"abc\";\ns[0] = 'a';\nreturn s;"));
			StringAssert.Contains("does not support indexer assignment", ex!.Message);
		}

		// ── 构造守卫:实参不匹配不再静默回退无参构造 ──

		[Test]
		public void Constructor_NoMatchingOverload_ThrowsInsteadOfDefaultInstance()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var c = new Color32(300, 0, 0, 255);\nreturn c;"));
			StringAssert.Contains("No matching constructor", ex!.Message);
		}

		// ── context_object_path:未命中显式报错,不再静默操作编辑器选中物 ──

		[Test]
		public void ContextObjectPath_NotFound_ThrowsInsteadOfFallingBackToSelection()
		{
			var (program, errors) = AntlrDriver.Parse("return gameObject.name;");
			Assert.AreEqual(0, errors.Count);
			var result = new Executor().Execute(program!, null, "No/Such/Object_12345");
			Assert.IsFalse(result.success);
			StringAssert.Contains("context_object_path", result.error!.message);
		}

		// ── 批次六沙盒加固:属性/字段读写漏斗(2026-10 P0-2) ──

		[Test]
		public void Sandbox_BlockedType_PropertyRead_Blocked()
		{
			// Environment 在 BlockedTypeNames,此前属性读完全不经过守卫
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("return System.Environment.UserName;"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void Sandbox_BlockedType_PropertyWrite_Blocked()
		{
			// Environment.ExitCode 可写(此前无守卫,写入生效后未被检测到)
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("System.Environment.ExitCode = 42;"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void Sandbox_GetTypeOnBlockedType_PublicPropertyStillReadable()
		{
			// getType("System.Threading.Thread") 返回 Type 实例(设计内)——
			// Type.FullName 是 System.Type 的公共属性(非 blocked),应正常读;
			// 真正被拦的是 Thread.CurrentThread(被拦类型静态属性,挂点 0/1)与其实例成员(挂点 3)
			var r = _testHelper.ExecuteScript(
				"var t = getType(\"System.Threading.Thread\");\n" +
				"return t.FullName;");
			Assert.AreEqual("System.Threading.Thread", r);
		}

		[Test]
		public void Sandbox_PublicStaticReadOnNonBlockedType_StillWorks()
		{
			// Mathf.PI / Time.deltaTime 这类合法读不应被误伤
			var r = _testHelper.ExecuteScript("return UnityEngine.Mathf.PI;");
			Assert.IsNotNull(r);
		}

		[Test]
		public void Sandbox_InstancePropertyWriteOnNonBlockedType_StillWorks()
		{
			// transform.position = ... 是脚本日常主食,不能误伤
			var go = new UnityEngine.GameObject("sandbox_prop_test");
			try
			{
				var r = _testHelper.ExecuteScript(
					"var go = UnityEngine.GameObject.Find(\"sandbox_prop_test\");\n" +
					"go.transform.position = new Vector3(1, 2, 3);\n" +
					"return go.transform.position.x;");
				Assert.AreEqual(1f, r);
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(go);
			}
		}

		// ── 批次六沙盒加固:Unity 网络栈 / 注册表 / SoundPlayer(命名空间前缀追加) ──

		[Test]
		public void Sandbox_UnityWebRequest_BlockedAtRuntime()
		{
			// UnityEngine.Networking 整命名空间此前不在任何名单——UnityWebRequest.Get 可任意出网
			// + downloadHandler.text 外带(2026-10 审计 P0)
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var req = UnityEngine.Networking.UnityWebRequest.Get(\"http://127.0.0.1/ping\");\n" +
					"return req;"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void Sandbox_Registry_BlockedAtRuntime()
		{
			// Microsoft.Win32.Registry 可写自启动注册表键(持久化),Mono mscorlib 自带
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"return Microsoft.Win32.Registry.GetValue(\"HKEY_CURRENT_USER\\\\Software\\\\Test\", \"k\", null);"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void Sandbox_SoundPlayer_BlockedAtRuntime()
		{
			// System.Media.SoundPlayer 支持 http:// URL 的同步下载(出网 + 阻塞 DoS)
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var sp = new System.Media.SoundPlayer(\"http://127.0.0.1/x.wav\");\nreturn sp;"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		// ── 批次五:数值族对称性 / char 数值比较 / Vector 近似相等 ──

		[Test]
		public void ByteRelational_Color32Component_Works()
		{
			// 此前 byte 参与 > 报 "Cannot apply operator to 'Byte'",而 == 却放行(判定不对称)
			var r = _testHelper.ExecuteScript(
				"var c = new Color32(10, 200, 30, 255);\n" +
				"return c.g > 100;");
			Assert.AreEqual(true, r);
		}

		[Test]
		public void ByteArithmetic_PromotesToInt()
		{
			var r = _testHelper.ExecuteScript(
				"var c = new Color32(10, 200, 30, 255);\n" +
				"return c.g + 100;");
			Assert.AreEqual(300, r);   // C# 语义:byte + int → int
		}

		[Test]
		public void CharEqualsInteger_NumericComparison()
		{
			// C#: 'a' == 97 为 true;此前装箱 Equals 按类型比较静默得 false
			Assert.AreEqual(true, _testHelper.ExecuteScript("return 'a' == 97;"));
			Assert.AreEqual(false, _testHelper.ExecuteScript("return 'a' == 98;"));
		}

		[Test]
		public void CharArithmetic_PromotesToInt()
		{
			Assert.AreEqual(98, _testHelper.ExecuteScript("return 'a' + 1;"));
		}

		[Test]
		public void Vector3Equality_UnityApproximateSemantics()
		{
			// Unity 的 Vector3 == 按 sqrMagnitude 容差(~1e-5):1e-6 量级的偏移应视为相等;
			// 此前精确 Equals 会得 false,与 C# 行为分叉
			Assert.AreEqual(true, _testHelper.ExecuteScript(
				"var p = new Vector3(0.000001f, 0f, 0f);\n" +
				"return p == Vector3.zero;"));
			Assert.AreEqual(false, _testHelper.ExecuteScript(
				"return new Vector3(1, 0, 0) == Vector3.zero;"));
		}

		[Test]
		public void Vector2QuaternionEquality_Approximate()
		{
			Assert.AreEqual(true, _testHelper.ExecuteScript(
				"return new Vector2(0.000001f, 0f) == Vector2.zero;"));
			Assert.AreEqual(true, _testHelper.ExecuteScript(
				"return Quaternion.identity == new Quaternion(0f, 0f, 0f, 1f);"));
		}

		// ── try-catch 真语义（2026-10）：降级备注通道退役，catch/throw 进 AST ──
		//（CompilerNotes 通道本身已随 NU-115 拆除——真语义后它再无生产者；本测试继续锁
		// "catch 子句与 throw 语句进 AST"的形态）

		[Test]
		public void TryCatchAndThrow_EnterAst_NotDegraded()
		{
			var (program, errors) = AntlrDriver.Parse(
				"try { print(1); } catch { print(2); }\nthrow new System.Exception();");
			Assert.AreEqual(0, errors.Count);
			// catch 子句与 throw 语句进 AST（此前 catch 丢弃、throw 返回 null）
			var tryStmt = program!.Statements.OfType<TryStatement>().First();
			Assert.AreEqual(1, tryStmt.CatchClauses.Count);
			Assert.IsInstanceOf<ThrowStatement>(program.Statements.OfType<ThrowStatement>().First());
		}

		// ── 复合赋值/自增:目标地址只求值一次(脱糖求值两次会让索引/宿主副作用翻倍) ──

		[Test]
		public void CompoundAssign_IndexerWithSideEffect_EvaluatesIndexOnce()
		{
			// C#: i 自增一次,list[0] += 10 → 1*100 + 10 = 110;修复前 i=2 → 210
			var r = _testHelper.ExecuteScript(
				"var i = 0;\n" +
				"var list = new int[3];\n" +
				"list[i++] += 10;\n" +
				"return i * 100 + list[0];");
			Assert.AreEqual(110, r);
		}

		[Test]
		public void CompoundAssign_IndexerOwnerSideEffect_EvaluatedOnce()
		{
			// 修复前:读旧值与写回各调一次 NextIndex → counter=2 且写错下标;修复后 counter=1, arr[0]=7
			var r = _testHelper.ExecuteScript(
				"var counter = 0;\n" +
				"function NextIndex() { counter = counter + 1; return counter - 1; }\n" +
				"var arr = new int[3];\n" +
				"arr[NextIndex()] += 7;\n" +
				"return counter * 100 + arr[0];");
			Assert.AreEqual(107, r);
		}

		[Test]
		public void CompoundAssign_MemberOwnerSideEffect_EvaluatedOnce()
		{
			// MakeList() 只应被调用一次(旧值读与写回复用同一宿主);修复前调用两次
			var r = _testHelper.ExecuteScript(
				"var calls = 0;\n" +
				"function MakeList() { calls = calls + 1; return new System.Collections.Generic.List<int>(); }\n" +
				"MakeList().Capacity += 8;\n" +
				"return calls;");
			Assert.AreEqual(1, r);
		}

		[Test]
		public void Increment_IndexerTarget_EvaluatesIndexOnce()
		{
			// list[i++]++:i 一次自增,后缀返回旧值 5,list[0] 变 6 → 156;修复前 i=2、写错位 → 255
			var r = _testHelper.ExecuteScript(
				"var i = 0;\n" +
				"var list = new int[3];\n" +
				"list[0] = 5;\n" +
				"list[1] = 5;\n" +
				"list[2] = 5;\n" +
				"var old = list[i++]++;\n" +
				"return i * 100 + old * 10 + list[0];");
			Assert.AreEqual(156, r);
		}

		[Test]
		public void CompoundAssign_Coalesce_ShortCircuitPreserved()
		{
			// ??= 旧值非空时右值(副作用)不得求值
			var r = _testHelper.ExecuteScript(
				"var calls = 0;\n" +
				"function Side() { calls = calls + 1; return \"s\"; }\n" +
				"var x = \"keep\";\n" +
				"x ??= Side();\n" +
				"return x + \"|\" + calls;");
			Assert.AreEqual("keep|0", r);
		}

		// ── 沙盒第二轮(2026-10):成员级封禁 + @param 注入收紧 ──

		[Test]
		public void Sandbox_MemberBlock_OpenURL_BlockedWithGuidance()
		{
			// Application.OpenURL 拉起浏览器(进程衍生)。拒绝消息须含变通指引,
			// 引导 agent 把链接放进自己的回复/用 host 侧工具,而不是换个 API 硬闯
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"UnityEngine.Application.OpenURL(\"http://127.0.0.1/unused\");\nreturn 1;"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
			StringAssert.Contains("blocked member 'OpenURL'", ex.Message);
			StringAssert.Contains("reply", ex.Message);
		}

		[Test]
		public void Sandbox_MemberBlock_SameTypeOtherMember_StillWorks()
		{
			// 成员级封禁不能误伤同类型的合法成员:isEditor 是 Application 普通静态属性
			var r = _testHelper.ExecuteScript("return UnityEngine.Application.isEditor;");
			Assert.AreEqual(true, r);
		}

		[Test]
		public void Sandbox_MemberBlock_TypeNameHandlingWrite_Blocked()
		{
			// Newtonsoft TypeNameHandling 开启后恶意 JSON 的 $type 可实例化任意类型;
			// 属性写漏斗(批次六挂点)必须命中成员级名单
			if (System.Type.GetType("Newtonsoft.Json.JsonSerializerSettings, Newtonsoft.Json") == null)
				Assert.Ignore("Newtonsoft.Json assembly not loaded in this domain");
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var s = new Newtonsoft.Json.JsonSerializerSettings();\n" +
					"s.TypeNameHandling = 4;\n" +
					"return s;"));
			StringAssert.Contains("blocked member 'TypeNameHandling'", ex!.Message);
		}

		[Test]
		public void Params_UndeclaredKey_RejectedAsInjection()
		{
			// P0-3:args 的键被拼进 "var {key} = ...;" ——放行未声明键即任意代码注入面
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				ScriptParameterHelper.InjectParameters(
					"return 1;",
					new Dictionary<string, object> { { "x = 1; Evil(); var y", 0 } }));
			StringAssert.Contains("@param", ex!.Message);
		}

		[Test]
		public void Params_DeclaredKey_OverridesDefault()
		{
			var (script, offset) = ScriptParameterHelper.InjectParameters(
				"// @param n : int = 5\nreturn n;",
				new Dictionary<string, object> { { "n", 9 } });
			Assert.Greater(offset, 0);
			Assert.AreEqual(9, _testHelper.ExecuteScript(script));
		}

		[Test]
		public void Params_StringEscaping_RoundTrips()
		{
			// 旧转义只处理引号:值里的 \" 会变 \\" 提前闭合字符串,后续文本即注入代码。
			// 全量转义后 注入→词法→反转义 应严格还原原值
			var value = "a\"b\\c\nd\te";
			var (script, _) = ScriptParameterHelper.InjectParameters(
				"// @param s : string\nreturn s;",
				new Dictionary<string, object> { { "s", value } });
			Assert.AreEqual(value, _testHelper.ExecuteScript(script));
		}

		[Test]
		public void Params_Float_LiteralIsCultureInvariant()
		{
			// fr-FR 等 locale 下 float.ToString() 产出逗号小数点 → "1,5f" 非法字面量
			var (script, _) = ScriptParameterHelper.InjectParameters(
				"// @param f : float\nreturn f;",
				new Dictionary<string, object> { { "f", 1.5f } });
			Assert.AreEqual(1.5f, _testHelper.ExecuteScript(script));
		}

		[Test]
		public void Dict_CompoundAssign_MissingKey_GetsDef2Diagnosis()
		{
			// DEF-2 收敛（2026-11-26）：缺键友好诊断（键不存在 + 现有键清单）原先只在普通读
			// 路径（EvaluateIndexer），复合赋值/自增走 ReadIndexerValue——裸 dict[index] 静默
			// null 后落到"不可自增"的误导文案。两条读路径现在共用同一检查。
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var d = parseJson(\"{}\");\nd[\"x\"] += 1;\nreturn 1;"));
			StringAssert.Contains("not found in dictionary", ex!.Message);
			StringAssert.Contains("Existing keys", ex!.Message);
		}

		// ── NU-202：反射兜底写入记 Undo（与 CSharpCompatibility §3 声明对齐）──

#if UNITY_EDITOR
		[Test]
		public void ReflectionFallbackWrite_RecordsUndoAndLands()
		{
			// transform.position 无同名序列化字段 → SerializedObject 分支够不到，走反射兜底。
			// 此前该路径不记 Undo（票面：undo groups added=0）；现在 RecordObject + SetDirty
			var r = _testHelper.ExecuteScript(
				"var go = new GameObject(\"nu202\");\n" +
				"var before = UnityEditor.Undo.GetCurrentGroup();\n" +
				"go.transform.position = new Vector3(1f, 2f, 3f);\n" +
				"var after = UnityEditor.Undo.GetCurrentGroup();\n" +
				"var groups = after - before;\n" +
				"var pos = go.transform.position;\n" +
				"UnityEngine.Object.DestroyImmediate(go);\n" +
				"return groups + \"|\" + pos.x + \",\" + pos.y + \",\" + pos.z;");
			Assert.IsNotNull(r);
			var parts = ((string)r!).Split('|');
			Assert.GreaterOrEqual(int.Parse(parts[0]), 1, "反射兜底写入应注册 Undo 组（票面实测为 0）");
			Assert.AreEqual("1,2,3", parts[1]);
		}
#endif
	}
}
