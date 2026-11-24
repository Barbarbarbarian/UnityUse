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
    internal class UnityUseCmdHandler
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
        // 文本统一以 "Random tip (unrelated to this result): " 开头——提醒与本次执行结果无关，
        // 防止 LLM 把随机提示误当作对当前结果的诊断。
        private static readonly Random ReminderRng = new();
        private const double ReminderProbability = 0.1;
        private const string ReminderPrefix = "Random tip (unrelated to this result): ";
        private static readonly string[] Reminders =
        {
            "Before writing a new script, run list_addons (or check the addon list from pair) - reusing an existing addon is usually faster and more reliable than writing from scratch.",
            "Set [SerializeField] private fields on Unity objects with PropUtils.SetProperty(obj, \"fieldName\", value) - Undo + persisted via SerializedObject. For plain C# objects, non-serialized runtime fields, or Player builds use DebugUtils.SetFieldValue instead. See script_ref(section: \"builtin\").",
            "Reflection READS are allowed in scripts: typeof(T), GetType(), GetField(s)/GetProperty(s), FieldInfo.GetValue, BindingFlags. Writes and arbitrary Invoke are not - route writes through PropUtils (serialized, Undo) or DebugUtils.SetFieldValue (everything else). DebugUtils.Dump(obj) formats internal state in one call.",
            "Parse JSON strings in scripts with parseJson(str) - returns Dictionary/List/primitives. Essential when addons take structured params (e.g. fields_json).",
            "Don't leave useful scripts in Temp/ - move them to Assets/ or another persistent directory with @name/@description metadata to turn them into reusable, list_addons-discoverable addons. Temp/ is for one-off scripts only.",
            "list_hierarchy and find_objects results include instance_id - use get_object(instance_id: ...) or find_references(instance_id: ...) for unambiguous references that never break on duplicate names. More reliable than paths.",
            "refresh_assets() carries script_compile in its response - a server-side source-vs-dll mtime verdict (state + note). Read it instead of comparing remembered wall-clock times; pass the timestamp to get_logs(since: \"<timestamp>\", level: \"error\") to see only the new compilation errors from your script.",
        };

        public void RegisterCommand(string name, Func<string?, object> handler)
        {
            _commands[name] = handler;
        }

        public string Handle(string jsonRequest)
        {
            // 提升到 try 外：兜底信封需要请求 id 供客户端关联（解析失败时仍为 null）
            Request? request = null;
            try
            {
                request = JsonConvert.DeserializeObject<Request>(jsonRequest);
                if (request == null)
                {
                    return JsonConvert.SerializeObject(new ErrorResponse { Error = "Invalid request format" }, JsonSettings);
                }

                if (!_commands.TryGetValue(request.command, out var handler))
                {
                    return JsonConvert.SerializeObject(new ErrorResponse { Error = $"Unknown command: {request.command}" }, JsonSettings);
                }

                // 信封级时间戳：必须在 handler 之前生成。此刻所有 handler 效应尚未发生，
                // 保证"本命令的一切效应（同步产物 + 后续异步 marker）时间戳均 ≥ 此值"——
                // agent 拿它当 get_logs --since / await_log 的重入锚，永不漏掉命令自己的日志。
                var envelopeTimestamp = DateTime.Now.ToString("o");
                var result = handler(request.parameters_json);

                // 如果返回的是 ErrorResponse，直接序列化
                if (result is ErrorResponse errResp)
                {
                    return JsonConvert.SerializeObject(errResp, JsonSettings);
                }

                var response = CreateSuccessResponse(request.id, result, envelopeTimestamp);
                // 10% 概率从池里随机选一条 reminder 附加（NullValueHandling.Ignore 保证不命中时 _reminder=null 被丢弃）
                if (ReminderRng.NextDouble() < ReminderProbability)
                    response["_reminder"] = ReminderPrefix + Reminders[ReminderRng.Next(Reminders.Length)];
                var responseJson = JsonConvert.SerializeObject(response, JsonSettings);

                // 响应大小保护:按 UTF-8 字节数判——客户端按线上字节拒收,此前按字符数
                // 放行的多字节内容(CJK 日志/物体名)会在客户端撞上限变成协议错误
                var responseBytes = System.Text.Encoding.UTF8.GetByteCount(responseJson);
                if (responseBytes > MaxResponseBytes)
                {
                    return JsonConvert.SerializeObject(new ErrorResponse
                    {
                        Error = $"RESPONSE_TOO_LARGE: response size {responseBytes} bytes exceeds maximum {MaxResponseBytes} bytes"
                    }, JsonSettings);
                }

                return responseJson;
            }
            catch (Exception ex)
            {
                // D1 兜底信封（2026-10-12 基准 T5：失败脚本响应序列化异常曾以进程级崩溃收场）。
                // 旧文案 "Handler error: ..." 有两个问题：丢掉请求 id（客户端无法关联）、丢掉
                // "命令可能已执行"的事实——agent 会误判为未执行而重跑。命令的真实错误/输出
                // 都会落 Unity 控制台，get_logs 可取回，指过去。
                try
                {
                    return JsonConvert.SerializeObject(new Dictionary<string, object?>
                    {
                        ["id"] = request?.id,
                        ["success"] = false,
                        ["protocol_version"] = 1,
                        ["error"] = new
                        {
                            message = $"response failed to serialize: {ex.Message}",
                            type = "protocol"
                        },
                        ["note"] = "the command may have partially or fully executed; its errors and output " +
                                   "are in the Unity console — recover them with get_logs instead of re-running"
                    }, JsonSettings);
                }
                catch
                {
                    // 连兜底信封都序列化失败（writer/状态已坏）：返回最小硬编码信封，进程绝不因响应路径而死
                    return "{\"id\":null,\"success\":false,\"protocol_version\":1,\"error\":{\"message\":\"response failed to serialize\",\"type\":\"protocol\"}}";
                }
            }
        }

        private static Dictionary<string, object?> CreateSuccessResponse(string? id, object result, string envelopeTimestamp)
        {
            // 用 Dictionary 以便调用方按需追加字段（如 _reminder）。
            // 键名与协议契约一致（id/success/result/timestamp）。
            return new Dictionary<string, object?>
            {
                ["id"] = id,
                ["success"] = true,
                ["result"] = result,
                ["timestamp"] = envelopeTimestamp, // 信封级重入锚：本命令一切效应（同步+异步）时间戳均 ≥ 此值
                ["protocol_version"] = 1, // 线协议版本槽位（NU-69）：server→client 能力声明
                ["_reminder"] = null, // 默认 null，NullValueHandling.Ignore 会丢弃；命中概率时由 Handle() 覆盖
            };
        }
    }
}
