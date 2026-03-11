using System;

namespace UnityMcp.Editor.Communication.Protocol
{
    /// <summary>
    /// Ping 命令的响应结果
    /// </summary>
    [Serializable]
    public class PingResult
    {
        public string status = "ok";
        public string timestamp = string.Empty;
    }
}