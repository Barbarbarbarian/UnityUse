#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityUse.Runtime.Models;
using UnityUse.Runtime.Utils;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UiScreenGeom 屏幕几何计算测试（编辑模式）。
    /// 断言原则：只断言与画布驱动状态无关的不变量（子物体尺寸、矩形/中心自洽、
    /// 降级标注），编辑模式下 Canvas 布局是否驱动不作为前置条件。
    /// 坐标约定：屏幕像素，左下原点。
    /// </summary>
    [TestFixture]
    public class UiScreenGeomTests
    {
        private GameObject _canvasGo = null!;
        private GameObject _panelGo = null!;

        [SetUp]
        public void SetUp()
        {
            // 无 CanvasScaler：子物体（居中锚点 + sizeDelta）的世界尺寸精确等于 sizeDelta，
            // 与屏幕分辨率无关，断言确定性最好
            _canvasGo = new GameObject("GeomCanvas", typeof(Canvas));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            _panelGo = new GameObject("GeomPanel", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            _panelGo.transform.SetParent(_canvasGo.transform, false);
            var rt = (RectTransform)_panelGo.transform;
            rt.sizeDelta = new Vector2(200, 100);
            rt.anchoredPosition = Vector2.zero;

            _canvasGo.hideFlags = HideFlags.HideAndDontSave;
            _panelGo.hideFlags = HideFlags.HideAndDontSave;

            Canvas.ForceUpdateCanvases();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_panelGo);
            Object.DestroyImmediate(_canvasGo);
        }

        [Test]
        public void UiRect_SizeExact_CenterSelfConsistent()
        {
            var ok = UiScreenGeom.TryGetUiScreenRect((RectTransform)_panelGo.transform,
                out var rect, out var center, out var error);

            Assert.IsTrue(ok, error);
            // 居中锚点 + sizeDelta(200,100)：世界尺寸精确 200x100，与画布是否驱动无关
            Assert.AreEqual(200f, rect.z, 0.5f, "rect width");
            Assert.AreEqual(100f, rect.w, 0.5f, "rect height");
            // 中心 = 矩形中心（自洽不变量）
            Assert.AreEqual(rect.x + rect.z * 0.5f, center.x, 0.01f);
            Assert.AreEqual(rect.y + rect.w * 0.5f, center.y, 0.01f);
            Assert.Greater(rect.z, 0f);
            Assert.Greater(rect.w, 0f);
        }

        [Test]
        public void Fill_Model_FieldsAndEditModeCaveat()
        {
            var info = new GameObjectInfo();
            UiScreenGeom.FillScreenGeometry(info, _panelGo);

            Assert.IsNotNull(info.screen_pos, "UI 物体应产出 screen_pos");
            Assert.IsNotNull(info.screen_rect, "UI 物体应产出 screen_rect");
            Assert.IsNotNull(info.screen_size, "应产出 screen_size（分辨率上下文）");
            Assert.IsNull(info.screen_camera, "UI 物体不应报相机");

            Assert.AreEqual(2, info.screen_pos!.Length);
            Assert.AreEqual(4, info.screen_rect!.Length);
            // screen_size = Canvas 渲染目标尺寸（2026-10-22：不再用 Screen——编辑模式下
            // Screen 反映聚焦 EditorWindow，与 screen_rect 的坐标系脱钩）
            var canvasRect = _canvasGo.GetComponent<RectTransform>().rect;
            Assert.AreEqual(Mathf.CeilToInt(canvasRect.width), info.screen_size![0], "screen_size = canvas 宽（坐标系一致）");
            Assert.AreEqual(Mathf.CeilToInt(canvasRect.height), info.screen_size[1], "screen_size = canvas 高（坐标系一致）");

            // 编辑模式降级标注（照 raycast_validation 惯例）：布局未驱动，尽力而为
            StringAssert.Contains("edit mode", info.screen_geometry_note ?? "");
        }

        [Test]
        public void Fill_PlainObject_NoGeometryNoNote()
        {
            var plainGo = new GameObject("PlainNode");
            plainGo.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var info = new GameObjectInfo();
                UiScreenGeom.FillScreenGeometry(info, plainGo);

                Assert.IsNull(info.screen_pos, "无 RectTransform/Collider/Renderer 的物体不适用，不出字段");
                Assert.IsNull(info.screen_geometry_note, "不适用 ≠ 失败，不应有告警");
            }
            finally
            {
                Object.DestroyImmediate(plainGo);
            }
        }

        [Test]
        public void World3D_Projection_CenterAndCameraReported()
        {
            // 场景里已有 MainCamera 时本测试的前提被破坏（无法确定用哪台相机投影），跳过
            if (Camera.main != null)
                Assert.Ignore("scene already has a MainCamera; 3D projection test requires a controlled camera");

            var camGo = new GameObject("GeomTestCam", typeof(Camera));
            camGo.transform.position = new Vector3(0, 0, -10f); // 朝 +z 看，无旋转
            camGo.tag = "MainCamera";
            camGo.hideFlags = HideFlags.HideAndDontSave;
            var cam = camGo.GetComponent<Camera>();

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); // 位于原点，尺度 1
            cube.name = "GeomCube";
            cube.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                var info = new GameObjectInfo();
                UiScreenGeom.FillScreenGeometry(info, cube);

                // 立方体对称于相机视轴 → 投影矩形对称于屏幕中心
                // 2026-10-22：投影口径改用 camera.pixelWidth/Height（编辑模式 Screen 不可信）
                Assert.IsNotNull(info.screen_pos, "3D 物体应产出 screen_pos");
                Assert.AreEqual(cam.pixelWidth * 0.5f, info.screen_pos![0], 1f, "3D 投影中心 x");
                Assert.AreEqual(cam.pixelHeight * 0.5f, info.screen_pos[1], 1f, "3D 投影中心 y");
                Assert.AreEqual("GeomTestCam", info.screen_camera, "应报告实际使用的相机");

                // 2026-10-09 可见性批次：3D 同样产出 screen_rect（8 角投影外接矩形，
                // 与 UI 同字段语义 [x,y,w,h]）——此前 TryGetWorldScreenPos 算了被丢弃
                Assert.IsNotNull(info.screen_rect, "3D 物体应产出 screen_rect（bounds 投影外接矩形）");
                Assert.AreEqual(4, info.screen_rect!.Length);
                Assert.Greater(info.screen_rect[2], 0f, "rect 宽非退化");
                Assert.Greater(info.screen_rect[3], 0f, "rect 高非退化");
                // 对称物体：rect 中心 = 屏幕中心
                Assert.AreEqual(cam.pixelWidth * 0.5f, info.screen_rect[0] + info.screen_rect[2] * 0.5f, 2f, "rect 中心 x");
                Assert.AreEqual(cam.pixelHeight * 0.5f, info.screen_rect[1] + info.screen_rect[3] * 0.5f, 2f, "rect 中心 y");
            }
            finally
            {
                Object.DestroyImmediate(cube);
                Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void World3D_GroupNode_AggregatesDescendantRendererBounds()
        {
            // 组节点聚合（2026-10-09 可见性批次）：无自身 Collider/Renderer 的层级组，
            // 聚合后代 Renderer bounds 再走 8 角投影——"整机入画"取景的典型目标
            if (Camera.main != null)
                Assert.Ignore("scene already has a MainCamera; 3D projection test requires a controlled camera");

            var camGo = new GameObject("GeomTestCamG", typeof(Camera));
            camGo.transform.position = new Vector3(0, 0, -10f);
            camGo.tag = "MainCamera";
            camGo.hideFlags = HideFlags.HideAndDontSave;
            var cam = camGo.GetComponent<Camera>();

            var group = new GameObject("GeomGroup");
            group.hideFlags = HideFlags.HideAndDontSave;
            var left = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var right = GameObject.CreatePrimitive(PrimitiveType.Cube);
            left.transform.SetParent(group.transform, false);
            right.transform.SetParent(group.transform, false);
            left.transform.localPosition = new Vector3(-1.5f, 0, 0);
            right.transform.localPosition = new Vector3(1.5f, 0, 0);

            try
            {
                var info = new GameObjectInfo();
                UiScreenGeom.FillScreenGeometry(info, group);

                Assert.IsNotNull(info.screen_rect, "含后代 Renderer 的组节点应产出聚合 rect 而非静默跳过");
                Assert.IsNotNull(info.screen_pos, "组节点应有聚合中心");
                // 两 cube 分居 ±1.5：聚合 rect 比单个 cube（原点尺度 1）宽得多
                Assert.Greater(info.screen_rect![2], cam.pixelWidth * 0.1f,
                    "聚合 rect 应跨越两 cube（宽度显著大于单体）");
                // 对称布局：中心 = 屏幕中心
                Assert.AreEqual(cam.pixelWidth * 0.5f, info.screen_rect[0] + info.screen_rect[2] * 0.5f, 2f);
            }
            finally
            {
                Object.DestroyImmediate(group);
                Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void World3D_BehindCamera_NoteNotSilent()
        {
            if (Camera.main != null)
                Assert.Ignore("scene already has a MainCamera; 3D projection test requires a controlled camera");

            var camGo = new GameObject("GeomTestCamB", typeof(Camera));
            camGo.transform.position = new Vector3(0, 0, -10f);
            camGo.tag = "MainCamera";
            camGo.hideFlags = HideFlags.HideAndDontSave;

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.position = new Vector3(0, 0, -20f); // 在相机背后
            cube.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                var info = new GameObjectInfo();
                UiScreenGeom.FillScreenGeometry(info, cube);

                Assert.IsNull(info.screen_pos, "相机背后不给投影值");
                StringAssert.Contains("behind camera", info.screen_geometry_note ?? "",
                    "相机背后应明确标注而非静默");
            }
            finally
            {
                Object.DestroyImmediate(cube);
                Object.DestroyImmediate(camGo);
            }
        }
    }
}
#endif
