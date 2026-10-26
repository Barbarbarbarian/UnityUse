# USL 语言参考

## 脚本形态（词法）

- **一行一动词**；`//` 行注释（词法层唯一注释形式）；唯一块构造是 `repeat N { … }`——**无变量、无控制流**（自适应逻辑属于 agent 编排循环）
- 时长必须带单位：`30f`（帧，按 60fps 折算）/ `500ms` / `2s`——`wait 5` 是语法错误
- 含空格/特殊字符的路径、含词法外 token（`> < ( )`）的表达式**必须加引号**（`screenshot "路径.png"`、`wait-until-true "…"`）
- 动词分两族：**输入动词**（click/drag/type 等物理输入模拟，受物理忠实契约约束）与**动作动词**（log/pause_editor/stop_play/screenshot/profiler 等世界与编辑器操作，无射线/目标语义）

## 动词全表

| 动词 | 形态 | 帧语义 |
|------|------|--------|
| move | `move <目标>` | 瞬移指针+hover 分发，1 帧 |
| click | `click [left\|right\|middle] <目标>` | down → 1 帧 → up，跨 2 帧 |
| key | `key down\|up <键名>` | 各 1 帧（**P2**：需注入后端） |
| tap | `tap <键名>` | 跨 2 帧（**P2**） |
| type | `type [@<目标>] "文本"` | 每字符分帧（**P2**） |
| drag | `drag <目标> -> <目标> [over Nf]` | down → 插值移动（默认 10 帧）→ up |
| hold | `hold <键名> <时长>` | down → 时长 → up（**P2**） |
| scroll | `scroll [目标] ±N` | 滚轮 N 刻度（正=向上）；目标缺省=当前指针处，1 帧 |
| wait | `wait <时长>` | 30f=帧 / 500ms / 2s |
| wait-until-active | `wait-until-active <路径> [timeout 5s]` | 逐帧轮询激活态 |
| wait-until-log | `wait-until-log "过滤词" [timeout 5s]` | 轮询脚本开始后的日志（不含驱动自身的步骤回显行） |
| wait-until-true | `wait-until-true "UCMD bool 表达式" [timeout 5s]` | 轮询任意 UCMD bool 谓词；表达式必须引号（含 > < ( ) 等词法外 token）；严格 bool 无真值判断；求值失败按 step_failed（带 execute_script 验证补救）≠ 假 |
| log | `log "消息" [info\|warning\|error]` | 时间线锚点，get_logs 可见（带 [USL] 前缀）——标记关键阶段/自证进度 |
| pause_editor | `pause_editor [true\|false]` | 播放态冻结/恢复编辑器（默认 true）。冻结的是 player loop——时间线本身也停（泵就是它），外部恢复后续跑；编辑循环不受影响，execute_script 照常可用（编排屏障）。超时时钟走墙钟：计划长暂停要开大 timeout_sec |
| stop_play | `stop_play` | 退出 Play 模式；提交中的脚本随后按 aborted 收尾（生命周期绑定 Play 会话，§13——设计行为不是失败） |
| screenshot | `screenshot ["路径.png"]` | 截 Game 视图（路径可选，相对工程根；**必须引号**——裸词不含 `.`）。异步帧末落盘：后接 `wait 10f` 再读文件。语义与 capture_screenshot 工具一致 |
| profiler_record | `profiler_record ["文件.data"]` | 开始性能录制；带路径=Profiler 会话文件（.data），缺省=内存缓冲。与 profiler_stop 配对 |
| profiler_stop | `profiler_stop` | 停止性能录制 |
| repeat | `repeat N <单动词>` 或 `repeat N { … }` | 固定次数、无条件退出 |

键名 = Unity KeyCode 枚举名（不带前缀）：`key down LeftControl`、`tap Space`、`hold W`。

**动作动词**（log/pause_editor/stop_play/screenshot/profiler_*）无射线/目标语义：
`'!'` 修饰符无意义会被校验层拒绝；`'?'` 可容忍 editor-only 不可用（Player 构建无编辑器宿主时失败收口）。

## 目标语法与坐标系

