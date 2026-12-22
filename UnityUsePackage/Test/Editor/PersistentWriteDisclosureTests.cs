#if UNITY_EDITOR
using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEditor;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// 持久资产裸写披露（NU-148，atp2-fx 反馈第 3 诉求）：裸反射写持久对象
	///（DebugUtils.SetFieldValue / 成员赋值反射兜底）绕过脏标记——SaveAssets 对
	/// 未标脏对象静默跳过。execute_* 响应现在带 PERSISTENT_WRITE_NOT_DIRTIED hint
	///（对象清单 + SetDirty/PropUtils 指路），从 Console 噪声升级为响应内可见；
	/// PropUtils（SerializedObject 自动标脏）与场景对象写入不触发。
	/// </summary>
	[TestFixture]
	public class PersistentWriteDisclosureTests
	{
		public class Nu148SoTarget : ScriptableObject
		{
			public int count = 7;
		}

		// LogAssert 需要 log scope——headless 反射 runner 没有时跳过（既有模式）
		private static void ExpectWarning(Regex pattern)
		{
			try { LogAssert.Expect(LogType.Warning, pattern); }
			catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
		}

		private static string ParamsJson(string code) =>
			"{\"code\":\"" + code.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"}";

		[Test]
		public void RawReflectionWriteToPersistentAsset_HintSurfacesInResponse()
		{
			// 资产由 C# 侧创建（Unity 的 CreateInstance(string) 对测试嵌套类名查找不可靠），
			// 脚本经 findType + LoadAssetAtPath 拿引用后裸写
			var so = ScriptableObject.CreateInstance<Nu148SoTarget>();
			AssetDatabase.CreateAsset(so, "Assets/nu148_probe.asset");
			try
			{
				// DebugUtils 对序列化字段的裸写本身有一条 Console 警告（既有），交互式
				// runner 需要 Expect 掉
				ExpectWarning(new Regex(@"Raw write to serialized field 'count'"));
				var result = UnityUse.ScriptExecutor.ScriptCommands.ExecuteCode(ParamsJson(
					"var so = AssetDatabase.LoadAssetAtPath(\"Assets/nu148_probe.asset\", findType(\"Nu148SoTarget\"));\n" +
					"DebugUtils.SetFieldValue(so, \"count\", 41);\n" +
					"return so.count;"));

				Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
				Assert.AreEqual(41, result.data?.return_value);
				var hint = result.llm_hints.FirstOrDefault(h => h.code == "PERSISTENT_WRITE_NOT_DIRTIED");
				Assert.IsNotNull(hint, "持久资产的裸反射写必须在响应内披露（SaveAssets 会静默跳过）");
				StringAssert.Contains("nu148_probe", hint!.message, "点名被写的资产对象");
				StringAssert.Contains("SaveAssets", hint.message);
				StringAssert.Contains("SetDirty", hint.suggestion);
				StringAssert.Contains("PropUtils", hint.suggestion);
			}
			finally { AssetDatabase.DeleteAsset("Assets/nu148_probe.asset"); }
		}

		[Test]
		public void PropUtilsWriteToPersistentAsset_NoHint()
		{
			// 正路通道（SerializedObject.ApplyModifiedProperties 自动标脏）不触发披露
			var so = ScriptableObject.CreateInstance<Nu148SoTarget>();
			AssetDatabase.CreateAsset(so, "Assets/nu148_probe2.asset");
			try
			{
				var result = UnityUse.ScriptExecutor.ScriptCommands.ExecuteCode(ParamsJson(
					"var so = AssetDatabase.LoadAssetAtPath(\"Assets/nu148_probe2.asset\", findType(\"Nu148SoTarget\"));\n" +
					"PropUtils.SetProperties(so, \"count\", 5);\n" +
					"return so.count;"));

				Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
				Assert.AreEqual(5, result.data?.return_value);
				Assert.IsNull(result.llm_hints.FirstOrDefault(h => h.code == "PERSISTENT_WRITE_NOT_DIRTIED"),
					"标脏通道的写入不是披露对象");
			}
			finally { AssetDatabase.DeleteAsset("Assets/nu148_probe2.asset"); }
		}

		[Test]
		public void SceneObjectReflectionWrite_NoHint()
		{
			// 场景对象不入列：它们走场景 dirty 语义（另有 play_session_only 披露面）
			var result = UnityUse.ScriptExecutor.ScriptCommands.ExecuteCode(ParamsJson(
				"var go = new GameObject(\"nu148_scene\");\n" +
				"go.name = \"nu148_renamed\";\n" +
				"var n = go.name;\n" +
				"UnityEngine.Object.DestroyImmediate(go);\n" +
				"return n;"));

			Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
			Assert.AreEqual("nu148_renamed", result.data?.return_value);
			Assert.IsNull(result.llm_hints.FirstOrDefault(h => h.code == "PERSISTENT_WRITE_NOT_DIRTIED"),
				"场景对象（非持久）的反射写不是披露对象");
		}
	}
}
#endif
