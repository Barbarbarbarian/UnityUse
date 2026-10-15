#if UNITY_EDITOR
using System.Linq;
using NUnit.Framework;
using UnityUse.Editor.Commands;
using UnityUse.Runtime.Models;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// get_object 契约扩展测试（2026-09 --json 契约三缺口修复）：
    /// children=true 的导航摘要（ChildrenSummary）与结构化属性条目（property_entries）。
    /// </summary>
    [TestFixture]
    public class GetObjectContractTests
    {
        private GameObject _parent = null!;

        [SetUp]
        public void SetUp()
        {
            _parent = new GameObject("ContractTestParent");
            _parent.AddComponent<BoxCollider>();
            for (var i = 0; i < 3; i++)
            {
                var child = new GameObject($"Child{i}");
                child.transform.SetParent(_parent.transform, false);
                if (i == 1) child.SetActive(false);
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (_parent != null) Object.DestroyImmediate(_parent);
        }

        private static string Params(int instanceId, bool children) =>
            $"{{\"instance_id\": {instanceId}, \"children\": {children.ToString().ToLower()}}}";

        [Test]
        public void ChildrenSummary_TotalItemsAndStubFields()
        {
            var result = SceneCommands.GetObject(Params(_parent.GetInstanceID(), true));

            var info = (GameObjectInfo)result;
            Assert.That(info.children_summary, Is.Not.Null, "children=true 必须填充 children_summary");
            Assert.That(info.children_summary!.total, Is.EqualTo(3));
            Assert.That(info.children_summary.truncated, Is.False);
            Assert.That(info.children_summary.items.Select(i => i.name).ToArray(),
                Is.EqualTo(new[] { "Child0", "Child1", "Child2" }));

            var stub = info.children_summary.items[0];
            Assert.That(stub.id, Is.Not.EqualTo(0), "stub.id 是 InstanceId，用于后续 get_object --id 下钻");
            Assert.That(stub.active, Is.True);
            Assert.That(stub.childCount, Is.EqualTo(0));
            Assert.That(stub.components, Does.Contain("Transform"), "components 含 Transform（不剔除）");

            // inactive 子物体照样列出，active=false
            Assert.That(info.children_summary.items[1].active, Is.False);
        }

        [Test]
        public void ChildrenSummary_NotFilled_ByDefault()
        {
            var result = SceneCommands.GetObject(Params(_parent.GetInstanceID(), false));

            var info = (GameObjectInfo)result;
            Assert.That(info.children_summary, Is.Null, "默认不填充摘要");
            Assert.That(info.children_truncated, Is.True, "默认仍是 childCount + children_truncated 约定");
            Assert.That(info.childCount, Is.EqualTo(3));
        }

        [Test]
        public void ChildrenSummary_WithChildrenFlag_NoTruncationFlag()
        {
            var result = SceneCommands.GetObject(Params(_parent.GetInstanceID(), true));

            var info = (GameObjectInfo)result;
            Assert.That(info.children_truncated, Is.False,
                "children=true 时由 children_summary.truncated 表达截断，不再置 children_truncated");
        }

        [Test]
        public void PropertyEntries_ScalarAndVectorRawValues()
        {
            var result = SceneCommands.GetObject(Params(_parent.GetInstanceID(), false));

            var info = (GameObjectInfo)result;
            var types = string.Join(",", info.componentDetails.Select(d => d.type));
            var box = info.componentDetails.FirstOrDefault(d => d.type == "BoxCollider");
            Assert.That(box, Is.Not.Null, $"BoxCollider detail 不存在，实际组件: {types}");

            var keys = box!.property_entries == null
                ? "<property_entries null>"
                : string.Join(",", box.property_entries.Select(e => e.key));
            Assert.That(box.property_entries, Is.Not.Null.And.Not.Empty, $"entries 为空: {keys}");

            // 2022.3 BoxCollider 的可见序列化字段：m_Material/m_IncludeLayers/m_ExcludeLayers/
            // m_LayerOverridePriority/m_IsTrigger/m_ProvidesContacts/m_Size/m_Center（无 m_Enabled）
            var isTrigger = box.property_entries!.FirstOrDefault(e => e.key == "m_IsTrigger");
            Assert.That(isTrigger, Is.Not.Null, $"m_IsTrigger 不在条目里，实际 keys: {keys}");

            var size = box.property_entries.FirstOrDefault(e => e.key == "m_Size");
            Assert.That(size, Is.Not.Null, $"m_Size 不在条目里，实际 keys: {keys}");

            Assert.That(isTrigger!.value, Is.EqualTo(false), "bool 字段裸值为 bool（默认未勾选 IsTrigger）");
            Assert.That(size!.value, Is.InstanceOf<System.Collections.Generic.List<object>>(),
                "Vector3 字段裸值为 3 元素数组");
            Assert.That(((System.Collections.Generic.List<object>)size.value!).Count, Is.EqualTo(3));
            Assert.That(size.display, Does.Contain("("), "display 保留装饰格式");

            // 文本路径不受影响：properties 拼接串仍然存在
            Assert.That(box.properties, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void PropertyEntries_TruncationMarkerKey()
        {
            // 用一个字段多的内置组件（Camera）验证 _truncated 元条目只在超 50 字段时出现
            var go = new GameObject("ContractTestCamera");
            try
            {
                go.AddComponent<Camera>();
                var entries = ComponentPropertyPrinter.GetComponentPropertyEntries(go.GetComponent<Camera>());
                Assert.That(entries, Is.Not.Empty);
                Assert.That(entries.All(e => !string.IsNullOrEmpty(e.key)), Is.True);
                // Camera 字段较多但未必超 50——只验证 _truncated 出现时值是剩余计数
                var marker = entries.FirstOrDefault(e => e.key == "_truncated");
                if (marker != null)
                    Assert.That((long)marker.value!, Is.GreaterThan(0));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PropertyEntries_RotationEulerNote_FieldAttached()
        {
            // 字段挂载注记（2026-10-09 假字段清理）：欧拉角挂在 m_LocalRotation 条目上，
            // 不再作为 rotation_euler 独立"字段"；其余条目无注记
            var go = new GameObject("ContractTestRotation");
            try
            {
                go.transform.localEulerAngles = new Vector3(30f, 45f, 60f);
                var entries = ComponentPropertyPrinter.GetComponentPropertyEntries(go.transform);

                var rotation = entries.Single(e => e.key == "m_LocalRotation");
                StringAssert.Contains("euler:", rotation.note ?? "", "旋转条目带 euler 注记");
                StringAssert.Contains("30.00", rotation.note!, "局部欧拉值（Inspector 语义）");
                CollectionAssert.DoesNotContain(entries.Select(e => e.key).ToList(), "rotation_euler",
                    "假字段键不再出现在条目列表");
                Assert.IsTrue(entries.Where(e => e.key != "m_LocalRotation").All(e => e.note == null),
                    "注记只挂在旋转字段上");

                // 文本路径：注记行紧邻 m_LocalRotation 行（可发现性核心——此前排在列表末尾）
                var text = ComponentPropertyPrinter.GetComponentProperties(go.transform)!;
                var lines = text.Split('\n').Select(l => l.Trim()).ToList();
                var rotationIdx = lines.FindIndex(l => l.StartsWith("m_LocalRotation:"));
                Assert.GreaterOrEqual(rotationIdx, 0, "文本含 m_LocalRotation 行");
                Assert.Less(rotationIdx, lines.Count - 1, "注记行应存在");
                StringAssert.StartsWith("── euler:", lines[rotationIdx + 1],
                    "注记行必须紧邻宿主字段，── 前缀保持非字段视觉");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // ── Round-3 P3：错键 did-you-mean（未知键静默丢弃后的指路）──

        [Test]
        public void GetObject_WrongKeyPath_SuggestsScenePath()
        {
            // agent 最自然的错键：path——归一化包含命中 scene_path
            var ex = Assert.Throws<System.Exception>(
                () => SceneCommands.GetObject("{\"path\": \"ContractTestParent\"}"));
            StringAssert.Contains("scene_path, instance_id, or asset_path is required", ex.Message);
            StringAssert.Contains("did you mean 'scene_path'", ex.Message);
        }

        [Test]
        public void GetObject_WrongKeyCamelCase_SuggestsSnakeCase()
        {
            // scenePath → 归一化精确命中 scene_path；instanceId → instance_id
            var ex1 = Assert.Throws<System.Exception>(
                () => SceneCommands.GetObject("{\"scenePath\": \"X\"}"));
            StringAssert.Contains("did you mean 'scene_path'", ex1.Message);

            var ex2 = Assert.Throws<System.Exception>(
                () => SceneCommands.GetObject("{\"instanceId\": 123}"));
            StringAssert.Contains("did you mean 'instance_id'", ex2.Message);
        }

        [Test]
        public void GetObject_UnrelatedWrongKey_NoSuggestion()
        {
            // 完全无关的键（foobar 距三个合法键都 >2 且不包含）→ 不硬造提示
            var ex = Assert.Throws<System.Exception>(
                () => SceneCommands.GetObject("{\"foobar\": 1}"));
            StringAssert.Contains("required", ex.Message);
            StringAssert.DoesNotContain("did you mean", ex.Message);
        }

        [Test]
        public void GetObject_LocatorKeyHint_Unit()
        {
            // 归一化三层匹配的单元断言（Editor 侧与 Runtime 侧共用 FuzzyHint.LocatorKeyHint）
            Assert.AreEqual(" — did you mean 'scene_path'?",
                UnityUse.Runtime.Utils.FuzzyHint.LocatorKeyHint("{\"path\": \"Main Camera\"}"));
            Assert.AreEqual(" — did you mean 'asset_path'?",
                UnityUse.Runtime.Utils.FuzzyHint.LocatorKeyHint("{\"assetPath\": \"Assets/X.prefab\"}"));
            Assert.IsNull(UnityUse.Runtime.Utils.FuzzyHint.LocatorKeyHint("{\"name\": \"X\"}"));
        }
    }
}
#endif
