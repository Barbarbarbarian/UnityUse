using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityUse.Core.Models;

namespace UnityUse.Core.Services;

/// <summary>
/// UCMD Addon loader - scans and parses .ucmd addon files
/// </summary>
public static class AddonLoader
{
    // Metadata parsing regex patterns
    private static readonly Regex NameRegex = new(@"@name\s+(.+)", RegexOptions.Compiled);
    private static readonly Regex DescriptionRegex = new(@"@description\s+(.+)", RegexOptions.Compiled);
    private static readonly Regex CategoryRegex = new(@"@category\s+(.+)", RegexOptions.Compiled);
    // 与 ScriptDebuggerWindow.ParamRegex 保持一致：支持 new { ... } / new[] { ... } 形式的默认值
    // （否则 Vector3 等参数的默认值会被截断成 'new'）
    private static readonly Regex ParamRegex = new(
        @"@param\s+(\w+)\s*:\s*(\w+)(?:\s*=\s*(new\s*\[\]\s*\{[^}]*\}|new\s*\{[^}]*\}|""[^""]*""|[^\s""]+))?(?:\s*""([^""]*)"")?",
        RegexOptions.Compiled);

    /// <summary>
    /// 需要排除的测试目录片段（路径规范化后匹配，兼容 / 和 \）。
    /// 这些目录下的 .ucmd 是 package 内部测试脚本，不是面向用户/agent 的可复用 addon。
    /// </summary>
    private static readonly string[] ExcludedPathFragments =
    {
        "Runtime/Test/",
        "Runtime\\Test\\",
        "Test/UcmdScripts/",
        "Test\\UcmdScripts\\",
    };

    /// <summary>
    /// 判断文件路径是否位于被排除的测试目录下
    /// </summary>
    private static bool IsExcludedTestPath(string filePath)
    {
        foreach (var fragment in ExcludedPathFragments)
        {
            if (filePath.Contains(fragment)) return true;
        }
        return false;
    }

