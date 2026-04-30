using System.IO.Pipes;
using System.Text;

namespace UnityUse.Core.Services;

/// <summary>
/// 命名管道消息协议工具类
/// </summary>
public static class PipeProtocol
{
    /// <summary>
    /// 最大消息大小（64K tokens ≈ 256KB，约占 LLM 上下文的 1/3）
    /// </summary>
    public const int MaxMessageSize = 256 * 1024;

    /// <summary>
    /// 发送消息（长度前缀 + 内容）
    /// </summary>
    public static async Task SendAsync(NamedPipeClientStream pipe, string message, CancellationToken cancellationToken = default)
    {
        var buffer = Encoding.UTF8.GetBytes(message);
        var lengthBytes = BitConverter.GetBytes(buffer.Length);

        Logger.Debug($"[PipeProtocol] Sending message, length={buffer.Length}");
        await pipe.WriteAsync(lengthBytes, 0, 4, cancellationToken);
        await pipe.WriteAsync(buffer, 0, buffer.Length, cancellationToken);
        await pipe.FlushAsync(cancellationToken);
        Logger.Debug("[PipeProtocol] Message sent successfully");
    }

    /// <summary>
    /// 接收消息
    /// </summary>
    public static async Task<string?> ReceiveAsync(NamedPipeClientStream pipe, CancellationToken cancellationToken = default)
    {
        // 读取 4 字节长度前缀（需重试防止部分读）
        var lengthBuffer = new byte[4];
        var totalRead = 0;
        while (totalRead < 4)
        {
            var bytesRead = await pipe.ReadAsync(lengthBuffer, totalRead, 4 - totalRead, cancellationToken);
            if (bytesRead == 0) return null;
            totalRead += bytesRead;
        }

        var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
        if (messageLength < 0)
        {
            return $"ERROR: Invalid message length: {messageLength}";
        }
        if (messageLength > MaxMessageSize)
        {
            // 排空管道中的超大消息，防止污染后续通信
            await DrainPipeAsync(pipe, messageLength, cancellationToken);
            var sizeKB = messageLength / 1024;
            var limitKB = MaxMessageSize / 1024;
            return $"ERROR: Response too large ({sizeKB}KB > {limitKB}KB limit)";
        }

        // 读取消息体（需重试防止部分读）
        var messageBuffer = new byte[messageLength];
        totalRead = 0;
        while (totalRead < messageLength)
        {
            var bytesRead = await pipe.ReadAsync(messageBuffer, totalRead, messageLength - totalRead, cancellationToken);
            if (bytesRead == 0) return null;
            totalRead += bytesRead;
        }

        return Encoding.UTF8.GetString(messageBuffer, 0, messageLength);
    }

    /// <summary>
    /// 排空管道中指定长度的数据（用于跳过超大消息，防止协议错位）
    /// 最多只排 MaxMessageSize 字节，超出部分直接断开连接重建
    /// </summary>
    private static async Task DrainPipeAsync(NamedPipeClientStream pipe, int remainingBytes, CancellationToken cancellationToken)
    {
        var toDrain = Math.Min(remainingBytes, MaxMessageSize);
        var drainBuffer = new byte[Math.Min(toDrain, 8192)];
        while (toDrain > 0)
        {
            var bytesRead = await pipe.ReadAsync(drainBuffer, 0, Math.Min(drainBuffer.Length, toDrain), cancellationToken);
            if (bytesRead == 0) break;
            toDrain -= bytesRead;
        }
    }

    /// <summary>
    /// 发送请求并等待响应
    /// </summary>
    public static async Task<string?> SendAndWaitAsync(NamedPipeClientStream pipe, string message, CancellationToken cancellationToken = default)
    {
        await SendAsync(pipe, message, cancellationToken);
        return await ReceiveAsync(pipe, cancellationToken);
    }
}
