namespace CyberMaestro.UnityUseCli.Services;

/// <summary>
/// 配置管理器 - 管理 Unity 连接配置
/// </summary>
public static partial class ConfigManager
{
    private static readonly string ConfigDir = ".unityuse";
    private static readonly string ConfigFile = "connection";

    /// <summary>
    /// 获取配置文件完整路径
    /// </summary>
    public static string GetConfigPath()
    {
        return Path.Combine(Directory.GetCurrentDirectory(), ConfigDir, ConfigFile);
    }

    /// <summary>
    /// 读取已保存的管道名称
    /// </summary>
    public static string? LoadConnection()
    {
        var configPath = GetConfigPath();
        if (File.Exists(configPath))
        {
            return File.ReadAllText(configPath).Trim();
        }

        return null;
    }

    /// <summary>
    /// 保存管道名称到配置文件
    /// </summary>
    public static void SaveConnection(string pipeName)
    {
        var configPath = GetConfigPath();
        var configDir = Path.GetDirectoryName(configPath)!;

        if (!Directory.Exists(configDir))
        {
            Directory.CreateDirectory(configDir);
        }

        File.WriteAllText(configPath, pipeName);
    }

    /// <summary>
    /// 清除配置文件
    /// </summary>
    public static void ClearConnection()
    {
        var configPath = GetConfigPath();
        if (File.Exists(configPath))
        {
            File.Delete(configPath);
        }
    }
}