坐标系**唯一**：渲染画面像素（编辑器=Game 视图尺寸、Player=游戏窗口分辨率，`Screen.width×height`——**不是物理显示器分辨率**），左下原点，y 向上。无归一化、无百分比、无左上原点翻转。

| 写法 | 含义 |
|------|------|
| `Canvas/Panel/OKBtn` | 路径（默认形态，无需前缀；点击其屏幕中心） |
| `OKBtn` | 单段路径 |
| `scene:MainScene/Canvas/Btn` | 场景限定（多场景同名根消歧；DDOL 管理器用 `scene:DontDestroyOnLoad/...`） |
| `@Canvas/HUD/StartBtn` | @ 是显式糖，同路径 |
| `@Canvas/HUD/StartBtn +0,-40` | 元素中心 + 像素偏移（上 40px） |
| `"Scroll View/Content/SlotA"` | 引号路径：名字含空格/特殊字符（list_hierarchy 复制即用） |
| `960,540` | 裸屏幕坐标（**编辑模式两后端都不能真实落地**：dispatch 显式失败——射线不可用；injected 报 completed 但输入模块不处理，静默空打。输入动词要真实命中 → 进 Play。定位一律优先用路径） |

**路径寻址与其他场景命令（get_object/list_hierarchy/find_objects）同一语义**：
统一走 SceneAddress——get_object 返回的 path（带前导斜杠）可直接复制使用；
多场景同名根按加载顺序取第一个（需要消歧时用 scene: 前缀）。交互动词要求目标
activeInHierarchy（错误区分"未找到"与"找到但未激活"——后者提示 wait-until-active），
且**可被射线命中**（2026-10 起）：屏幕外、或被 ScrollRect viewport mask 裁掉的目标
（射线落空/不在命中链）在 injected 后端下**默认显式失败**——合成输入没有任何
"警告后强制送达"手段，真实用户也物理点不到视口外的元素；报错自带指引（先 scroll
滚进视口再交互，`?` 可容忍跳过）。dispatch 后端保持捷径语义（警告并照发——
ExecuteEvents 直发不依赖射线）。遮挡（在命中链上、非顶层）两后端都只警告：
模块/直发把事件送到顶层，与真实用户点击落点一致。

**优先级**：路径/@path → get_object 的 screen_rect → 带标注截图（最后手段）。
CanvasScaler/相机换算链只在 Unity 侧发生——永远不要自己换算 UI 局部坐标。
3D 物体（有 Collider/Renderer）路径同样可用（bounds 投影，报告所用相机）。

## 帧语义

默认时序原则：**贴近物理真实**——复现被测游戏的正常输入分布，不产生变异输入。

- 行与行之间：隐式隔 1 帧。这是"上一行的结果对下一行可见"的构造性保证
  （Canvas 布局重建在帧末——click → 新 UI 出现 → click 新 UI 需要隔帧）。
- `click`/`tap`：down、up 分帧。同帧 down+up 会让轮询代码（GetKeyDown）看到
  低频未测试状态，不产生。
- `type`：每字符 down/up 分帧。
- `hold W 30f`：显式时长，覆盖隐式规则。
- `wait`：叠加在隐式隔帧之上。
- 吞吐：1-2 帧/行 ≈ 60fps 下每秒 30-60 动作，已是超人速度。
- 编辑模式："帧" = EditorApplication.update 的一个 tick；播放态 = player loop。

## 等待与超时

wait 族形态与帧语义见上方动词全表。超时默认失败（`finished_reason=wait_failed`）；
`?` 后缀降级为容忍继续：`wait-until-active? @Boss 3s` = 最多等 3 秒，没出现就跳过。

## 后端能力

| 后端 | 动词 | 状态 |
|------|------|------|
| dispatch（ExecuteEvents） | click / drag / move / wait* / repeat | ✅ 恒可用 |
| injected（Input System 虚拟设备） | 全部（含 key / tap / hold / type） | ✅ 工程含 Input System 包时可用 |

后端选择：`backend` 参数 auto（默认，启发式：脚本含键盘动词→injected；否则场景 EventSystem
用 InputSystemUIInputModule→injected、legacy 模块→dispatch）/ dispatch / injected。
能力探测：usl_status 的 `input_backends` 字段。

