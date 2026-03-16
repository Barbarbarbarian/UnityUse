# Nova Unity MCP 部署指南

本指南说明如何部署和使用 Nova Unity MCP。

---

## 组件概览

Nova Unity MCP 包含以下组件：

| 组件 | 说明 | 位置 |
|------|------|------|
| **MCP Server** | 与 AI Agent 通信的 MCP 服务端 | `UnityMcpServer/` |
| **Unity Package** | Unity 编辑器插件 | `NovaUnityMcpPackage/` |
| **Skill** | AI Agent 使用指南 | `NovaUnityMcpSkill/` |

---

## 前置要求

1. **Unity 2021.3+** - 目标 Unity 版本
2. **Claude Code CLI** - AI Agent 客户端

> **MCP Server 部署方式**：
> - **推荐**：使用预编译 Release 版本（无需安装 .NET）
> - 开发模式：使用 `dotnet run`（需要 .NET 8.0 SDK）

---

## 部署步骤

### 1. 安装 Unity Package

将 `NovaUnityMcpPackage` 复制到 Unity 项目的 Packages 目录：

```bash
# 方式一：直接复制（本地开发）
cp -r NovaUnityMcpPackage /path/to/YourUnityProject/Packages/com.nova.unity-mcp

# 方式二：通过 package.json 引用（推荐）
# 在 YourUnityProject/Packages/manifest.json 中添加：
{
  "dependencies": {
    "com.nova.unity-mcp": "file:/path/to/NovaUnityMcpPackage"
  }
}
```

### 2. 配置 MCP Server

#### 方式一：使用预编译 Release 版本（推荐）

1. 构建或下载 Release 版本：
   ```bash
   # 构建 Windows 版本
   cd UnityMcpServer
   build-release.cmd 1.0.0
   ```

2. 配置 Claude Code 使用预编译可执行文件：

**用户级配置** (`~/.claude/settings.json`)：

```json
{
  "mcpServers": {
    "nova-unity": {
      "command": "/path/to/UnityMcpServer/releases/v1.0.0/win-x64/UnityMcpServer.exe"
    }
  }
}
```

**项目级配置** (`.claude/settings.json`)：

```json
{
  "mcpServers": {
    "nova-unity": {
      "command": "${workspaceFolder}/../UnityMcpServer/releases/v1.0.0/win-x64/UnityMcpServer.exe"
    }
  }
}
```

#### 方式二：开发模式（需要 .NET 8.0 SDK）

**用户级配置** (`~/.claude/settings.json`)：

```json
{
  "mcpServers": {
    "nova-unity": {
      "command": "dotnet",
      "args": ["run", "--project", "/path/to/mcp-unity/UnityMcpServer"]
    }
  }
}
```

**项目级配置** (`.claude/settings.json`)：

```json
{
  "mcpServers": {
    "nova-unity": {
      "command": "dotnet",
      "args": ["run", "--project", "${workspaceFolder}/../UnityMcpServer"]
    }
  }
}
```

### 3. 安装 Skill

将 Skill 复制到 Claude Code 的 skills 目录：

```bash
# Windows
xcopy /E /I NovaUnityMcpSkill %USERPROFILE%\.claude\skills\nova-unity

# macOS / Linux
cp -r NovaUnityMcpSkill ~/.claude/skills/nova-unity
```

或放置在项目的 `.claude/skills/` 目录下（团队共享）。

---

## 验证安装

### 1. 检查 Unity Package

在 Unity 编辑器中，打开菜单 `Tools > Unity MCP > Control Panel`，确认服务状态为运行中。

### 2. 检查 MCP Server

```bash
# 使用 MCP Inspector 测试
cd UnityMcpServer
npx @modelcontextprotocol/inspector dotnet run
```

### 3. 检查 Skill

在 Claude Code 中运行：

```
/nova-unity
```

---

## 使用流程

### 1. 连接 Unity

```
// 自动连接（仅一个 Unity 实例时）
connect()

// 扫描可用实例
scan()

// 连接到指定项目
connect(pipe_name: "unity_use_myproject")
```

### 2. 执行操作

```
// 查看场景层级
list_hierarchy()

// 执行脚本
execute_script(script_path: "McpScripts/create_cube.ucmd")

// 带参数执行
execute_script(
  script_path: "create_cube.ucmd",
  args: { position: {x: 0, y: 5, z: 0}, name: "MyCube" }
)
```

### 3. 使用 Addon

```
// 列出可用脚本
list_addons()

// 执行 Addon（通过 execute_script + args）
execute_script(script_path: "McpScripts/create_game_object.ucmd", args: { name: "Player" })
```

---

## 调试

### 启用日志

在 Unity 编辑器的 MCP Control Panel 中勾选 "Enable Communication Logs"。

### 查看日志

```
get_logs(count: 50, level: "all")
```

### 常见问题

| 问题 | 原因 | 解决方案 |
|------|------|----------|
| 连接失败 | Unity 未启动或 Package 未加载 | 检查 Control Panel 状态 |
| 多实例冲突 | 同时运行多个 Unity 项目 | 使用 `scan()` 后指定 `pipe_name` |
| 脚本执行失败 | 语法错误或路径错误 | 查看 `get_logs()` 获取详细错误 |
| 找不到脚本 | 路径不正确 | 使用 `list_addons()` 确认路径 |

---

## 目录结构

完整的项目结构：

```
mcp-unity/
├── UnityMcpServer/           # MCP Server
│   ├── src/
│   │   ├── Tools/            # MCP 工具定义
│   │   ├── Services/         # 连接管理、Addon 加载
│   │   └── Models/           # 数据模型
│   └── ...
├── NovaUnityMcpPackage/      # Unity Package
│   ├── Editor/               # 编辑器代码
│   │   ├── Commands/         # 命令处理
│   │   ├── Communication/    # 命名管道通信
│   │   └── UI/               # 编辑器面板
│   ├── Runtime/              # 运行时代码
│   │   └── ScriptExecutor/   # 脚本执行引擎
│   └── package.json
├── NovaUnityMcpSkill/        # Skill
│   ├── SKILL.md              # 主 Skill 文件
│   └── README.md
└── Docs/                     # 文档
    ├── ARCHITECTURE.md
    ├── Tools.md
    └── ScriptLanguage.md
```

---

## 参考资源

- [架构设计](../Docs/ARCHITECTURE.md)
- [工具说明](../Docs/Tools.md)
- [脚本语言](../Docs/ScriptLanguage.md)
- [Claude Code Skills 文档](https://code.claude.com/docs/en/skills)
- [MCP 协议规范](https://modelcontextprotocol.io/)
