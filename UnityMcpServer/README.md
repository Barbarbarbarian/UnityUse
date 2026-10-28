# UnityMcpServer（NovaUnityUse 的 MCP Server）

NovaUnityUse 的 MCP Server 端，作为 AI Agent 与 Unity（编辑器 / 打包后 Player）之间的桥梁。

> **相关文档**
> - [设计决策](../Docs/DesignDecisions.md) - 设计理念与决策记录
> - [架构设计](../Docs/ARCHITECTURE.md) - 整体架构概览
> - [操作速查](../NovaUnityUseSkill/Template/SKILL.md) - Agent 侧命令速查（工具接口真源是 tools/list 的 schema）

---

## 概述

Unity MCP Server 实现了 [Model Context Protocol (MCP)](https://modelcontextprotocol.io/)，允许 AI Agent 通过标准化协议与 Unity 编辑器进行交互。

### 特性

- 基于 stdio 的 MCP 协议通信
- **无状态连接**：每次工具调用自动连接、执行完毕断开，Unity 编译不影响后续调用
- 支持多种场景和资产操作工具
- 跨平台支持（Windows、macOS、Linux）

---

## 技术栈

- **语言**: C#
- **框架**: .NET 10.0
- **依赖包**:
  - `ModelContextProtocol` - MCP 协议实现
  - `Microsoft.Extensions.Hosting` - 主机服务
- **共享库**: `UnityUseCore` - 连接管理、管道协议、数据模型

---

## 构建

```bash
cd UnityMcpServer
dotnet build
```

### 发布

```bash
# 发布为原生 AOT（推荐）
dotnet publish -c Release

# 或发布为依赖框架的版本
dotnet publish -c Release --no-self-contained
```

发布输出位于 `bin/Release/net10.0/publish/`。

---

## 配置 AI Agent

### Claude Desktop

编辑 Claude Desktop 配置文件：

**Windows**: `%APPDATA%\Claude\claude_desktop_config.json`
**macOS**: `~/Library/Application Support/Claude/claude_desktop_config.json`

```json
{
  "mcpServers": {
    "unity": {
      "command": "path/to/UnityMcpServer.exe"
    }
  }
}
```

### Cursor

在 Cursor 设置中添加 MCP Server 路径。

---

## 目录结构

```
UnityMcpServer/
├── README.md
├── UnityMcpServer.csproj
├── src/
│   ├── Program.cs           # 入口点
│   ├── Models/              # MCP 特有的响应模型
│   ├── Services/            # MCP 特有的服务（AddonLoader 等）
│   └── Tools/               # MCP 工具定义
└── obj/                     # 构建输出
```

**注意**: 通用的连接管理、管道协议和数据模型已迁移到 `UnityUseCore` 共享库。

---

## 开发

### 添加新工具

1. 在 `src/Tools/` 目录下创建工具类

```csharp
[McpServerToolType]
public static class MyTool
{
    [McpServerTool, Description("工具描述")]
    public static string MyCommand(string param)
    {
        // 实现逻辑
        return "result";
    }
}
```

2. 在 `Program.cs` 中注册

```csharp
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
```

3. 接口真源是代码本身：写好 `[Description]`（tools/list 的 schema 即文档）；CLI 侧同步更新 help 元数据与 SKILL.md 速查表，工具面变化时更新 [架构文档](../Docs/ARCHITECTURE.md)

### 调试

```bash
# 直接运行（通过 stdin 交互）
dotnet run

# 或使用 MCP Inspector
npx @modelcontextprotocol/inspector dotnet run
```

---

## 故障排除

### AI Agent 无法连接

- 确认 MCP Server 路径正确
- 检查 AI Agent 配置文件格式
- 查看 AI Agent 日志

### 找不到 Unity 编辑器

- 确认 Unity 编辑器已启动
- 确认 Editor Side Package 已安装
- 使用 `scan` 工具检查可用连接

### 连接断开

- 检查 Unity 编辑器是否仍在运行
- 查看 Unity 控制台日志
- 无需手动处理：连接无状态，下次工具调用自动重连

---

## 许可证

Apache License Version 2.0