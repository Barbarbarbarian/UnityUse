using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// Hierarchy 窗口右键菜单：复制物体场景路径
    /// </summary>
    public static class HierarchyContextMenu
    {
        [MenuItem("GameObject/Copy Scene Path (UnityUse)", false, -10)]
        private static void CopyScenePath()
        {
            var go = Selection.activeGameObject;
            if (go == null) return;

            var path = ScenePathUtil.GetPath(go).TrimStart('/');
            GUIUtility.systemCopyBuffer = path;
            Debug.Log($"[UnityUse] Copied scene path: {path}");
        }

        [MenuItem("GameObject/Copy Scene Path (UnityUse)", true)]
        private static bool ValidateCopyScenePath()
        {
            return Selection.activeGameObject != null;
        }
    }
}
