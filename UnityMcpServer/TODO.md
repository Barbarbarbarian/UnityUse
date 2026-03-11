# Unity MCP Server - 实施计划

> **返回**：[项目总计划](../IMPLEMENTATION.md)
>
> **相关文档**
> - [设计文档](src/Docs/DESIGN.md)
> - [README](README.md)

---

## 1. 项目结构整理

- [ ] 整理目录结构
  ```
  UnityMcpServer/
  ├── UnityMcpServer.csproj
  ├── README.md
  └── src/
      ├── Program.cs
      ├── Services/
      ├── Tools/
      │   ├── ConnectionTools.cs
      │   ├── SceneTools.cs
      │   └── AssetTools.cs
      └── Models/
  ```

---

## 2. 核心服务

### 2.1 连接管理器

- [ ] 创建 `IConnectionManager.cs`（接口）
  ```csharp
  public interface IConnectionManager
  {
      ConnectionState State { get; }
      string? CurrentProject { get; }

      Task<IEnumerable<PipeInfo>> ScanPipesAsync(string? query = null);
      Task<ConnectResult> ConnectAsync(string pipeName);
      Task DisconnectAsync();
      Task<CommandResponse> SendCommandAsync(string command, object? parameters = null);
  }
  ```

- [ ] 创建 `ConnectionManager.cs`（实现）
  - [ ] 状态管理（Disconnected, Connecting, Connected）
  - [ ] 命名管道客户端
  - [ ] 连接超时处理
  - [ ] 断线检测

### 2.2 命名管道枚举

- [ ] 创建 `NamedPipeEnumerator.cs`
  - [ ] Windows 平台实现（枚举 `\\.\pipe\`）
  - [ ] Unix 平台实现（扫描 `/tmp`）
  - [ ] 前缀过滤（`unity_mcp_`）

### 2.3 命名管道客户端

- [ ] 创建 `NamedPipeClient.cs`
  - [ ] 连接到命名管道
  - [ ] 发送/接收消息
  - [ ] 超时处理
  - [ ] 资源清理

---

## 3. MCP 工具实现

### 3.1 连接工具

- [ ] 创建 `ConnectionTools.cs`
  - [ ] `scan` - 扫描可用管道
  - [ ] `connect` - 连接到 Unity
  - [ ] `disconnect` - 断开连接
  - [ ] 状态检查（未连接时返回错误）

### 3.2 场景工具

- [ ] 创建 `SceneTools.cs`
  - [ ] `ls` - 列举场景物体
  - [ ] `cat` - 获取物体详情
  - [ ] `find` - 搜索场景物体
  - [ ] 依赖注入 `IConnectionManager`

### 3.3 资产工具

- [ ] 创建 `AssetTools.cs`
  - [ ] `get_asset_thumbnail` - 获取缩略图
  - [ ] `add_prefab` - 实例化 Prefab

### 3.4 日志工具

- [ ] 创建 `LogTools.cs`
  - [ ] `log` - 获取 Unity 日志

---

## 4. 数据模型

- [ ] 创建 `Models/` 目录
- [ ] `PipeInfo.cs` - 管道信息
- [ ] `ConnectResult.cs` - 连接结果
- [ ] `CommandResponse.cs` - 命令响应
- [ ] `ErrorResponse.cs` - 错误响应

---

## 5. 依赖注入配置

- [ ] 配置 DI 容器
  ```csharp
  builder.Services.AddSingleton<IConnectionManager, ConnectionManager>();
  builder.Services.AddMcpServer()
      .WithStdioServerTransport()
      .WithToolsFromAssembly();
  ```

---

## 6. 错误处理

- [ ] 统一错误码定义
- [ ] 错误响应格式化
- [ ] 异常捕获与转换

---

## 7. 测试与调试

- [ ] 使用 MCP Inspector 测试
  ```bash
  npx @modelcontextprotocol/inspector dotnet run
  ```
- [ ] 连接流程测试
- [ ] 工具调用测试

---

## 当前优先级

1. **项目结构整理**
2. **核心服务**（连接管理器、命名管道客户端）
3. **连接工具**（scan, connect, disconnect）
4. **场景工具**

---

## 依赖

- .NET 8.0
- ModelContextProtocol (NuGet)
- Microsoft.Extensions.Hosting (NuGet)