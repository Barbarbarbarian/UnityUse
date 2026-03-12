using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityMcp.Editor.Commands.ScriptExecutor.Models;

namespace UnityMcp.Editor.Commands.ScriptExecutor
{
    /// <summary>
    /// MCP Addon 加载器
    /// </summary>
    public static class AddonLoader
    {
        private static readonly Dictionary<string, AddonInfo> _addons = new();
        private static List<string>? _addonDirectories;
        private const int MaxSearchDepth = 5;

        // 元数据解析正则
        private static readonly Regex NameRegex = new(@"@name\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex DescriptionRegex = new(@"@description\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex CategoryRegex = new(@"@category\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex ReturnsRegex = new(@"@returns\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex ParamRegex = new(
            @"@param\s+(\w+)\s*:\s*(\w+)(?:\s*=\s*([^\s""]+|\{[^}]+\}|""[^""]*""))?(?:\s*""([^""]*)"")?",
            RegexOptions.Compiled);

        private static bool _loaded = false;

        public static IReadOnlyDictionary<string, AddonInfo> Addons => _addons;

        /// <summary>
        /// 查找所有包含 .ucmd 文件的 Addons 目录
        /// </summary>
        private static List<string> FindAddonDirectories()
        {
            if (_addonDirectories != null) return _addonDirectories;

            _addonDirectories = new List<string>();
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;

            if (!string.IsNullOrEmpty(projectRoot) && Directory.Exists(projectRoot))
            {
                FindAddonsDirectoriesRecursive(projectRoot, 0);
            }

            return _addonDirectories;
        }

        private static void FindAddonsDirectoriesRecursive(string currentPath, int depth)
        {
            if (depth > MaxSearchDepth) return;

            try
            {
                // 检查当前目录是否是 Addons 目录且包含 .ucmd 文件
                var dirName = Path.GetFileName(currentPath);
                if (dirName == "Addons")
                {
                    var ucmdFiles = Directory.GetFiles(currentPath, "*.ucmd", SearchOption.TopDirectoryOnly);
                    if (ucmdFiles.Length > 0)
                    {
                        _addonDirectories!.Add(currentPath);
                        Debug.Log($"[AddonLoader] Found addon directory: {currentPath} ({ucmdFiles.Length} addons)");
                        // 找到后不再递归进入子目录
                        return;
                    }
                }

                // 递归搜索子目录
                foreach (var dir in Directory.GetDirectories(currentPath))
                {
                    var name = Path.GetFileName(dir);
                    // 跳过隐藏目录和常见的无关目录
                    if (name.StartsWith(".") || name == "Library" || name == "Temp" ||
                        name == "obj" || name == "Logs" || name == "Build")
                    {
                        continue;
                    }

                    FindAddonsDirectoriesRecursive(dir, depth + 1);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (DirectoryNotFoundException) { }
        }

        /// <summary>
        /// 加载所有插件
        /// </summary>
        public static void LoadAddons()
        {
            _addons.Clear();
            _addonDirectories = null;

            var directories = FindAddonDirectories();
            if (directories.Count == 0)
            {
                Debug.LogWarning("[AddonLoader] No addon directories found");
                _loaded = true;
                return;
            }

            foreach (var dir in directories)
            {
                LoadAddonsFromDirectory(dir);
            }

            _loaded = true;
            Debug.Log($"[AddonLoader] Loaded {_addons.Count} addons");
        }

        private static void LoadAddonsFromDirectory(string directory)
        {
            var files = Directory.GetFiles(directory, "*.ucmd", SearchOption.TopDirectoryOnly);

            foreach (var file in files)
            {
                try
                {
                    var addon = ParseAddons(file);
                    if (addon != null && !string.IsNullOrEmpty(addon.name))
                    {
                        _addons[addon.Id] = addon;
                        Debug.Log($"[AddonLoader] Loaded addon: {addon.name} ({addon.Id})");
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[AddonLoader] Failed to load addon: {file}\n{ex.Message}");
                }
            }
        }

        public static void EnsureLoaded()
        {
            if (!_loaded)
            {
                LoadAddons();
            }
        }

        public static void ReloadAddons()
        {
            _loaded = false;
            LoadAddons();
        }

        public static AddonInfo? GetAddon(string id)
        {
            EnsureLoaded();
            return _addons.TryGetValue(id, out var addon) ? addon : null;
        }

        private static AddonInfo? ParseAddons(string filePath)
        {
            var content = File.ReadAllText(filePath);
            var lines = content.Split('\n');

            var addon = new AddonInfo { filePath = filePath };
            var scriptLines = new List<string>();
            var inMetadata = true;

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();

                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("//"))
                {
                    if (inMetadata)
                    {
                        ParseMetadataLine(line, addon);
                    }
                    else
                    {
                        scriptLines.Add(rawLine);
                    }
                }
                else
                {
                    inMetadata = false;
                    scriptLines.Add(rawLine);
                }
            }

            addon.script = string.Join("\n", scriptLines);
            return addon;
        }

        private static void ParseMetadataLine(string line, AddonInfo addon)
        {
            var nameMatch = NameRegex.Match(line);
            if (nameMatch.Success)
            {
                addon.name = nameMatch.Groups[1].Value.Trim();
                return;
            }

            var descMatch = DescriptionRegex.Match(line);
            if (descMatch.Success)
            {
                addon.description = descMatch.Groups[1].Value.Trim();
                return;
            }

            var catMatch = CategoryRegex.Match(line);
            if (catMatch.Success)
            {
                addon.category = catMatch.Groups[1].Value.Trim();
                return;
            }

            var retMatch = ReturnsRegex.Match(line);
            if (retMatch.Success)
            {
                addon.returns = retMatch.Groups[1].Value.Trim();
                return;
            }

            var paramMatch = ParamRegex.Match(line);
            if (paramMatch.Success)
            {
                var param = new AddonParameter()
                {
                    name = paramMatch.Groups[1].Value,
                    type = paramMatch.Groups[2].Value,
                    defaultValue = paramMatch.Groups[3].Success ? paramMatch.Groups[3].Value.Trim('"') : null,
                    description = paramMatch.Groups[4].Success ? paramMatch.Groups[4].Value : null
                };
                addon.parameters.Add(param);
            }
        }
    }
}
