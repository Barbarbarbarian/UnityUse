#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityUse.Runtime.Communication.Protocol;

namespace UnityUse.Runtime.Commands
{
    /// <summary>
    /// 命令处理器，负责解析和路由命令。Editor/Runtime 共用。
    /// </summary>
    public class UnityUseCmdHandler
    {
        private readonly Dictionary<string, Func<string?, object>> _commands = new();

        // 与 PipeProtocol.MaxMessageSize 保持一致（256KB）
        private const int MaxResponseBytes = 256 * 1024;

        private static readonly JsonSerializerSettings JsonSettings = new()
        {
            Converters = new List<JsonConverter> { new UnityObjectConverter() },
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            NullValueHandling = NullValueHandling.Ignore
        };

        public void RegisterCommand(string name, Func<string?, object> handler)
        {
            _commands[name] = handler;
        }

        public string Handle(string jsonRequest)
        {
            try
            {
                var request = JsonConvert.DeserializeObject<Request>(jsonRequest);
                if (request == null)
                {
                    return JsonConvert.SerializeObject(new ErrorResponse { Error = "Invalid request format" }, JsonSettings);
                }

                if (!_commands.TryGetValue(request.command, out var handler))
                {
                    return JsonConvert.SerializeObject(new ErrorResponse { Error = $"Unknown command: {request.command}" }, JsonSettings);
                }

                var result = handler(request.parameters_json);

                // 如果返回的是 ErrorResponse，直接序列化
                if (result is ErrorResponse errResp)
                {
                    return JsonConvert.SerializeObject(errResp, JsonSettings);
                }

                var response = CreateSuccessResponse(request.id, result);
                var responseJson = JsonConvert.SerializeObject(response, JsonSettings);

                // 响应大小保护
                if (responseJson.Length > MaxResponseBytes)
                {
                    return JsonConvert.SerializeObject(new ErrorResponse
                    {
                        Error = $"RESPONSE_TOO_LARGE: response size {responseJson.Length} bytes exceeds maximum {MaxResponseBytes} bytes"
                    }, JsonSettings);
                }

                return responseJson;
            }
            catch (Exception ex)
            {
                return JsonConvert.SerializeObject(new ErrorResponse { Error = $"Handler error: {ex.Message}" }, JsonSettings);
            }
        }

        private static object CreateSuccessResponse(string? id, object result)
        {
            return new
            {
                id,
                success = true,
                result
            };
        }
    }
}
