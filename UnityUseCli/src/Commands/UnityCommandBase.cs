using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Cli.Services;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// Base class for Unity commands, providing common connection and command logic
/// </summary>
public abstract class UnityCommandBase : Command
{
    protected static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true
    };

    protected UnityCommandBase(string name, string description, string usage,
        Func<string[], bool> validator, Action<string[]> action, string? detailDescription = null, string? alias = null)
        : base(name, description, usage, validator, action, detailDescription, alias)
    {
    }

    /// <summary>
    /// Execute a command that requires connection (with return value)
    /// If no connection configured, auto-connects if exactly one Unity instance is available
    /// </summary>
    protected static async Task<T?> ExecuteWithConnectionAsync<T>(Func<ConnectionManager, Task<T?>> action)
    {
        var (pipeName, isAutoConnect) = await GetPipeNameAsync();
        if (pipeName == null) return default;

        using var connection = new ConnectionManager();
        var result = await connection.ConnectAsync(pipeName);
        if (!result.Success)
        {
            WriteError($"Connection failed: {result.Error}");
            return default;
        }

        if (isAutoConnect)
        {
            PrintConnectionInfo(result);
        }

        try
        {
            return await action(connection);
        }
        finally
        {
            await connection.DisconnectAsync();
        }
    }

    /// <summary>
    /// Execute a command that requires connection
    /// If no connection configured, auto-connects if exactly one Unity instance is available
    /// </summary>
    protected static async Task ExecuteWithConnectionAsync(Func<ConnectionManager, Task> action)
    {
        var (pipeName, isAutoConnect) = await GetPipeNameAsync();
        if (pipeName == null) return;

        using var connection = new ConnectionManager();
        try
        {
            var result = await connection.ConnectAsync(pipeName);
            if (!result.Success)
            {
                WriteError($"Connection failed: {result.Error}");
                Environment.Exit(1);
                return;
            }

            if (isAutoConnect)
            {
                PrintConnectionInfo(result);
            }

            await action(connection);
        }
        catch (Exception ex)
        {
            WriteError(ex.Message);
            Environment.Exit(1);
        }
        finally
        {
            await connection.DisconnectAsync();
        }
    }

    /// <summary>
    /// Get pipe name from config or auto-detect
    /// </summary>
    private static Task<(string? PipeName, bool IsAutoConnect)> GetPipeNameAsync()
    {
        var configuredPipeName = ConfigManager.LoadConnection();

        // Scan available pipes to verify or find connection
        using var connection = new ConnectionManager();
        var availablePipes = connection.ScanPipes().ToList();

        if (!string.IsNullOrEmpty(configuredPipeName))
        {
            // Check if configured pipe still exists
            if (availablePipes.Any(p => p.Name == configuredPipeName))
            {
                return Task.FromResult<(string?, bool)>((configuredPipeName, false));
            }

            // Configured pipe no longer exists, try to find new one
            Console.WriteLine($"Previously connected Unity instance is no longer available.");
            ConfigManager.ClearConnection();
        }

        // Auto-connect if no valid connection
        var pipeName = TryAutoConnectWithPipes(availablePipes);
        return Task.FromResult<(string?, bool)>((pipeName, pipeName != null));
    }

    /// <summary>
    /// Try to auto-connect using pre-scanned pipes
    /// </summary>
    private static string? TryAutoConnectWithPipes(List<PipeInfo> pipes)
    {
        if (pipes.Count == 0)
        {
            WriteError("No Unity instances found. Run 'pair' command first.");
            return null;
        }

        if (pipes.Count > 1)
        {
            WriteError($"Multiple Unity instances found ({pipes.Count}). Run 'pair' command to select one.");
            return null;
        }

        // Exactly one instance, auto-connect
        var pipeName = pipes[0].Name;
        Console.WriteLine($"Auto-connecting to: {pipes[0].ProjectName}");

        // Save connection for future use
        ConfigManager.SaveConnection(pipeName);

        return pipeName;
    }

    /// <summary>
    /// Print connection info after successful connect
    /// </summary>
    private static void PrintConnectionInfo(ConnectResult result)
    {
        if (!string.IsNullOrEmpty(result.UnityVersion))
        {
            Console.WriteLine($"Unity version: {result.UnityVersion}");
        }
        if (!string.IsNullOrEmpty(result.RenderPipeline))
        {
            Console.WriteLine($"Render pipeline: {result.RenderPipeline}");
        }
        if (!string.IsNullOrEmpty(result.CurrentScene))
        {
            Console.WriteLine($"Current scene: {result.CurrentScene}");
        }
        if (result.IsPlaying)
        {
            Console.WriteLine($"Play mode: Playing");
        }
    }

    /// <summary>
    /// Output JSON result
    /// </summary>
    protected static void WriteJson(object? obj)
    {
        if (obj == null)
        {
            Console.WriteLine("null");
            return;
        }

        var json = JsonSerializer.Serialize(obj, JsonOptions);
        Console.WriteLine(json);
    }

    /// <summary>
    /// Output error message
    /// </summary>
    protected static void WriteError(string message)
    {
        var originalColor = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"Error: {message}");
        Console.ForegroundColor = originalColor;
    }

    /// <summary>
    /// Check if JSON response contains an error and write it. Returns true if error found.
    /// </summary>
    protected static bool CheckAndWriteError(string jsonStr)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // Check for error at root level: {"success": false, "error": {...}}
            if (root.TryGetProperty("success", out var successElem) &&
                successElem.ValueKind == JsonValueKind.False)
            {
                if (root.TryGetProperty("error", out var errorObj))
                {
                    string message;
                    if (errorObj.ValueKind == JsonValueKind.Object)
                    {
                        message = GetStringProperty(errorObj, "message") ?? "Unknown error";
                    }
                    else if (errorObj.ValueKind == JsonValueKind.String)
                    {
                        message = errorObj.GetString() ?? "Unknown error";
                    }
                    else
                    {
                        message = "Unknown error";
                    }
                    WriteError(message);
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Get string property from JSON element
    /// </summary>
    protected static string? GetStringProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }
        return null;
    }

    /// <summary>
    /// Get boolean property from JSON element
    /// </summary>
    protected static bool GetBoolProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop))
        {
            return prop.ValueKind == JsonValueKind.True;
        }
        return false;
    }

    /// <summary>
    /// Get nullable boolean property from JSON element
    /// </summary>
    protected static bool? GetNullableBoolProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.True) return true;
            if (prop.ValueKind == JsonValueKind.False) return false;
            if (prop.ValueKind == JsonValueKind.Null) return null;
        }
        return null;
    }

    /// <summary>
    /// Get integer property from JSON element
    /// </summary>
    protected static int GetIntProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number)
        {
            return prop.GetInt32();
        }
        return 0;
    }
}
