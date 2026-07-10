using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Commands;
using UnityUse.Runtime.Utils;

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

            var path = SceneHierarchy.GetPath(go).TrimStart('/');
            var text = $"{path} (InstanceID: {go.GetInstanceID()})";
            GUIUtility.systemCopyBuffer = text;
            Debug.Log($"[UnityUse] Copied: {text}");
        }

        [MenuItem("GameObject/Copy Scene Path (UnityUse)", true)]
        private static bool ValidateCopyScenePath()
        {
            return Selection.activeGameObject != null;
        }

        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/Depth 1", false, -9)]
        private static void CopyHierarchyDepth1() => CopyHierarchy(1);

        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/Depth 2", false, -9)]
        private static void CopyHierarchyDepth2() => CopyHierarchy(2);

        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/Depth 3", false, -9)]
        private static void CopyHierarchyDepth3() => CopyHierarchy(3);

        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/Depth 5", false, -9)]
        private static void CopyHierarchyDepth5() => CopyHierarchy(5);

        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/All", false, -9)]
        private static void CopyHierarchyAll() => CopyHierarchy(int.MaxValue);

        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/Depth 1", true)]
        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/Depth 2", true)]
        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/Depth 3", true)]
        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/Depth 5", true)]
        [MenuItem("GameObject/Copy Hierarchy (UnityUse)/All", true)]
        private static bool ValidateCopyHierarchy()
        {
            return Selection.activeGameObject != null;
        }

        private static void CopyHierarchy(int depth)
        {
            var go = Selection.activeGameObject;
            if (go == null) return;

            var path = SceneHierarchy.GetPath(go).TrimStart('/');
            var sb = new StringBuilder();
            sb.AppendLine($"# {path}");
            sb.AppendLine(FormatObjectLine(go));
            BuildTree(go.transform, "", depth, sb, new HashSet<Transform>());

            GUIUtility.systemCopyBuffer = sb.ToString().TrimEnd();
            var label = depth == int.MaxValue ? "all" : depth.ToString();
            Debug.Log($"[UnityUse] Copied hierarchy of '{go.name}' (depth={label}, path={path}, {CountNodes(go.transform, depth)} objects)");
        }

        private static string FormatObjectLine(GameObject go)
        {
            var compNames = new List<string>();
            foreach (var comp in go.GetComponents<Component>())
            {
                if (comp == null) continue;
                var n = comp.GetType().Name;
                if (n != "Transform" && n != "RectTransform")
                    compNames.Add(n);
            }
            var compTag = compNames.Count > 0 ? $" [{string.Join(", ", compNames)}]" : "";
            var status = go.activeSelf ? "" : " (inactive)";
            var idTag = $" (id: {go.GetInstanceID()})";
            return $"{go.name}{idTag}{status}{compTag}";
        }
            Debug.Log($"[UnityUse] Copied hierarchy of '{go.name}' (depth={label}, {CountNodes(go.transform, depth)} objects)");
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

                sb.AppendLine($"{prefix}{connector}{FormatObjectLine(child.gameObject)}");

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
	}
}
