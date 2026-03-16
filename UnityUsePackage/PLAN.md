# Editor Side Package - 实施计划

> **返回**：[项目总计划](../PLAN.md)
>
> **相关文档**
> - [设计文档](Docs/DESIGN.md)
> - [README](README.md)

---

## 1. 包结构搭建 ✅

- [x] 创建 `package.json`
- [x] 创建目录结构
  ```
  NovaUnityMcpPackage/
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

## 2. 核心模块 ✅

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

## 3. 通信层 ✅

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

## 4. 命令处理 ✅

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
  - [x] 路径格式统一为不带前导斜杠

### 4.3 日志命令

- [x] 创建 `LogCommands.cs`
  - [x] `get_logs` - 获取 Unity Console 日志
  - [x] 支持 Error/Exception 级别包含 StackTrace
  - [x] `[InitializeOnLoad]` 确保 Editor 启动时注册日志回调

---

## 5. 数据模型 ✅

- [x] 创建 `GameObjectInfo.cs`（场景物体信息）
- [x] 创建 `ComponentPropertyPrinter.cs`（组件属性打印）

---

## 6. UI 层 ✅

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

## 7. 工具类 ✅

### 7.1 场景路径工具

- [x] 创建 `ScenePathUtil.cs`
  - [x] `GetGameObject(path)` - 根据路径获取物体
  - [x] `GetPath(gameObject)` - 获取物体路径

---

## 8. Script Executor 模块 ✅

脚本执行器允许 AI Agent 通过 C# 风格语法操作 Unity 场景，使用反射而非动态编译，避免触发 AppDomain 重载。

> **设计文档**: [Docs/ScriptExecutor/DESIGN.md](Docs/ScriptExecutor/DESIGN.md)

### Phase 1: 基础设施

- [x] 创建 `Runtime/ScriptExecutor/` 目录
- [x] Token 类型定义 (`TokenType.cs`)
- [x] AST 节点定义 (`Ast/` 目录)
- [x] 结果模型 (`Models/ScriptResult.cs`)

### Phase 2: 分析器

- [x] 词法分析器 (`Lexer.cs`)
- [x] 语法分析器 (`Parser.cs`)

### Phase 3: 执行核心

- [x] 安全检查器 (`SafetyChecker.cs`)
- [x] 执行上下文 (`ExecutionContext.cs`)
- [x] 执行引擎 (`Executor.cs`)
- [x] 反射工具 (`ReflectionHelper.cs`)

### Phase 4: 集成

- [x] 预定义变量和方法 (`BuiltinFunctions.cs`)
- [x] 命令入口 (`ScriptCommands.cs`)
- [x] 注册命令到 `McpService.cs`

### 安全限制

- 禁止文件操作
- 禁止网络操作
- 禁止进程操作
- 执行超时限制
- 资源创建限制

---

## 依赖

- Unity 2021.3+
- System.IO.Pipes
- Newtonsoft.Json
