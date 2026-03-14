using System.Text.Json;
using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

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
        Func<string[], bool> validator, Action<string[]> action, string? detailDescription = null)
        : base(name, description, usage, validator, action, detailDescription)
    {
    }

    /// <summary>
    /// Execute a command that requires connection (with return value)
    /// If no connection configured, auto-connects if exactly one Unity instance is available
    /// </summary>
    protected static async Task<T?> ExecuteWithConnectionAsync<T>(Func<ConnectionManager, Task<T?>> action)
    {
        var pipeName = ConfigManager.LoadConnection();

        // Auto-connect if no connection configured
        if (string.IsNullOrEmpty(pipeName))
        {
            pipeName = await TryAutoConnectAsync();
            if (pipeName == null)
            {
                return default;
            }
        }

        using var connection = new ConnectionManager();
        var result = await connection.ConnectAsync(pipeName);
        if (!result.Success)
        {
            WriteError($"Connection failed: {result.Error}");
            return default;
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
        var pipeName = ConfigManager.LoadConnection();

        // Auto-connect if no connection configured
        if (string.IsNullOrEmpty(pipeName))
        {
            pipeName = await TryAutoConnectAsync();
            if (pipeName == null)
            {
                return;
            }
        }

        using var connection = new ConnectionManager();
        try
        {
            await connection.ConnectAsync(pipeName);
            await action(connection);
        }
        catch (Exception ex)
        {
            WriteError($"Connection error: {ex.Message}");
            Environment.Exit(1);
        }
        finally
        {
            await connection.DisconnectAsync();
        }
    }

    /// <summary>
    /// Try to auto-connect if exactly one Unity instance is available
    /// Returns the pipe name if successful, null otherwise
    /// </summary>
    private static async Task<string?> TryAutoConnectAsync()
    {
        using var connection = new ConnectionManager();
        var pipes = connection.ScanPipes().ToList();

        if (pipes.Count == 0)
        {
            WriteError("No Unity instances found. Run 'connect' command first.");
            return null;
        }

        if (pipes.Count > 1)
        {
            WriteError($"Multiple Unity instances found ({pipes.Count}). Run 'connect' command to select one.");
            return null;
        }

        // Exactly one instance, auto-connect
        var pipeName = pipes[0].Name;
        Console.WriteLine($"Auto-connecting to: {pipes[0].ProjectName} ({pipeName})");

        // Save connection for future use
        ConfigManager.SaveConnection(pipeName);

        return pipeName;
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
