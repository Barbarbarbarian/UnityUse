using System.Runtime.InteropServices;
using UnityUse.Core.Models;

namespace UnityUse.Core.Services;

/// <summary>
/// 命名管道枚举器
/// </summary>
public static class NamedPipeEnumerator
{
    private const string PipePrefix = "unity_use_";

    /// <summary>
    /// 枚举所有 Unity MCP 命名管道。
    /// IReadOnlyList(2026-10 CA1859):实现急切建表,7/8 消费方拿到后还要 Count/索引,
    /// IEnumerable 迫使它们再 ToList 拷一份;IReadOnlyList 免拷贝且不暴露可变集合
    /// </summary>
    public static IReadOnlyList<PipeInfo> ListPipes(string? query = null)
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

    private static List<PipeInfo> ListWindowsPipes(string? query)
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

    private static List<PipeInfo> ListUnixPipes(string? query)
    {
        var pipes = new List<PipeInfo>();

        try
        {
            // .NET on Unix lays the server socket down at GetTempPath() with a
            // "CoreFxPipe_" prefix: Linux → /tmp/CoreFxPipe_<name>, macOS →
            // $TMPDIR (=/var/folders/<…>/T/) — NOT /tmp. The hardcoded /tmp made
            // scan and the paired-instance preflight find zero editors on macOS
            // (every command then failed after the 20s grace poll). Search both
            // so a TMPDIR difference between editor and CLI still matches.
            var searchDirs = new List<string>();
            foreach (var dir in new[] { Path.GetTempPath(), "/tmp" })
            {
                var full = Path.TrimEndingDirectorySeparator(dir);
                if (Directory.Exists(full) && !searchDirs.Contains(full, StringComparer.Ordinal))
                    searchDirs.Add(full);
            }
            if (searchDirs.Count == 0) return pipes;

            // .NET on Unix prepends "CoreFxPipe_" to NamedPipeServerStream names
            // So we search for both unity_use_* and CoreFxPipe_unity_use_*
            foreach (var tmpPath in searchDirs)
            foreach (var pattern in new[] { $"{PipePrefix}*", $"CoreFxPipe_{PipePrefix}*" })
            {
                var files = Directory.GetFiles(tmpPath, pattern);
                foreach (var file in files)
                {
                    var fileName = Path.GetFileName(file);

                    // Strip CoreFxPipe_ prefix — clients use the raw pipe name,
                    // .NET adds CoreFxPipe_ internally on Linux
                    var pipeName = fileName.StartsWith("CoreFxPipe_", StringComparison.Ordinal)
                        ? fileName.Substring("CoreFxPipe_".Length)
                        : fileName;

                    if (!string.IsNullOrEmpty(query) &&
                        !pipeName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                        !fileName.Contains(query, StringComparison.OrdinalIgnoreCase))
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

            // 去重（同一个 pipe 可能同时匹配两种 pattern）
            pipes = pipes.DistinctBy(p => p.Name).ToList();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[UnityUseCore] Failed to enumerate Unix pipes: {ex.Message}");
        }

        return pipes;
    }

    private static string ExtractProjectName(string pipeName)
    {
        // 从 "unity_use_projectname" 提取 "projectname"
        if (pipeName.StartsWith(PipePrefix, StringComparison.Ordinal))
        {
            return pipeName.Substring(PipePrefix.Length);
        }
        return pipeName;
    }
}
