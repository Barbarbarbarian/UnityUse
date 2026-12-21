# UnityUse 架构

> **相关文档**
> - [脚本语言](Embedded/script_ref/overview.md) - 脚本语法（章节目录，`script_ref` 工具同源）
> - [安全边界](Embedded/script_ref/safety.md) - 沙箱承诺与封禁类别（`script_ref` 工具同源）
> - [README](../README.md) - 项目概述和快速开始

## 目标

让 AI Agent 通过脚本驱动 Unity。支持 Editor（开发期）和打包后的 Runtime Player（运行时调试），覆盖全场景。

---

# 架构概述

项目分为四个部分：

- **UnityUsePackage**：Unity 侧包，包含 Editor 端（`UnityUseService`）和 Runtime 端（`UnityUseRuntimeServer`）。Editor 端直接调用 Unity Editor API 操作场景和资产；Runtime 端通过 MonoBehaviour 组件在打包后的 Player 中运行。通信支持 Named Pipe（本地）和 TCP + UDP 信标（局域网）。
- **Unity MCP Server**：MCP Server，作为 AI Agent 的界面，与 AI Agent 使用基于 stdio 的 MCP 协议通信。采用 **无状态连接模式**：每次工具调用自动建立连接、执行完毕后断开。
- **Unity Use CLI**：命令行工具，提供与 MCP Server 类似的功能，同样无状态设计。适合脚本化和自动化场景。
- **Unity Use Core**：共享类库，包含数据模型、连接管理（NamedPipe + TCP）、管道协议（适配 Stream）、配置管理（JSON 格式支持 host:port）、UDP 信标监听等，被 MCP Server 和 CLI 共用。

Unity Editor、UnityUsePackage、MCP Server、CLI 关系如下：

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
                                             │    │  Editor: UnityUseService     │     │
                                             │    │  Runtime: UnityUseRuntime    │     │
                                             │    │           Server + UdpBeacon │     │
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

两种接入方式均为**无状态连接**，每次调用自动建立连接、执行完毕后断开。

UnityUsePackage 内部结构：
```
UnityUsePackage
    │
    ├── Editor/
    │   └── Commands/
    │       ├── SceneCommands   (list_hierarchy, get_object, find_objects, find_references, refresh_assets)
    │       ├── LogCommands     (get_logs)
    │       ├── ScreenshotCommands (capture_screenshot)
    │       ├── TestCommands    (scan_test, run_tests)
    │       ├── PlayModeCommands (play_mode)
    │       ├── ProfilerCommands (profile_analyze — 只读 Profiler 缓冲的最差帧归因，不控制采集)
    │       ├── DebugCommands   (debug_start/step/continue/stop/set_breakpoints/get_state)
    │       └── ComponentPropertyPrinter (SerializedObject-based)
    │   └── Utils/
    │       ├── PendingActionQueue (异步意图队列：SessionState 镜像 + 域重载恢复矩阵)
    │       ├── TriggerRuleManager (触发规则引擎：延时/帧号/条件 → 原子动作序列 + marker)（实验性）
    │       │   └── TriggerConditionEvaluator / TriggerRuleActions / TriggerRuleBuiltins (条件求值缓存 / 动作词表 / UCMD builtin 钩子)
    │       ├── LogRingPersistence (日志环落盘 .unityuse/logs，重载后回灌)
    │       ├── ProfilerDriverAdapter (UnityEditorInternal.ProfilerDriver 唯一入口，版本漂移防御)
    │       ├── ProfilerFrameAnalyzer (纯聚合：最热路径/self 榜/GC 榜，可单测)
    │       ├── ProfileDumpWriter (文本报告渲染 + 项目根路径沙箱落盘)
    │       └── SessionInfo     (.unityuse/session.json + Play 模式切换日志)
    │
    ├── Runtime/
    │   ├── Commands/
    │   │   ├── RuntimeCommands (ping, status, list_hierarchy, get_object, find_objects, get_logs, capture_screenshot, execute_script, list_addons, click_ui, fill_inputfield, run_usl, usl_status*)
    │   │   ├── Tasks/TaskRegistry (Editor SessionState / Player 进程内存的异步任务真值面)
    │   │   ├── InputCommands   (click_ui — 模拟输入分发后端，Editor/Player 共用)
    │   │   ├── AddonScanner    (Addon 扫描 + list_addons 命令)
    │   │   ├── UnityUseCmdHandler (命令注册与分发)
    │   │   └── UnityObjectConverter (JSON 序列化)
    │   ├── Communication/
    │   │   ├── UnityUseRuntimeServer (MonoBehaviour, 入口)（Runtime Player 支持为实验性）
    │   │   ├── NamedPipeServer
    │   │   ├── TcpTransportServer
    │   │   └── UdpBeacon       (UDP 广播信标，端口 19876)
    │   └── Utils/
    │       ├── SceneHierarchy  (共享层级遍历)
    │       ├── SceneSearch     (共享搜索: FindComponentType, SearchRecursive, FindObjectByInstanceId)
    │       └── RuntimeComponentPrinter (typed handlers + NonPublic 反射回退)
    │
    ├── Models/                 (GameObjectInfo, AssetInfo, ScriptableObjectInfo 等)
    │
    └── ScriptExecutor/         (UCMD 解释器: ANTLR Lexer/Parser → AntlrAstBuilder → SafetyChecker → Executor)
```

