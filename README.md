# NovaUnityUse

让 AI Agent 通过脚本驱动 Unity。提供 CLI 和 MCP 两种接入方式。同时支持本地 Editor（Named Pipe）和打包后的 Runtime Player（TCP + UDP 信标），覆盖开发期和运行时全场景。

## 为什么选择 NovaUnityUse

### Script is All You Need

> "Less, but Better." — Dieter Rams

NovaUnityUse 采用"精简工具 + 脚本驱动"的设计理念。与其为每个 Unity API 包装独立工具，我们提供一个强大的脚本执行器——**一个工具覆盖 99% 的使用场景**。

### 核心优势

| 优势 | 说明                                                 |
|------|----------------------------------------------------|
| **上下文精简** | 更少的工具定义，为 LLM 留出更多注意力空间理解你的项目                      |
| **批量高效** | 一个脚本执行多个操作，无需多次往返通信                                |
| **双平台支持** | 一套工具同时覆盖 Unity Editor 和打包后的 Runtime Player，支持局域网远程调试    |
| **C# 原生** | 纯 C#/.NET 技术栈，与 Unity 生态无缝对接，无需 Python 或 NodeJS 环境 |
| **零外部依赖** | 无需安装 uv、pip、npm 或其他包管理器，开箱即用                       |
| **多种集成方式** | Agent Skill、CLI、MCP —— 选择适合你的方式                    |
| **脚本即代码** | 可复用、可调试、可迭代，支持参数化和插件化                              |

### 技术特点

- **Named Pipe + TCP 双通道**：本地使用命名管道（零配置自动发现），局域网使用 TCP + UDP 信标发现
- **运行时调试**：连接打包后的 Player 进行 Live Debug（挂载 `UnityUseRuntimeServer` 组件）
- **脚本语法兼容 C#**：LLM 可直接生成，无需学习新语法
- **内置安全检查**：沙箱执行，防止危险操作
- **Unity 内置调试器**：在 Unity Editor 中实时调试脚本

## 使用方式

### Agent Skill（推荐）

最简单的集成方式——无需任何配置：

```
NovaUnityUseSkill/
├── Template/SKILL.md          # Skill 定义文件
├── publish.ps1                # 发布脚本
└── Publish/
    └── win-x64/
        └── unity-use/
            ├── SKILL.md       # Skill 入口
            ├── bin/UnityUse   # CLI 可执行文件
            └── references/    # 参考文档
```

**发布：**
```powershell
# 构建 Skill 发布包（默认 win-x64）
./NovaUnityUseSkill/publish.ps1

# 指定其他平台
./NovaUnityUseSkill/publish.ps1 -Platform linux-x64
```

**使用方法：**
1. 将 `NovaUnityUseSkill/Publish/<platform>/unity-use/` 目录配置到 AI Agent 的 skills 目录
2. AI Agent 自动识别并使用 UnityUse CLI 控制 Unity

### CLI & MCP 方式

两种接入方式均为**无状态连接**，每次调用自动建立连接、执行完毕后断开：

```
┌──────────────┐                             ┌─────────────────────────────────────────┐
│   AI Agent   │──────[MCP/stdio]───────────>│                                         │
└──────────────┘                             │          MCP Server / CLI               │
       │                                     │    ┌─────────────────────────────┐      │
       ▼                                     │    │ • UnityUseCore              │      │
┌──────────────┐                             │    │ • .unityuse/connection      │      │
│ Shell/Script │──────[CLI]─────────────────>│    └─────────────────────────────┘      │
└──────────────┘                             │                    │                    │
                                             └────────────────────┼────────────────────┘
                                                        ┌─────────┴─────────┐
                                                        │                   │
                                                  [Named Pipe]          [TCP]
                                                  (本地 Editor)      (局域网 Player)
                                                        │                   │
                                                        ▼                   ▼
                                             ┌─────────────────────────────────────────┐
                                             │           UnityUsePackage               │
                                             │    ┌──────────────────────────────┐     │
                                             │    │  Editor (UnityUseService)    │     │
                                             │    │  Runtime (UnityUseRuntime    │     │
                                             │    │           Server + beacon)   │     │
                                             │    └──────────────────────────────┘     │
                                             │                    │                    │
                                             │                [Unity API]              │
                                             └────────────────────┼────────────────────┘
                                                                  │
                                                                  ▼
                                             ┌─────────────────────────────────────────┐
                                             │            Unity Editor / Player        │
                                             └─────────────────────────────────────────┘
```

## 快速开始

### 前置条件

- Unity 2021.3 或更高版本
- .NET 8.0 SDK（仅构建时需要）

### 安装

