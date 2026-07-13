using System.IO;
using System.Text;

namespace UnityUse.Core.Services;

/// <summary>
/// 消息协议工具类（NamedPipe + TCP 共用）。
/// 协议格式：4字节 Int32 LE 长度前缀 + UTF-8 JSON 内容。
/// </summary>
public static class PipeProtocol
{
    /// <summary>
    /// 最大消息大小（64K tokens ≈ 256KB）
    /// </summary>
    public const int MaxMessageSize = 256 * 1024;

    #region Stream 泛化（NamedPipe + TCP 共用）

    /// <summary>
    /// 发送消息（泛化 Stream 版本，NamedPipe 和 NetworkStream 共用）
    /// </summary>
    public static async Task SendAsync(Stream stream, string message, CancellationToken cancellationToken = default)
    {
        var buffer = Encoding.UTF8.GetBytes(message);
        var lengthBytes = BitConverter.GetBytes(buffer.Length);

        await stream.WriteAsync(lengthBytes, 0, 4, cancellationToken);
        await stream.WriteAsync(buffer, 0, buffer.Length, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// 接收消息（泛化 Stream 版本）
    /// </summary>
    public static async Task<string?> ReceiveAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var lengthBuffer = new byte[4];
        var totalRead = 0;
        while (totalRead < 4)
        {
            var bytesRead = await stream.ReadAsync(lengthBuffer, totalRead, 4 - totalRead, cancellationToken);
            if (bytesRead == 0) return null;
            totalRead += bytesRead;
        }

        var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
        if (messageLength < 0)
            return $"ERROR: Invalid message length: {messageLength}";
        if (messageLength > MaxMessageSize)
        {
            await DrainAsync(stream, messageLength, cancellationToken);
            return $"ERROR: Response too large ({messageLength / 1024}KB > {MaxMessageSize / 1024}KB limit)";
        }

        var messageBuffer = new byte[messageLength];
        totalRead = 0;
        while (totalRead < messageLength)
        {
            var bytesRead = await stream.ReadAsync(messageBuffer, totalRead, messageLength - totalRead, cancellationToken);
            if (bytesRead == 0) return null;
            totalRead += bytesRead;
        }

        return Encoding.UTF8.GetString(messageBuffer, 0, messageLength);
    }

    /// <summary>
    /// 发送请求并等待响应（泛化 Stream 版本）
    /// </summary>
    public static async Task<string?> SendAndWaitAsync(Stream stream, string message, CancellationToken cancellationToken = default)
    {
        await SendAsync(stream, message, cancellationToken);
        return await ReceiveAsync(stream, cancellationToken);
    }

    private static async Task DrainAsync(Stream stream, int remainingBytes, CancellationToken cancellationToken)
    {
        var toDrain = Math.Min(remainingBytes, MaxMessageSize);
        var drainBuffer = new byte[Math.Min(toDrain, 8192)];
        while (toDrain > 0)
        {
            var bytesRead = await stream.ReadAsync(drainBuffer, 0, Math.Min(drainBuffer.Length, toDrain), cancellationToken);
            if (bytesRead == 0) break;
            toDrain -= bytesRead;
        }
    }

    #endregion
}