---

# 异步命令与域重载（黑障）

编译与进出 Play 会触发域重载（静态状态清空、管道短暂断开）。跨帧命令遵循 **stub + timestamp + task_id + terminal marker** 契约：立即返回含 timestamp 与 task_id 的 stub，Schedule/Start/Phase/Complete 日志共用该 ID，完成时输出唯一 `task completed`，调用方用 `await_log --since/--filter` 等待或 `status --task-id` 拉取。

- **TaskRegistry**（Runtime/Tasks，双宿主共享）：Agent 可见的异步任务真值面，使用 `<kind>_yyyyMMddTHHmmssfffZ` 形式的 `task_id`。Editor 经 SessionState 跨域重载、Editor 重启清空；Player 为进程内存。活跃任务全留，终态保留最近 100 条。`status --task-id/--tasks` 提供 pull，`task completed` marker 提供 push；Request ID 仅用于 wire correlation/调试，不进入 Agent 工作流。refresh/截图/Play/测试/USL 的 PAQ intent 与 Registry 共用同一 ID（USL 一次运行一个 ID，reload 只终结不续跑）
- **PendingActionQueue**：挂起意图镜像到 `SessionState`，重载后按恢复矩阵处理（queued+rerun 重跑 / started+rerun 丢弃 / preserve 保留给任务续办器 / abort-marker 输出同名终态 marker / ignore 丢弃），轮询方永远有终态。执行器经 `[InitializeOnLoadMethod]` 注册，恢复在首次 update Tick 执行（保证日志订阅与执行器就绪）
- **TriggerRuleManager**：触发规则引擎（Editor only）——规则 = 触发器（delay_seconds/delay_realtime/delay_frames/frame_index/UCMD 条件表达式）+ 动作序列（暂停编辑器、开关 Profiler 录制、profile_analyze、run_script、嵌套 schedule 等）+ marker 名。锚点在登记时刻快照进规则（play_start 锚由 EnteredPlayMode 写 SessionState），agent 的登记延迟不影响触发精度；规则表镜像 `SessionState` 跨域重载，条件 AST 缓存按源码重建；触发帧同一 update 回调内原子执行全部动作。**无对外入口**（已移除 UCMD builtin `Schedule`/`CancelRules`/`ListRules` 与 `EditorBuiltinHook` 桥——编排职能不属于 UCMD）；引擎保留为未来 USL 时间线编排的底座，USL 设计定型前不新增命令/MCP/CLI 入口
- **LogRingPersistence**：日志环防抖落盘到 `.unityuse/logs/editor_ring.jsonl`（超 8000 行轮转留 4000），域加载时回灌，`--since` 契约跨重载不断裂
- **SessionInfo**：`.unityuse/session.json`（pipe 名/项目/模式/pid），并监听 `playModeStateChanged` 打时间线日志
- **不用 `EditorApplication.delayCall`**：窗口失焦时可能不触发（薛定谔 bug）；一律经 PendingActionQueue 的 update tick

