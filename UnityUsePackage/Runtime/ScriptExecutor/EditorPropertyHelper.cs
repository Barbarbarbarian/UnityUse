using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 编辑器属性访问辅助类
    /// 在编辑器模式下使用 SerializedObject 访问属性（支持 Undo 和私有字段）
    /// 在运行时回退到反射
    /// </summary>
    internal static class EditorPropertyHelper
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
            // 用 TrySetProperty（非抛出变体）保持"Try"语义；
            // PropUtils.SetProperty 失败时会抛 InvalidOperationException
            return Editor.PropUtils.TrySetProperty(target, propertyName, value);
#else
            return false;
#endif
        }

        /// <summary>
        /// 尝试使用编辑器方式设置数组/列表元素
        /// </summary>
        /// <param name="target">目标 Unity 对象</param>
        /// <param name="fieldName">数组/列表字段名</param>
        /// <param name="index">元素索引</param>
        /// <param name="value">值</param>
        /// <returns>是否成功</returns>
        public static bool TrySetArrayElement(Object target, string fieldName, int index, object value)
        {
#if UNITY_EDITOR
            return Editor.PropUtils.TrySetArrayElement(target, fieldName, index, value);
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
            return Editor.PropUtils.TryGetProperty(target, propertyName, out value);
#else
            value = null;
            return false;
#endif
        }
    }
}
