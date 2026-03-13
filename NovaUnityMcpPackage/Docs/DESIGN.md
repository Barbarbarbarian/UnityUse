# Editor Side Package 设计文档

> **相关文档**
> - [README](../README.md) - 使用说明
> - [架构设计](../../Docs/ARCHITECTURE.md) - 整体架构

---

## 概述

Editor Side Package 是运行在 Unity 编辑器内部的 C# 包，负责：

1. **通信层**：创建命名管道，与 MCP Server 进行双向通信
2. **命令处理**：解析并执行来自 MCP Server 的命令
3. **Unity API 封装**：将 Unity Editor API 封装为可序列化的操作
4. **UI 层**：提供编辑器面板，用于控制服务和管理连接

---

## 架构

```
┌─────────────────────────────────────────────────────────────┐
│                     Unity Editor                             │
│  ┌─────────────────────────────────────────────────────┐    │
│  │              Editor Side Package                     │    │
│  │  ┌───────────────────────────────────────────────┐  │    │
│  │  │              MCP Control Panel (UI)            │  │    │
│  │  │  - 启动/停止服务                               │  │    │
│  │  │  - 显示连接状态                               │  │    │
│  │  │  - 查看日志                                   │  │    │
│  │  └───────────────────────────────────────────────┘  │    │
│  │                         │                            │    │
│  │  ┌─────────────┐  ┌─────┴───────┐  ┌─────────────┐ │    │
│  │  │   Pipe      │  │  Command    │  │   Unity     │ │    │
│  │  │   Server    │──│  Handler    │──│   API       │ │    │
│  │  │             │  │             │  │   Wrapper   │ │    │
│  │  └─────────────┘  └─────────────┘  └─────────────┘ │    │
│  │         │                                    │      │    │
│  └─────────│────────────────────────────────────│──────┘    │
│            │                                    │            │
│      命名管道                              Unity API         │
└────────────│────────────────────────────────────│────────────┘
             │                                    │
             ▼                                    ▼
        MCP Server                          Scene/Assets
```

---

## 模块设计

### 1. NamedPipeServer

负责命名管道的生命周期管理。

#### 职责

- 创建命名管道
- 监听连接请求
- 处理消息收发
- 连接状态管理

#### 线程模型

命名管道的监听和消息读取在后台线程（`Task.Run`）中执行，但所有事件回调（`OnConnected`、`OnDisconnected`、`OnMessageReceived`）和日志都通过 `MainThreadDispatcher` 调度到 Unity 主线程执行。

#### 接口

```csharp
public interface INamedPipeServer
{
    string PipeName { get; }
    bool IsConnected { get; }

    void Start();
    void Stop();
    void SendMessage(string message);

    event Action<string> OnMessageReceived;
    event Action OnConnected;
    event Action OnDisconnected;
}
```

#### 命名管道路径生成

```csharp
string GeneratePipeName(string projectPath)
{
    // 1. 获取项目文件夹名
    var projectName = Path.GetFileName(projectPath.TrimEnd('/','\\'));

    // 2. 清理特殊字符
    var safeName = SanitizeName(projectName);

    // 3. 平台适配
    #if UNITY_EDITOR_WIN
        return $@"\\.\pipe\unity_mcp_{safeName}";
    #else
        return $"/tmp/unity_mcp_{safeName}";
    #endif
}
```

---

### 2. CommandHandler

负责解析和执行命令。

#### 职责

- 解析 JSON 命令
- 路由到对应的处理器
- 序列化响应
- 错误处理

#### 命令注册

```csharp
public class CommandHandler
{
    private Dictionary<string, Func<JsonObject, JsonObject>> _commands;

    public void RegisterCommand(string name, Func<JsonObject, JsonObject> handler)
    {
        _commands[name] = handler;
    }

    public JsonObject Handle(string jsonRequest)
    {
        var request = Json.Parse(jsonRequest);
        var command = request["command"];

        if (_commands.TryGetValue(command, out var handler))
        {
            try
            {
                var result = handler(request["params"]);
                return SuccessResponse(request["id"], result);
            }
            catch (Exception ex)
            {
                return ErrorResponse(request["id"], "COMMAND_ERROR", ex.Message);
            }
        }

        return ErrorResponse(request["id"], "UNKNOWN_COMMAND", $"Unknown command: {command}");
    }
}
```