# 核心设计理念

**精简工具 + 脚本驱动 = 最大灵活性**

- 不为每个 Unity API 包装工具 —— 避免占用上下文空间、稀释 LLM 注意力
- 需要专门后端或结构化返回的高频操作（截图/点击/测试/日志/性能）做成工具；任意 Unity API 操作的长尾交给脚本
- 两套脚本系统按域分工：UCMD（C# 风格通用命令脚本，方便 LLM 生成且与 Unity C# 代码互通）覆盖状态摆设/批量操作/查询断言；USL（跨帧时序序列，刻意极简）覆盖真实用户输入的录制回放与时序编排

---

# 信任模型与 Harness 组合

UnityUse 通常运行在某个 agent harness（ZCode、DSH、Claude Code 或裸 MCP 客户端）之内，而 harness 自带安全策略——工具调用审批、沙箱模式、文件/命令权限。两层策略的关系是**分工**，不是嵌套保险箱：

| 层 | 归属 | 管辖范围 |
|---|---|---|
| OS/用户边界 | UnityUse | 管道仅本机同用户可达；TCP 显式开启 + 配对令牌（见「通信方式 → 配对鉴权」） |
| UCMD 沙箱 | UnityUse | 脚本在 Unity 进程内可触达的能力面（SafetyChecker + RuntimeTypeGuard 双层拒绝） |
| 制裁工具面 | UnityUse | `execute_script` / `capture_screenshot` / `run_tests` 等 MCP/CLI 工具，即有意授予的能力 |
| Harness 策略 | harness | agent 何时可调用上述工具，以及宿主机上的文件、进程、网络权限 |

总原则一句话：**沙箱自身完备，既不依赖、也不破坏外层策略。** harness 是变量（不同产品、不同权限模式、乃至全放行的 yolo 模式），沙箱是常量——一切安全性质必须落在常量里。展开为三条要求、一条不变式与一个反模式。

## 要求一：独立性 —— harness 全放行时沙箱仍须自足

多轮红队演练的实弹结论：探针全部运行在"已批准"的上下文中——当 harness 层放行一切时，挡住载荷的只有守卫链（扩展名嗅探、委托封禁、成员封禁）。依赖顺序的正确形态即此：沙箱不得把任何安全性质寄托在"上层会拦"上。

推论：**策略输入不得来自 agent 可控的环境信号**。读 `DSH_PERMISSION_MODE` 之类的环境变量来"自适应"放宽安全等级，是可伪造的信任输入——agent 往往能在发起调用的同一条 Bash 命令里设置它。策略旋钮只来自人类侧（控制面板设置、用户手改的配置文件），与 `ExecutorSettings` 属性及 `UnityUse.Executor.*` EditorPrefs 键直写封堵遵循同一条规则。

## 要求二：不旁路 —— 不洗白 harness 已限制的效果

harness 限制宿主效果（只读模式、文件工具门禁）时，UnityUse 的制裁面不得悄悄重新暴露它们。判据是**可见性判据**：一个被制裁的操作在 Unity 内存之外的一切效果，必须落在项目已有的复查面上——场景/资产文件（git diff 可见）、`Library` 台账、Console 日志。`save_scene` 写 `.unity`、`CreateAssetWithContent` 写导入资产、`execute_script` 的效果进层级与日志，全部通过；原始文件写入被否决（文件系统保持只读，见安全边界页），正因为它同时绕过 harness 的文件工具权限与项目的复查面。

如实记录的残余：只读模式的 harness 挡不住 Unity 语义的变更——授予 `execute_script` 即授予工程变更权。这是用户授权工具时的范围声明，不是 UnityUse 能（或应）替用户推断的事。

## 要求三：委托契约 —— 拒绝即指路

