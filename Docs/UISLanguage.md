# UIS 语言参考（Agent 向）

> UIS（Unity Input Script）是时间线式输入编排脚本：一行一个动作，`//` 注释，唯一块构造是 `repeat`。**无变量、无表达式、无 if**——自适应逻辑属于 agent 编排循环（脚本是确定性的输入时间线，不是程序）。
> 运行：`UnityUse input_script <file.uis>`（MCP 工具同名 `run_input_script`）；状态 `input_status`；中止 `input_abort`。
> 设计原理与决策记录见仓库 `Docs/UISInputScript.md`；MCP 环境可用 `uis_ref()` 工具获得同等速览。

## 动词全表

| 动词 | 形态 | 帧语义 |
|------|------|--------|
| move | `move <目标>` | 瞬移指针+hover 分发，1 帧 |
| click | `click [left\|right\|middle] <目标>` | down → 1 帧 → up，跨 2 帧 |
| key | `key down\|up <键名>` | 各 1 帧（需注入后端） |
| tap | `tap <键名>` | 跨 2 帧（需注入后端） |
| type | `type [@<目标>] "文本"` | 每字符分帧（需注入后端） |
| drag | `drag <目标> -> <目标> [over Nf]` | down → 插值移动（默认 10 帧）→ up |
| hold | `hold <键名> <时长>` | down → 时长 → up（需注入后端） |
| scroll | `scroll [目标] ±N` | 滚轮 N 刻度（正=向上）；目标缺省=当前指针处，1 帧 |
| wait | `wait <时长>` | 30f=帧 / 500ms / 2s |
| wait-until-active | `wait-until-active <路径> [timeout 5s]` | 逐帧轮询激活态 |
| wait-until-log | `wait-until-log "过滤词" [timeout 3s]` | 轮询日志 |
| repeat | `repeat N <单动词>` 或 `repeat N { … }` | 固定次数、无条件退出 |

键名 = Unity KeyCode 枚举名（不带前缀）：`key down LeftControl`、`tap Space`、`hold W`。
时长必须带单位（f/ms/s）；`wait 5` 是语法错误。

## 目标语法与坐标系

坐标系**唯一**：屏幕像素，左下原点，y 向上。无归一化、无百分比、无左上原点翻转。

| 写法 | 含义 |
|------|------|
| `Canvas/Panel/OKBtn` | 路径（默认形态，无需前缀；点击其屏幕中心） |
| `OKBtn` | 单段路径 |
| `scene:MainScene/Canvas/Btn` | 场景限定（多场景同名根消歧；DDOL 管理器用 `scene:DontDestroyOnLoad/...`） |
| `@Canvas/HUD/StartBtn` | @ 是显式糖，同路径 |
| `@Canvas/HUD/StartBtn +0,-40` | 元素中心 + 像素偏移（上 40px） |
| `"Scroll View/Content/SlotA"` | 引号路径：名字含空格/特殊字符（list_hierarchy 复制即用） |
| `960,540` | 裸屏幕坐标（点击依赖射线，编辑模式不可用——用路径） |

**路径寻址与 get_object/list_hierarchy/find_objects 同一语义**（统一走 SceneAddress）：get_object 返回的 path 可直接复制使用；交互动词要求目标 activeInHierarchy（错误区分"未找到"与"找到但未激活"——后者提示 wait-until-active）。

**定位优先级**：路径/@path → get_object 的 `screen_rect` → 带标注截图（最后手段）。CanvasScaler/相机换算只在 Unity 侧发生——**永远不要自己换算 UI 局部坐标**。UI 物体=世界四角投影 rect；3D 物体=Collider/bounds 八角投影外接 rect（部分出角只给中心 + note）；层级组=聚合后代 Renderer bounds 投影（上限 500 个，超限 note 披露）。screen_pos/screen_rect/screen_size/screen_camera/screen_geometry_note 在 --json 与文本输出中均有（文本输出末尾 Screen 段）。

## 帧语义

默认时序原则：**贴近物理真实**——复现正常输入分布，不产生变异输入。

- 行与行之间隐式隔 1 帧：这是"上一行的结果对下一行可见"的构造性保证（Canvas 布局重建在帧末——click → 新 UI 出现 → click 新 UI 天然隔帧）
- `click`/`tap`：down、up 分帧（同帧 down+up 是轮询代码看不到的变异状态，不产生）
- `type`：每字符分帧；`hold W 30f`：显式时长；`wait` 叠加在隐式隔帧之上
- 吞吐：1-2 帧/行 ≈ 每秒 30-60 动作，已是超人速度
- 编辑模式"帧" = `EditorApplication.update` tick；播放态 = player loop

