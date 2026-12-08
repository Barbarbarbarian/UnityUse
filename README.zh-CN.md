[English](README.md) | 简体中文

# UnityUse

> Script is (almost) All You Need.

UnityUse 让您的 AI Agent 顺畅、高效、安全地操控 Unity——用两套为此专造的脚本语言（Unity 操作命令语言 UCMD、Unity 时序脚本语言 USL）减少工具调用轮次、执行时长与词元消耗；靠执行脚本无法高效完成的功能由数量精简的一组工具兜底。您的 AI Agent 可以用它完整执行从配置、修改到验证的闭环 Unity 操作：

- 探测项目与场景信息
- 搭建场景、批量配置组件
- 复用已有脚本（Addon）执行常用操作
- 运行测试套件、进入 Play 模式自动测试，并通过日志与截图验证改动、排查问题
- 在多个 agent 会话之间交错工作；在多个 Unity 项目之间并行工作
- 组合上述能力，配合 Harness（如 Claude Code、DeepSeek Harness 等）自带的工具，以及您在其上配置的其他 MCP、Skill，自动在 Unity 里实现完整功能特性

UnityUse 提供三种 Harness 接入形式（任选其一）：MCP, Skill/CLI, DeepSeek Harness Plugin

<p align="center">
  <img src="Docs/Img/ATP_synthase_Demo.gif" width="720" alt="ATP 合酶旋转催化教学演示 GIF"/>
  <br>
  <em>AI Agent 用 UnityUse 端到端搭建的 ATP 合酶旋转催化教学演示。如图所示：211 个 GameObject（789 个序列化对象），9 个自写 MonoBehaviour 的 33 个实例驱动 227 个序列化字段槽位；26 万顶点的磷脂双分子层；23 个世界标注；9 按钮中文 HUD。整个场景由 7 个 UCMD 脚本搭建；因 UCMD 的沙盒安全限制、循环次数上限与语法表达范围，仅在网格编辑操作上调用一个编辑期 C# 辅助类；运行时行为由 12 个运行时 C# 类（9 个 MonoBehaviour + 3 个工具类）实现；129 个 EditMode 测试守护以上全部。几何按冷冻电镜结构 6J5J 逐链实测（1 单位 = 1 nm）；机制——每转动一圈产生 8 H⁺ / 3 ATP、质子在 a 亚基两条半通道之间随环转动、β 每 120° 在「松散 → 紧密 → 开放」状态之间轮换——逐条对得上文献。本场景的早期迭代版本是下方跨工具基准评测的参照对象（页首动图为当前状态）。</em>
</p>

## 为什么选择 UnityUse

> "Less, but Better." — Dieter Rams

| 优势                          | 说明                                                                                                                                                                              |
| --------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **上下文精简**                   | 不为每个 Unity API 包装工具，为 LLM 留出注意力空间理解你的项目。任意 Unity API 操作的长尾交给脚本执行工具，其余工具有意保持精简、克制，仅做脚本做不到、不容易做对，或高频常用的功能                                                                         |
| **场景操作脚本（UCMD）**            | 自研 **UCMD** 脚本语言：面向 Agent 的 Unity 编辑器、运行时操作的脚本语言。语法高度兼容 C#。可完成场景搭建、对象赋值与接线等常见 Unity 操作，并提供对 AI Agent 友好的报错提示；解释执行，改脚本即跑，无编译与域重载等待；无需放入 Assets 目录、不会进入项目程序集。自带相关帮助文档，Agent 可随时查阅 |
| **批量高效**                    | 一个脚本执行多个操作，无需多次往返通信；脚本即代码——可调试、可参数化、可复用、可插件化（Addon）。自带用于执行常用操作（如创建 UI 元素）的插件                                                                                                   |
| **放心的安全边界**                 | 脚本执行沙箱会拦截网络、进程、工程目录之外的文件操作、JSON 类型注入等高风险操作                                                                                                                                      |
| **时序脚本（USL）**               | 支持使用自研脚本 **Unity Sequence Language (USL)** 来编排按键/点击/拖拽/长按及其组合等帧级时序操作与编辑器动作                                                                                                      |
| **编辑器后台自动化**                | 经 Control Panel"允许后台运行"或脚本开启后，失焦 EditMode 仍可执行 Agent 命令（空闲更新会降频），Play Mode 在未暂停时可持续推进；脚本执行沙箱会拦截会弹出模态弹框的 API（避免早晨到工位时发现 agent 工作被弹出的保存场景对话框阻断）                                  |
| **跨域重载持续工作**                | 无状态短连接无惧域重载黑障——长工作流（改代码 → 刷新 → 重测 → 进 Play 验证）全程无需人工重连或重启编辑器（与同类方案横向对比实测：整个评测周期零人工干预）                                                                                           |
| **支持多会话、多编辑器**              | 连接无状态、用完即断，多个会话与多个编辑器实例可并行工作、互不占用；支持"参照 A 项目的场景配置 B 项目"这类需要同时开多个编辑器的用法                                                                                                          |
| **兼容旧版本 Unity**             | 支持 Unity 2022.3（充分验证）、Unity 2021.3 LTS（实验特性）。旧项目无需为集成它升级 Unity 版本                                                                                                              |
| **Runtime Player 支持**（实验特性） | 不仅可驱动 Unity Editor，还可驱动打包后的 Runtime Player。可 Live Debug 与局域网远程驱动（实验特性）                                                                                                          |
| **跨操作系统**                   | 支持 Windows (x64)、macOS (x64 / ARM64)、Linux (x64) 三系统                                                                                                                                  |
| **零外部依赖**                   | 无需安装 uv、pip、npm 或其他包管理器，开箱即用                                                                                                                                                    |
| **多种接入方式**                  | Agent Skill、CLI、MCP、DeepSeek 插件（DSH）——任选其一。适用于各种 Harness 产品，避免被供应商锁定                                                                                                            |
| **编辑器增强**                   | Hierarchy 右键菜单、内置 Script Debugger、Addon 可复用脚本——不接 AI 也有价值                                                                                                                       |


