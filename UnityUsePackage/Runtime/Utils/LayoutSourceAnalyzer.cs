#nullable enable
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace UnityUse.Runtime.Utils
{
    /// <summary>
    /// Analyzes the layout drivers behind a RectTransform's final size.
    ///
    /// Unity's layout system is implicit: the final rect dimensions are the
    /// result of one or more of the following, applied in cascade:
    ///   - manual anchors + sizeDelta (no layout components),
    ///   - a parent LayoutGroup controlling the child axis (childControlWidth/Height),
    ///   - a self ContentSizeFitter (FitMode != Unconstrained),
    ///   - a self LayoutElement that publishes preferred/min/flexible values to its parent.
    ///
    /// DrivenRectTransformTracker is NOT consulted because its records are lost
    /// once the scene finishes deserializing; instead we infer the driver set
    /// from component presence + serialized field values. See DesignDecisions.md.
    ///
    /// Output format (to stay LLM-friendly on long paths):
    ///   0 drivers  → single line:      "rect=(W, H); manual (anchors/sizeDelta)"
    ///   1 driver   → single line:      "rect=(W, H); drivers: <driver>"
    ///   ≥2 drivers → rect on first line, each driver on its own indented line:
    ///       rect=(W, H)
    ///           <driver1>
    ///           <driver2>
    /// </summary>
    internal static class LayoutSourceAnalyzer
    {
        /// <summary>
        /// Returns a human-readable description of what drives this RectTransform's
        /// size. May span multiple lines when more than one driver is present.
        /// Always returns a non-null string (worst case: "manual").
        /// </summary>
        public static string Analyze(RectTransform rt)
        {
            if (rt == null) return "rect=(?, ?); manual";

            try
            {
                var rect = rt.rect;
                var header = $"rect=({rect.width:F0}, {rect.height:F0})";

                var drivers = new List<string>(3);
                AppendParentDriver(rt, drivers);
                AppendSelfContentSizeFitter(rt, drivers);
                AppendSelfLayoutElement(rt, drivers);

                if (drivers.Count == 0)
                    return $"{header}; manual (anchors/sizeDelta)";

                if (drivers.Count == 1)
                    return $"{header}; drivers: {drivers[0]}";

                // ≥2 drivers: put each on its own line so long scene paths don't
                // produce a 200+ char single line that's hard to scan.
                //
                // Each driver line is prefixed with 2 spaces so that, after the
                // caller (CLI/MCP layer) applies its uniform "\n" → "\n    "
                // re-indent, the driver rows (6 spaces) align under the
                // "── layout_source:" label (also 6 spaces after re-indent)
                // rather than the raw 4-space field-body indent.
                var sb = new StringBuilder(header);
                foreach (var d in drivers)
                    sb.Append("\n  ").Append(d);
                return sb.ToString();
            }
            catch
            {
                // Any reflection/Unity API failure must not corrupt the main output.
                return "rect=(?, ?); manual";
            }
        }

        // ── Parent-side driver: the immediate parent, if it's an enabled LayoutGroup ──

        private static void AppendParentDriver(RectTransform rt, List<string> drivers)
        {
            // Unity's LayoutGroups only drive their DIRECT children — they never
            // affect deeper descendants across a non-LayoutGroup intermediate node.
            // So we only inspect the immediate parent.
            //
            // Note: rt.parent returns the parent's Transform component, which is a
            // different instance from any LayoutGroup on that same GameObject, so
            // we must use GetComponent<T>() rather than an `is` pattern match.
            var parent = rt.parent;
            if (parent == null) return;

            var grid = parent.GetComponent<UnityEngine.UI.GridLayoutGroup>();
            if (grid != null && grid.enabled)
            {
                // GridLayoutGroup always controls both child axes regardless of the
                // (hidden) m_ChildControlWidth/Height fields it inherits.
                drivers.Add(
                    $"parent \"{SceneHierarchy.GetPath(parent.gameObject)}\" GridLayoutGroup {{childControlWidth, childControlHeight}}");
                return;
            }

            var hv = parent.GetComponent<UnityEngine.UI.HorizontalOrVerticalLayoutGroup>();
            if (hv != null && hv.enabled && (hv.childControlWidth || hv.childControlHeight))
            {
                // A LayoutGroup with both control flags off only aligns children;
                // it does not drive their size, so we don't report it as a driver.
                var axes = new StringBuilder("{");
                if (hv.childControlWidth) axes.Append("childControlWidth");
                if (hv.childControlWidth && hv.childControlHeight) axes.Append(", ");
                if (hv.childControlHeight) axes.Append("childControlHeight");
                axes.Append('}');

                drivers.Add(
                    $"parent \"{SceneHierarchy.GetPath(parent.gameObject)}\" {hv.GetType().Name} {axes}");
            }
        }

        // ── Self-side drivers ───────────────────────────────────────────────────

        private static void AppendSelfContentSizeFitter(RectTransform rt, List<string> drivers)
        {
            var fitter = rt.GetComponent<UnityEngine.UI.ContentSizeFitter>();
            if (fitter == null || !fitter.enabled) return;

            var parts = new StringBuilder();
            if (fitter.horizontalFit != UnityEngine.UI.ContentSizeFitter.FitMode.Unconstrained)
                parts.Append($"horizontalFit={fitter.horizontalFit}");
            if (fitter.verticalFit != UnityEngine.UI.ContentSizeFitter.FitMode.Unconstrained)
            {
                if (parts.Length > 0) parts.Append(", ");
                parts.Append($"verticalFit={fitter.verticalFit}");
            }

            if (parts.Length > 0)
                drivers.Add($"self ContentSizeFitter {{{parts}}}");
        }

        private static void AppendSelfLayoutElement(RectTransform rt, List<string> drivers)
        {
            var le = rt.GetComponent<UnityEngine.UI.LayoutElement>();
            if (le == null || !le.enabled || le.ignoreLayout) return;

            var parts = new StringBuilder();
            // min/preferred: Unity stores -1 when the inspector checkbox is off,
            // so any value > 0 is an active positive constraint worth surfacing.
            AppendIfPositive(parts, "minWidth", le.minWidth, strictPositive: true);
            AppendIfPositive(parts, "minHeight", le.minHeight, strictPositive: true);
            AppendIfPositive(parts, "preferredWidth", le.preferredWidth, strictPositive: true);
            AppendIfPositive(parts, "preferredHeight", le.preferredHeight, strictPositive: true);
            // flexibleWidth/Height: -1 means "use default"; >=0 is an explicit
            // override (including 0 = "do not expand me"), which is meaningful.
            AppendIfPositive(parts, "flexibleWidth", le.flexibleWidth, strictPositive: false);
            AppendIfPositive(parts, "flexibleHeight", le.flexibleHeight, strictPositive: false);

            if (parts.Length > 0)
                drivers.Add($"self LayoutElement {{{parts}}}");
        }

        private static void AppendIfPositive(StringBuilder sb, string name, float value, bool strictPositive)
        {
            var active = strictPositive ? value > 0f : value >= 0f;
            if (active)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append($"{name}={value:F0}");
            }
        }
    }
}