1. **构建项目**
   ```bash
   dotnet build
   ```

2. **添加 UnityUsePackage 到 Unity 项目**

   **方式一：通过 Package Manager**
   - 打开 Unity 项目
   - 打开 Package Manager（Window > Package Manager）
   - 点击 `+` 按钮，选择 "Add package from disk..."
   - 选择 `UnityUsePackage/package.json` 文件

   **方式二：直接复制**
   将 `UnityUsePackage` 目录复制到 Unity 项目的 `Packages` 目录中

3. **安装依赖**

   UnityUsePackage 需要 Newtonsoft.Json。通过 Package Manager 安装 `com.unity.nuget.newtonsoft-json`。

### 验证安装

```bash
cd UnityUseCli && dotnet run -- scan
```

应能看到当前打开的 Unity 项目。发布后的可执行文件名为 `UnityUse`。

## 核心工具

| 工具 | CLI | MCP | Runtime | 说明 |
|------|:---:|:---:|:-------:|------|
| `scan` | ✓ | ✓ | ✓ | 扫描可用的 Unity 实例（本地管道 + UDP 信标） |
| `pair` | ✓ | ✓ | ✓ | 配对 Unity 实例（自动识别 NamedPipe / TCP） |
| `list_hierarchy` | ✓ | ✓ | ✓ | 列举场景层级 |
| `get_object` | ✓ | ✓ | ✓ | 获取 GameObject 详细属性 |
| `find_objects` | ✓ | ✓ | ✓ | 搜索场景物体（名称/组件类型） |
| `find_references` | ✓ | ✓ | - | 查找引用了指定物体的所有场景物体（Editor only） |
| `execute_script` | ✓ | ✓ | ✓ | **执行脚本（核心）** |
| `list_addons` | ✓ | ✓ | - | 列出可用的 Addon 脚本 |
| `get_logs` | ✓ | ✓ | ✓ | 获取 Unity Console 日志（Runtime 环形缓冲区） |
| `capture_screenshot` | ✓ | ✓ | ✓ | 截取 Game 视图（Runtime 使用 ScreenCapture） |
| `workflow` | - | ✓ | - | 获取工作流程指南（AI 自助） |
| `script_ref` | - | ✓ | - | 获取脚本语言参考（AI 自助） |

完整工具说明请参阅 [Docs/Tools.md](Docs/Tools.md)，脚本语法请参阅 [Docs/ScriptLanguage.md](Docs/ScriptLanguage.md)。

## 脚本执行：一个工具，无限可能

`execute_script` 是 UnityUse 的核心。通过 C# 风格脚本，你可以完成任何 Unity 操作：

### 示例

```csharp
// 创建物体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);

// 添加组件
cube.AddComponent<Rigidbody>();

// 设置材质
var renderer = cube.GetComponent<MeshRenderer>();
renderer.material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Red.mat");

// 批量创建
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}
```

### 工作流

1. AI 创建临时脚本文件（如 `Temp/xxx.ucmd`）
2. 调用 `execute_script(script_path: "Temp/xxx.ucmd", delete_on_success: true)`
3. 执行成功后自动清理临时文件

## 插件系统

插件 (Addon) 是可复用的参数化脚本模块，使用 `.ucmd` 扩展名：

```csharp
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

## CLI 参考

```bash
# 扫描可用的 Unity 实例（自动发现本地管道 + 局域网 UDP 信标）
UnityUse scan

# 配对到指定 Unity 项目（本地 Editor）
UnityUse pair "MyProject"

# 配对到局域网 Runtime Player（TCP）
UnityUse pair 192.168.1.100:62211

# 或自动配对到第一个可用项目
UnityUse pair

# 列出场景层级
UnityUse list_hierarchy

# 获取物体详情
UnityUse get_object "Main Camera"

# 执行脚本
UnityUse execute_script "Temp/myscript.ucmd"

# 开发时使用 dotnet run
cd UnityUseCli && dotnet run -- scan
```

## 开发

```bash
# 构建整个解决方案
dotnet build

# 运行测试
dotnet test
```

## 文档

- [设计决策](Docs/DesignDecisions.md) - 设计理念、架构边界与 Non-Goals
- [架构设计](Docs/ARCHITECTURE.md) - 系统架构说明
- [工具说明](Docs/Tools.md) - 工具参考
- [脚本语言](Docs/ScriptLanguage.md) - UCMD 脚本语法
- [脚本调试器](UnityUsePackage/Docs/ScriptDebugger.md) - Unity 内置脚本调试工具
- [Agent Skill](NovaUnityUseSkill/Template/SKILL.md) - AI Agent Skill 定义

## 许可证

Apache License Version 2.0