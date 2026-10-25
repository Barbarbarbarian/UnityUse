# Unity Use Package

Unity 编辑器端包，负责与 Unity Use CLI 和 Unity MCP Server 进行通信并执行 Unity 操作。

> **相关文档**
> - [设计决策](../Docs/DesignDecisions.md) - 设计理念与决策记录
> - [脚本调试器](Docs/ScriptDebugger.md) - UCMD 脚本调试工具
> - [脚本语言](../Docs/Embedded/script_ref/overview.md) - UCMD 语言速成与章节索引（`script_ref` 工具同源）
> - [项目架构](../Docs/ARCHITECTURE.md) - 整体架构概览

---

## 功能

- 创建并监听命名管道，等待 CLI 或 MCP Server 连接
- 接收并执行来自 CLI 或 MCP Server 的命令
- 调用 Unity Editor API 操作场景和资产
- 返回执行结果
- 提供编辑器面板，可视化控制服务状态
- 内置 UCMD Script Debugger，支持脚本编写、执行和单步调试

## 安装

### 方式一：本地包安装

1. 打开 Unity 项目
2. 打开 Package Manager（Window > Package Manager）
3. 点击 `+` 按钮，选择 "Add package from disk..."
4. 选择本目录下的 `package.json` 文件

### 方式二：直接复制

将本目录复制到 Unity 项目的 `Packages` 目录下：

```
YourUnityProject/
├── Assets/
├── Packages/
│   └── UnityUsePackage/   <-- 复制到这里
└── ProjectSettings/
```

## 使用

安装后，包会自动初始化：

1. Unity 启动时自动创建命名管道
2. 命名管道名称基于项目名称生成
3. 在 Unity 控制台中可以看到连接状态日志

### Control Panel

通过菜单 `Tools > Unity Use > Control Panel` 打开控制面板：

- **服务状态**：显示命名管道服务是否运行
- **命名管道名称**：显示当前使用的命名管道路径
- **MCP Server 连接状态**：显示是否有客户端连接
- **启动/停止服务**：手动控制命名管道服务
- **通信日志**：显示最近的消息收发记录

### 手动操作

通过菜单 `Tools > Unity Use` 可以：
- 打开控制面板
- 查看当前命名管道状态
- 手动重启命名管道服务
- 查看连接日志

## 目录结构

```
UnityUsePackage/
├── package.json
├── README.md
├── Docs/
│   ├── DESIGN.md
│   ├── ScriptDebugger.md        # 脚本调试器文档
│   └── ScriptLanguage.md        # 脚本语言参考
├── Editor/
│   ├── UnityMcpPackage.cs       # 包入口
│   ├── McpService.cs            # 服务管理器
│   ├── UI/
│   │   ├── ControlPanel.cs      # 控制面板
│   │   └── ScriptDebuggerWindow.cs  # 脚本调试器窗口
│   ├── Communication/
│   │   ├── NamedPipeServer.cs   # 命名管道服务
│   │   └── Protocol/            # 消息协议
│   ├── Commands/
│   │   ├── CommandHandler.cs    # 命令处理器
│   │   ├── SceneCommands.cs     # 场景命令
│   │   └── ScriptCommands.cs    # 脚本命令
│   └── Models/                  # 数据模型
└── Runtime/
    └── ScriptExecutor/          # 脚本执行器
```

## 兼容性

- Unity 2021.3 或更高版本
- 支持 Windows、macOS、Linux
- **依赖**：需要 Newtonsoft.Json（可通过 Package Manager 安装 `com.unity.nuget.newtonsoft-json`）

## 故障排除

### 命名管道创建失败

- 检查是否有同名管道已存在
- 确认项目名称不包含特殊字符

### 连接断开

- 检查 Unity 编辑器是否仍在运行
- 查看 Unity 控制台中的错误日志

## 许可证

MIT License