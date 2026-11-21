#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace UnityUse.Runtime.Utils
{
    /// <summary>
    /// Runtime-safe component property printer.
    /// Uses reflection to iterate ALL fields on any Component/ScriptableObject.
    /// </summary>
    internal static class RuntimeComponentPrinter
    {
        private const int MaxProperties = 50;
        private const int MaxStringLength = 200;
        // When a component exposes at least this many fields, put each on its own
        // line for readability; below the threshold keep the compact single-line
        // form (short components like CanvasRenderer would just waste vertical space).
        private const int MultilineFieldThreshold = 3;

        /// <summary>
        /// Get all reflected properties string for a Component.
        /// </summary>
        public static string GetComponentProperties(Component component)
        {
            if (component == null) return string.Empty;

            // 2026-10-09 假字段清理：派生信息不再作为独立"字段"追加——欧拉角是 m_LocalRotation
            // 的字段注记，layout_source 是组件级注记（GetComponentNote → ComponentDetail.note）。
            // 注意：原生 Transform 没有托管字段，反射 walk 产出为空——旋转字段行+注记由这里
            // 手工成对产出（此前 supplementary 的 rotation_euler 是运行时 Transform 的唯一文本）
            var result = GetReflectedFields(component);
            if (component is Transform t)
            {
                var rotationBlock =
                    $"m_LocalRotation: {FormatValue(t.localRotation)}\n  -- euler: {Vector3ToString(t.localEulerAngles)}";
                result = result.Length > 0 ? result + "\n" + rotationBlock : rotationBlock;
            }
            return result;
        }

        /// <summary>
        /// 组件级注记（不属于任何字段的诊断信息）。RectTransform 的 layout_source；其余 null。
        /// </summary>
        public static string? GetComponentNote(Component component)
        {
            return component switch
            {
                RectTransform rt => $"layout_source: {LayoutSourceAnalyzer.Analyze(rt)}",
                _ => null,
            };
        }

        /// <summary>
        /// Get all reflected properties for a ScriptableObject.
        /// </summary>
        public static string GetScriptableObjectProperties(ScriptableObject so)
        {
            return GetReflectedFields(so);
        }

        #region Reflection Field Iteration

        /// <summary>
        /// Reflect over all instance fields on a UnityEngine.Object.
        /// Fields are joined with ", " when few, or one-per-line when many.
        /// </summary>
        private static string GetReflectedFields(UnityEngine.Object obj)
        {
            // 声明提升到 try 外:catch 里要报告"失败前已收集多少条"作为失败标记
            var entries = new List<string>();
            try
            {
                var type = obj.GetType();
                var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                entries = new List<string>(Math.Min(fields.Length, MaxProperties + 1));
                var total = 0;
                var shown = 0;

                foreach (var field in fields)
                {
                    total++;
                    if (ShouldSkipField(field.Name)) continue;
                    if (shown >= MaxProperties) continue;

                    var value = field.GetValue(obj);
                    var valueStr = FormatValue(value);
                    entries.Add($"{PrettifyFieldName(field.Name)}: {valueStr}");
                    shown++;
                }

                if (shown >= MaxProperties && total > shown)
                {
                    var skipped = total - shown - CountSkipped(fields);
                    if (skipped > 0)
                        entries.Add($"... (+{skipped} more fields)");
                }

                if (entries.Count == 0) return string.Empty;

                var separator = entries.Count >= MultilineFieldThreshold ? "\n" : ", ";
                return string.Join(separator, entries);
            }
            catch (Exception ex)
            {
                // 失败标记：此前返回空串，遍历失败的组件在 get_object 里显示为"没有属性"——
                // 与"真的没有可打印字段"无法区分
                var prefix = entries.Count > 0
                    ? string.Join(", ", entries) + ", "
                    : "";
                return prefix + $"(property traversal failed after {entries.Count} fields: {ex.GetType().Name})";
            }
        }

        private static int CountSkipped(FieldInfo[] fields)
        {
            var count = 0;
            foreach (var f in fields)
                if (ShouldSkipField(f.Name)) count++;
            return count;
        }

        private static bool ShouldSkipField(string name)
        {
            if (name == "m_Script" || name == "script") return true;
            if (name.StartsWith("m_Editor")) return true;
            // Internal reference fields that exist on every component
            if (name == "m_GameObject" || name == "m_Father" ||
                name == "m_Children" || name == "m_LocalEulerAnglesHint")
                return true;
            return false;
        }

        /// <summary>
        /// Prettify a field name for display.
        /// Auto-property backing fields like &lt;Foo&gt;k__BackingField become "Foo".
        /// </summary>
        private static string PrettifyFieldName(string name)
        {
            if (name.StartsWith("<") && name.Contains("k__BackingField"))
            {
                var end = name.IndexOf('>');
                if (end > 1)
                    return name.Substring(1, end - 1);
            }
            return name;
        }

        #endregion

        #region Value Formatting

        private static string FormatValue(object? value)
        {
            if (value == null) return "null";

            return value switch
            {
                bool b => b ? "true" : "false",
                int i => i.ToString(),
                long l => l.ToString(),
                float f => f.ToString("F2"),
                double d => d.ToString("F2"),
                string s => FormatStringValue(s),
                Color c => $"RGBA({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2})",
                Vector2 v2 => $"({v2.x:F2}, {v2.y:F2})",
                Vector3 v3 => $"({v3.x:F2}, {v3.y:F2}, {v3.z:F2})",
                Vector4 v4 => $"({v4.x:F2}, {v4.y:F2}, {v4.z:F2}, {v4.w:F2})",
                Quaternion q => $"({q.x:F2}, {q.y:F2}, {q.z:F2}, {q.w:F2})",
                Rect r => $"({r.x:F0}, {r.y:F0}, {r.width:F0}, {r.height:F0})",
                Bounds b => $"center: ({b.center.x:F1}, {b.center.y:F1}, {b.center.z:F1})",
                UnityEngine.Object obj => obj.name,
                _ => value.ToString() ?? "?"
            };
        }

        private static string FormatStringValue(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            if (s.Length > MaxStringLength)
            {
                var remaining = s.Length - MaxStringLength;
                s = s.Substring(0, MaxStringLength) + $"...(+{remaining} chars)";
            }
            return $"\"{EscapeString(s)}\"";
        }

        #endregion

        #region Helpers

        private static string Vector3ToString(Vector3 v)
        {
            return $"({v.x:F2}, {v.y:F2}, {v.z:F2})";
        }

        private static string EscapeString(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;

            var sb = new StringBuilder();
            foreach (char c in input)
            {
                switch (c)
                {
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        #endregion
    }
}
