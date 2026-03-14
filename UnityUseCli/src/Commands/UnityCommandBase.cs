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
        Func<string[], bool> validator, Action<string[]> action)
        : base(name, description, usage, validator, action)
    {
    }

    /// <summary>
    /// Execute a command that requires connection (with return value)
    /// </summary>
    protected static async Task<T?> ExecuteWithConnectionAsync<T>(Func<ConnectionManager, Task<T?>> action)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("Unity connection not configured. Run 'connect' command first.");
            Environment.Exit(3);
            return default;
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
    /// </summary>
    protected static async Task ExecuteWithConnectionAsync(Func<ConnectionManager, Task> action)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("Unity connection not configured. Run 'connect' command first.");
            Environment.Exit(3);
            return;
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
}
