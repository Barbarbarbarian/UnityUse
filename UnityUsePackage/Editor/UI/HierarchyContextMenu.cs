using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Commands;

namespace UnityUse.Editor
{
    /// <summary>
    /// Hierarchy 窗口右键菜单：复制物体场景路径、查找引用
    /// </summary>
    public static class HierarchyContextMenu
    {
        [MenuItem("GameObject/Copy Scene Path (UnityUse)", false, -10)]
        private static void CopyScenePath()
        {
            var go = Selection.activeGameObject;
            if (go == null) return;

            var path = ScenePathUtil.GetPath(go).TrimStart('/');
            var text = $"{path} (InstanceID: {go.GetInstanceID()})";
            GUIUtility.systemCopyBuffer = text;
            Debug.Log($"[UnityUse] Copied: {text}");
        }

        [MenuItem("GameObject/Copy Scene Path (UnityUse)", true)]
        private static bool ValidateCopyScenePath()
        {
            return Selection.activeGameObject != null;
        }

        [MenuItem("GameObject/Find References (UnityUse)", false, -9)]
        private static void FindReferences()
        {
            var go = Selection.activeGameObject;
            if (go == null) return;

            var result = SceneCommands.FindReferences(
                $"{{\"target_instance_id\":{go.GetInstanceID()},\"max_results\":100}}"
            );

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"References to <b>{go.name}</b> ({ScenePathUtil.GetPath(go)}):");
            if (result.references.Count == 0)
            {
                sb.Append("  No references found.");
            }
            else
            {
                foreach (var entry in result.references)
                {
                    sb.AppendLine($"  {entry.component} on {entry.source.path}");
                    sb.AppendLine($"    → {entry.property} ({entry.matched_type})");
                }
                sb.Append($"Found {result.count} reference(s).");
            }
            Debug.Log($"[UnityUse] {sb}");
        }

        [MenuItem("GameObject/Find References (UnityUse)", true)]
        private static bool ValidateFindReferences()
        {
            return Selection.activeGameObject != null;
        }
    }
}
