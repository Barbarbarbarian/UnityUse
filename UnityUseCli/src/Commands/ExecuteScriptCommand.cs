using System.Text.Json;
using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// execute_script command - Execute C# style scripts
/// </summary>
public class ExecuteScriptCommand : UnityCommandBase
{
    public ExecuteScriptCommand() : base(
        name: "execute_script",
        description: "Execute C# style scripts to operate on Unity instance",
        usage: "execute_script <script_path> [--context <path>] [--delete-on-success]",
        detailDescription: @"Execute C# style scripts to operate Unity instance.

Parameters:
- script_path: Path to .ucmd script file (required)
- context: Context object path for variable 'self' binding (optional)
- delete-on-success: Delete script after successful execution (optional)

Examples:
- execute_script test.ucmd                     # Execute test.ucmd script
- execute_script temp.ucmd --delete-on-success  # Execute and delete temp script
- execute_script create_cube.ucmd --context ""Root/MyObject""  # With context object",
        validator: args => args.Length >= 1,
        action: ExecuteScript)
    {
    }

    private static void ExecuteScript(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("Usage: execute_script <script_path> [--context <path>] [--delete-on-success]");
            Console.WriteLine("Example: execute_script test.ucmd");
            return;
        }

        // Parse arguments
        var scriptPath = args[0];
        string? contextPath = null;
        bool deleteOnSuccess = false;

        // Parse from second argument
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--context" && i + 1 < args.Length)
            {
                contextPath = args[i + 1];
                i++;
            }
            else if (args[i] == "--delete-on-success")
            {
                deleteOnSuccess = true;
            }
        }

        // Execute script
        ExecuteAsync(scriptPath, contextPath, deleteOnSuccess).Wait();
    }

    private static async Task ExecuteAsync(string scriptPath, string? contextPath, bool deleteOnSuccess)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("Unity connection not configured. Run 'connect' command first.");
            Environment.Exit(3);
            return;
        }

        using var connection = new ConnectionManager();
        var result = await connection.ConnectAsync(pipeName);
        if (!result.Success)
        {
            WriteError($"Connection failed: {result.Error}");
            return;
        }

        var parameters = new ExecuteScriptParameters
        {
            ScriptPath = scriptPath,
            ContextObjectPath = contextPath,
            DeleteOnSuccess = deleteOnSuccess
        };

        var response = await connection.SendCommandAsync("execute_script", parameters);
        if (response == null)
        {
            WriteError("No response from Unity");
            return;
        }

        PrintScriptResult(response);
        await connection.DisconnectAsync();
    }

    private static void PrintScriptResult(string jsonStr)
    {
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

                    // Print output
                    if (result.TryGetProperty("output", out var output) &&
                        output.ValueKind == JsonValueKind.Array)
                    {
                        var outputList = output.EnumerateArray()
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
                    }

                    // Print objects
                    if (result.TryGetProperty("objects", out var objects) &&
                        objects.ValueKind == JsonValueKind.Array)
                    {
                        var objList = objects.EnumerateArray().ToList();
                        if (objList.Count > 0)
                        {
                            Console.WriteLine($"\nObjects ({objList.Count}):");
                            foreach (var obj in objList)
                            {
                                var name = GetStringProperty(obj, "name") ?? "?";
                                var path = GetStringProperty(obj, "path") ?? "?";
                                Console.WriteLine($"  - {name} ({path})");
                            }
                        }
                    }

                    // Print result data
                    if (result.TryGetProperty("result", out var resultData) &&
                        resultData.ValueKind == JsonValueKind.Object)
                    {
                        if (resultData.TryGetProperty("returnValue", out var returnValue) &&
                            returnValue.ValueKind != JsonValueKind.Null &&
                            returnValue.ValueKind != JsonValueKind.Undefined)
                        {
                            Console.WriteLine($"\nReturn value: {returnValue}");
                        }
                    }
                }
                else
                {
                    Console.WriteLine("Script execution failed.");

                    // Print errors
                    if (result.TryGetProperty("errors", out var errors) &&
                        errors.ValueKind == JsonValueKind.Array)
                    {
                        var errorList = errors.EnumerateArray().ToList();
                        if (errorList.Count > 0)
                        {
                            Console.WriteLine("\nErrors:");
                            foreach (var error in errorList)
                            {
                                var line = GetIntProperty(error, "line");
                                var column = GetIntProperty(error, "column");
                                var message = GetStringProperty(error, "message") ?? "Unknown error";
                                var stackTrace = GetStringProperty(error, "stackTrace");

                                Console.WriteLine($"  Line {line}, Column {column}: {message}");
                                if (!string.IsNullOrEmpty(stackTrace))
                                {
                                    Console.WriteLine($"    {stackTrace}");
                                }
                            }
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

    private static string? GetStringProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }
        return null;
    }

    private static int GetIntProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number)
        {
            return prop.GetInt32();
        }
        return 0;
    }
}
