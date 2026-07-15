using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// Unity Component 重要属性打印工具
    /// 用于提取和格式化 Unity 内置 Component 的重要属性
    /// </summary>
    public static class ComponentPropertyPrinter
    {
        // 序列化属性最大深度
        private const int MaxDepth = 3;
        // 单个组件最大属性数量
        private const int MaxProperties = 50;
        // 字符串最大长度
        private const int MaxStringLength = 200;

        /// <summary>
        /// 获取 Component 的全部序列化属性字符串。已知类型用友好名格式化，自定义类型遍历 SerializedObject。
        /// </summary>
        public static string GetComponentProperties(Component component)
        {
            if (component == null) return null;

            var result = FormatTypedProperties(component);

            // 对于自定义组件（无友好名映射），使用 SerializedObject 遍历序列化字段
            if (result == null)
            {
                result = GetSerializedProperties(component);
            }

            return result;
        }

        /// <summary>
        /// 按类型获取组件的序列化属性，用友好名格式化，同时不遗漏任何字段。
        /// 返回 null 表示该类型没有特殊处理，回退到通用遍历。
        /// </summary>
        private static string FormatTypedProperties(Component component)
        {
            using var so = new SerializedObject(component);
            var prop = so.GetIterator();
            if (!prop.NextVisible(true)) return null;

            // 类型 → (序列化字段名 → 友好名) 映射
            var friendlyNames = GetFriendlyNameMap(component);
            if (friendlyNames == null) return null;

            var sb = new StringBuilder();
            var count = 0;

            do
            {
                if (ShouldSkipProperty(prop)) continue;

                if (count > 0) sb.Append(", ");

                var name = friendlyNames.TryGetValue(prop.name, out var friendly)
                    ? friendly : prop.name;

                // 特殊格式化（如 Transform rotation → Euler）
                var value = TryFormatSpecial(component, prop)
                    ?? GetSerializedPropertyValue(prop, 0);

                sb.Append($"{name}: {value}");
                count++;

                if (count >= MaxProperties)
                {
                    sb.Append(", ...");
                    break;
                }
            }
            while (prop.NextVisible(false));

            return sb.Length > 0 ? sb.ToString() : null;
        }

        /// <summary>
        /// 获取组件类型的 序列化名→友好名 映射。返回 null 表示无特殊处理。
        /// </summary>
        private static Dictionary<string, string> GetFriendlyNameMap(Component component)
        {
            return component switch
            {
                Transform => TransformNames,
                RectTransform => RectTransformNames,
                Camera => CameraNames,
                Light => LightNames,
                AudioSource => AudioSourceNames,
                Rigidbody => RigidbodyNames,
                Animator => AnimatorNames,
                MeshRenderer => RendererNames,
                SkinnedMeshRenderer => SkinnedMeshRendererNames,
                Collider => ColliderNames,
                Text => TextNames,
                Graphic => GraphicNames,
                Canvas => CanvasNames,
                _ => null
            };
        }

        /// <summary>
        /// 对特定组件/字段进行特殊格式化，如 Quaternion→Euler。
        /// 返回 null 表示不需要特殊处理，使用常规 GetSerializedPropertyValue。
        /// </summary>
        private static string TryFormatSpecial(Component component, SerializedProperty prop)
        {
            return (component, prop.name) switch
            {
                (Transform, "m_LocalRotation") or
                (RectTransform, "m_LocalRotation") =>
                    Vector3ToString(((Transform)component).rotation.eulerAngles),
                _ => null
            };
        }

        #region 友好名映射表

        private static readonly Dictionary<string, string> TransformNames = new()
        {
            ["m_LocalPosition"] = "position",
            ["m_LocalRotation"] = "rotation",
            ["m_LocalScale"] = "scale",
        };

        private static readonly Dictionary<string, string> RectTransformNames = new()
        {
            ["m_AnchoredPosition"] = "anchored_position",
            ["m_SizeDelta"] = "size_delta",
            ["m_AnchorMin"] = "anchor_min",
            ["m_AnchorMax"] = "anchor_max",
            ["m_Pivot"] = "pivot",
            ["m_LocalPosition"] = "position",
            ["m_LocalRotation"] = "rotation",
            ["m_LocalScale"] = "scale",
        };

        private static readonly Dictionary<string, string> CameraNames = new()
        {
            ["field of view"] = "fov",
            ["near clip plane"] = "near_clip",
            ["far clip plane"] = "far_clip",
            ["clearFlags"] = "clear_flags",
            ["orthographic"] = "orthographic",
            ["orthographic size"] = "ortho_size",
        };

        private static readonly Dictionary<string, string> LightNames = new()
        {
            ["m_Type"] = "type",
            ["m_Color"] = "color",
            ["m_Intensity"] = "intensity",
            ["m_SpotAngle"] = "spot_angle",
            ["m_Range"] = "range",
        };

        private static readonly Dictionary<string, string> AudioSourceNames = new()
        {
            ["m_Volume"] = "volume",
            ["m_Loop"] = "loop",
            ["m_PlayOnAwake"] = "play_on_awake",
            ["m_audioClip"] = "clip",
            ["m_Mute"] = "mute",
            ["m_Pitch"] = "pitch",
        };

        private static readonly Dictionary<string, string> RigidbodyNames = new()
        {
            ["m_Mass"] = "mass",
            ["m_UseGravity"] = "use_gravity",
            ["m_IsKinematic"] = "is_kinematic",
            ["m_Constraints"] = "constraints",
            ["m_Drag"] = "drag",
            ["m_AngularDrag"] = "angular_drag",
        };

        private static readonly Dictionary<string, string> AnimatorNames = new()
        {
            ["m_Enabled"] = "enabled",
            ["m_Controller"] = "controller",
            ["m_ApplyRootMotion"] = "apply_root_motion",
            ["m_CullingMode"] = "culling_mode",
        };

        private static readonly Dictionary<string, string> RendererNames = new()
        {
            ["m_Materials"] = "materials",
            ["m_CastShadows"] = "cast_shadows",
            ["m_ReceiveShadows"] = "receive_shadows",
        };

        private static readonly Dictionary<string, string> SkinnedMeshRendererNames = new()
        {
            ["m_Materials"] = "materials",
            ["m_CastShadows"] = "cast_shadows",
            ["m_ReceiveShadows"] = "receive_shadows",
            ["m_Bones"] = "bones",
        };

        private static readonly Dictionary<string, string> ColliderNames = new()
        {
            ["m_IsTrigger"] = "is_trigger",
            ["m_Material"] = "physic_material",
            ["m_Center"] = "center",
            ["m_Size"] = "size",
            ["m_Radius"] = "radius",
            ["m_Height"] = "height",
            ["m_Direction"] = "direction",
        };

        private static readonly Dictionary<string, string> TextNames = new()
        {
            ["m_Text"] = "text",
            ["m_FontSize"] = "font_size",
            ["m_Alignment"] = "alignment",
            ["m_Color"] = "color",
        };

        private static readonly Dictionary<string, string> GraphicNames = new()
        {
            ["m_Color"] = "color",
            ["m_RaycastTarget"] = "raycast_target",
        };

        private static readonly Dictionary<string, string> CanvasNames = new()
        {
            ["m_RenderMode"] = "render_mode",
            ["m_SortingOrder"] = "sorting_order",
            ["m_SortingLayerID"] = "sorting_layer_id",
        };

        #endregion

        #region 辅助方法

        private static string Vector3ToString(Vector3 v)
        {
            return $"({v.x:F2}, {v.y:F2}, {v.z:F2})";
        }

        private static string Vector2ToString(Vector2 v)
        {
            return $"({v.x:F2}, {v.y:F2})";
        }

        private static string ColorToString(Color c)
        {
            return $"RGBA({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2})";
        }

        private static string BoundsToString(Bounds b)
        {
            return $"center: {Vector3ToString(b.center)}, size: {Vector3ToString(b.size)}";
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
        /// 使用 SerializedObject 遍历 UnityEngine.Object 的序列化字段
        /// </summary>
        public static string GetObjectSerializedProperties(UnityEngine.Object obj)
        {
            try
            {
                using var serializedObject = new SerializedObject(obj);
                var property = serializedObject.GetIterator();
                var sb = new StringBuilder();
                var count = 0;

                // 进入第一个属性
                if (property.NextVisible(true))
                {
                    do
                    {
                        // 跳过 Unity 内部属性（以 m_ 开头）和 script 属性
                        if (ShouldSkipProperty(property))
                            continue;

                        if (count > 0)
                            sb.Append(", ");

                        var propName = property.name;
                        var propValue = GetSerializedPropertyValue(property, 0);

                        sb.Append($"{propName}: {propValue}");
                        count++;

                        if (count >= MaxProperties)
                        {
                            sb.Append(", ...");
                            break;
                        }
                    }
                    while (property.NextVisible(false));
                }

                return sb.Length > 0 ? sb.ToString() : null;
            }
            catch
            {
                return null;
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

            // 跳过 script 引用
            if (name == "m_Script" || name == "script")
                return true;

            // 跳过 Unity 内部属性
            if (name.StartsWith("m_Editor"))
                return true;

            // 跳过冗余的内置引用字段（每个组件都有，出现在所有 SerializedObject 中）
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
                    return property.intValue.ToString();

                case SerializedPropertyType.Boolean:
                    return property.boolValue ? "true" : "false";

                case SerializedPropertyType.Float:
                    return property.floatValue.ToString("F2");

                case SerializedPropertyType.String:
                    var str = property.stringValue;
                    if (string.IsNullOrEmpty(str))
                        return "\"\"";
                    if (str.Length > MaxStringLength)
                        str = str.Substring(0, MaxStringLength) + "...";
                    return $"\"{EscapeString(str)}\"";

                case SerializedPropertyType.Color:
                    var c = property.colorValue;
                    return $"RGBA({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2})";

                case SerializedPropertyType.ObjectReference:
                    if (property.objectReferenceValue == null)
                        return "null";
                    return property.objectReferenceValue.name;

                case SerializedPropertyType.LayerMask:
                    return property.intValue.ToString();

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
                    // 数组 / List<T>
                    if (property.isArray)
                    {
                        var size = property.arraySize;
                        if (size == 0) return "[]";
                        var sb = new StringBuilder();
                        sb.Append("[");
                        var display = System.Math.Min(size, 5);
                        for (var i = 0; i < display; i++)
                        {
                            if (i > 0) sb.Append(", ");
                            sb.Append(GetSerializedPropertyValue(
                                property.GetArrayElementAtIndex(i), depth + 1));
                        }
                        if (size > display) sb.Append($", ...({size})");
                        sb.Append("]");
                        return sb.ToString();
                    }
                    // 其他复杂类型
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
