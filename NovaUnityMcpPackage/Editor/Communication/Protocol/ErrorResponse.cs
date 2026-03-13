using System;

namespace UnityMcp.Editor.Communication.Protocol
{
    /// <summary>
    /// 错误响应模型
    /// </summary>
    [Serializable]
    public class ErrorResponse
    {
        public string id = string.Empty;
        public bool success = false;
        public ErrorInfo error = new();

        public ErrorResponse(string id, string code, string message)
        {
            this.id = id;
            error = new ErrorInfo { code = code, message = message };
        }
    }

    [Serializable]
    public class ErrorInfo
    {
        public string code = string.Empty;
        public string message = string.Empty;
    }
}