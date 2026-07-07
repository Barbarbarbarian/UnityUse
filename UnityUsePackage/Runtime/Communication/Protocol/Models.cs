namespace UnityUse.Runtime.Communication.Protocol
{
    /// <summary>命令请求</summary>
    public class Request
    {
        public string id { get; set; }
        public string command { get; set; }
        public string parameters_json { get; set; }
    }

    /// <summary>成功响应</summary>
    public class Response
    {
        public string id { get; set; }
        public bool success { get; set; }
        public object result { get; set; }
    }

    /// <summary>错误响应</summary>
    public class ErrorResponse
    {
        public string Error { get; set; }
    }

    /// <summary>Ping 结果</summary>
    public class PingResult
    {
        public string product_name { get; set; }
        public string unity_version { get; set; }
        public string scene_name { get; set; }
        public bool is_playing { get; set; }
        public bool is_editor { get; set; }
    }
}
