# NovaUnityUse

让 AI Agent 通过脚本驱动 Unity，也提供实用的编辑器增强功能。支持 CLI 和 MCP 两种 AI 接入方式，同时本地 Editor（Named Pipe）和打包后的 Runtime Player（TCP + UDP 信标）均可连接。

## 为什么选择 NovaUnityUse

### Script is All You Need

> "Less, but Better." — Dieter Rams

NovaUnityUse 采用"精简工具 + 脚本驱动"的设计理念：工具只做需要专门后端或结构化返回的高频操作，任意 Unity API 操作的长尾交给脚本——而非为每个 Unity API 包装独立工具。两套脚本系统按域分工：**UCMD**（C# 风格通用命令脚本）与 **UIS**（时间线式输入模拟脚本）。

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
| **编辑器增强** | Hierarchy 右键菜单、内置 Script Debugger、Addon 可复用脚本，不接 AI 也能用 |

### 亮点特性

具体能力的通俗版说明；实现细节见 [Docs/Highlights.md](Docs/Highlights.md)。

- **AI 写错也能一次改对**：脚本还没执行，常见错误（找未激活的物体、用错 TMP 组件基类、误用会卡死编辑器的等待调用）就会被标出来，提示直接写明"为什么错、应该改成什么"——少走试错弯路
- **不会有"假成功"**：操作被 Unity 悄悄拒绝时（比如 Prefab 保存被拒），拒绝原因直接出现在返回结果里——AI 不会误以为已经改好、再基于错误认知继续干活
- **改 UI 前就知道该改哪**：读取物体信息时，UI 物体附带它在屏幕上的实际位置，以及尺寸由谁控制（父级布局组件还是自身设置）——避免"改了又被布局系统改回去"的无效操作
- **AI 能看懂截图坐标**：截图可以叠加带数值的坐标网格，AI 报出的点击位置有真凭实据；还能先在截图上画出十字线自我检验，确认对准了再真正点击
- **以帧计的时机也能自动化**："等面板出现立刻点按钮""长按 30 帧再松开"这类 AI 反应速度赶不上的时序操作，写成输入脚本交给 Unity 按帧执行
- **AI 能做性能分析**：一条命令读取 Profiler 数据、定位最差帧的原因，不需要人工打开 Profiler 窗口再转述给它
- **AI 写的脚本也能断点调试**：逐语句执行、查看每一步的变量——出错时能看到坏在哪一步，而不是只拿到一个报错
- **放心的安全边界**：脚本可以自由读取场景，修改走可撤销通道（支持 Undo）；网络、进程、工程目录之外的文件操作一律拦截

### 技术特点

- **Named Pipe + TCP 双通道**：本地使用命名管道（零配置自动发现），局域网使用 TCP + UDP 信标发现
- **运行时调试**：连接打包后的 Player 进行 Live Debug（挂载 `UnityUseRuntimeServer` 组件）
- **脚本语法兼容 C#**：LLM 可直接生成，无需学习新语法
- **内置安全检查**：双层名单制沙箱（静态源码名 + 运行时真实类型），拒绝时附变通指引；名单制如实声明非隔离边界，详见[脚本语言文档](Docs/ScriptLanguage.md)安全模型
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

## 即使不接 AI Agent 也有价值

NovaUnityUse 的部分功能本身就是实用的 Unity 编辑器增强，无需任何 AI 接入即可提升日常开发效率。

### Hierarchy 右键菜单

在 Hierarchy 窗口中右键任意 GameObject → `NovaUnityUse/`，可快速复制诊断信息：

| 菜单 | 输出 |
|------|------|
| **Copy Scene Path** | 层级路径 + InstanceID，如 `Parent/Child (InstanceID: 12345)` |
| **Copy Hierarchy** | 树状子物体结构，支持深度 1/2/3/5/All，含组件标签、激活状态、InstanceID |
| **Copy Object Info** | 完整组件属性清单：每个组件的类型、启用状态、所有属性值 |

常用于：快速获取物体路径给代码使用、导出场景结构做文档、排查组件配置。

### UCMD 脚本系统

内置的 UCMD 脚本引擎可以脱离 Agent 独立使用——直接在 Unity 里写、调、跑：

| 入口 | 说明 |
|------|------|
| **Script Debugger** (`Tools/NovaUnityUse/Script Debugger`) | 完整的脚本 IDE：语法校验、多错误收集、执行、**单步调试**（Step Into / Run To Line）、变量快照、参数面板 |
| **UcmdFileBehaviour** 组件 | 挂载到 GameObject，关联 `.ucmd` 文件，脚本中的 `Awake`/`Start`/`Update` 等函数自动映射到 Unity 生命周期 |
| **UcmdInlineBehaviour** 组件 | 脚本直接写在 Inspector 的 TextArea 中，无需外部文件，适合快速原型 |
| **自定义 Inspector** | 两个 Behaviour 组件在 Inspector 中展示脚本元数据、参数覆盖、生命周期开关、函数/变量列表 |
| **热重载** | 运行时修改脚本后调用 `Reload()`，支持保留变量状态 |

