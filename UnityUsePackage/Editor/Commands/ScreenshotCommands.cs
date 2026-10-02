#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Models;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// 截图命令处理器
    /// </summary>
    public static class ScreenshotCommands
    {
        private const string KindSceneTargetScreenshot = "screenshot_scene_target";

        // scene+target 截图的执行器登记到 PendingActionQueue（域重载可按 rerun 恢复）。
        // 不能用 EditorApplication.delayCall：窗口失焦时可能不触发（薛定谔 bug，见 SceneCommands）。
        // 用 [InitializeOnLoadMethod] 注册：保证首次 update Tick 前执行器必然就绪。
        [InitializeOnLoadMethod]
        private static void RegisterPendingExecutor()
        {
            PendingActionQueue.RegisterExecutor(KindSceneTargetScreenshot, ExecuteSceneTargetScreenshot);
        }
        /// <summary>
        /// 捕捉视图截图
        /// </summary>
        public static ScreenshotResult CaptureScreenshot(string? parametersJson)
        {
            // 解析参数
            string? targetPath = null;
            int? targetInstanceId = null;
            string? outputPath = null;
            var view = "scene"; // 默认 Scene View
            int? grid = null;
            float? atX = null, atY = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonConvert.DeserializeObject<ScreenshotParams>(parametersJson!);
                if (parsed != null)
                {
                    targetPath = parsed.target_path;
                    targetInstanceId = parsed.target_instance_id;
                    outputPath = parsed.output_path;
                    if (!string.IsNullOrEmpty(parsed!.view))
                    {
                        view = parsed.view!.Trim().ToLower();
                        if (view != "scene" && view != "game")
                        {
                            // 拼错的 view 此前静默回落成 Scene 视图截图:agent 请求游戏画面
                            // 拿到的是编辑器画面,且响应里毫无提示
                            return new ScreenshotResult
                            {
                                success = false,
                                error = $"Invalid view '{parsed.view}': must be 'scene' or 'game'.",
                            };
                        }
                    }
                    grid = parsed.grid;
                    atX = parsed.at_x;
                    atY = parsed.at_y;
                }
            }

            return CaptureScreenshotInternal(targetPath, targetInstanceId, outputPath, view, grid, atX, atY);
        }

        private static ScreenshotResult CaptureScreenshotInternal(
            string? targetPath,
            int? targetInstanceId,
            string? outputPath,
            string view,
            int? grid = null,
            float? atX = null,
            float? atY = null)
        {
            var result = new ScreenshotResult();

            try
            {
                // 确定输出路径
                var filePath = DetermineOutputPath(outputPath, view);

                // 根据视图类型选择截图方式
                if (view == "game")
                {
                    return CaptureGameView(filePath, grid, atX, atY);
                }
                else
                {
                    if (grid.HasValue || atX.HasValue)
                        Debug.LogWarning("[UnityUse] grid/at 标注仅支持 view=game（grounding 标注针对 Game 画面），本次忽略");
                    return CaptureSceneView(targetPath, targetInstanceId, filePath);
                }
            }
            catch (Exception ex)
            {
                result.success = false;
                result.error = $"Screenshot failed: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// 截取 Game View（截真实 Game View 输出，包含 Screen Space - Overlay UI 和多相机合成结果）。
        /// grid/at 标注（UISInputScript.md §9.3）：带坐标标签的网格 + (0,0) 原点标记 + 可选十字线校验环，
        /// 随截图帧渲染、拍完即拆——让视觉 grounding 的坐标约定由图像自身携带。
        /// </summary>
        private static ScreenshotResult CaptureGameView(string filePath, int? grid, float? atX, float? atY)
        {
            var result = new ScreenshotResult();

            // 获取 Game View 窗口
            var gameView = GetGameView();
            if (gameView == null)
            {
                result.success = false;
                result.error = "No Game view found. Please open a Game view window.";
                return result;
            }

            GameObject? overlay = null;
            if (grid.HasValue || (atX.HasValue && atY.HasValue))
            {
                var crossAt = atX.HasValue && atY.HasValue ? new Vector2(atX.Value, atY.Value) : (Vector2?)null;
                overlay = InputScript.Editor.UisScreenshotOverlay.Build(grid ?? 100, crossAt, Screen.width, Screen.height);
                gameView.Repaint();   // 先让 overlay 进入画面，再请求截图
            }

            // ScreenCapture.CaptureScreenshot 在帧末异步写盘，分辨率跟随 Game View 当前大小。
            // 不能用 camera.Render() 手动渲染：Overlay Canvas 不属于任何相机，手动渲染永远拿不到 UI。
            ScreenCapture.CaptureScreenshot(filePath);
            gameView.Repaint();

            if (overlay != null)
            {
                // 拆除：等两轮 editor update（确保截图帧已渲染），不污染后续截图
                var toDestroy = overlay;
                EditorApplication.delayCall += () =>
                {
                    EditorApplication.delayCall += () =>
                    {
                        UnityEngine.Object.DestroyImmediate(toDestroy);
                        gameView.Repaint();
                    };
                };
                result.message = "Screenshot with grid/crosshair overlay (labels + origin marker, bottom-left origin).";
            }
            else
            {
                result.message = "Screenshot is written asynchronously at end of frame; the file may not exist yet — wait a moment before reading it.";
            }

            result.success = true;
            result.file_path = filePath;
            result.screen_size = new[] { Screen.width, Screen.height };
            return result;
        }

        /// <summary>
        /// 获取 Game View 窗口
        /// </summary>
        private static EditorWindow? GetGameView()
        {
            // 通过反射获取 Game View 类型
            var assembly = typeof(EditorWindow).Assembly;
            var gameViewType = assembly.GetTypes().FirstOrDefault(t => t.Name == "GameView");
            if (gameViewType == null) return null;

            // 尝试获取已有的 Game View
            var gameView = EditorWindow.GetWindow(gameViewType, false, null, false);
            return gameView;
        }

        /// <summary>
        /// 截取 Scene View
        /// </summary>
        private static ScreenshotResult CaptureSceneView(
            string? targetPath,
            int? targetInstanceId,
            string filePath)
        {
            var result = new ScreenshotResult();

            // 获取 Scene 视图
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null)
            {
                result.success = false;
                result.error = "No active Scene view. Please open a Scene view window.";
                return result;
            }

            var camera = sceneView.camera;
            if (camera == null)
            {
                result.success = false;
                result.error = "Scene view camera not available.";
                return result;
            }

            // 如果指定了目标物体，需要延迟截图以等待相机更新
            if (!string.IsNullOrEmpty(targetPath) || targetInstanceId.HasValue)
            {
                var targetObject = FindTargetObject(targetPath, targetInstanceId);
                if (targetObject == null)
                {
                    result.success = false;
                    result.error = !string.IsNullOrEmpty(targetPath)
                        ? $"Target object not found at path: {targetPath}"
                        : $"Target object not found with instance_id: {targetInstanceId}";
                    return result;
                }

                // 登记意图：聚焦相机 + 等一帧截图 + 恢复状态，由 PendingActionQueue 执行
                var payload = new SceneTargetPayload
                {
                    file_path = filePath,
                    target_path = targetPath,
                    target_instance_id = targetInstanceId ?? 0,
                };
                PendingActionQueue.Enqueue(KindSceneTargetScreenshot,
                    JsonConvert.SerializeObject(payload), PendingActionQueue.PolicyRerun,
                    "screenshot_scene_target finished");

                result.success = true;
                result.file_path = filePath;
                result.message = "Screenshot is written asynchronously after the camera update; poll " +
                    "get_logs --filter \"screenshot_scene_target finished\" for the terminal state " +
                    "(success carries file_path; failure carries error).";
                return result;
            }

            // 无目标物体，直接截图
            return CaptureSceneImmediate(sceneView, camera, filePath);
        }

        [Serializable]
        private class SceneTargetPayload
        {
            public string file_path = "";
            public string? target_path;
            public int target_instance_id;

            // 域重载重跑支持:首轮聚焦前把用户原始相机状态存进载荷(局部变量活不过重载),
            // 重跑时先还原孤儿聚焦状态再重新走完整流程;has_original 为 false 表示首轮或已还原。
            // 注意:Vector3/Quaternion 不能直接做 JSON 载荷字段——Vector3.normalized 等属性
            // 返回自身类型,反射序列化无限递归(self-referencing loop),必须用 float 分量 DTO
            public bool has_original;
            public bool original_orthographic;
            public float original_size;
            public Vector3Data original_pivot = new();
            public QuaternionData original_rotation = new();
        }

        /// <summary>
        /// scene+target 截图执行器：聚焦目标 → 等一帧（SceneView 相机参数生效）→ 截图 → 恢复状态。
        /// 返回 true 直到续帧截图完成（Complete 在续帧里调用）。
        /// 域重载后按 PolicyRerun 重新入队:载荷里的原始相机状态先把上一轮的孤儿聚焦还原掉,
        /// 再重新聚焦重截——而不是把 SceneView 留在对焦状态 + 轮询方无终态。
        /// </summary>
        private static bool ExecuteSceneTargetScreenshot(PendingActionQueue.PendingIntent intent)
        {
            var payload = JsonConvert.DeserializeObject<SceneTargetPayload>(intent.payloadJson ?? "{}");
            if (payload == null) return false;

            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                // 抛出而非 LogError+return:执行器异常路径会补发 abort marker,
                // 轮询方(get_logs --filter)才能拿到终态而不是无限等
                throw new InvalidOperationException("screenshot_scene_target: no active Scene view.");
            }

            // 域重载重跑:还原上一轮孤儿聚焦的相机状态(重跑本身会重新快照)
            if (payload.has_original)
            {
                try
                {
                    sceneView.orthographic = payload.original_orthographic;
                    sceneView.size = payload.original_size;
                    sceneView.pivot = payload.original_pivot.ToVector3();
                    sceneView.rotation = payload.original_rotation.ToQuaternion();
                    sceneView.Repaint();
                }
                catch { /* 还原尽力而为,不阻断重跑 */ }
                payload.has_original = false;
            }

            var camera = sceneView.camera;
            var target = FindTargetObject(payload.target_path,
                payload.target_instance_id != 0 ? payload.target_instance_id : null);
            if (target == null)
            {
                throw new InvalidOperationException(
                    "screenshot_scene_target: target not found (instance_id 在域重载后会失效，请用路径).");
            }

            // 保存原始相机状态(同时写入载荷,域重载后重跑据此还原)
            var originalOrthographic = camera.orthographic;
            var originalSize = sceneView.size;
            var originalPivot = sceneView.pivot;
            var originalRotation = sceneView.rotation;
            var originalTargetTexture = camera.targetTexture;

            payload.has_original = true;
            payload.original_orthographic = originalOrthographic;
            payload.original_size = originalSize;
            payload.original_pivot = Vector3Data.From(originalPivot);
            payload.original_rotation = QuaternionData.From(originalRotation);
            PendingActionQueue.UpdatePayload(intent.id, JsonConvert.SerializeObject(payload));

            // 调整相机对准目标
            FocusOnTarget(sceneView, target);

            var filePath = payload.file_path;
            // 等一帧让相机参数生效，再截图并恢复状态
            EditorApplication.update += CaptureNextFrame;
            return true;

            void CaptureNextFrame()
            {
                EditorApplication.update -= CaptureNextFrame;
                try
                {
                    DoCapture(camera, filePath);
                    // 终态 marker:stub 先返 success,轮询方靠它确认文件已落盘
                    Debug.Log("[UnityUse] ===== screenshot_scene_target finished: " +
                              $"{JsonConvert.SerializeObject(new { success = true, file_path = filePath })} =====");
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[UnityUse] screenshot_scene_target capture failed: {ex.Message}");
                    Debug.Log("[UnityUse] ===== screenshot_scene_target finished: " +
                              $"{JsonConvert.SerializeObject(new { success = false, error = ex.Message, file_path = filePath })} =====");
                }
                finally
                {
                    // 恢复 Scene 视图状态
                    camera.targetTexture = originalTargetTexture;
                    sceneView.orthographic = originalOrthographic;
                    sceneView.size = originalSize;
                    sceneView.pivot = originalPivot;
                    sceneView.rotation = originalRotation;
                    sceneView.Repaint();
                    PendingActionQueue.Complete(intent.id);
                }
            }
        }

        /// <summary>
        /// 立即截图 Scene View
        /// </summary>
        private static ScreenshotResult CaptureSceneImmediate(SceneView sceneView, Camera camera, string filePath)
        {
            var result = new ScreenshotResult();

            // 保存原始相机状态
            var originalTargetTexture = camera.targetTexture;

            try
            {
                DoCapture(camera, filePath);
                result.success = true;
                result.file_path = filePath;
            }
            catch (Exception ex)
            {
                result.success = false;
                result.error = $"Screenshot failed: {ex.Message}";
            }
            finally
            {
                // 恢复 RenderTexture
                camera.targetTexture = originalTargetTexture;
            }

            return result;
        }

        /// <summary>
        /// 执行截图（分辨率取相机当前像素大小）
        /// </summary>
        private static void DoCapture(Camera camera, string filePath)
        {
            var width = Mathf.Max(camera.pixelWidth, 1);
            var height = Mathf.Max(camera.pixelHeight, 1);

            // 渲染到 RenderTexture
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            try
            {
                camera.targetTexture = rt;
                camera.Render();

                // 读取到 Texture2D
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();

                // 保存为 PNG
                var bytes = tex.EncodeToPNG();
                File.WriteAllBytes(filePath, bytes);

                // 清理 Texture2D
                UnityEngine.Object.DestroyImmediate(tex);
            }
            finally
            {
                // 恢复 RenderTexture 状态
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>
        /// 查找目标物体
        /// </summary>
        private static GameObject? FindTargetObject(string? path, int? instanceId)
        {
            // 优先使用 instance_id
            if (instanceId.HasValue)
            {
                return ScenePathUtil.GetGameObjectById(instanceId.Value);
            }

            // 使用路径查找
            if (!string.IsNullOrEmpty(path))
            {
                return ScenePathUtil.GetGameObject(path!);
            }

            return null;
        }

        /// <summary>
        /// 调整相机对准目标物体
        /// </summary>
        private static void FocusOnTarget(SceneView sceneView, GameObject target)
        {
            var rectTransform = target.GetComponent<RectTransform>();
            var spriteRenderer = target.GetComponent<SpriteRenderer>();
            var canvas = target.GetComponentInParent<Canvas>();

            // 检测是否为 2D/UI 物体
            var is2DObject = rectTransform != null || spriteRenderer != null || canvas != null;

            // 计算包围盒
            var bounds = CalculateBounds(target);

            // 使用 Scene 视图相机的实际宽高比
            var screenshotAspect = sceneView.camera.aspect;

            if (is2DObject)
            {
                // 2D/UI：切换正交模式
                sceneView.orthographic = true;

                // 计算视口大小（使用截图宽高比）
                var orthoSize = CalculateOrthographicSize(bounds, screenshotAspect);
                sceneView.size = orthoSize;

                // 设置相机位置（正交模式下从正前方看）
                sceneView.pivot = bounds.center;
                sceneView.rotation = Quaternion.LookRotation(Vector3.forward);
            }
            else
            {
                // 3D 物体：透视模式
                sceneView.orthographic = false;

                // 计算相机距离：基于包围盒大小和 FOV
                var maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                var fov = sceneView.camera.fieldOfView * Mathf.Deg2Rad;

                // 我们希望物体占视口约 70%，留 30% 边距
                const float fillRatio = 0.9f;
                // distance = (物体大小 / 2) / tan(FOV / 2) / fillRatio
                var distance = (maxExtent / 2f) / Mathf.Tan(fov / 2f) / fillRatio;

                // 设置相机位置和旋转
                sceneView.pivot = bounds.center;
                sceneView.size = distance;
                // 保持当前旋转角度，只改变位置
            }

            // 强制重绘 Scene 视图
            sceneView.Repaint();
        }

        /// <summary>
        /// 计算物体的包围盒
        /// </summary>
        private static Bounds CalculateBounds(GameObject obj)
        {
            // 先尝试使用 Renderer（适用于 3D 物体）
            var renderers = obj.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                var bounds = renderers[0].bounds;
                for (var i = 1; i < renderers.Length; i++)
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
                return bounds;
            }

            // 对于 UI 物体，使用 RectTransform 计算包围盒
            var rectTransforms = obj.GetComponentsInChildren<RectTransform>();
            if (rectTransforms.Length > 0)
            {
                // 使用 Unity 内置方法计算 RectTransform 的本地包围盒
                var localBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(obj.transform);

                // 转换到世界空间（考虑 Canvas 缩放）
                var center = obj.transform.TransformPoint(localBounds.center);
                // size 需要乘以 lossyScale 来得到世界空间尺寸
                var scale = obj.transform.lossyScale;
                var worldSize = new Vector3(
                    localBounds.size.x * scale.x,
                    localBounds.size.y * scale.y,
                    localBounds.size.z * scale.z
                );

                return new Bounds(center, worldSize);
            }

            // 回退：使用 Transform 位置
            return new Bounds(obj.transform.position, Vector3.one);
        }

        /// <summary>
        /// 计算正交视口大小
        /// </summary>
        private static float CalculateOrthographicSize(Bounds bounds, float aspectRatio)
        {
            // orthographicSize 是视口高度的一半
            // 我们希望物体占视口约 70%，留 30% 边距
            const float fillRatio = 0.7f;

            var height = bounds.size.y;
            var width = bounds.size.x;

            // orthographicSize = (物体高度 / 2) / fillRatio
            var sizeBasedOnHeight = (height / 2f) / fillRatio;
            var sizeBasedOnWidth = (width / aspectRatio / 2f) / fillRatio;

            return Mathf.Max(sizeBasedOnHeight, sizeBasedOnWidth);
        }

        /// <summary>
        /// 获取项目 Temp 目录路径（与 Assets 平级）
        /// </summary>
        private static string GetProjectTempPath()
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (string.IsNullOrEmpty(projectRoot))
            {
                // 回退到系统临时目录
                return Application.temporaryCachePath;
            }
            return Path.Combine(projectRoot, "Temp");
        }

        /// <summary>
        /// 确定输出文件路径
        /// </summary>
        private static string DetermineOutputPath(string? outputPath, string view = "scene")
        {
            string directory;
            string fileName;
            var projectTempPath = GetProjectTempPath();

            if (!string.IsNullOrEmpty(outputPath))
            {
                // 如果是绝对路径，直接使用
                if (Path.IsPathRooted(outputPath))
                {
                    directory = Path.GetDirectoryName(outputPath) ?? projectTempPath;
                    fileName = Path.GetFileName(outputPath);
                }
                else
                {
                    // 相对路径，相对于项目根目录
                    var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? projectTempPath;
                    directory = Path.Combine(projectRoot, Path.GetDirectoryName(outputPath) ?? "");
                    fileName = Path.GetFileName(outputPath);
                }

                // 确保目录存在
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
            else
            {
                // 默认使用项目 Temp 目录
                directory = projectTempPath;
                fileName = GenerateTimestampFileName(view);

                // 确保 Temp 目录存在
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }

            // 确保文件名有 .png 扩展名
            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                fileName += ".png";
            }

            return Path.Combine(directory, fileName);
        }

        /// <summary>
        /// 生成时间戳文件名
        /// </summary>
        private static string GenerateTimestampFileName(string view = "scene")
        {
            var prefix = view == "game" ? "game_screenshot" : "scene_screenshot";
            return $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        }
    }

    #region Parameter and Result Classes

    [Serializable]
    public class ScreenshotParams
    {
        public string? target_path;
        public int? target_instance_id;
        public string? output_path;
        public string? view; // "scene" or "game"
        /// <summary>网格标注间距（像素，view=game 专属；默认 100）。</summary>
        public int? grid;
        /// <summary>十字线校验环坐标（屏幕像素，左下原点）。</summary>
        public float? at_x;
        public float? at_y;
    }

    [Serializable]
    public class ScreenshotResult
    {
        public bool success;
        public string? file_path;
        public string? error;
        /// <summary>
        /// 异步截图时的提示信息（文件在帧末才写盘，需稍候再读取）
        /// </summary>
        public string? message;
        /// <summary>截图时 Game View 分辨率 [w,h]（grounding 上下文）。</summary>
        public int[]? screen_size;
    }

    #endregion
}
