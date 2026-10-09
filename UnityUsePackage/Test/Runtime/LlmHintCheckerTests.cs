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

		#region ARROW_FUNCTION

		[Test]
		public void Hint_ArrowFunction_ExpressionLambda_Detected() {
			// 表达式 lambda：=> x（之前漏匹配，现已补全）
			AssertHasHint("var r = arr.Where(x => x > 3);", "ARROW_FUNCTION");
		}

		[Test]
		public void Hint_ArrowFunction_StatementLambda_Detected() {
			// 语句块 lambda：=> {
			AssertHasHint("var f = (x) => { return x; };", "ARROW_FUNCTION");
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
		public void Hint_SwitchStatement_Detected() {
			AssertHasHint("switch (x) { }", "SWITCH_STATEMENT");
		}

		[Test]
		public void Hint_LockStatement_Detected() {
			AssertHasHint("lock (obj) { }", "LOCK_STATEMENT");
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

		#region TMP_TEXT（原有提示，确认未被破坏）

		[Test]
		public void Hint_TmpText_GetComponent_Detected() {
			AssertHasHint("go.GetComponent<TMP_Text>();", "TMP_TEXT");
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

		#region HINT-GAMEOBJECT_FIND（2026-10-09 改写：两因合并 + 名字内插）

		[Test]
		public void Hint_GameObjectFind_LiteralName_Interpolated() {
			// 两种落空（未激活 / 不存在）共用一条合并诊断；字面量实参内插实际查找名
			var hints = LlmHintChecker.Check("var x = GameObject.Find(\"ProtonTemplate\");");
			var hint = hints.FirstOrDefault(h => h.code == "HINT-GAMEOBJECT_FIND");

			Assert.IsNotNull(hint, "GameObject.Find 应触发提示");
			StringAssert.Contains("\"ProtonTemplate\"", hint!.message, "message 应内插实际查找名");
			StringAssert.Contains("不存在或未激活", hint.message, "两大成因合并诊断");
			StringAssert.Contains("FindObjectsOfType<GameObject>(true)", hint.suggestion ?? "", "补救路径 1");
			StringAssert.Contains("transform.Find(\"ProtonTemplate\")", hint.suggestion ?? "", "补救路径 2 同名内插");
			StringAssert.Contains("find_objects", hint.suggestion ?? "", "补救路径 0（工具）");
		}

		[Test]
		public void Hint_GameObjectFind_NonLiteralArg_GenericForm() {
			// 变量实参无法内插名字 → 通用形态，仍触发
			var hints = LlmHintChecker.Check("var n = \"x\"; var y = GameObject.Find(n);");
			var hint = hints.FirstOrDefault(h => h.code == "HINT-GAMEOBJECT_FIND");

			Assert.IsNotNull(hint, "非字面量实参同样触发（源码模式不变）");
			StringAssert.Contains("不存在或未激活", hint!.message);
			StringAssert.DoesNotContain("\"n\"", hint.message, "变量名不得伪内插");
		}

		[Test]
		public void Hint_GameObjectFind_OldCode_Retired() {
			var hints = LlmHintChecker.Check("var x = GameObject.Find(\"Foo\");");
			CollectionAssert.DoesNotContain(
				hints.Select(h => h.code).ToList(),
				"GAMEOBJECT_FIND_INACTIVE",
				"旧 code 已被 HINT-GAMEOBJECT_FIND 取代");
		}

		[Test]
		public void Hint_GameObjectFind_NoTwoArgFindForm() {
			// GameObject.Find(name, true) 双参重载不存在（2026-10-09 BioMed 实测：
			// Available overloads: Find(String)）——任何文案不得建议该形式
			var hints = LlmHintChecker.Check("var x = GameObject.Find(\"Foo\");");
			foreach (var hint in hints) {
				var text = (hint.message ?? "") + (hint.suggestion ?? "");
				Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, @"Find\s*\([^)]*,\s*true\)"),
					$"文案不得出现不存在的 Find(…, true) 双参形式：{text}");
			}
		}

		#endregion
	}
}
