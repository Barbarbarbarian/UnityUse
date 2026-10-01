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
    /// 发送消息（泛化 Stream 版本，NamedPipe 和 NetworkStream 共用）。
    /// 超限请求在本地直接报错——发出去只会让服务端进入失步处理(它按声称长度排空/断连),
    /// 调用方拿不到比这更好的反馈。
    /// </summary>
    public static async Task SendAsync(Stream stream, string message, CancellationToken cancellationToken = default)
    {
        var buffer = Encoding.UTF8.GetBytes(message);
        if (buffer.Length > MaxMessageSize)
        {
            throw new ProtocolException(
                $"Request too large ({buffer.Length / 1024}KB > {MaxMessageSize / 1024}KB limit)");
        }

        var lengthBytes = BitConverter.GetBytes(buffer.Length);

        await stream.WriteAsync(lengthBytes, 0, 4, cancellationToken);
        await stream.WriteAsync(buffer, 0, buffer.Length, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// 接收消息（泛化 Stream 版本）。长度前缀非法/超限抛 <see cref="ProtocolException"/>:
    /// 连接已失步。协议是无状态的一命令一连接,失步后直接废弃连接即可,
    /// 不做(也做不彻底)流内重同步。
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
        {
            throw new ProtocolException($"Invalid message length: {messageLength}");
        }
        if (messageLength > MaxMessageSize)
        {
            throw new ProtocolException(
                $"Response too large ({messageLength / 1024}KB > {MaxMessageSize / 1024}KB limit)");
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

    #endregion
}
