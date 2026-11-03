using System.IO;
using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// execute_script command - Execute C# style scripts
/// </summary>
public class ExecuteScriptCommand : UnityCommandBase
{
    public ExecuteScriptCommand() : base(
        name: "execute_script",
        alias:"exec",
        description: "Execute C# style scripts to operate on Unity instance",
        usage: "execute_script <script_path> [--context <path>] [--args <json> | --args-file <path>] [--delete-on-success] [--timeout=SEC]",
        detailDescription: @"Execute C# style scripts to operate Unity instance.

Parameters:
- script_path: Path to .ucmd script file (required)
- context: Context object path for variable 'self' binding (optional)
- args: JSON object with script arguments (optional)
- args-file: Path to a JSON file with script arguments (optional)
- delete-on-success: Delete script after successful execution (optional)
- timeout: Client-side wait in seconds, 1-3600, default 30. The editor BLOCKS while the
  script runs synchronously — this only extends how long the client waits (optional)

Note on --args vs --args-file:
  Windows command-line argument parsing (CommandLineToArgvW) consumes backslashes
  before quotes (\"" -> ""), so a JSON value containing nested escaped quotes (e.g.
  an addon parameter whose value is itself a JSON string) cannot be reliably passed
  via --args. Use --args-file to pass such JSON from a file, avoiding shell escaping
  entirely. If both are given, --args-file takes precedence.

Examples:
- execute_script test.ucmd
- execute_script temp.ucmd --delete-on-success
- execute_script create_cube.ucmd --context ""Root/MyObject""
- execute_script create_game_object.ucmd --args '{""name"":""Enemy"",""position"":{""x"":10,""y"":0,""z"":5}}'
- execute_script create_game_object.ucmd --args-file args.json",
        validator: args => args.Length >= 1,
        action: ExecuteScript)
    {
    }

    private static void ExecuteScript(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("Usage: execute_script <script_path> [--context <path>] [--args <json> | --args-file <path>] [--delete-on-success[=true|false]]");
            Console.WriteLine("Example: execute_script test.ucmd");
            Console.WriteLine("         execute_script addon.ucmd --args '{\"name\":\"Test\"}'");
            Console.WriteLine("         execute_script addon.ucmd --args-file args.json");
            Console.WriteLine("         execute_script temp.ucmd --delete-on-success=false  (keep the script file)");
            return;
        }

        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--context", "--context_object_path",
            "--args", "--args-file", "--args_file",
            "--delete-on-success", "--delete_on_success",
            "--timeout"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--delete-on-success", "--delete_on_success"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        if (positionals.Count == 0)
        {
            WriteError("Missing required parameter: <script_path>");
            return;
        }

        var scriptPath = positionals[0];
        string? contextPath = GetFlag(flags, "--context", "--context_object_path");
        string? argsFile = GetFlag(flags, "--args-file", "--args_file");
        string? argsJson = GetFlag(flags, "--args");
        bool deleteOnSuccess = GetBoolFlag(flags, "--delete-on-success", "--delete_on_success");
        var timeoutMs = ParseTimeoutFlagMs(GetFlag(flags, "--timeout"));
        if (timeoutMs < 0) return;

        // --args-file 优先于 --args：从文件读取 JSON，彻底绕开 Windows 命令行对反斜杠+引号的转义消费
        if (!string.IsNullOrEmpty(argsFile))
        {
            try
            {
                argsJson = File.ReadAllText(argsFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                WriteError($"Failed to read --args-file '{argsFile}': {ex.Message}");
                return;
            }
        }

        // Parse args JSON to dictionary
        Dictionary<string, object>? scriptArgs = null;
        if (!string.IsNullOrEmpty(argsJson))
        {
            try
            {
                // 先直接解析原始 JSON：标准 JSON 自身已支持内嵌转义引号（如 fields_json 值本身是 JSON 字符串）。
                // 从 --args-file 读入的内容或 MCP 转发的标准 JSON 走这条路径，保持 \" 不被破坏。
                scriptArgs = JsonSerializer.Deserialize<Dictionary<string, object>>(argsJson);
            }
            catch (JsonException)
            {
                // Fallback：原始解析失败时，尝试 Normalize 处理 PowerShell/CMD 命令行的外层引号风格
                // （如 '{\"name\":\"X\"}' 或 "{\"name\":\"X\"}"），再解析一次。
                try
                {
                    var normalized = NormalizeJsonArgs(argsJson);
                    scriptArgs = JsonSerializer.Deserialize<Dictionary<string, object>>(normalized);
                }
                catch (JsonException ex)
                {
                    WriteError($"Invalid JSON for --args: {ex.Message}");
                    WriteError($"Received: {argsJson}");
                    return;
                }
            }
        }

        // Execute script
        ExecuteAsync(scriptPath, contextPath, scriptArgs, deleteOnSuccess, timeoutMs).Wait();
    }

