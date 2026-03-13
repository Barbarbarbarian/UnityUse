# Nova Unity MCP Server - 实施计划

> **返回**：[项目总计划](../PLAN.md)
>
> **相关文档**
> - [设计文档](src/Docs/DESIGN.md)
> - [README](README.md)

---

## 1. 项目结构整理

- [x] 整理目录结构
  ```
  UnityMcpServer/
  ├── UnityMcpServer.csproj
  ├── README.md
  └── src/
      ├── Program.cs
      ├── Services/
      │   ├── ConnectionManager.cs
      │   ├── NamedPipeEnumerator.cs
      │   └── PipeProtocol.cs
      ├── Tools/
      │   └── ConnectionTools.cs
      └── Models/
          └── Models.cs
  ```

---

## 2. 核心服务

### 2.1 连接管理器

- [x] 创建 `IConnectionManager` 接口（在 ConnectionManager.cs 中）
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

- [x] 创建 `ConnectionManager.cs`（实现）
  - [x] 状态管理（Disconnected, Connecting, Connected）
  - [x] 直接持有 NamedPipeClientStream（不额外包装）
  - [x] 连接超时处理
  - [x] 断线检测

### 2.2 命名管道枚举

- [x] 创建 `NamedPipeEnumerator.cs`
  - [x] Windows 平台实现（通过 PowerShell 枚举）
  - [x] Unix 平台实现（扫描 `/tmp`）
  - [x] 前缀过滤（`unity_mcp_`）

### 2.3 消息协议

- [x] 创建 `PipeProtocol.cs`（静态工具类）
  - [x] `SendAsync` - 发送消息（长度前缀 + 内容）
  - [x] `ReceiveAsync` - 接收消息
  - [x] `SendAndWaitAsync` - 发送并等待响应

---

## 3. MCP 工具实现

### 3.1 连接工具

- [x] 创建 `ConnectionTools.cs`
  - [x] `scan` - 扫描可用管道
  - [x] `connect` - 连接到 Unity
  - [x] `disconnect` - 断开连接
  - [x] 依赖注入 `IConnectionManager`

### 3.2 场景工具
- [x] 创建 `SceneTools.cs`
  - [x] `list_hierarchy` - 列举场景物体
  - [x] `get_object` - 获取物体详情
  - [x] `find_objects` - 搜索场景物体
  - [x] `create_game_object` - 创建新物体
  - [x] `add_component` - 添加组件（支持任意 MonoBehaviour，命名空间搜索）
  - [x] `get_logs` - 获取 Unity Console 日志
  - [x] 依赖注入 `IConnectionManager`
  - [x] 路径格式统一为不带前导斜杠

### 3.3 资产工具

- [ ] 创建 `AssetTools.cs`
  - [ ] `get_asset_thumbnail` - 获取缩略图
  - [ ] `add_prefab` - 实例化 Prefab

### 3.4 日志工具

- [x] 在 `SceneTools.cs` 中添加 `GetLogs` 工具
  - [x] `get_logs` - 获取 Unity Console 日志
  - [x] 支持 count、level 参数过滤

### 3.5 脚本工具

- [x] 创建 `ScriptTools.cs`
  - [x] `execute_script` - 执行 C# 风格脚本
  - [x] 依赖注入 `IConnectionManager`
- [x] 更新 `Models.cs`
  - [x] `ExecuteScriptParameters` - 脚本执行参数
  - [x] `ExecuteScriptResponse` - 脚本执行响应

---

## 4. 数据模型

- [x] 创建 `Models/` 目录
- [x] 创建 `Models.cs`（包含以下模型）
  - [x] `ConnectionState` - 连接状态枚举
  - [x] `PipeInfo` - 管道信息
  - [x] `ConnectResult` - 连接结果
  - [x] `CommandResponse` - 命令响应
  - [x] `ErrorInfo` - 错误信息

---

## 5. 依赖注入配置

- [x] 配置 DI 容器
  ```csharp
  builder.Services.AddSingleton<IConnectionManager, ConnectionManager>();
  builder.Services.AddMcpServer()
      .WithStdioServerTransport()
      .WithToolsFromAssembly();
  ```

---

## 6. 错误处理

- [x] 统一错误码定义（在 CommandResponse 中）
- [x] 错误响应格式化
- [x] 异常捕获与转换

---

## 7. 测试与调试

- [X] 使用 MCP Inspector 测试
  ```bash
  npx @modelcontextprotocol/inspector dotnet run
  ```
- [X] 连接流程测试
- [ ] 工具调用测试

---

## 当前优先级

1. ~~项目结构整理~~
2. ~~核心服务~~（连接管理器、命名管道枚举、消息协议）
3. ~~连接工具~~（scan, connect, disconnect）
4. ~~场景工具~~（ls, cat, find, create, add_component, get_logs）
5. ~~脚本工具~~（execute_script）
6. **资产工具**（get_asset_thumbnail, add_prefab）- 下一步

---

## 架构说明

不使用额外的 Client 包装层，直接在 `ConnectionManager` 中持有 `NamedPipeClientStream`，消息协议逻辑放在静态工具类 `PipeProtocol` 中。

```
ConnectionManager
    └── NamedPipeClientStream (直接持有)
    └── PipeProtocol (静态工具类)
```

---

## 依赖

- .NET 8.0
- ModelContextProtocol (NuGet)
- Microsoft.Extensions.Hosting (NuGet)