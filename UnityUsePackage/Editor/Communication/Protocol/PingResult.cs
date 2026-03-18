using System;

namespace UnityUse.Editor.Communication.Protocol
{
    /// <summary>
    /// Ping 命令的响应结果
    /// </summary>
    [Serializable]
    public class PingResult
    {
        public string status = "ok";
        public string timestamp = string.Empty;
        public string unity_version = string.Empty;
        public string render_pipeline = string.Empty;
        public string current_scene = string.Empty;
        public bool is_playing = false;
    }
}