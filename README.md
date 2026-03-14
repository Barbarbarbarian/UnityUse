# Nova Unity MCP

让 AI Agent 通过脚本驱动 Unity 编辑器。

## 核心理念：Script is All You Need

**精简工具 + 脚本驱动 = 最大灵活性**

- 不为每个 Unity API 包装工具 —— 避免占用上下文空间、稀释 LLM 注意力、让 LLM 陷入“选择困难症”
- 少量核心工具 + 灵活的脚本执行 = 覆盖 99% 的使用场景
- 可批量执行功能，效率更高
- 脚本即代码，可复用、可调试、可迭代、可人工运行
- 脚本语法兼容 C#，无需人类和 LLM 另外学习，方便 LLM 生成且方便与其他标准 C# 代码文件互通
- 基于脚本的插件系统允许灵活发现、添加、修改定制、带参数调用脚本

## 脚本执行器

AI Agent 通过 `execute_script` 执行简化的 C# 脚本操作 Unity：

```csharp
// 创建物体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);

// 添加组件
cube.AddComponent<Rigidbody>();

// 设置材质
var renderer = cube.GetComponent<MeshRenderer>();
renderer.material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Red.mat");

// 控制流
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}
```

**工作流：**
1. AI 创建临时脚本文件（如 `Temp/xxx.ucmd`）
2. 调用 `execute_script(script_path: "Temp/xxx.ucmd", delete_on_success: true)`
3. 执行成功后自动清理临时文件

## 插件系统

插件 (Addon) 是可复用的参数化脚本模块，使用 `.ucmd` 扩展名：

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
execute_script(script_path: "create_game_object.ucmd", args: {"name": "Cube", "position": {"x": 0, "y": 1, "z": 0}})
```

## 快速开始

### 前置条件

- Unity 2021.3 或更高版本
- .NET 8.0 SDK
- 支持 MCP 的 AI Agent（如 Claude Desktop、Cursor、Claude Code）- MCP 方式可选

### 安装步骤

1. **构建项目**
   ```bash
   # 构建整个解决方案（包括 MCP Server、CLI 和共享库）
   dotnet build
   ```

2. **安装 Editor Side Package**
   - 将 `NovaUnityMcpPackage` 目录复制到 Unity 项目的 `Packages` 目录中
   - 确保 Unity 项目可用 JSON.net 库。可以在 Packages/manifest.json 的 dependencies 中添加 "com.unity.nuget.newtonsoft-json": "3.0.2" 来启用 Unity 的 JSON.net 库。

3. **配置 AI Agent（MCP 方式）**
   - 参考 AI Agent 的 MCP 配置文档

### 验证安装

**MCP 方式：**
1. 打开 Unity 编辑器
2. 在 AI Agent 中调用 `scan` 工具
3. 应能看到当前打开的 Unity 项目

**CLI 方式：**
1. 打开 Unity 编辑器
2. 运行 `cd UnityUseCli && dotnet run -- scan`
3. 应能看到当前打开的 Unity 项目

## 架构

```
AI Agent ──[MCP/stdio]──> MCP Server ──[命名管道]──> Editor Side Package ──[Unity API]──> Unity Editor
                              ↑
                              └── 共享 UnityUseCore (模型、连接管理)

Shell ──[CLI]──> UnityUseCli ──[命名管道]──> Editor Side Package ──[Unity API]──> Unity Editor
                     ↑
                     └── 共享 UnityUseCore (模型、连接管理)
```

**组件说明**：
- **Editor Side Package**: 运行在 Unity 编辑器内部，直接调用 Unity Editor API
- **MCP Server**: AI Agent 接口，基于 MCP 协议，有状态设计
- **UnityUseCli**: 命令行工具，无状态设计，适合脚本和自动化
- **UnityUseCore**: 共享类库，提供通用的连接管理和数据模型
- **命名管道**: 跨进程通信机制

详细架构说明请参阅 [Docs/ARCHITECTURE.md](Docs/ARCHITECTURE.md)。

## 可用工具

工具数量精简，复杂操作通过脚本实现：

| 工具 | 说明 |
|------|------|
| `scan` | 扫描可用的 Unity 实例 |
| `connect` | 连接到 Unity 编辑器 |
| `disconnect` | 断开连接 |
| `list_hierarchy` | 列举场景层级 |
| `get_object` | 获取 GameObject 详细属性 |
| `find_objects` | 搜索场景物体 |
| `execute_script` | 执行脚本（核心） |
| `list_addons` | 列出可用的 Addon 脚本 |
| `get_logs` | 获取 Unity Console 日志 |

完整工具说明请参阅 [Docs/Tools.md](Docs/Tools.md)，脚本语法请参阅 [Docs/ScriptLanguage.md](Docs/ScriptLanguage.md)。

调试脚本可使用内置的 [Script Debugger](Docs/ScriptDebugger.md)，支持单步执行、变量监视和代码高亮。

## 开发

```bash
# 构建整个解决方案
dotnet build

# 仅构建 MCP Server
cd UnityMcpServer && dotnet build

# 仅构建 CLI 工具
cd UnityUseCli && dotnet build

# 使用 MCP Inspector 测试 MCP Server
npx @modelcontextprotocol/inspector dotnet run -p UnityMcpServer

# 测试 CLI 工具
cd UnityUseCli && dotnet run -- scan
cd UnityUseCli && dotnet run -- connect
cd UnityUseCli && dotnet run -- list_hierarchy
```

## 文档

- [架构设计](Docs/ARCHITECTURE.md)
- [工具说明](Docs/Tools.md)
- [脚本语言](Docs/ScriptLanguage.md)
- [实施计划](PLAN.md)
- [CLI 设计文档](UnityUseCli/src/DESIGN.md)

## 许可证

MIT License