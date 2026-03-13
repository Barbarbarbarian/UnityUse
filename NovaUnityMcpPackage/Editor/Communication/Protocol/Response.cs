using System;

namespace UnityMcp.Editor.Communication.Protocol
{
    /// <summary>
    /// 响应模型
    /// </summary>
    [Serializable]
    public class Response
    {
        public string id = string.Empty;
        public bool success = true;
        public object? result;
    }
}