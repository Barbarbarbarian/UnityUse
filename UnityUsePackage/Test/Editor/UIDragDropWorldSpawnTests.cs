#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityUse.Runtime.TestFixtures;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UIDragDrop 拖出 UI → 世界生成测试：出界生成同色 Sphere、跟随指针、松手落位。
    /// 需要 Camera.main 做屏幕→世界投影（场景已有主相机时 Ignore，避免用错相机）；
    /// 编辑模式 UI 射线不可命中（Graphic.OnEnable 不触发）→ IsOverUI 恒 false，
    /// 恰好让生成路径可测（同 ClickUi 编辑模式射线降级的既知边界）。
    /// </summary>
    [TestFixture]
    public class UIDragDropWorldSpawnTests
    {
        private GameObject _canvasGo = null!;
        private GameObject _esGo = null!;
        private GameObject _slot = null!;

        [SetUp]
        public void SetUp()
        {
            if (Camera.main != null)
                Assert.Ignore("scene already has a MainCamera; spawn projection test requires a controlled camera");

            _canvasGo = new GameObject("SpawnCanvas", typeof(Canvas), typeof(GraphicRaycaster));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _esGo = new GameObject("SpawnES", typeof(EventSystem), typeof(StandaloneInputModule));

            _slot = new GameObject("DragSlot", typeof(RectTransform), typeof(Image),
                typeof(CanvasGroup), typeof(UIDragDrop));
            _slot.transform.SetParent(_canvasGo.transform, false);
            var rt = (RectTransform)_slot.transform;
            rt.sizeDelta = new Vector2(80, 80);
            _slot.GetComponent<Image>().color = new Color(0.9f, 0.2f, 0.2f, 1f);

            var camGo = new GameObject("SpawnCam", typeof(Camera));
            camGo.transform.position = new Vector3(0, 0, -10f);
            camGo.tag = "MainCamera";
            camGo.hideFlags = HideFlags.HideAndDontSave;

            _canvasGo.hideFlags = HideFlags.HideAndDontSave;
            _esGo.hideFlags = HideFlags.HideAndDontSave;
            _slot.hideFlags = HideFlags.HideAndDontSave;
            Canvas.ForceUpdateCanvases();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in Object.FindObjectsOfType<GameObject>())
                if (go.name.StartsWith("UisSpawn_"))
                    Object.DestroyImmediate(go);
            Object.DestroyImmediate(_slot);
            Object.DestroyImmediate(_canvasGo);
            Object.DestroyImmediate(_esGo);
        }

        private static PointerEventData Ped(Vector2 screenPos, Vector2 delta)
        {
            return new PointerEventData(EventSystem.current)
            {
                position = screenPos,
                delta = delta
            };
        }

        [Test]
        public void DragOutsideUI_SpawnsColoredSphere_FollowsPointer_DropsOnRelease()
        {
            var drag = _slot.GetComponent<UIDragDrop>();
            var group = _slot.GetComponent<CanvasGroup>();

            ExecuteEvents.Execute(_slot, Ped(new Vector2(200, 200), new Vector2(5, 0)),
                ExecuteEvents.beginDragHandler);
            Assert.AreEqual(0.6f, group.alpha, 0.01f, "拖拽中半透明");

            // 第一次拖拽事件（指针在 UI 外）：出界 → 隐藏 Slot + 生成
            ExecuteEvents.Execute(_slot, Ped(new Vector2(100, 100), new Vector2(5, 0)),
                ExecuteEvents.dragHandler);
            var spawned = GameObject.Find("UisSpawn_DragSlot_1");
            Assert.IsNotNull(spawned, "拖出 UI 后应在指针世界位置生成 Sphere");
            Assert.AreEqual(1, drag.WorldSpawns);
            Assert.AreEqual(0f, group.alpha, 0.01f, "物品离开 UI：Slot 隐藏");
            Assert.IsFalse(group.blocksRaycasts, "隐藏的 Slot 不再阻挡射线");

            var renderer = spawned!.GetComponent<Renderer>();
            // 读 sharedMaterial：编辑模式读 .material getter 会实例化泄漏副本并刷
            // "Instantiating material" 警告（fixture 的 setter 已把着色的材质赋给它）
            Assert.AreEqual(0.9f, renderer.sharedMaterial.color.r, 0.05f, "生成物应继承 Slot 颜色（红）");

            // 第二次拖拽事件（指针移动）：跟随
            var before = spawned.transform.position;
            ExecuteEvents.Execute(_slot, Ped(new Vector2(500, 300), new Vector2(30, 10)),
                ExecuteEvents.dragHandler);
            Assert.AreNotEqual(before, spawned.transform.position, "跟随指针移动");

            // 松手：落位（不再跟随），物体保留，Slot 保持隐藏（物品留在了世界里）
            ExecuteEvents.Execute(_slot, Ped(new Vector2(500, 300), Vector2.zero),
                ExecuteEvents.endDragHandler);
            Assert.AreEqual(1, drag.DropCount);
            Assert.AreEqual(1, drag.WorldSpawns, "一次拖拽只生成一个");
            Assert.IsNotNull(GameObject.Find("UisSpawn_DragSlot_1"), "松手后物体保留在场景中");
            Assert.AreEqual(0f, group.alpha, 0.01f, "拖出后 Slot 保持隐藏");

            // 再次拖拽开始：Slot 恢复可见（重新拿起）
            ExecuteEvents.Execute(_slot, Ped(new Vector2(500, 300), Vector2.zero),
                ExecuteEvents.beginDragHandler);
            Assert.AreEqual(0.6f, group.alpha, 0.01f, "下次拖拽开始时恢复可见");
            Assert.IsTrue(group.blocksRaycasts, "恢复射线阻挡");
        }

        [Test]
        public void Spawn_SnapsToGroundSurface()
        {
            // 俯视相机 + 地面 Plane：生成物应贴合命中面（y ≈ 半径 0.5），而非悬空
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.hideFlags = HideFlags.HideAndDontSave;
            var cam = Camera.main!;
            cam.transform.position = new Vector3(0, 5, 0);
            cam.transform.rotation = Quaternion.Euler(90, 0, 0);

            try
            {
                var drag = _slot.GetComponent<UIDragDrop>();
                var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

                ExecuteEvents.Execute(_slot, Ped(center, Vector2.zero), ExecuteEvents.beginDragHandler);
                ExecuteEvents.Execute(_slot, Ped(center, Vector2.zero), ExecuteEvents.dragHandler);

                var spawned = GameObject.Find("UisSpawn_DragSlot_1");
                Assert.IsNotNull(spawned, "应生成");
                Assert.AreEqual(0.5f, spawned.transform.position.y, 0.15f,
                    "生成物应贴合地面（球心抬起半个半径）");
            }
            finally
            {
                Object.DestroyImmediate(ground);
                cam.transform.position = new Vector3(0, 0, -10f);
                cam.transform.rotation = Quaternion.identity;
            }
        }

        [Test]
        public void DragInsideUI_NoSpawn()
        {
            // 编辑模式 UI 射线无法命中（Graphic 未注册）→ IsOverUI 恒 false，
            // 无法在本环境构造"仍在 UI 内"的射线命中；此用例由 Play 模式狗食覆盖。
            Assert.Ignore("edit-mode raycast cannot hit UI; inside-UI no-spawn verified via play-mode dogfood");
        }
    }
}
#endif