    private static async Task ExecuteAsync(string scriptPath, string? contextPath, Dictionary<string, object>? args, bool deleteOnSuccess, int timeoutMs)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new ExecuteScriptParameters
            {
                ScriptPath = scriptPath,
                ContextObjectPath = contextPath,
                Args = args,
                DeleteOnSuccess = deleteOnSuccess
            };

            var response = await connection.SendCommandAsync("execute_script", parameters, timeoutMs);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintScriptResult(response);
        });
    }

    /// <summary>
    /// execute_script / execute_code / execute_stdin 共用的结果打印（output/objects/return_value/
    /// unity_console_errors/errors/llm_hints 全套）。
    /// </summary>
    private static void PrintPersistenceNotice(JsonElement result)
    {
        if (result.TryGetProperty("play_session_only", out var playOnly) &&
            playOnly.ValueKind == JsonValueKind.True &&
            result.TryGetProperty("persistence_note", out var note) &&
            note.ValueKind == JsonValueKind.String)
        {
            Console.WriteLine($"\nPlay session only: {note.GetString()}");
        }
    }

    internal static void PrintScriptResult(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr))
        {
            // JSON 模式：stdout 必须保持单一可解析文档，脚本级失败（外层 success=true 但
            // result.success=false）以非零退出码标记（2026-10 评测：shell 层此前无法用退出码判成败）
            if (LooksLikeScriptFailure(jsonStr)) Environment.ExitCode = ExitCodes.Unity;
            return;
        }
        if (ProcessResponse(jsonStr)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (root.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object)
            {
                var success = false;
                if (result.TryGetProperty("success", out var successElem))
                {
                    success = successElem.ValueKind == JsonValueKind.True;
                }

                if (success)
                {
                    Console.WriteLine("Script executed successfully.");
                    PrintPersistenceNotice(result);

                    // Navigate to nested result data for output/objects
                    JsonElement resultData = default;
                    bool hasResultData = result.TryGetProperty("data", out resultData) &&
                        resultData.ValueKind == JsonValueKind.Object;

                    // Print output
                    JsonElement outputElem = default;
                    bool hasOutput = hasResultData &&
                        resultData.TryGetProperty("output", out outputElem) &&
                        outputElem.ValueKind == JsonValueKind.Array;

                    if (hasOutput)
                    {
                        var outputList = outputElem.EnumerateArray()
                            .Select(o => o.GetString())
                            .Where(s => !string.IsNullOrEmpty(s))
                            .ToList();

                        if (outputList.Count > 0)
                        {
                            Console.WriteLine("\nOutput:");
                            foreach (var line in outputList)
                            {
                                Console.WriteLine($"  {line}");
                            }
                        }
                        else
                        {
                            // 显式提示无输出，让 agent 能区分"脚本没打日志"和"输出被吞"
                            Console.WriteLine("\nOutput: (none — script ran but log()/print() was not reached)");
                        }

                        // 输出超上限被丢弃（脚本正常执行完，只是 log 行数/体积超过捕获预算）
                        var outputTruncated = GetIntProperty(resultData, "output_truncated");
                        if (outputTruncated > 0)
                            Console.WriteLine($"  (+{outputTruncated} more output lines not captured — per-script capture cap reached; narrow the logging to see all)");
                    }

                    // Print objects
                    JsonElement objectsElem = default;
                    bool hasObjects = hasResultData &&
                        resultData.TryGetProperty("objects", out objectsElem) &&
                        objectsElem.ValueKind == JsonValueKind.Array;

                    if (hasObjects)
                    {
                        var objList = objectsElem.EnumerateArray().ToList();
                        if (objList.Count > 0)
                        {
                            Console.WriteLine($"\nObjects ({objList.Count}):");
                            foreach (var obj in objList)
                            {
                                var name = GetStringProperty(obj, "name") ?? "?";
                                var path = GetStringProperty(obj, "path") ?? "?";
                                Console.WriteLine($"  - {name} ({path})");
                            }

                            // 记录超上限被丢弃（对象已真实创建，只是不进列表）
                            var objectsTruncated = GetIntProperty(resultData, "objects_truncated");
                            if (objectsTruncated > 0)
                                Console.WriteLine($"  (+{objectsTruncated} more objects created but not listed — tracking cap reached)");
                        }
                    }

                    // Print result data (return value)
                    if (hasResultData)
                    {
                        if ((resultData.TryGetProperty("return_value", out var returnValue) ||
                             resultData.TryGetProperty("returnValue", out returnValue)) &&
                            returnValue.ValueKind != JsonValueKind.Null &&
                            returnValue.ValueKind != JsonValueKind.Undefined)
                        {
                            Console.WriteLine($"\nReturn value: {returnValue}");
                        }

                        // Unity Console 错误（脚本执行期间 Unity 内部 API 拒绝操作，如保存含 missing script 的 prefab）
                        if (resultData.TryGetProperty("unity_console_errors", out var unityErrorsElem) &&
                            unityErrorsElem.ValueKind == JsonValueKind.Array)
                        {
                            var unityErrors = unityErrorsElem.EnumerateArray()
                                .Select(e => e.GetString())
                                .Where(s => !string.IsNullOrEmpty(s))
                                .ToList();
                            if (unityErrors.Count > 0)
                            {
                                // 用警告色高亮——脚本逻辑成功了，但 Unity 拒绝了某个操作
                                var origColor = Console.ForegroundColor;
                                Console.ForegroundColor = ConsoleColor.Yellow;
                                Console.WriteLine($"\nUnity console errors ({unityErrors.Count}) — script ran but Unity rejected an operation:");
                                foreach (var e in unityErrors)
                                {
                                    Console.WriteLine($"  ! {e}");
                                }
                                Console.ForegroundColor = origColor;
                            }
                        }
                    }
                }
                else
                {
                    Console.WriteLine("Script execution failed.");
                    PrintPersistenceNotice(result);

                    // 脚本级失败 → 非零退出码（shell 层判定用；stdout 文本结构不变，纯增量）
                    Environment.ExitCode = ExitCodes.Unity;

                    // 失败前已打印的 log() 输出按成功同款格式保留（2026-10 评测：侦察脚本打印
                    // 半份发现后崩溃，诊断信息曾随失败全丢）。展示上限 200 行防管道膨胀——
                    // 完整缓冲仍按执行器预算（MaxOutputEntries=500）在 JSON 字段里。
                    if (result.TryGetProperty("data", out var failData) && failData.ValueKind == JsonValueKind.Object &&
                        failData.TryGetProperty("output", out var failOut) && failOut.ValueKind == JsonValueKind.Array)
                    {
                        var outLines = failOut.EnumerateArray()
                            .Select(o => o.GetString())
                            .Where(l => !string.IsNullOrEmpty(l))
                            .ToList();
                        var shown = outLines.Take(200).ToList();
                        if (shown.Count > 0)
                        {
                            Console.WriteLine("\nOutput (printed before the failure):");
                            foreach (var l in shown)
                                Console.WriteLine($"  {l}");
                            if (outLines.Count > shown.Count)
                                Console.WriteLine($"  ... (+{outLines.Count - shown.Count} more output lines)");
                        }
                        if (failData.TryGetProperty("output_truncated", out var truncElem) &&
                            truncElem.ValueKind == JsonValueKind.Number && truncElem.GetInt32() > 0)
                        {
                            Console.WriteLine($"  (output_truncated: {truncElem.GetInt32()} lines dropped by the output budget during execution)");
                        }

                        // D4-b（2026-10-29 评测）：失败前已创建/修改的 GameObject 与 Output 节
                        // 同款披露——JSON 模式在信封原字段里本就完整，文本模式此前缺失；
                        // 非 GameObject 创建物（SO 等）经 llm_hints 的 LAST_CREATED_OBJECTS 披露
                        if (failData.TryGetProperty("objects", out var failObjs) && failObjs.ValueKind == JsonValueKind.Array)
                        {
                            var objEntries = failObjs.EnumerateArray().ToList();
                            if (objEntries.Count > 0)
                            {
                                var shownObjs = objEntries.Take(20).ToList();
                                Console.WriteLine("\nObjects (created/modified before the failure):");
                                foreach (var o in shownObjs)
                                    Console.WriteLine($"  {GetStringProperty(o, "name")} ({GetStringProperty(o, "path")}, id={GetIntProperty(o, "instance_id")})");
                                if (objEntries.Count > shownObjs.Count)
                                    Console.WriteLine($"  ... (+{objEntries.Count - shownObjs.Count} more objects)");
                                if (failData.TryGetProperty("objects_truncated", out var objTrunc) &&
                                    objTrunc.ValueKind == JsonValueKind.Number && objTrunc.GetInt32() > 0)
                                    Console.WriteLine($"  (objects_truncated: {objTrunc.GetInt32()} creations not listed by the 200-entry budget)");
                            }
                        }
                    }

                    // Print errors (supports both "errors" array and "error" singular object)
                    List<JsonElement> errorList = new();
                    if (result.TryGetProperty("errors", out var errorsElem) &&
                        errorsElem.ValueKind == JsonValueKind.Array)
                    {
                        errorList = errorsElem.EnumerateArray().ToList();
                    }
                    else if (result.TryGetProperty("error", out var errorElem) &&
                             errorElem.ValueKind == JsonValueKind.Object)
                    {
                        errorList.Add(errorElem);
                    }

                    if (errorList.Count > 0)
                    {
                        Console.WriteLine("\nErrors:");
                        foreach (var errorItem in errorList)
                        {
                            var line = GetIntProperty(errorItem, "line");
                            var column = GetIntProperty(errorItem, "column");
                            var message = GetStringProperty(errorItem, "message") ?? "Unknown error";
                            var stackTrace = GetStringProperty(errorItem, "stack_trace") ?? GetStringProperty(errorItem, "stackTrace");
                            var code = GetStringProperty(errorItem, "code");

                            var location = line > 0 ? $"Line {line}" : "";
                            if (column > 0) location += $", Column {column}";
                            if (!string.IsNullOrEmpty(location))
                                Console.WriteLine($"  {location}: {message}");
                            else
                                Console.WriteLine($"  {message}");

                            if (!string.IsNullOrEmpty(code))
                                Console.WriteLine($"    Code: {code}");
                            if (!string.IsNullOrEmpty(stackTrace))
                                Console.WriteLine($"    {stackTrace}");

                            var variableDump = GetStringProperty(errorItem, "variable_dump");
                            if (!string.IsNullOrEmpty(variableDump))
                            {
                                Console.WriteLine($"    Variables:");
                                foreach (var dumpLine in variableDump.Split('\n'))
                                {
                                    Console.WriteLine($"      {dumpLine.TrimEnd()}");
                                }
                            }
                        }
                    }
                }

                // Print llm_hints (returned for both success and failure)
                if (result.TryGetProperty("llm_hints", out var hintsElem) &&
                    hintsElem.ValueKind == JsonValueKind.Array)
                {
                    var hints = hintsElem.EnumerateArray().ToList();
                    if (hints.Count > 0)
                    {
                        Console.WriteLine("\nHints:");
                        foreach (var hint in hints)
                        {
                            var code = GetStringProperty(hint, "code") ?? "";
                            var message = GetStringProperty(hint, "message") ?? "";
                            var suggestion = GetStringProperty(hint, "suggestion") ?? "";
                            Console.WriteLine($"  [{code}] {message}");
                            if (!string.IsNullOrEmpty(suggestion))
                                Console.WriteLine($"    → {suggestion}");
                        }
                    }
                }
            }
            else
            {
                Console.WriteLine(doc.RootElement.ToString());
            }
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }

    private static string? GetStringValue(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }
        return null;
    }

    private static int GetIntValue(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number)
        {
            return prop.GetInt32();
        }
        return 0;
    }

    /// <summary>从原文判定脚本级失败：外层 success=true 但 result.success=false（脚本执行失败）。</summary>
    private static bool LooksLikeScriptFailure(string jsonStr)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            return doc.RootElement.TryGetProperty("result", out var r)
                   && r.ValueKind == JsonValueKind.Object
                   && r.TryGetProperty("success", out var s)
                   && s.ValueKind == JsonValueKind.False;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Normalize JSON args string from various PowerShell/CMD quoting styles
    /// （execute_script / execute_code / execute_stdin 共用）
    /// </summary>
    internal static string NormalizeJsonArgs(string argsJson)
    {
        argsJson = argsJson.Trim();

        // 1. Remove outer single quotes: '{"name":"Enemy"}' -> {"name":"Enemy"}
        if (argsJson.StartsWith('\'') && argsJson.EndsWith('\''))
        {
            argsJson = argsJson[1..^1];
        }
        // 2. Remove outer double quotes: "{\"name\":\"Enemy\"}" -> {\"name\":\"Enemy\"}
        else if (argsJson.StartsWith('"') && argsJson.EndsWith('"'))
        {
            argsJson = argsJson[1..^1];
        }

        // 3. Unescape backslash-escaped quotes (PowerShell style): {\"name\":\"Enemy\"} -> {"name":"Enemy"}
        argsJson = argsJson.Replace("\\\"", "\"");

        return argsJson;
    }
}
