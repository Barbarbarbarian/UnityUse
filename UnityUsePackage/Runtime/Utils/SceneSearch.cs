#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityUse.Runtime.Models;

namespace UnityUse.Runtime.Utils
{
    /// <summary>
    /// Shared scene search utilities used by both Editor and Runtime command handlers.
    /// All methods use only Runtime-compatible APIs (no Editor dependencies).
    /// </summary>
    internal static class SceneSearch
    {
        /// <summary>
        /// Find a GameObject by Unity instance ID across all loaded objects.
        /// </summary>
        public static GameObject? FindObjectByInstanceId(int instanceId)
        {
            var allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
            foreach (var go in allObjects)
            {
                if (go.GetInstanceID() == instanceId)
                    return go;
            }
            return null;
        }

        /// <summary>
        /// Resolve a component type by name (simple name or full name),
        /// searching all loaded assemblies.
        /// </summary>
        public static Type? FindComponentType(string typeName)
        {
            // 1. Try full name (with namespace)
            var type = Type.GetType(typeName);
            if (type != null) return type;

            // 2. Scan all loaded assemblies by simple name or full name
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    type = asm.GetTypes().FirstOrDefault(t =>
                        t.Name == typeName ||
                        t.FullName == typeName);
                    if (type != null) return type;
                }
                catch (System.Reflection.ReflectionTypeLoadException)
                {
                    // Some assemblies may fail to load all types; skip
                    continue;
                }
            }

            return null;
        }

        /// <summary>
        /// Recursively search a GameObject hierarchy for objects matching
        /// a name query (substring or regex) and/or component type filter.
        /// </summary>
        /// <param name="obj">Root object to search from</param>
        /// <param name="query">Name substring to match (ignored if empty)</param>
        /// <param name="regex">Regex pattern to match (used if non-null, takes priority over query)</param>
        /// <param name="componentType">Component type to filter by (null = no filter)</param>
        /// <param name="includeInactive">Whether to include inactive objects</param>
        /// <param name="maxResults">Maximum number of results</param>
        /// <param name="results">Output list (mutated in-place)</param>
        /// <param name="count">Current result count (mutated in-place via ref)</param>
        public static void SearchRecursive(
            GameObject obj,
            string query,
            Regex? regex,
            Type? componentType,
            bool includeInactive,
            int maxResults,
            List<GameObjectInfo> results,
            ref int count)
        {
            if (count >= maxResults) return;

            // 防御：DDOL/场景对象可能在遍历中途被所属系统销毁重建（如 Imposter Camera），
            // Unity 的假 null 在此处捕获已销毁引用，跳过而不是让整个搜索失败
            if (obj == null) return;

            if (!includeInactive && !obj.activeInHierarchy) return;

            // Check component type filter
            bool hasComponent = componentType == null || obj.GetComponent(componentType) != null;

            // Check name matching
            bool nameMatches = string.IsNullOrEmpty(query);
            if (!nameMatches)
            {
                if (regex != null)
                {
                    nameMatches = regex.IsMatch(obj.name);
                }
                else
                {
                    nameMatches = obj.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }

            // Add result if both conditions met
            if (nameMatches && hasComponent)
            {
                var info = SceneHierarchy.BuildTree(obj, 0, false, false);
                if (info != null) results.Add(info);
                count++;
                if (count >= maxResults) return;
            }

            // Recurse into children
            foreach (Transform child in obj.transform)
            {
                SearchRecursive(child.gameObject, query, regex, componentType, includeInactive, maxResults, results, ref count);
                if (count >= maxResults) return;
            }
        }
    }
}
