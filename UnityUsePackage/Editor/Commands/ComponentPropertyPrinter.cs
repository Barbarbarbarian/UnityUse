using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityUse.Editor;
using UnityUse.Runtime.Models;
using UnityUse.Runtime.Utils;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// Unity Component 属性打印工具
    /// 使用 SerializedObject 遍历所有序列化字段，对已知类型附加格式化提示。
    /// </summary>
    public static class ComponentPropertyPrinter
    {
        private const int MaxDepth = 3;
        private const int MaxProperties = 50;
        private const int MaxStringLength = 200;
        // When a component exposes at least this many fields, put each on its own
        // line for readability; below the threshold keep the compact single-line
        // form (short components like CanvasRenderer would just waste vertical space).
        private const int MultilineFieldThreshold = 3;

        /// <summary>
        /// 获取 Component 的全部序列化属性字符串。已知类型附加格式化提示。
        /// </summary>
        public static string GetComponentProperties(Component component)
        {
            if (component == null) return null;

            var result = GetSerializedProperties(component);

            // 对已知类型追加补充信息（用独立行与字段列表区分）
            foreach (var extra in GetSupplementaryInfo(component))
            {
                if (string.IsNullOrEmpty(extra)) continue;
                result = (result ?? "") + "\n  ── " + extra;
            }

            return result;
        }

        /// <summary>
        /// 对特定组件类型提供补充格式化信息（不替代序列化字段，仅追加）
        /// </summary>
        private static IEnumerable<string> GetSupplementaryInfo(Component component)
        {
            switch (component)
            {
                case RectTransform rt:
                    yield return $"rotation_euler: {Vector3ToString(rt.rotation.eulerAngles)}";
                    yield return $"layout_source: {LayoutSourceAnalyzer.Analyze(rt)}";
                    break;
                case Transform t:
                    yield return $"rotation_euler: {Vector3ToString(t.rotation.eulerAngles)}";
                    break;
            }
        }

        #region 结构化属性条目（--json 契约：key/value/display）

        /// <summary>结构化 value 中数组元素的数量上限（与文本展示的 5 个预览不同，
        /// 这里给脚本断言用的完整度更高；超出部分 display 侧仍有 ... (N) 标记）。</summary>
        private const int MaxArrayValueElements = 50;

        /// <summary>value 侧字符串的裸值长度上限（防止超长字符串撑爆响应；display 侧沿用 MaxStringLength）。</summary>
        private const int MaxRawStringLength = 500;

        /// <summary>
        /// 遍历组件序列化字段，产出结构化条目（key=字段名，value=裸值，display=装饰文本）。
        /// 与 GetObjectSerializedProperties 同一套遍历/跳过/截断规则；文本路径保持独立实现，
        /// 两者永远 byte-identical 于改动前的文本输出（文本模式零回归）。
        /// </summary>
        public static List<PropertyEntry> GetComponentPropertyEntries(Component component)
        {
            var entries = new List<PropertyEntry>();
            if (component == null) return entries;

            try
            {
                using var serializedObject = new SerializedObject(component);
                var property = serializedObject.GetIterator();
                var total = 0;
                var shown = 0;

                if (property.NextVisible(true))
                {
                    do
                    {
                        if (ShouldSkipProperty(property)) continue;

                        total++;
                        if (shown >= MaxProperties) continue;

                        entries.Add(new PropertyEntry
                        {
                            key = property.name,
                            value = GetSerializedPropertyRawValue(property, 0),
                            display = GetSerializedPropertyValue(property, 0)
                        });
                        shown++;
                    }
                    while (property.NextVisible(false));
                }

                if (total > shown)
                    entries.Add(new PropertyEntry { key = "_truncated", value = total - shown, display = $"+{total - shown} more fields" });
            }
            catch (Exception ex)
            {
                // 序列化遍历失败（非常规组件）：返回已收集的部分，但必须带上失败标记——
                // 此前部分/空结果与"组件本来就没有序列化字段"无法区分
                entries.Add(new PropertyEntry
                {
                    key = "_error",
                    value = ex.GetType().Name,
                    display = $"property traversal failed after {entries.Count} entries ({ex.Message.Split('\n')[0]})"
                });
            }

            // 补充信息（Transform/RectTransform 的 rotation_euler 等）作为条目追加，
            // 与文本模式 "── rotation_euler: ..." 行对应
            switch (component)
            {
                case RectTransform rt:
                    entries.Add(new PropertyEntry
                    {
                        key = "rotation_euler",
                        value = new List<object> { (double)rt.rotation.eulerAngles.x, (double)rt.rotation.eulerAngles.y, (double)rt.rotation.eulerAngles.z },
                        display = Vector3ToString(rt.rotation.eulerAngles)
                    });
                    entries.Add(new PropertyEntry { key = "layout_source", value = null, display = LayoutSourceAnalyzer.Analyze(rt) });
                    break;
                case Transform t:
                    entries.Add(new PropertyEntry
                    {
                        key = "rotation_euler",
                        value = new List<object> { (double)t.rotation.eulerAngles.x, (double)t.rotation.eulerAngles.y, (double)t.rotation.eulerAngles.z },
                        display = Vector3ToString(t.rotation.eulerAngles)
                    });
                    break;
            }

            return entries;
        }

        /// <summary>
        /// 提取序列化属性的裸值（无装饰、无引号）：标量直接返回原生类型，
        /// 数组返回元素裸值列表（上限 MaxArrayValueElements），对象引用返回 InstanceId，
        /// 无法忠实表达的类型返回 null（display 侧有完整信息）。
        /// </summary>
#nullable enable
        private static object? GetSerializedPropertyRawValue(SerializedProperty property, int depth)
        {
            if (depth > MaxDepth)
                return null;

            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.LayerMask:
                    return property.longValue;

                case SerializedPropertyType.Boolean:
                    return property.boolValue;

                case SerializedPropertyType.Float:
                    return (double)property.floatValue;

                case SerializedPropertyType.String:
                    var str = property.stringValue;
                    return str.Length > MaxRawStringLength ? str.Substring(0, MaxRawStringLength) : str;

                case SerializedPropertyType.Color:
                    var c = property.colorValue;
                    return new List<object> { (double)c.r, (double)c.g, (double)c.b, (double)c.a };

                case SerializedPropertyType.ObjectReference:
                    return property.objectReferenceValue == null ? null : property.objectReferenceValue.GetInstanceID();

                case SerializedPropertyType.Enum:
                    // intValue 是枚举底层值；display 侧是枚举名
                    return property.intValue;

                case SerializedPropertyType.Vector2:
                    var v2 = property.vector2Value;
                    return new List<object> { (double)v2.x, (double)v2.y };

                case SerializedPropertyType.Vector3:
                    var v3 = property.vector3Value;
                    return new List<object> { (double)v3.x, (double)v3.y, (double)v3.z };

                case SerializedPropertyType.Vector4:
                    var v4 = property.vector4Value;
                    return new List<object> { (double)v4.x, (double)v4.y, (double)v4.z, (double)v4.w };

                case SerializedPropertyType.Quaternion:
                    var q = property.quaternionValue;
                    return new List<object> { (double)q.x, (double)q.y, (double)q.z, (double)q.w };

                case SerializedPropertyType.Rect:
                    var r = property.rectValue;
                    return new List<object> { (double)r.x, (double)r.y, (double)r.width, (double)r.height };

                case SerializedPropertyType.Vector2Int:
                    var v2i = property.vector2IntValue;
                    return new List<object> { v2i.x, v2i.y };

                case SerializedPropertyType.Vector3Int:
                    var v3i = property.vector3IntValue;
                    return new List<object> { v3i.x, v3i.y, v3i.z };

                case SerializedPropertyType.ArraySize:
                    return property.intValue;

                case SerializedPropertyType.Generic:
                    if (property.isArray)
                    {
                        var size = property.arraySize;
                        var list = new List<object>(Math.Min(size, MaxArrayValueElements));
                        var read = System.Math.Min(size, MaxArrayValueElements);
                        for (var i = 0; i < read; i++)
                            list.Add(GetSerializedPropertyRawValue(property.GetArrayElementAtIndex(i), depth + 1));
                        return list;
                    }
                    return null;

                default:
                    return null;
            }
        }