拒绝消息尾部的可行动指引把宿主侧动作引向 harness 自己有权限、可见、可撤销的通道："use your own host-side tools, or ask the user"。这是沙箱能保持窄的原因：宿主侧能力归属于拥有权限与可见性的那一层。脚本侧唯一的例外是 scratch 写通道（`writeText`/`writeBytes`，限定 `<project>/Temp/UnityUse`，见 NU-182 裁决）——服务"内容只在 Unity 进程内存在、无法经返回值或上下文搬运"的场景；持久与工程外写入仍走委托契约。已知失效面：契约假设 harness 具备带权限的文件/进程工具；对无工具的裸 MCP 客户端退化为"请用户手动操作"——更宽的写根因此保持搁置，直到这类客户端成为现实需求。

## 不变式：路由收敛

agent 抵达 Unity 的路径有多条——MCP 工具、Bash 中的 CLI、Script Debugger、UcmdBehaviour——harness 策略对每条路径各不相同（放行的 exe、弹确认框的 MCP 调用、人类点击的菜单），但终点必须相同：**每条路径都收敛到同一套 parse → SafetyChecker → 守卫链**。沙箱路由无关，才可能 harness 无关。由此得出扩展纪律：任何新的执行入口都必须过 Check——跳过检查的入口本身就是旁路（引擎自指攻击面的教训）。

## 可辨识性与审计可组合性

让 harness 管好 UnityUse 的前提是让它看得懂：

- **MCP 工具注解**：`[McpServerTool]` 的 `ReadOnly`/`Destructive`/`Idempotent`/`OpenWorld` 如实标注，策略感知的 harness 无需理解 Unity 语义即可把"只读检查"与"变更操作"分组门禁
- **审计可组合性**：harness 日志只记录工具调用，看不见 Unity 内部效果；UnityUse 的可观测性契约就是 harness 的眼睛——请求时间戳重入锚点（`get_logs --since`）、`script_compile` 编译裁决、结构化 hint 行、单一 JSON 信封。这些契约对上层是承重墙，保持稳定

## 远端 Player：没有 harness 的场景

TCP Runtime Player 的 Unity 端没有 harness——"外部策略"实际等于曾接入的最弱 harness 的策略，也就是没有。此时守卫链不是第二层而是唯一一层；且守卫随二进制冻结——修改守卫后必须重编 Player，旧二进制携带旧守卫快照。

## 反模式：运行时镜像 harness 策略

不要在运行时感知并追随 harness 的策略状态：信号可伪造（要求一）、语义不映射（harness 模式面向文件/进程，Unity 效果面向场景/资产）、把安全耦合到他人产品的配置会使保证不可测试（headless 绊网将无法断言与环境无关的行为）。需要比默认更窄的面时，正确形态是**静态的、人类控制的配置档**——例如一个只读服务档只暴露 `get_*` 类工具，由用户手改配置启用——永不 agent 可写。另注：harness 沙箱与 UnityUse 也可能发生机理性冲突（例如 harness 给工作区打的 Low 完整性标签会让构建产物无法连接编辑器管道），这类冲突按环境问题记录处置（见 AGENTS.md），不在代码里绕过 harness 的内部机制。

---

# 通信方式

UnityUsePackage 支持两种通信方式，CLI/MCP 在 `scan` 时自动合并两种来源的结果：

## Named Pipe（本地）

UnityUsePackage 负责创建和监听命名管道，与 MCP Server/CLI 进行通信。每一个 Unity 项目对应一个命名管道。Editor 端使用项目名称（`unity_use_<project>_<8hex>`），Runtime 端使用产品名称（`unity_use_runtime_<product>_<8hex>`）。**管道名带路径哈希后缀**：8hex = 规范化工程完整路径（分隔符统一、去尾分隔符、小写）的 SHA-256 前 8 位（Editor 为工程根目录，Runtime 为构建产物目录；显式 `_pipeNameOverride` 原样使用）。确定性导出使同名工程并开不互抢单实例管道，且域重载/重启不漂移。客户端寻址不必写哈希名——`pair`/DSH 接受工程路径（精确/后缀/目录名）或裸项目名，经扫描消歧；保存的配置按 `project_path` 自愈迁移（见 Core 层 `PairingPolicy.ReresolveConfig`）。

