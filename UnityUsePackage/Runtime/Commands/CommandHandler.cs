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

        // 概率性 reminder：鼓励 agent 复用已有 addon，避免每次从零写脚本。
        // 10% 概率在成功响应里附加 _reminder 字段（NullValueHandling.Ignore 会丢弃 null）。
        private static readonly Random ReminderRng = new();
        private const double ReminderProbability = 0.1;
        private const string ReminderText =
            "💡 Tip: 写新脚本前先 list_addons 查可用 addon，或看 pair 返回的 addon 清单——复用现成脚本通常比从零写更快更可靠。";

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
                // 10% 概率附加 reminder（NullValueHandling.Ignore 保证不命中时 _reminder=null 被丢弃）
                if (ReminderRng.NextDouble() < ReminderProbability)
                    response["_reminder"] = ReminderText;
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

        private static Dictionary<string, object?> CreateSuccessResponse(string? id, object result)
        {
            // 用 Dictionary 以便调用方按需追加字段（如 _reminder）。
            // 键名与协议契约一致（id/success/result）。
            return new Dictionary<string, object?>
            {
                ["id"] = id,
                ["success"] = true,
                ["result"] = result,
                ["_reminder"] = null, // 默认 null，NullValueHandling.Ignore 会丢弃；命中概率时由 Handle() 覆盖
            };
        }
    }
}
