#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.Editor;
using UnityUse.Editor.Commands;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-95 的命令级验收：运行期 hint 经 ScriptCommands 汇入 execute_code 的 llm_hints；
    /// 同一场景下 find_objects 工具（层级遍历实现）照常看得到带 HideFlags.DontSave 的对象——
    /// 提示指路的那条替代路径必须真的可用，且既有行为不回归。
    /// </summary>
    [TestFixture]
    public class FindObjectsDontSaveHintEditorTests
    {
        private const string Hidden = "UnityUse.Test.Nu95HiddenProbe";
        private readonly List<GameObject> _created = new();

        [SetUp]
        public void SetUp()
        {
            var hidden = new GameObject("Nu95_Editor_Hidden") { hideFlags = HideFlags.DontSave };
            hidden.AddComponent<Nu95HiddenProbe>();
            _created.Add(hidden);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _created)
            {
                if (go != null) Object.DestroyImmediate(go);
            }
            _created.Clear();
        }

        private static string ParamsJson(string code) =>
            "{\"code\":\"" + code.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";

        [Test]
        public void ExecuteCode_EmptyFind_LandsHintInLlmHints()
        {
            var result = ScriptCommands.ExecuteCode(ParamsJson(
                $"return Object.FindObjectsOfType(typeof({Hidden}), true).Length;"));

            Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
            Assert.AreEqual("0", result.data?.return_value?.ToString(), "Unity 语义不变：DontSave 对象不返回");
            var hint = (result.llm_hints ?? new List<LlmHint>()).FirstOrDefault(h => h.code == "FINDOBJECTS_DONTSAVE_HIDDEN");
            Assert.IsNotNull(hint, "运行期提示应汇入结果的 llm_hints");
            StringAssert.Contains("HideFlags.DontSave", hint!.message);
        }

        [Test]
        public void FindObjectsTool_StillSeesDontSaveObjects()
        {
            var found = SceneCommands.FindObjects("{\"type\":\"Nu95HiddenProbe\",\"include_inactive\":true}");

            Assert.IsTrue(found.count >= 1, "find_objects 走层级遍历，看得到 DontSave 对象");
            Assert.IsTrue(found.results.Any(r => r.name == "Nu95_Editor_Hidden"),
                "结果里应有本测试创建的 DontSave 对象；实际：" + string.Join(", ", found.results.Select(r => r.name)));
        }
    }
}
