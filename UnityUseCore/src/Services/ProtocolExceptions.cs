namespace UnityUse.Core.Services;

/// <summary>
/// 协议层错误(长度前缀非法/消息超限/请求超限)。连接已失步,不可在同连接上继续——
/// 此前以 "ERROR: ..." 裸字符串混入响应数据通道,三个消费者(CLI/MCP/Core DoPing)
/// 只有一个检查了前缀,其余把它当 Unity 响应透传。类型化后由调用方统一兜底。
/// </summary>
public class ProtocolException : Exception
{
    public ProtocolException(string message) : base(message) { }
    public ProtocolException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// 命令已成功发送后，接收响应时连接发生 I/O 故障。与发送前 IOException 必须区分：
/// 此时命令可能已执行，调用方不得把它当作可安全重试的瞬态管道错误。
/// 不继承 IOException，避免既有 `ex is IOException` 重试分类误收。
/// </summary>
public class ResponseReceiveException : Exception
{
    public ResponseReceiveException(string message, IOException innerException) : base(message, innerException) { }
}

/// <summary>
/// 命令已成功发送后等待响应超时。与连接阶段失败必须区分:此时命令很可能已在
/// Unity 侧执行(或仍在主线程队列中),盲目重试会让副作用翻倍。调用方不得自动重试,
/// 应先查证结果(get_logs --since / list_hierarchy 等)再决定。
/// </summary>
public class ResponseTimeoutException : Exception
{
    public ResponseTimeoutException(string message) : base(message) { }
}
