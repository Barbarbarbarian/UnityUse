# Unity MCP Server

让 AI Agent 自动操作 Unity 编辑器，节省时间和开发成本。

## 概述

本项目实现了一个 MCP (Model Context Protocol) Server，允许 AI Agent（如 Claude、ChatGPT 等）通过标准化协议与 Unity 编辑器进行交互。AI Agent 可以：

- 浏览场景层级结构
- 查看和修改 GameObject 属性
- 操作资产（Assets）
- 执行编辑器命令
- 获取日志信息

## 架构

```
Unity Editor ↔ Editor Side Package ↔ MCP Server ↔ AI Agent
     │              (命名管道)         (stdio)      (MCP 协议)
```

- **Editor Side Package**: 运行在 Unity 编辑器内部的 C# 包，直接调用 Unity Editor API
- **MCP Server**: 作为 AI Agent 的接口，负责协议转换和状态管理
- **命名管道**: Editor Side Package 与 MCP Server 之间的跨进程通信机制

详细架构说明请参阅 [Docs/ARCHITECTURE.md](Docs/ARCHITECTURE.md)。

## 项目结构

```
mcp-unity/
├── Docs/                      # 项目文档
│   ├── ARCHITECTURE.md        # 架构设计
│   ├── Tools.md               # 工具说明
│   └── SampleSource/          # 示例代码
├── EditorSidePackage/         # Unity 编辑器端包
│   └── README.md
└── UnityMcpServer/            # MCP Server 实现
    └── README.md
```

## 快速开始

### 前置条件

- Unity 2021.3 或更高版本
- .NET 8.0 SDK
- 支持 MCP 的 AI Agent（如 Claude Desktop、Cursor 等）

### 安装步骤

1. **构建 MCP Server**
   ```bash
   cd UnityMcpServer
   dotnet build
   ```

2. **安装 Editor Side Package**
   - 将 `EditorSidePackage` 目录复制到 Unity 项目的 `Packages` 目录中
   - 或通过 Unity Package Manager 从本地路径安装

3. **配置 AI Agent**
   - 在 AI Agent 的配置中添加 MCP Server 路径
   - 参考 AI Agent 的文档进行 MCP 配置

### 验证安装

1. 打开 Unity 编辑器
2. 在 AI Agent 中调用 `scan` 工具
3. 应能看到当前打开的 Unity 项目

## 可用工具

| 工具 | 说明 |
|------|------|
| `scan` | 扫描可用的 Unity 编辑器实例 |
| `connect` | 连接到指定的 Unity 编辑器 |
| `disconnect` | 断开当前连接 |
| `ls` | 列举场景层级 |
| `cat` | 查看 GameObject 属性 |

完整工具列表请参阅 [Docs/Tools.md](Docs/Tools.md)。

## 开发

### 技术栈

- **MCP Server**: C# / .NET 8.0 / ModelContextProtocol 库
- **Editor Side Package**: C# / Unity Editor API

### 构建与测试

```bash
# 构建 MCP Server
cd UnityMcpServer
dotnet build

# 运行（用于调试）
dotnet run
```

## 许可证

MIT License