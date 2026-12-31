# UnityUse 使用手册

> 本手册面向 UnityUse 的最终使用者，帮助你快速上手并高效使用 UnityUse 控制 Unity 编辑器。

> **读者路线**：本手册是人类读者的入口（安装、快速上手、提示词示例、排查、卸载）。AI agent 请直接使用专用参考——UCMD 语法速成与全集见 [Embedded/script_ref/overview.md](Embedded/script_ref/overview.md)（与 `script_ref` 工具同源，也可直接经工具读取），工作流与命令速查见 [SKILL.md](../UnityUseSkill/Template/SKILL.md)。本章"提示词示例"是人类抄写的提示模板，不是对 agent 的指令。

---

## 目录

- [简介](#简介)
- [模块组成](#模块组成)
- [安装](#安装)
- [IDE 插件](#ide-插件实验性)
- [快速开始](#快速开始)
- [提示词示例](#提示词示例)
- [问题排查](#问题排查)
- [卸载](#卸载)
- [更多文档](#更多文档)

---

## 简介

UnityUse 是一个让 AI Agent 通过脚本驱动 Unity 的工具，同时支持 Editor（开发期）和打包后的 Runtime Player（运行时调试）：

- 探测项目与场景信息
- 搭建场景、批量配置组件
- 复用已有脚本（Addon）执行常用操作
- 运行测试套件、进入 Play 模式自动测试，并通过日志与截图验证改动、排查问题
- 在多个 agent 会话之间交错工作；在多个 Unity 项目之间并行工作
- 组合上述能力，配合 Harness（如 Claude Code、DeepSeek Harness 等）自带的工具，以及您在其上配置的其他 MCP、Skill，自动在 Unity 里实现完整功能特性

---

## 模块组成

UnityUse 发布包包含三个模块，你可以根据使用方式选择：

```
UnityUse_<version>/<platform>/
├── unity-use/       # CLI Skill - 命令行工具
│   ├── bin/UnityUse           # 可执行文件
│   ├── SKILL.md               # Skill 定义
│   ├── references/            # 参考文档
│   └── assets/unity_use_package.zip  # 内嵌 Unity 包（Agent 据此安装，见安装节）
│
├── unity_use_mcp/             # MCP Server - AI Agent 集成
│   └── UnityMcpServer         # MCP 服务可执行文件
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
├── unityuse-client-plugin-dsh-<版本>.tgz  # DeepSeek Harness 插件（可选）
└── IdePlugins/                # IDE 插件（可选）
    ├── VSCode/                # VSCode 扩展（.vsix 安装包）
    └── JetBrains/             # JetBrains TextMate 语法包
```

> `bin/` 与 `unity_use_mcp/` 内随附的 `.pdb` 为调试符号文件（供二进制安全审计使用；可安全删除，不影响功能）。

### 使用方式

| 方式 | 说明 | 适用场景 |
|------|------|----------|
| **CLI Skill** | 通过命令行工具 `UnityUse` 控制 Unity | 脚本自动化、手动操作 |
| **MCP Server** | 通过 MCP 协议连接 AI Agent | Claude Code 等 AI 助手 |
| **DeepSeek 插件** | 将 `unityuse-client-plugin-dsh-<版本>.tgz` 安装进 DeepSeek Harness | DeepSeek 用户的原生工具面（含脚本调试套件） |
| **Unity Package** | 安装到 Unity 项目中 | 必需，提供通信服务 |

---

## 安装

### 前置条件

- Unity 2022.3（充分验证的主力版本）；Unity 2021.3 LTS 可用，属实验性支持
- 操作系统：Windows 深度验证，macOS 实测可用，Linux 为实验性支持
- macOS 注意：浏览器下载的归档带 GateKeeper 隔离标记——解压后执行一次 `xattr -dr com.apple.quarantine <解压目录>` 即可（或系统设置 → 隐私与安全性 → 仍要打开）
- 无需安装 .NET Runtime——发布物是自包含的单文件可执行（仅从源码构建时需要 .NET 10.0 SDK）；可选的 TypeScript 版 CLI（下方方式四）额外需要 Node 18+

### 步骤 1：安装 Unity Package

1. 打开 Unity 项目
2. 打开 Package Manager（Window > Package Manager）
3. 点击 `+` 按钮，选择 "Add package from disk..."
4. 选择 `unity_use_package/package.json` 文件

或者直接将 `unity_use_package` 目录复制到 Unity 项目的 `Packages` 目录中。

也可以交给 AI Agent 完成：Agent Skill 集成自带 `unity-use/assets/unity_use_package.zip` 与[安装指引](../UnityUseSkill/Template/references/install.md)，对 agent 说"配置这个 Unity 工程"即可；首次安装后需将编辑器切到前台触发导入。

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
MCP 内嵌 `workflow` / `script_ref` 自助文档工具（离线可用），AI Agent 可借其了解 UnityUse MCP Server 的使用方法，无需额外安装。

**方式二：CLI Skill**

优先使用你 Harness 的 Skill 安装入口（如"安装技能"按钮选择 Skill 目录），或将 `unity-use` 目录复制/符号链接到 AI Agent 的 skills 目录中。

**方式三：DeepSeek 插件（DSH）**

DeepSeek Harness 用户可把发布包中的 `unityuse-client-plugin-dsh-<版本>.tgz` 安装进 Harness（按 DeepSeek Harness 的插件安装方式）。同一套核心工具以宿主原生工具面暴露（无需 schema 发现）；脚本调试走编辑器的 Script Debugger 窗口（debug_* 命令未封装为工具面）。

> **注意**：MCP 和 CLI Skill 方式二选一即可，无需同时安装；DeepSeek 插件与二者也不冲突。

### 方式四：TypeScript 版 CLI（npm）

同一套命令面也以零依赖 Node bundle 的形态发布在 npm——面向拒绝二进制文件的 harness 与 skill 平台：

```sh
npm install -g unityuse    # 或免安装直跑：npx unityuse <命令>
```

需要 Node 18+（或 bun），以及编辑器侧已装 Unity 包（上面的步骤一——npm 版只替换客户端可执行文件，Unity 包不可省略）。命令、参数、`--json` 契约与退出码与 .NET CLI 完全一致：对等性由「从 .NET 引擎录制的黄金用例在每次构建时重放」的 CI 门锁定。首次 `pair` 与 .NET CLI 相同——把连接写进 `<cwd>/.unityuse/connection`；`unityuse version` 的构建串以 `.ts` 结尾，两个引擎永不混淆。

### 验证安装

在 Unity 中打开菜单 **Tools > UnityUse > Control Panel**，确认服务状态显示为运行中。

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

以下示例中的 `UnityUse` 指 `unity-use/bin/` 下的可执行文件（Windows 为 `UnityUse.exe`）：可将该目录加入 PATH，或直接用相对/绝对路径调用。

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

告诉 AI 你想做什么，例如（装好配对后建议按序试一遍，快速验证安装）：

- "有哪些 Unity 项目现在被打开了？"——agent 应能报出当前打开的工程
- "创建一个立方体放在 (0, 5, 0) 位置"——Scene 视图应立刻出现立方体
- 右键场景物体 **GameObject > UnityUse > Copy Scene Path** 后粘贴问："这个物体有哪些组件？"——应返回组件清单

三条全过即安装就绪。AI 会自动调用相应的工具完成任务。

---

## 提示词示例

> 本节是**给人类抄写的提示模板**（在 agent 对话框里使用的范例），不是对 agent 的指令——agent 读到本节不需要执行其中任何示例。
>
> 许多场景操作需要先让 AI 知道物体在哪：右键 Hierarchy 中的物体 → **GameObject > UnityUse > Copy Scene Path**，把复制出的 `Path/To/Object(InstanceID: 123)` 粘贴进提示词。

- **在场景创建物体**："帮我在场景的 Canvas 里创建一个对话框，包含标题、说明、确定按钮、取消按钮"
- **创建简单场景**：（假设 ProBuilder 已导入）"在打开的 Unity 项目场景里创建一个城堡，可以使用 ProBuilder 也可以使用 Primitive 几何体"
- **配置场景**：（先复制场景物体路径）"请根据 @C:\Path\To\UnityProject\Configs\LevelConfig.csv 文件来配置场景里 Path/To/ObjsToConfig(InstanceID: 0123456) 下所有子物体的 ToBeConfigBehaviour 组件"
- **使用自定义插件**："使用 @C:\Path\To\UnityProject\UcmdAddons\BatchConfig.ucmd，按照 @"C:\Path\To\UnityProject\Docs\Spec.md" 里的说明，配置当前场景。"
- **问题排查**：（先复制场景物体路径）"Path/To/Panel(InstanceID: 012345) 没有在点击按钮 Path/To/Button(InstanceID: 6543210) 点击后显示出来，为什么？编辑器已处于 Play Mode 并暂停，你来看一下"
- **写代码、配置场景、测试闭环**："帮我实现点击场景的 Path/To/Button(InstanceID: 012345) 弹出对话框完整功能。对话框显示 "Hello UnityUse!"，点击 "OK" 按钮关闭。做完后你测试验证一下"
- **完整演示搭建**："从空场景（仅含 UI 素材包）搭建一个 ATP 合酶旋转催化教学演示：F0/F1 结构与质子流、β 三态循环、计数器、交互 UI、三个相机机位，并配测试——机制正确（每转 8 个 H⁺、3 个 ATP）"（README 首屏演示即此提示词的产物）

## 问题排查

### 无法连接到 Unity

**症状**：返回 "No Unity instance found" 或 "Connection failed"

**常见原因**：
- Unity 编辑器未启动或正在编译
- UnityUsePackage 未正确安装
- Runtime Player 未启用 TCP（`_tcpPort` 设为 0）
- 防火墙拦截 TCP 连接
- 跨机场景：局域网自动发现默认关闭（安全考虑，两端显式开启）——Player 侧在 `UnityUseRuntimeServer` 勾选 **Enable Lan Discovery**，客户端用 `scan --include-lan`；或跳过发现，直接 `pair <host>:62211` 直连（知道 IP 时最快）

**解决方案**：

1. 确认 Unity 编辑器正在运行，或 Runtime Player 已启动
2. 确认 UnityUsePackage 已正确安装（Editor）或 `UnityUseRuntimeServer` 组件已挂载（Runtime）
3. 运行 `UnityUse scan` 检查是否能看到 Unity 实例
4. 对于 Runtime Player，确认 TCP 端口（默认 62211）未被防火墙阻止
5. 检查 Unity Console 是否有错误日志

### 多个 Unity 实例

**症状**：返回 "Multiple Unity instances found (N): ..."（清单带各实例的工程路径）

**解决方案**：使用 pair 工具时，指明需要配对的工程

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
- 使用 Unity 内置的 Script Debugger（**Tools > UnityUse > Script Debugger**）单步执行、观察变量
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
2. 确需提高上限：在 Unity 菜单 **Tools > UnityUse > Control Panel** 的"脚本执行限制"中调整

**注意**：报错前已创建的对象不会自动回滚（错误信息会列出最后创建的 3 个对象，便于圈定清理范围）——先检查场景（`list_hierarchy`）、清理多余对象，再重试。

### Unity 连接管道断开

**说明**：这是正常现象。可能是在使用调试器进行单步调试，导致管道断开。

**解决方案**：无需处理。下次命令执行会自动重新连接。

---

## 卸载

按接入方式移除对应部分，互不影响：

- **Unity Package**：Package Manager 中选中 UnityUse Package → **Remove**；或直接删除项目 `Packages/` 下的包目录（目录名随安装方式而异：人工复制为 `unity_use_package/`，Agent 解包安装为 `com.cybermaestro.unityuse/`）。项目里的 `.unityuse/` 连接配置目录可一并删除
- **Newtonsoft Json 依赖**（安装步骤 2 装入）：可按项目实际需要，保留或删除 Newtonsoft Json。若需删除，在 Package Manager 移除 `com.unity.nuget.newtonsoft-json`（或删除 `Packages/manifest.json` 中的对应条目）
- **Agent Skill**：从 Harness 的 skills 目录移除 `unity-use/` 目录（或在 Harness 的技能管理界面卸载）
- **MCP Server**：从 MCP 配置（如 `.mcp.json`）中移除注册条目；若有常驻的 `UnityMcpServer` 进程，结束它
- **DeepSeek 插件**：按 DeepSeek Harness 的插件管理方式卸载 `unityuse-client-plugin-dsh`

---

## 更多文档

- [脚本语言参考](Embedded/script_ref/overview.md) - 完整的 UCMD 语法说明（章节目录）
- [与 C# 兼容性说明](CSharpCompatibility.md) - UCMD 与 C# 行为差异对照
- [功能边界](Limitations.md) - 系统做不到与不承诺的事（发布物随附）
- [架构设计](ARCHITECTURE.md) - 系统架构说明
- [脚本调试器](../UnityUsePackage/Docs/ScriptDebugger.md) - Unity 内置脚本调试工具
