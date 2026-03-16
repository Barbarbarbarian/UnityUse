# Nova Unity MCP Server 设计文档

> **相关文档**
> - [README](../README.md) - 使用说明
> - [架构设计](../../Docs/ARCHITECTURE.md) - 整体架构
> - [工具说明](../../Docs/Tools.md) - 可用工具

---

## 概述

- **语言**: C#
- **框架**: .NET 8.0
- **依赖包**: `ModelContextProtocol`, `Microsoft.Extensions.Hosting`

---

## 状态管理

MCP Server 是 **stateful** 的。其状态包含：

| 状态字段 | 类型 | 说明 |
|----------|------|------|
| `State` | `ConnectionState` | 与编辑器侧插件的连接状态 |
| `CurrentProject` | `string?` | 当前连接的项目名称 |
| `_pipe` | `NamedPipeClientStream?` | 命名管道流（直接持有，不包装） |

### 连接状态枚举

```csharp
public enum ConnectionState
{
    Disconnected,   // 未连接
    Connecting,     // 正在连接
    Connected       // 已连接
}
```

### 状态机

```
    Disconnected
         │
    [connect]
         │
         ▼
    Connecting ─────[timeout]─────> Disconnected
         │
    [pipe connected]
         │
         ▼
      Connected
         │
    [disconnect / error]
         │
         ▼
    Disconnected
```

---

## 架构

```
┌────────────────────────────────────────────────────────────┐
│                      UnityMcpServer                         │
│                                                             │
│  ┌─────────────┐  ┌─────────────┐  ┌─────────────────────┐ │
│  │    MCP      │  │   Tool      │  │   Connection        │ │
│  │   Layer     │  │   Layer     │  │   Manager           │ │
│  │             │  │             │  │                     │ │
│  │ - stdio     │  │ - scan      │  │ - NamedPipeClient   │ │
│  │ - protocol  │  │ - connect   │  │   Stream (直接持有)  │ │
│  │   handling  │  │ - ls        │  │ - PipeProtocol      │ │
│  │             │  │ - cat       │  │   (静态工具类)      │ │
│  └─────────────┘  └─────────────┘  └─────────────────────┘ │
│         │                │                   │              │
│         └────────────────┴───────────────────┘              │
│                          │                                  │
│                    [Tool calls]                             │
│                          │                                  │
└──────────────────────────│──────────────────────────────────┘
                           │
                    [named pipe]
                           │
                           ▼
                  Editor Side Package
```

**设计决策**：不使用额外的 Client 包装层，`ConnectionManager` 直接持有 `NamedPipeClientStream`，消息协议逻辑放在静态工具类 `PipeProtocol` 中。

---

## 模块设计

### 1. MCP Layer

负责与 AI Agent 的 MCP 协议通信。

#### 组件

- **Stdio Transport**: 通过 stdin/stdout 进行消息传输
- **Protocol Handler**: 处理 MCP 协议消息（请求、响应、通知）

#### 使用 ModelContextProtocol 库

```csharp
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
```

---

### 2. Tool Layer

定义 MCP 工具，供 AI Agent 调用。

#### 工具定义模式

```csharp
[McpServerToolType]
public static class ConnectionTools
{
    [McpServerTool, Description("扫描可用的 Unity 编辑器连接")]
    public static async Task<string> Scan(string? queryName = null)
    {
        // 枚举命名管道
        var pipes = NamedPipeEnumerator.ListPipes("unity_use_");

        // 过滤
        if (!string.IsNullOrEmpty(queryName))
        {
            pipes = pipes.Where(p => p.Contains(queryName, StringComparison.OrdinalIgnoreCase));
        }

        return JsonSerializer.Serialize(new { pipes });
    }
}
```

#### 工具分类

| 类别 | 工具 | 说明 |
|------|------|------|
| 连接管理 | `scan`, `connect`, `disconnect` | 管理与 Unity 的连接 |
| 场景操作 | `ls`, `cat`, `find` | 浏览和查询场景 |
| 资产管理 | `get_asset_thumbnail`, `add_prefab` | 操作资产 |
| 日志 | `log` | 获取日志 |

---

### 3. Connection Manager

管理与 Unity 编辑器的命名管道连接。

#### 职责

- 枚举可用的命名管道
- 建立和管理连接
- 发送命令并接收响应
- 处理连接断开和错误

#### 接口

```csharp
public interface IConnectionManager
{
    ConnectionState State { get; }
    string? CurrentProject { get; }
    bool IsConnected { get; }

    Task<IEnumerable<PipeInfo>> ScanPipesAsync(string? query = null);
    Task<ConnectResult> ConnectAsync(string pipeName);
    Task DisconnectAsync();
    Task<CommandResponse> SendCommandAsync(string command, object? parameters = null);
}
```

#### 消息协议

```csharp
public static class PipeProtocol
{
    // 发送消息（长度前缀 + 内容）
    public static async Task SendAsync(NamedPipeClientStream pipe, string message, CancellationToken cancellationToken = default);

    // 接收消息
    public static async Task<string?> ReceiveAsync(NamedPipeClientStream pipe, CancellationToken cancellationToken = default);

    // 发送并等待响应
    public static async Task<string?> SendAndWaitAsync(NamedPipeClientStream pipe, string message, CancellationToken cancellationToken = default);
}
```

