#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using UnityEngine;
using UnityUse.Runtime.Models;

namespace UnityUse.Runtime.Commands
{
    /// <summary>
    /// Addon 扫描器：递归扫描工程内 Assets/ 和 Packages/ 下的 .ucmd 文件，
    /// 解析头部 @name/@description/@category/@param 元数据。
    /// Editor/Runtime 共用。Runtime Player 通常无源码 .ucmd，扫描结果为空。
    /// </summary>
    public static class AddonScanner
    {
        // 元数据解析正则（与 ScriptDebuggerWindow、Core AddonLoader 保持一致）
        private static readonly Regex NameRegex = new(@"@name\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex DescriptionRegex = new(@"@description\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex CategoryRegex = new(@"@category\s+(.+)", RegexOptions.Compiled);
        // 支持 new { ... } / new[] { ... } 形式的默认值（否则 Vector3 等参数默认值会被截断成 'new'）
        private static readonly Regex ParamRegex = new(
            @"@param\s+(\w+)\s*:\s*(\w+)(?:\s*=\s*(new\s*\[\]\s*\{[^}]*\}|new\s*\{[^}]*\}|""[^""]*""|[^\s""]+))?(?:\s*""([^""]*)"")?",
            RegexOptions.Compiled);

        /// <summary>
        /// 需要排除的目录片段（路径含这些片段的 .ucmd 不算 addon）。
        /// - Runtime/Test/、Test/UcmdScripts/：package 内部测试脚本
        /// - Temp/：Unity 临时目录（临时脚本 + 编译产物）
        /// - Library/、Logs/、ProjectSettings/、obj/、Bin/：缓存/配置/构建产物
        /// </summary>
        private static readonly string[] ExcludedPathFragments =
        {
            "Runtime/Test/",
            "Runtime\\Test\\",
            "Test/UcmdScripts/",
            "Test\\UcmdScripts\\",
            "Temp/",
            "Temp\\",
            "Library/",
            "Library\\",
            "Logs/",
            "Logs\\",
            "ProjectSettings/",
            "ProjectSettings\\",
            "obj/",
            "obj\\",
            "Bin/",
            "Bin\\",
        };

        /// <summary>
        /// 扫描工程根目录下的 .ucmd addon（递归），返回元数据列表。
        /// 覆盖 Assets/、Packages/ 及用户自定义目录；自动排除 Temp/、Library/ 等非 addon 目录和测试脚本。
        /// 可选 query 过滤（name/description/category 不区分大小写包含匹配）。
        /// </summary>
        public static List<AddonInfo> ScanAddons(string? query = null)
        {
            var result = new List<AddonInfo>();
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null) return result;

            var ucmdFiles = new List<string>();
            SearchUcmdFiles(projectRoot, ucmdFiles);

            foreach (var file in ucmdFiles)
            {
                if (IsExcludedPath(file)) continue;

                AddonInfo? addon;
                try { addon = ParseAddon(file, projectRoot); }
                catch { continue; }
                if (addon == null) continue;

                if (MatchesQuery(addon, query))
                    result.Add(addon);
            }

            result.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>
        /// 按路径展示用的相对路径（基于工程根目录）。
        /// </summary>
        public static string GetRelativePath(string fullPath, string projectRoot)
        {
            if (fullPath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
            {
                return fullPath.Substring(projectRoot.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            return fullPath;
        }

        private static void SearchUcmdFiles(string directory, List<string> results)
        {
            try
            {
                results.AddRange(Directory.GetFiles(directory, "*.ucmd", SearchOption.AllDirectories));
            }
            catch { }
        }

        private static bool IsExcludedPath(string filePath)
        {
            foreach (var fragment in ExcludedPathFragments)
            {
                if (filePath.Contains(fragment)) return true;
            }
            return false;
        }

        private static bool MatchesQuery(AddonInfo addon, string? query)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            var q = query!.Trim();
            return (addon.name?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                || (addon.description?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                || (addon.category?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static AddonInfo? ParseAddon(string filePath, string projectRoot)
        {
            var lines = File.ReadAllLines(filePath);
            var addon = new AddonInfo
            {
                path = GetRelativePath(filePath, projectRoot),
                name = Path.GetFileNameWithoutExtension(filePath)
            };

            foreach (var rawLine in lines)
            {
                var line = rawLine.TrimStart();
                if (!line.StartsWith("//"))
                {
                    if (!string.IsNullOrWhiteSpace(line)) break;
                    continue;
                }

                var match = NameRegex.Match(line);
                if (match.Success) { addon.name = match.Groups[1].Value.Trim(); continue; }

                match = DescriptionRegex.Match(line);
                if (match.Success) { addon.description = match.Groups[1].Value.Trim(); continue; }

                match = CategoryRegex.Match(line);
                if (match.Success) { addon.category = match.Groups[1].Value.Trim(); continue; }

                match = ParamRegex.Match(line);
                if (match.Success)
                {
                    addon.parameters ??= new List<AddonParameter>();
                    addon.parameters.Add(new AddonParameter
                    {
                        name = match.Groups[1].Value,
                        type = match.Groups[2].Value,
                        default_value = match.Groups[3].Success ? match.Groups[3].Value.Trim('"') : null,
                        description = match.Groups[4].Success ? match.Groups[4].Value : null
                    });
                }
            }

            // name 和 description 都齐全才视为有效 addon
            if (string.IsNullOrWhiteSpace(addon.name) || string.IsNullOrWhiteSpace(addon.description))
                return null;

            return addon;
        }
    }

    /// <summary>
    /// list_addons 命令处理器（Editor/Runtime 共用）。
    /// </summary>
    public static class AddonCommands
    {
        public class ListAddonsResult
        {
            public int count;
            public List<AddonInfo> addons = new();
            public string? query;

            public bool ShouldSerializequery() => !string.IsNullOrEmpty(query);
        }

        private class ListAddonsParams
        {
            public string? query;
        }

        /// <summary>
        /// list_addons 命令：扫描工程内 addon，可选 query 过滤。
        /// </summary>
        public static object HandleListAddons(string? parametersJson)
        {
            string? query = null;
            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<ListAddonsParams>(parametersJson!);
                    if (parsed != null) query = parsed.query;
                }
                catch { }
            }

            var addons = AddonScanner.ScanAddons(query);
            return new ListAddonsResult { count = addons.Count, addons = addons, query = query };
        }
    }
}
