#nullable enable
using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// D9 守卫测试（2026-10 基准 T8：SaveOpenScenes 对无标题场景弹阻塞式另存为，
	/// 主循环卡 75s、关闭后不落盘）。守卫在 RuntimeTypeGuard.ThrowIfSceneSaveWouldOpenModal,
	/// 经静态调用漏斗（方法解析前）拦截；判别式 = 任一已打开场景 path == ""（从未保存）。
	/// 无标题场景的建立/收尾经 UCMD 脚本自身驱动（NewScene(Additive)/CloseScene 走反射
	/// 调用路径——本包程序集无 UnityEditor.SceneManagerModule 编译期引用，C# 侧同样引用不到），
	/// 全程不触发任何真实模态。配套：PARTIAL_RESULTS 在场景 dirty 时附落盘指引
	/// （SceneUnsavedChangesNote——只提示不拦执行，dirty 是 agent 工作常态）。
	/// <para>
	/// Editor.log 断言刷屏归因备注（2026-11-17 UHB 全量实测）：跑完后尾部连续爆发的
	/// ~530 条 `Assertion failed on expression: 'targetScene != nullptr'` 堆栈全部位于
	/// com.unity.test-framework@1.1.33 的 PerformUndoTask.cs:28——是 TestFramework 收尾
	/// 阶段批量 flush 逐测试 Undo 任务时、在域重载后失效的 undo 目标上的引擎断言
	/// （日志前文有 PAQ abort marker 证明当轮发生过域重载）。非本仓库测试关场景所致、
	/// 不产生判定影响（真实 runner 唯一败因是 Unhandled Error 日志，见 ExecuteCodeTests）。
	/// 本 fixture 是场景操作第一嫌疑处，排查者会先看这里——故注明于此。
	/// </para>
	/// </summary>
	[TestFixture]
	public class SceneSaveModalGuardTests
	{
		private readonly TestHelper _testHelper = new TestHelper();
		private bool _additiveOpen;

		// NU-115 会话级抑制：本 fixture 断言 PARTIAL_RESULTS 的全文（unsaved changes
		// note）——suite 里更早的测试可能已发过同 code，让每个测试都是"会话首次"
		[SetUp]
		public void ResetHintSession() => UnityUse.ScriptExecutor.HintPipeline.ResetSessionForTest();

		// 测试框架的 LogAssert 需要 log scope——AntlrTestRunner（headless 自定义 runner）无
		// log scope 会抛 InvalidOperationException；防御性包裹，两边兼容（ExecutorConsistencyTests 同款）
		private static void ExpectLog(LogType type, Regex pattern)
		{
			try { LogAssert.Expect(type, pattern); }
			catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { /* 无 log scope（自定义 runner）——不需要日志断言 */ }
		}

		[TearDown]
		public void TearDown()
		{
			// NU-115：恢复生产会话表（SetUp 注入的隔离表退役）
			UnityUse.ScriptExecutor.HintPipeline.ClearStateOverrideForTest();
			if (!_additiveOpen) return;
			_additiveOpen = false;
			// 关闭我们自己附加的无标题场景（附加在末尾；未被修改，CloseScene 不弹窗）
			_testHelper.ExecuteScript(
				"var n = UnityEngine.SceneManagement.SceneManager.sceneCount;\n" +
				"var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(n - 1);\n" +
				"UnityEditor.EditorSceneManager.CloseScene(s, true);\nreturn \"closed\";");
		}

		/// <summary>
		/// 确保存在无标题场景：宿主可能本就无标题（headless 批处理常态——此时守卫前置天然成立，
		/// NewScene(Additive) 反而被 Unity 拒绝"untitled scene unsaved"）；否则附加一个自己的。
		/// 返回 false = 用的是宿主场景（不可收尾/不可用于显式路径落盘测试）。
		/// </summary>
		private bool EnsureUntitledScenePresent()
		{
			var hostUntitled = _testHelper.ExecuteScript(
				"for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {\n" +
				"    var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);\n" +
				"    if (s.path == \"\") { return true; }\n}\nreturn false;");
			// is 模式替代裸强转（CS8605，2026-10-19）：ExecuteScript 契约上返回 object?
			// （无 return 脚本可为 null）——失败路径 TestHelper 直接抛异常，这里只防形态意外
			if (hostUntitled is true) return false;

			var result = _testHelper.ExecuteScript(
				"return UnityEditor.EditorSceneManager.NewScene(UnityEditor.NewSceneSetup.EmptyScene, UnityEditor.NewSceneMode.Additive);");
			Assert.IsInstanceOf<UnityEngine.SceneManagement.Scene>(result, "脚本应返回 Scene 结构");
			Assert.IsTrue(result is UnityEngine.SceneManagement.Scene sc && sc.isLoaded);
			_additiveOpen = true;
			return true;   // 归我们所有
		}

		[Test]
		public void SaveOpenScenes_WithUntitledScene_ThrowsWithExplicitSaveGuidance()
		{
			EnsureUntitledScenePresent();
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript(
					"var n = UnityEditor.EditorSceneManager.SaveOpenScenes();\nreturn n;"));
			StringAssert.Contains("blocking Save-As modal", ex.Message);
			StringAssert.Contains("SaveScene(scene, \"Assets/Scenes/", ex.Message, "指路显式路径正字法");
			StringAssert.Contains("path == \"\"", ex.Message, "内嵌'从未保存'判别式教学");
		}

		[Test]
		public void SaveScene_WithoutPath_OnUntitledScene_Throws()
		{
			EnsureUntitledScenePresent();
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript(
					"for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {\n" +
					"    var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);\n" +
					"    if (s.path == \"\") { UnityEditor.EditorSceneManager.SaveScene(s); }\n}\nreturn 1;"));
			StringAssert.Contains("no explicit path given", ex.Message);
			StringAssert.Contains("SaveScene(scene, \"Assets/Scenes/", ex.Message);
		}

		[Test]
		public void SaveScene_WithExplicitPath_OnUntitledScene_Works()
		{
			// 显式路径重载安全放行——正是守卫指路的写法；落盘后清理文件。
			// 只有附加场景归我们所有时才可安全落盘（宿主无标题时保存会把宿主场景挂上路径，
			// 破坏其他测试的前置）——该环境下的放行路径经基准工程活编辑器 e2e 验证
			if (!EnsureUntitledScenePresent())
				Assert.Ignore("host scene itself is untitled — pass-through verified via live e2e");

			const string assetPath = "Assets/D9T_temp_scene.unity";
			try
			{
				var result = _testHelper.ExecuteScript(
					"var n = UnityEngine.SceneManagement.SceneManager.sceneCount;\n" +
					"var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(n - 1);\n" +
					$"UnityEditor.EditorSceneManager.SaveScene(s, \"{assetPath}\");\nreturn s.path;");
				Assert.AreEqual(assetPath, result, "保存后 path 应更新为显式路径");
			}
			finally
			{
				UnityEditor.AssetDatabase.DeleteAsset(assetPath);
			}
		}

		[Test]
		public void SaveCurrentModifiedScenesIfUserWantsTo_BlockedUnconditionally()
		{
			// 恒为人类交互对话框（"保存修改?"）——脚本永不该调
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript(
					"return UnityEditor.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();"));
			StringAssert.Contains("waits for human input", ex.Message);
		}

		[Test]
		public void PartialResults_OnDirtyScene_AppendsUnsavedChangesNote()
		{
			// handler 层（ScriptCommands.ExecuteCode）：场景 dirty + 脚本失败 →
			// PARTIAL_RESULTS suggestion 附未保存落盘指引（只在 dirty 时追加）
			// 审计行正则必须带括号：实现是 "execute_code (N chars):"（ExecuteCodeTests
			// 2026-10-09 修过同款缺括号坑——无括号形态永远不匹配，Error 到达时队头
			// 还是这条 Log 预期 → "arrived out of order. Expected Log ... next"）
			ExpectLog(LogType.Log, new Regex(@"\[UCMD\] execute_code \(\d+ chars\)"));
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
			// 内联失败转储日志（ExecuteCode 失败路径的固定行为）：真实 TestRunner 需显式预期
			ExpectLog(LogType.Log, new Regex(@"Dumped failed inline code"));

			var go = new GameObject("D9T_dirty");
			try
			{
				var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
				Assert.IsTrue(scene.isDirty, "前置：创建对象使场景 dirty");

				var result = ScriptCommands.ExecuteCode(
					"{\"code\":\"var dead = null;\\nreturn dead.name;\"}");
				Assert.IsFalse(result.success);
				var hint = result.llm_hints.Find(h => h.code == "PARTIAL_RESULTS");
				Assert.IsNotNull(hint, "运行期失败必须带 PARTIAL_RESULTS");
				StringAssert.Contains("unsaved changes", hint!.suggestion);
				StringAssert.Contains("SaveScene", hint.suggestion, "落盘指引用显式路径正字法");
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(go);
			}
		}
	}
}
