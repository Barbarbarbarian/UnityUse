using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Commands;
using UnityUse.Runtime.Utils;

namespace UnityUse.Editor
{
    /// <summary>
    /// Hierarchy 窗口右键菜单：NovaUnityUse 子菜单（复制场景路径、复制层级、复制对象信息）
    /// </summary>
    internal static class HierarchyContextMenu
    {
        private const string MenuRoot = "GameObject/NovaUnityUse/";

        [MenuItem(MenuRoot + "Copy Scene Path", false, 0)]
        private static void CopyScenePath()
        {
            var go = Selection.activeGameObject;
            if (go == null) return;

            var path = SceneHierarchy.GetPath(go).TrimStart('/');
            var text = $"{path} (InstanceID: {go.GetInstanceID()})";
            GUIUtility.systemCopyBuffer = text;
            Debug.Log($"[UnityUse] Copied: {text}");
        }

        [MenuItem(MenuRoot + "Copy Scene Path", true)]
        private static bool ValidateCopyScenePath()
        {
            return Selection.activeGameObject != null;
        }

        [MenuItem(MenuRoot + "Copy Hierarchy/Depth 1", false, 1)]
        private static void CopyHierarchyDepth1() => CopyHierarchy(1);

        [MenuItem(MenuRoot + "Copy Hierarchy/Depth 2", false, 1)]
        private static void CopyHierarchyDepth2() => CopyHierarchy(2);

        [MenuItem(MenuRoot + "Copy Hierarchy/Depth 3", false, 1)]
        private static void CopyHierarchyDepth3() => CopyHierarchy(3);

        [MenuItem(MenuRoot + "Copy Hierarchy/Depth 5", false, 1)]
        private static void CopyHierarchyDepth5() => CopyHierarchy(5);

        [MenuItem(MenuRoot + "Copy Hierarchy/All", false, 1)]
        private static void CopyHierarchyAll() => CopyHierarchy(int.MaxValue);

        [MenuItem(MenuRoot + "Copy Hierarchy/Depth 1", true)]
        [MenuItem(MenuRoot + "Copy Hierarchy/Depth 2", true)]
        [MenuItem(MenuRoot + "Copy Hierarchy/Depth 3", true)]
        [MenuItem(MenuRoot + "Copy Hierarchy/Depth 5", true)]
        [MenuItem(MenuRoot + "Copy Hierarchy/All", true)]
        private static bool ValidateCopyHierarchy()
        {
            return Selection.activeGameObject != null;
        }

        [MenuItem(MenuRoot + "Copy Object Info", false, 2)]
        private static void CopyObjectInfo()
        {
            var go = Selection.activeGameObject;
            if (go == null) return;

            var sb = new StringBuilder();
            var path = SceneHierarchy.GetPath(go).TrimStart('/');

            // Header
            sb.AppendLine($"# {path} (InstanceID: {go.GetInstanceID()})");
            sb.AppendLine($"Active: {go.activeInHierarchy} (self: {go.activeSelf}) | Tag: {go.tag} | Layer: {go.layer} | Children: {go.transform.childCount}");
            sb.AppendLine();

            // Components
            sb.AppendLine("Components:");
            foreach (var comp in go.GetComponents<Component>())
            {
                if (comp == null)
                {
                    sb.AppendLine("  Missing Script");
                    continue;
                }

                var typeName = comp.GetType().Name;
                var enabledStr = comp is Behaviour behaviour
                    ? behaviour.enabled ? "enabled" : "disabled"
                    : "-";

                sb.AppendLine($"  {typeName} ({enabledStr})");

                // Properties
                var properties = ComponentPropertyPrinter.GetComponentProperties(comp);
                if (!string.IsNullOrEmpty(properties))
                {
                    foreach (var line in properties.Split('\n'))
                    {
                        var trimmed = line.TrimEnd('\r');
                        if (!string.IsNullOrEmpty(trimmed))
                            sb.AppendLine($"    {trimmed}");
                    }
                }
            }

            var text = sb.ToString().TrimEnd();
            GUIUtility.systemCopyBuffer = text;
            Debug.Log($"[UnityUse] Copied object info of '{go.name}' (path={path}, {go.GetComponents<Component>().Length} components)");
        }

        [MenuItem(MenuRoot + "Copy Object Info", true)]
        private static bool ValidateCopyObjectInfo()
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
