using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 编辑器属性访问辅助类
    /// 在编辑器模式下使用 SerializedObject 访问属性（支持 Undo 和私有字段）
    /// 在运行时回退到反射
    /// </summary>
    public static class EditorPropertyHelper
    {
        /// <summary>
        /// 尝试使用编辑器方式设置属性值
        /// </summary>
        /// <param name="target">目标对象</param>
        /// <param name="propertyName">属性名</param>
        /// <param name="value">值</param>
        /// <returns>是否成功（如果不在编辑器模式或不支持，返回 false）</returns>
        public static bool TrySetProperty(Object target, string propertyName, object value)
        {
#if UNITY_EDITOR
            return EditorPropUtils.SetProperty(target, propertyName, value);
#else
            return false;
#endif
        }

        /// <summary>
        /// 尝试使用编辑器方式获取属性值
        /// </summary>
        public static bool TryGetProperty(Object target, string propertyName, out object value)
        {
#if UNITY_EDITOR
            value = EditorPropUtils.GetProperty(target, propertyName);
            return value != null;
#else
            value = null;
            return false;
#endif
        }
    }
}

// 编辑器专用实现
#if UNITY_EDITOR
namespace UnityUse.ScriptExecutor
{
    using UnityEditor;

    /// <summary>
    /// 编辑器属性工具实现（仅编辑器模式）
    /// 使用 SerializedObject 访问属性，支持 Undo 和 [SerializeField] 私有字段
    /// </summary>
    internal static class EditorPropUtils
    {
        /// <summary>
        /// 查找序列化属性，自动处理 backing field
        /// </summary>
        private static SerializedProperty FindPropertyAuto(SerializedObject serializedObject, string propertyPath)
        {
            var property = serializedObject.FindProperty(propertyPath);
            if (property != null)
                return property;

            // 尝试 backing field 格式
            var backingFieldName = $"<{propertyPath}>k__BackingField";
            return serializedObject.FindProperty(backingFieldName);
        }

        public static bool SetProperty(Object target, string propertyPath, object value)
        {
            if (target == null || string.IsNullOrEmpty(propertyPath))
                return false;

            try
            {
                using var serializedObject = new SerializedObject(target);
                var property = FindPropertyAuto(serializedObject, propertyPath);

                if (property == null)
                    return false;

                if (!SetPropertyValue(property, value))
                    return false;

                Undo.RecordObject(target, $"Set {propertyPath}");
                serializedObject.ApplyModifiedProperties();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static object GetProperty(Object target, string propertyPath)
        {
            if (target == null || string.IsNullOrEmpty(propertyPath))
                return null;

            try
            {
                using var serializedObject = new SerializedObject(target);
                var property = FindPropertyAuto(serializedObject, propertyPath);
                return property == null ? null : GetPropertyValue(property);
            }
            catch
            {
                return null;
            }
        }

        private static bool SetPropertyValue(SerializedProperty property, object value)
        {
            if (value == null)
            {
                if (property.propertyType == SerializedPropertyType.ObjectReference)
                {
                    property.objectReferenceValue = null;
                    return true;
                }
                return false;
            }

            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    property.intValue = System.Convert.ToInt32(value);
                    return true;

                case SerializedPropertyType.Boolean:
                    property.boolValue = System.Convert.ToBoolean(value);
                    return true;

                case SerializedPropertyType.Float:
                    property.floatValue = System.Convert.ToSingle(value);
                    return true;

                case SerializedPropertyType.String:
                    property.stringValue = value.ToString();
                    return true;

                case SerializedPropertyType.Color:
                    if (value is Color color)
                    {
                        property.colorValue = color;
                        return true;
                    }
                    if (value is string colorStr && ColorUtility.TryParseHtmlString(colorStr, out var parsedColor))
                    {
                        property.colorValue = parsedColor;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.ObjectReference:
                    property.objectReferenceValue = value as Object;
                    return property.objectReferenceValue != null || value == null;

                case SerializedPropertyType.LayerMask:
                    property.intValue = System.Convert.ToInt32(value);
                    return true;

                case SerializedPropertyType.Enum:
                    if (value is int enumInt)
                    {
                        property.enumValueIndex = enumInt;
                        return true;
                    }
                    if (value is string enumName)
                    {
                        var index = System.Array.IndexOf(property.enumNames, enumName);
                        if (index >= 0)
                        {
                            property.enumValueIndex = index;
                            return true;
                        }
                        return false;
                    }
                    property.enumValueIndex = System.Convert.ToInt32(value);
                    return true;

                case SerializedPropertyType.Vector2:
                    if (value is Vector2 v2)
                    {
                        property.vector2Value = v2;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.Vector3:
                    if (value is Vector3 v3)
                    {
                        property.vector3Value = v3;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.Vector4:
                    if (value is Vector4 v4)
                    {
                        property.vector4Value = v4;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.Rect:
                    if (value is Rect rect)
                    {
                        property.rectValue = rect;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.AnimationCurve:
                    if (value is AnimationCurve curve)
                    {
                        property.animationCurveValue = curve;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.Bounds:
                    if (value is Bounds bounds)
                    {
                        property.boundsValue = bounds;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.Quaternion:
                    if (value is Quaternion quat)
                    {
                        property.quaternionValue = quat;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.Vector2Int:
                    if (value is Vector2Int v2Int)
                    {
                        property.vector2IntValue = v2Int;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.Vector3Int:
                    if (value is Vector3Int v3Int)
                    {
                        property.vector3IntValue = v3Int;
                        return true;
                    }
                    return false;

                case SerializedPropertyType.BoundsInt:
                    if (value is BoundsInt boundsInt)
                    {
                        property.boundsIntValue = boundsInt;
                        return true;
                    }
                    return false;

                default:
                    return false;
            }
        }

        private static object GetPropertyValue(SerializedProperty property)
        {
            return property.propertyType switch
            {
                SerializedPropertyType.Integer => property.intValue,
                SerializedPropertyType.Boolean => property.boolValue,
                SerializedPropertyType.Float => property.floatValue,
                SerializedPropertyType.String => property.stringValue,
                SerializedPropertyType.Color => property.colorValue,
                SerializedPropertyType.ObjectReference => property.objectReferenceValue,
                SerializedPropertyType.LayerMask => property.intValue,
                SerializedPropertyType.Enum => property.enumValueIndex,
                SerializedPropertyType.Vector2 => property.vector2Value,
                SerializedPropertyType.Vector3 => property.vector3Value,
                SerializedPropertyType.Vector4 => property.vector4Value,
                SerializedPropertyType.Rect => property.rectValue,
                SerializedPropertyType.AnimationCurve => property.animationCurveValue,
                SerializedPropertyType.Bounds => property.boundsValue,
                SerializedPropertyType.Quaternion => property.quaternionValue,
                SerializedPropertyType.Vector2Int => property.vector2IntValue,
                SerializedPropertyType.Vector3Int => property.vector3IntValue,
                SerializedPropertyType.BoundsInt => property.boundsIntValue,
                _ => null
            };
        }
    }
}
#endif
