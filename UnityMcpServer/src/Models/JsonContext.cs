using System.Text.Json.Serialization;

namespace UnityMcp.Server.Models;

// JsonContext - AOT 兼容的 JSON 序列化上下文
// 所有类型都在 Models.cs 中定义，此文件仅包含序列化声明
[JsonSerializable(typeof(ScanResponse))]
[JsonSerializable(typeof(PipeInfo))]
[JsonSerializable(typeof(ConnectResponse))]
[JsonSerializable(typeof(DisconnectResponse))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(CommandRequest))]
[JsonSerializable(typeof(CommandResponse))]
[JsonSerializable(typeof(ErrorInfo))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
public partial class UnityMcpJsonContext : JsonSerializerContext
{
}