---

### 3. Unity API Wrapper

封装 Unity Editor API，提供统一的操作接口。

#### 场景操作

```csharp
public static class SceneOperations
{
    // 获取场景物体
    public static GameObject GetGameObject(string path);

    // 列举子物体
    public static List<GameObjectInfo> ListChildren(string path, int depth, bool includeInactive);

    // 获取物体信息
    public static ObjectInfo GetObjectInfo(string path);
}
```

#### 资产操作

```csharp
public static class AssetOperations
{
    // 获取资产缩略图
    public static Texture2D GetThumbnail(string assetPath, int size);

    // 实例化 Prefab
    public static GameObject InstantiatePrefab(string prefabPath, string parentPath, Vector3 position);
}
```

---

### 4. MainThreadDispatcher

负责将后台线程的操作调度到 Unity 主线程执行。

#### 职责

- 提供线程安全的主线程调度机制
- 使用 `ConcurrentQueue` 存储待执行的操作
- 通过 `EditorApplication.update` 在主线程执行队列中的操作

#### 使用场景

- 后台线程的日志输出（`Debug.Log`/`Debug.LogError`）
- 事件触发（`OnConnected`、`OnDisconnected`、`OnMessageReceived`）
- Unity API 调用（必须在主线程执行）

#### 接口

```csharp
public static class MainThreadDispatcher
{
    // 检查当前是否在主线程
    public static bool IsMainThread { get; }

    // 在主线程执行操作
    public static void Dispatch(Action action);
}
```

---

### 5. MCP Control Panel (UI)

提供可视化的编辑器面板，用于控制服务和管理连接。

#### 职责

- 显示服务状态（运行中/已停止）
- 启动/停止命名管道服务
- 显示 MCP Server 连接状态
- 显示通信日志
- 显示命名管道名称

#### 界面布局

```
┌─────────────────────────────────────────────────┐
│  Unity MCP Server                                │
├─────────────────────────────────────────────────┤
│                                                  │
│  服务状态:  ● 运行中                              │
│                                                  │
│  命名管道:  \\.\pipe\unity_mcp_myproject         │
│                                                  │
│  MCP Server:  ○ 未连接                           │
│                                                  │
│  ┌─────────────────────────────────────────┐    │
│  │  [启动服务]    [停止服务]                 │    │
│  └─────────────────────────────────────────┘    │
│                                                  │
├─────────────────────────────────────────────────┤
│  通信日志                              [清空]    │
│  ┌─────────────────────────────────────────────┐│
│  │ [10:30:01] 服务已启动                        ││
│  │ [10:30:15] MCP Server 已连接                ││
│  │ [10:30:16] 收到命令: ls                     ││
│  │ [10:30:16] 命令执行成功                     ││
│  └─────────────────────────────────────────────┘│
└─────────────────────────────────────────────────┘
```

#### 接口

```csharp
public class McpControlPanel : EditorWindow
{
    // 菜单路径
    [MenuItem("Tools/Unity MCP/Control Panel")]

    // UI 状态
    private bool _serviceRunning;
    private bool _clientConnected;
    private string _pipeName;
    private List<LogEntry> _logs;

    // 核心方法
    private void StartService();
    private void StopService();
    private void AddLog(string message, LogType type);
    private void OnServiceStateChanged(bool running);
    private void OnConnectionStateChanged(bool connected);
}
```

#### 事件订阅

```csharp
private void OnEnable()
{
    var service = McpService.Instance;
    service.OnServiceStarted += () => OnServiceStateChanged(true);
    service.OnServiceStopped += () => OnServiceStateChanged(false);
    service.OnClientConnected += () => OnConnectionStateChanged(true);
    service.OnClientDisconnected += () => OnConnectionStateChanged(false);
    service.OnMessageReceived += (msg) => AddLog($"收到: {msg}", LogType.Info);
}

private void OnDisable()
{
    // 取消订阅
}
```

#### 状态指示

