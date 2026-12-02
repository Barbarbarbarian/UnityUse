#if UNITY_EDITOR
namespace UnityUse.Runtime.Utils
{
    /// <summary>
    /// EditorApplication.isFocused 是 Unity 2022.1 新增属性；包最低支持 2021.3（package.json / README 兼容声明），
    /// 2021 下回退到长期存在的 UnityEditorInternal.InternalEditorUtility.isApplicationActive
    ///（原生 IsApplicationActive，同语义：编辑器进程/窗口是否处于前台激活态）。
    /// </summary>
    internal static class EditorFocusCompat
    {
        public static bool IsFocused()
        {
#if UNITY_2022_1_OR_NEWER
            return UnityEditor.EditorApplication.isFocused;
#else
            return UnityEditorInternal.InternalEditorUtility.isApplicationActive;
#endif
        }
    }
}
#endif
