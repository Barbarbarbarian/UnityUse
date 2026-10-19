#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// UcmdBehaviour 参数覆盖值的序列化存活回归(2026-10 域重载审查):
	/// 覆盖值此前只存 [NonSerialized] 字典——进 Play(默认 Reload Domain On)即清零,
	/// Inspector 改的参数从未跨过一次重载。现在随组件序列化(键/JSON 值平行数组),
	/// InitializeExecutor 重建工作字典。
	/// </summary>
	[TestFixture]
	public class UcmdBehaviourOverridePersistenceTests
	{
		private GameObject _go = null!;

		[SetUp]
		public void SetUp()
		{
			_go = new GameObject("OverridePersistenceTarget");
		}

		[TearDown]
		public void TearDown()
		{
			if (_go != null) Object.DestroyImmediate(_go);
		}

		[Test]
		public void OverrideValues_SerializedAcrossDictionaryLoss()
		{
			var behaviour = _go.AddComponent<UcmdInlineBehaviour>();
			// @param 必须是注释行（'// @param name : type'，与 Addons/*.ucmd 同格式）——
			// ParseParamMetadata 遇到首个非注释行即停止；裸 '@param' 行等于没声明，
			// 注入会在 InitializeExecutor 里抛错打 LogError（真实 Test Runner 判失败）
			behaviour.ScriptText =
				"// @name override_probe\n" +
				"// @param count : int = 1\n" +
				"// @param label : string = \"default\"\n" +
				"void Start() { }\n";

			// 模拟 Inspector 修改(编辑态,未初始化)
			behaviour.SetOverrideValue("count", 7);
			behaviour.SetOverrideValue("label", "用户改的");

			// 序列化往返(等价于域重载/场景重载对私有字段的效果)
			var json = JsonUtility.ToJson(behaviour);
			var fresh = _go.AddComponent<UcmdInlineBehaviour>();
			JsonUtility.FromJsonOverwrite(json, fresh);

			// 域重载后工作字典为空:InitializeExecutor 应从序列化数组重建
			fresh.InitializeExecutorForTest();

			var restored = fresh.GetOverrideValues();
			Assert.IsNotNull(restored, "重建后的覆盖字典不应为 null");
			Assert.AreEqual(7, restored.TryGetValue("count", out var c) ? c : null, "int 覆盖值应存活");
			Assert.AreEqual("用户改的", restored.TryGetValue("label", out var l) ? l : null, "string 覆盖值应存活");
		}

		[Test]
		public void OverrideValues_Vector3AndFloat_RoundTrip()
		{
			var behaviour = _go.AddComponent<UcmdInlineBehaviour>();
			behaviour.ScriptText =
				"// @name vec_probe\n" +
				// 覆盖值是字典（Vector3 语义）时声明位应为 vector3——:string 会撞上
				// R3 收紧的 CoerceArgToDeclaredType（dict→string 拒绝，2026-10 整除静默
				// 根因修复的既有行为），初始化被捕获为 Error 日志、真实 TestRunner 判负
				"// @param speed : float = 1.0\n" +
				"// @param dir : vector3 = new Vector3(0, 1, 0)\n" +
				"void Start() { }\n";

			behaviour.SetOverrideValue("speed", 2.5f);
			behaviour.SetOverrideValue("dir", new Dictionary<string, object> { ["x"] = 1.0, ["y"] = 2.0, ["z"] = 3.0 });

			var json = JsonUtility.ToJson(behaviour);
			var fresh = _go.AddComponent<UcmdInlineBehaviour>();
			JsonUtility.FromJsonOverwrite(json, fresh);
			fresh.InitializeExecutorForTest();

			var restored = fresh.GetOverrideValues()!;
			Assert.AreEqual(2.5f, restored.TryGetValue("speed", out var s) ? s : null, "float 覆盖值应存活");
			var dir = restored.TryGetValue("dir", out var d) ? d as Dictionary<string, object> : null;
			Assert.IsNotNull(dir, "字典(Vector3 语义)覆盖值应还原为字典");
			Assert.AreEqual(3, dir!.Count);
		}
	}
}
#endif
