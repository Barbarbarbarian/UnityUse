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
        usage: "capture_screenshot [target] [--output=PATH] [--width=N] [--height=N] [--view=scene|game]",
        detailDescription: @"Capture a screenshot of the Unity Scene or Game view.

Parameters:
- target: Target object path or name (optional, Scene view only, focuses camera on this object)
- --output: Output file path (optional, defaults to project Temp directory)
- --width: Screenshot width in pixels (default: 1280)
- --height: Screenshot height in pixels (default: 720)
- --id: Target object InstanceId (optional, Scene view only)
- --view: View type - 'scene' or 'game' (default: scene)

The screenshot is saved as PNG format.
For UI/2D objects in Scene view, the camera automatically switches to orthographic mode.

Examples:
- ss                              # Capture current Scene view
- ss MainCamera                   # Focus on MainCamera and capture Scene view
- ss --view=game                  # Capture Game view
- ss Canvas --output=./ui.png     # Save to specific path
- ss --id=12345 --width=1920      # Use InstanceId with custom size
- ss --view=game --output=game.png # Capture Game view to specific file",
        validator: args => true, // No required args
        action: ExecuteCaptureScreenshot)
    {
    }

    private static void ExecuteCaptureScreenshot(string[] args)
    {
        string? targetPath = null;
        int? instanceId = null;
        string? outputPath = null;
        int width = 1280;
        int height = 720;
        string view = "scene";

        // Parse arguments
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--output="))
            {
                outputPath = arg.Substring(9);
            }
            else if (arg.StartsWith("--width="))
            {
                if (int.TryParse(arg.Substring(8), out var w) && w > 0)
                {
                    width = w;
                }
            }
            else if (arg.StartsWith("--height="))
            {
                if (int.TryParse(arg.Substring(9), out var h) && h > 0)
                {
                    height = h;
                }
            }
            else if (arg.StartsWith("--id="))
            {
                if (int.TryParse(arg.Substring(5), out var id))
                {
                    instanceId = id;
                }
            }
            else if (arg.StartsWith("--view="))
            {
                var v = arg.Substring(7).ToLower();
                if (v == "scene" || v == "game")
                {
                    view = v;
                }
            }
            else if (!arg.StartsWith("--"))
            {
                targetPath = arg;
            }
        }

        ExecuteAsync(targetPath, instanceId, outputPath, width, height, view).Wait();
    }

    private static async Task ExecuteAsync(string? targetPath, int? instanceId, string? outputPath, int width, int height, string view)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new ScreenshotParameters
            {
                TargetPath = targetPath,
                TargetInstanceId = instanceId,
                OutputPath = outputPath,
                Width = width,
                Height = height,
                View = view
            };

            var response = await connection.SendCommandAsync("capture_screenshot", parameters, ConnectionManager.ScreenshotTimeoutMs);
            if (response == null)
            {
                WriteError("No response from Unity");
                return;
            }

            PrintScreenshotResult(response);
        });
    }

    private static void PrintScreenshotResult(string jsonStr)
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
                    Console.WriteLine($"Screenshot saved: {filePathElem.GetString()}");
                }
                else
                {
                    Console.WriteLine("Screenshot captured successfully");
                }
            }
            else
            {
                // 没有外层包装，直接检查根对象
                if (root.TryGetProperty("file_path", out var filePathElem))
                {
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
