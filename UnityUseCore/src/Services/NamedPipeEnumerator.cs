using System.Runtime.InteropServices;
using UnityUse.Core.Models;

namespace UnityUse.Core.Services;

/// <summary>
/// 命名管道枚举器
/// </summary>
public static class NamedPipeEnumerator
{
    private const string PipePrefix = "unity_mcp_";

    /// <summary>
    /// 枚举所有 Unity MCP 命名管道
    /// </summary>
    public static IEnumerable<PipeInfo> ListPipes(string? query = null)
    {
        Logger.Debug($"ListPipes called, query={query}, isWindows={RuntimeInformation.IsOSPlatform(OSPlatform.Windows)}");

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return ListWindowsPipes(query);
        }
        else
        {
            return ListUnixPipes(query);
        }
    }

    private static IEnumerable<PipeInfo> ListWindowsPipes(string? query)
    {
        var pipes = new List<PipeInfo>();

        try
        {
            // 使用 System.IO 直接枚举命名管道
            var pipePath = @"\\.\pipe\";
            var files = Directory.GetFiles(pipePath, $"{PipePrefix}*");

            Logger.Debug($"Found {files.Length} pipes matching {PipePrefix}*");

            foreach (var file in files)
            {
                var pipeName = Path.GetFileName(file);
                Logger.Debug($"Found pipe: {pipeName}");

                if (!string.IsNullOrEmpty(query) &&
                    !pipeName.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var projectName = ExtractProjectName(pipeName);
                pipes.Add(new PipeInfo
                {
                    Name = pipeName,
                    ProjectName = projectName
                });
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to enumerate Windows pipes", ex);
        }

        return pipes;
    }

    private static IEnumerable<PipeInfo> ListUnixPipes(string? query)
    {
        var pipes = new List<PipeInfo>();

        try
        {
            var tmpPath = "/tmp";
            if (!Directory.Exists(tmpPath)) return pipes;

            var files = Directory.GetFiles(tmpPath, $"{PipePrefix}*");

            foreach (var file in files)
            {
                var pipeName = Path.GetFileName(file);

                if (!string.IsNullOrEmpty(query) &&
                    !pipeName.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var projectName = ExtractProjectName(pipeName);
                pipes.Add(new PipeInfo
                {
                    Name = pipeName,
                    ProjectName = projectName
                });
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[UnityUseCore] Failed to enumerate Unix pipes: {ex.Message}");
        }

        return pipes;
    }

    private static string ExtractProjectName(string pipeName)
    {
        // 从 "unity_mcp_projectname" 提取 "projectname"
        if (pipeName.StartsWith(PipePrefix))
        {
            return pipeName.Substring(PipePrefix.Length);
        }
        return pipeName;
    }
}
