using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;
using UnityUse.Cli.Commands;
using UnityUse.Core.Models;
using UnityUse.Core.Services;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication;

var failures = 0;
var checks = 0;

void Check(bool condition, string name)
{
    checks++;
    if (condition) return;
    failures++;
    Console.WriteLine($"FAIL: {name}");
}

async Task ExpectAsync<TException>(Func<Task> action, string name) where TException : Exception
{
    try
    {
        await action();
        Check(false, $"{name}（未抛 {typeof(TException).Name}）");
    }
    catch (TException)
    {
        Check(true, name);
    }
    catch (Exception ex)
    {
        Check(false, $"{name}（实际 {ex.GetType().Name}: {ex.Message}）");
    }
}

static string RequestId(string request)
{
    using var doc = JsonDocument.Parse(request);
    return doc.RootElement.GetProperty("id").GetString()!;
}

static string Success(string request, string resultJson = "{\"value\":1}") =>
    $"{{\"id\":\"{RequestId(request)}\",\"success\":true,\"result\":{resultJson}}}";

static ConnectionManager ManagerWith(Stream stream)
{
    var manager = new ConnectionManager();
    typeof(ConnectionManager)
        .GetField("_tcpStream", BindingFlags.Instance | BindingFlags.NonPublic)!
        .SetValue(manager, stream);
    return manager;
}

static async Task<string?> SendThrough(Stream stream)
{
    using var manager = ManagerWith(stream);
    return await manager.SendCommandAsync("echo", timeoutMs: 2000);
}

