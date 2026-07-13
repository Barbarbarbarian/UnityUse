#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor.UI
{
    /// <summary>
    /// Tools/Unity Use/Addons 菜单：扫描工程中的 Addon 并弹窗列出
    /// </summary>
    public static class AddonMenu
    {
        private const string MenuPath = "Tools/NovaUnityUse/";

        // 元数据解析正则（与 ScriptDebuggerWindow 保持一致）
        private static readonly Regex NameRegex = new(@"@name\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex CategoryRegex = new(@"@category\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex DescriptionRegex = new(@"@description\s+(.+)", RegexOptions.Compiled);

        internal struct AddonEntry
        {
            public string Name;
            public string Category;
            public string Description;
            public string Path;
        }

        [MenuItem(MenuPath + "Browse Addons...", false, 0)]
        private static void BrowseAddons()
        {
            var addons = ScanAddons();
            if (addons.Count == 0)
            {
                EditorUtility.DisplayDialog("Addons", "No addons found in the project.", "OK");
                return;
            }

            AddonBrowserPopup.Show(addons);
        }

        [MenuItem(MenuPath + "Browse Addons...", true)]
        private static bool ValidateBrowseAddons() => true;

        internal static List<AddonEntry> ScanAddons()
        {
            var result = new List<AddonEntry>();
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null) return result;

            var ucmdFiles = new List<string>();
            SearchUcmdFiles(Application.dataPath, ucmdFiles);
            var packagesDir = Path.Combine(projectRoot, "Packages");
            if (Directory.Exists(packagesDir))
                SearchUcmdFiles(packagesDir, ucmdFiles);

            foreach (var file in ucmdFiles)
            {
                try
                {
                    var lines = File.ReadAllLines(file);
                    var entry = new AddonEntry { Path = file };

                    foreach (var line in lines)
                    {
                        var trimmed = line.TrimStart();
                        if (!trimmed.StartsWith("//")) break;

                        var match = NameRegex.Match(line);
                        if (match.Success) { entry.Name = match.Groups[1].Value.Trim(); continue; }

                        match = CategoryRegex.Match(line);
                        if (match.Success) { entry.Category = match.Groups[1].Value.Trim(); continue; }

                        match = DescriptionRegex.Match(line);
                        if (match.Success) { entry.Description = match.Groups[1].Value.Trim(); continue; }
                    }

                    if (!string.IsNullOrEmpty(entry.Name))
                        result.Add(entry);
                }
                catch { }
            }

            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        private static void SearchUcmdFiles(string directory, List<string> results)
        {
            try
            {
                results.AddRange(Directory.GetFiles(directory, "*.ucmd", SearchOption.AllDirectories));
            }
            catch { }
        }
    }

    /// <summary>
    /// Addon 浏览器弹窗
    /// </summary>
    internal class AddonBrowserPopup : EditorWindow
    {
        private List<AddonMenu.AddonEntry> _addons = new();
        private Vector2 _scroll;
        private string _searchFilter = "";

        public static void Show(List<AddonMenu.AddonEntry> addons)
        {
            var window = GetWindow<AddonBrowserPopup>(true, "Addons", true);
            window._addons = addons;
            window.minSize = new Vector2(320, 400);
            window.maxSize = new Vector2(500, 800);
            window.ShowUtility();
        }

        private void OnGUI()
        {
            // 搜索框
            EditorGUILayout.Space(4);
            EditorGUI.BeginChangeCheck();
            _searchFilter = EditorGUILayout.TextField("Filter", _searchFilter);
            if (EditorGUI.EndChangeCheck())
                _scroll = Vector2.zero;

            EditorGUILayout.Space(4);

            // 过滤
            var filtered = string.IsNullOrWhiteSpace(_searchFilter)
                ? _addons
                : _addons.FindAll(e =>
                    e.Name.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    e.Category.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    e.Description.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0);

            if (filtered.Count == 0)
            {
                EditorGUILayout.LabelField("No matching addons.", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            EditorGUILayout.LabelField($"Showing {filtered.Count} of {_addons.Count} addons", EditorStyles.miniLabel);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            foreach (var addon in filtered)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                EditorGUILayout.BeginHorizontal();
                // 名称
                var nameStyle = new GUIStyle(EditorStyles.boldLabel);
                EditorGUILayout.LabelField(addon.Name, nameStyle, GUILayout.ExpandWidth(true));

                // Category 标签
                if (!string.IsNullOrEmpty(addon.Category))
                {
                    var catStyle = new GUIStyle(EditorStyles.miniLabel)
                    {
                        normal = { textColor = new Color(0.5f, 0.5f, 0.5f) }
                    };
                    EditorGUILayout.LabelField(addon.Category, catStyle, GUILayout.Width(80));
                }
                EditorGUILayout.EndHorizontal();

                // 描述
                if (!string.IsNullOrEmpty(addon.Description))
                {
                    var descStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.LabelField(addon.Description, descStyle);
                }

                // 路径 + Open 按钮
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(addon.Path, EditorStyles.miniLabel, GUILayout.ExpandWidth(true));
                if (GUILayout.Button("Open", GUILayout.Width(50)))
                {
                    OpenAddon(addon.Path);
                }
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.EndVertical();
                EditorGUILayout.Space(2);
            }

            EditorGUILayout.EndScrollView();
        }

        private static void OpenAddon(string path)
        {
            try
            {
                var content = File.ReadAllText(path);
                var window = GetWindow<ScriptDebuggerWindow>("UCMD Script Debugger");
                window.Show();
                window.LoadScriptFromPath(path, content);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AddonMenu] Failed to open addon: {ex.Message}");
            }
        }
    }
}
