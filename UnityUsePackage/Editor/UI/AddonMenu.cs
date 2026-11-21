#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityUse.Runtime.Commands;

namespace UnityUse.Editor.UI
{
    /// <summary>
    /// Tools/Unity Use/Addons 菜单：扫描工程中的 Addon 并弹窗列出。
    /// 扫描逻辑复用 Runtime.AddonScanner（与 list_addons 命令、ping include_addons 一致）。
    /// </summary>
    internal static class AddonMenu
    {
        private const string MenuPath = "Tools/NovaUnityUse/";

        internal struct AddonEntry
        {
            public string Name;
            public string Category;
            public string Description;
            public string Path; // 绝对路径（用于 OpenAddon 读取文件）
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

        /// <summary>
        /// 扫描工程内 addon（递归工程根，排除 Temp/Library 等）。复用 AddonScanner，投影成 UI 用的 AddonEntry（含绝对路径）。
        /// </summary>
        internal static List<AddonEntry> ScanAddons()
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null) return new List<AddonEntry>();

            var scanned = AddonScanner.ScanAddons(null);
            var result = new List<AddonEntry>(scanned.Count);
            foreach (var a in scanned)
            {
                result.Add(new AddonEntry
                {
                    Name = a.name,
                    Category = a.category ?? "",
                    Description = a.description ?? "",
                    // AddonScanner 返回相对路径，这里还原成绝对路径供 OpenAddon 读取
                    Path = Path.IsPathRooted(a.path) ? a.path : Path.Combine(projectRoot, a.path)
                });
            }
            return result;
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
