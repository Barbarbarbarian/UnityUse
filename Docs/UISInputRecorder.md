# UIS Input Recorder 使用指南

把编辑器里的实时操作录成 `.uis` 脚本——record→replay 闭环的"生成"半边。录出的文件就是
[UIS 输入脚本](UISInputScript.md)，用 `input_script` 回放即可（CLI 名；MCP 工具名 `run_input_script`）；语法与执行语义见该规范
（录制器的实现记录在其 §17），本文只讲操作。

![Input Recorder 面板](../UnityUsePackage/Docs/InputRecorder.png)

> **前提**：宿主工程需安装 Input System 包（注入后端依赖它）。legacy Input Manager 工程在
> 启动录制时会得到明确的能力错误，显示在面板状态头，不会静默失败。

## 两个入口

| 入口 | 形态 |
|---|---|
| 面板 | `Tools → NovaUnityUse → Input Recorder`（本文主线） |
| 热键 | `Ctrl+Alt+R`（ShortcutManager 注册项 `NovaUnityUse/Toggle Input Recording`；改键后捕获过滤自动跟随实际绑定） |

入口共享同一个录制器单例，同一时刻至多一场录制。（2026-10 起 CLI/MCP 的 record_input 已移除——录制由人发起；
agent 拾取录制产物：`get_logs --filter "input_record finished"` 拿路径后直接读文件。）

## 面板速览（对照截图）

- **状态头**：录制中显示 `● RECORDING mm:ss · N actions`；启动失败原因也显示在这里。
- **Enter Play Mode & Record**：组合宏——先进入 Play 模式，进入后自动开始录制。"先录制"的
  意图经 SessionState 跨域重载存活，不要求面板保持打开。
- **Pause Recording ⇄ Resume**：可逆暂停。暂停间隔不计入录制（净捕获时钟），回放时间线天然拼接。
- **Stop Recording & Save**：原子保存并结束录制。
- **Discard**：结束且不保存。
- **Output**：输出路径预览，默认 `<project>/InputRecordings/recorded_<timestamp>.uis`，目录可在 Settings 修改。
- **Replay**：就地回放测试（见下节）。
- **Live feed**：实时动作流，每归纳出一个动作追加一行（如 `scroll "UISPlaygroundUI/MainPanel/Scroll View/Viewport" -4`）。
- **Settings 折叠区**：归纳口味与输出行为（见下表）；**Customize Hotkey…** 跳转 Shortcuts 窗口改键。

## Replay（面板内回放测试）

录制完不用切 CLI——面板 **Replay** 区直接验证产物：

- **文件选择**：下拉列出输出目录的全部 `.uis`（新→旧），当前选择置顶；**Browse…** 可选任意路径，**Open** 用系统默认程序打开脚本。
- **Replay Input**：立即提交回放（编辑态或播放态均可；与 CLI `input_script` 同一条命令路径——解析错误一次性全报、后端 auto 选择、模块兼容守卫告警都在面板里呈现）。**进 Play 后头 1 秒内点击会自动延迟到暖机窗口外提交**（输入模块尚未处理首个输入更新时立即提交会丢首击）。
- **Enter Play Mode & Replay Input**：组合宏（与 Play & Record 同款）——先进 Play，暖机窗口外自动提交回放；意图经 SessionState 跨域重载存活，不要求面板保持打开。**推荐入口**：场景从磁盘态进 Play 与录制语境一致，自带暖机保护。
- **运行态**：`▶ RUNNING line N/M · 秒数 · events · backend` 实时刷新；终态显示 completed/failed 与失败行明细；运行中可 **Abort**。

**录制与回放互斥**（双向）：录制中 Replay 禁用（合成输入写的就是捕获层采样的设备状态，会被录进去），回放中 Record 禁用（含热键路径，会拒绝并提示）。编辑器面板/菜单本身的交互不会进录制——编辑器输入路由只在 Game 视图聚焦时喂设备状态。

## 典型工作流

1. 打开 `Tools → NovaUnityUse → Input Recorder`，点 **Enter Play Mode & Record**（已在 Play 中可直接开始，或用热键）。
2. 像玩家一样操作：点击、拖拽、滚轮、键盘输入。
3. 点 **Stop Recording & Save** 保存；录制中直接退出 Play 也会自动保存，并在脚本尾部注明。
4. 产物是带 2-3 行元信息头（recorded/scene/viewport/module/frames）的 `.uis` 脚本。
   **After stop** 设为 Reveal/Open 可直接定位或打开文件——交给人微调，或直接在面板
   **Replay** 区回放验证；agent 侧用 `input_script` 批量重复，形成"人演示一次 →
   验证一次 → agent 重复 N 次"的闭环。

## 泛化规则（录到的输入如何变成脚本）

捕获是每帧对设备全量状态的轮询（与回放的帧语义同构），由流式归纳器实时合成动作：

- **click / drag**：按下→抬起的位移小于阈值记 click（目标取按下时刻的射线顶部路径），否则记 drag。
- **tap / hold**：按压时长分档。
- **type**：焦点输入框内累积——Shift 判大写、Backspace 删尾、Enter 作为提交（flush + tap）；
  打字会话中的键不会漏成独立 tap。
- **scroll**：连续帧滚轮合并为 ±N 格。
- **组合键**：按住不放的修饰键在其他动作前后以 `key down…key up` 配对呈现。
- **wait**：动作间隙超过阈值才生成；暂停间隔天然扣除。
- **move**：默认不录，可开（见下表）。

可调的只是归纳口味与输出行为；执行帧语义、严重度、坐标约定是契约，不作为设置暴露。

## 设置

| 分组 | 项（默认值） |
|---|---|
| Generalization | Click max drift（10px）· Tap-hold threshold（300ms）· Wait threshold（200ms）· Wait unit（ms 或 帧） |
| Capture | Record mouse moves（默认关）· Move settle（400ms） |
| Output | Directory（`<project>/InputRecordings`）· After stop（Reveal / Open / None） |
| Execution | Default backend |

## 已知限制

- Ctrl+V 粘贴不产生按键事件，粘贴文本不会进入 type（计划项：按字段文本差值补齐）。
- dblclick 录成两个 click（uGUI clickCount 语义，观察项）。
- 同帧内的按下+抬起可能被轮询合并——同帧 down+up 本就是应当避免的变异输入。
- `--raw` 保真模式（毫秒级精确 wait）暂未实现。
