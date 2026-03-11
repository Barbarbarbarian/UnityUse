# Unity MCP Server 架构

> **相关文档**
> - [工具说明](Tools.md) - 所有可用工具的详细说明
> - [MCP Server 设计](../UnityMcpServer/src/Docs/DESIGN.md) - MCP Server 详细设计
> - [Editor Side Package 设计](../EditorSidePackage/Docs/DESIGN.md) - 编辑器端包设计

## 目标

让 AI Agent 自动操作 Unity 编辑器，节省时间和开发成本。

---

# 架构概述

项目分为两个部分：

- **Editor Side Package**：Unity 编辑器内部使用的包。它直接调用 Unity Editor 的 API 来获取 Unity 项目信息、场景信息、操作场景和资产等，并与 MCP Server 进行通信。通信方式为基于命名管道的跨进程通信。
- **Unity MCP Server**：MCP Server 本身，作为 AI Agent 的界面，被 AI Agent 使用。它与 AI Agent 使用基于 stdio 的 MCP 协议进行通信。它是 **stateful** 的：在运行时每次 AI Agent 调用之间保持状态。

Unity Editor、编辑器侧 Package、MCP Server 关系如下：

```
Unity Editor <--- C# API 直接调用 ---> Editor Side Package <--- 跨进程通信 ---> MCP Server <--- MCP 协议 ---> AI Agent
```

---

# 命名管道

Editor Side Package 负责创建和监听命名管道，与 MCP Server 进行通信。每一个 Unity 工程对应一个命名管道。MCP Server 可以枚举所有 Editor Side Package 创建的命名管道，并返回给 AI Agent 供其选择连接。MCP Server 每次最多连接一个 Unity 项目。

## 命名管道路径

| 平台 | 路径格式 |
|------|----------|
| Windows | `\\.\pipe\unity_mcp_<project_name>` |
| macOS / Linux | `/tmp/unity_mcp_<project_name>` |

## 优势

- 基于文本而非数字名称，可做到含义清晰（名称对应项目名称或路径）
- 跨平台、可移植性好
- 不占用有限数量的网络端口

---

# 消息协议

## 传输层

Editor Side Package 与 MCP Server 之间使用 **命名管道** 进行通信，采用 **长度前缀 + 内容** 的消息帧格式：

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

Editor Side Package 与 MCP Server 之间使用 **JSON** 进行消息序列化。

- **MCP Server 端**：使用 `System.Text.Json` 的 Source Generator（AOT 兼容）
- **Unity 端**：使用 `UnityEngine.JsonUtility`

## 消息结构

### 请求格式

```json
{
  "id": "unique-request-id",
  "command": "command_name",
  "params": {
    // 命令参数
  }
}
```

### 响应格式

```json
{
  "id": "unique-request-id",
  "success": true,
  "result": {
    // 返回数据
  }
}
```

### 错误响应格式

```json
{
  "id": "unique-request-id",
  "success": false,
  "error": {
    "code": "ERROR_CODE",
    "message": "错误描述"
  }
}
```

## 错误码定义

| 错误码 | 说明 |
|--------|------|
| `NOT_CONNECTED` | 未连接到 Unity 编辑器 |
| `CONNECTION_LOST` | 与 Unity 编辑器的连接断开 |
| `TIMEOUT` | 操作超时 |
| `INVALID_PATH` | 场景路径无效 |
| `OBJECT_NOT_FOUND` | 指定的 GameObject 不存在 |
| `COMMAND_ERROR` | Unity 端执行命令时出错 |

---

# 状态管理

MCP Server 是 **stateful** 的，其状态包含：

| 状态 | 类型 | 说明 |
|------|------|------|
| `connection` | `ConnectionState` | 与编辑器侧插件的连接状态 |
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
| Unity 编辑器正常关闭 | Editor Side Package 主动发送断开通知，MCP Server 更新状态 |
| Unity 编辑器崩溃 | 命名管道自动断开，MCP Server 检测到后更新状态 |
| 管道异常 | MCP Server 检测管道状态，超时后判定为断开 |

## 超时策略

| 操作类型 | 超时时间 | 说明 |
|----------|----------|------|
| 普通查询 | 5 秒 | 如 `ls`、`cat` |
| 复杂操作 | 30 秒 | 如 `add_prefab`、批量操作 |
| 连接建立 | 10 秒 | 建立命名管道连接 |

超时后返回 `TIMEOUT` 错误码。

## 重连机制

MCP Server **不自动重连**。原因：
- Unity 编辑器可能已关闭
- 项目状态可能已改变
- 需要用户/AI Agent 明确决定是否重连

---

# 安全模型

## 访问控制

| 层面 | 策略 |
|------|------|
| 命名管道 | 使用操作系统级别的管道权限，仅本机进程可访问 |
| 操作权限 | 所有操作在 Unity 编辑器权限范围内执行 |
| 敏感操作 | 删除资产等破坏性操作需要确认（由工具定义） |

## 安全边界

```
AI Agent ──[MCP 协议]──> MCP Server ──[命名管道]──> Editor Side Package ──[Unity API]──> Unity Editor
```

- MCP Server 和 Editor Side Package 都运行在用户本机
- 不涉及网络传输，不暴露外部接口
- 所有操作都受 Unity 编辑器权限限制

---

# 工具

| 工具 | 说明 |
|------|------|
| `scan` | 扫描当前有效的、基于命名管道的可用 Unity 编辑器端侧连接 |
| `connect` | 连接到打开的 Unity 编辑器 |
| `disconnect` | 断开当前连接 |
| `ls` | 列举指定层级下的场景物体 |
| `cat` | 获取指定场景物体的属性（Active 状态、所带 Components、MonoBehaviour 等） |
| `log` | 获取 Unity 编辑器中的日志 |
| `get_asset_thumbnail` | 获取指定 Asset 的缩略图 |
| `add_prefab` | 添加一个 Prefab |

详见 [Tools.md](Tools.md)。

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

详见 [SampleSource/ScenePathUtil.cs.sample](SampleSource/ScenePathUtil.cs.sample)。

## 命名管道路径

Windows 下命名管道的路径形如 `\\.\pipe\unity_mcp_<project_name>`。

其中 `<project_name>` 的处理规则：
1. 取项目文件夹名称
2. 移除或替换非字母数字字符为下划线

---

# 性能考量

## 大型场景处理

| 策略 | 说明 |
|------|------|
| 分页加载 | `ls` 命令支持分页，避免一次返回过多数据 |
| 懒加载 | 子物体按需查询，不预加载完整层级树 |

---

# 扩展机制

## 添加新工具

1. 在 MCP Server 中定义工具类和方法，添加 `[McpServerTool]` 特性
2. 在 Editor Side Package 中实现对应的命令处理
3. 更新 [Tools.md](Tools.md) 文档