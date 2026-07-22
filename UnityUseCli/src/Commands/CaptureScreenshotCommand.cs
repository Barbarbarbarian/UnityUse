using System.Text.Json;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// capture_screenshot command - Capture Scene or Game view screenshot
/// </summary>
public class CaptureScreenshotCommand : UnityCommandBase
{
    public CaptureScreenshotCommand() : base(
        name: "capture_screenshot",
        alias: "ss",
        description: "Capture Scene or Game view screenshot",
        usage: "capture_screenshot [target] [--output=PATH] [--id=N] [--view=scene|game]",
        detailDescription: @"Capture a screenshot of the Unity Scene or Game view.

Parameters:
- target: Target object path or name (optional, Scene view only, focuses camera on this object)
- --output: Output file path (optional, defaults to project Temp directory)
- --id: Target object InstanceId (optional, Scene view only)
- --view: View type - 'scene' or 'game' (default: scene)

The screenshot is saved as PNG format at the view's current resolution.
Game view capture is asynchronous (written at end of frame) and includes UI.
For UI/2D objects in Scene view, the camera automatically switches to orthographic mode.

Examples:
- ss                              # Capture current Scene view
- ss MainCamera                   # Focus on MainCamera and capture Scene view
- ss --view=game                  # Capture Game view (includes UI)
- ss Canvas --output=./ui.png     # Save to specific path
- ss --id=12345                   # Use InstanceId to focus target
- ss --view=game --output=game.png # Capture Game view to specific file",
        validator: args => true, // No required args
        action: ExecuteCaptureScreenshot)
    {
    }

    private static void ExecuteCaptureScreenshot(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--output", "--output_path",
            "--id", "--instance_id",
            "--view"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        string? targetPath = positionals.Count > 0 ? positionals[0] : null;
        int? instanceId = null;
        string view = "scene";

        var idStr = GetFlag(flags, "--id", "--instance_id");
        if (idStr != null && int.TryParse(idStr, out var id))
            instanceId = id;

        var outputPath = GetFlag(flags, "--output", "--output_path");

        var viewStr = GetFlag(flags, "--view");
        if (!string.IsNullOrEmpty(viewStr))
        {
            var v = viewStr.ToLower();
            if (v == "scene" || v == "game")
                view = v;
        }

        ExecuteAsync(targetPath, instanceId, outputPath, view).Wait();
    }

    private static async Task ExecuteAsync(string? targetPath, int? instanceId, string? outputPath, string view)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new ScreenshotParameters
            {
                TargetPath = targetPath,
                TargetInstanceId = instanceId,
                OutputPath = outputPath,
                View = view
            };

            var response = await connection.SendCommandAsync("capture_screenshot", parameters, ConnectionManager.ScreenshotTimeoutMs);
            if (response == null)
            {
                WriteError("No response from Unity");
                return;
            }

            PrintScreenshotResult(response, connection.IsRemote);
        });
    }

    private static void PrintScreenshotResult(string jsonStr, bool isRemote)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // 响应格式: {"id":"...", "success":true, "result":{...}}
            // 先检查外层 success
            if (root.TryGetProperty("success", out var outerSuccessElem) &&
                outerSuccessElem.ValueKind == JsonValueKind.False)
            {
                if (root.TryGetProperty("error", out var errorElem))
                {
                    WriteError(errorElem.GetString() ?? "Unknown error");
                }
                else
                {
                    WriteError("Screenshot failed");
                }
                return;
            }

            // 获取 result 对象
            if (root.TryGetProperty("result", out var result))
            {
                // 检查内层 success
                if (result.TryGetProperty("success", out var innerSuccess) &&
                    innerSuccess.ValueKind == JsonValueKind.False)
                {
                    if (result.TryGetProperty("error", out var err))
                    {
                        WriteError(err.GetString() ?? "Unknown error");
                    }
                    else
                    {
                        WriteError("Screenshot failed");
                    }
                    return;
                }

                // 获取文件路径
                if (result.TryGetProperty("file_path", out var filePathElem))
                {
                    if (isRemote)
                        Console.WriteLine($"Screenshot saved (remote): {filePathElem.GetString()}");
                    else
                        Console.WriteLine($"Screenshot saved: {filePathElem.GetString()}");
                }
                else
                {
                    Console.WriteLine("Screenshot captured successfully");
                }

                // 异步截图的提示信息（文件需稍候才写盘）
                if (result.TryGetProperty("message", out var messageElem) &&
                    messageElem.ValueKind == JsonValueKind.String)
                {
                    Console.WriteLine($"Note: {messageElem.GetString()}");
                }
            }
            else
            {
                // 没有外层包装，直接检查根对象
                if (root.TryGetProperty("file_path", out var filePathElem))
                {
                    if (isRemote)
                        Console.WriteLine($"Screenshot saved (remote): {filePathElem.GetString()}");
                    else
                        Console.WriteLine($"Screenshot saved: {filePathElem.GetString()}");
                }
                else
                {
                    Console.WriteLine("Screenshot captured successfully");
                }
            }
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }
}
