#nullable enable
using System;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace UnityUse.Runtime.Utils
{
    /// <summary>
    /// Runtime-safe component property printer.
    /// Uses typed handlers for known Unity components (pure public API),
    /// and reflection for custom MonoBehaviour/ScriptableObject types.
    /// </summary>
    public static class RuntimeComponentPrinter
    {
        private const int MaxProperties = 50;
        private const int MaxStringLength = 200;

        /// <summary>
        /// Get important properties string for a Component.
        /// </summary>
        public static string GetComponentProperties(Component component)
        {
            if (component == null) return string.Empty;

            string? result = component switch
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

            // Fallback: reflect over public instance fields for custom components
            if (result == null)
            {
                result = GetReflectedProperties(component);
            }

            return result ?? string.Empty;
        }

        /// <summary>
        /// Get important properties for a ScriptableObject via reflection.
        /// </summary>
        public static string GetScriptableObjectProperties(ScriptableObject so)
        {
            return GetReflectedFields(so);
        }

        #region Transform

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

        #region Renderer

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

        #region Collider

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

        #region UI

        /// <summary>
        /// Runtime reflection detection of TMP_Text.
        /// </summary>
        private static string? TryGetTMPTextProperties(Component component)
        {
            var type = component.GetType();
            var tmpTextType = Type.GetType("TMPro.TMP_Text, Unity.TextMeshPro");
            if (tmpTextType == null || !tmpTextType.IsAssignableFrom(type))
                return null;

            var sb = new StringBuilder();
            var flags = BindingFlags.Public | BindingFlags.Instance;

            var textProp = tmpTextType.GetProperty("text", flags);
            if (textProp != null)
            {
                var textVal = textProp.GetValue(component)?.ToString() ?? "";
                sb.Append($"text: \"{EscapeString(textVal)}\"");
            }

            var fontSizeProp = tmpTextType.GetProperty("fontSize", flags);
            if (fontSizeProp != null)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append($"font_size: {fontSizeProp.GetValue(component)}");
            }

            var alignmentProp = tmpTextType.GetProperty("alignment", flags);
            if (alignmentProp != null)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append($"alignment: {alignmentProp.GetValue(component)}");
            }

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
            // Check for TMP_Text first
            string? tmpProperties = TryGetTMPTextProperties(graphic);
            if (tmpProperties != null) return tmpProperties;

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

        #region Other Components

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

        #region Reflection Fallback

        /// <summary>
        /// Reflect over public instance fields on a Component to get readable properties.
        /// </summary>
        private static string GetReflectedProperties(Component component)
        {
            return GetReflectedFields(component);
        }

        /// <summary>
        /// Reflect over public instance fields on a UnityEngine.Object.
        /// </summary>
        private static string GetReflectedFields(UnityEngine.Object obj)
        {
            try
            {
                var type = obj.GetType();
                var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var sb = new StringBuilder();
                var count = 0;

                foreach (var field in fields)
                {
                    // Skip Unity internal fields and common noise
                    if (ShouldSkipField(field.Name)) continue;

                    if (count > 0) sb.Append(", ");

                    var value = field.GetValue(obj);
                    var valueStr = FormatValue(value);
                    sb.Append($"{PrettifyFieldName(field.Name)}: {valueStr}");
                    count++;

                    if (count >= MaxProperties)
                    {
                        sb.Append(", ...");
                        break;
                    }
                }

                return sb.Length > 0 ? sb.ToString() : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool ShouldSkipField(string name)
        {
            if (name == "m_Script" || name == "script") return true;
            if (name.StartsWith("m_Editor") || name == "m_Enabled") return true;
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
                s = s.Substring(0, MaxStringLength) + "...";
            return $"\"{EscapeString(s)}\"";
        }

        #endregion

        #region Helpers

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
    }
}