static Task<PingResponse?> PingThrough(Stream stream)
{
    using var manager = new ConnectionManager();
    var method = typeof(ConnectionManager).GetMethod("DoPing", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (Task<PingResponse?>)method.Invoke(manager, new object?[] { stream, false })!;
}

// ── Core：普通命令响应关联、legacy 兼容与 EOF ──
{
    var matching = await SendThrough(new ScriptedTransportStream(req => Success(req)));
    Check(matching != null && JsonDocument.Parse(matching).RootElement.GetProperty("success").GetBoolean(),
        "普通命令接受匹配 id 的成功信封");

    var legacy = await SendThrough(new ScriptedTransportStream(_ => "{\"Error\":\"Unknown command: echo\"}"));
    Check(legacy == "{\"Error\":\"Unknown command: echo\"}", "无 id legacy Error 帧原样保留");

    var eof = await SendThrough(new ScriptedTransportStream(_ => null));
    Check(eof == null, "响应 EOF 保持 null 语义");

    await ExpectAsync<ProtocolException>(
        () => SendThrough(new ScriptedTransportStream(_ => Success("{\"id\":\"request\"}"))),
        "普通命令拒绝 foreign id");
    await ExpectAsync<ProtocolException>(
        () => SendThrough(new ScriptedTransportStream(_ => "{\"success\":true,\"result\":{}}")),
        "普通命令拒绝缺失 id 的成功信封");
    await ExpectAsync<ProtocolException>(
        () => SendThrough(new ScriptedTransportStream(_ => "not-json")),
        "普通命令拒绝非法 JSON");
    await ExpectAsync<ProtocolException>(
        () => SendThrough(new ScriptedTransportStream(_ => "[]")),
        "普通命令拒绝非对象信封");
    await ExpectAsync<ProtocolException>(
        () => SendThrough(new ScriptedTransportStream(req =>
            $"{{\"id\":\"{RequestId(req)}\",\"result\":{{}}}}")),
        "普通命令拒绝缺失 success 的信封");
}

// ── Core：发送前/发送后 I/O 故障必须分型 ──
await ExpectAsync<ResponseReceiveException>(
    () => SendThrough(new ScriptedTransportStream(_ => null, readException: new IOException("read reset"))),
    "发送后接收 IOException 转 ResponseReceiveException");
await ExpectAsync<IOException>(
    () => SendThrough(new ScriptedTransportStream(_ => null, writeException: new IOException("write reset"))),
    "发送前 IOException 保持原类型");

// ── Core：ping 同样做关联，并拒绝非 ping 结果 ──
{
    var ping = await PingThrough(new ScriptedTransportStream(req => Success(req, "{\"status\":\"ok\"}")));
    Check(ping?.Success == true && ping.Status == "ok", "ping 接受匹配 id 的 ok 结果");

    await ExpectAsync<ProtocolException>(
        () => PingThrough(new ScriptedTransportStream(_ =>
            "{\"id\":\"foreign\",\"success\":true,\"result\":{\"status\":\"ok\"}}")),
        "ping 拒绝 foreign id");
    await ExpectAsync<ProtocolException>(
        () => PingThrough(new ScriptedTransportStream(req => Success(req, "{\"status\":\"started\"}"))),
        "ping 拒绝非 ping result");
    await ExpectAsync<ProtocolException>(
        () => PingThrough(new ScriptedTransportStream(req => Success(req, "null"))),
        "ping 拒绝缺失 result 的成功信封");
}

// ── 瞬态故障分类（Core 唯一实现，CLI / MCP Server 的重试守卫共用）──
{
    // 可重试：连接在命令送达前断开（域重载 / 管道消失），重跑不会重复副作用
    Check(TransientPipeError.IsTransient(new IOException("before send")),
        "发送前 IOException 判为瞬态（可重试）");
    Check(TransientPipeError.IsTransient(new TimeoutException("connect")),
        "连接阶段 TimeoutException 判为瞬态（可重试）");
    Check(TransientPipeError.IsTransient(new InvalidOperationException("Connection to Unity was lost")),
        "'Connection to Unity was lost' 判为瞬态（可重试）");

    // 不可重试：命令可能已在 Unity 执行，重试会重复副作用
    Check(!TransientPipeError.IsTransient(new ResponseReceiveException("after send", new IOException("read reset"))),
        "ResponseReceiveException 不判为瞬态（IOException 只在 InnerException 里，不得被误匹配）");
    Check(!TransientPipeError.IsTransient(new ResponseTimeoutException("no reply")),
        "ResponseTimeoutException 不判为瞬态");
    Check(!TransientPipeError.IsTransient(new OperationCanceledException("cancelled")),
        "OperationCanceledException 不判为瞬态");
    Check(!TransientPipeError.IsTransient(new InvalidOperationException("some unrelated invalid operation")),
        "无关的 InvalidOperationException 不判为瞬态");

    // 两个前端的重试守卫必须转发到同一实现——改了一处漏另一处即分叉
    var cliClassifier = typeof(UnityCommandBase).GetMethod(
        "IsTransientPipeError", BindingFlags.Static | BindingFlags.NonPublic)!;
    Check((bool)cliClassifier.Invoke(null, new object[] { new IOException("x") })!,
        "CLI 重试守卫转发到 Core 分类器");
    Check(!(bool)cliClassifier.Invoke(null, new object[]
        { new ResponseReceiveException("after send", new IOException("read reset")) })!,
        "CLI 不把 ResponseReceiveException 当瞬态错误");
}

// ── CommandHandler：信封时间戳必须先于 handler 的任何效应 ──
{
    var handler = new UnityUseCmdHandler();
    var handlerEntered = DateTime.MaxValue;
    handler.RegisterCommand("slow", _ =>
    {
        handlerEntered = DateTime.Now;
        Thread.Sleep(80);
        return new { answer = 42 };
    });
    var raw = handler.Handle("{\"id\":\"stamp\",\"command\":\"slow\"}");
    using var doc = JsonDocument.Parse(raw);
    var root = doc.RootElement;
    var timestamp = DateTime.Parse(root.GetProperty("timestamp").GetString()!,
        CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    Check(root.GetProperty("id").GetString() == "stamp" && root.GetProperty("success").GetBoolean() &&
          root.GetProperty("result").GetProperty("answer").GetInt32() == 42,
        "CommandHandler 成功信封契约保持");
    Check(timestamp <= handlerEntered, "CommandHandler timestamp 在 handler 前生成");
}

// ── 线协议版本槽位（NU-69）：双向兼容与三层 stamp ──
{
    var wireOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    // 客户端侧（STJ）：CommandRequest 默认盖 1，snake_case 上线
    var reqJson = JsonSerializer.Serialize(new CommandRequest { Id = "v", Command = "ping" }, wireOptions);
    using (var d = JsonDocument.Parse(reqJson))
        Check(d.RootElement.GetProperty("protocol_version").GetInt32() == 1,
            "CommandRequest 序列化默认携带 protocol_version=1");

    // 旧信封（无版本字段）反序列化：缺席读作 1——旧端说的就是 v1 语义
    var oldResp = JsonSerializer.Deserialize<CommandResponse>(
        "{\"id\":\"x\",\"success\":true,\"result\":{}}", wireOptions);
    Check(oldResp != null && oldResp.ProtocolVersion == 1,
        "无版本字段的旧响应反序列化为 v1");

    // 未知字段忽略（STJ 默认 Skip）：带未来字段的信封不炸——前向兼容
    var futureResp = JsonSerializer.Deserialize<CommandResponse>(
        "{\"id\":\"x\",\"success\":true,\"result\":{},\"future_field\":123}", wireOptions);
    Check(futureResp != null && futureResp.Success, "未知字段被忽略（前向兼容）");

    // 包侧（Newtonsoft）：带/不带版本字段的请求都正常处理，响应统一盖章
    var h = new UnityUseCmdHandler();
    h.RegisterCommand("echo", _ => new { ok = true });
    var withVersion = JsonDocument.Parse(h.Handle("{\"id\":\"a\",\"command\":\"echo\",\"protocol_version\":1}"));
    var withoutVersion = JsonDocument.Parse(h.Handle("{\"id\":\"b\",\"command\":\"echo\"}"));
    var withUnknown = JsonDocument.Parse(h.Handle("{\"id\":\"c\",\"command\":\"echo\",\"future_field\":123}"));
    Check(withVersion.RootElement.GetProperty("protocol_version").GetInt32() == 1 &&
          withoutVersion.RootElement.GetProperty("protocol_version").GetInt32() == 1 &&
          withUnknown.RootElement.GetProperty("success").GetBoolean(),
        "CommandHandler 响应统一 stamp protocol_version=1，旧/新/未来请求均兼容");

    // 信标解析：旧信标（无 version 键）读作 1，新信标读出真实值
    var parseBeacon = typeof(UdpBeaconListener).GetMethod("ParseBeacon",
        BindingFlags.Static | BindingFlags.NonPublic)!;
    var oldBeacon = (PipeInfo?)parseBeacon.Invoke(null,
        new object?[] { "{\"name\":\"n\",\"host\":\"127.0.0.1\",\"port\":12345,\"product\":\"p\"}" });
    var newBeacon = (PipeInfo?)parseBeacon.Invoke(null,
        new object?[] { "{\"name\":\"n\",\"host\":\"127.0.0.1\",\"port\":12345,\"product\":\"p\",\"version\":1}" });
    Check(oldBeacon != null && oldBeacon.Version == 1 && newBeacon != null && newBeacon.Version == 1,
        "信标 version 字段：缺席读作 1，在场正确解析");
}

// ── NamedPipe：旧 generation 的迟到响应不得进入新客户端 ──
await TestNamedPipeSourceRouting();

async Task TestNamedPipeSourceRouting()
{
    var pipeName = $"unity_use_transport_test_{Guid.NewGuid():N}";
    var server = new NamedPipeServer(pipeName);
    var messages = new ConcurrentQueue<(string Message, long Generation)>();
    var arrived = new SemaphoreSlim(0);
    server.OnMessageReceivedWithGeneration += (message, generation) =>
    {
        messages.Enqueue((message, generation));
        arrived.Release();
    };

    using var timeout = new CancellationTokenSource(10000);
    server.Start();
    try
    {
        using (var first = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await first.ConnectAsync(timeout.Token);
            await PipeProtocol.SendAsync(first, "first", timeout.Token);
            await arrived.WaitAsync(timeout.Token);
        }
        Check(messages.TryDequeue(out var firstMessage) && firstMessage.Message == "first",
            "NamedPipe 收到第一代请求");
        var firstGeneration = firstMessage.Generation;

        using var second = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await second.ConnectAsync(timeout.Token);
        await PipeProtocol.SendAsync(second, "second", timeout.Token);
        await arrived.WaitAsync(timeout.Token);
        Check(messages.TryDequeue(out var secondMessage) && secondMessage.Message == "second" &&
              secondMessage.Generation != firstGeneration,
            "NamedPipe 新连接获得新 generation");

        var receiveTask = PipeProtocol.ReceiveAsync(second, timeout.Token);
        Check(!server.SendMessage("late-old-response", firstGeneration),
            "旧 generation 的迟到响应被丢弃");
        Check(server.SendMessage("fresh-response", secondMessage.Generation),
            "当前 generation 的响应允许发送");
        var response = await receiveTask;
        Check(response == "fresh-response", "新客户端只收到自己的响应");
    }
    finally
    {
        server.Stop();
        arrived.Dispose();
    }
}

Console.WriteLine(failures == 0
    ? $"OK: {checks} transport checks passed"
    : $"FAIL: {failures}/{checks} transport checks failed");
return failures == 0 ? 0 : 1;

/// <summary>
/// 请求写入完成后才生成响应的内存双工流。读写队列分离，避免 MemoryStream 的写请求覆盖预置响应。
/// </summary>
sealed class ScriptedTransportStream : Stream
{
    private readonly Func<string, string?> _responseFactory;
    private readonly IOException? _readException;
    private readonly IOException? _writeException;
    private readonly MemoryStream _written = new();
    private MemoryStream _response = new();

    public ScriptedTransportStream(
        Func<string, string?> responseFactory,
        IOException? readException = null,
        IOException? writeException = null)
    {
        _responseFactory = responseFactory;
        _readException = readException;
        _writeException = writeException;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (_writeException != null) return Task.FromException(_writeException);
        _written.Write(buffer, offset, count);
        return Task.CompletedTask;
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        var bytes = _written.ToArray();
        var length = BitConverter.ToInt32(bytes, 0);
        var request = Encoding.UTF8.GetString(bytes, 4, length);
        var response = _responseFactory(request);
        _response = response == null
            ? new MemoryStream()
            : new MemoryStream(Frame(response));
        return Task.CompletedTask;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (_readException != null) return Task.FromException<int>(_readException);
        return _response.ReadAsync(buffer, offset, count, cancellationToken);
    }

    private static byte[] Frame(string json)
    {
        var payload = Encoding.UTF8.GetBytes(json);
        var framed = new byte[payload.Length + 4];
        BitConverter.GetBytes(payload.Length).CopyTo(framed, 0);
        payload.CopyTo(framed, 4);
        return framed;
    }

    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => _response.Read(buffer, offset, count);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => _written.Write(buffer, offset, count);
}
