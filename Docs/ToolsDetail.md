# 工具深度细节（Tools Detail）

> SKILL.md 只保留各工具的速查与主干工作流；模式选择、后端机制、诊断元数据等**按需细节**集中在本页。
> 命令速查回 SKILL.md；语言语法见 [ScriptLanguage.md](ScriptLanguage.md)。

## click_ui —— uGUI 点击的机制与模式

```bash
UnityUse click_ui "Canvas/Panel/OKButton"          # 按路径
UnityUse click_ui --pos=960,540                    # 按屏幕坐标
UnityUse click_ui "Canvas/Item" --button=right     # 右键
UnityUse click_ui "Canvas/OKButton" --require-hit  # 严格模式：被遮挡即失败
```

**dispatch 后端机制**：计算目标屏幕中心 → `EventSystem` 射线验证（结果报 `raycast_top` / `blocked`）→ `ExecuteEvents` 分发 PointerEnter/Down/Up/Click。它走**事件处理链与射线遮挡**，但不经过输入模块、不驱动轮询 `Input.mousePosition` 的游戏逻辑——那需要注入后端（见下节 UIS）。

**Edit mode**：事件分发可用；射线验证跳过（Canvas 布局/射线只在 Play mode 运行），结果报 `raycast_validation: "skipped: ..."`。`--require-hit` 在验证不可用时失败关闭。

**验证闭环**：click → **另一条命令** get_object 断言（`Destroy` 帧末生效，见 [KnownGotchas.md](KnownGotchas.md) B3）：

```bash
UnityUse click_ui "Canvas/POI/ButtonPrototype(Clone)"
UnityUse get_object "Canvas/DetailPanel" --props=active
```

## UIS 输入脚本（input_script）—— 需要真实输入路径时

`click_ui` 覆盖不到的场景（键盘、按住拖拽的时序、文本逐字输入、滚轮），用 UIS 时间线脚本：

```bash
UnityUse input_script <file> [--code=<src>] [--timeout=N] [--wait] [--no-pause] [--delete-on-success] [--backend=auto|dispatch|injected]
UnityUse input_status     # 状态/错误四要素
UnityUse input_abort      # 中止并释放按住的输入
```

- 12 个动词：`move/click/key/tap/type/drag/hold/scroll/wait/wait-until-active/wait-until-log/repeat`；**语法速览与完整语言参考：[references/UISLanguage.md](UISLanguage.md)**（MCP 环境等价工具为 `uis_ref()`）。
- **backend 选择**：`auto`（默认，按脚本动词与输入模块启发式）；`dispatch` 恒可用（ExecuteEvents）；`injected` 走 Input System 虚拟设备（需要工程装 Input System；轮询 `Mouse.current` 的游戏逻辑只有它能覆盖）。
- **CLI flags**：`--wait` 阻塞到终态（短脚本推荐）；`--timeout=N` 调用级超时（默认 60，上限 3600）；`--no-pause` 跑完不暂停编辑器——`pause_on_finish` 默认 **true**（播放态跑完暂停，回合制断言；下个脚本提交时自动恢复），无正向 `--pause-on-finish` 开关；`--delete-on-success` 成功后删脚本；`--backend=` 覆盖后端启发式
- Play 模式进出会杀死运行中的脚本（域重载），状态以 `input_status` 的 `finished_reason: domain_reload` 呈现。

## capture_screenshot —— 帧新鲜度与诊断元数据

`--view=game` 捕获的是**下一渲染帧**，而帧泵可能停着：

- **暂停态**（`EditorApplication.isPaused`）：本版本 Game 视图不重渲染——服务会**自动先解除暂停**、落盘后恢复（响应 `unpaused: true` 披露；模拟时间约前进一帧，对精确仿真时间的验证有影响）。
- **失焦态**：服务持续强制重绘等待新帧；5 秒无帧报**超时错误**并附完整诊断（`isPaused`/`editorFocused`/`runInBackground`/`gameViewOpen`），而不是静默回陈旧帧。此时聚焦编辑器与 Game 视图后重试。
- **陈旧捕获判别**：响应带 `frame_before`，完成日志带 `[UnityUse] capture frame=<N> paused=<bool> file=<path>` 与 `frame_before/frame_after`——**改了可见状态但帧号没动**即为陈旧（注意 `Time.renderedFrameCount` 在完全空闲的编辑器可能不走，等值只在"本应渲染"时才是红灯）。
- grounding 附加：`--grid=100`（坐标网格）与 `--at=x,y`（十字线）便于视觉验证坐标（仅 game 视图）。

状态验证优先读回而非截图：见 [VerificationPatterns.md](VerificationPatterns.md) 模式 3。

## profile_analyze —— Profiler 帧分析

```bash
UnityUse profile_analyze --frames=30 [--top=10] [--dump=PATH]
```

- 只读分析**已录制**的 Profiler 数据（不控制采集）：先在 Profiler 窗口或脚本里开启录制拿到帧，再分析；
- 输出最差帧归因、self 时间榜、GC 榜；`--dump` 落盘文本报告（项目根内路径）；
- 自动化采集可用 UCMD 触发规则（`Schedule` builtin）配合 Profiler 录制开关。

## execute_code —— 内联执行的选择时机

- 1-3 行一次性探针/验证 → `execute_code`（`--code` 单行无引号 / `--code-b64` 多行 / `execute_stdin` 管道），失败转储在 `Temp/last_error_code.ucmd`；
- 可复用构建逻辑 → `.ucmd` 文件 + `execute_script`（细节与转义规避见 SKILL.md Workflow）；
- 失败转储改法：只编辑 `last_error_code.ucmd` 中出错的部分，用 `execute_script Temp/last_error_code.ucmd` 重跑，避免整段重发。
