# USL 时序脚本（Unity Sequence Language）设计文档

> **状态：设计定稿，P0–P2 已实现。** P0：`fill_inputfield` + `get_object` 屏幕几何；P1：语法 + 时间线 + 帧调度器双宿主 + dispatch 后端 + 三命令三层 + `usl_ref`；P2：**注入后端**（Input System 虚拟设备 + StateEvent，条件 asmdef，`key/tap/hold/type` 落地，`backend` 参数）+ 能力探测（`input_backends`）+ `click_ui --real` 糖化 + 截图标注（`--grid`/`--at`）。验证：headless 762/0/3；MyGame Play 模式狗食通过（探针验证 hold 30f 帧级精确、tap/type 设备层全可见、`--real` 异步完成、网格标注截图）。**无头测试项目已引入 com.unity.inputsystem 1.7.0——注入后端在 headless 下参与条件编译，`Click_Real_P2_*_BatchmodeRejectedHere` 等注入测试有了正确归宿（batchmode 拒绝路径）；未装 Input System 的宿主工程中注入测试仍按条件编译自动出局，`Click_Real_P2` 在此类工程会因后端不可用而失败——属预期环境差异，跑 MyGame/无头即可。** **语言升格为 USL（Unity Sequence Language）——动作动词族 + wait-until-true 实装（见 3.2/3.8）；`run <ucmd>` 永久否决（DesignDecisions）。其余 P3 项（addon 复用、step_frame）见第 14 节。**
>
> **相关文档**：[脚本语言（UCMD）](Embedded/script_ref/overview.md) ｜ [设计决策](DesignDecisions.md) ｜ [架构](ARCHITECTURE.md)

## 目录