典型场景：快速原型验证逻辑、设计师编写简单交互行为、运行时热修复。

### Addon 系统（可复用脚本）

Addon 是带参数元数据的 `.ucmd` 脚本，**既可在 Script Debugger 中手动执行，也可被 AI Agent 通过 `execute_script` 直接调用**——同一份脚本，两种用法：

```
// @name Create GameObject
// @description 创建一个新的 GameObject
// @param name : string = "GameObject" "物体名称"
// @param position : Vector3 = {x:0, y:0, z:0} "初始位置"

var newGo = new GameObject(name);
newGo.transform.position = position;
return newGo;
```

**内置 Addon（7 个）：**

| Addon | 分类 | 说明 |
|------|------|------|
| Create GameObject | — | 创建带名称和位置的 GameObject |
| Create UI Button | UI Template | 创建 UI 按钮（支持文本、锚点、尺寸、颜色） |
| Create UI Panel | UI Template | 创建 UI 面板（支持拉伸/居中/自定义锚点） |
| Create UI Dialog | UI Template | 创建对话框（标题、正文、确认/取消按钮） |
| Create UI Text | UI Template | 创建 UI 文本（字体大小、对齐、颜色） |
| Instantiate Prefab | Scene Operation | 从指定路径实例化 Prefab |
| Find Assets | Asset | 按名称和类型搜索项目资产，返回路径列表 |

**发现与使用：**
- `Tools/NovaUnityUse/Browse Addons...` — 弹窗浏览/搜索所有 Addon，一键打开
- Script Debugger 中可直接编辑和执行任何 Addon
- 自己写 `.ucmd` 文件，加上 `@name`/`@param` 元数据即可被自动发现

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
| `refresh_assets` | ✓ | ✓ | - | 强制刷新资产数据库，触发脚本编译（Editor only） |
| `scan_test` | ✓ | ✓ | - | 扫描 NUnit 测试（异步 stub + marker log 轮询，Editor only） |
| `run_tests` | ✓ | ✓ | - | 运行 NUnit 测试（异步 stub + marker log 轮询，EditMode only） |
| `play_mode` | ✓ | ✓ | - | 进入/退出 Play 模式（Editor only；`--wait` 轮询确认切换完成） |
| `click_ui` | ✓ | ✓ | ✓ | 点击 UI 元素（dispatch 后端：射线验证 + 指针事件序列；编辑模式降级为仅分发） |
| `fill_input_field` | ✓ | ✓ | ✓ | 填写输入框文本（TMP/Legacy 双类型；CLI：`fill_inputfield`） |
| `run_input_script` | ✓ | ✓ | ✓ | 执行 UIS 输入脚本（CLI：`input_script`） |
| `get_input_status` | ✓ | ✓ | ✓ | 查询输入脚本状态（CLI：`input_status`） |
| `abort_input` | ✓ | ✓ | ✓ | 中止输入脚本并释放按住的输入（CLI：`input_abort`） |
| `record_input` | ✓ | ✓ | - | 录制实时输入为 .uis 脚本（Editor only；CLI：`rec`） |
| `profile_analyze` | ✓ | ✓ | - | Profiler 帧分析（Editor only；CLI：`profile`） |
| `workflow` | - | ✓ | - | 获取工作流程指南（AI 自助） |
| `script_ref` | - | ✓ | - | 获取脚本语言参考（AI 自助） |
| `uis_ref` | - | ✓ | - | 获取 UIS 输入脚本语言参考（AI 自助） |

> **MCP debug 档**：`click_ui` 与 `fill_input_field` 在 MCP 端默认不注册（压缩 agent 的工具列表上下文），需要时设环境变量 `UNITYUSE_MCP_DEBUG=1`（全部）或 `UNITYUSE_MCP_DEBUG=click_ui,fill_input_field`（按名）后重启会话。CLI / Runtime 管道不受影响，两命令始终可用。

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
- [项目亮点](Docs/Highlights.md) - 完整亮点清单（AI 错误工程 / grounding / UIS / 沙箱 / 调试与回归）
- [架构设计](Docs/ARCHITECTURE.md) - 系统架构说明
- [工具说明](Docs/Tools.md) - 工具参考
- [脚本语言](Docs/ScriptLanguage.md) - UCMD 脚本语法
- [脚本调试器](UnityUsePackage/Docs/ScriptDebugger.md) - Unity 内置脚本调试工具
- [UIS 输入录制器](Docs/UISInputRecorder.md) - 把实时操作录成 .uis 脚本
- [Agent Skill](NovaUnityUseSkill/Template/SKILL.md) - AI Agent Skill 定义

## 许可证

Apache License Version 2.0