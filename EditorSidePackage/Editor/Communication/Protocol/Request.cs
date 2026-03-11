using System;

namespace UnityMcp.Editor.Communication.Protocol
{
    /// <summary>
    /// 请求模型
    /// </summary>
    [Serializable]
    public class Request
    {
        public string id = Guid.NewGuid().ToString();
        public string command = string.Empty;
        public object? parameters;
    }
}