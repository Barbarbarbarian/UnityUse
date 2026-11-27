using System.Reflection;
using UnityUse.Core.Models;

namespace UnityUse.Cli.CliFramework;

/// <summary>
/// CLI 自身的版本事实（NU-129）：agent 此前无从在缺陷报告里自报被测版本，只能去读 Publish 目录名
/// 或包内 package.json 再与 CHANGELOG 人工对照。三项都是本地可知、不连 Unity 的——所连工程里
/// 包的版本在 status 的 editor 段（package_version），两者并报才能对出「CLI 已更新、工程里的包
/// 还是旧版」。构建时间没有任何地方记录，不编造；构建标识用信息版本原文（.NET SDK 默认在末尾
/// 追加 "+git 提交号"）。
/// </summary>
public static class CliVersion
{
    public const string Product = "UnityUse";

    /// <summary>产品版本：Directory.Build.props 的 &lt;Version&gt;（publish.ps1 的归档名、package.json 都由它派生）。
    /// 取信息版本并去掉 SDK 追加的 "+提交号"；没有信息版本属性时退回程序集版本。</summary>
    public static string Version { get; } = ReadVersion();

    /// <summary>构建标识：信息版本原文。SDK 追加了提交号时形如 "0.2.0+abc1234"，否则等于 Version。</summary>
    public static string Build { get; } = ReadBuild();

    /// <summary>本端说的线协议版本（请求与响应的默认槽位值）。</summary>
    public static int ProtocolVersion => CommandRequest.CurrentProtocolVersion;

    private static Assembly Assembly => typeof(CommandInterpreter).Assembly;

    private static string InformationalVersion
    {
        get
        {
            var attribute = Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            var value = attribute?.InformationalVersion;
            return string.IsNullOrWhiteSpace(value) ? Assembly.GetName().Version?.ToString() ?? "" : value;
        }
    }

    private static string ReadVersion()
    {
        var informational = InformationalVersion;
        var plus = informational.IndexOf('+');
        return plus >= 0 ? informational.Substring(0, plus) : informational;
    }

    private static string ReadBuild() => InformationalVersion;
}
