# Nova Unity MCP 架构

> **相关文档**
> - [工具说明](Tools.md) - 所有可用工具的详细说明
> - [脚本语言](ScriptLanguage.md) - 脚本语法详细说明
> - [MCP Server 设计](../UnityMcpServer/src/Docs/DESIGN.md) - MCP Server 详细设计
> - [Unity Package 设计](../NovaUnityMcpPackage/Docs/DESIGN.md) - 编辑器端包设计

## 目标

让 AI Agent 通过脚本驱动 Unity 编辑器。

---

# 架构概述

项目分为四个部分：

- **Nova Unity MCP Package**：Unity 编辑器内部使用的包。它直接调用 Unity Editor 的 API 来获取 Unity 项目信息、场景信息、操作场景和资产等，并与 MCP Server/CLI 进行通信。通信方式为基于命名管道的跨进程通信。
- **Unity MCP Server**：MCP Server 本身，作为 AI Agent 的界面，被 AI Agent 使用。它与 AI Agent 使用基于 stdio 的 MCP 协议进行通信。它是 **stateful** 的：在运行时每次 AI Agent 调用之间保持状态。
- **Unity Use CLI**：命令行工具，提供与 MCP Server 类似的功能，但是无状态设计。每次执行命令时自动连接、发送命令、接收结果后断开。适合脚本化和自动化场景。
- **Unity Use Core**：共享类库，包含通用的数据模型、连接管理、管道协议等，被 MCP Server 和 CLI 共同使用。

Unity Editor、Unity Package、MCP Server、CLI 关系如下：

**MCP 方式（有状态）：**
```
AI Agent <--- MCP/stdio ---> MCP Server <--- 命名管道 ---> Nova Unity MCP Package <--- Unity API ---> Unity Editor
                              │
                              └── 使用 UnityUseCore (连接管理、数据模型)
```

**CLI 方式（无状态）：**
```
Shell/脚本 <--- CLI ---> UnityUseCli <--- 命名管道 ---> Nova Unity MCP Package <--- Unity API ---> Unity Editor
                              │
                              └── 使用 UnityUseCore (连接管理、数据模型)
                              │
                              └── .unityuse/connection (配置文件)
```

Nova Unity MCP Package 内部：
```
Nova Unity MCP Package
    │
    ├── Scene Commands (list_hierarchy, get_object, find_objects)
    ├── Log Commands (get_logs)
    └── Script Executor (execute_script)
            │
            ├── Lexer → Parser → SafetyChecker → Executor
            └── 反射调用 Unity API
```

---

# 核心设计理念

**精简工具 + 脚本驱动 = 最大灵活性**

- 不为每个 Unity API 包装工具 —— 避免占用上下文空间、稀释 LLM 注意力
- 少量核心工具 + 灵活的脚本执行 = 覆盖 99% 的使用场景
- 脚本语法兼容 C#，方便 LLM 生成且与 Unity C# 代码互通

---

# 命名管道

Nova Unity MCP Package 负责创建和监听命名管道，与 MCP Server 进行通信。每一个 Unity 工程对应一个命名管道。MCP Server 可以枚举所有可用的命名管道，并返回给 AI Agent 供其选择连接。MCP Server 每次最多连接一个 Unity 项目。

## 命名管道路径

| 平台 | 路径格式 |
|------|----------|
| Windows | `\\.\pipe\unity_use_<project_name>` |
| macOS / Linux | `/tmp/unity_use_<project_name>` |

## 优势

- 基于文本而非数字名称，可做到含义清晰（名称对应项目名称或路径）
- 跨平台、可移植性好
- 不占用有限数量的网络端口

---

# 消息协议

## 传输层

Nova Unity MCP Package 与 MCP Server 之间使用 **命名管道** 进行通信，采用 **长度前缀 + 内容** 的消息帧格式：

```
┌──────────────┬───────────────────┐
│ Length (4B)  │   Content (N B)   │
│  Int32 LE    │   UTF-8 JSON      │
└──────────────┴───────────────────┘
```

- **Length**：4 字节，小端序 Int32，表示 Content 的字节长度
- **Content**：UTF-8 编码的 JSON 消息体
- **传输模式**：`PipeTransmissionMode.Byte`（字节流模式）

## 序列化格式

Nova Unity MCP Package 与 MCP Server 之间使用 **JSON** 进行消息序列化。

- **MCP Server 端**：使用 `System.Text.Json` 的 snake_case 命名策略
- **Unity 端**：使用 `Newtonsoft.Json`

---

# 工具

| 工具 | 说明 |
|------|------|
| `scan` | 扫描可用的 Unity 编辑器实例 |
| `connect` | 连接到 Unity 编辑器 |
| `disconnect` | 断开连接 |
| `list_hierarchy` | 列举场景层级 |
| `get_object` | 获取 GameObject 详细属性 |
| `find_objects` | 搜索场景物体 |
| `execute_script` | 执行脚本（核心工具） |
| `list_addons` | 列出可用的 Addon 脚本 |
| `get_logs` | 获取 Unity Console 日志 |

详见 [Tools.md](Tools.md)，脚本语法详见 [ScriptLanguage.md](ScriptLanguage.md)。

---

# 约定

## Unity 场景物体路径

项目使用一套标准的路径表示 Unity 场景物体，形如 `/path/to/scene/object`。即使用斜线分隔符来分隔场景里 GameObject Transform 的每个层级。

示例：
- `/Main Camera` - 根级别的 Main Camera
- `/Canvas/Panel/Button` - Canvas 下的 Panel 下的 Button

### 路径规则

1. 路径以 `/` 开头，表示根级别
2. 每个层级用 `/` 分隔
3. 名称区分大小写（与 Unity 行为一致）

---

# 状态管理

MCP Server 是 **stateful** 的，其状态包含：

| 状态 | 类型 | 说明 |
|------|------|------|
| `connection` | `ConnectionState` | 与 Unity Package 的连接状态 |
| `currentProject` | `string?` | 当前连接的项目名称 |

## 连接状态机

```
Disconnected ──[connect]──> Connected ──[disconnect]──> Disconnected
      │                          │
      │                          ├──[pipe broken]──> Disconnected
      │                          │
      └──[unity crash]───────────┘
```

---

# 错误处理

## 连接断开处理

| 场景 | 处理策略 |
|------|----------|
| Unity 编辑器正常关闭 | Unity Package 主动发送断开通知，MCP Server 更新状态 |
| Unity 编辑器崩溃 | 命名管道自动断开，MCP Server 检测到后更新状态 |
| 管道异常 | MCP Server 检测管道状态，超时后判定为断开 |

## 重连机制

MCP Server **不自动重连**。原因：
- Unity 编辑器可能已关闭
- 项目状态可能已改变
- 需要用户/AI Agent 明确决定是否重连

---

# 扩展机制

## 添加新工具

1. 在 MCP Server 中定义工具类和方法，添加 `[McpServerTool]` 特性
2. 在 Nova Unity MCP Package 中实现对应的命令处理
3. 更新 [Tools.md](Tools.md) 文档