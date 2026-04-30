using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityUse.Editor.Communication.Protocol;

namespace UnityUse.Editor
{
    /// <summary>
    /// 命令处理器，负责解析和路由命令
    /// </summary>
    public class CommandHandler
    {
        private readonly Dictionary<string, Func<string?, object>> _commands = new();

        // 与 PipeProtocol.MaxMessageSize 保持一致（256KB）
        // 响应超过此大小时返回明确错误，防止管道阻塞 / OOM / 协议错位
        private const int MaxResponseBytes = 256 * 1024;

        private static readonly JsonSerializerSettings JsonSettings = new()
        {
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.None,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            Converters = { new UnityObjectConverter() }
        };

        /// <summary>
        /// 注册命令（参数为原始 JSON 字符串）
        /// </summary>
        public void RegisterCommand(string name, Func<string?, object> handler)
        {
            _commands[name] = handler;
        }

        /// <summary>
        /// 处理 JSON 请求
        /// </summary>
        public string Handle(string jsonRequest)
        {
            try
            {
                var request = JsonConvert.DeserializeObject<Request>(jsonRequest);
                if (request == null || string.IsNullOrEmpty(request.command))
                {
                    return CreateErrorResponse("", "INVALID_REQUEST", "Invalid request format");
                }

                return HandleRequest(request);
            }
            catch (Exception ex)
            {
                return CreateErrorResponse("", "PARSE_ERROR", $"Failed to parse request: {ex.Message}");
            }
        }

        private string HandleRequest(Request request)
        {
            if (!_commands.TryGetValue(request.command, out var handler))
            {
                return CreateErrorResponse(request.id, "UNKNOWN_COMMAND", $"Unknown command: {request.command}");
            }

            try
            {
                var result = handler(request.ParametersRaw);
                return CreateSuccessResponse(request.id, result);
            }
            catch (Exception ex)
            {
                return CreateErrorResponse(request.id, "COMMAND_ERROR", ex.Message);
            }
        }

        private static string CreateSuccessResponse(string id, object? result)
        {
            var resultJson = result != null ? JsonConvert.SerializeObject(result, JsonSettings) : "null";
            var response = $"{{\"id\":\"{id}\",\"success\":true,\"result\":{resultJson}}}";

            // 检查序列化后的响应大小，防止超长结果阻塞管道或导致 OOM
            var byteCount = System.Text.Encoding.UTF8.GetByteCount(response);
            if (byteCount > MaxResponseBytes)
            {
                var sizeKB = byteCount / 1024;
                var limitKB = MaxResponseBytes / 1024;
                return CreateErrorResponse(id, "RESPONSE_TOO_LARGE",
                    $"Response is {sizeKB}KB (limit: {limitKB}KB). " +
                    $"Try reducing depth, adding filters, or limiting count to narrow the result scope.");
            }

            return response;
        }

        private static string CreateErrorResponse(string id, string code, string message)
        {
            var response = new ErrorResponse(id, code, message);
            return JsonConvert.SerializeObject(response, JsonSettings);
        }
    }
}
