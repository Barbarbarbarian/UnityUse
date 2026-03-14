using System.Text.Json;
using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// Unity 命令基类， 提供连接和发送命令的通用逻辑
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
    /// 执行需要连接的命令（带返回值)
    /// </summary>
    protected static async Task<T?> ExecuteWithConnectionAsync<T>(Func<ConnectionManager, Task<T?>> action)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("未配置 Unity 连接。请先运行 'connect' 命令");
            Environment.Exit(3);
            return default;
        }

        using var connection = new ConnectionManager();
        var result = await connection.ConnectAsync(pipeName);
        if (!result.Success)
        {
            WriteError($"连接失败: {result.Error}");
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
    /// 执行需要连接的命令
    /// </summary>
    protected static async Task ExecuteWithConnectionAsync(Func<ConnectionManager, Task> action)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("未配置 Unity 连接。请先运行 'connect' 命令");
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
            WriteError($"连接错误: {ex.Message}");
            Environment.Exit(1);
        }
        finally
        {
            await connection.DisconnectAsync();
        }
    }

    /// <summary>
    /// 输出 JSON 结果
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
    /// 输出错误信息
    /// </summary>
    protected static void WriteError(string message)
    {
        var originalColor = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"错误: {message}");
        Console.ForegroundColor = originalColor;
    }
}