就本项目与其他相似产品的经济性指标，作者进行了基准测评。基准测评任务是：按照给定的形式化规格文件，完整复刻一个 ATP 合酶工作原理教学演示场景。经济性指标包含总词元消耗（输入未命中缓存、输入命中缓存、输出之和）、工具调用轮次两个直接关系到成本和执行时长的项目。每个产品的测试使用 subagents 隔离上下文，并使用同一种模型，连续执行三次测试。结果显示，在所有产品均完成测试任务的情况下，本项目在经济性指标上全面占优：

- **词元总量（n=3 均值）**：UnityUse 8.4M–10.9M；同类方案 16.7M–24.5M
- **工具调用轮次（n=3 均值）**：UnityUse **58.3–74.3** 次/链；四家同类方案 **113.0–139.3** 次/链

<p align="center">
  <img src="Docs/Img/bench-tokens.png" width="49%" alt="链级词元总量对比（n=3 均值）：UnityUse CLI/MCP/DSH 9.4M/8.4M/10.9M，四家同类方案 16.7M–24.5M"/>
  <img src="Docs/Img/bench-rounds.png" width="49%" alt="工具调用轮次对比（n=3 均值）：UnityUse CLI/MCP/DSH 65.3/58.3/74.3，四家同类方案 113.0–139.3"/>
</p>