    /// <summary>
    /// 按 query 过滤 addon（name/description/category 不区分大小写包含匹配）。query 为空则不过滤。
    /// </summary>
    private static bool MatchesQuery(AddonInfo addon, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var q = query.Trim();
        return (addon.Name?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
            || (addon.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
            || (addon.Category?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>
    /// Scan addons and return as Markdown table
    /// </summary>
    public static string ScanAddonsAsMarkdown(string? directory = null, string? query = null)
    {
        var addons = ScanAddons(directory, recursive: true, query: query);
        return FormatAsMarkdownTable(addons);
    }

    /// <summary>
    /// Scan addons and return list
    /// </summary>
    public static List<AddonInfo> ScanAddons(string? directory = null, bool recursive = true, string? query = null)
    {
        var addons = new List<AddonInfo>();

        var searchDir = ResolveSearchDirectory(directory);
        if (searchDir == null || !Directory.Exists(searchDir))
        {
            Logger.Debug($"[AddonLoader] Directory not found: {directory ?? "default"}");
            return addons;
        }

        Logger.Debug($"[AddonLoader] Scanning directory: {searchDir}");

        var searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = Directory.GetFiles(searchDir, "*.ucmd", searchOption);

        foreach (var file in files)
        {
            // 排除 package 内部测试脚本
            if (IsExcludedTestPath(file)) continue;

            try
            {
                var addon = ParseAddon(file);
                if (addon != null && MatchesQuery(addon, query))
                {
                    addons.Add(addon);
                }
            }
            catch (System.Exception ex)
            {
                Logger.Error($"[AddonLoader] Failed to parse addon: {file}", ex);
            }
        }

        Logger.Debug($"[AddonLoader] Found {addons.Count} addons");
        return addons;
    }

    /// <summary>
    /// 扫描并返回精简 addon 摘要（仅 name/description/category，用于 pair 返回和 CLI 展示）。
    /// 自动排除测试目录，可选 query 过滤。path/parameters 不含，详情用 list_addons 查看。
    /// </summary>
    public static List<AddonInfo> ScanAddonsBrief(string? directory = null, string? query = null)
    {
        var addons = ScanAddons(directory, recursive: true, query: query);
        // 投影成精简结构，去掉 path/parameters（保持 AddonInfo 类型，置空即可，避免引入新类型）
        return addons.Select(a => new AddonInfo
        {
            Name = a.Name,
            Description = a.Description,
            Category = a.Category
        }).ToList();
    }

    /// <summary>
    /// Format addons as Markdown table
    /// </summary>
    public static string FormatAsMarkdownTable(List<AddonInfo> addons)
    {
        if (addons.Count == 0)
        {
            return "No addons found.";
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Found {addons.Count} addons:");
        sb.AppendLine();
        sb.AppendLine("| Path | Name | Category | Description | Parameters |");
        sb.AppendLine("|------|------|----------|-------------|------------|");

        foreach (var addon in addons)
        {
            var path = EscapeMarkdown(addon.Path);
            var name = EscapeMarkdown(addon.Name);
            var category = EscapeMarkdown(addon.Category ?? "");
            var description = EscapeMarkdown(addon.Description ?? "");
            var parameters = FormatParameters(addon.Parameters);

            sb.AppendLine($"| `{path}` | {name} | {category} | {description} | {parameters} |");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Format parameters list
    /// </summary>
    private static string FormatParameters(List<AddonParameter>? parameters)
    {
        if (parameters == null || parameters.Count == 0)
        {
            return "-";
        }

        var parts = new List<string>();
        foreach (var p in parameters)
        {
            var part = $"`{p.Name}: {p.Type}`";
            if (!string.IsNullOrEmpty(p.DefaultValue))
            {
                part += $"={p.DefaultValue}";
            }
            parts.Add(part);
        }

        return string.Join(", ", parts);
    }

    /// <summary>
    /// Escape Markdown special characters
    /// </summary>
    private static string EscapeMarkdown(string text)
    {
        return text.Replace("|", "\\|").Replace("\n", " ").Replace("\r", "");
    }

    /// <summary>
    /// Resolve search directory
    /// </summary>
    private static string? ResolveSearchDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return Directory.GetCurrentDirectory();
        }

        if (!Path.IsPathRooted(directory))
        {
            return Path.Combine(Directory.GetCurrentDirectory(), directory);
        }

        return directory;
    }

    /// <summary>
    /// Parse addon file
    /// </summary>
    private static AddonInfo? ParseAddon(string filePath)
    {
        var content = File.ReadAllText(filePath);
        var lines = content.Split('\n');

        var addon = new AddonInfo
        {
            Path = GetRelativePath(filePath),
            Name = Path.GetFileNameWithoutExtension(filePath)
        };

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();

            if (!line.StartsWith("//"))
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    break;
                }
                continue;
            }

            ParseMetadataLine(line, addon);
        }

        // name 和 description 都齐全才视为有效的 addon
        if (string.IsNullOrWhiteSpace(addon.Name) ||
            string.IsNullOrWhiteSpace(addon.Description))
        {
            return null;
        }

        return addon;
    }

    /// <summary>
    /// Parse metadata line
    /// </summary>
    private static void ParseMetadataLine(string line, AddonInfo addon)
    {
        var nameMatch = NameRegex.Match(line);
        if (nameMatch.Success)
        {
            addon.Name = nameMatch.Groups[1].Value.Trim();
            return;
        }

        var descMatch = DescriptionRegex.Match(line);
        if (descMatch.Success)
        {
            addon.Description = descMatch.Groups[1].Value.Trim();
            return;
        }

        var catMatch = CategoryRegex.Match(line);
        if (catMatch.Success)
        {
            addon.Category = catMatch.Groups[1].Value.Trim();
            return;
        }

        var paramMatch = ParamRegex.Match(line);
        if (paramMatch.Success)
        {
            addon.Parameters ??= new List<AddonParameter>();
            var param = new AddonParameter
            {
                Name = paramMatch.Groups[1].Value,
                Type = paramMatch.Groups[2].Value,
                DefaultValue = paramMatch.Groups[3].Success ? paramMatch.Groups[3].Value.Trim('"') : null,
                Description = paramMatch.Groups[4].Success ? paramMatch.Groups[4].Value : null
            };
            addon.Parameters.Add(param);
        }
    }

    /// <summary>
    /// Get relative path (relative to current working directory)
    /// </summary>
    private static string GetRelativePath(string fullPath)
    {
        var cwd = Directory.GetCurrentDirectory();
        if (fullPath.StartsWith(cwd))
        {
            var relative = fullPath.Substring(cwd.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return relative;
        }
        return fullPath;
    }
}
