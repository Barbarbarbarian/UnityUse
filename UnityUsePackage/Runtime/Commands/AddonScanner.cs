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
    internal static class AddonScanner
    {
        // 元数据解析正则（与 ScriptDebuggerWindow 保持一致）
        private static readonly Regex NameRegex = new(@"@name\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex DescriptionRegex = new(@"@description\s+(.+)", RegexOptions.Compiled);
        private static readonly Regex CategoryRegex = new(@"@category\s+(.+)", RegexOptions.Compiled);
        // 支持 new { ... } / new[] { ... } 形式的默认值（否则 Vector3 等参数默认值会被截断成 'new'）
        private static readonly Regex ParamRegex = new(
            @"@param\s+(\w+)\s*:\s*(\w+)(?:\s*=\s*(new\s*\[\]\s*\{[^}]*\}|new\s*\{[^}]*\}|""[^""]*""|[^\s""]+))?(?:\s*""([^""]*)"")?",
            RegexOptions.Compiled);

        /// <summary>
        /// 需要排除的路径片段(package 内部测试脚本)。
        /// 目录类排除(Temp/Library/obj 等)2026-10 批次五起由遍历剪枝按目录段名精确处理——
        /// 子串匹配会误伤用户目录(如 Assets/Myobj/、Assets/项目Temp/)。
        /// </summary>
        private static readonly string[] ExcludedPathFragments =
        {
            "Runtime/Test/",
            "Runtime\\Test\\",
            "Test/UcmdScripts/",
            "Test\\UcmdScripts\\",
        };

        /// <summary>遍历时按段名剪枝的目录(缓存/临时/构建产物,体积大且不含 addon)。</summary>
        private static readonly HashSet<string> ExcludedTraversalDirs = new(StringComparer.OrdinalIgnoreCase)
        {
            "Temp", "Library", "Logs", "ProjectSettings", "UserSettings",
            "obj", "Bin", ".git", "node_modules",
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

        private static void SearchUcmdFiles(string root, List<string> results)
        {
            // 手工栈式遍历(2026-10 批次五):
            // - 遍历中剪枝 Library/Temp 等大目录——此前 GetFiles(AllDirectories) 先把
            //   Library/PackageCache 等整棵枚举完再过滤,主线程上单次可达数百 ms 到秒级;
            // - 单目录异常只跳过该目录——此前任一 UnauthorizedAccess 会丢掉整批结果,
            //   用户看到"0 个 addon"而非错误
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();

                string[] subDirs;
                try { subDirs = Directory.GetDirectories(dir); }
                catch { continue; }

                try
                {
                    var files = Directory.GetFiles(dir, "*.ucmd");
                    results.AddRange(files);
                }
                catch { /* 该目录不可读:跳过,其余目录不受影响 */ }

                foreach (var sub in subDirs)
                {
                    if (ExcludedTraversalDirs.Contains(Path.GetFileName(sub))) continue;
                    stack.Push(sub);
                }
            }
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
    internal static class AddonCommands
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
                catch { } // 解析失败，使用默认值（与 Editor 侧 GetLogs 同款约定；错键名静默落默认值是既有产品决策）
            }

            var addons = AddonScanner.ScanAddons(query);
            return new ListAddonsResult { count = addons.Count, addons = addons, query = query };
        }
    }
}