### 管道路径

| 平台 | 路径格式 |
|------|----------|
| Windows | `\\.\pipe\unity_use_<name>_<8hex>` |
| Linux | `/tmp/CoreFxPipe_unity_use_<name>_<8hex>` |
| macOS | `$TMPDIR/CoreFxPipe_unity_use_<name>_<8hex>`（即 `/var/folders/<…>/T/`，并非 `/tmp`） |

两端均只使用逻辑名 `unity_use_<name>_<8hex>`；`CoreFxPipe_` 前缀与 socket 落盘位置由 .NET 运行时决定（`GetTempPath()`）。

### 优势

- 基于文本而非数字名称，含义清晰
- 跨平台、可移植性好
- 不占用网络端口

## 配对鉴权（远程 TCP）

远程命令面在 TCP 上可选配对令牌：组件存 `pairingHash = sha256(token)`（明文永不落序列化数据），受保护服务端对未鉴权连接的首个命令回 `AUTH_REQUIRED` + 每连接一次性 nonce；客户端以 `proof = sha256(pairingHashHex + nonceHex)` 应答 `auth` 命令，3 次失败断连。明文 token 只存在客户端 `.unityuse/connection`（`pair --token`），线缆上只有一次性 proof。规则：Release 构建（`!UNITY_EDITOR && !DEVELOPMENT_BUILD`）空 token 拒启 TCP；Development 可空（打警告）。本地管道豁免（OS 同用户鉴权）。威胁模型：防"只有网络可达、没有二进制"的局域网攻击者；拥有二进制者可提取哈希或 patch 校验——defense-in-depth，非隔离边界（与 SafetyChecker 同口径）。未配 token 的服务端协议与历史版本逐字节一致（旧客户端/旧 connection 文件不受影响）。

## TCP + UDP 发现（局域网 Runtime）

Runtime Player 可启用 TCP 服务器（默认端口 62211），并绑定 UDP 19876 作为发现端点（发现协议 v2）。CLI/MCP 的 `scan` 命令从**随机端口**向 `255.255.255.255:19876` 广播探测包（魔数 `UNITYUSE_PROBE_V2`），Player 收到后把信标 JSON 单播回复到探测来源端口，自动发现局域网内的 Runtime 实例。

两端默认关：Player 侧 `UnityUseRuntimeServer._enableLanDiscovery` 默认 false（不响应探测，host:port 直连不受影响）；客户端仅在显式请求时发探测——CLI `scan/pair --include-lan`、MCP `include_lan=true`，其余路径（含无配置自动发现）只枚举本机命名管道。协议反转的原因：v1（Player 周期广播、客户端绑 19876 收）会让客户端进程收到"未请求的入站包"——Windows 防火墙对 UnityUse.exe / UnityMcpServer.exe 弹"允许访问"对话框（且只在局域网恰有广播时弹，表现为"初始化时有时弹窗"）。v2 客户端只收"自己探测的单播回复"（匹配出站会话状态），防火墙不弹；Player 侧的 UDP 监听与既有 TCP 监听共享同一 per-exe 防火墙授权，不新增弹窗。**跨版本兼容（BREAKING）**：只广播不回探测的 v1 Player 不再被 v2 客户端发现，反之亦然——远程 Player 属实验特性，按同版本部署对待。同机多个 Player 时只有第一个能绑 19876 响应探测（Windows 上 SO_REUSEADDR 对 UDP 语义不可靠；其余实例仍可 host:port 直连）。

### 信标格式

```json
{"name":"unity_use_runtime_myapp","host":"192.168.1.100","port":62211,"product":"MyApp"}
```

`name` 保持可读形态（无哈希后缀）——展示/过滤元数据；带哈希的是本地管道名，客户端经 host:port 连接，从不按此名连管道。

### 连接

