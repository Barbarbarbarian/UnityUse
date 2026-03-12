# Editor Side Package - 实施计划

> **返回**：[项目总计划](../IMPLEMENTATION.md)
>
> **相关文档**
> - [设计文档](Docs/DESIGN.md)
> - [README](README.md)

---

## 1. 包结构搭建

- [x] 创建 `package.json`
- [x] 创建目录结构
  ```
  EditorSidePackage/
  ├── package.json
  ├── README.md
  └── Editor/
      ├── UnityMcpPackage.cs
      ├── McpService.cs
      ├── UI/
      ├── Communication/
      ├── Commands/
      └── Models/
  ```
- [x] 创建 ASMDEF（Assembly Definition）

---

## 2. 核心模块

### 2.1 包入口

- [x] 创建 `UnityMcpPackage.cs`
  - [x] `[InitializeOnLoad]` 自动初始化
  - [x] 创建 `McpService` 单例
  - [x] 注册 Unity 关闭事件清理

### 2.2 服务管理器

- [x] 创建 `McpService.cs`（单例）
  - [x] 服务状态管理（运行/停止）
  - [x] 连接状态管理
  - [x] 事件：OnServiceStarted, OnServiceStopped
  - [x] 事件：OnClientConnected, OnClientDisconnected
  - [x] 事件：OnMessageReceived, OnMessageSent

---

## 3. 通信层

### 3.1 接口定义

- [x] 创建 `INamedPipeServer.cs`
  ```csharp
  public interface INamedPipeServer
  {
      string PipeName { get; }
      bool IsRunning { get; }
      bool IsConnected { get; }

      void Start();
      void Stop();
      void SendMessage(string message);

      event Action<string> OnMessageReceived;
      event Action OnConnected;
      event Action OnDisconnected;
  }
  ```

### 3.2 命名管道实现

- [x] 创建 `NamedPipeServer.cs`
  - [x] 生成管道名称（平台适配）
  - [x] 创建命名管道
  - [x] 异步监听连接
  - [x] 消息收发（JSON 格式）
  - [x] 连接断开检测
  - [x] 资源清理

### 3.3 协议定义

- [x] 创建 `Request.cs`（请求模型）
- [x] 创建 `Response.cs`（响应模型）
- [x] 创建 `ErrorResponse.cs`（错误响应模型）

---

## 4. 命令处理

### 4.1 命令路由

- [x] 创建 `CommandHandler.cs`
  - [x] 命令注册机制
  - [x] JSON 解析
  - [x] 命令分发
  - [x] 响应序列化
  - [x] 错误处理

### 4.2 场景命令

- [x] 创建 `SceneCommands.cs`
  - [x] `list_hierarchy` - 列举场景物体
  - [x] `get_object` - 获取物体详情
  - [x] `find_objects` - 搜索场景物体
  - [x] `create_game_object` - 创建新物体
  - [x] `add_component` - 添加组件

### 4.3 资产命令

- [ ] 创建 `AssetCommands.cs`
  - [ ] `get_asset_thumbnail` - 获取缩略图
  - [ ] `add_prefab` - 实例化 Prefab

### 4.4 其他命令

- [ ] 创建 `EditorCommands.cs`
  - [ ] `log` - 获取日志

---

## 5. 数据模型

- [x] 创建 `GameObjectInfo.cs`（场景物体信息）
- [x] 创建 `ComponentInfo.cs`（组件信息）
- [ ] 创建 `AssetInfo.cs`（资产信息）

---

## 6. UI 层

### 6.1 MCP Control Panel

- [x] 创建 `McpControlPanel.cs`（EditorWindow）
  - [x] 菜单项 `Tools/Unity MCP/Control Panel`
  - [x] 服务状态显示（运行中/已停止）
  - [x] 命名管道名称显示
  - [x] MCP Server 连接状态显示
  - [x] 启动/停止服务按钮
  - [x] 通信日志区域
  - [x] 清空日志按钮

### 6.2 事件订阅

- [x] 订阅 `McpService` 事件
- [x] UI 状态同步
- [x] 日志添加逻辑

---

## 7. 工具类

### 7.1 场景路径工具

- [x] 创建 `ScenePathUtil.cs`
  - [x] `GetGameObject(path)` - 根据路径获取物体
  - [x] `GetPath(gameObject)` - 获取物体路径

### 7.2 日志工具

- [ ] 创建 `LogUtil.cs`
  - [ ] 统一日志格式 `[UnityMCP]`
  - [ ] 日志级别支持

---

## 8. 测试与调试

- [ ] Unity 控制台日志验证
- [ ] 命名管道创建验证
- [ ] 控制面板功能验证
- [ ] 命令处理验证（使用测试客户端）

---

## 当前优先级

1. ~~包结构搭建~~ → ~~核心模块~~ → ~~通信层~~ → ~~UI 层~~
2. ~~场景命令~~（`ls`, `cat`, `find`）
3. 完成基础设施后，再实现命令处理

**下一步**：实现资产命令（`get_asset_thumbnail`, `add_prefab`）

---

## 依赖

- Unity 2021.3+
- System.IO.Pipes
- Newtonsoft.Json 或 Unity.Json