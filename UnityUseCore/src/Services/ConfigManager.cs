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

    /// <summary>配对令牌明文（2026-10-27）：仅 TCP 连接受保护 Player 时使用；
    /// 明文只存在本文件（.unityuse/ 已提示加入 .gitignore），线缆上只有一次性 proof。</summary>
    public string? Token { get; set; }

    /// <summary>Unity 工程根目录（2026-10-27 路径寻址）：管道名自愈（PairingPolicy.ReresolveConfig）
    /// 与按路径寻址的锚点；旧配置文件无此字段 = null。Runtime Player 为构建产物路径。</summary>
    public string? ProjectPath { get; set; }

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
        ConnectionConfig? cfg;
        TryLoadConnection(out cfg, out _);
        return cfg;
    }

    /// <summary>
    /// 读取连接配置并区分"没有文件"与"文件在但读不了"（2026-10-28 修复 B 的暗面：
    /// 半截 JSON/手写坏文件曾被静默当无配置处理，auto-pair 歧义报错对被无视的保存
    /// 连接只字不提——评测实测三轮诊断才定位到坏文件）。problem 非空 = 文件级问题。
    /// </summary>
    public static void TryLoadConnection(out ConnectionConfig? config, out string? problem)
    {
        config = null;
        problem = null;
        var configPath = GetConfigPath();
        if (!File.Exists(configPath)) return;

        var content = File.ReadAllText(configPath).Trim();
        if (string.IsNullOrEmpty(content))
        {
            problem = $".unityuse/connection is empty ({configPath})";
            return;
        }

        // 检测是否是 JSON（以 { 开头）
        if (content.StartsWith('{'))
        {
            try
            {
                config = JsonSerializer.Deserialize<ConnectionConfig>(content, JsonOptions);
                return;
            }
            catch (Exception ex)
            {
                // JSON 损坏(如并发写留下的半截文件/手工写入的非法转义):返回 null 强制
                // 重新发现/配对——但必须带着 problem 披露，不再静默当"无配置"。
                // (回退 ConnectionConfig.Parse(raw) 会把整段 JSON 文本当管道名,
                // 后续对着一个名为 {"name":...} 的管道反复连接失败,错误信息无从解读)
                problem = $".unityuse/connection is not valid JSON ({configPath}): {ex.Message} — re-pair to rewrite it";
                return;
            }
        }

        // 旧格式：纯文本管道名（或 host:port）
        config = ConnectionConfig.Parse(content);
        return;
    }

    /// <summary>
    /// 保存连接配置（JSON 格式）。
    /// 返回值：.unityuse 目录是本次新建时返回回显提示（含完整路径）——目录跟随进程
    /// CWD，agent 的 shell 一旦 cd 漂移，配置会静默落在错误位置（后续命令再也读不到），
    /// 调用方必须把提示透传给 agent 核对路径，并提示排除出版本管理；目录已存在返回
    /// null（不重复唠叨）。
    /// </summary>
    public static string? SaveConnection(ConnectionConfig config)
    {
        var configPath = GetConfigPath();
        var configDir = Path.GetDirectoryName(configPath)!;
        string? dirCreatedNote = null;
        if (!Directory.Exists(configDir))
        {
            Directory.CreateDirectory(configDir);
            dirCreatedNote =
                $"[unityuse] connection dir created: {Path.GetFullPath(configDir)} " +
                "(it follows the process CWD — verify this is your intended working root) " +
                "| keep it out of version control: add '.unityuse/' to .gitignore";
        }

        var json = JsonSerializer.Serialize(config, JsonOptions);
        // 原子写:MCP server 与 CLI 进程共享此文件,非原子写在并发下会留下半截 JSON
        var tempPath = configPath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, configPath, overwrite: true);
        return dirCreatedNote;
    }

    /// <summary>
    /// 保存连接（从字符串推断格式，兼容旧调用方）。返回值语义同 <see cref="SaveConnection(ConnectionConfig)"/>。
    /// </summary>
    public static string? SaveConnection(string name)
    {
        return SaveConnection(ConnectionConfig.Parse(name));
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
