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

        // 概率性 reminder：在成功响应里随机附一条提示，帮助 agent 发现内置能力。
        // 10% 触发概率，从池里随机选一条。NullValueHandling.Ignore 保证不触发时 _reminder=null 被丢弃。
        private static readonly Random ReminderRng = new();
        private const double ReminderProbability = 0.1;
        private static readonly string[] Reminders =
        {
            "💡 Tip: 写新脚本前先 list_addons 查可用 addon，或看 pair 返回的 addon 清单——复用现成脚本通常比从零写更快更可靠。",
            "💡 Tip: 设置 Unity 对象的 [SerializeField] 私有字段用 PropUtils.SetProperty(obj, \"fieldName\", value)——直接字段访问对私有字段无效，PropUtils 还支持 Undo 和枚举/向量/引用类型。详见 script_ref(section: \"builtin\")。",
            "💡 Tip: 读写任意 C# 对象的私有字段（不限 Unity 对象）用 DebugUtils——GetFieldValue/SetFieldValue/Dump 适合调试内部状态。详见 script_ref(section: \"builtin\")。",
            "💡 Tip: 脚本里解析 JSON 字符串用 parseJson(str)——返回 Dictionary/List/原始值，addon 传结构化参数（如 fields_json）时关键。",
            "💡 Tip: 常用的脚本别只留在 Temp/——把它移到 Assets/ 或其他持久目录，加上 @name/@description 元数据就变成了可被 list_addons 发现、反复复用的 addon。一次性脚本才放 Temp/。",
            "💡 Tip: list_hierarchy 和 find_objects 的结果都含 instance_id——用它做 get_object(instance_id: ...) 或 find_references(instance_id: ...) 引用物体，永远不会因重名物体而指错。比路径更可靠。",
            "💡 Tip: refresh_assets() 返回一个 timestamp——把它传给 get_logs(since: \"<timestamp>\", level: \"error\") 就只看这次刷新引入的新编译错误，不被历史日志淹没。",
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
                // 10% 概率从池里随机选一条 reminder 附加（NullValueHandling.Ignore 保证不命中时 _reminder=null 被丢弃）
                if (ReminderRng.NextDouble() < ReminderProbability)
                    response["_reminder"] = Reminders[ReminderRng.Next(Reminders.Length)];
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
