# Unity MCP Server

让 AI Agent 自动操作 Unity 编辑器，节省时间和开发成本。

## 概述

本项目实现了一个 MCP (Model Context Protocol) Server，允许 AI Agent（如 Claude、ChatGPT 等）通过标准化协议与 Unity 编辑器进行交互。AI Agent 可以：

- **场景操作**：浏览层级、查看/创建 GameObject、添加组件
- **脚本执行**：通过简化的 C# 语法直接操作 Unity
- **Addon 系统**：可复用的参数化脚本模块
- **资产管理**：设置组件的 Asset 引用
- **日志查看**：获取 Unity Console 日志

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
├── Docs/                          # 项目文档
│   ├── ARCHITECTURE.md            # 架构设计
│   └── Tools.md                   # 工具说明
├── EditorSidePackage/             # Unity 编辑器端包
│   ├── Addons/                    # Addon 脚本目录
│   └── Editor/                    # 编辑器代码
├── UnityMcpServer/                # MCP Server 实现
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

### 连接管理

| 工具 | 说明 |
|------|------|
| `scan` | 扫描可用的 Unity 编辑器实例 |
| `connect` | 连接到指定的 Unity 编辑器 |
| `disconnect` | 断开当前连接 |

### 场景操作

| 工具 | 说明 |
|------|------|
| `list_hierarchy` | 列举场景层级 |
| `get_object` | 获取 GameObject 详细属性 |
| `find_objects` | 搜索场景物体 |
| `set_asset_reference` | 设置组件的 Asset 引用属性 |

### 脚本执行

| 工具 | 说明 |
|------|------|
| `execute_script` | 执行 C# 风格脚本操作 Unity 场景 |

### Addon 系统

| 工具 | 说明 |
|------|------|
| `list_addons` | 列出所有可用的 Addon |
| `call_addon` | 调用 Addon 并传入参数 |
| `reload_addons` | 重新加载 Addon 列表 |

### 日志

| 工具 | 说明 |
|------|------|
| `get_logs` | 获取 Unity Console 日志 |

完整工具说明请参阅 [Docs/Tools.md](Docs/Tools.md)。

## 脚本执行器

脚本执行器允许 AI Agent 通过简化的 C# 语法直接操作 Unity：

```csharp
// 创建物体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);

// 添加组件
cube.AddComponent<Rigidbody>();

// 控制流
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}
```

## Addon 系统

Addon 是可复用的参数化脚本模块，使用 `.ucmd` 扩展名：

```ucmd
// @name 创建 GameObject
// @description 创建一个新的 GameObject
// @param name : string = "GameObject" "物体名称"
// @param position : Vector3 = {x:0, y:0, z:0} "初始位置"

var newGo = new GameObject(name);
newGo.transform.position = position;
return newGo;
```

调用方式：
```
call_addon(addon_id: "create_game_object", args: {"name": "Cube", "position": {"x": 0, "y": 1, "z": 0}})
```

## 开发

### 技术栈

- **MCP Server**: C# / .NET 8.0 / ModelContextProtocol 库
- **Editor Side Package**: C# / Unity Editor API

### 构建与测试

```bash
# 构建 MCP Server
cd UnityMcpServer
dotnet build

# 使用 MCP Inspector 测试
npx @modelcontextprotocol/inspector dotnet run
```

## 文档

- [架构设计](Docs/ARCHITECTURE.md)
- [工具说明](Docs/Tools.md)
- [实施计划](PLAN.md)

## 许可证

MIT License