- `pair` 目标形态（按序解析，Core 层 `PairingPolicy`）：`host:port` → TCP；完整管道名 → 精确匹配；工程路径 → 精确/段对齐后缀/子串（`~` 会展开）；裸项目名 → 剥哈希基名兜底。无参数走自动策略：唯一实例直接配；多实例仅当 cwd 唯一包含于某工程时消歧（CLI；MCP 进程 cwd 不代表项目，列清单由 `pair(project_path:)` 显式选择）
- TCP 连接复用相同的 4 字节长度前缀 + UTF-8 JSON 协议
- `PipeInfo` 模型通过 `Host`/`Port`/`IsRemote` 字段区分本地和远程实例；富化扫描（`ScanPipesEnrichedAsync`）另回填 `ProjectPath`/`UnityVersion`/`IsEditor`/`Responding`

---

# 消息协议

## 传输层

UnityUsePackage 与 MCP Server/CLI 之间使用 **Named Pipe 或 TCP** 进行通信。Named Pipe 端使用 `NamedPipeClientStream`/`NamedPipeServerStream`，TCP 端使用 `TcpClient`/`TcpListener` + `NetworkStream`。两种传输共享 `PipeProtocol`（适配 `Stream` 基类），采用相同的 **长度前缀 + 内容** 消息帧格式：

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

UnityUse Package 与 MCP Server 之间使用 **JSON** 进行消息序列化。

- **MCP Server 端**：使用 `System.Text.Json` 的 snake_case 命名策略
- **Unity 端**：使用 `Newtonsoft.Json`

---

# 工具

| 工具 | 说明 | Editor | Runtime |
|------|------|:------:|:-------:|
| `scan` | 扫描可用的 Unity 实例（本地管道 + UDP 信标） | ✓ | ✓ |
| `pair` | 配对 Unity 实例（自动识别 NamedPipe / TCP） | ✓ | ✓ |
| `ping` | 健康检查，返回版本、场景、log 路径等元信息（管道命令，MCP/CLI 未单独封装） | ✓ | ✓ |
| `list_hierarchy` | 列举场景层级 | ✓ | ✓ |
| `get_object` | 获取 GameObject 详细属性和组件信息 | ✓ | ✓ |
| `find_objects` | 搜索场景物体（名称/组件类型） | ✓ | ✓ |
| `find_references` | 查找引用了指定物体的所有场景物体 | ✓ | - |
| `execute_script` | 执行 UCMD 脚本（核心工具） | ✓ | ✓ |
| `execute_code` | 内联执行 UCMD 代码（探针式；失败转储 Temp/last_error_code.ucmd） | ✓ | ✓ |
| `get_logs` | 获取 Console 日志（Runtime: 环形缓冲区 + log_file_path） | ✓ | ✓ |
| `await_log` | 阻塞等待日志条目出现（客户端轮询 get_logs；仅 CLI，MCP parity 待 1.1.0） | ✓ | ✓ |
| `capture_screenshot` | 截取视图；异步路径返回 task_id，文件落盘/超时终结（Runtime: ScreenCapture.CaptureScreenshot） | ✓ | ✓ |
| `list_addons` | 列出可用的 Addon 脚本 | ✓ | ✓ |
| `refresh_assets` | 强制刷新资产数据库，触发脚本编译 | ✓ | - |
| `status` | 只读快照：身份 + play + 编译裁决（源 vs dll mtime）+ USL，每节独立降级 | ✓ | - |
| `scan_test` | 扫描 NUnit 测试（异步 task + 兼容 marker） | ✓ | - |
| `run_tests` | 运行 NUnit 测试（异步 task；NUnit 失败仍 completed，EditMode only） | ✓ | - |
| `play_mode` | 进入/退出 Play 模式（Editor only；task 跨它触发的域重载） | ✓ | - |
| `click_ui` | 点击 UI 元素（dispatch 后端：射线验证 + 指针事件序列） | ✓ | ✓ |
| `fill_inputfield` | 填写输入框文本（TMP/Legacy 双类型；MCP 工具名 fill_input_field） | ✓ | ✓ |
| `run_usl` | USL 时序脚本：一次运行一个 task_id（开跑后不可中途取消——等待动词自带超时，失控 run 以域重载终止；reload 只终结不续跑） | ✓ | ✓ |
| `status` | 只读快照：Editor=身份+play+编译裁决+usl；Player=身份+设备/存活+usl（节集合按平台裁剪） | ✓ | ✓ |
| `profile_analyze` | Profiler 最差帧归因分析（只读缓冲，Editor only） | ✓ | - |
| `debug_start/step/continue/stop/set_breakpoints/get_state` | 脚本调试器（管道直发，非 MCP 工具；实验性） | ✓ | - |
| `workflow` | 获取工作流程指南（AI 自助；CLI 同名命令） | ✓ | - |
| `script_ref` | 获取 UCMD 脚本语言参考（AI 自助；CLI 同名命令） | ✓ | - |
| `usl_ref` | 获取 USL 时序脚本语言参考（AI 自助；CLI 同名命令） | ✓ | - |

