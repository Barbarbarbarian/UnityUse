using System.Security.Cryptography;
using System.Text;

namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// 管道名的路径哈希后缀（2026-10-27 路径寻址批次）：<c>unity_use_&lt;名&gt;_&lt;8hex&gt;</c>，
    /// 8hex = 规范化路径的 SHA-256 前 8 位。同名工程并开时管道名唯一且确定（域重载/重启/
    /// 认领顺序都不漂移），消灭旧方案里第二个同名编辑器反复 "All pipe instances are busy"
    /// 的单实例管道碰撞。
    /// 客户端侧镜像实现是 UnityUseCore 的 PipeName（包不引用 Core，算法两侧必须保持一致）。
    /// 注意 Unity 2021.3 起的 C# 9 不支持 file-scoped namespace，保持块级。
    /// </summary>
    internal static class PipeNameHash
    {
        /// <summary>规范化：分隔符统一 '/'、去尾分隔符、小写不变文化——跨 OS/大小写稳定。</summary>
        public static string Normalize(string path) =>
            path.Replace('\\', '/').TrimEnd('/').ToLowerInvariant();

        /// <summary>规范化路径的 8 位小写 hex 哈希后缀。</summary>
        public static string Suffix(string fullPath)
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(Normalize(fullPath)));
            var sb = new StringBuilder(8);
            for (var i = 0; i < 4; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
