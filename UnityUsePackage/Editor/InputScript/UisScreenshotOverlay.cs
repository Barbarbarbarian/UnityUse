#nullable enable
using UnityEngine;
using UnityEngine.UI;

namespace UnityUse.InputScript.Editor
{
    /// <summary>
    /// 截图标注 overlay（UISInputScript.md §9.3）：ScreenSpaceOverlay 画布，
    /// 随截图帧渲染、拍完即拆（不污染视觉断言截图）。
    ///
    /// 标注是载荷不是装饰：**只有带坐标标签的网格才解决 grounding 约定问题**——
    /// 图像自身携带坐标系（每条网格线的数值 + 左下角 (0,0) 原点显式标记）；
    /// --at 十字线是校验环（预测坐标 → 渲染标记 → 目视确认）。
    /// </summary>
    public static class UisScreenshotOverlay
    {
        /// <summary>构建 overlay 画布；返回根 GO（用完 DestroyImmediate）。</summary>
        public static GameObject Build(int gridStep, Vector2? crossAt, int width, int height)
        {
            var root = new GameObject("UisGridOverlay", typeof(Canvas));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32767;                    // 盖在一切 UI 之上
            root.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;

            var lineColor = new Color(1f, 0.4f, 0.1f, 0.55f);
            var labelColor = new Color(1f, 0.5f, 0.2f, 0.95f);

            // 网格线 + 标签（标签贴左边/上边成标尺）
            for (var x = 0; x <= width; x += gridStep)
            {
                var vertical = x > 0;                        // x=0 的线就是原点标记，加粗
                MakeLine(root.transform, vertical,
                    new Vector2(x, 0), new Vector2(x, height),
                    vertical ? lineColor : new Color(0.2f, 1f, 0.4f, 0.9f),
                    vertical ? 1f : 2f);
                if (x > 0) MakeLabel(root.transform, $"x={x}", new Vector2(x + 2, height - 18), labelColor, 12);
            }
            for (var y = 0; y <= height; y += gridStep)
            {
                var horizontal = y > 0;
                MakeLine(root.transform, false,
                    new Vector2(0, y), new Vector2(width, y),
                    horizontal ? lineColor : new Color(0.2f, 1f, 0.4f, 0.9f),
                    horizontal ? 1f : 2f);
                if (y > 0) MakeLabel(root.transform, $"y={y}", new Vector2(2, y + 2), labelColor, 12);
            }

            // 原点显式标记——图像携带坐标系约定的关键一笔
            MakeLabel(root.transform, "(0,0)", new Vector2(4, 4), new Color(0.2f, 1f, 0.4f, 1f), 14);

            // 十字线校验环（--at）
            if (crossAt.HasValue)
            {
                var c = crossAt.Value;
                MakeLine(root.transform, true, new Vector2(c.x, c.y - 14), new Vector2(c.x, c.y + 14), new Color(0.3f, 0.6f, 1f, 1f), 2f);
                MakeLine(root.transform, false, new Vector2(c.x - 14, c.y), new Vector2(c.x + 14, c.y), new Color(0.3f, 0.6f, 1f, 1f), 2f);
                MakeLabel(root.transform, $"({c.x:F0},{c.y:F0})", c + new Vector2(6, 6), new Color(0.3f, 0.6f, 1f, 1f), 13);
            }

            return root;
        }

        private static void MakeLine(Transform parent, bool vertical, Vector2 from, Vector2 to, Color color, float thickness)
        {
            var go = new GameObject("line", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color;
            go.GetComponent<Image>().raycastTarget = false;
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0, 0);
            rt.anchoredPosition = from;
            rt.sizeDelta = vertical
                ? new Vector2(thickness, to.y - from.y)
                : new Vector2(to.x - from.x, thickness);
        }

        private static void MakeLabel(Transform parent, string text, Vector2 pos, Color color, int size)
        {
            var go = new GameObject("label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.raycastTarget = false;
            t.alignment = TextAnchor.LowerLeft;
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0, 0);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(220, size + 6);
        }
    }
}
