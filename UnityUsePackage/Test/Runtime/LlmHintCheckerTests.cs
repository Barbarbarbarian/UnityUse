using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// LlmHintChecker 测试。
	///
	/// 确保对常见 LLM 错误模式的提示正确触发，且不误报合法用法。
	/// 特别防止 FUNCTION_DEFINITION 错误提示回归（UCMD 实际支持 function 定义）。
	/// </summary>
	[TestFixture]
	public class LlmHintCheckerTests {
		/// <summary>
		/// 断言脚本触发了指定 code 的提示
		/// </summary>
		private static void AssertHasHint(string script, string expectedCode) {
			var hints = LlmHintChecker.Check(script);
			CollectionAssert.Contains(
				hints.Select(h => h.code).ToList(),
				expectedCode,
				$"脚本应触发 '{expectedCode}' 提示"
			);
		}

		/// <summary>
		/// 断言脚本未触发指定 code 的提示
		/// </summary>
		private static void AssertNoHint(string script, string unexpectedCode) {
			var hints = LlmHintChecker.Check(script);
			CollectionAssert.DoesNotContain(
				hints.Select(h => h.code).ToList(),
				unexpectedCode,
				$"脚本不应触发 '{unexpectedCode}' 提示"
			);
		}

		#region Lambda（2026-10 起=合法语法，ARROW_FUNCTION 无条件正则已移除）

		[Test]
		public void Hint_ValidExpressionLambda_NotFlagged() {
			// 表达式体 lambda 是合法语法：Check() 无条件运行（不知解析结果），
			// 若保留 ARROW_FUNCTION 正则会对所有合法脚本误报
			AssertNoHint("var r = arr.Where(x => x > 3);", "ARROW_FUNCTION");
		}

		[Test]
		public void Hint_StatementLambdaSource_NotFlaggedByCheck() {
			// 语句体形态的定向提示（LAMBDA_SYNTAX）由 ScriptCommands 在解析失败分支追加，
			// Check() 本身不再对 '=>' 做任何无条件匹配（误报防护）
			AssertNoHint("var f = (x) => { return x; };", "ARROW_FUNCTION");
		}

		#endregion

		#region FUNCTION_DEFINITION 不应误报（防回归）

		[Test]
		public void Hint_FunctionDefinition_NotFlagged() {
			// UCMD 实际支持 function 定义，不应触发 FUNCTION_DEFINITION 提示。
			// 该提示此前错误存在，已删除。此测试防止回归。
			var script = "function Greet(name) { return name; }";
			var hints = LlmHintChecker.Check(script);
			Assert.IsEmpty(hints, "UCMD 支持 function 定义，不应产生任何提示");
		}

		[Test]
		public void Hint_VoidFunctionDefinition_NotFlagged() {
			// void 函数定义也是合法的
			var script = "void DoSomething() { print(\"hi\"); }";
			AssertNoHint(script, "FUNCTION_DEFINITION");
		}

		#endregion

		#region TRY_CATCH（已降级支持，不再提示）

		[Test]
		public void Hint_TryCatch_NotFlagged_Anymore() {
			// try-catch 已"解析接受 + 降级执行"（catch/finally 丢弃，见 UcmdParser.g4），
			// 不应再触发 TRY_CATCH 提示。此测试防止规则被误恢复。
			AssertNoHint("try { print(1); } catch { print(2); } finally { print(3); }", "TRY_CATCH");
		}

		[Test]
		public void Hint_Throw_NotFlagged_Anymore() {
			AssertNoHint("try { throw new System.Exception(\"x\"); } catch (System.Exception ex) { throw; }", "TRY_CATCH");
		}

		#endregion

		#region SWITCH_STATEMENT / LOCK_STATEMENT

		[Test]
		public void Hint_ValidSwitchStatement_NotFlagged() {
			// switch 语句自 2026-10 起支持（冒烟反馈修复）：Check() 无条件运行，
			// 旧 SWITCH_STATEMENT 正则对每个合法 switch 脚本误报"不支持"
			AssertNoHint("switch (1) { case 1: print(\"one\"); break; default: print(\"other\"); }", "SWITCH_STATEMENT");
		}

		[Test]
		public void Hint_LockStatement_Detected() {
			AssertHasHint("lock (obj) { }", "LOCK_STATEMENT");
		}

		[Test]
		public void Hint_OutRefParam_Detected() {
			AssertHasHint("int.TryParse(\"5\", out var n); return n;", "OUT_REF_PARAM");
			AssertHasHint("Foo(ref x, out y);", "OUT_REF_PARAM");
		}

		#region 数组泛型实参（NU-123：定向提示 + 该场景 LINQ 误报抑制）

		[Test]
		public void ArrayGenericArg_Shape_Detected() {
			Assert.IsTrue(LlmHintChecker.HasArrayGenericArgument("var slots = new List<int[]>();"));
			Assert.IsTrue(LlmHintChecker.HasArrayGenericArgument("var m = new Dictionary<string, int[]>();"));
			Assert.IsTrue(LlmHintChecker.HasArrayGenericArgument("var n = new List<List<int[]>>();"));
		}

		[Test]
		public void ArrayGenericArg_Shape_NotConfusedWithIndexOrLiterals() {
			Assert.IsFalse(LlmHintChecker.HasArrayGenericArgument("var x = arr[0] > 3;"),
				"带内容的索引 [] 不匹配空 []>");
			Assert.IsFalse(LlmHintChecker.HasArrayGenericArgument("var ok = new List<int>();"));
			Assert.IsFalse(LlmHintChecker.HasArrayGenericArgument("var s = \"List<int[]> in a string\";"),
				"字面量已掩码");
			Assert.IsFalse(LlmHintChecker.HasArrayGenericArgument("// List<int[]> comment\nreturn 1;"),
				"注释已掩码");
		}

		[Test]
		public void Apply_SuppressesLinqFalsePositive_AndAddsTargetedHint() {
			// atp2 现场：结构脚本无任何 LINQ 调用，解析失败却挂着 LINQ_MISSING_USING——
			// List<T>.Reverse() 这类实例方法名形状即可触发 presence 匹配
			var script = "var slots = new List<int[]>();\nvar names = new List<string>();\nnames.Reverse();";
			var hints = LlmHintChecker.Check(script);
			CollectionAssert.Contains(hints.Select(h => h.code).ToList(), "LINQ_MISSING_USING",
				"前提：presence 匹配对 Reverse() 误报（本断言若挂说明正则行为变了）");
			LlmHintChecker.ApplyArrayGenericArgumentHint(hints, script);
			CollectionAssert.DoesNotContain(hints.Select(h => h.code).ToList(), "LINQ_MISSING_USING",
				"该场景的 LINQ presence 提示属误报，必须抑制");
			CollectionAssert.Contains(hints.Select(h => h.code).ToList(), "ARRAY_GENERIC_ARGUMENT");
		}

		#endregion

		#region 静态数学类型 Min/Max（NU-135：与 LINQ 扩展同名同形的另一误报触发点）

		[Test]
		public void Hint_VectorStaticMinMax_NotFlagged() {
			AssertNoHint("Vector2.Min(min, p); Vector2.Max(max, p);", "LINQ_MISSING_USING");
			AssertNoHint("var v = Vector3.Min(a, b);", "LINQ_MISSING_USING");
			AssertNoHint("var w = UnityEngine.Vector2.Min(a, b);", "LINQ_MISSING_USING");
			AssertNoHint("var q = Vector2Int.Min(a, b);", "LINQ_MISSING_USING");
		}

		[Test]
		public void Hint_MathStaticMinMax_NotFlagged() {
			AssertNoHint("var m = Mathf.Min(a, b);", "LINQ_MISSING_USING");
			AssertNoHint("var m2 = Mathf.Max(a, b);", "LINQ_MISSING_USING");
			AssertNoHint("var m3 = Math.Max(a, b);", "LINQ_MISSING_USING");
		}

		[Test]
		public void Hint_RealLinqMin_StillFlagged() {
			AssertHasHint("var xs = new List<int>();\nvar m = xs.Min();", "LINQ_MISSING_USING");
			AssertHasHint("var ys = new List<int>();\nvar n = ys.Max();", "LINQ_MISSING_USING");
		}

		[Test]
		public void Hint_MixedStaticMathAndLinq_StillFlagged() {
			// 静态数学命中与真 LINQ 命中混在一份脚本里：抑制只对前者，后者照常提示
			AssertHasHint("Vector2.Min(a, b);\nvar xs = new List<int>();\nvar f = xs.First();",
				"LINQ_MISSING_USING");
		}

		#endregion

		[Test]
		public void Hint_OutInsideWord_NotFlagged() {
			AssertNoHint("var s = \"about the rollout\"; return s.Length;", "OUT_REF_PARAM");
			AssertNoHint("var refactor = 3; return refactor;", "OUT_REF_PARAM");
		}

		[Test]
		public void Hint_IntegerLSuffix_Detected() {
			AssertHasHint("var n = 2L;", "INT_SUFFIX");
			AssertHasHint("var big = 12345678901l;", "INT_SUFFIX");
		}

		[Test]
		public void Hint_PlainIntegerOrFloatSuffix_NotFlagged() {
			AssertNoHint("var n = 2;", "INT_SUFFIX");
			AssertNoHint("var f = 2.5f;", "INT_SUFFIX");
			AssertNoHint("var d = 2.5d;", "INT_SUFFIX");
			// 标识符含 l/L 但非数字后缀（误报面检查）
			AssertNoHint("var pos = transform.localPosition;", "INT_SUFFIX");
		}

		#region 多维/锯齿数组（2026-11-20 NU-9，run3g-MCP S3）

		[Test]
		public void Hint_MultidimArray_Detected() {
			AssertHasHint("var g = new int[3, 4];", "MULTIDIM_ARRAY");
			AssertHasHint("var g = new int[,];", "MULTIDIM_ARRAY");
			AssertHasHint("int[,] grid;", "MULTIDIM_ARRAY");
			// 2026-11-24 jagged 合法化：new int[3][] 已能解析——不得再触发本 hint（误报面翻转）
		}

		[Test]
		public void Hint_LegalArrayForms_NotFlagged() {
			// 一维数组、List<List<T>> 绕行、链式索引、jagged 创建（NU-71 裁决③落地后合法）都是合法形态——不误报
			AssertNoHint("var arr = new int[3];", "MULTIDIM_ARRAY");
			AssertNoHint("var m = new List<List<int>>();", "MULTIDIM_ARRAY");
			AssertNoHint("var x = m[0][1];", "MULTIDIM_ARRAY");
			AssertNoHint("var rows = new List<int>[3];", "MULTIDIM_ARRAY");
			AssertNoHint("var j = new int[3][];", "MULTIDIM_ARRAY");
			AssertNoHint("var jj = new int[2][][];", "MULTIDIM_ARRAY");
		}

		#endregion

		#region 裸 SerializedProperty 写入（2026-11-20 NU-60-B，run3j S2）

		[Test]
		public void Hint_RawSerializedPropertyWrite_Detected() {
			AssertHasHint("var p = so.FindProperty(\"m_Enabled\"); p.intValue = 1;", "RAW_SERIALIZEDPROPERTY_WRITE");
			AssertHasHint("p.boolValue = true;", "RAW_SERIALIZEDPROPERTY_WRITE");
			AssertHasHint("prop.floatValue = 2.5;", "RAW_SERIALIZEDPROPERTY_WRITE");
			AssertHasHint("p.objectReferenceValue = mat;", "RAW_SERIALIZEDPROPERTY_WRITE");
		}

		[Test]
		public void Hint_LegalPropertyAccess_NotFlagged() {
			// arraySize 直设是合法扩容惯用法（NU-19 背书）；比较不是赋值；
			// PropUtils 调用本身不含裸写
			AssertNoHint("p.arraySize = 3;", "RAW_SERIALIZEDPROPERTY_WRITE");
			AssertNoHint("if (p.intValue == 1) { return 1; }", "RAW_SERIALIZEDPROPERTY_WRITE");
			AssertNoHint("PropUtils.SetProperty(obj, \"m_Enabled\", 1);", "RAW_SERIALIZEDPROPERTY_WRITE");
		}

		#endregion

		[Test]
		public void Hint_LockMemberOrVariable_NotFlagged() {
			// 收窄（2026-10-25）：lock 从不是 UCMD 关键字——成员写与变量声明是合法用法，
			// 旧 \block\b 正则对它们误报（SWITCH_STATEMENT/ARROW_FUNCTION 同一教训）
			AssertNoHint("door.lock = true;", "LOCK_STATEMENT");
			AssertNoHint("var lock = 5; print(lock);", "LOCK_STATEMENT");
			AssertNoHint("door.lock();", "LOCK_STATEMENT");  // 成员位调用（点号后瞻豁免）
		}

		#endregion

		#region DOMAIN_RELOAD（域重载触发操作）

		[Test]
		public void Hint_IsPlayingAssignment_Detected() {
			AssertHasHint("UnityEditor.EditorApplication.isPlaying = true;", "DOMAIN_RELOAD");
		}

		[Test]
		public void Hint_AssetDatabaseImport_Detected() {
			AssertHasHint("UnityEditor.AssetDatabase.ImportAsset(\"a.cs\");", "DOMAIN_RELOAD");
		}

		[Test]
		public void Hint_AssetDatabaseRefresh_Detected() {
			AssertHasHint("UnityEditor.AssetDatabase.Refresh();", "DOMAIN_RELOAD");
		}

		[Test]
		public void Hint_CompilationPipeline_Detected() {
			AssertHasHint("UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation();", "DOMAIN_RELOAD");
		}

		[Test]
		public void Hint_PackageAddRemove_Detected() {
			AssertHasHint("UnityEditor.PackageManager.Client.Add(\"com.x\");", "DOMAIN_RELOAD");
			AssertHasHint("Client.Remove(\"com.x\");", "DOMAIN_RELOAD");
		}

		[Test]
		public void Hint_PlayerSettingsAssignment_Detected() {
			AssertHasHint("UnityEditor.PlayerSettings.productName = \"x\";", "DOMAIN_RELOAD");
			AssertHasHint("PlayerSettings.colorSpace = 1;", "DOMAIN_RELOAD"); // 裸前缀 + 属性赋值
		}

		[Test]
		public void Hint_IsPlayingRead_NotFlagged() {
			// 仅读取 isPlaying（== true 比较、if 条件）不触发域重载，不应误报
			AssertNoHint("if (UnityEditor.EditorApplication.isPlaying) { print(1); }", "DOMAIN_RELOAD");
		}

		#endregion

		#region TMP 提示（GetComponent 一条已退役，另两条确认未被破坏）

		[Test]
		public void Hint_TmpText_GetComponent_IsNoLongerAPresenceHint() {
			// NU-124：查找匹配派生组件，GetComponent<TMP_Text>() 在挂了 TextMeshPro / TextMeshProUGUI
			// 的对象上返回的就是它们——presence 预扫的"returns null"与事实相反。空结果的披露移到
			// 运行期（AbstractLookupHintTests）。源码里出现这个写法不得再挂静态提示
			AssertNoHint("go.GetComponent<TMP_Text>();", "TMP_TEXT");
			AssertNoHint("go.GetComponentInChildren(TMPro.TMP_Text);", "TMP_TEXT");
		}

		[Test]
		public void Hint_TmpText_AddComponent_Detected() {
			AssertHasHint("go.AddComponent<TMP_Text>();", "ADD_COMPONENT_TMP_TEXT");
		}

		[Test]
		public void Hint_TmpText_New_Detected() {
			AssertHasHint("var t = new TMP_Text();", "NEW_TMP_TEXT");
		}

		#endregion

		#region REFLECTION_USAGE（2026-09 能力分面：只提示真正会被拦截的形态）

		[Test]
		public void Hint_Reflection_SetValue_Detected() {
			AssertHasHint("field.SetValue(obj, 5);", "REFLECTION_USAGE");
		}

		[Test]
		public void Hint_Reflection_InvokeMember_Detected() {
			AssertHasHint("t.InvokeMember(\"x\", 20, null, o, null);", "REFLECTION_USAGE");
		}

		[Test]
		public void Hint_Reflection_AssemblyLoad_Detected() {
			AssertHasHint("System.Reflection.Assembly.Load(bytes);", "REFLECTION_USAGE");
		}

		[Test]
		public void Hint_Reflection_BindingFlags_NoLongerWarned() {
			// 读反射已放行：BindingFlags / GetField / GetValue 不再提示
			AssertNoHint("var f = t.GetField(\"x\", BindingFlags.NonPublic);", "REFLECTION_USAGE");
		}

		[Test]
		public void Hint_Reflection_GetTypeGetField_NoLongerWarned() {
			AssertNoHint("var f = go.GetType().GetField(\"m_Name\");", "REFLECTION_USAGE");
		}

		[Test]
		public void Hint_Reflection_GetTypeAlone_NoHint() {
			AssertNoHint("var n = go.GetType().Name;", "REFLECTION_USAGE");
		}

		#endregion

		#region 合法脚本不应误报

		[Test]
		public void Hint_LegalScript_NoHints() {
			// 完全合法的 UCMD 脚本不应有任何提示
			var script = @"
var go = new GameObject(""Test"");
var rb = go.AddComponent<Rigidbody>();
rb.mass = 10;
function Compute(x) { return x * 2; }
var result = Compute(5);
";
			var hints = LlmHintChecker.Check(script);
			Assert.IsEmpty(hints, "合法脚本不应产生任何提示");
		}

		#endregion

		#region HINT-GAMEOBJECT_FIND（2026-10-12：改运行期触发）

		[Test]
		public void Hint_GameObjectFind_NotEmittedByStaticScan()
		{
			// 静态预扫是"源码出现 GameObject.Find( 即挂"的 presence 触发——Find 全部命中的
			// 脚本也挂（评测三面反馈常驻误报）。已改为运行期 Find 返回 null 时经
			// ExecutionContext.RuntimeHints 追加（BuiltinFunctions 钩子），静态预扫不再产出。
			// 运行期触发/内容/补救路径的断言在 Test/Editor 的 ExecuteCodeTests（命令级）
			var hints = LlmHintChecker.Check("var x = GameObject.Find(\"ProtonTemplate\");");
			CollectionAssert.DoesNotContain(
				hints.Select(h => h.code).ToList(),
				"HINT-GAMEOBJECT_FIND",
				"静态预扫不应产出 Find 提示（命中也挂=常驻误报的根因）");
		}

		#endregion

		#region DOUBLED_ESCAPE_IN_LITERAL（NU-153：verbatim 字面量里的双反斜杠转义形态）

		[Test]
		public void Hint_DoubledEscape_InStringLiteral_Detected() {
			// UCMD 源码文本（C# 测试源里的 \\\\ = 两个字符反斜杠）：生成器按 C# 转义习惯
			// 写的 "\\xB0" 在 verbatim 字面量里原样落盘
			AssertHasHint("return \"step +120\\\\xB0\";", "DOUBLED_ESCAPE_IN_LITERAL");
			Assert.IsTrue(LlmHintChecker.HasDoubledEscapeSequence("log(\"\\\\n stays literal\");"));
		}

		[Test]
		public void Hint_DoubledEscape_SingleBackslash_Silent() {
			// 单反斜杠（UCMD 里就是字面反斜杠，本就是正确写法）不触发
			AssertNoHint("log(\"C:\\temp folder\");", "DOUBLED_ESCAPE_IN_LITERAL");
			AssertNoHint("var s = \"a/b\"; log(s);", "DOUBLED_ESCAPE_IN_LITERAL");
		}

		[Test]
		public void Hint_DoubledEscape_InComment_Silent() {
			// 注释里提到该形态不算字面量内容
			AssertNoHint("// the value \\\\x lands verbatim\nlog(\"ok\");", "DOUBLED_ESCAPE_IN_LITERAL");
		}

		#endregion
	}
}