#### 命名管道枚举

```csharp
public static class NamedPipeEnumerator
{
    public static IEnumerable<PipeInfo> ListPipes(string? query = null)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // Windows: 使用 System.IO.Directory 枚举命名管道
            return ListWindowsPipes(query);
        }
        else
        {
            // Unix: 扫描 /tmp 目录
            return ListUnixPipes(query);
        }
    }
}
```

**注意**：Windows 下直接使用 `Directory.GetFiles(@"\\.\pipe\")` 枚举管道，无需调用 PowerShell。

---

### 4. 数据模型与序列化

使用 `System.Text.Json` 的 Source Generator 进行 AOT 兼容的序列化。

#### JsonContext

```csharp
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
```

#### 使用方式

```csharp
// 使用 JsonContext 进行序列化
var json = JsonSerializer.Serialize(request, UnityMcpJsonContext.Default.CommandRequest);

// 使用 JsonContext 进行反序列化
var response = JsonSerializer.Deserialize(json, UnityMcpJsonContext.Default.CommandResponse);
```

**注意**：不能使用 `JsonSerializer.Serialize<T>(T value)` 的泛型方法，因为 AOT 模式下不支持反射。必须使用带 `JsonSerializerContext` 参数的重载。

---

## 请求处理流程

```
AI Agent 调用工具
        │
        ▼
    MCP Layer 接收请求
        │
        ▼
    Tool Layer 处理
        │
        ├── [连接工具] ──> 直接处理（枚举管道/管理状态）
        │
        └── [场景/资产工具] ──> 检查连接状态
                                      │
                                  [已连接]
                                      │
                                      ▼
                            构建命令 JSON
                                      │
                                      ▼
                            通过命名管道发送
                                      │
                                      ▼
                            等待响应（带超时）
                                      │
                                      ▼
                            解析并返回结果
```

---

## 超时处理

### 超时配置

```csharp
public static class TimeoutConfig
{
    public static TimeSpan Default { get; } = TimeSpan.FromSeconds(5);
    public static TimeSpan LongOperation { get; } = TimeSpan.FromSeconds(30);
    public static TimeSpan Connection { get; } = TimeSpan.FromSeconds(10);
}
```

### 超时实现

```csharp
public async Task<CommandResponse> SendCommandAsync(
    string command,
    object? parameters,
    TimeSpan? timeout = null)
{
    var cts = new CancellationTokenSource(timeout ?? TimeoutConfig.Default);

    try
    {
        var task = SendAndReceiveAsync(command, parameters);
        var completed = await Task.WhenAny(task, Task.Delay(Timeout.Infinite, cts.Token));

        if (completed != task)
        {
            throw new TimeoutException($"Command '{command}' timed out");
        }

        return await task;
    }
    catch (OperationCanceledException)
    {
        throw new TimeoutException($"Command '{command}' timed out");
    }
}
```

---

## 错误处理

### 错误响应格式

```csharp
public record ErrorResponse(string Code, string Message)
{
    public override string ToString() => JsonSerializer.Serialize(new
    {
        success = false,
        error = new { code = Code, message = Message }
    });
}
```

### 错误码映射

| 场景 | 错误码 |
|------|--------|
| 未连接 | `NOT_CONNECTED` |
| 连接断开 | `CONNECTION_LOST` |
| 操作超时 | `TIMEOUT` |
| 管道不存在 | `PIPE_NOT_FOUND` |

---

## 依赖注入

```csharp
// 注册服务
builder.Services.AddSingleton<IConnectionManager, ConnectionManager>();
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
```

### 工具中注入服务

```csharp
[McpServerToolType]
public class SceneTools
{
    private readonly IConnectionManager _connection;

    public SceneTools(IConnectionManager connection)
    {
        _connection = connection;
    }

    [McpServerTool, Description("列举场景物体")]
    public async Task<string> Ls(string? path = null, int depth = 1)
    {
        if (_connection.State != ConnectionState.Connected)
        {
            return new ErrorResponse("NOT_CONNECTED", "未连接到 Unity 编辑器").ToString();
        }

        var response = await _connection.SendCommandAsync("ls", new { path, depth });
        return response.ToString();
    }
}
```

---

## 日志

使用 Microsoft.Extensions.Logging 记录日志，输出到 stderr（避免干扰 stdio MCP 通信）。

```csharp
builder.Logging.AddConsole(consoleLogOptions =>
{
    consoleLogOptions.LogToStandardErrorThreshold = LogLevel.Trace;
});
```

---

## 扩展指南

### 添加新工具

1. 创建工具类文件 `src/Tools/MyTools.cs`

2. 定义工具

```csharp
[McpServerToolType]
public static class MyTools
{
    [McpServerTool, Description("工具描述")]
    public static string MyTool(string param)
    {
        // 实现
    }
}
```

3. 如果需要与 Unity 通信，通过 `IConnectionManager` 发送命令

4. 更新 [工具文档](../../Docs/Tools.md)

### 添加新命令支持

1. 在 `ConnectionManager` 中添加命令发送方法（如需要）
2. 确保 Editor Side Package 也支持该命令
3. 更新协议文档

---

## 性能考量

- 使用 `async/await` 避免阻塞
- 限制并发请求数量
- 缓存扫描结果（短时间有效）
- 避免在工具中执行长时间操作