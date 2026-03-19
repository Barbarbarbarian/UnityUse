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
        var lengthBuffer = new byte[4];
        var bytesRead = await pipe.ReadAsync(lengthBuffer, 0, 4, cancellationToken);
        if (bytesRead < 4) return null;

        var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
        if (messageLength < 0)
        {
            return $"ERROR: Invalid message length: {messageLength}";
        }
        if (messageLength > MaxMessageSize)
        {
            var sizeKB = messageLength / 1024;
            var limitKB = MaxMessageSize / 1024;
            return $"ERROR: Response too large ({sizeKB}KB > {limitKB}KB limit)";
        }

        var messageBuffer = new byte[messageLength];
        bytesRead = await pipe.ReadAsync(messageBuffer, 0, messageLength, cancellationToken);
        if (bytesRead < messageLength) return null;

        return Encoding.UTF8.GetString(messageBuffer, 0, messageLength);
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
