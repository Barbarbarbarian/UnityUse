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
        /// 获取 Component 的重要属性字符串
        /// </summary>
        public static string GetComponentProperties(Component component)
        {
            if (component == null) return null;

            string result = component switch
            {
                RectTransform rectTransform => GetRectTransformProperties(rectTransform),
                Transform transform => GetTransformProperties(transform),
                MeshRenderer meshRenderer => GetMeshRendererProperties(meshRenderer),
                SkinnedMeshRenderer skinnedMeshRenderer => GetSkinnedMeshRendererProperties(skinnedMeshRenderer),
                Collider collider => GetColliderProperties(collider),
                Text text => GetTextProperties(text),
                Graphic graphic => GetGraphicProperties(graphic),
                Camera camera => GetCameraProperties(camera),
                Light light => GetLightProperties(light),
                AudioSource audioSource => GetAudioSourceProperties(audioSource),
                Rigidbody rigidbody => GetRigidbodyProperties(rigidbody),
                Animator animator => GetAnimatorProperties(animator),
                Canvas canvas => GetCanvasProperties(canvas),
                _ => null
            };

            // 对于自定义组件，使用 SerializedObject 遍历序列化字段
            if (result == null)
            {
                result = GetSerializedProperties(component);
            }

            return result;
        }

        #region Transform 相关

        private static string GetTransformProperties(Transform transform)
        {
            var sb = new StringBuilder();
            sb.Append($"position: {Vector3ToString(transform.position)}");
            sb.Append($", rotation: {Vector3ToString(transform.rotation.eulerAngles)}");
            sb.Append($", scale: {Vector3ToString(transform.localScale)}");
            return sb.ToString();
        }

        private static string GetRectTransformProperties(RectTransform rectTransform)
        {
            var sb = new StringBuilder();
            sb.Append($"anchored_position: {Vector2ToString(rectTransform.anchoredPosition)}");
            sb.Append($", pivot: {Vector2ToString(rectTransform.pivot)}");
            sb.Append($", size_delta: {Vector2ToString(rectTransform.sizeDelta)}");
            sb.Append($", anchor_min: {Vector2ToString(rectTransform.anchorMin)}");
            sb.Append($", anchor_max: {Vector2ToString(rectTransform.anchorMax)}");
            return sb.ToString();
        }

        #endregion

        #region Renderer 相关

        private static string GetMeshRendererProperties(MeshRenderer meshRenderer)
        {
            var sb = new StringBuilder();
            sb.Append($"bounds: {BoundsToString(meshRenderer.bounds)}");
            if (meshRenderer.sharedMaterial != null)
            {
                sb.Append($", material: {meshRenderer.sharedMaterial.name}");
            }
            return sb.ToString();
        }

        private static string GetSkinnedMeshRendererProperties(SkinnedMeshRenderer skinnedMeshRenderer)
        {
            var sb = new StringBuilder();
            sb.Append($"bounds: {BoundsToString(skinnedMeshRenderer.bounds)}");
            sb.Append($", bones: {skinnedMeshRenderer.bones?.Length ?? 0}");
            if (skinnedMeshRenderer.sharedMaterial != null)
            {
                sb.Append($", material: {skinnedMeshRenderer.sharedMaterial.name}");
            }
            return sb.ToString();
        }

        #endregion

        #region Collider 相关

        private static string GetColliderProperties(Collider collider)
        {
            var sb = new StringBuilder();
            sb.Append($"bounds: {BoundsToString(collider.bounds)}");
            sb.Append($", is_trigger: {collider.isTrigger}");

            if (collider is BoxCollider boxCollider)
            {
                sb.Append($", center: {Vector3ToString(boxCollider.center)}");
                sb.Append($", size: {Vector3ToString(boxCollider.size)}");
            }
            else if (collider is SphereCollider sphereCollider)
            {
                sb.Append($", center: {Vector3ToString(sphereCollider.center)}");
                sb.Append($", radius: {sphereCollider.radius}");
            }
            else if (collider is CapsuleCollider capsuleCollider)
            {
                sb.Append($", center: {Vector3ToString(capsuleCollider.center)}");
                sb.Append($", radius: {capsuleCollider.radius}");
                sb.Append($", height: {capsuleCollider.height}");
                sb.Append($", direction: {capsuleCollider.direction}");
            }

            return sb.ToString();
        }

        #endregion

        #region UI 相关

        /// <summary>
        /// 运行时反射检测 TMP_Text 并提取属性（不依赖编译期 TMPro 引用）。
        /// 若 TMP 未安装或组件不是 TMP_Text，返回 null。
        /// </summary>
        private static string TryGetTMPTextProperties(Component component)
        {
            var type = component.GetType();
            // 检测是否是 TMP_Text 或其子类（TextMeshProUGUI / TextMeshPro）
            var tmpTextType = Type.GetType("TMPro.TMP_Text, Unity.TextMeshPro");
            if (tmpTextType == null || !tmpTextType.IsAssignableFrom(type))
                return null;

            var sb = new StringBuilder();
            var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;

            // text
            var textProp = tmpTextType.GetProperty("text", flags);
            if (textProp != null)
            {
                var textVal = textProp.GetValue(component)?.ToString() ?? "";
                sb.Append($"text: \"{EscapeString(textVal)}\"");
            }

            // fontSize
            var fontSizeProp = tmpTextType.GetProperty("fontSize", flags);
            if (fontSizeProp != null)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append($"font_size: {fontSizeProp.GetValue(component)}");
            }

            // alignment
            var alignmentProp = tmpTextType.GetProperty("alignment", flags);
            if (alignmentProp != null)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append($"alignment: {alignmentProp.GetValue(component)}");
            }

            // color
            var colorProp = tmpTextType.GetProperty("color", flags);
            if (colorProp != null && colorProp.GetValue(component) is Color color)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append($"color: {ColorToString(color)}");
            }

            return sb.Length > 0 ? sb.ToString() : null;
        }

        private static string GetTextProperties(Text text)
        {
            var sb = new StringBuilder();
            sb.Append($"text: \"{EscapeString(text.text)}\"");
            sb.Append($", font_size: {text.fontSize}");
            sb.Append($", alignment: {text.alignment}");
            sb.Append($", color: {ColorToString(text.color)}");
            return sb.ToString();
        }

        private static string GetGraphicProperties(Graphic graphic)
        {
	        // 先检测是不是 TMP_Text
	        string tmpProperties = TryGetTMPTextProperties(graphic);
	        if (tmpProperties != null) { return tmpProperties; }
	        
            var sb = new StringBuilder();
            sb.Append($"color: {ColorToString(graphic.color)}");
            sb.Append($", raycast_target: {graphic.raycastTarget}");
            return sb.ToString();
        }

        private static string GetCanvasProperties(Canvas canvas)
        {
            var sb = new StringBuilder();
            sb.Append($"render_mode: {canvas.renderMode}");
            sb.Append($", sorting_order: {canvas.sortingOrder}");
            return sb.ToString();
        }

        #endregion

        #region 其他组件

        private static string GetCameraProperties(Camera camera)
        {
            var sb = new StringBuilder();
            sb.Append($"clear_flags: {camera.clearFlags}");
            sb.Append($", field_of_view: {camera.fieldOfView:F1}");
            sb.Append($", near_clip: {camera.nearClipPlane}");
            sb.Append($", far_clip: {camera.farClipPlane}");
            sb.Append($", orthographic: {camera.orthographic}");
            if (camera.orthographic)
            {
                sb.Append($", ortho_size: {camera.orthographicSize}");
            }
            return sb.ToString();
        }

        private static string GetLightProperties(Light light)
        {
            var sb = new StringBuilder();
            sb.Append($"type: {light.type}");
            sb.Append($", color: {ColorToString(light.color)}");
            sb.Append($", intensity: {light.intensity:F2}");
            if (light.type == LightType.Spot)
            {
                sb.Append($", spot_angle: {light.spotAngle}");
            }
            return sb.ToString();
        }

        private static string GetAudioSourceProperties(AudioSource audioSource)
        {
            var sb = new StringBuilder();
            sb.Append($"volume: {audioSource.volume:F2}");
            sb.Append($", loop: {audioSource.loop}");
            sb.Append($", play_on_awake: {audioSource.playOnAwake}");
            if (audioSource.clip != null)
            {
                sb.Append($", clip: {audioSource.clip.name}");
            }
            return sb.ToString();
        }

        private static string GetRigidbodyProperties(Rigidbody rigidbody)
        {
            var sb = new StringBuilder();
            sb.Append($"mass: {rigidbody.mass}");
            sb.Append($", use_gravity: {rigidbody.useGravity}");
            sb.Append($", is_kinematic: {rigidbody.isKinematic}");
            sb.Append($", constraints: {rigidbody.constraints}");
            return sb.ToString();
        }

        private static string GetAnimatorProperties(Animator animator)
        {
            var sb = new StringBuilder();
            sb.Append($"enabled: {animator.enabled}");
            if (animator.runtimeAnimatorController != null)
            {
                sb.Append($", controller: {animator.runtimeAnimatorController.name}");
            }
            return sb.ToString();
        }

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

            // 跳过 Unity 内部属性（以 m_EditorClassIdentifier 等开头）
            if (name.StartsWith("m_Editor") || name.StartsWith("m_Enabled"))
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
