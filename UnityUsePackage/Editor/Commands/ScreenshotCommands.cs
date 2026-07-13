#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityUse.Runtime.Models;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// 截图命令处理器
    /// </summary>
    public static class ScreenshotCommands
    {
        /// <summary>
        /// 捕捉视图截图
        /// </summary>
        public static ScreenshotResult CaptureScreenshot(string? parametersJson)
        {
            // 解析参数
            string? targetPath = null;
            int? targetInstanceId = null;
            string? outputPath = null;
            var width = 1280;
            var height = 720;
            var view = "scene"; // 默认 Scene View

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonConvert.DeserializeObject<ScreenshotParams>(parametersJson!);
                if (parsed != null)
                {
                    targetPath = parsed.target_path;
                    targetInstanceId = parsed.target_instance_id;
                    outputPath = parsed.output_path;
                    if (parsed.width > 0) width = parsed.width;
                    if (parsed.height > 0) height = parsed.height;
                    if (!string.IsNullOrEmpty(parsed!.view)) view = parsed.view!.ToLower();
                }
            }

            return CaptureScreenshotInternal(targetPath, targetInstanceId, outputPath, width, height, view);
        }

        private static ScreenshotResult CaptureScreenshotInternal(
            string? targetPath,
            int? targetInstanceId,
            string? outputPath,
            int width,
            int height,
            string view)
        {
            var result = new ScreenshotResult();

            try
            {
                // 确定输出路径
                var filePath = DetermineOutputPath(outputPath, view);

                // 根据视图类型选择截图方式
                if (view == "game")
                {
                    return CaptureGameView(filePath, width, height);
                }
                else
                {
                    return CaptureSceneView(targetPath, targetInstanceId, filePath, width, height);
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
        /// 截取 Game View
        /// </summary>
        private static ScreenshotResult CaptureGameView(string filePath, int width, int height)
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

            // 获取 Game View 的相机
            var camera = Camera.main;
            if (camera == null)
            {
                result.success = false;
                result.error = "No main camera found for Game view.";
                return result;
            }

            // 保存原始状态
            var originalTargetTexture = camera.targetTexture;

            try
            {
                DoCapture(camera, filePath, width, height);
                result.success = true;
                result.file_path = filePath;
            }
            catch (Exception ex)
            {
                result.success = false;
                result.error = $"Game view screenshot failed: {ex.Message}";
            }
            finally
            {
                camera.targetTexture = originalTargetTexture;
            }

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
            string filePath,
            int width,
            int height)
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

                // 调整相机对准目标（传入截图尺寸用于计算正确的宽高比）
                FocusOnTarget(sceneView, targetObject, width, height);

                // 延迟一帧截图，等待相机参数生效
                CaptureSceneWithDelay(sceneView, camera, filePath, width, height);

                result.success = true;
                result.file_path = filePath;
                return result;
            }

            // 无目标物体，直接截图
            return CaptureSceneImmediate(sceneView, camera, filePath, width, height);
        }

        /// <summary>
        /// 延迟截图 Scene View（等待相机更新）
        /// </summary>
        private static void CaptureSceneWithDelay(SceneView sceneView, Camera camera, string filePath, int width, int height)
        {
            // 保存原始相机状态
            var originalOrthographic = camera.orthographic;
            var originalSize = sceneView.size;
            var originalPivot = sceneView.pivot;
            var originalRotation = sceneView.rotation;
            var originalTargetTexture = camera.targetTexture;

            // 延迟到下一帧执行截图
            EditorApplication.delayCall += () =>
            {
                try
                {
                    DoCapture(camera, filePath, width, height);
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
                }
            };
        }

        /// <summary>
        /// 立即截图 Scene View
        /// </summary>
        private static ScreenshotResult CaptureSceneImmediate(SceneView sceneView, Camera camera, string filePath, int width, int height)
        {
            var result = new ScreenshotResult();

            // 保存原始相机状态
            var originalTargetTexture = camera.targetTexture;

            try
            {
                DoCapture(camera, filePath, width, height);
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
        /// 执行截图
        /// </summary>
        private static void DoCapture(Camera camera, string filePath, int width, int height)
        {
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
        private static void FocusOnTarget(SceneView sceneView, GameObject target, int screenshotWidth, int screenshotHeight)
        {
            var rectTransform = target.GetComponent<RectTransform>();
            var spriteRenderer = target.GetComponent<SpriteRenderer>();
            var canvas = target.GetComponentInParent<Canvas>();

            // 检测是否为 2D/UI 物体
            var is2DObject = rectTransform != null || spriteRenderer != null || canvas != null;

            // 计算包围盒
            var bounds = CalculateBounds(target);

            // 使用截图的宽高比（而非 Scene 视图的宽高比）
            var screenshotAspect = (float)screenshotWidth / screenshotHeight;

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
        public int width = 1280;
        public int height = 720;
        public string? view; // "scene" or "game"
    }

    [Serializable]
    public class ScreenshotResult
    {
        public bool success;
        public string? file_path;
        public string? error;
    }

    #endregion
}
