using System.Collections.Generic;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 核心类型短名称映射
    ///
    /// 定义常用 C# 和 Unity 类型的短名称到完全限定名的映射。
    /// 这些类型可以通过短名称直接使用，无需 using 指令或完全限定名。
    ///
    /// 泛型类型使用 .NET 内部表示法（如 `1 表示一个类型参数）。
    /// </summary>
    internal static class CoreTypeNames
    {
        /// <summary>
        /// 短名称 -> 完全限定名的映射
        /// </summary>
        public static readonly Dictionary<string, string> ShortNameToFullName = new()
        {
            #region C# 内置类型关键字（由 TypeAliases 处理，此处不重复）

            // int -> Int32, float -> Single 等
            // 参见 ReflectionHelper.TypeAliases

            #endregion

            #region C# 常用泛型集合

            // System.Collections (非泛型接口)
            { "IList", "System.Collections.IList" },
            { "ICollection", "System.Collections.ICollection" },
            { "IEnumerable", "System.Collections.IEnumerable" },
            { "IDictionary", "System.Collections.IDictionary" },
            { "IEnumerator", "System.Collections.IEnumerator" },

            // System.Collections.Generic
            { "List", "System.Collections.Generic.List`1" },
            { "Dictionary", "System.Collections.Generic.Dictionary`2" },
            { "HashSet", "System.Collections.Generic.HashSet`1" },
            { "Queue", "System.Collections.Generic.Queue`1" },
            { "Stack", "System.Collections.Generic.Stack`1" },
            { "LinkedList", "System.Collections.Generic.LinkedList`1" },
            { "SortedList", "System.Collections.Generic.SortedList`2" },
            { "SortedDictionary", "System.Collections.Generic.SortedDictionary`2" },
            { "KeyValuePair", "System.Collections.Generic.KeyValuePair`2" },
            { "ListDictionary", "System.Collections.Specialized.ListDictionary" },

            // System.Collections.ObjectModel
            { "ObservableCollection", "System.Collections.ObjectModel.ObservableCollection`1" },
            { "ReadOnlyCollection", "System.Collections.ObjectModel.ReadOnlyCollection`1" },
            { "ReadOnlyDictionary", "System.Collections.ObjectModel.ReadOnlyDictionary`2" },

            // System.Collections.Concurrent
            { "ConcurrentDictionary", "System.Collections.Concurrent.ConcurrentDictionary`2" },
            { "ConcurrentQueue", "System.Collections.Concurrent.ConcurrentQueue`1" },
            { "ConcurrentStack", "System.Collections.Concurrent.ConcurrentStack`1" },
            { "ConcurrentBag", "System.Collections.Concurrent.ConcurrentBag`1" },

            // System.Linq
            { "Lookup", "System.Linq.Lookup`2" },

            #endregion

            #region .NET 基本类型（大写形式，用于泛型参数）

            // 这些是 MapTypeAlias 映射后的目标类型名
            // 注意：Object 映射到 UnityEngine.Object，不在此处
            { "Int32", "System.Int32" },
            { "Single", "System.Single" },
            { "Double", "System.Double" },
            { "Boolean", "System.Boolean" },
            { "String", "System.String" },
            { "Int64", "System.Int64" },
            { "Byte", "System.Byte" },
            { "Int16", "System.Int16" },
            { "Char", "System.Char" },
            { "Decimal", "System.Decimal" },
            { "UInt32", "System.UInt32" },
            { "UInt64", "System.UInt64" },
            { "UInt16", "System.UInt16" },
            { "SByte", "System.SByte" },
            { "Void", "System.Void" },

            #endregion

            #region C# 其他常用类型

            { "Tuple", "System.Tuple" },
            { "ValueTuple", "System.ValueTuple" },
            { "Guid", "System.Guid" },
            { "DateTime", "System.DateTime" },
            { "TimeSpan", "System.TimeSpan" },
            { "StringBuilder", "System.Text.StringBuilder" },
            { "Action", "System.Action" },
            { "Func", "System.Func" },
            { "EventArgs", "System.EventArgs" },
            { "Exception", "System.Exception" },
            // 注意：Math 映射到 UnityEngine.Mathf，而非 System.Math
            // System.Math 是静态类，不能实例化，在 Unity 中 Mathf 更常用
            { "Convert", "System.Convert" },
            { "Array", "System.Array" },
            { "Enum", "System.Enum" },
            { "Nullable", "System.Nullable`1" },
            { "Lazy", "System.Lazy`1" },

            #endregion

            #region Unity 核心类型 - 基础

            { "Object", "UnityEngine.Object" },
            { "Component", "UnityEngine.Component" },
            { "Behaviour", "UnityEngine.Behaviour" },
            { "MonoBehaviour", "UnityEngine.MonoBehaviour" },
            { "ScriptableObject", "UnityEngine.ScriptableObject" },
            { "GameObject", "UnityEngine.GameObject" },
            { "Transform", "UnityEngine.Transform" },

            #endregion

            #region Unity 核心类型 - 数学

            { "Vector2", "UnityEngine.Vector2" },
            { "Vector3", "UnityEngine.Vector3" },
            { "Vector4", "UnityEngine.Vector4" },
            { "Vector2Int", "UnityEngine.Vector2Int" },
            { "Vector3Int", "UnityEngine.Vector3Int" },
            { "Quaternion", "UnityEngine.Quaternion" },
            { "Matrix4x4", "UnityEngine.Matrix4x4" },
            { "Color", "UnityEngine.Color" },
            { "Color32", "UnityEngine.Color32" },
            { "Rect", "UnityEngine.Rect" },
            { "PrimitiveType", "UnityEngine.PrimitiveType" },
            { "RectInt", "UnityEngine.RectInt" },
            { "RectOffset", "UnityEngine.RectOffset" },
            { "Bounds", "UnityEngine.Bounds" },
            { "BoundsInt", "UnityEngine.BoundsInt" },
            { "Ray", "UnityEngine.Ray" },
            { "Ray2D", "UnityEngine.Ray2D" },
            { "RaycastHit", "UnityEngine.RaycastHit" },
            { "RaycastHit2D", "UnityEngine.RaycastHit2D" },
            { "Plane", "UnityEngine.Plane" },
            { "Sphere", "UnityEngine.Sphere" },
            { "Math", "UnityEngine.Mathf" },  // Mathf 的短名也用 Math
            { "Mathf", "UnityEngine.Mathf" },

            #endregion

            #region Unity 核心类型 - 渲染

            { "Renderer", "UnityEngine.Renderer" },
            { "MeshRenderer", "UnityEngine.MeshRenderer" },
            { "SkinnedMeshRenderer", "UnityEngine.SkinnedMeshRenderer" },
            { "MeshFilter", "UnityEngine.MeshFilter" },
            { "Mesh", "UnityEngine.Mesh" },
            { "Material", "UnityEngine.Material" },
            { "MaterialPropertyBlock", "UnityEngine.MaterialPropertyBlock" },
            { "Shader", "UnityEngine.Shader" },
            { "Texture", "UnityEngine.Texture" },
            { "Texture2D", "UnityEngine.Texture2D" },
            { "Texture3D", "UnityEngine.Texture3D" },
            { "RenderTexture", "UnityEngine.RenderTexture" },
            { "Sprite", "UnityEngine.Sprite" },
            { "Light", "UnityEngine.Light" },
            { "Camera", "UnityEngine.Camera" },
            { "Skybox", "UnityEngine.Skybox" },
            { "Gizmos", "UnityEngine.Gizmos" },
            { "Graphics", "UnityEngine.Graphics" },
            { "GL", "UnityEngine.GL" },

            #endregion

            #region Unity 核心类型 - 物理

            { "Rigidbody", "UnityEngine.Rigidbody" },
            { "Rigidbody2D", "UnityEngine.Rigidbody2D" },
            { "Collider", "UnityEngine.Collider" },
            { "Collider2D", "UnityEngine.Collider2D" },
            { "BoxCollider", "UnityEngine.BoxCollider" },
            { "BoxCollider2D", "UnityEngine.BoxCollider2D" },
            { "SphereCollider", "UnityEngine.SphereCollider" },
            { "CapsuleCollider", "UnityEngine.CapsuleCollider" },
            { "MeshCollider", "UnityEngine.MeshCollider" },
            { "CharacterController", "UnityEngine.CharacterController" },
            { "LayerMask", "UnityEngine.LayerMask" },
            { "Physics", "UnityEngine.Physics" },
            { "Physics2D", "UnityEngine.Physics2D" },
            { "Joint", "UnityEngine.Joint" },
            { "SpringJoint", "UnityEngine.SpringJoint" },
            { "HingeJoint", "UnityEngine.HingeJoint" },
            { "FixedJoint", "UnityEngine.FixedJoint" },

            #endregion

            #region Unity 核心类型 - 动画

            { "Animator", "UnityEngine.Animator" },
            { "Animation", "UnityEngine.Animation" },
            { "AnimationClip", "UnityEngine.AnimationClip" },
            { "AnimatorController", "UnityEngine.AnimatorController" },
            { "RuntimeAnimatorController", "UnityEngine.RuntimeAnimatorController" },
            { "Avatar", "UnityEngine.Avatar" },
            { "AvatarMask", "UnityEngine.AvatarMask" },

            #endregion

            #region Unity 核心类型 - 音频

            { "AudioSource", "UnityEngine.AudioSource" },
            { "AudioListener", "UnityEngine.AudioListener" },
            { "AudioClip", "UnityEngine.AudioClip" },
            { "AudioReverbZone", "UnityEngine.AudioReverbZone" },
            { "AudioLowPassFilter", "UnityEngine.AudioLowPassFilter" },
            { "AudioHighPassFilter", "UnityEngine.AudioHighPassFilter" },
            { "AudioReverbFilter", "UnityEngine.AudioReverbFilter" },
            { "AudioEchoFilter", "UnityEngine.AudioEchoFilter" },
            { "AudioDistortionFilter", "UnityEngine.AudioDistortionFilter" },
            { "AudioChorusFilter", "UnityEngine.AudioChorusFilter" },

            #endregion

            #region Unity 核心类型 - 粒子

            { "ParticleSystem", "UnityEngine.ParticleSystem" },
            { "ParticleSystemRenderer", "UnityEngine.ParticleSystemRenderer" },
            { "ParticleEmitter", "UnityEngine.ParticleEmitter" },
            { "ParticleRenderer", "UnityEngine.ParticleRenderer" },
            { "ParticleAnimator", "UnityEngine.ParticleAnimator" },

            #endregion

            #region Unity 核心类型 - UI

            { "Canvas", "UnityEngine.Canvas" },
            { "CanvasGroup", "UnityEngine.CanvasGroup" },
            { "CanvasScaler", "UnityEngine.CanvasScaler" },
            { "RectTransform", "UnityEngine.RectTransform" },
            { "GraphicRaycaster", "UnityEngine.UI.GraphicRaycaster" },
            { "Image", "UnityEngine.UI.Image" },
            { "RawImage", "UnityEngine.UI.RawImage" },
            { "Text", "UnityEngine.UI.Text" },
            { "InputField", "UnityEngine.UI.InputField" },
            { "Button", "UnityEngine.UI.Button" },
            { "Toggle", "UnityEngine.UI.Toggle" },
            { "Slider", "UnityEngine.UI.Slider" },
            { "Scrollbar", "UnityEngine.UI.Scrollbar" },
            { "ScrollRect", "UnityEngine.UI.ScrollRect" },
            { "Dropdown", "UnityEngine.UI.Dropdown" },
            { "GridLayoutGroup", "UnityEngine.UI.GridLayoutGroup" },
            { "HorizontalLayoutGroup", "UnityEngine.UI.HorizontalLayoutGroup" },
            { "VerticalLayoutGroup", "UnityEngine.UI.VerticalLayoutGroup" },
            { "LayoutElement", "UnityEngine.UI.LayoutElement" },
            { "ContentSizeFitter", "UnityEngine.UI.ContentSizeFitter" },
            { "AspectRatioFitter", "UnityEngine.UI.AspectRatioFitter" },
            { "Outline", "UnityEngine.UI.Outline" },
            { "Shadow", "UnityEngine.UI.Shadow" },
            { "Mask", "UnityEngine.UI.Mask" },
            { "RectMask2D", "UnityEngine.UI.RectMask2D" },
            { "Selectable", "UnityEngine.UI.Selectable" },
            { "EventSystem", "UnityEngine.EventSystems.EventSystem" },
            { "EventTrigger", "UnityEngine.EventSystems.EventTrigger" },
            { "PointerEventData", "UnityEngine.EventSystems.PointerEventData" },
            { "BaseEventData", "UnityEngine.EventSystems.BaseEventData" },

            #endregion

            #region Unity 核心类型 - 导航

            { "NavMeshAgent", "UnityEngine.AI.NavMeshAgent" },
            { "NavMeshObstacle", "UnityEngine.AI.NavMeshObstacle" },
            { "OffMeshLink", "UnityEngine.AI.OffMeshLink" },
            { "NavMesh", "UnityEngine.AI.NavMesh" },
            { "NavMeshHit", "UnityEngine.AI.NavMeshHit" },
            { "NavMeshPath", "UnityEngine.AI.NavMeshPath" },

            #endregion

            #region Unity 核心类型 - 场景

            { "Scene", "UnityEngine.SceneManagement.Scene" },
            { "SceneManager", "UnityEngine.SceneManagement.SceneManager" },

            #endregion

            #region Unity 核心类型 - 输入

            { "Input", "UnityEngine.Input" },
            { "Touch", "UnityEngine.Touch" },
            { "KeyCode", "UnityEngine.KeyCode" },

            #endregion

            #region Unity 核心类型 - 资源

            { "Resources", "UnityEngine.Resources" },
            { "AssetBundle", "UnityEngine.AssetBundle" },
            { "AssetBundleRequest", "UnityEngine.AssetBundleRequest" },
            { "PrefabUtility", "UnityEditor.PrefabUtility" },

            #endregion

            #region Unity 核心类型 - 持久化

            { "PlayerPrefs", "UnityEngine.PlayerPrefs" },

            #endregion

            #region Unity 核心类型 - 网络

            { "NetworkIdentity", "UnityEngine.Networking.NetworkIdentity" },
            { "NetworkBehaviour", "UnityEngine.Networking.NetworkBehaviour" },
            { "NetworkManager", "UnityEngine.Networking.NetworkManager" },

            #endregion

            #region Unity 核心类型 - 其他

            { "Debug", "UnityEngine.Debug" },
            { "Application", "UnityEngine.Application" },
            { "Screen", "UnityEngine.Screen" },
            { "Time", "UnityEngine.Time" },
            { "QualitySettings", "UnityEngine.QualitySettings" },
            { "PlayerSettings", "UnityEditor.PlayerSettings" },
            { "EditorGUI", "UnityEditor.EditorGUI" },
            { "EditorGUILayout", "UnityEditor.EditorGUILayout" },
            { "EditorGUIUtility", "UnityEditor.EditorGUIUtility" },
            { "EditorUtility", "UnityEditor.EditorUtility" },
            { "Selection", "UnityEditor.Selection" },
            { "Undo", "UnityEditor.Undo" },
            { "Handles", "UnityEditor.Handles" },
            { "SerializedObject", "UnityEditor.SerializedObject" },
            { "SerializedProperty", "UnityEditor.SerializedProperty" },

            #endregion

            #region TextMeshPro（常用）

            { "TMP_Text", "TMPro.TMP_Text" },
            { "TextMeshPro", "TMPro.TextMeshPro" },
            { "TextMeshProUGUI", "TMPro.TextMeshProUGUI" },
            { "TMP_InputField", "TMPro.TMP_InputField" },
            { "TMP_Dropdown", "TMPro.TMP_Dropdown" },
            { "TMP_FontAsset", "TMPro.TMP_FontAsset" },

            #endregion
        };

        /// <summary>
        /// 检查短名称是否是核心类型
        /// </summary>
        public static bool IsCoreShortName(string shortName)
        {
            return ShortNameToFullName.ContainsKey(shortName);
        }

        /// <summary>
        /// 获取短名称对应的完全限定名
        /// </summary>
        public static bool TryGetFullName(string shortName, out string fullName)
        {
            return ShortNameToFullName.TryGetValue(shortName, out fullName);
        }
    }
}