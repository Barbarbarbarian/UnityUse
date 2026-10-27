using System.Security.Cryptography;
using System.Text;

namespace UnityUse.Core.Services;

/// <summary>
/// 配对鉴权（客户端侧，2026-10-27）。与服务端 UnityUse.Runtime.Communication.PairingAuth
/// 是同一公式的镜像实现（两侧测试各自锁定，包测试程序集够不到 Core）：
///   pairingHashHex = lowercase-hex(SHA-256(UTF8(token)))
///   proof          = lowercase-hex(SHA-256(UTF8(pairingHashHex + nonceHex)))
/// 明文 token 只存在客户端（.unityuse/connection）；线缆上只有一次性 proof。
/// </summary>
public static class PairingAuth
{
    public static string HashToken(string token) => Sha256Hex(Encoding.UTF8.GetBytes(token));

    public static string ComputeProof(string pairingHashHex, string nonceHex) =>
        Sha256Hex(Encoding.UTF8.GetBytes(pairingHashHex + nonceHex));

    private static string Sha256Hex(byte[] data)
    {
        var hash = SHA256.HashData(data);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
            sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
}