| 状态 | 显示 |
|------|------|
| 服务运行中 | 绿色圆点 + "运行中" |
| 服务已停止 | 灰色圆点 + "已停止" |
| MCP Server 已连接 | 绿色圆点 + "已连接" |
| MCP Server 未连接 | 灰色圆点 + "未连接" |

#### 日志类型

| 类型 | 颜色 |
|------|------|
| Info | 默认色 |
| Warning | 黄色 |
| Error | 红色 |
| Success | 绿色 |

---

## 生命周期

```
Unity 启动
    │
    ▼
[InitializeOnLoad]
    │
    ▼
创建 NamedPipeServer
    │
    ▼
开始监听连接
    │
    ├── MCP Server 连接 ──> 处理命令循环
    │
    └── Unity 关闭 ──> 清理资源
```

---

## 线程模型

Unity Editor API **必须在主线程**调用。命名管道的异步操作需要通过调度器回到主线程。

```
Pipe Server (后台线程)
      │
      │ 收到消息
      ▼
EditorApplication.delayCall (主线程)
      │
      │ 执行 Unity API
      ▼
回调 Pipe Server 发送响应
```

### 实现

```csharp
public void OnMessageReceived(string message)
{
    // 在主线程执行 Unity 操作
    EditorApplication.delayCall += () =>
    {
        var response = _commandHandler.Handle(message);
        _pipeServer.SendMessage(response);
    };
}
```

---

## 错误处理

### 错误类型

| 错误 | 处理方式 |
|------|----------|
| 管道创建失败 | 记录日志，延迟重试 |
| 连接断开 | 记录日志，等待重连 |
| 命令解析失败 | 返回错误响应 |
| Unity API 异常 | 捕获并返回错误响应 |

### 日志

所有操作记录到 Unity 控制台，标记 `[UnityMCP]` 前缀：

```
[UnityMCP] Named pipe created: \\.\pipe\unity_mcp_myproject
[UnityMCP] Client connected
[UnityMCP] Command received: ls
[UnityMCP] Command executed successfully
```

---

## 扩展命令

添加新命令的步骤：

1. 在 `CommandHandler` 中注册命令

```csharp
_commandHandler.RegisterCommand("my_command", HandleMyCommand);
```

2. 实现命令处理器

```csharp
private JsonObject HandleMyCommand(JsonObject params)
{
    // 解析参数
    var arg = params["arg"];

    // 调用 Unity API
    // ...

    // 返回结果
    return new JsonObject { ["result"] = "ok" };
}
```

3. 更新 [Tools.md](../../Docs/Tools.md) 文档

---

## 依赖

- Unity Editor API
- System.IO.Pipes（命名管道）
- Newtonsoft.Json 或 Unity.Json（JSON 序列化）

---

## 性能考量

### 大型场景

- 使用 `EditorUtility.DisplayProgressBar` 处理耗时操作
- 分批处理大量物体
- 避免在每帧执行重量级操作

### 内存

- 及时释放临时资源
- 限制缓存大小
- 避免大量字符串拼接

---

## 目录结构

```
NovaUnityMcpPackage/
├── package.json
├── README.md
├── Docs/
│   └── DESIGN.md
└── Editor/
    ├── UnityMcpPackage.cs       # 包入口 [InitializeOnLoad]
    ├── McpService.cs            # 服务管理器（单例）
    ├── UI/
    │   └── McpControlPanel.cs   # 编辑器面板
    ├── Utils/
    │   └── MainThreadDispatcher.cs  # 主线程调度器
    ├── Communication/
    │   ├── INamedPipeServer.cs  # 命名管道接口
    │   ├── NamedPipeServer.cs   # 命名管道实现
    │   └── Protocol/             # 消息协议定义
    │       ├── Request.cs
    │       ├── Response.cs
    │       ├── ErrorResponse.cs
    │       └── PingResult.cs
    ├── Commands/
    │   ├── CommandHandler.cs    # 命令路由
    │   ├── SceneCommands.cs     # 场景操作命令（待实现）
    │   └── AssetCommands.cs     # 资产操作命令（待实现）
    └── Models/                  # 数据模型
        ├── GameObjectInfo.cs
        └── ComponentInfo.cs
```