工具接口由 `UnityUse help <command>` 与 MCP tools/list 自文档渲染；操作速查见 [SKILL.md](../UnityUseSkill/Template/SKILL.md)，脚本语法详见[脚本语言章节目录](Embedded/script_ref/overview.md)。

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

MCP Server 采用 **无状态连接模式**：

## 配对配置

配对信息保存在项目根目录的 `.unityuse/connection` 文件中，JSON 格式（`project_path` 是自愈/路径寻址锚点，旧配置无此字段）：

```json
{"name":"unity_use_unityllm_a1b2c3d4","project_path":"/Users/me/Dev/UnityLLM"}
```

远程 Runtime 实例：
```json
{"name":"unity_use_runtime_myapp","host":"192.168.1.100","port":62211,"project_path":"/builds/MyApp"}
```

向后兼容旧版纯文本格式（仅保存管道名称）。

## 连接流程

```
工具调用
    │
    ▼
读取 .unityuse/connection
    │
    ├── [TCP 配置] ──> ConnectTcpAsync(host, port) → ping 验证 → 执行 → 断开
    │
    ├── [NamedPipe 配置] ──> 验证管道是否存在
    │                    │
    │                    ├── [存在] ──> 连接 → 执行 → 断开
    │                    │
    │                    └── [不存在] ──> 按 project_path/基名自愈 (PairingPolicy.ReresolveConfig)
    │                                        │
    │                                        ├── [唯一命中同一工程] ──> 改写配置（stderr 宣布）→ 重连
    │                                        ├── [无法唯一确定] ──> 列实例（带工程路径）提示显式 pair
    │                                        └── [零实例] ──> 宽限轮询后提示（域重载/已关闭）
    │
    └── [无配置] ──> 富化自动扫描 (本地管道 + UDP 信标，逐实例 ping 回填 project_path)
                         │
                         ├── [1个实例] ──> 自动配对（响亮宣布工程路径）→ 连接 → 执行 → 断开
                         ├── [多个实例 + cwd 唯一包含] ──> 自动配对该工程（CLI；MCP 列清单）
                         ├── [多个实例其余情况] ──> 列实例（带工程路径）提示显式 pair
                         └── [无实例] ──> 提示无可用实例
```

## 优势

- **Unity 编译不影响** - Unity 重新编译 C# 代码时管道断开，但下次工具调用会自动重连
- **与 CLI 模式一致** - 统一的用户体验
- **无需手动管理** - AI Agent 无需调用 connect/disconnect

---

# 扩展机制

## 添加新工具

1. 在 MCP Server 中定义工具类和方法，添加 `[McpServerTool]` 特性
2. 在 UnityUsePackage 中实现对应的命令处理（Editor 端 `Editor/Commands/`，Runtime 端 `Runtime/Commands/RuntimeCommands.cs`）
3. 如需在 Editor 和 Runtime 间共享逻辑，放入 `Runtime/Utils/`（如 `SceneSearch`、`SceneHierarchy`）
4. 更新命令 `help` 元数据与 [SKILL.md](../UnityUseSkill/Template/SKILL.md) 快查表，本文档随动