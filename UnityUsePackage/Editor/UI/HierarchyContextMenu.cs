using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Commands;

namespace UnityUse.Editor
{
    /// <summary>
    /// Hierarchy 窗口右键菜单：复制物体场景路径、查找引用、复制层级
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

        [MenuItem("GameObject/Copy Hierarchy (UnityUse)", false, -9)]
        private static void CopyHierarchy()
        {
            var go = Selection.activeGameObject;
            if (go == null) return;

            var sb = new StringBuilder();
            sb.AppendLine(go.name);
            BuildTree(go.transform, "", 3, sb, new HashSet<Transform>());

            GUIUtility.systemCopyBuffer = sb.ToString().TrimEnd();
            Debug.Log($"[UnityUse] Copied hierarchy of '{go.name}' ({CountNodes(go.transform, 3)} objects)");
        }

        [MenuItem("GameObject/Copy Hierarchy (UnityUse)", true)]
        private static bool ValidateCopyHierarchy()
        {
            return Selection.activeGameObject != null;
        }

        private static void BuildTree(Transform node, string prefix, int depth, StringBuilder sb, HashSet<Transform> visited)
        {
            if (depth <= 0 || node.childCount == 0) return;
            if (!visited.Add(node)) return;

            var children = new List<Transform>();
            foreach (Transform child in node)
                children.Add(child);

            for (int i = 0; i < children.Count; i++)
            {
                var child = children[i];
                var isLast = (i == children.Count - 1);
                var connector = isLast ? "└── " : "├── ";
                var childPrefix = prefix + (isLast ? "    " : "│   ");

                // 组件列表
                var compNames = new List<string>();
                foreach (var comp in child.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    var n = comp.GetType().Name;
                    if (n != "Transform" && n != "RectTransform")
                        compNames.Add(n);
                }
                var compTag = compNames.Count > 0 ? $" [{string.Join(", ", compNames)}]" : "";

                // 状态标注
                var status = child.gameObject.activeSelf ? "" : " (inactive)";
                var idTag = $" (id: {child.gameObject.GetInstanceID()})";

                sb.AppendLine($"{prefix}{connector}{child.name}{idTag}{status}{compTag}");

                BuildTree(child, childPrefix, depth - 1, sb, visited);
            }
        }

        private static int CountNodes(Transform root, int depth)
        {
            int count = 1;
            if (depth > 0)
            {
                foreach (Transform child in root)
                    count += CountNodes(child, depth - 1);
            }
            return count;
        }
