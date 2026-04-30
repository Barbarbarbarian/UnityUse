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

MCP Server 使用 **无状态连接模式**。每次工具调用自动建立连接、执行完毕后断开。

### 设计优势

1. **Unity 编译不影响下次调用** - Unity 重新编译 C# 代码时管道断开，但下次工具调用会自动重连
2. **与 CLI 模式一致** - 统一的用户体验
3. **无需手动管理连接** - AI Agent 无需调用 connect/disconnect

### 配置持久化

配对信息保存在项目根目录的 `.unityuse/connection` 文件中：

```
项目根目录/
├── .unityuse/
│   └── connection    # 保存管道名称
```

### StatelessToolBase

所有需要与 Unity 通信的工具继承此基类：

```csharp
public abstract class StatelessToolBase
{
    protected static async Task<string> ExecuteAsync(
        Func<ConnectionManager, Task<string>> action,
        string? pipeName = null)
    {
        // 1. 获取管道名（参数 > 配置文件 > 自动扫描）
        pipeName ??= ConfigManager.LoadConnection();

        // 2. 创建临时连接
        using var connection = new ConnectionManager();
        var result = await connection.ConnectAsync(pipeName);

        // 3. 执行操作并断开
        try { return await action(connection); }
        finally { await connection.DisconnectAsync(); }
    }
}
```

---

## 架构

```
┌────────────────────────────────────────────────────────────┐
│                      UnityMcpServer                         │
│                                                             │
│  ┌─────────────┐  ┌─────────────────────────────────────┐  │
│  │    MCP      │  │        StatelessToolBase            │  │
│  │   Layer     │  │                                     │  │
│  │             │  │  - ExecuteAsync()                   │  │
│  │ - stdio     │  │  - ConfigManager (读取配对配置)      │  │
│  │ - protocol  │  │  - 创建临时 ConnectionManager       │  │
│  │   handling  │  │                                     │  │
│  └─────────────┘  └─────────────────────────────────────┘  │
│         │                        │                          │
│         │                   [Tool calls]                    │
│         │                        │                          │
│         │              ┌─────────▼─────────┐               │
│         │              │ ConnectionManager │               │
│         │              │   (临时实例)       │               │
│         │              │ - ConnectAsync()  │               │
│         │              │ - SendCommandAsync│               │
│         │              │ - DisconnectAsync │               │
│         │              └─────────┬─────────┘               │
│         │                        │                          │
└─────────│────────────────────────│──────────────────────────┘
          │                        │
          │                 [named pipe]
          │                        │
          │                        ▼
          │              Editor Side Package
```

**设计决策**：
- 不使用单例 ConnectionManager，每次工具调用创建临时实例
- 配对信息持久化到 `.unityuse/connection` 文件
- `StatelessToolBase` 提供统一的连接管理逻辑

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
| 连接管理 | `scan`, `pair` | 扫描和配对 Unity 实例 |
| 场景操作 | `list_hierarchy`, `get_object`, `find_objects`, `capture_screenshot` | 浏览和查询场景 |
| 日志 | `get_logs` | 获取 Unity Console 日志 |
| 脚本执行 | `execute_script`, `list_addons` | 执行 UCMD 脚本 |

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

无状态模式下，ConnectionManager 每次工具调用时创建临时实例，无需注册单例。

```csharp
// Program.cs - 无需注册 ConnectionManager
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
```

### 工具实现模式

```csharp
[McpServerToolType]
public class SceneTools : StatelessToolBase
{
    [McpServerTool, Description("列举场景物体")]
    public async Task<string> ListHierarchy(string? path = null, int depth = 1)
    {
        return await ExecuteAsync(async connection =>
        {
            var parameters = new LsParameters { Path = path, Depth = depth };
            var response = await connection.SendCommandAsync("list_hierarchy", parameters);
            return response ?? Error("No response from Unity");
        });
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