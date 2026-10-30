using System.Text.Json;
using UnityUse.Cli.CliFramework;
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
        usage: "capture_screenshot [target] [--output=PATH] [--id=N] [--view=scene|game] [--timeout=SEC]",
        detailDescription: @"Capture a screenshot of the Unity Scene or Game view.

Parameters:
- target: Target object path or name (optional, Scene view only, focuses camera on this object)
- --output: Output file path (optional, defaults to project Temp directory)
- --id: Target object InstanceId (optional, Scene view only)
- --view: View type - 'scene' or 'game' (default: scene)
- --timeout: Client-side wait in seconds, integer 1-3600 (default 15). Background editors'
  off-screen fallback can exceed the default — extend per call like execute_* --timeout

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
            "--view",
            "--grid", "--at",
            "--timeout"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--grid" };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        string? targetPath = positionals.Count > 0 ? positionals[0] : null;
        int? instanceId = null;
        string view = "scene";
        int? grid = null;
        float? atX = null, atY = null;

        var idStr = GetFlag(flags, "--id", "--instance_id");
        if (!ParseIntFlag(idStr, "--id", ref instanceId)) return;

        // D17a（2026-10-30 评测）：与 execute_* 系参数面对齐——后台编辑器的离屏回退
        // 路径可能超过默认 15s，允许按次延长客户端等待
        var timeoutMs = ParseTimeoutFlagMs(GetFlag(flags, "--timeout"));
        if (timeoutMs < 0) return;

        var outputPath = GetFlag(flags, "--output", "--output_path");

        var viewStr = GetFlag(flags, "--view");
        if (!string.IsNullOrEmpty(viewStr))
        {
            var v = viewStr.Trim().ToLowerInvariant();
            if (v != "scene" && v != "game")
            {
                // 拼错的 view 此前静默保持 scene:请求游戏画面拿到的是编辑器画面
                WriteError($"Invalid value for --view: '{viewStr}' (expected 'scene' or 'game')");
                return;
            }
            view = v;
        }

        if (flags.ContainsKey("--grid"))
        {
            var g = GetFlag(flags, "--grid");
            grid = 0;
            if (!ParseIntFlag(g, "--grid", ref grid)) return;
            if (grid <= 0)
            {
                WriteError($"Invalid value for --grid: '{g}' (expected a positive pixel spacing)");
                return;
            }
        }

        var at = GetFlag(flags, "--at");
        if (!string.IsNullOrEmpty(at))
        {
            var parts = at!.Split(',');
            // InvariantCulture:数值点号在 fr/de 等区域是逗号,当前区域解析会拒绝 "960.5"
            if (parts.Length != 2 ||
                !float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ax) ||
                !float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ay))
            {
                WriteError($"Invalid --at format '{at}'. Expected --at=x,y (e.g. --at=960,540)");
                return;
            }
            atX = ax;
            atY = ay;
        }

        ExecuteAsync(targetPath, instanceId, outputPath, view, grid, atX, atY, timeoutMs).Wait();
    }

    private static async Task ExecuteAsync(string? targetPath, int? instanceId, string? outputPath, string view,
        int? grid, float? atX, float? atY, int timeoutMs)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new ScreenshotParameters
            {
                TargetPath = targetPath,
                TargetInstanceId = instanceId,
                OutputPath = outputPath,
                View = view,
                Grid = grid,
                AtX = atX,
                AtY = atY
            };

            var response = await connection.SendCommandAsync("capture_screenshot", parameters, timeoutMs);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintScreenshotResult(response, connection.IsRemote);
        });
    }

    private static void PrintScreenshotResult(string jsonStr, bool isRemote)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;
        if (ProcessResponse(jsonStr)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // 获取 result 对象
            if (root.TryGetProperty("result", out var result))
            {
                // 检查内层 success（截图命令特有的二级状态）
                if (result.TryGetProperty("success", out var innerSuccess) &&
                    innerSuccess.ValueKind == JsonValueKind.False)
                {
                    if (result.TryGetProperty("error", out var err))
                    {
                        WriteError(err.GetString() ?? "Unknown error", "unity");
                    }
                    else
                    {
                        WriteError("Screenshot failed", "unity");
                    }
                    return;
                }

                // 获取文件路径
                string? filePath = null;
                if (result.TryGetProperty("file_path", out var filePathElem))
                {
                    filePath = filePathElem.GetString();
                }

                // 异步截图（game 视图）的提示信息——文件尚未写盘，需本地校验
                var hasAsyncNote = result.TryGetProperty("message", out var messageElem) &&
                                   messageElem.ValueKind == JsonValueKind.String;
                var asyncNote = hasAsyncNote ? messageElem.GetString() : null;

                if (filePath != null)
                {
                    if (isRemote)
                    {
                        // 远程 Player 的文件路径在远端机器，本地无法 File.Exists 校验
                        Console.WriteLine($"Screenshot saved (remote): {filePath}");
                    }
                    else if (asyncNote != null)
                    {
                        // 异步写盘：本地 poll File.Exists，落盘失败时明确报错（而非误报 "saved"）
                        Console.WriteLine($"Screenshot scheduled (async): {filePath}");
                        Console.WriteLine($"Note: {asyncNote}");
                        if (!WaitForFileWritten(filePath, timeoutSeconds: 10))
                        {
                            var origColor = Console.ForegroundColor;
                            Console.ForegroundColor = ConsoleColor.Yellow;
                            Console.WriteLine($"Warning: file was not written within 10s — the game view may not be rendering frames (editor unfocused/minimized, game view closed). Focus the editor and Game view, then retry.");
                            Console.WriteLine($"Diagnostics: get_logs --filter \"screenshot_gameview finished\" — the editor-side watchdog reports a timeout with paused/focused state, or a completion marker with frame metadata (frame_before/frame_after).");
                            Console.ForegroundColor = origColor;
                        }
                        else
                        {
                            Console.WriteLine($"Screenshot saved: {filePath}");
                        }
                    }
                    else
                    {
                        Console.WriteLine($"Screenshot saved: {filePath}");
                    }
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

    /// <summary>
    /// 轮询本地文件是否落盘——game 视图截图由 Unity 帧末异步写入，
    /// 编辑器失焦/最小化时帧回调可能不触发，文件永不生成。
    /// 返回 true 表示已写入；false 表示超时未出现（调用方应给出明确告警）。
    /// </summary>
    private static bool WaitForFileWritten(string path, int timeoutSeconds)
    {
        // 首次出现即可（非零字节）——避免抓到半写状态
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < timeoutSeconds)
        {
            try
            {
                if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 0)
                    return true;
            }
            catch { /* 文件被占用等瞬时状态，继续轮询 */ }
            System.Threading.Thread.Sleep(300);
        }
        return false;
    }
}
