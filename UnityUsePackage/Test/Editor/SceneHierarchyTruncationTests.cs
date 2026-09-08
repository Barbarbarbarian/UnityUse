#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.Runtime.Utils;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// SceneHierarchy.BuildTree 的 children_truncated 截断标记测试（2026-09 截断可见性契约）：
    /// depth 用尽 → 显式标记；include_inactive 过滤 → 不标记（消费者靠 childCount 与 children 差值区分成因）。
    /// </summary>
    [TestFixture]
    public class SceneHierarchyTruncationTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("TruncTestRoot");
            var child = new GameObject("Child");
            child.transform.SetParent(_root.transform, false);
            var grandchild = new GameObject("Grandchild");
            grandchild.transform.SetParent(child.transform, false);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void DepthZero_RootHasChildren_FlaggedTruncated()
        {
            var info = SceneHierarchy.BuildTree(_root, 0, includeInactive: true, scriptsOnly: false);

            Assert.That(info, Is.Not.Null);
            Assert.That(info.children_truncated, Is.True, "depth=0 不展开子物体，必须显式标记");
            Assert.That(info.children, Is.Null);
            Assert.That(info.childCount, Is.EqualTo(1), "childCount 始终是真实子物体数");
        }

        [Test]
        public void DepthExhaustedAtDeeperLevel_OnlyBoundaryNodesFlagged()
        {
            // depth=1：Child 展开，Grandchild 未展开 → Child 标记，Root 不标记
            var info = SceneHierarchy.BuildTree(_root, 1, includeInactive: true, scriptsOnly: false);

            Assert.That(info.children_truncated, Is.False);
            Assert.That(info.children, Is.Not.Null);
            Assert.That(info.children.Count, Is.EqualTo(1));

            var child = info.children[0];
            Assert.That(child.children_truncated, Is.True, "Child 下还有 Grandchild 未展开");
            Assert.That(child.childCount, Is.EqualTo(1));
        }

        [Test]
        public void FullDepth_NoFlags()
        {
            // -1（不限制）的转换发生在命令层（SceneCommands/RuntimeCommands），
            // BuildTree 只认非负 depth；2 层足以覆盖本测试的三级树
            var info = SceneHierarchy.BuildTree(_root, 2, includeInactive: true, scriptsOnly: false);

            Assert.That(info.children_truncated, Is.False);
            Assert.That(info.children[0].children_truncated, Is.False, "全部展开后任何节点都不应有截断标记");
            Assert.That(info.children[0].children[0].childCount, Is.EqualTo(0));
        }

        [Test]
        public void InactiveChildFiltered_NoTruncationFlag()
        {
            var inactive = new GameObject("InactiveChild");
            inactive.transform.SetParent(_root.transform, false);
            inactive.SetActive(false);

            try
            {
                // depth 足够深但 include_inactive=false：子物体被过滤而非截断 → 不标记
                var info = SceneHierarchy.BuildTree(_root, 5, includeInactive: false, scriptsOnly: false);

                Assert.That(info.children_truncated, Is.False, "过滤不是截断，不应标记");
                Assert.That(info.childCount, Is.EqualTo(2), "childCount 含 inactive");
                Assert.That(info.children, Is.Not.Null);
                Assert.That(info.children.Count, Is.EqualTo(1), "可见子物体只有 Active 的 Child");
            }
            finally
            {
                Object.DestroyImmediate(inactive);
            }
        }

        [Test]
        public void LeafNode_NoFlag()
        {
            var leaf = new GameObject("TruncTestLeaf");
            try
            {
                var info = SceneHierarchy.BuildTree(leaf, 0, includeInactive: true, scriptsOnly: false);
                Assert.That(info.children_truncated, Is.False, "没有子物体的节点不应标记");
                Assert.That(info.childCount, Is.EqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(leaf);
            }
        }
    }
}
#endif
