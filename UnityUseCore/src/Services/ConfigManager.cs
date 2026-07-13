using System.Text.Json;

namespace UnityUse.Core.Services;

/// <summary>
/// 连接配置（支持 NamedPipe 和 TCP 两种格式）
/// </summary>
public class ConnectionConfig
{
    /// <summary>管道名称（NamedPipe）或 host:port 字符串（TCP）</summary>
    public string Name { get; set; } = "";
    /// <summary>TCP 主机（仅 TCP 连接时非空）</summary>
    public string? Host { get; set; }
    /// <summary>TCP 端口（仅 TCP 连接时非空）</summary>
    public int? Port { get; set; }

    public bool IsTcp => !string.IsNullOrEmpty(Host) && Port.HasValue;

    /// <summary>
    /// 从原始字符串创建配置（兼容旧格式：纯管道名 或 host:port）
    /// </summary>
    public static ConnectionConfig Parse(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return new ConnectionConfig();

        // host:port 格式
        if (raw.Contains(":"))
        {
            var parts = raw.Split(':');
            if (parts.Length == 2 && int.TryParse(parts[1], out var port))
            {
                return new ConnectionConfig { Name = raw, Host = parts[0], Port = port };
            }
        }

        // 纯管道名
        return new ConnectionConfig { Name = raw };
    }

    public override string ToString() => Name;
}

/// <summary>
/// 配置管理器 - 管理 Unity 连接配置
/// MCP Server 和 CLI 共享此配置。
/// 向后兼容：旧格式（纯文本管道名）和新格式（JSON）都能读。
/// </summary>
public static class ConfigManager
{
    private const string ConfigDir = ".unityuse";
    private const string ConfigFile = "connection";

    public static string GetConfigPath()
    {
        return Path.Combine(Directory.GetCurrentDirectory(), ConfigDir, ConfigFile);
    }

    /// <summary>
    /// 读取连接配置。自动检测格式：
    /// - 旧格式（纯文本管道名）→ 返回 ConnectionConfig{Name=pipeName}
    /// - 新格式（JSON）→ 解析为 ConnectionConfig
    /// </summary>
    public static ConnectionConfig? LoadConnection()
    {
        var configPath = GetConfigPath();
        if (!File.Exists(configPath)) return null;

        var content = File.ReadAllText(configPath).Trim();
        if (string.IsNullOrEmpty(content)) return null;

        // 检测是否是 JSON（以 { 开头）
        if (content.StartsWith("{"))
        {
            try
            {
                return JsonSerializer.Deserialize<ConnectionConfig>(content, JsonOptions);
            }
            catch
            {
                // JSON 解析失败，回退到旧格式
            }
        }

        // 旧格式：纯文本管道名（或 host:port）
        return ConnectionConfig.Parse(content);
    }

    /// <summary>
    /// 保存连接配置（JSON 格式）
    /// </summary>
    public static void SaveConnection(ConnectionConfig config)
    {
        var configPath = GetConfigPath();
        var configDir = Path.GetDirectoryName(configPath)!;
        if (!Directory.Exists(configDir))
            Directory.CreateDirectory(configDir);

        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(configPath, json);
    }

    /// <summary>
    /// 保存连接（从字符串推断格式，兼容旧调用方）
    /// </summary>
    public static void SaveConnection(string name)
    {
        SaveConnection(ConnectionConfig.Parse(name));
    }

    public static void ClearConnection()
    {
        var configPath = GetConfigPath();
        if (File.Exists(configPath))
            File.Delete(configPath);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false
    };
}
