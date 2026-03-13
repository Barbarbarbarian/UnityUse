using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace UnityMcp.Server.Services;

/// <summary>
/// MCP Addon 加载器
/// </summary>
public static class AddonLoader
{
    // 元数据解析正则
    private static readonly Regex NameRegex = new(@"@name\s+(.+)", RegexOptions.Compiled);
    private static readonly Regex DescriptionRegex = new(@"@description\s+(.+)", RegexOptions.Compiled);
    private static readonly Regex CategoryRegex = new(@"@category\s+(.+)", RegexOptions.Compiled);
    private static readonly Regex ParamRegex = new(
        @"@param\s+(\w+)\s*:\s*(\w+)(?:\s*=\s*(\{[^}]+\}|""[^""]*""|[^\s""]+))?(?:\s*""([^""]*)"")?",
        RegexOptions.Compiled);

    /// <summary>
    /// 扫描指定目录下的插件，返回 Markdown 表格
    /// </summary>
    /// <param name="directory">要扫描的目录（可选，默认扫描当前工作目录下的 McpScripts）</param>
    /// <returns>Markdown 表格格式的插件列表</returns>
    public static string ScanAddonsAsMarkdown(string? directory = null)
    {
        var addons = ScanAddons(directory, recursive: true);
        return FormatAsMarkdownTable(addons);
    }

    /// <summary>
    /// 扫描指定目录下的插件
    /// </summary>
    private static List<AddonInfo> ScanAddons(string? directory, bool recursive)
    {
        var addons = new List<AddonInfo>();

        // 确定扫描目录
        var searchDir = ResolveSearchDirectory(directory);
        if (searchDir == null || !Directory.Exists(searchDir))
        {
            Logger.Debug($"[AddonLoader] Directory not found: {directory ?? "default"}");
            return addons;
        }

        Logger.Debug($"[AddonLoader] Scanning directory: {searchDir}");

        // 扫描 .ucmd 文件
        var searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = Directory.GetFiles(searchDir, "*.ucmd", searchOption);

        foreach (var file in files)
        {
            try
            {
                var addon = ParseAddon(file);
                if (addon != null)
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
    /// 格式化为 Markdown 表格
    /// </summary>
    private static string FormatAsMarkdownTable(List<AddonInfo> addons)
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
    /// 格式化参数列表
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
    /// 转义 Markdown 特殊字符
    /// </summary>
    private static string EscapeMarkdown(string text)
    {
        return text.Replace("|", "\\|").Replace("\n", " ").Replace("\r", "");
    }

    /// <summary>
    /// 解析搜索目录
    /// </summary>
    private static string? ResolveSearchDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            // 默认使用当前工作目录下的 McpScripts
            return Path.Combine(Directory.GetCurrentDirectory(), "McpScripts");
        }

        // 如果是相对路径，相对于当前工作目录
        if (!Path.IsPathRooted(directory))
        {
            return Path.Combine(Directory.GetCurrentDirectory(), directory);
        }

        return directory;
    }

    /// <summary>
    /// 解析插件文件
    /// </summary>
    private static AddonInfo? ParseAddon(string filePath)
    {
        var content = File.ReadAllText(filePath);
        var lines = content.Split('\n');

        var addon = new AddonInfo
        {
            Path = GetRelativePath(filePath),
            Name = Path.GetFileNameWithoutExtension(filePath) // 默认使用文件名
        };

        // 解析元数据
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();

            // 只解析注释行
            if (!line.StartsWith("//"))
            {
                // 遇到非注释行，停止解析元数据
                if (!string.IsNullOrWhiteSpace(line))
                {
                    break;
                }
                continue;
            }

            ParseMetadataLine(line, addon);
        }

        return addon;
    }

    /// <summary>
    /// 解析元数据行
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
    /// 获取相对路径（相对于当前工作目录）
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

    #region Internal Models

    private class AddonInfo
    {
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string? Category { get; set; }
        public List<AddonParameter>? Parameters { get; set; }
    }

    private class AddonParameter
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
        public string? DefaultValue { get; set; }
        public string? Description { get; set; }
    }

    #endregion
}
