using System;
using System.Collections.Generic;
using UnityEngine;
using UnityMcp.Editor.Communication.Protocol;

namespace UnityMcp.Editor
{
    /// <summary>
    /// 命令处理器，负责解析和路由命令
    /// </summary>
    public class CommandHandler
    {
        private readonly Dictionary<string, Func<string?, object>> _commands = new();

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
                var request = JsonUtility.FromJson<Request>(jsonRequest);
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
            // JsonUtility 无法序列化 object? 类型的字段，需要手动构建 JSON
            var resultJson = result != null ? JsonUtility.ToJson(result) : "null";
            return $"{{\"id\":\"{id}\",\"success\":true,\"result\":{resultJson}}}";
        }

        private static string CreateErrorResponse(string id, string code, string message)
        {
            var response = new ErrorResponse(id, code, message);
            return JsonUtility.ToJson(response);
        }
    }
}