完整方法学与逐项数据（质量对齐判据、防作弊规则、缓存随机性对词元统计的影响、单检查词元与参考费用）见 [v1.0.0 Release Note](https://github.com/Barbarbarbarian/UnityUse/releases/tag/v1.0.0#performance)。

## UnityUse 与 Harness 关系示意
下图是一个接入 UnityUse 的典型 Harness 配置，覆盖完整的 Unity 开发流程：

```mermaid
flowchart LR
    AGENT["Harness（Claude Code / DeepSeek Harness 等，任选其一）"]

    subgraph NU["UnityUse 接入（三选一）"]
        direction LR
        SKILL["Agent Skill<br/>（CLI + 参考文档）"]
        MCPS["MCP Server"]
        DSH["DSH 插件"]
    end

    subgraph NATIVE["Harness 自带工具"]
        direction LR
        NT1["文件编辑<br/>（编辑代码、配置文件）"]
        NT2["Shell<br/>（文件系统管理、执行其他程序）"]
        NT3["网络检索与网页抓取<br/>（检索文档、资料）"]
        NT4["知识库管理<br/>（跨会话文本 / 向量化 / 多模态知识提取 · 存储与检索）"]
        NT5["任务规划 / Subagent 管理"]
    end

    subgraph OTHER["其他插件 / MCP / Skill（按需安装）"]
        direction LR
        O1["资产创作<br/>（生成模型 / 贴图 / 音频资源）"]
        O2["DOCX / XLSX 文档技能<br/>（查看需求 / 配置参数）"]
        O3["IM / 邮件 / 协作平台"]
    end

    subgraph UNITY["Unity 工程"]
        direction LR
        PKG["UnityUsePackage<br/>UCMD · USL · Unity 工具面"]
        U1["Unity Editor / Player"]
    end

    AGENT --> NU
    AGENT --> NATIVE
    AGENT --> OTHER
    NU <--> PKG
    PKG -->|"Unity API"| U1

    %% 三列布局：AGENT（左 rank0）→ 三组同 rank1 竖直堆叠（中列）→ Unity 工程（右 rank2+）。
    %% 注意：不可见钉序边（~~~）在 LR 模式会把组拆到不同 rank 水平散开——正是此前的布局翻车根因，勿加回

    classDef nu fill:#2d7d46,stroke:#1a5c30,color:#ffffff,font-weight:bold
    class SKILL,MCPS,DSH,PKG nu
    style NU stroke:#2d7d46,stroke-width:2.5px
```

## 快速开始

### 前置条件

- Unity 2022.3（充分验证）；Unity 2021.3 LTS 可用但属实验支持（见[实验特性](#实验特性)）
- 一个支持接入 Skill / MCP 的 AI Harness（如 Claude Code、DeepSeek Harness）

无需安装 .NET、Python 或 Node 运行时——发布物是自包含的可执行文件（仅从源码构建时才需要 .NET 10 SDK 与 PowerShell，见[开发](#开发)）。

### 第 1 步：下载并解压发布包

从 [Releases](https://github.com/Barbarbarbarian/UnityUse/releases) 页下载发布包（如 `UnityUse_<版本>_win-x64.zip`）并解压：

| 解压后目录/文件 | 内容 |
|------|------|
| `unity-use/` | CLI 可执行文件 + SKILL.md + 参考文档（Agent Skill 接入用） |
| `unity_use_mcp/` | `UnityMcpServer.exe`（MCP 接入用） |
| `unity_use_package/` | UnityUsePackage（安装进 Unity 项目） |
| `Limitations.md`、`THIRD-PARTY-NOTICES.md` | 功能边界总索引；第三方组件许可声明（ANTLR/ModelContextProtocol/Microsoft.Extensions 等） |
| `UserManual.md`、`IdePlugins/` 等 | 用户手册、`.ucmd` 语法高亮 IDE 插件 |

> **macOS**：浏览器下载的归档带 GateKeeper 隔离标记——解压后执行一次 `xattr -dr com.apple.quarantine <解压目录>` 即可（或系统设置 → 隐私与安全性 → 仍要打开）。

### 第 2 步：安装 Unity 包

- Package Manager（Window > Package Manager）→ `+` → "Add package from disk..." → 选择解压目录中的 `unity_use_package/package.json`；或直接把该目录复制到 Unity 项目的 `Packages/` 目录中
- 或者直接交给 agent：Agent Skill 接入下，SKILL 自带的 SKILL.md 知道如何把 skill 目录中的 `unity_use_package.zip` 装进工程——一句"帮我配好这个 Unity 工程"即可（编辑器聚焦后自动触发导入）
- 通过 Package Manager 安装依赖 `com.unity.nuget.newtonsoft-json`

### 第 3 步：接入 Harness

> 三种接入形式能力等同（背后是同一 UnityUse 服务、同一工具面），按你的 Harness 生态任选其一；UnityUse 只补 Unity 域的能力拼图——与 Harness 自带工具、其他插件互为组合而非替代。

- Agent Skill/CLI——无需常驻进程：优先用你 Harness 的 Skill 安装入口（如“安装技能”按钮选择 Skill 目录），或手动把 `unity-use/` 目录配置到 AI Agent 的 skills 目录，Agent 自动识别并使用其中的 UnityUse CLI 控制 Unity。
- **MCP**——按照你的 Harness 的配置指引，在 Agent 的 MCP 配置中注册 `UnityMcpServer`。以 Claude Code 的 `.mcp.json` 为例：

```json
{
  "mcpServers": {
    "unity-use": {
      "command": "C:/path/to/<解压目录>/unity_use_mcp/UnityMcpServer.exe"
    }
  }
}
```

- **DeepSeek 插件（DSH）**——DeepSeek Harness 用户的原生接入：把发布包中的 `unityuse-client-plugin-dsh-<版本>.tgz` 安装进 DeepSeek Harness，同一套核心工具以宿主原生工具面暴露（无需 schema 发现），与 Harness 同进程、结构化错误与提示原生透传。

三种接入形式均自带 `workflow` / `script_ref` / `usl_ref` 自助文档工具。

> **验收**：Unity 菜单 **Tools > UnityUse > Control Panel** 确认服务显示运行中，然后给 AI 一句指令："看看打开的 Unity 场景里有哪些物体"。

## 使用案例

> 许多场景操作需要先让 AI 知道物体在哪：右键 Hierarchy 中的物体 → **GameObject > UnityUse > Copy Scene Path**，把复制出的 `Path/To/Object(InstanceID: 123)` 粘贴进提示词。

- **检测打开项目**："有哪些 Unity 项目现在被打开了？"
- **在场景创建物体**："帮我在场景的 Canvas 里创建一个对话框，包含标题、说明、确定按钮、取消按钮"
- **创建简单场景**：（假设 ProBuilder 已导入）"在打开的 Unity 项目场景里创建一个城堡，可以使用 ProBuilder 也可以使用 Primitive 几何体"——现成脚本见 `UnityUsePackage/Samples~/UCMD/`：`castle.ucmd`（Primitive 版）与 `castle_pb.ucmd`（ProBuilder 版），使用 `execute_script` 工具调用或通过 UCMD Script Debugger 即可复现下图
- **配置场景**：（先复制场景物体路径）"请根据 @C:\Path\To\UnityProject\Configs\LevelConfig.csv 文件来配置场景里 Path/To/ObjsToConfig(InstanceID: 0123456) 下所有子物体的 ToBeConfigBehaviour 组件"
- **使用自定义插件**："使用 @C:\Path\To\UnityProject\UcmdAddons\BatchConfig.ucmd，按照 @"C:\Path\To\UnityProject\Docs\Spec.md" 里的说明，配置当前场景。"
- **问题排查**：（先复制场景物体路径）"Path/To/Panel(InstanceID: 012345) 没有在点击按钮 Path/To/Button(InstanceID: 6543210) 点击后显示出来，为什么？编辑器已处于 Play Mode 并暂停，你来看一下"
- **UI 时序操作**："进 Play 后，把背包里 SlotA 的道具拖到 SlotB，等结算面板出现立刻点确认按钮"——帧级时序操作写进 `.usl` 交给 Unity 按帧执行（见"脚本系统"的 USL 节）
- **写代码、配置场景、测试闭环**："帮我实现点击场景的 Path/To/Button(InstanceID: 012345) 弹出对话框完整功能。对话框显示 "Hello UnityUse!"，点击 "OK" 按钮关闭。做完后你测试验证一下"
- **从空项目全自动搭建完整演示**："从空场景（仅含 UI 素材包）搭建一个 ATP 合酶旋转催化教学演示：F0/F1 结构与质子流、β 三态循环、计数器、交互 UI、三个相机机位，并配测试与 README——机制正确（每转 8 个 H⁺、3 个 ATP）"。整场搭建经四轮迭代全部只通过 UnityUse 驱动，全程无手工编辑；页首动图为该演示的当前状态
- **按人工验收反馈多轮迭代**：逐条给出验收发现（"slider 拖不动"、"ADP+Pi 应是两个模型"、"γ 凸轮相位与状态波不同步"），要求"逐项修复，每项给数值验证（路径与通道标记最近距离 0.000），测试全部通过、零回退"——同一 agent 多轮续修，13/13 项闭环

![创建简单场景案例的实际产出：分别用基本几何体与 ProBuilder 搭建的两座城堡](Docs/Img/Castles.png)

*上图为"创建简单场景"案例的实际产出——同一提示词，两座城堡分别用基本几何体与 ProBuilder 搭建（Unity Scene 视图）。*

## 核心工具

#### 连接
| 工具              | Runtime | 说明                                                                                               |
| --------------- | :-----: | ------------------------------------------------------------------------------------------------ |
| `scan` / `pair` |    ✓    | 扫描并配对 Unity 实例（DSH 无 pair——连接靠 session cwd / project 参数；本地管道恒扫；局域网需两端显式开启 UDP 发现，或 host:port 直连） |
#### 场景探索与读取
| 工具 | Runtime | 说明 |
| --- | :-----: | ------ |
| `list_hierarchy`                      |    ✓    | 列举场景层级                                                                 |
| `get_object`                          |    ✓    | 获取 GameObject 详细属性                                                     |
| `find_objects`                        |    ✓    | 搜索场景物体（名称/组件类型）                                                        |
| `find_references`                     |    -    | 查找引用了指定物体的所有场景物体（Editor only）                                          |
#### 脚本执行与复用
| 工具 | Runtime | 说明 |
| --- | :-----: | ------ |
| `execute_script`                      |    ✓    | **执行脚本（核心）**                                                           |
| `execute_code`                        |    ✓    | 内联执行 UCMD 代码（1-3 行探针；失败转储 Temp/last_error_code.ucmd）                   |
| `list_addons`                         |    -    | 列出可用的 Addon 脚本                                                         |
#### UI 交互与时序自动化
| 工具 | Runtime | 说明 |
| --- | :-----: | ------ |
| `click_ui`                            |    ✓    | 点击 UI 元素（dispatch 后端：射线验证 + 指针事件序列；编辑模式降级为仅分发）                         |
| `fill_input_field`                    |    ✓    | 填写输入框文本（TMP/Legacy 双类型；CLI 同名）                          |
| `run_usl`                             |    ✓    | 执行 USL 时序脚本；一次运行一个 task_id（CLI 同名）                                  |
#### 异步与观测
| 工具 | Runtime | 说明 |
| --- | :-----: | ------ |
| `get_logs`                            |    ✓    | 获取 Unity Console 日志（Runtime 环形缓冲区）                                     |
| `await_log`                           |    -    | 仅 CLI——阻塞等待日志条目出现（现状为单连接轮询；跨域重载存活的重连容忍与 MCP parity 在规划中）      |
| `status`                              |    -    | 实例快照；Editor 另支持 `--task-id` 单查任务、`--tasks` 查活跃/近期任务                    |
| `version`                             |    -    | CLI 版本、构建提交号与协议版本（`--version` / `-v` 同义）；纯本地不连 Unity，与 `status` 的 `package_version` 对照      |
| `capture_screenshot`                  |    ✓    | 截图；异步路径返回 task_id，文件落盘/超时终结（Runtime 使用 ScreenCapture）                  |
#### 工程迭代：编译 · 测试 · 性能
| 工具                | Runtime | 说明                                                                     |
| ----------------- | :-----: | ---------------------------------------------------------------------- |
| `refresh_assets`  |    -    | 刷新并编译；返回 task_id + pre-state，Complete marker 携带跨域重载后的最终裁决（Editor only） |
| `scan_tests`       |    -    | 扫描 NUnit 测试（异步 task + 兼容 marker，Editor only）                           |
| `run_tests`       |    -    | 运行 NUnit 测试（异步 task；NUnit 失败仍 completed，EditMode only）                 |
| `play_mode`       |    -    | 进入/退出 Play 模式（Editor only；task 跨它触发的域重载）                               |
| `profile_analyze` |    -    | Profiler 帧分析（Editor only；CLI 同名）                                       |
#### 自助文档
| 工具 | Runtime | 说明 |
| --- | :-----: | ------ |
| `workflow` / `script_ref` / `usl_ref` |    -    | 自助文档工具（内容内嵌于二进制，离线可用；CLI 接入另以 references/ 目录获得同源文件）                    |

#### 接入形式差异（CLI / MCP / DSH）

底层契约三者一致，工具集三者基本相同。主要差异在调用形态、阻塞类工具可用性等：

| 维度       | MCP Server                        | DSH 插件                                                        |
| -------- | --------------------------------- | ------------------------------------------------------------- |
| 调用形态     | MCP 工具（snake_case，schema 自描述）     | 宿主原生工具 `unity_use_*`（无需 schema 发现）                            |
| 等待面      | 无阻塞等待——agent 轮询 `status(task_id)` | `wait=true`（play_mode / run_usl）插件内轮询 status，一次调用到终态          |
| 单次调用时间上限 | 受 Harness 宿主墙钟约束（数十秒~数分钟不等）       | 无宿主墙钟                                                         |
| 结果形态     | 结构化 JSON（errors 数组）               | 结构化错误/提示原生透传                                                  |
| 独有面      | 常驻 server 进程，工具 schema 即文档        | 与宿主同进程                                                        |
| 成本/限制    | 每会话常驻一个 server 进程                 | 仅 DeepSeek Harness 可用；未封装 pair（连接靠 session cwd / project 参数） |

接口的权威说明内建于工具本身：
- CLI: `UnityUse help <command>`
- MCP: tools/list 的 schema
- DSH: 宿主原生工具 `unity_use_*` 的描述文本

## 脚本系统

### Unity 命令脚本（UCMD）：AI 驱动的主路径

`execute_script` 是 AI 操作 Unity 的核心入口。C# 风格脚本，可直接调用任意 Unity API：

```csharp
// 创建物体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);

// 添加组件
cube.AddComponent<Rigidbody>();

// 设置材质
var renderer = cube.GetComponent<MeshRenderer>();
var mat = new Material(renderer.sharedMaterial.shader);
mat.color = Color.red;
renderer.sharedMaterial = mat;

// 批量创建
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}
```

临时脚本工作流：AI 创建临时脚本文件（如 `Temp/xxx.ucmd`）→ 调用 `execute_script(script_path: "Temp/xxx.ucmd", delete_on_success: true)` → 执行成功后自动清理。

#### Addon：可复用的参数化 UCMD 脚本

Addon 是带 `@name`/`@param` 元数据的 `.ucmd` 脚本——同一份脚本，可被 AI 通过 `execute_script(args: ...)` 直接调用，也可被手动执行：

```
// @name Create GameObject
// @description 创建一个新的 GameObject
// @param name : string = "GameObject" "物体名称"
// @param position : Vector3 = {x:0, y:0, z:0} "初始位置"

var newGo = new GameObject(name);
newGo.transform.position = position;
return newGo;
```

内置 Addon 覆盖 UI 控件生成（toggle/slider/scroll_view/dropdown/input_field/button）、场景对象操作、资产查询、输入演练场等场景；`list_addons` 工具可列出工程目录下的插件，并按名称/描述过滤。编写包含 `@name`/`@param` 元数据的 `.ucmd` 文件、保存在工程目录下，即可被 list_addons 工具发现。

### Unity 时序语言 (USL)：帧级时序自动化

AI Agent 的"观察-决策"往返以秒计，而游戏的反应窗口以帧计——"面板一出现立刻点确认""长按 30 帧再松开"这类时序操作，靠 agent 逐条轮询永远赶不上。USL（Unity Sequence Language）把整段时序一次性下发，由 Unity 进程内按帧调度执行：

```usl
// 登录流程：聚焦输入 → 逐字符输入 → 提交 → 等主界面出现
type @Canvas/Login/UserField "agent@test.dev"
type @Canvas/Login/PassField "s3cret"
click @Canvas/Login/SubmitBtn
wait-until-active Canvas/MainHUD timeout 5s
```

- **行式时序语言**：一行一个动作（click / drag / hold / type / key / scroll / wait…），目标优先用物体路径（`@Canvas/HUD/StartBtn`），坐标系钉死屏幕像素、左下原点；默认时序贴近物理真实——行间隐式隔帧、click 按下/抬起分帧，不喂单帧 down+up 这类真实玩家不会产生的变异输入
- **wait 家族查询游戏状态**：`wait-until-active` / `wait-until-log` / `wait-until-true "<UCMD bool 表达式>"`——时序脚本可经 UCMD 表达式查询任意游戏状态（单向桥：USL 查状态，UCMD 永不驱动输入）
- **失败语义明确**：中间步骤失败默认早停；`?` 行级容忍（尽力而为）、`!` 严格必须命中；`pause_on_finish` 跑完冻结编辑器（仅 Editor）——"世界只在脚本驱动期间前进"，agent 在暂停的确定性世界里断言、计算，再提交下一段
- **双后端自动选择**：dispatch（uGUI 事件分发，编辑态/播放态可用）与 injected（Input System 虚拟设备，真实输入管线可见——游戏自己的轮询代码也能看到；实验特性）；运行中状态随 `status` 的 usl 节实时可查（USL 运行秒级完成、无外部中止命令——跑飞由 wait 超时兜底）
- **人机闭环**：编辑器内置 Input Recorder 可把真人操作录成 `.usl` 脚本（[录制器指南](Docs/USLRecorder.md)）——"人演示一次 → agent 验证并重复 N 次"；可运行示例见 `UnityUsePackage/Samples~/USL/`

运行：`run_usl` 提交，一次被接受的运行一个 task_id，终态走 `await_log "task completed id=<task_id>"` 或 `status --task-id`（进度仍在 status 的 usl 节）；语法与执行语义 Agent 可用 `usl_ref` 自助获取，完整设计见 [USL 设计文档](Docs/USL.md)。


## 不接 AI 也能用

以下入口在 Unity 编辑器内直接可用，无需任何 AI 接入：

| 入口                                                         | 说明                                                                                                               |
| ---------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| **Script Debugger** (`Tools/UnityUse/Script Debugger`) | 完整的脚本 IDE：语法校验、多错误收集、执行、**单步调试**（Step Into / Run To Line）、变量快照、参数面板                                              |
| **Addon 浏览器** (`Tools/UnityUse/Browse Addons...`)      | 弹窗浏览/搜索所有 Addon，一键打开                                                                                             |
| **UcmdFileBehaviour** 组件（实验特性）                             | 挂载到 GameObject，关联 `.ucmd` 文件，脚本中的 `Awake`/`Start`/`Update` 等函数自动映射到 Unity 生命周期；运行时改脚本后可热重载（Inspector 按钮，可保留同名变量） |
| **UcmdInlineBehaviour** 组件（实验特性）                           | 脚本直接写在 Inspector 的 TextArea 中，无需外部文件，适合快速原型；同支持热重载                                                               |

典型场景：快速原型验证逻辑、设计师编写简单交互行为、运行时热修复。

## 实验特性

以下特性**可用，但属实验性**：

- **Runtime Player 支持**（双平台的 Player 侧）：功能可用且经手动验证，但横向评测集中在 Editor，网络/信标/沙箱差异等面投入薄
- **脚本单步调试**（SteppableExecutor + Script Debugger）：try-catch 原子执行等限制长期存在
- **UcmdBehaviour 组件**（UcmdFile/UcmdInline）：在运行时用 MonoBehaviour 生命周期方法执行 UCMD 脚本的旁支，与 agent 主线正交
- **IDE 插件**（VSCode 调试适配器 + JetBrains 语法包）：单步调试的下游，受众为手写 `.ucmd` 的场景
- **触发规则引擎**（Editor 侧 `TriggerRuleManager`）：UCMD builtin 入口已移除（编排职能不属于脚本语言）；引擎保留为未来 USL 时间线编排的底座，未定型前无对外入口
- **USL injected 后端**（`--backend=injected`）：需要 Input System 包与输入模块跟踪状态，环境敏感——dispatch 后端与 USL 语言本体是稳定面
- **Unity 2021.3 LTS 支持**：编译与 headless 测试套件全量通过（含 2022-only API 的版本 guard 收口），但未做充分实场验证；2022.3 为实测成熟的主力版本
- **UCMD 插件包**：图形/调试包（frame_frozen_probe、mesh_renderer_inventory、read_render_texture、ssao_settings、unowned_mesh_audit——smoke 级验证）与 UI 控件包（create_dropdown、create_scroll_view、create_slider、create_toggle、create_input_field——create_slider 有专项测试，其余无系统覆盖）。均经实场使用，但未经充分测试；非共用面问题按实验层政策排队不阻塞
- **Linux 支持**：发布管线可出 linux-x64 包；CLI 有作者在离网 Linux 虚拟机调试 Player 的实际使用，编辑器驱动与 MCP 等完整面未系统验证

## 开发

```bash
# 构建整个解决方案
dotnet build

# 构建发布物（CLI/MCP 二进制 + Unity 包 + 文档；产物布局见快速开始）
pwsh ./publish.ps1              # 默认 win-x64；-Platform all | linux-x64 | osx-x64 | osx-arm64

# Unity 包全量测试（headless，无需打开编辑器；首次运行需导入，较慢）
pwsh tools/headless-tests/run-tests.ps1

# 构建 DSH 插件包（dsh-plugin，供根发布脚本收集）
cd dsh-plugin && pnpm build && pnpm pack && cd ..
```

UCMD 语法/执行器改动走 dump-diff 语料回归（`tools/UcmdHarness`）；版本、发布与文档同步约定见 [AGENTS.md](AGENTS.md)。

## 发布物校验与可审计性

CLI/MCP 以 .NET self-contained 二进制可执行文件形式发布，供用户无需安装任何依赖、框架即可运行。发布产物**有意**保留了调试符号，供您审计二进制可执行文件的安全风险。符号文件可随时删除，不影响功能。  
发布目录的 `SHA256SUMS` 记录每次发布全部压缩包的 SHA-256。可用同版本 .NET SDK 从源码自行构建，核对您拿到的二进制与校验和。

## 常见问题

> Q: **我们仍使用 Unity 2022 LTS，可以用吗？**  
> A: 可以！作者自己的很多项目就是基于 Unity 2022、2021 的，UnityUse 已经深度集成进作者自己维护老项目的工作流里。

> Q: **UnityUse 与 XXX MCP/CLI/Skill 有什么关系？**  
> A: UnityUse 是为了解决作者工作中的痛点从零编写并连续改进几个月的，没有基于任何已有的官方或第三方项目，故其他方案的特性、限制等可能不适用本项目。本项目与 Unity Technologies/团结引擎官方无任何关联。

> Q: **Unity 官方也有 MCP/CLI/Skill，UnityUse 和它们有何区别？**  
> A: Unity 官方的 MCP/CLI/Skill 能力各有不同：MCP 为接入 Unity 的接口，CLI 侧重驱动项目创建、CI 等业务，Skill 侧重提供 Unity 领域知识。且至少需要 Unity 6 以上版本。UnityUse 的 MCP/CLI 能力高度相近，Skill 为对 CLI 的封装。UnityUse 需要的最低版本为 Unity 2021。Unity 官方的方案包含资产创作功能，UnityUse 不提供。

> Q: **Skill, CLI, MCP, DSH 插件这几种接口我该用哪个？**  
> A: 不同接口的后端完全一致，能力高度趋同，且均自带帮助文档。异步命令（刷新资产/测试/截图/USL）在三种接口下都立即返回 task_id、经 status 查询终态，不受宿主墙钟限制。有如下不同点值得注意：
> - MCP：接口格式强制约束了使用结构化数据，通常工具调用成功率更高、更少出现命令字符转义相关错误，但每个 Agent 会话需要运行、常驻一个 UnityUse MCP 程序实例；且 Harness 对单次工具调用普遍设有墙钟上限（数十秒到数分钟不等）——耗时长且同步的操作不适合走 MCP（异步命令不受影响）。
> - CLI/Skill：CLI 为命令行程序，可由人类用户使用，同时对 Agent 操作流程做了深度优化。它不需常驻内存。Skill 为“CLI 程序 + 说明书文档”形式的包装，在 Harness 产品里配置更简单。CLI 自带了帮助文档，无需被 Skill 包装也可以使用。但更可能出现字符转义解析问题。退出码按错误类型区分，便于 shell 脚本分支处理。CLI 也可以脱离 Harness 产品，在无法使用 Harness 的平台人工操作用于调试——如作者自己曾使用它来在离网、未安装任何 Harness 产品的 Linux 虚拟机里调试 Unity 打包的程序。
> - DSH 插件：与 DeepSeek Harness 在一个进程里，结构化错误与提示原生透传；等待类命令（Play/USL）支持 wait=true 一次调用拿到终态，且原生工具面无宿主墙钟（timeout_sec 上限 3600s、wait 等待预算无上限）。但仅 DeepSeek Harness 一个 Harness 产品能够使用。
> - 长操作选型：耗时长且同步的操作（构建、大批量脚本、长等待）不建议走 MCP（宿主墙钟上限）——用宿主 shell 调 CLI（--timeout 上限 3600s）或 DSH 插件面（原生工具无宿主墙钟）；这也常是 CI 场景的推荐形态。
>
> 作者自己常用的是 CLI 版本，但主要是因为调试、改进、更新更加便利。作者自己不对任何的接口形式做特别推荐。

> Q: **需要什么样的模型能够顺利使用？**  
> A: 作者自己使用 GLM 5.x，Kimi K3，DeepSeek v4.x。推荐使用带原生视觉能力的模型。UnityUse 对 UGUI 物体信息输出有特殊处理，包含了布局信息，因此即使模型没有视觉能力，大多数情况下也可以顺利搭建与调试 UI。

> Q: **为啥不直接用 C#、Lua 等作为脚本？**  
> A: C# 有以下不适合作为 Unity 编辑器操作语言的特性：
> - 可能会触发耗时几十秒的域重载，无论是人还是 agent 在这段时间只能干等着
> - 若基于 Roslyn 动态编译 C# 的方案，编译、加载后除非等编辑器被关闭，否则代码无法从内存中卸载
> - 稍有不慎，编辑器操作代码可能会与业务代码混淆，进入 .NET 程序集
> - C# 过于强大，执行代码的安全性、可控性无法保证
>
> 不使用 Lua，不是因为作者不喜欢（Roberto Ierusalimschy 的 Programming in Lua 被项目作者反复读过），原因在于：
> - 它长得不像 C#，与 LLM 最常用的 Unity 相关训练语料不同
> - Lua 自己的数据结构与 C# 有 gap
> - 不同的 Unity 绑定层又会带来额外不同的坑
> - 脚本安全性依赖宿主对 Lua VM 沙箱的正确配置（如按需裁剪 os/io 库），配置面大且易错
>
>  使用自研的 UCMD 又会带来如下好处：
>  - 无需重编译、域重载。大量脚本为“一次即弃”性质，使用 UCMD 编写、执行不会每次执行前需要等域重载几十秒，不会执行完还在进程内存有残留
>  - 可放在 Assets 目录之外，不会与业务代码混淆或进入 .NET 程序集
>  - 生成脚本更简洁：默认导入 UnityEngine 等常用命名空间，无需写 using、类定义等模板代码
>  - 可自定义安全模型：如禁用敏感 API、限制最大创建物体数与执行时长等
>  - 插件系统：脚本本身即可当作可复用的插件。支持带参数调用
>  - 语法高度兼容 C#：便于 LLM 根据训练使用的 Unity C# 语料生成，且某天若真想把 UCMD 改写为真正的 C# 脚本也好改，绝大多数情况下直接原样复制粘贴进去即可。
>  - 更宽容的语法支持与出错引导：LLM 会出错。使用自研语言方便支持本该在 C# 编译器下报错但实际无歧义的代码，且可自定出错后的提示，让 LLM 能在尽可能短的轮次里回归正轨执行。
> 
> 退一步讲，若真遇到了无法使用 UCMD 完成的任务，仍可通过写 C# 脚本、使用 refresh_assets 工具导入到当前程序集、用 UCMD 脚本来调用刚进入程序集的 C# 脚本执行流程。但基于安全性、效率等原因，仍推荐使用 UCMD 来进行绝大多数编辑器操作任务；仅当 UCMD 流程不能胜任时，使用 C# 流程作为兜底方案。
 
> Q: **UCMD 需要单独学习吗？**  
> A: UCMD 是一款与 C# 高度相似但仍不同的语言，故需要学习。但不同接口形式的 UnityUse 均自带相关帮助说明方便 agent 在干活前学习，且 agent 的学习成本在长任务轮次中可被摊薄，且有良好的出错引导，让 agent 在犯错后可快速回到正轨继续工作。而且不基于自定义脚本语言的其他方案也有学习成本，如需加载工具说明进入上下文等，同样会消耗词元且增加工具调用轮次。综合来看，作者认为 UCMD 相对于其他方案带来的优势大过学习成本带来的负担。

> Q: **UnityUse 是否支持/会做 XXX 特性？**  
> A: UnityUse 专注作为 Harness 产品与 Unity 编辑器之间的桥梁，让 AI Agent 能够顺畅使用 Unity。以下的能力更适合由 Harness 本身或其他接入 Harness 产品的工具提供：
> - 完整 Harness 产品。不会做成「用于操控 Unity 的 OpenClaw / Claude Code」，而是让用户以自己最常用的 Harness 接入 UnityUse——无需迁移数据、无需大改工作习惯，选择 Harness 的自由也完整保留。
> - 通常由其他 Harness 产品集成的工具，如文件编辑工具、文件系统管理工具等
> - 资产生成管线，如超越 Unity API 能力之外的三维模型、贴图生成能力

> 部分功能与 UnityUse 的设计理念和定位相抵触，故不做：
> - 对 Unity API 的简单封装，如创建 GameObject 等
> - UCMD 字节码编译器、字节码虚拟机：UCMD 定位为让 Agent 操作 Unity 编辑器、运行时的脚本语言，以字节码形式执行带来的性能收益不足以覆盖其复杂度、调试难度上升带来的成本
> - UCMD 的更全面的热更新支持、模块引用、自定义类、协程/线程/Task 调度等特性：违反 UCMD 作为“面向 Agent 的 Unity 编辑器、运行时操作语言”这一定位，且不该重新发明 C#。但在不违反 UCMD 定位的原则下，会在日后演进中尽可能减少与 C# 在语法上的差异。

> Q: **我从网上下载的 UCMD 插件会带病毒吗？**  
> A: UCMD 执行环境已经禁用或限制了大量 C# 和 Unity 的不安全特性，如文件系统、进程、网络相关的 API。项目已经过了多轮内部红队测试，并在测试中修复了大量安全相关问题。尽管如此，仍不能保证我们完全枚举所有可能的恶意攻击形态。**注意：这一保护只覆盖 UCMD 脚本本身**——如果插件捆绑了 C# 程序集或以 Unity Package 形式安装，其中的 C# 代码会编译进编辑器、不受 UCMD 沙箱约束，须按普通第三方代码对待。因此，作为通用原则，“不信任网上下载的任何可执行文件、脚本”，对本项目来讲仍然如此。

## 文档

- [用户手册（中文）](Docs/UserManual.zh-CN.md) - 安装、配置与完整功能说明（English: [User Manual](Docs/UserManual.md)）
- [设计决策](Docs/DesignDecisions.md) - 设计理念、架构边界与 Non-Goals
- [项目亮点](Docs/Highlights.md) - 完整亮点清单（AI 错误工程 / grounding / USL / 沙箱 / 调试与回归）
- [架构设计](Docs/ARCHITECTURE.md) - 系统架构与传输细节
- [脚本语言](Docs/Embedded/script_ref/overview.md) - UCMD 语言速成与章节索引（`script_ref` 工具同源）
- [C# 兼容性](Docs/CSharpCompatibility.md) - UCMD 与 C# 的行为差异
- [功能边界](Docs/Limitations.md) - 系统做不到与不承诺的事（安全/执行模型/工具面/产品 Non-Goals 总索引）
- [USL 时序脚本](Docs/USL.md) - USL 语言设计规范
- [USL 输入录制器](Docs/USLRecorder.md) - 把实时操作录成 .usl 脚本
- [脚本调试器](UnityUsePackage/Docs/ScriptDebugger.md) - Unity 内置脚本调试工具
- [Agent Skill](UnityUseSkill/Template/SKILL.md) - AI Agent Skill 定义

## 许可证

Apache License Version 2.0
