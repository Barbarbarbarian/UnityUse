using System.Text;
using UnityEngine;
using UnityEngine.UI;

// TextMesh Pro 条件编译
#if TMP_PRESENT
using TMPro;
#endif

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// Unity Component 重要属性打印工具
    /// 用于提取和格式化 Unity 内置 Component 的重要属性
    /// </summary>
    public static class ComponentPropertyPrinter
    {
        /// <summary>
        /// 获取 Component 的重要属性字符串
        /// </summary>
        public static string GetComponentProperties(Component component)
        {
            if (component == null) return null;

#if TMP_PRESENT
            return component switch
            {
                RectTransform rectTransform => GetRectTransformProperties(rectTransform),
                Transform transform => GetTransformProperties(transform),
                MeshRenderer meshRenderer => GetMeshRendererProperties(meshRenderer),
                SkinnedMeshRenderer skinnedMeshRenderer => GetSkinnedMeshRendererProperties(skinnedMeshRenderer),
                Collider collider => GetColliderProperties(collider),
                TMP_Text tmpText => GetTMPTextProperties(tmpText),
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
#else
            return component switch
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
#endif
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

#if TMP_PRESENT
        private static string GetTMPTextProperties(TMP_Text tmpText)
        {
            var sb = new StringBuilder();
            sb.Append($"text: \"{EscapeString(tmpText.text)}\"");
            sb.Append($", font_size: {tmpText.fontSize}");
            sb.Append($", alignment: {tmpText.alignment}");
            sb.Append($", color: {ColorToString(tmpText.color)}");
            return sb.ToString();
        }
#endif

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
    }
}