**编辑模式与 Play 模式的后端语义差异**：dispatch 直接 `ExecuteEvents` 分发，编辑模式即可真实落地
uGUI（但依赖射线验证的 `!` 例外——见错误语义节）。injected 只写虚拟设备状态，UI 事件由
InputSystemUIInputModule 处理产生，而模块的逐帧处理仅存在于 Play 模式——**编辑模式下 injected
动词报 completed 但不产生任何 UI 事件（静默空打）**。要让输入真实命中 UI，编辑模式用 dispatch
（或路径定位），跨帧输入序列/键盘族一律进 Play 跑。

injected 覆盖：轮询 Input 的游戏逻辑（Mouse.current / Keyboard.current 直读）+
InputSystemUIInputModule 驱动的 uGUI。注意：uGUI 文本落框（type）需要工程自身的
InputSystemUIInputModule 带配置（标准 Input System 工程已具备）；legacy
StandaloneInputModule 的工程只见设备状态、不见 UI 事件——用 click（dispatch）或
fill_inputfield 替代。运行期间与真实物理设备并存（不同 device），建议测试会话独占。
**播放态的虚拟设备是 Play 会话级共享的**（一个会话一对 Mouse/Keyboard，跨脚本复用；
脚本运行期真实鼠标/键盘被临时禁用、结束即恢复，退出 Play 拆除）——多脚本连续注入
不会出现设备绑定悬空。
输入录制（由人经 Input Recorder 面板 / Ctrl+Alt+R 热键发起，无 agent 入口）同样依赖
Input System（捕获层在条件程序集）；录制产物路径经 get_logs --filter "input_record finished" 获取（marker 携带 path=）。

## 错误语义

中间步骤失败（目标不存在、`!` 遮挡、wait 超时）**默认早停**：世界冻结在因果链断裂处
（配 pause_on_finish），后续行不执行——在错误前提下继续点击可能破坏状态。

错误报告四要素（usl_status 的 error）：
1. **位置**：行号 + 动词 + 出错参数
2. **原因**：target_not_found / occluded / **un_hittable**（injected 专属：目标在视口外/mask 外——scroll 进视口后重试）/ wait_timeout / **module_not_tracking** ...
3. **上下文救济**：路径失败列出父节点实际子物体（修正往往就在错误里）
4. **补救指向**：该调 find_objects 还是加 `?`

严重度修饰符（全动词统一）：默认居中（失败早停、遮挡告警）；`?` 降档（失败降级为警告继续）；
`!` 升档（遮挡也失败——"必须点中"的物理含义：真实点击只会落在射线顶）。**编辑模式射线/遮挡
不可验证——路径目标的 `!` 一律显式失败**（`raycast skipped: edit mode — occlusion unverifiable
here; manual play-mode behavior may differ`）——需要 `!` 的脚本要进 Play 跑。

解析错误一次性全报（含最近动词建议），脚本不启动。

**遮挡/不可见目标（dispatch 捷径语义，2026-10 强化通报）**：默认严重度下 dispatch 后端
仍会触发被遮挡/射线不可达的目标（捷径定位），但警告文案与 failures[] 会**明确告知
"真实用户的输入到不了它，人工操作行为可能不同"**，完成 marker 在有警告时携带
`warnings=N`。要物理真实：加 `!`（遮挡即失败），或用 injected 后端（事件按射线落点
分发，天然物理忠实）。隐藏（inactive）目标两后端都直接失败，不在捷径范围内。

**module_not_tracking（环境性显式失败，injected 后端播放态）**：脚本本身没问题，但
输入模块没有在跟踪合成鼠标（调度器完成 ≠ 游戏落地）。典型诱因：Play 中途换过场景、
进 Play 后头一两秒的模块暖机（历史版本的"每脚本新设备导致重绑定悬空"已由会话级
共享设备修复，不再是诱因）。**修复：退出再进一次 Play，重新提交脚本**
（一次干净重进即可）。click/drag/type 聚焦前与 scroll 分发前会自动检测并显式报错——
见到它说明系统替你拦下了"假成功"，照提示重进 Play 即可，不要原样重试。
