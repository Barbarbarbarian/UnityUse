#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityUse.Runtime.TestFixtures;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UIDragDrop 演练场拖拽靶标测试：ExecuteEvents 直喂拖拽事件（dispatch 后端的
    /// 分发路径同款），断言位移与 DropCount——编辑模式即可覆盖，不需要 Play。
    /// </summary>
    [TestFixture]
    public class UIDragDropTests
    {
        private GameObject _slot = null!;

        [SetUp]
        public void SetUp()
        {
            _slot = new GameObject("DragSlot", typeof(RectTransform), typeof(Image),
                typeof(CanvasGroup), typeof(UIDragDrop));
            var rt = (RectTransform)_slot.transform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(80, 80);
            _slot.hideFlags = HideFlags.HideAndDontSave;
        }

        [TearDown]
        public void TearDown()
        {
            // 本 fixture 的拖拽会触发 UIDragDrop 生成世界物体（UisSpawn_ 前缀），一并清理，
            // 否则同名残留会被后续 fixture 的 GameObject.Find 命中（跨 fixture 污染）
            foreach (var go in Object.FindObjectsOfType<GameObject>())
                if (go.name.StartsWith("UisSpawn_"))
                    Object.DestroyImmediate(go);
            Object.DestroyImmediate(_slot);
        }

        private static PointerEventData Ped(Vector2 delta)
        {
            return new PointerEventData(EventSystem.current) { delta = delta, position = delta };
        }

        [Test]
        public void Drag_DeltaMovesRect()
        {
            var before = ((RectTransform)_slot.transform).anchoredPosition;

            ExecuteEvents.Execute(_slot, Ped(new Vector2(30, 10)), ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(_slot, Ped(new Vector2(30, 10)), ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(_slot, Ped(new Vector2(-5, 20)), ExecuteEvents.dragHandler);

            var after = ((RectTransform)_slot.transform).anchoredPosition;
            Assert.AreEqual(before.x + 25f, after.x, 0.5f, "delta.x 累计 (30 + -5)");
            Assert.AreEqual(before.y + 30f, after.y, 0.5f, "delta.y 累计 (10 + 20)");
        }

        [Test]
        public void EndDrag_IncrementsDropCount_AndRestoresAlpha()
        {
            var drag = _slot.GetComponent<UIDragDrop>();
            var group = _slot.GetComponent<CanvasGroup>();

            ExecuteEvents.Execute(_slot, Ped(Vector2.zero), ExecuteEvents.beginDragHandler);
            Assert.AreEqual(0.6f, group.alpha, 0.01f, "拖拽中半透明");

            ExecuteEvents.Execute(_slot, Ped(Vector2.zero), ExecuteEvents.endDragHandler);
            Assert.AreEqual(1, drag.DropCount);
            Assert.AreEqual(1f, group.alpha, 0.01f, "结束后恢复不透明");
        }

        [Test]
        public void BeginDrag_RaisesToTopOfSiblings()
        {
            var sibling = new GameObject("OtherSlot", typeof(RectTransform), typeof(Image));
            sibling.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                _slot.transform.SetParent(sibling.transform, false);
                ExecuteEvents.Execute(_slot, Ped(Vector2.zero), ExecuteEvents.beginDragHandler);
                Assert.AreEqual(sibling.transform.childCount - 1, _slot.transform.GetSiblingIndex(),
                    "被拖物体应置顶（SetAsLastSibling），避免压在其他格子下'看起来消失'");
            }
            finally
            {
                Object.DestroyImmediate(sibling);
            }
        }
    }
}
#endif