## 等待原语

| 形式 | 语义 |
|------|------|
| `wait 30f` / `wait 500ms` / `wait 2s` | 空转等待（帧按 60fps 折算） |
| `wait-until-active Canvas/ResultPanel [timeout 5s]` | 逐帧轮询物体出现（激活） |
| `wait-until-log "saved" [timeout 3s]` | 轮询 Unity 日志包含过滤词（脚本开始之后的日志） |

超时默认失败（`finished_reason=wait_failed`）；`?` 后缀降级为容忍继续：`wait-until-active? @Boss 3s` = 最多等 3 秒，没出现就跳过。

## 错误四要素与严重度

中间步骤失败（目标不存在、`!` 遮挡、wait 超时）**默认早停**：世界冻结在因果链断裂处（配 `pause_on_finish`），后续行不执行——在错误前提下继续点击可能破坏状态。

错误报告四要素（`input_status` 的 `error`）：
1. **位置**：行号 + 动词 + 出错参数
2. **原因**：`target_not_found` / `occluded` / `wait_timeout` / `module_not_tracking` ...
3. **上下文救济**：路径失败列出父节点实际子物体（修正往往就在错误里）
4. **补救指向**：该调 `find_objects` 还是加 `?`

严重度修饰符：默认居中（失败早停、遮挡告警）；`?` 降档（失败降级为警告继续）；`!` 升档（遮挡也失败——"必须点中"的物理含义）。解析错误一次性全报，脚本不启动。

**遮挡目标（dispatch 捷径语义）**：默认严重度下 dispatch 后端仍会触发被遮挡的目标（捷径定位），但警告明确告知"真实用户的输入到不了它"；完成 marker 携带 `warnings=N`。要物理真实：加 `!`，或用 injected 后端（事件按射线落点分发）。隐藏（inactive）目标两后端都直接失败。

**`module_not_tracking`（injected 后端，播放态）**：脚本没问题，但输入模块没在跟踪合成鼠标（典型诱因：Play 中途换场景、进 Play 头一两秒的模块暖机、设备重绑定）。**修复：退出再进一次 Play，重新提交脚本**——见到它说明系统拦下了"假成功"，不要原样重试。

## 后端能力

| 后端 | 动词 | 状态 |
|------|------|------|
| dispatch（ExecuteEvents） | click / drag / move / wait* / repeat | ✅ 恒可用 |
| injected（Input System 虚拟设备） | 全部（含 key / tap / hold / type） | ✅ 工程含 Input System 包时可用 |

后端选择：`--backend=auto`（默认，启发式：脚本含键盘动词→injected；否则按 EventSystem 输入模块判断）/ `dispatch` / `injected`。能力探测：`input_status` 的 `input_backends` 字段。

- injected 覆盖：轮询 `Mouse.current`/`Keyboard.current` 的游戏逻辑 + `InputSystemUIInputModule` 驱动的 uGUI；uGUI 文本落框（type）需要该模块带配置（标准 Input System 工程已具备），legacy `StandaloneInputModule` 工程只见设备状态不见 UI 事件——用 click（dispatch）或 `fill_inputfield` 替代
- 运行期间与真实物理设备并存（不同 device），建议测试会话独占
- 输入录制由人经 Input Recorder 面板 / `Ctrl+Alt+R` 发起（无 agent 入口）；录制产物路径经 `get_logs --filter "input_record finished"` 获取

## 示例

可运行示例随包位于 `Packages/<包名>/Samples~/*.uis`；演练场：执行 `input_playground` addon（`list_addons` 可见）。

```uis
// 登录流程（type 需 injected 后端；纯 click 流程任何后端可跑）
click UisPlayground/MainPanel/OpenDialogBtn
wait-until-active UisPlayground/MainPanel/DialogPanel timeout 5s
click UisPlayground/MainPanel/DialogPanel/ConfirmBtn
```

```uis
// 批量关弹窗（可选步骤用 ?）+ 主操作
click? @Canvas/Popup1
click? @Canvas/Popup2
click   @Canvas/MainHUD
```

```uis
// 背包整理：拖拽 + 循环
drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f
repeat 4 {
    click @Canvas/HUD/SortBtn
    wait 8f
}
```

```uis
// 等结果并严格确认（遮挡/未出现即失败）
wait-until-log "level complete" timeout 30s
click! @Canvas/Result/NextBtn
```
