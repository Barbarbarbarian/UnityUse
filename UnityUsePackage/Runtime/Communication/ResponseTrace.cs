#nullable enable
namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// 发送失败警告的请求标记（2026-11-10）：客户端等待超时放弃后，脚本仍会在 Unity 里跑完，
    /// 跑完时响应写不回去、落一条 "Failed to send message / Write timed out" 警告——这是 agent
    /// 能 await_log 到的唯一"命令真完成了"标记。标记必须带 request id 与 success，
    /// 客户端超时错误里的 await_log --filter "id=..." 才接得上（id 与 sent_at 由
    /// ConnectionManager.ResponseTimeoutException 携带）。解析失败退化为空串（警告本体照发）。
    /// </summary>
    internal static class ResponseTrace
    {
        public static string Tag(string message)
        {
            try
            {
                var j = Newtonsoft.Json.Linq.JObject.Parse(message);
                var id = j?["id"]?.ToString();
                var success = j?["success"]?.ToString();
                if (id == null && success == null) return "";
                return $" [id: {id ?? "-"}, success: {success ?? "-"}]";
            }
            catch
            {
                return ""; // 非常规信封（如手工调试帧）：不带标记，不影响警告本身
            }
        }
    }
}
