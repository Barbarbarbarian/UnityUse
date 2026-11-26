#nullable enable
namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// 手搓 JSON 帧里的字符串值转义（信标的 name/product、握手的 id/nonce/错误文案）。
    /// TcpTransportServer.Escape 与 UdpBeacon.EscapeJson 曾是两份逐字符相同的实现，现收敛于此。
    /// 只处理反斜杠与双引号——与两处调用点既有行为一致；控制字符（\n、\t 等）不转义，
    /// 产品名/主机名里的控制字符会产出非法 JSON，这是已知局限，不在本次收敛范围内改动。
    /// </summary>
    internal static class JsonEscape
    {
        public static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
