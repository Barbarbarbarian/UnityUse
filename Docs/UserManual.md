# NovaUnityUse 使用手册

> 本手册面向 NovaUnityUse 的最终使用者，帮助你快速上手并高效使用 NovaUnityUse 控制 Unity 编辑器。

> **读者路线**：本手册是人类读者的入口（安装、概念、工作流、排查）。AI agent 请直接使用专用参考——UCMD 语法速成与全集见 [Embedded/script_ref/overview.md](Embedded/script_ref/overview.md)（与 `script_ref` 工具同源，也可直接经工具读取），工作流与命令速查见 [SKILL.md](../NovaUnityUseSkill/Template/SKILL.md)。本章"提示词示例"是人类抄写的提示模板，不是对 agent 的指令。

---

## 目录

- [简介](#简介)
- [模块组成](#模块组成)
- [安装](#安装)
- [快速开始](#快速开始)
- [提示词示例](#提示词示例)
- [核心概念](#核心概念)
- [常用命令](#常用命令)
- [脚本编写](#脚本编写)
- [IDE 插件](#ide-插件)
- [Addon 使用](#addon-使用)
- [最佳实践](#最佳实践)
- [问题排查](#问题排查)

---

## 简介

NovaUnityUse 是一个让 AI Agent 通过脚本驱动 Unity 的工具，同时支持 Editor（开发期）和打包后的 Runtime Player（运行时调试）：

- 创建、修改、删除场景物体
- 批量操作（批量创建、批量重命名等）
- 调整组件属性
- 获取场景信息和日志
- 截图查看场景状态

### 核心优势

| 特性 | 说明 |
|------|------|
| **自动连接** | 无需手动连接，命令执行时自动建立连接 |
| **双平台支持** | 一套工具同时覆盖 Editor 和 Runtime Player |
| **Named Pipe + TCP** | 本地用命名管道，局域网用 TCP 直连；UDP 自动发现为可选项（默认关，两端显式开启） |
| **批量高效** | 一个脚本完成多个操作 |
| **C# 风格语法** | 无需学习新语言，与 Unity C# 代码互通 |
| **安全沙箱** | 危险操作（网络/进程/工程目录外文件）一律拦截；序列化字段写入与组件增删走 Undo 通道（编辑器内可撤销）；方法调用类修改与 Play 模式变更不保证可撤销 |

---

## 模块组成

NovaUnityUse 发布包包含三个模块，你可以根据使用方式选择：

```
UnityUse_<version>/<platform>/
├── unity_use_cli_skill/       # CLI Skill - 命令行工具
│   ├── bin/UnityUse           # 可执行文件
│   ├── SKILL.md               # Skill 定义
│   └── references/            # 参考文档
│
├── unity_use_mcp/             # MCP Server - AI Agent 集成
│   ├── UnityMcpServer         # MCP 服务可执行文件
│   └── unity_use_mcp_skill/   # MCP Skill 定义
│
├── unity_use_package/         # Unity Package - 编辑器端
│   ├── Editor/                # 编辑器代码
│   ├── Runtime/               # 运行时代码
│   ├── Addons/                # 内置 Addon 脚本
│   └── Docs/                  # 文档
│
├── ScriptLanguage/            # UCMD 语言参考（章节文件，script_ref 命令同源）
├── UserManual.md              # 本手册
├── CSharpCompatibility.md     # 与 C# 的行为差异
├── Limitations.md             # 功能边界总索引
├── THIRD-PARTY-NOTICES.md     # 第三方组件许可声明
├── novaunity-client-plugin-dsh-<版本>.tgz  # DeepSeek Harness 插件（可选）
└── IdePlugins/                # IDE 插件（可选）
    ├── VSCode/                # VSCode 扩展（.vsix 安装包）
    └── JetBrains/             # JetBrains TextMate 语法包
```

### 使用方式

| 方式 | 说明 | 适用场景 |
|------|------|----------|
| **CLI Skill** | 通过命令行工具 `UnityUse` 控制 Unity | 脚本自动化、手动操作 |
| **MCP Server** | 通过 MCP 协议连接 AI Agent | Claude Code 等 AI 助手 |
| **DeepSeek 插件** | 将 `novaunity-client-plugin-dsh-<版本>.tgz` 安装进 DeepSeek Harness | DeepSeek 用户的原生工具面（含脚本调试套件） |
| **Unity Package** | 安装到 Unity 项目中 | 必需，提供通信服务 |

---

## 安装

### 前置条件

- Unity 2021.3 或更高版本
- 操作系统：Windows 深度验证，macOS 实测可用，Linux 为实验性支持
- 无需安装 .NET Runtime——发布物是自包含的单文件可执行（仅从源码构建时需要 .NET 10.0 SDK）

### 步骤 1：安装 Unity Package

1. 打开 Unity 项目
2. 打开 Package Manager（Window > Package Manager）
3. 点击 `+` 按钮，选择 "Add package from disk..."
4. 选择 `unity_use_package/package.json` 文件

或者直接将 `unity_use_package` 目录复制到 Unity 项目的 `Packages` 目录中。

### 步骤 2：安装依赖

UnityUsePackage 需要 Newtonsoft.Json。通过 Package Manager 安装 `com.unity.nuget.newtonsoft-json`。

### 步骤 3：配置 AI Agent

如果想让 AI Agent（如 Claude Code）自动控制 Unity，可以配置 MCP Server 或 CLI Skill。

**方式一：MCP Server**

在 AI Agent 的配置文件中添加 MCP Server。以 Claude Code 为例，在项目目录创建 `.claude/settings.local.json` 或 `.mcp.json`，并添加如下配置：

```json
{
  "mcpServers": {
    "unity-use": {
      "command": "C:/path/to/UnityMcpServer"
    }
  }
}
```
MCP 已包含“工作流程”和“语言参考”工具。AI Agent 可借助这两个工具来了解 NovaUnityUse MCP Server 的使用方法，故 unity_use_mcp_skill 为可选安装项。

**方式二：CLI Skill**

将 `unity_use_cli_skill` 目录复制或符号链接到 AI Agent 的 skills 目录中。

**方式三：DeepSeek 插件（DSH）**

DeepSeek Harness 用户可把发布包中的 `novaunity-client-plugin-dsh-<版本>.tgz` 安装进 Harness（按 DeepSeek Harness 的插件安装方式）。同一套核心工具以宿主原生工具面暴露（无需 schema 发现）；脚本调试走编辑器的 Script Debugger 窗口（debug_* 命令未封装为工具面）。

> **注意**：MCP 和 CLI Skill 方式二选一即可，无需同时安装；DeepSeek 插件与二者也不冲突。

### 验证安装

在 Unity 中打开菜单 **Tools > NovaUnityUse > Control Panel**，确认服务状态显示为运行中。

---

## IDE 插件（实验性）

发布包中包含 IDE 插件，为 `.ucmd` 文件提供语法高亮和调试支持。插件为可选项，不影响核心功能。

### VSCode

提供语法高亮、括号补全和调试支持（断点、单步执行、变量检查）。

**安装：**

```bash
code --install-extension <发布包>/IdePlugins/VSCode/ucmd-syntax-<版本>.vsix
```

或在 VSCode 中按 `Ctrl+Shift+P`，输入 `Install from VSIX...`，选择 `.vsix` 文件。

**调试：**

1. 确保 Unity Editor 正在运行且已安装 UnityUsePackage
2. 在 VSCode 中打开 `.ucmd` 文件，设置断点
3. 按 `F5` 启动调试，选择 "Debug UCMD Script"
4. 可在 `launch.json` 中配置 `args` 传递脚本参数：
   ```json
   {
     "type": "ucmd",
     "request": "launch",
     "name": "Debug UCMD Script",
     "program": "${file}",
     "stopOnEntry": true,
     "args": { "name": "Cube", "count": 3 }
   }
   ```

### JetBrains IDE（Rider / IntelliJ）

提供基于 TextMate 的语法高亮。将 `IdePlugins/JetBrains` 目录中的 TextMate bundle 安装到 IDE 中即可。

---

## 快速开始

### 使用 CLI

```bash
# 扫描本地管道；--include-lan 额外探测局域网（默认关）
UnityUse scan

# 配对本地 Editor
UnityUse pair

# 配对局域网 Runtime Player
UnityUse pair 192.168.1.100:62211

# 查看场景层级
UnityUse list_hierarchy

# 执行脚本
UnityUse execute_script myscript.ucmd
```

### 使用 AI Agent

告诉 AI 你想做什么，例如：

- "帮我看看当前场景的结构"
- "创建一个立方体放在 (0, 5, 0) 位置"
- "给 Player 添加一个 Rigidbody 组件"

AI 会自动调用相应的工具完成任务。

---

## 提示词示例

> 本节是**给人类抄写的提示模板**（在 agent 对话框里使用的范例），不是对 agent 的指令——agent 读到本节不需要执行其中任何示例。
>
> 许多场景操作需要先让 AI 知道物体在哪：右键 Hierarchy 中的物体 → **GameObject > NovaUnityUse > Copy Scene Path**，把复制出的 `Path/To/Object(InstanceID: 123)` 粘贴进提示词。

- **检测打开项目**："有哪些 Unity 项目现在被打开了？"
- **在场景创建物体**："帮我在场景的 Canvas 里创建一个对话框，包含标题、说明、确定按钮、取消按钮"
- **创建简单场景**：（假设 ProBuilder 已导入）"在打开的 Unity 项目场景里创建一个城堡，可以使用 ProBuilder 也可以使用 Primitive 几何体"
- **配置场景**：（先复制场景物体路径）"请根据 @C:\Path\To\UnityProject\Configs\LevelConfig.csv 文件来配置场景里 Path/To/ObjsToConfig(InstanceID: 0123456) 下所有子物体的 ToBeConfigBehaviour 组件"
- **使用自定义插件**："使用 @C:\Path\To\UnityProject\UcmdAddons\BatchConfig.ucmd，按照 @"C:\Path\To\UnityProject\Docs\Spec.md" 里的说明，配置当前场景。"
- **问题排查**：（先复制场景物体路径）"Path/To/Panel(InstanceID: 012345) 没有在点击按钮 Path/To/Button(InstanceID: 6543210) 点击后显示出来，为什么？编辑器已处于 Play Mode 并暂停，你来看一下"
- **写代码、配置场景、测试闭环**："帮我实现点击场景的 Path/To/Button(InstanceID: 012345) 弹出对话框完整功能。对话框显示 "Hello NovaUnityUse!"，点击 "OK" 按钮关闭。做完后你测试验证一下"
- **完整演示搭建**："从空场景（仅含 UI 素材包）搭建一个 ATP 合酶旋转催化教学演示：F0/F1 结构与质子流、β 三态循环、计数器、交互 UI、三个相机机位，并配测试——机制正确（每转 8 个 H⁺、3 个 ATP）"（README 首屏演示即此提示词的产物）

---

## 核心概念

### 无状态连接

NovaUnityUse 采用**无状态连接模式**：

- 每次命令执行时自动建立连接、执行完毕后断开
- 本地 Editor 使用 Named Pipe，局域网 Runtime 使用 TCP
- Unity 编译代码时不会影响下次调用
- 无需手动管理连接状态

### 场景物体路径

使用路径格式引用场景物体：

| 路径 | 说明 |
|------|------|
| `Main Camera` | 根级别的 Main Camera |
| `Canvas/Panel/Button` | Canvas → Panel → Button |
| `Player/Weapons/Sword` | 嵌套路径 |

> **注意**：路径不包含前导斜杠 `/`，名称区分大小写。

### UCMD 脚本

UCMD 是一种语法以 C# 为基底的脚本语言——大部分 C# 写法原样可用，用于操作 Unity 场景。完整的语法说明请参阅 [脚本语言参考](Embedded/script_ref/overview.md)。

```csharp
// 创建立方体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);
cube.name = "MyCube";
```

---

## 常用命令（CLI）

### 连接管理

| 命令 | 说明 |
|------|------|
| `scan` | 扫描本地管道实例（`--include-lan` 额外探测局域网，默认关） |
| `pair` | 配对 Unity 实例（自动识别 NamedPipe / TCP） |
| `version` | CLI 版本、构建标识与线协议版本（`--version` / `-v` 同义）；纯本地，不连接 Unity。与 `status` 的 `package_version` 对照，可发现 CLI 比工程里的包新 |

```bash
UnityUse scan                        # 实例清单带工程路径 / 版本 / 存活状态
UnityUse pair                        # 自动配对（仅一个实例时）
UnityUse pair /path/to/MyProject     # 按工程路径配对（完整路径 / 路径尾 Dev/MyGame / 目录名皆可）
UnityUse pair unity_use_myproject_a1b2c3d4   # 按完整管道名配对（旧形态，兼容旧配置；scan 文本输出不显示管道名，--json 携带可寻址 pipe 字段）
UnityUse pair 192.168.1.100:62211   # 按 host:port 配对（TCP）
```

### 场景探索

| 命令 | 说明 |
|------|------|
| `list_hierarchy` | 查看场景层级 |
| `get_object` | 获取物体详情 |
| `find_objects` | 搜索物体（支持正则、类型过滤） |
| `find_references` | 查找引用了指定物体的所有场景物体（Editor only） |

```bash
UnityUse list_hierarchy                    # 根级别
UnityUse list_hierarchy --depth=-1         # 递归所有层级
UnityUse get_object "Main Camera"          # 获取物体详情
UnityUse find_objects Enemy --max-results=10  # 按名称搜索
UnityUse find_objects -r "^Main.*"         # 正则匹配
UnityUse find_objects -t Camera            # 按组件类型过滤
UnityUse find_objects Main -t Camera       # 名称 + 类型组合
```

### Play 模式

| 命令 | 说明 |
|------|------|
| `play_mode` | 进入/退出 Play 模式（Editor only；返回跨域重载的 task_id） |

```bash
UnityUse play_mode --action=enter   # 立即返回 task_id
UnityUse await_log --filter "task completed id=<task_id>" --since "<响应 timestamp>" --timeout 150
UnityUse play_mode --action=exit
UnityUse play_mode --action=toggle
```

> 在 Play 中调用 `refresh_assets` 时，工具会请求退出并等待 `EnteredEditMode` 后才刷新/编译，**不会自动恢复 Play**。stub 与终态的 `play_mode_before/action/after` 和 `will_resume=false` 会明确披露这一状态变化。

### UI 交互

| 命令 | 说明 |
|------|------|
| `click_ui` | 点击 UI 元素（按路径或屏幕坐标；Play 模式下带射线验证） |
| `fill_input_field` | 填写输入框文本（TMP 与 Legacy 输入框都支持） |

```bash
UnityUse click_ui "Canvas/Panel/OKButton"
UnityUse click_ui --pos=960,540                      # 按屏幕坐标（像素，左下原点）
UnityUse fill_input_field "Canvas/Login/NameField" --value="player" --submit
```

### 时序脚本（USL）

需要键盘、拖拽、长按、逐字输入等帧级时序操作时，使用 USL 时序脚本（时间线式，一行一个动作）：

| 命令 | 说明 |
|------|------|
| `run_usl` | 执行 `.usl` 时序脚本或内联代码；一次被接受的运行一个 task_id |

```bash
UnityUse run_usl login_flow.usl
UnityUse await_log --filter "task completed id=<task_id>" --since "<响应 timestamp>"
UnityUse run_usl --code='click @Canvas/OKBtn' --backend=dispatch
UnityUse status   # 进度在 usl 节；最终真值用 status --task-id
```

语法速览与完整参考见 `usl_ref` 命令（见下文"文档命令"）。

### 日志与截图

| 命令 | 说明 |
|------|------|
| `get_logs` | 获取 Unity Console 日志（Runtime: 环形缓冲区最近 4000 条） |
| `await_log` | 阻塞等待日志条目出现（`--filter` 正则；客户端轮询 get_logs；仅 CLI，exit 0=命中 / 5=超时可重试） |

#### 三种客户端的异步等待对比

底层契约三者一致（统一 Task 生命周期、marker 为明细通道、envelope timestamp 锚点），差别只在**轮询循环住在哪**：

| 客户端 | 阻塞等待 | 任务查询 | 长脚本耐心 |
|---|---|---|---|
| CLI | `await_log`（唯一等待面；每次轮询新建连接，跨域重载存活） | `status --task-id` | `--timeout` |
| MCP | 无阻塞等待工具——**agent 自身是轮询循环**（`status(task_id)` 每 ~1s 一次工具调用即可） | `status(task_id)` / `status(tasks=true)` | `timeout_sec`（宿主自身的墙钟可能先行生效） |
| DSH 插件 | `wait=true`（插件内每 500ms 轮询 status，可中止） | 同 MCP | `timeout_sec`（每调用覆盖） |
| `capture_screenshot` | 截取视图；异步路径返回 task_id，文件落盘/超时才是终态 |

```bash
UnityUse get_logs --count=50 --level=error
UnityUse capture_screenshot --view=game
UnityUse await_log --filter "task completed id=<task_id>" --since "<响应 timestamp>"
# Runtime 截图输出示例: Screenshot scheduled (remote): C:\...\screenshot_xxx.png
```

### 脚本执行

| 命令 | 说明 |
|------|------|
| `execute_script` | 执行 UCMD 脚本 |
| `execute_stdin` | 从 stdin 管道读入脚本执行（绕开 shell 引号粉碎，多行/复杂代码首选） |
| `list_addons` | 列出可用的 Addon 脚本 |

```bash
UnityUse execute_script myscript.ucmd
UnityUse execute_script temp.ucmd --delete-on-success
UnityUse execute_script create.ucmd --args '{"name": "Cube"}'  # Windows 用户见下方说明
cat myscript.ucmd | UnityUse execute_stdin
```

### 测试

| 命令 | 说明 |
|------|------|
| `scan_tests` | 扫描 NUnit 测试（异步，返回 task_id；完整树在兼容 marker 中） |
| `run_tests` | 运行 NUnit 测试（异步，返回 task_id，EditMode only） |

```bash
# 扫描所有 EditMode 测试
UnityUse scan_tests
# 扫描所有模式（EditMode + PlayMode）
UnityUse scan_tests --test-mode=both
# 只扫描指定程序集
UnityUse scan_tests --assembly=MyGame.Tests

# 运行所有 EditMode 测试
UnityUse run_tests
# 运行指定夹具
UnityUse run_tests --fixture=MyGame.PlayerTests
# 运行单个用例
UnityUse run_tests --test=MyGame.PlayerTests.TakeDamage_ReducesHealth
```

> **注意**：`scan_tests` 和 `run_tests` 都立即返回 `task_id`。用 `await_log --filter "task completed id=<task_id>" --since <响应 timestamp>` 等待终态，或 `status --task-id` 拉取摘要（终态自带前 5 条失败明细 `failures[]`，全量在 `run_tests finished` marker）；NUnit 用例失败仍表示任务完成，编译/陈旧 DLL/启动失败则任务 failed。各命令完整参数用 `UnityUse help <command>` 查看。

### 内联执行与刷新资产

| 命令 | 说明 |
|------|------|
| `execute_code` | 内联执行 UCMD 代码（1-3 行探针，无需脚本文件） |
| `refresh_assets` | 刷新并触发编译；Play 中先等待回到 Edit 再编译且不自动恢复；返回 task_id 和 pre-state，最终 post-state 在任务完成结果中（Editor only） |
| `status [--task-id ID \| --tasks]` | 实例快照，或查询单个 / 活跃与近期异步任务（Editor 跨域重载，Player 进程内存） |

```bash
UnityUse execute_code --code='log("hello");'
UnityUse execute_code 'var go = GameObject.Find("Player"); log(go.name);'
UnityUse refresh_assets
UnityUse await_log --filter "task completed id=<task_id>" --since="<refresh_assets 返回的 timestamp>" --timeout 120
UnityUse status --task-id <task_id>   # 重连/上下文丢失后拉取同一最终裁决
UnityUse status --tasks              # stub 响应丢失时恢复任务句柄
```

`refresh_assets` stub 中的 `script_compile` 是导入前快照，尚未导入的新建/删除脚本不可见；`task completed` 和 `status --task-id` 中的 post-state 才是最终裁决。TaskRegistry 跨 domain reload 保留，Editor 重启清空；Request ID 仅是传输/调试字段，Agent 工作流只使用 Task ID。

`script_compile` 的截止线是产出或确认当前 dll 的那次编译的**起点**，而不是 dll mtime：内容相同的改动（touch、git checkout、改坏后恢复原样）编译一次即被确认——产物逐字节相同时 Unity 不复制 dll，mtime 不动属正常；编译进行中保存的编辑早于 dll 文件却不在 dll 里，会报 `stale` 并在 `raced_assemblies` / `raced_files` 中点名，再 refresh 一次即可。

`failed` 态按**最近一轮编译**归因：`failed_assemblies` 只列本轮真正编译失败的程序集；依赖它们、本轮被跳过的程序集进 `blocked_assemblies`，`blocked_by` 给出各自的上游根因。被跳过程序集的旧错误是历史，不要去改它们——先修 `failed_assemblies` 里的（`first_error` 取自有下游被跳过的根因）。`scan_tests` 的 `compile_errors` 对这类程序集给 `error_count: 0` 和 `blocked_by`；`run_tests` 的编译门禁同样指向上游根因。程序集依赖图取自 asmdef 的 references，图不可用时所有台账条目按失败上报。

失败的代码会转储到 `Temp/last_error_code.ucmd`——修正出错部分后用 `execute_script Temp/last_error_code.ucmd` 重跑即可。

### 文档命令（离线自助）

| 命令 | 说明 |
|------|------|
| `workflow` | 工作流程指南 |
| `script_ref [section]` | UCMD 语言参考（章节：builtin/csharp_diff/safety/addon；无参返回 overview——与 C# 相同的部分不重复，只讲差异与宿主 API） |
| `usl_ref [section]` | USL 语言参考（章节：reference/examples；无参返回 overview——行式 DSL 速览即全语言） |

```bash
UnityUse workflow
UnityUse script_ref safety        # 完整安全模型与限制定界表
UnityUse usl_ref reference
```

内容内嵌于程序集，离线可用、无需连接 Unity。

### 性能分析

| 命令 | 说明 |
|------|------|
| `profile_analyze` | 读取 Unity Profiler 缓冲，分析最差几帧的调用路径与 GC（仅 Editor） |

```bash
# 前置：先在 Unity 的 Profiler 窗口录制并复现到目标场景（工具只读，不控制录制）
UnityUse profile_analyze                        # 最近 120 帧，最差 3 帧详情
UnityUse profile_analyze --frames=60 --top=2    # 自定义窗口与详情帧数
UnityUse profile_analyze --dump                 # 生成文本深读报告到 Logs/（供 agent grep/分段读取）
UnityUse profile_analyze --dump=Reports/slow.txt  # 指定项目内相对路径
```

> **读榜规则**：marker 的 total 含子级时间（父子重叠），归因以 self 为主；`WaitForPresent` 主导 → GPU 瓶颈；Editor 数字不可外推真机。拿不准就把报告喂给你的 Agent 一起分析。

---

## 脚本编写

UCMD 语法以 C# 为基底（大部分 C# 写法原样可用），完整的语法说明请参阅 [脚本语言参考](Embedded/script_ref/overview.md)。

### 快速示例

```csharp
// 创建物体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);

// 查找并修改
var player = GameObject.Find("Player");
if (player != null) {
    player.transform.position = new Vector3(10, 0, 0);
}

// 批量创建
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}

// 添加组件
var rb = cube.AddComponent<Rigidbody>();
rb.mass = 10f;
```

### 内置功能

| 功能 | 说明 |
|------|------|
| `print(msg)` / `log(msg)` | 输出日志；集合实参按元素渲染（`[a, b, c]`、字典 `{k=v}`，超 20 个截断并注明总数） |
| `warn(msg)` / `error(msg)` | 输出警告/错误 |
| `dump()` | 输出所有变量 + 代码上下文 |
| `dump(expr)` | 输出指定表达式的值 + 代码上下文 |
| `parseJson(json)` | 解析 JSON 字符串 |
| `PropUtils.SetProperty()` | 设置序列化属性（含 `[SerializeField]` 私有字段）；Play 场景写入会在结果中标注 `play_session_only` 和 `persistence_note` |
| `findType("X")` | 按短名/全名查找类型，返回 `System.Type` 或 null；裸短名对应多个已加载类型时报错并列出候选（`Button`/`Image` 等 UI 类型名常见），改用全名 |
| `canResolveType("X")` | 检查沙箱能否解析此类型名 |
| `listTypesInAssembly("Assembly-CSharp", "Cast*")` | 列出程序集内匹配的类型 |

> Play Mode 下修改场景 GameObject/Component 属性只影响当前会话，退出 Play 会丢弃，不会保存到场景资产。执行结果会带 `play_session_only=true` 和 `persistence_note`；如需持久化，请退出 Play 后重新写入并保存场景。

### 安全限制

脚本沙箱是**名单制纵深防御**（静态源码名 + 运行时真实类型双层拦截），已知危险类目一律拒绝，拒绝时附变通指引：

- 文件系统写操作（`System.IO.File`/`Directory` 仅开放指定目录内的只读白名单方法：工程目录、dataPath、persistentDataPath、streamingAssetsPath、temporaryCachePath）
- 网络操作（`System.Net` 全族、`UnityWebRequest` 等）
- 进程 / 注册表 / 系统环境 / 原生互操作 / 线程阻塞调用，含进程衍生成员（`Application.OpenURL`、`RevealInFinder` 等）与编辑器杀伤 API（`EditorApplication.Exit`、`DisplayDialog`）
- 反射：读放行；写与任意 `Invoke`、`Assembly` 装载拦截。例外：`System.Reflection.Assembly` 实例面整体拦截（`GetName`/`GetTypes` 等纯读在内）——程序集/类型探查走 `listAssemblies` / `listTypesInAssembly` / `findType` / `getType`

> **如实声明**：黑名单无法穷尽全部 API，名单之外的未知危险成员理论上可达——沙箱是纵深防御的一层，不是隔离边界，**不要执行不可信来源的脚本**。完整安全模型与拦截类目见[脚本语言文档](Embedded/script_ref/safety.md)。

语言层面另**不支持**：

- 事件回调存储与委托值写入——lambda 双形态（表达式体 `x => x + 1` / 语句体 `x => { return ...; }`）均可用，LINQ 谓词需 `using System.Linq;`
- lock、async/await、类定义、命名参数

---

## 调试脚本

脚本报错或执行结果不如预期时，可通过以下方式排查。

### 使用 dump() 快速调试

在脚本关键位置插入 `dump()` 输出变量值和源代码上下文：

```csharp
var player = GameObject.Find("Player");
dump(player);                   // 输出单个变量的值 + 代码上下文
dump(player, 42, "test");       // 输出多个值
dump();                         // 输出所有变量
```

输出示例：
```
--- Dump ---
   11 | var player = GameObject.Find("Player");
   12 | player.transform.position = new Vector3(0, 5, 0);
>  13 | dump(player);  // ← here
   14 |
   15 | // ...
player = GameObject("Player")
  - transform: Transform("Player")
  - activeSelf: true
  - layer: 0
--- End Dump ---
```

### 使用 Script Debugger（Unity 内置）

通过 Unity 菜单 **Tools > NovaUnityUse > Script Debugger** 打开调试窗口：

- **普通执行**：点击 ▶ 运行脚本，查看输出结果
- **单步调试**：点击 ▶▶ 逐行执行，观察变量变化
- **变量监视**：每步自动显示所有变量的当前值

> 详细说明请参阅 [Script Debugger 文档](../UnityUsePackage/Docs/ScriptDebugger.md)。

### 使用 VSCode 调试

安装 VSCode UCMD 扩展后，可直接在 VSCode 中调试 `.ucmd` 脚本：

1. 确保 Unity Editor 正在运行
2. 在 VSCode 中打开 `.ucmd` 文件，设置断点
3. 按 `F5` 启动调试，支持断点、单步执行、变量检查

安装方式：
```bash
code --install-extension <发布包>/IdePlugins/VSCode/ucmd-syntax-<版本>.vsix
```

---

## Addon 使用

Addon 是可复用的参数化脚本，使用 `.ucmd` 扩展名。

### 查看可用 Addon

```bash
UnityUse list_addons
```

### 调用 Addon

**Linux/macOS:**
```bash
UnityUse execute_script create_game_object.ucmd --args '{"name": "Enemy"}'
```

**Windows PowerShell:**
```powershell
# --% 是 PowerShell 的停止解析符号，防止 JSON 中的引号被错误解析
UnityUse --% execute_script create_game_object.ucmd --args '{"name": "Enemy"}'
```

**Windows CMD:**
```cmd
UnityUse execute_script create_game_object.ucmd --args "{\"name\":\"Enemy\"}"
```

### 创建 Addon

在 `.ucmd` 文件开头添加元数据注释：

```ucmd
// @name 创建游戏物体
// @description 在指定位置创建物体
// @param name : string = "GameObject" "物体名称"
// @param position : Vector3 = new { x = 0, y = 0, z = 0 } "初始位置"

var go = new GameObject(name);
go.transform.position = position;
return go;
```

更多 Addon 格式说明请参阅 [脚本语言参考 - Addon 格式](Embedded/script_ref/addon.md)。

---

## 最佳实践

### 1. 临时脚本工作流

对于一次性操作，使用 `--delete-on-success` 自动清理：

```bash
# 1. 编写临时脚本到 Temp/temp.ucmd
# 2. 执行并自动删除
UnityUse execute_script Temp/temp.ucmd --delete-on-success
```

### 2. 先查看再操作

执行脚本前，先了解场景结构：

```bash
UnityUse list_hierarchy --depth=-1
UnityUse get_object "Player"
```

### 3. 检查执行结果

脚本执行后，查看日志确认结果：

```bash
UnityUse get_logs --count=20
```

### 4. 使用截图验证

对于视觉相关的操作，截图确认效果：

```bash
UnityUse capture_screenshot --view=game
```

### 5. 版本控制建议

在 `.gitignore` 中添加：

```
.unityuse/
Temp/
```

---

## 问题排查

### 无法连接到 Unity

**症状**：返回 "No Unity instance found" 或 "Connection failed"

**解决方案**：

1. 确认 Unity 编辑器正在运行，或 Runtime Player 已启动
2. 确认 UnityUsePackage 已正确安装（Editor）或 `UnityUseRuntimeServer` 组件已挂载（Runtime）
3. 运行 `UnityUse scan` 检查是否能看到 Unity 实例
4. 对于 Runtime Player，确认 TCP 端口（默认 62211）未被防火墙阻止
5. 检查 Unity Console 是否有错误日志

**常见原因**：
- Unity 编辑器未启动或正在编译
- UnityUsePackage 未正确安装
- Runtime Player 未启用 TCP（`_tcpPort` 设为 0）
- 防火墙拦截 TCP 连接
- 跨机场景：局域网自动发现默认关闭（安全考虑，两端显式开启）——Player 侧在 `UnityUseRuntimeServer` 勾选 **Enable Lan Discovery**，客户端用 `scan --include-lan`；或跳过发现，直接 `pair <host>:62211` 直连（知道 IP 时最快）

### 配对配置指向失效管道

**说明**：包升级等导致管道名变化（`unity_use_<项目名>_<8位路径哈希>`）后，旧配置指向不存在的管道。

**解决方案**：通常无需处理——配置按 `project_path` 自愈（同一工程的管道改名会被自动重指向，stderr 宣布）。确要换目标工程时：

```bash
UnityUse pair /path/to/newprojectname
```

### 多个 Unity 实例

**症状**：返回 "Multiple Unity instances found (N): ..."（清单带各实例的工程路径）

**解决方案**：

```bash
UnityUse scan  # 查看所有实例（含工程路径）
UnityUse pair /path/to/target/project  # 按工程路径选择目标
```

**注**：站在目标工程目录（或其子目录）里时，多实例会按 cwd 自动消歧，无需手动 pair。

### 脚本执行失败

**症状**：execute_script 返回错误

**排查步骤**：

1. 运行 `UnityUse get_logs --level=error` 查看详细错误
2. 检查脚本语法是否正确
3. 检查脚本路径是否正确
4. 确认没有使用禁止的 API

**调试方法**：

- 在关键位置插入 `dump(变量名)` 查看变量值和代码上下文
- 使用 Unity 内置的 Script Debugger（**Tools > NovaUnityUse > Script Debugger**）单步执行、观察变量
- 使用 VSCode UCMD 扩展设置断点、单步调试（需 Unity Editor 运行中）

**常见脚本错误**：
- 点分类型声明语句（如 `TMPro.TMP_Text t = ...`）→ 报 `Unexpected token: 'TMPro'`——声明用 `var` 或 `using` + 短名；点分名在方法参数位置可用
- 变量未声明直接使用
- 类型不匹配
- 调用不存在的方法或属性
- 类型解析失败（GetComponent/AddComponent/new 报"无法解析类型"）→ 用 `findType("X")` 查全名、`canResolveType("X")` 检查沙箱能否解析
- 使用了禁止的 API

### 对象创建超过上限

**症状**：报 `Object creation limit exceeded (max 512 per script)...`

**解决方案**：

1. 把工作拆成多个脚本分批执行（推荐）
2. 确需提高上限：在 Unity 菜单 **Tools > NovaUnityUse > Control Panel** 的"脚本执行限制"中调整

**注意**：报错前已创建的对象不会自动回滚（错误信息会列出最后创建的 3 个对象，便于圈定清理范围）——先检查场景（`list_hierarchy`）、清理多余对象，再重试。

### Unity 连接管道断开

**说明**：这是正常现象。可能是在使用调试器进行单步调试，导致管道断开。

**解决方案**：无需处理。下次命令执行会自动重新连接。

---

## 更多文档

- [脚本语言参考](Embedded/script_ref/overview.md) - 完整的 UCMD 语法说明（章节目录）
- [与 C# 兼容性说明](CSharpCompatibility.md) - UCMD 与 C# 行为差异对照
- [功能边界](Limitations.md) - 系统做不到与不承诺的事（发布物随附）
- [架构设计](ARCHITECTURE.md) - 系统架构说明
- [脚本调试器](../UnityUsePackage/Docs/ScriptDebugger.md) - Unity 内置脚本调试工具