- [1. 动机与定位](#1-动机与定位)
- [2. 核心抽象](#2-核心抽象)
- [3. 语言规范](#3-语言规范)
- [4. 解析器](#4-解析器)
- [5. 执行引擎](#5-执行引擎)
- [6. 后端矩阵](#6-后端矩阵)
- [7. 工具接口契约](#7-工具接口契约)
- [8. 暂停与确定性](#8-暂停与确定性)
- [9. 目标发现与 grounding 基建](#9-目标发现与-grounding-基建)
- [10. 错误规范与执行语义](#10-错误规范与执行语义)
- [11. 教学设计](#11-教学设计)
- [12. fill_inputfield（P0 先行件）](#12-fill_inputfieldp0-先行件)
- [13. Player（打包后）支持](#13-player打包后支持)
- [14. 分期计划](#14-分期计划)
- [15. 决策记录](#15-决策记录)
- [16. 非目标](#16-非目标)
- [17. 录制（实现记录）](#17-录制实现记录)

---

## 1. 动机与定位

### 1.1 时序鸿沟

AI Agent 驱动 Unity 测试时存在一个结构性鸿沟：**agent 一轮"观察-决策"往返以秒计，而游戏的反应窗口以帧计**。"红光闪烁时闪避"、"倒计时结束前确认"、"面板出现后立刻点击其中按钮"这类时间敏感操作，靠 agent 轮询永远赶不上——反应闭环必须搬进 Unity 进程内逐帧执行。时序脚本（USL）就是把这段"快反应序列"整体下发、由 Unity 侧按帧调度的机制。

### 1.2 与 UCMD 的关系：两套独立系统

输入脚本与 UCMD 脚本是**两套独立系统**，分界的根本理由是执行模型不兼容：

| | UCMD | USL |
|---|---|---|
| 执行模型 | 同步、单帧跑完 | 跨帧挂起恢复的时间线 |
| 阻塞等待 | SafetyChecker 封禁（`SpinWait`/`WaitHandle` 等），墙钟超时 5000ms | 内建帧/毫秒级等待原语 |
| 擅长 | 反射操纵场景状态 | 驱动输入管线（uGUI 事件、Input System） |
| 前端 | ANTLR（UcmdLexer/UcmdParser.g4） | ANTLR（UslLexer/UslParser.g4，独立语法） |

两系统之间是**单向桥**：USL 可以经 UCMD 表达式**查询**游戏状态（`wait-until-true "…"`，见 3.8）；UCMD 永远不**驱动**输入——它表达不了时序。除此之外互不依赖：两份语法互不 import，共享的只有 `Antlr4.Runtime.Standard.dll` 运行时。

### 1.3 收敛红线

**时间线不是语言。** USL 没有变量、没有控制流（谓词表达式经引号 STRING 借道 UCMD 引擎，见 3.8）。自适应逻辑属于编排者（agent 循环：跑一段谱 → 观察 → 决定下一段），不属于脚本本身。这条红线在 3.8（谓词可查不可控）与 10.2（无 try 块、无全局续跑）两处接受过压力测试并保持完好。

---

## 2. 核心抽象

```
 .usl 脚本 ──[ANTLR 解析]──> 输入事件时间线 ──[帧调度器]──> 可插拔后端
                             (UslTimeline)     (每帧 Tick)    ├─ dispatch  (ExecuteEvents，uGUI)
                                                              └─ injected  (Input System 虚拟设备)
```

三层职责：

- **解析**：行式 DSL → 时间线（平的语句列表 + repeat 块展开为循环节点）。时间线本身就是这个语言的 AST，没有中间 AST 层。
- **调度**：纯 C# 状态机逐帧推进时间线，维护输入状态（按住的键/按钮）、等待谓词、退出路径清理。
- **后端**：消费时间线产生的输入事件。dispatch 与 injected 是同一调度器下的两个消费端，能力不同、语义一致。

关键派生关系：`click_ui --real`（预留的注入后端参数）在 P2 落地后**退化为单行输入脚本的语法糖**——一个注入内核，两个前端。

---

## 3. 语言规范

### 3.1 语法总则

- **行式 DSL**：一行一个动作，动词开头 + 位置参数。
- **注释**：`//` 单行注释（含行尾注释）。
- **块**：`repeat N { … }` 是唯一的块级构造。花括号携带语义，**缩进纯风格、解析器完全无视**（风格不符可发 lint 警告）。
- **分隔符**：块内只用换行，**不支持分号**。
- **时间单位**：`30f` = 30 帧；`500ms` = 500 毫秒；`5s` = 5 秒。
- **嵌套 repeat** 允许，跑飞由事件数上限兜底（见 5.4）。

### 3.2 动词全表

| 动词 | 形态 | 帧语义 |
|---|---|---|
| `move` | `move <pos>` | 瞬移指针，1 帧 |
| `click` | `click [left\|right\|middle] <pos>` | down → 1 帧 → up，**跨 2 帧**（默认 left） |
| `key` | `key down\|up <key>` | 按下/释放，各 1 帧 |
| `tap` | `tap <key>` | down → 1 帧 → up，跨 2 帧（click 的键盘版） |
| `type` | `type <text>` / `type @<path> <text>` | 每字符 down/up 分帧（每字符跨 2 帧）；带目标先点击聚焦。**双通道**：键状态（Keyboard.current 轮询）+ 字符事件（onTextInput/Input.inputString——TMP/InputField 收字靠它）；要求场景 EventSystem 挂 InputSystemUIInputModule |
| `drag` | `drag <pos> -> <pos> [over Nf]` | down → 插值移动（默认 10 帧）→ up |
| `hold` | `hold <key> <时长>` | down → 等待 → up，显式时序覆盖隐式规则 |
| `scroll` | `scroll [目标] ±N` | 滚轮 N 刻度（正=向上），目标缺省=当前指针处，1 帧 |
| `wait` | `wait <时长>` | 空转等待（在隐式隔帧之上叠加） |
| `wait-until-active` | `wait-until-active <path> [timeout <时长>]` | 逐帧轮询激活态，默认超时 5s |
| `wait-until-log` | `wait-until-log <filter> [timeout <时长>]` | 轮询日志包含 filter，默认超时 5s |
| `wait-until-true` | `wait-until-true "<UCMD bool 表达式>" [timeout <时长>]` | 逐帧轮询任意谓词（严格 bool、无真值判断；求值错按 step_failed ≠ 假），默认超时 5s（见 3.8） |
| `repeat` | `repeat N <单动词>` / `repeat N { … }` | 固定次数、无条件退出 |

**动作动词族**（无射线/目标语义，`'!'` 校验层拒绝、`'?'` 可容忍 editor-only 不可用）：

| 动词 | 形态 | 帧语义 |
|---|---|---|
| `log` | `log "消息" [info\|warning\|error]` | 1 帧；agent 可见时间线锚点（get_logs，带 [USL] 前缀） |
| `pause_editor` | `pause_editor [true\|false]` | 播放态冻结/恢复编辑器（默认 true）。冻结 player loop=时间线本身停（泵是它），外部恢复续跑；编辑循环不受影响，execute_script 照常可用（编排屏障）。超时时钟走墙钟——长暂停开大 timeout_sec |
| `stop_play` | `stop_play` | 退出 Play；提交中的脚本随后按 aborted 收尾（生命周期绑定 §13，设计行为） |
| `screenshot` | `screenshot ["路径.png"]` | 提交 Game 视图截屏（异步帧末落盘，后接 wait 10f）；路径必须引号（IDENT 不含 `.`）；语义同 capture_screenshot 工具 |
| `profiler_record` | `profiler_record ["文件.data"]` | 开始性能录制（带路径=Profiler 会话 .data，缺省=内存缓冲），与 profiler_stop 配对 |
| `profiler_stop` | `profiler_stop` | 停止性能录制 |

`<pos>` 见 3.3。键名采用 Unity `KeyCode` 枚举名（不带前缀，大小写不敏感）：`key down LeftControl`、`tap C`、`hold W 30f`。

### 3.3 目标语法与坐标系

**坐标系全语言唯一：屏幕像素，左下原点，y 向上。** 不支持归一化/百分比，不翻转成左上原点。约定在工具描述与语法参考两处显式声明。

`<pos>` 的五种形态：

```
960,540                     裸屏幕坐标
Canvas/HUD/StartBtn         路径（默认形态，无需前缀）
scene:MainScene/Canvas/Btn  场景限定（多场景同名根消歧；DDOL：scene:DontDestroyOnLoad/...）
@Canvas/HUD/StartBtn        @path：元素屏幕中心（执行时 Unity 侧解析）
@Canvas/HUD/StartBtn +0,-40 @path + 偏移：中心上方 40 像素
"Scroll View/Content/SlotA"  引号路径：名字含空格/特殊字符（AST 保持 STRING，执行期按路径寻址）
```

- 路径与 `@path` 等价（`@` 是显式糖）；裸坐标之外的目标解析全部在 **Unity 侧执行时**进行——CanvasScaler 换算链只活在一处。
- **路径寻址统一**：经 `SceneAddress` 解析，与 get_object/list_histogram/find_objects 同一语义——前导斜杠容忍（get_object 的 path 字段复制即用）、多场景同名根按加载序取第一个、`scene:` 限定含 DDOL。**解析与激活正交**：交互动词要求 `activeInHierarchy`（错误区分"未找到"与"找到但未激活"，后者提示 wait-until-active）；`wait-until-active` 谓词 = 解析成功 && 激活。语法侧 IDENT 字符集加入冒号以支持 `scene:` 首段。
- **UI 目标**：RectTransform 世界四角取中心（复用提取自 `InputCommands.TryGetScreenPoint` 的共享助手，见 9.1）。
- **3D 目标**：`Renderer.bounds`/`Collider.bounds` 八角投影取 min/max 得屏幕矩形、取中心为点击点；默认 `Camera.main` 并在结果报告实际使用的相机；相机背后/视锥外报明确错误。
- 由此 `click_ui` 预留的 `space: "world"` 参数**退役**（记入退役清单，见 14 P3）：空间永远只有屏幕一种，差异全部内化为解析策略。

### 3.4 严重度修饰符 `?` 与 `!`

动词可带单字符后缀调节该行失败严重度，**默认居中**：

| 修饰符 | 语义 | 等价既有概念 |
|---|---|---|
| （无） | 目标不存在/等待超时 → **早停**；射线遮挡 → 告警照发 | click_ui 默认行为 |
| `?` | 失败降级为记录在案的警告，继续执行 | —（可选步骤） |
| `!` | 遮挡也升级为失败（早停） | click_ui 的 `--require-hit` |

示例：`click? @Canvas/Popup1`（弹窗可能不存在，尽力而为）、`wait-until-active? @Boss 3s`（最多等 3 秒，没出现就继续）、`click! @Canvas/OKBtn`（必须点中）。

修饰符是**严重度调节，不是控制流**——不分支、不改变后续行为，红线（3.1）完好。

**捷径与物理真实的通报边界**：dispatch 后端在默认严重度下对被遮挡/射线不可达
目标**仍触发**（捷径定位），但 failures[] 与完成 marker（`warnings=N`）会明确提示
"真实用户的输入到不了它，人工操作行为可能不同"。要物理真实用 `!` 或 injected 后端；
隐藏（inactive）目标不在捷径内——直接失败。

### 3.5 帧时序规范

默认时序原则：**贴近物理真实**。测试工具的职责是复现被测游戏的正常输入分布，不喂变异输入（单帧 down+up 同帧、同帧双击等是低频未测试状态——轮询代码 `GetKeyDown` 语义下第二次同帧点击不可见、else-if 状态机会吞事件；fuzz 需求将来走显式 `burst` 修饰符）。

- 行与行之间：**隐式隔 1 帧**——上一行的结果对下一行可见（Canvas 布局重建在帧末发生，click → 新按钮出现 → click 新按钮是最高频真实需求）。
- `click`/`tap`：down、up 分帧（跨 2 帧）。
- `type`：每字符 down/up 分帧。
- `hold`：显式时长，覆盖隐式规则。
- `wait`：叠加在隐式隔帧之上。
- 吞吐量参考：1-2 帧/行在 60fps 下为每秒 30-60 个动作，已是超人速度；agent 往返以秒计，无更快的真实需求。

**编辑模式的"帧"**：定义为 `EditorApplication.update` 的一个 tick（播放态帧 = player loop）。两种"帧"在文档与 `usl_ref` 中写明。

**编辑态 `Nf` 的墙钟时长随 Interaction Mode 大幅变化**：该偏好控制前台 `EditorApplication.update` 的外层空闲等待，帧等待不是稳定时钟——Default 使用 `ApplicationIdleTime`，No Throttling 取消前台空闲等待；失焦 EditMode 在这些模式下仍会降频（普通可见后台通常约 10 tick/s），macOS 最小化/隐藏时还可能更低。Play Mode 的帧率不由此偏好决定，但失焦时仍受 `runInBackground` 和 Pause 状态约束。**需要墙钟确定的等待用 `ms`/`s` 单位；`Nf` 的语义是"帧边界对齐"（帧语义/隔帧可见性），不是时间**。

### 3.6 无 `end` 动词；暂停的双形态

无条件 DSL 里 `end` 语义空洞（最后一行即结束）；结束时的输入状态清理是调度器不变量（5.3）。

暂停有**两个形态**，语义互补不冲突：**命令参数** `pause_on_finish`（第 8 节）= 脚本
drain 完**之后**冻结（回合制断言的原始设计）；**动词** `pause_editor`（新增）=
时间线**中段**冻结（编排屏障：驱动到关键时刻 → 冻结 → execute_script 计算 →
恢复续跑）。两者都走 `_wePaused` 所有权协调，不触发外部暂停守卫。

### 3.7 示例集

```usl
// 1. 登录流程：聚焦输入 → 逐字符 → 提交 → 等主界面
type @Canvas/Login/UserField "agent@test.dev"
type @Canvas/Login/PassField "s3cret"
click @Canvas/Login/SubmitBtn
wait-until-active Canvas/MainHUD timeout 5s
```

```usl
// 2. 背包拖拽 + 批量
drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f
repeat 5 click @Canvas/HUD/NextBtn
```

```usl
// 3. 弹窗批量关闭（可选步骤用 ?）
click? @Canvas/Popup1
click? @Canvas/Popup2
click? @Canvas/Popup3
click   @Canvas/MainHUD
```

```usl
// 4. 组合键
key down LeftControl
tap S
key up LeftControl
```

```usl
// 5. 按住移动 + 帧等待
hold W 30f
wait 10f
hold Space 2f
```

```usl
// 6. 严格点击（遮挡即失败）+ 等待序列
wait-until-active Canvas/ResultPanel timeout 10s
click! @Canvas/ResultPanel/ConfirmBtn
wait-until-log "saved" timeout 3s
```

### 3.8 `wait-until-true "<UCMD bool 表达式>"`

通用状态谓词（应对 agent 处理不了的快反应场景）。**实现形态**：表达式作为引号 STRING
进时间线（USL 词法不 import UCMD 规则——裸词拒绝，表达式含 `> < ( )` 等词法外 token）；
`IUslEnvironment.EvalCondition` 实现求值——表达式包成 `return (expr);` 走整程序解析
（词法/语法/安全检查一次完成、按源码缓存），逐帧 `new Executor().Execute`。

约束（与原 v-later 锁定一致）：
- **只读**：安全检查照跑（SafetyChecker 全量约束），赋值类/危险类型在解析期拒绝。
- **严格 bool** 结果，不做真值判断；**求值错 ≠ 假**：编译错/非 bool/运行时异常按
  `step_failed` 四要素收口（补救指向 execute_script 验证表达式）。
- 逐帧求值注意谓词复杂度（反射缓存已有；重谓词建议拉长轮询间隔——现按帧轮询，
  复杂谓词请用短 timeout 兜底）。
- 超时语义同其他 wait（`wait_failed`，`?` 可降档）。

`wait-until-active`/`wait-until-log` 保留为语法糖——对 LLM 生成友好且不依赖表达式集成。

---

## 4. 解析器

- **ANTLR 生成，不带全套设施**：新增 `tools/antlr/UslLexer.g4` + `UslParser.g4`（约百行量级），复用现有 jar + dotnet-t4 再生管线。**不建** harness / corpus / dump-diff——那是 UCMD 大语言的回归防护，USL 用普通 NUnit 解析单测（合法/非法用例集）验证。
- **Gen 落点**：`UnityUsePackage/Runtime/Usl/Antlr/Gen/`，命名空间 `UnityUse.Usl.Antlr.Gen`（独立于 UCMD 的 `UnityUse.ScriptExecutor`，两语法零耦合）。`.tokens`/`.interp` sidecar 照 UCMD 惯例一并入库。
- **解析树直接构建时间线**，无独立 AST 层。
- **错误收集**：ANTLR error listener 收集**全部**语法错误一次性返回（见 10.3），每条带最近动词建议（`unknown verb 'press' — did you mean 'tap'?`）。
- 手写行式解析器方案已被评审否决：运输链（JSON 参数、heredoc、编辑器 tab/空格转换）对空白敏感语法不友好；且路线图上的块结构与嵌入式表达式使纯行式前提消失。

---

## 5. 执行引擎

### 5.1 调度器挂载（B1 定稿）

调度器核心 `UslScheduler` 为**纯 C# 状态机**（`Tick()` 幂等推进），双宿主驱动：

| 环境 | 宿主 |
|---|---|
| Runtime Player / Editor 播放态 | MonoBehaviour 单例 `Update()`（随 Runtime 服务初始化创建） |
| Editor 编辑态 | `EditorApplication.update` |

核心不依赖 UnityEngine 生命周期类型，方便单测。命令处理沿用既有线程模型：管道/TCP 线程经 `RuntimeThreadDispatcher.Dispatch` 进主线程（`UnityUseService` 注册惯例不变）。

### 5.2 状态机

```
idle ──run_usl──> running ──┬─> completed (reason: end)
   ^                                 ├─> failed    (reason: step_failed | wait_failed)
   └───────── 终态（可再启动）───────┴─> aborted   (reason: timeout | aborted | domain_reload)
```

**单飞**：同一时刻只允许一个脚本在跑（一个虚拟鼠标/键盘），无 id 管理——status 是全局状态，abort 无参数。已 running 时再提交返回 `rejected`。

### 5.3 退出路径不变量

**任何退出路径**（end / step_failed / wait_failed / timeout / aborted / domain_reload）都执行输入状态复位：释放所有按住的键与鼠标按钮（补发 key up / button up），status 报告 `input_state_clean: true`。这是卫生，不是语法（3.6）。

### 5.4 限额（B3 定稿）

| 层 | 项 | 默认 | 上限/说明 |
|---|---|---|---|
| 调用级 | `timeout_sec` | 60 | 可设上限 3600 |
| 全局 | `UslSettings.MaxDurationSec` | 600 | 仿 `ExecutorSettings` 的 EditorPrefs 模式（键 `UnityUse.Usl.Settings.*（EditorPrefs 键保持历史前缀 UnityUse.InputRecorder.，迁移无损）`），Control Panel 增"输入脚本限制"区块 |
| 全局 | `UslSettings.MaxEventCount` | 10000 | 跑飞的 repeat 掐死阀（对齐 UCMD `MaxLoopCount` 哲学） |

### 5.5 域重载

进出 Play 模式杀死在跑脚本：意图登记 `PendingActionQueue`（kind `"usl"`，`PolicyAbortMarker`），重载后 status 终态报 `aborted: domain_reload` 而非凭空消失。脚本生命周期绑定 Play 会话。

### 5.6 线程与状态快照

`usl_status` 从 TCP 后台线程进来：状态查询走**加锁快照**（小快照对象，复制后返回），不裸读主线程活状态。

### 5.7 batchmode

`Application.isBatchMode`（-nographics）下 `run_usl` 明确报错拒绝，不静默空跑。

---

## 6. 后端矩阵

| 后端 | 手段 | 环境 | 分期 |
|---|---|---|---|
| dispatch | `ExecuteEvents` 分发（click_ui 现有能力：PointerEnter/Down/Up/Click + 射线验证 + 遮挡报告） | Editor（播放+编辑）+ Player | P1 |
| injected | `InputSystem.AddDevice` 虚拟鼠标/键盘 + 每帧绝对 `StateEvent` | Editor + Player（需工程用新 Input System） | P2 |
| IMGUI | `EditorWindow.SendEvent(new Event(...))` | 仅 Editor | P3（v-later） |
| legacy Input Manager | —（无公开 API，反射 hack 不做） | — | **非目标**（重评触发条件：Unity 提供官方注入 API） |
| OS 级 | SendInput | — | **永久非目标** |

**injected 实现要点（B2 定稿）**：

- **auto 启发式**：脚本含键盘动词 → injected（唯一能喂键盘的后端）；否则按场景 EventSystem 的活动输入模块裁决——InputSystemUIInputModule → injected（真实管线，游戏轮询与 UI 事件都可见），legacy StandandaloneInputModule 或无模块 → dispatch（uGUI 事件直达）。教训：早期 auto 无条件 injected 优先，在 legacy UI 模块的工程里"拖拽发生了但 UI 看不见"。

- 新建虚拟设备（`Mouse`/`Keyboard`），脚本开始时创建、结束销毁；**不用**接管真实设备状态。
- 指针位置用**绝对 StateEvent**（每帧一个完整状态事件：position + buttons），不用 DeltaEvent——保证轮询代码与 UI 模块一致可见。
- `InputSystemUIInputModule` 默认 action 绑定所有指针设备，虚拟鼠标会被纳入；**多指针设备下模块行为列为 P2 实测验证项**。
- 真人输入并发：虚拟与物理是不同 device、状态互不覆盖，但 UI 模块会看到两个指针——运行输入脚本期间建议测试会话独占（文档声明）。
- 3D 点击的完整能力本质上在 injected 后端（大量游戏在 Update 里自己 `Physics.Raycast(Input.mousePosition)`）；dispatch 只覆盖挂 `PhysicsRaycaster` + 实现事件接口的物体。

---

## 7. 工具接口契约

### 7.1 形态总纲

**提交形态照抄 `execute_script`，执行语义不照抄**：

- 提交：`script_path`（路径解析/自动补 `.usl` 后缀/临时脚本工作流/失败留档）与 `code` 内联**双侧都接受**（Editor 与 Player 统一，Runtime 侧已有 `ScriptRunner.DoString` 先例）。
- **工具层替 Player 内联**：MCP/CLI 在主机侧读取脚本文件、以 `code` 发送——agent 的文件工作流两端一致，顺手补掉 MCP `ExecuteScript` 只传 path 的既有缺口。
- 执行：异步（管道单连接串行，长脚本阻塞会饿死通信）。一次被接受的运行分配一个 `task_id`；`wait=true` 时 MCP/DSH 按该 ID 独立短连接轮询 `status(task_id)`（短脚本一次调用拿全结果，后一次运行不会抢走前一次等待）。通用 `task completed id=<task_id>` 是唯一新终态 marker；`"usl finished"` 保留为结构化细节通道（`get_logs --since` 兼容，进度/最新快照以 status 为准）。

### 7.2 三命令

> **三层命名**：Unity 管道命令与 MCP 工具 = `run_usl`；CLI 命令 = `usl`（flag 子集 `--code/--timeout/--no-pause/--delete-on-success/--backend`，其中 `--no-pause` 即 `pause_on_finish:false`；CLI `--wait` 已退役，统一 `await_log`/Task 查询）。本文按管道名记述。

**`run_usl`**

| 参数 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `script_path` / `code` | string | — | 二选一 |
| `timeout_sec` | int | 60 | 调用级超时（≤3600） |
| `wait` | bool | false | MCP/DSH 层等待完成（独立短连接按 task_id 轮询 status） |
| `wait_timeout_sec` | int | 120 | 等待超时 |
| `delete_on_success` | bool | false | 成功后删临时脚本文件 |
| `pause_on_finish` | bool | **true**（MCP/CLI；Script Debugger 侧 false） | 见第 8 节 |

提交时**同步解析校验**：语法错误当场全量返回（10.3），脚本一行不执行、文件保留供更正。响应：

```json
{ "success": true, "result": { "status": "started", "task_id": "run_usl_20261102T…Z",
  "total_lines": 12, "input_backends": { "dispatch": true, "injected": true } } }
```

`status` ∈ `started` / `rejected`（已有脚本在跑）/ 解析失败（`errors[]`）。

**`usl_status`**（无参数）

```json
{ "status": "running", "task_id": "run_usl_20261102T…Z", "current_line": 7, "total_lines": 12,
  "elapsed_ms": 3120, "events_dispatched": 89,
  "input_state_clean": null,
  "paused_by_us": false,
  "input_backends": { "dispatch": true, "injected": false, "reason": "project uses legacy Input Manager" } }
```

终态时增加 `finished_reason` ∈ `end | step_failed | wait_failed | timeout | aborted | domain_reload`、`error`（10.4 四要素）、`failures[]`（`?` 行的降级警告列表）。`idle` 时仅报能力字段。

**中止**：运行中的脚本不可中途取消——agent 的秒级反应命不中帧级中止窗口（命令面已整体退役，2026-11-11）。等待动词自带超时兜底；失控 run 以 `refresh_assets` 触发域重载终止（合成 aborted/domain_reload 终态并收尾清理）。Editor 保留内部安全网（外部 pause / 退出 Play 自动中止；输入录制回放窗口的人工 Abort 按钮）。

### 7.3 注册面

- Unity 命令：Editor `UnityUseService` + Runtime `RuntimeCommands` 双侧注册（同 `click_ui`）。
- MCP：`InteractionTools` 家族新增三工具。
- CLI：`usl <file>`（`ConsoleShell` 构造注册），与 MCP 一一对应；`usl_status` 已由 `status` 的 usl 节承接，`usl_abort` 已退役（2026-11-11，无替代——时间尺度判例），通用终态查询走 `status --task-id`。
- 响应契约遵循全局规范：成功 `{"id","success":true,"result",…}`（exit 0），任何失败 `{"success":false,"error":{"message","type"}}`（exit 1）。

---

## 8. 暂停与确定性

**`pause_on_finish` 语义总纲：世界只在脚本驱动期间前进**——跑一段输入 → 世界冻结 → agent 观察/断言 → 再跑一段。回合制控制实时游戏，agent 测试的确定性基石。

- **仅 Editor 播放态生效**：实现为 `EditorApplication.isPaused`（配套 `Step()`、`pauseStateChanged`）。**不用 `Time.timeScale = EPSILON`**——层级不同（冻结 player loop vs 只冻缩放时间）、所有权干净（timeScale 是用户游戏的财产）、epsilon 掩盖被测工程 `1/timeScale` 类缺陷。
- **Player 上 no-op + 警告**：不退 timeScale=0（Update 仍每帧跑，确定性幻觉）。
- **非 Play 模式 no-op** 并在 status 注明（`Application.isPlaying` 守卫）。
- **启动隐式恢复 + 所有权**：调度器记 `paused_by_us` 标志，**只撤销自己设的暂停**。游戏自己的暂停菜单（往往也是 timeScale=0 + Resume 按钮）不碰——脚本去点它自己的 UI。启动时发现 Editor 暂停则先清除（agent 管线所设，所有权明确；不清除会饿死调度器——暂停冻结 player loop）。
- **顺序不变式**：时间线 drain 完 → 再置 `isPaused`；绝不能反过来。
- `pauseStateChanged` 监测用户手动暂停等外部扰动 → status 标异常终止。

P3 展望（不在本期）：`step_frame` 工具（暂停态步进一帧，帧级回合制断言）。（`pause`/`resume`
的脚本边界外杠杆已由 `pause_editor` 动词 + 编排范式覆盖，见下。）

### 8.1 编排范式：USL 段 → pause 屏障 → UCMD 工具 → 观察 → 再驱动

`run <ucmd>` 被永久否决（DesignDecisions：无代码时间线是 .usl 的信任基线），
跨语言编排由 agent 循环承担，**pause 屏障是它的同步点**：

```usl
click Canvas/Panel/OpenBtn          // 驱动到关键时刻
log "arrived — pausing for computation"
pause_editor true                    // 屏障：player loop 冻结，编辑循环仍活
```

暂停后 `execute_script`（UCMD）照常可用——**在冻结的确定性世界里**计算/摆设/断言；
解除暂停提交下一段 USL（下一段的 ScriptStarting 自动解除上段遗留暂停），或
execute_script 里 `EditorApplication.isPaused = false`。语义边界：

- 冻结的是 player loop——USL 时间线本身也停（播放态的泵就是它），外部恢复后续跑；
- **超时时钟走墙钟**：暂停期间照计，计划长屏障要把 `timeout_sec` 开大；
- 运行中被**外部**（非 pause_editor）暂停仍触发守卫 abort（§8 原有语义）。

---

## 9. 目标发现与 grounding 基建

不同 LLM 的图形 grounding 坐标行为不一致（原点翻转、归一化习惯各异），是已知翻车点。对策是**让坐标尽量不出现；出现时只有一个约定；换算只在 Unity 侧发生**。

### 9.1 共享几何助手 `UiScreenGeom`

从 `InputCommands.TryGetScreenPoint` 提取（现为其私有逻辑）：

- `GetScreenRect(RectTransform)` → `(x, y, w, h)`：世界四角 → `WorldToScreenPoint`（处理三种 Canvas 渲染模式与 worldCamera）。
- `GetScreenPos(GameObject)` → 3D 版：bounds 八角投影，默认 `Camera.main` 并返回所用相机。
- get_object、click_ui、USL 执行器、截图标注四处同源，换算链只活一份。

### 9.2 `get_object` 计算字段

- 带 RectTransform 的对象：响应加 `screen_rect` + `screen_size`（当前分辨率作上下文）。插入点：Editor `SceneCommands.GetObjectDetail` 组件循环 + 两侧 printer（`ComponentPropertyPrinter` / `RuntimeComponentPrinter`）已有的 `case RectTransform rt:` 分支。
- 3D 对象（Renderer/Collider）：加 `screen_pos`（+ `camera` 报告实际使用相机；相机背后/视锥外明确报错）。
- 编辑模式降级标注（Canvas 布局不驱动，尽力而为值），照 `raycast_validation` 的惯例，绝不静默给出看似精确的错误值。
- v1.5 候选：`get_ui_layout` 批量返回 Canvas 子树全部矩形。

### 9.3 截图标注

- `capture_screenshot --grid[=N]`（默认 100）：截图时渲染**带坐标标签的网格** + 左下角 `(0,0)` 原点显式标记——图像自身携带坐标系约定（只有线没有数字是无效的）。一次性渲染不持久，不污染视觉断言截图。
- `capture_screenshot --at=x,y`：十字线校验环——agent 预测坐标 → 渲染标记 → 截图 → 目视确认，经验性纠错约定认知。
- 响应携带 `screen_size`。

### 9.4 目标优先级链（写进工具描述）

`路径/@path` → `get_object` 的 `screen_rect` → 带标注截图兜底 →（模型侧自行换算归一化输出，DSL 不收）。

---

## 10. 错误规范与执行语义

### 10.1 默认早停

中间步骤失败（目标不存在、`!` 遮挡、wait 超时）**默认早停**，四条理由：

1. 时间线是有依赖意图的序列，失败后继续 = 在错误前提下执行动作，最坏是破坏性的（点错、打错、拖错）。
2. 首错早停 + `pause_on_finish` 冻结世界 + 输入状态清理（5.3）＝世界停在因果链断裂的那一帧，因果故事干净。
3. 架构一致性：agent 才是编排者，"点击没中之后怎么办"是它的职责——早停把复杂性推回正确的层。
4. 真实用户点击没中会看见并反应，不会照剧本闭眼走完。

可选步骤用 `?` 逐行显式声明（3.4）。**无全局 `on_error: continue` 开关，无 try 块**（异常处理属于编排者循环与 UCMD 层——时间线不是语言，见 1.3）。

### 10.2 续跑（`?` 行）的报告形态

失败行全列（行号/动词/错误），成功行计数；`current_line` 字段本就为进度而在。

### 10.3 解析错误：一次性全报

ANTLR listener 收集全部语法错误，每条含：行:列、出错文本、最近动词建议、指向 `usl_ref` 章节。解析失败则一行不执行、脚本文件保留。

### 10.4 运行期错误四要素

| 要素 | 内容 | 例 |
|---|---|---|
| 位置 | 行号 + 动词 + 出错参数值 | `line 7, click, '@Canvas/Panel/OKBtn'` |
| 原因 | 分类明确 | target_not_found / inactive / blocked / wait_timeout / backend_unavailable / **module_not_tracking** |
| **上下文救济** | 修正往往就在错误里 | 路径失败**列父节点实际子物体**：`Panel children: [CloseBtn, CancelBtn]`；遮挡报 `raycast_top` |
| 补救指向 | 下一步动作 | 该调 `find_objects` 还是看 `usl_ref` 哪节 |

错误分类并入 `finished_reason`（`step_failed`/`wait_failed`）。运行期错误进 status `error` 结构并同步 marker 日志——两个轮询通道看到同一份信息。

**`module_not_tracking`（环境性显式失败）**：调度器层完成 ≠ 游戏层落地——injected 后端在 click/drag/type 聚焦与 scroll 分发前检测 `InputSystemUIInputModule` 是否真的在跟踪合成鼠标（指针记录绑定 + 位置跟随 + 悬停类分发所需的 pointerEnter）。不满足时**显式失败**而非静默空打，消息带 `[module_not_tracking]` 码与修复指引（退出重进 Play 后重新提交）。典型诱因：Play 中途换场景、进 Play 后的模块暖机窗口、设备重绑定。编辑态不检测（模块不跑 update）；模块内部结构变化时检测静默退位（诊断绝不成为故障源）。

---

## 11. 教学设计

三层体系（照 UCMD 的既有教法）：

1. **工具描述**（每次会话必载，省着用）：`run_usl` 描述装动词表、坐标约定、优先级链、帧语义一句话、两个小例子、指向 `usl_ref`。
2. **`usl_ref(section?)`** 文档工具（照 `script_ref` 骨架）：无参返回速览——**USL 独有优势：速览即全语言**（行式 DSL，一屏就是完整参考）。sections：`reference`（词法约定 + 动词表 + 定向/帧语义/等待/后端/错误语义）/ `examples`（完整可运行脚本）。
3. **错误驱动教学**：10.3/10.4 的报错自带下一步——对迭代中的 agent，报错文本是阅读频率最高的文档。

配套：

- `workflow` 文档补"输入驱动测试流程"一节。
- **能力感知引导**：动词需 injected 而不可用时，提交响应直接说明（"动词 'key' 需要注入后端，本工程是 legacy Input Manager；替代：dispatch 可达的 click/fill，详见 usl_ref(section:\"backends\")"）。
- 示例库随包发布为可运行 `.usl` 文件，位于 `UnityUsePackage/Samples~/`（波浪号目录 Unity 不导入、零 meta 噪声；`run_usl` 在 Unity 侧直读磁盘，`Packages/<包名>/Samples~/USL/*.usl` 照常可执行）。当前三例（`dialog_flow` / `bag_sort` / `drag_out_spawn`）绑定演练场靶标，路径以 `UslPlayground` 开头；同目录 `UCMD/` 下另有 castle 等 UCMD 示例脚本。

---

## 12. fill_inputfield（P0 先行件）

独立单发命令，**零依赖可先于整个输入系统落地**（dispatch 级、无调度器、无时间线）。

| 参数 | 说明 |
|---|---|
| `path` / `instance_id` | 目标三选一惯例（同 click_ui，复用 `ResolveTarget`） |
| `value` | 文本 |
| `submit` | 默认 false；true 时补发 `onEndEdit` + `onSubmit` |

实现要点：

- **TMP/legacy 双类型透明探测**（`TMPro.TMP_InputField` 与 `UnityEngine.UI.InputField`，反射探测避免硬依赖），响应报告 `field_type: "tmp"|"legacy"` 与 `events_fired`。
- 事件语义：`.text` 赋值触发 `onValueChanged`（两类均有 `SetTextWithoutNotify` 作为显式退出口，即为证据）；`onEndEdit`/`onSubmit` 不随赋值触发——大量游戏在 end-edit 提交值，裸赋值后"游戏没收到"是 LLM 高频误判点，故提供 `submit` 选项。
- Editor 赋值走 `PropUtils`（SerializedObject，Undo + 持久化，项目既有惯例）；事件触发走反射 Invoke。
- 编辑模式可用（纯数据赋值不依赖 EventSystem）。

**arrange/act 护栏（工具描述必写）**：程序化填充**绕过字符校验器与长度上限**（validator 在键盘事件处理里跑、characterLimit 钳制在 Append 里，setter 都不走）——这是特性：测试需要"字段已有该值"的前置状态时用它（arrange）；要验证游戏对输入的处理用 `type @path`（act，走真实逐字符路径）。

**单发命令准入三标准**（防止命令蔓延，据此 `drag_ui` 不立项——只中"高频"一条，复合时序进 DSL）：

1. 高频到单次往返明显优于写脚本；
2. 有值得打包的正确性知识（类型分叉、事件语义）；
3. 自包含、不依赖复合时序。

---

## 13. Player（打包后）支持

Player 是一等公民场景（TCP + beacon 链路现成，`click_ui`/`execute_script` 已验证，IL2CPP 已验证 ANTLR 运行时）：

- **条件编译**：注入后端独立 asmdef，Define Constraints `com.unity.inputsystem`，落 `Runtime/InputScript/Injection/`（包内现有 asmdef 均无 Input System 引用，已核实）。工程没装则不编译、能力探测报不可用。
- **能力探测**：`ping` 与 `usl_status` 响应加 `input_backends` 字段（`dispatch` 恒真；`injected` 由 define + 运行时检测，附 `reason`）。agent 连上先探能力再写脚本；legacy-only 工程显式告知"游戏轮询 `Input.GetKey` 看不见注入输入"，不静默降级。
- **`runInBackground` 守卫**：脚本启动检查并设置 `Application.runInBackground`（运行时可写）——失焦 Player 无此项会停摆 player loop，调度器卡到 timeout。
- **传输**：工具层内联 `code`（7.1），远程 Player 文件系统差异被工具层吃掉。
- **AOT 负担轻**：行式 DSL + 调度器几乎无反射（对比 UCMD 的解释器）。
- **无焦点优势**：注入级输入不需要 OS 焦点——窗口可最小化、可多 Player 并行测试，OS 级方案（SendInput）做不到。

---

## 14. 分期计划

### P0（先行，零依赖）

- `fill_inputfield`（第 12 节，Editor + Runtime + MCP + CLI）
- `UiScreenGeom` 提取 + `get_object` 的 `screen_rect`/`screen_size`/3D `screen_pos`（9.1/9.2）

### P1（v1 主体：DSL + 调度器 + dispatch）

- `UslLexer.g4`/`UslParser.g4` + Gen 落位 + 解析单测（第 4 节）
- 时间线编译 + `UslScheduler`（双宿主）+ 退出清理不变量 + `UslSettings`
- dispatch 后端接入（复用 click_ui 的分发与射线验证）
- 三命令三层注册（7.3）+ 错误四要素 + 早停 + `?`/`!`
- `pause_on_finish`（第 8 节）+ marker 日志 + 域重载
- `usl_ref` + `workflow` 补节 + 示例库
- `run_usl` 的 `--real` 报错文案改为指向自身（P2 糖化前的过渡）

### P2（注入后端）

- 虚拟设备 + 绝对 StateEvent + 条件 asmdef（第 6/13 节）
- `input_backends` 能力探测 + `runInBackground` 守卫
- `click_ui --real` 糖化为单行时间线
- `capture_screenshot --grid` / `--at` + `screen_size`（9.3）

### P3（v-later 观察清单）

**~~wait-until-true~~（已实现，见 3.8——实现走引号 STRING + `IUslEnvironment.EvalCondition`，未新增语法入口）**｜输入 addon 复用（`@name`/`@param` 元数据 + AddonScanner 扫 `*.usl`）｜（pause/resume 已由 `pause_editor` 动词覆盖）｜`step_frame` 工具｜IMGUI SendEvent 后端｜`get_ui_layout`｜`#res` 设计分辨率头（跨分辨率复用成真需求时）｜`burst`/`same-frame` 修饰符（fuzz 场景）｜编辑器 `.usl` 高亮小件｜click_ui `space` 参数退役。

---

## 15. 决策记录

以下为设计过程沉淀的关键决策：

1. **两套独立系统**：UCMD 同步单帧 vs 输入跨帧，执行模型不兼容是分界的根本理由。
2. **时间线不是语言**：无变量/表达式/if；agent 是编排者。红线修订为"谓词可查不可控"（`wait-until-true` 不破坏红线）。
3. **ANTLR 小语法 + 单测，不带全套设施**（修订掉最初的手写行式解析器提案：Antlr 运行时 DLL 已随包进构建、边际成本为零；运输链对空白敏感语法不友好；块结构与嵌入式表达式使纯行式前提消失）。
4. **坐标系钉死**：屏幕像素/左下原点，唯一书写空间；`@path` 语法糖让坐标成为次要选项；归一化不进语法（放大歧义而非消除）；`space` 参数概念退役。
5. **默认时序贴近物理真实**：行间隔帧、click/tap/type 分帧 down/up——单帧 down+up 对轮询代码是低频未测试状态（帧率越低越常见，但开发者几乎不测）。
6. **repeat 用花括号 + 行内单语句体**，块内仅换行分隔；缩进纯风格。Python 的缩进对 LLM 可靠靠训练饱和，一次性小语言借不到这个拐杖。
7. **单飞 + 三命令接口**：提交形态照抄 execute_script、执行语义异步（play_mode 的 wait 轮询 + run_tests 的 marker 双通道）。
8. **默认早停 + `?`/`!` 严重度修饰符**：容忍必须逐行显式声明；无全局续跑、无 try 块。
9. **`pause_on_finish` 用 `EditorApplication.isPaused`**，不用 timeScale=EPSILON；`paused_by_us` 所有权；世界只在脚本驱动期间前进。
10. **错误四要素**（位置/原因/上下文救济/补救指向）+ 解析错误一次性全报——错误是 agent 阅读频率最高的文档。
11. **`.usl` 扩展名 + ucmd 家族惯例**（路径解析、临时脚本、失败留档全部镜像）。
12. **fill_inputfield 按"单发命令准入三标准"立项**，arrange/act 分工进护栏文案。

**C 组默认立场（显式标注，可改）**：

| 项 | 默认立场 |
|---|---|
| 旧 Input Manager 注入 | 永久非目标；重评触发条件 = Unity 提供官方注入 API |
| Script Debugger 集成 | P1 仅接入 `.usl` 语法校验；高亮/逐事件步进进 v-later |
| 输入 addon 复用 | 格式预留（`@name`/`@param`），实现进 P3 |
| `play_mode` pause/resume + `step_frame` | 明确后续（P3 候选），本期只做 `pause_on_finish` |

---

## 16. 非目标

- **OS 级真实输入**（SendInput / 真 AHK 路线）：与无头 agent 定位冲突；注入级方案无焦点需求反而更强（并行多 Player）。
- **归一化/百分比坐标**：原点翻转 + 参照系双重歧义；分辨率无关性由 `@path` 承担。
- **legacy Input Manager 注入**：无公开 API，反射 hack 掩盖问题不如明确报错。
- **DSL 内 `try`/`end`/`pause` 动词、全局 `on_error` 续跑**：见 3.6 / 10.1。
- **DSL 内控制流/变量/表达式**：红线见 1.3；需要时用 agent 编排或（P3）`wait-until-true` 只读谓词。

---

## 17. 录制（实现记录）

> 面板与热键的逐步操作指南见 [USL Input Recorder](USLRecorder.md)。

把用户/脚本的实时输入录成 `.usl` 脚本——record→replay 闭环的"生成"半边。

### 入口与词汇（入口共享 UslRecorder 单例，单飞；CLI/MCP 的 record_input 已移除——录制由人发起）

| 入口 | 形态 |
|---|---|
| 热键 | `Ctrl+Alt+R`（默认，ShortcutManager 注册为 `NovaUnityUse/Toggle Input Recording`，用户可改键；改键后捕获过滤自动跟随） |
| 面板 | `Tools/NovaUnityUse/Input Recorder`（Enter Play Mode & Record / Pause Recording⇄Resume Recording / Stop Recording & Save / Discard / Live feed / Settings） |

**agent 拾取回路**（人录完 → agent 接手）：`get_logs --filter "input_record finished"` 拿输出路径（marker 带 `path=`），直接读文件即可改写/回放。

捕获域词汇四元组：**Record**（开始）/ **Pause⇄Resume**（可逆中止，间隔不记入——拼接语义）/
**Stop**（原子带保存）/ **Discard**（结束不保存）。Play 仅出现在组合宏 "Enter Play Mode &
Record"（先进 Play 再延迟启动）。录制中退出 Play 自动保存并注明。

### 架构

- 捕获（Injection 程序集，Input System）：每帧 Update 轮询设备全量状态（指针/按钮/键盘/
  滚轮 + 焦点输入框 + 指针射线顶部路径）构造 UslSample。轮询式而非 onEvent：主线程安全、
  帧数原生（与回放帧语义同构）；目标解析在采样当帧完成。无 Input System 工程 start 即报
  能力错误。热键组合（从 ShortcutManager 读实际绑定）从采样中过滤。
- 归纳（UslRecorderCompiler，Runtime 纯逻辑，流式）：click（位移 < 阈值）/ drag / tap-hold
  （时长分档）/ type（焦点输入框累积，Shift 判大写、Backspace 删尾、Enter 提交）/ scroll
  （连续帧合并 ±N）/ wait（间隙 ≥ 阈值）/ move（可选）/ 组合键（按住中的键在其他动作前后
  以 key down…key up 配对呈现）。时钟为净捕获时钟（暂停扣除）——暂停间隔天然拼接。
- 输出：`<工程根>/InputRecordings/recorded_<时间戳>.usl`（面板可改目录），元信息头 2-3 行
  （recorded/scene/viewport/module/frames，键值格式为将来 # 指令预留）。

### 设置（面板 Settings 折叠区，EditorPrefs）

边界：**可调的是归纳口味与输出行为；执行帧语义/严重度/坐标约定是契约不可调。**
Generalization：Click max drift（10px）/ Tap-hold threshold（300ms）/ Wait threshold（200ms）/
Wait unit（ms|帧）；Capture：Record mouse moves（默认关）/ Move settle（400ms）；
Output：Directory / After stop（Reveal|Open|None）；Execution defaults：Default backend。

### 已知限制

- Ctrl+V 粘贴不产生按键事件，type 漏粘贴文本（将来项：字段文本差值补 type）
- `--raw` 保真模式（毫秒级精确 waits）后置
- dblclick 录成两个 click（uGUI clickCount 语义，后置观察）
- 同帧超快按压可能被轮询合并（同帧 down+up 本就是应避免的变异输入）
