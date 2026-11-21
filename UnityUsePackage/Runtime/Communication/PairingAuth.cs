#nullable enable
using System.Security.Cryptography;
using System.Text;

namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// 配对鉴权（2026-10-27 设计定稿）。挑战-响应式握手，共享秘密是
    /// pairingHash = SHA-256(token) 的十六进制串——token 明文永不落序列化数据、
    /// 永不上线缆；握手上线的只有一次性 proof。
    ///
    /// 公式（客户端与服务端镜像实现，两侧测试各自锁定）：
    ///   pairingHashHex = lowercase-hex(SHA-256(UTF8(token)))
    ///   nonce          = 服务端每连接生成的随机 16 字节 lowercase-hex
    ///   proof          = lowercase-hex(SHA-256(UTF8(pairingHashHex + nonceHex)))
    ///
    /// 威胁模型（诚实边界，与 SafetyChecker 同口径的 defense-in-depth）：
    /// 防的是"只有网络可达、没有二进制"的局域网攻击者（无鉴权现状下最大的洞）；
    /// 拥有二进制的攻击者可提取 pairingHash 或直接 patch 掉校验——这类攻击者
    /// 本就有代码执行能力，不在本设计的防线内。本地管道豁免（OS 已做同用户鉴权）。
    /// </summary>
    internal static class PairingAuth
    {
        /// <summary>token → pairingHash（十六进制小写）。Inspector 落盘与客户端侧共用。</summary>
        public static string HashToken(string token) => Sha256Hex(Encoding.UTF8.GetBytes(token));

        /// <summary>pairingHash + 一次性 nonce → proof。客户端出示、服务端比对。</summary>
        public static string ComputeProof(string pairingHashHex, string nonceHex) =>
            Sha256Hex(Encoding.UTF8.GetBytes(pairingHashHex + nonceHex));

        /// <summary>
        /// 常数时间比对（长度不等直接 false——长度本身在此协议里不是秘密）。
        /// netstandard2.1 没有 CryptographicOperations.FixedTimeEquals，手写等价实现。
        /// </summary>
        public static bool FixedTimeEquals(string a, string b)
        {
            if (a is null || b is null || a.Length != b.Length) return false;
            var diff = 0;
            for (var i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        /// <summary>生成一次性 nonce（16 字节随机，十六进制小写）。</summary>
        public static string GenerateNonce()
        {
            var bytes = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return ToHex(bytes);
        }

        private static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(data));
            }
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