#nullable restore

        #endregion

        #region 辅助方法

        /// <summary>
        /// 格式化 ObjectReference：场景物体显示场景路径，资产生显示 Assets 相对路径。
        /// </summary>
        private static string FormatObjectReference(UnityEngine.Object obj)
        {
            var assetPath = AssetDatabase.GetAssetPath(obj);
            if (!string.IsNullOrEmpty(assetPath))
            {
                // 资产：显示 Assets 相对路径
                return $"{obj.name} (asset: {assetPath})";
            }

            // 场景物体：显示场景层级路径 + InstanceID（与 HierarchyContextMenu 格式一致）
            if (obj is GameObject go)
            {
                var scenePath = ScenePathUtil.GetPath(go);
                return $"{obj.name} (scene: {scenePath} (InstanceID: {go.GetInstanceID()}))";
            }

            if (obj is Component comp)
            {
                var scenePath = ScenePathUtil.GetPath(comp.gameObject);
                return $"{obj.name} on {comp.gameObject.name} (scene: {scenePath} (InstanceID: {comp.gameObject.GetInstanceID()}))";
            }

            return obj.name;
        }

        /// <summary>
        /// 将 CullingMask/LayerMask 整数转为启用的层名列表
        /// </summary>
        private static string FormatLayerMaskNames(int mask)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 32; i++)
            {
                if ((mask & (1 << i)) != 0)
                {
                    var name = LayerMask.LayerToName(i);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(name);
                }
            }
            return sb.ToString();
        }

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

        #region SerializedObject 通用属性提取

        /// <summary>
        /// 使用 SerializedObject 遍历 UnityEngine.Object 的序列化字段。
        /// 字段数较少时单行紧凑展示，达到阈值后每字段一行以便阅读。
        /// </summary>
        public static string GetObjectSerializedProperties(UnityEngine.Object obj)
        {
            // 声明提升到 try 外:catch 里要报告"失败前已收集多少条"作为失败标记
            var entries = new List<string>(MaxProperties + 1);
            try
            {
                using var serializedObject = new SerializedObject(obj);
                var property = serializedObject.GetIterator();
                var total = 0;
                var shown = 0;
                var truncated = false;

                if (property.NextVisible(true))
                {
                    do
                    {
                        if (ShouldSkipProperty(property))
                            continue;

                        total++;
                        if (shown >= MaxProperties)
                        {
                            truncated = true;
                            continue;
                        }

                        var propName = property.name;
                        var propValue = GetSerializedPropertyValue(property, 0);

                        entries.Add($"{propName}: {propValue}");
                        shown++;
                    }
                    while (property.NextVisible(false));
                }

                if (truncated && total > shown)
                    entries.Add($"... (+{total - shown} more fields)");

                if (entries.Count == 0) return null;

                var separator = entries.Count >= MultilineFieldThreshold ? "\n" : ", ";
                return string.Join(separator, entries);
            }
            catch (Exception ex)
            {
                // 失败标记（与结构化路径同款）：此前返回 null → 上游 ?? string.Empty 变成空串,
                // 遍历失败的组件在 get_object 里显示为"没有任何属性"
                var prefix = entries.Count > 0
                    ? string.Join(", ", entries) + ", "
                    : "";
                return prefix + $"(property traversal failed after {entries.Count} fields: {ex.GetType().Name})";
            }
        }

        /// <summary>
        /// 使用 SerializedObject 遍历组件的序列化字段
        /// </summary>
        private static string GetSerializedProperties(Component component)
            => GetObjectSerializedProperties(component);

        /// <summary>
        /// 判断是否应跳过某个属性
        /// </summary>
        private static bool ShouldSkipProperty(SerializedProperty property)
        {
            var name = property.name;

            if (name == "m_Script" || name == "script")
                return true;

            if (name.StartsWith("m_Editor"))
                return true;

            // 跳过冗余的内置引用字段
            if (name == "m_GameObject" || name == "m_Father" ||
                name == "m_Children" || name == "m_LocalEulerAnglesHint")
                return true;

            return false;
        }

        /// <summary>
        /// 获取序列化属性的字符串值
        /// </summary>
        private static string GetSerializedPropertyValue(SerializedProperty property, int depth)
        {
            if (depth > MaxDepth)
                return "...";

            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    var intVal = property.intValue;
                    // 单层字段（如 m_Layer）→ 附加层名
                    if (property.name.EndsWith("ayer", StringComparison.OrdinalIgnoreCase) &&
                        !property.name.Contains("Mask") && !property.name.Contains("Sorting"))
                    {
                        var layerName = LayerMask.LayerToName(intVal);
                        return string.IsNullOrEmpty(layerName) ? intVal.ToString() : $"{intVal} ({layerName})";
                    }
                    return intVal.ToString();

                case SerializedPropertyType.Boolean:
                    return property.boolValue ? "true" : "false";

                case SerializedPropertyType.Float:
                    return property.floatValue.ToString("F2");

                case SerializedPropertyType.String:
                    var str = property.stringValue;
                    if (string.IsNullOrEmpty(str))
                        return "\"\"";
                    if (str.Length > MaxStringLength)
                    {
                        var remaining = str.Length - MaxStringLength;
                        str = str.Substring(0, MaxStringLength) + $"...(+{remaining} chars)";
                    }
                    return $"\"{EscapeString(str)}\"";

                case SerializedPropertyType.Color:
                    var c = property.colorValue;
                    return $"RGBA({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2})";

                case SerializedPropertyType.ObjectReference:
                    if (property.objectReferenceValue == null)
                        return "null";
                    return FormatObjectReference(property.objectReferenceValue);

                case SerializedPropertyType.LayerMask:
                    var maskVal = property.intValue;
                    var enabledLayers = FormatLayerMaskNames(maskVal);
                    return string.IsNullOrEmpty(enabledLayers) ? maskVal.ToString() : $"{maskVal} ({enabledLayers})";

                case SerializedPropertyType.Enum:
                    return property.enumNames[property.enumValueIndex];

                case SerializedPropertyType.Vector2:
                    var v2 = property.vector2Value;
                    return $"({v2.x:F2}, {v2.y:F2})";

                case SerializedPropertyType.Vector3:
                    var v3 = property.vector3Value;
                    return $"({v3.x:F2}, {v3.y:F2}, {v3.z:F2})";

                case SerializedPropertyType.Vector4:
                    var v4 = property.vector4Value;
                    return $"({v4.x:F2}, {v4.y:F2}, {v4.z:F2}, {v4.w:F2})";

                case SerializedPropertyType.Rect:
                    var r = property.rectValue;
                    return $"({r.x:F0}, {r.y:F0}, {r.width:F0}, {r.height:F0})";

                case SerializedPropertyType.Quaternion:
                    var q = property.quaternionValue;
                    return $"({q.x:F2}, {q.y:F2}, {q.z:F2}, {q.w:F2})";

                case SerializedPropertyType.Bounds:
                    var b = property.boundsValue;
                    return $"center: ({b.center.x:F1}, {b.center.y:F1}, {b.center.z:F1})";

                case SerializedPropertyType.Vector2Int:
                    var v2i = property.vector2IntValue;
                    return $"({v2i.x}, {v2i.y})";

                case SerializedPropertyType.Vector3Int:
                    var v3i = property.vector3IntValue;
                    return $"({v3i.x}, {v3i.y}, {v3i.z})";

                case SerializedPropertyType.ArraySize:
                    return $"[{property.intValue}]";

                case SerializedPropertyType.Generic:
                    if (property.isArray)
                    {
                        var size = property.arraySize;
                        if (size == 0) return "[]";
                        var arrSb = new StringBuilder();
                        arrSb.Append("[");
                        var display = System.Math.Min(size, 5);
                        for (var i = 0; i < display; i++)
                        {
                            if (i > 0) arrSb.Append(", ");
                            arrSb.Append(GetSerializedPropertyValue(
                                property.GetArrayElementAtIndex(i), depth + 1));
                        }
                        if (size > display) arrSb.Append($", ...({size})");
                        arrSb.Append("]");
                        return arrSb.ToString();
                    }
                    if (property.hasChildren)
                    {
                        return $"{{{property.type}}}";
                    }
                    return property.type;

                default:
                    return property.propertyType.ToString();
            }
        }

        #endregion
    }
}
