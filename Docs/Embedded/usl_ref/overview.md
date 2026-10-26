# USL 时序脚本速成

USL（Unity Sequence Language）是跨帧时序序列语言：一行一个动作，**无变量、无控制流**（自适应逻辑属于 agent 编排循环）。
动词分两族：
- **输入动词**（click/drag/type 等物理输入模拟，受物理忠实契约约束——被遮挡/隐藏目标会被通报或拒绝）
- **动作动词**（log/pause_editor/stop_play/screenshot/profiler 等世界与编辑器操作）。

运行：`UnityUse usl <file.usl> --wait`（或 MCP 工具 `run_usl`）。

**与 UCMD 的分界**：UCMD 管世界"是什么样"（同步单帧计算/操纵），USL 管"什么时候发生什么"（跨帧序列）。决策三分法：观察→工具（get_object 等）；操纵/计算→`execute_script`；时序→`run_usl`。

## 最小工作脚本

```usl
// 点击 → 等面板出现 → 点击确认（路径定位，无需坐标）
click Canvas/Panel/OpenBtn
wait-until-active Canvas/Panel/ConfirmBtn timeout 5s
click Canvas/Panel/ConfirmBtn
```

保存为 `.usl` 后 `usl <file> --wait` 执行；失败默认早停并给出四要素错误（见下）。

## 动词速查

| 动词 | 形态 | 说明 |
|------|------|------|
| click | `click [left\|right\|middle] <目标>` | down → 1 帧 → up |
| drag | `drag <目标> -> <目标> [over Nf]` | down → 插值移动（默认 10 帧）→ up |
| move | `move <目标>` | 瞬移指针 + hover 分发 |
| scroll | `scroll [目标] ±N` | 滚轮 N 刻度（正=向上） |
| type / key / tap / hold | `type [@<目标>] "文本"` 等 | 键盘族——**需 injected 后端** |
| wait | `wait <时长>` | 30f=帧 / 500ms / 2s（单位必须带） |
| wait-until-active | `wait-until-active <路径> [timeout 5s]` | 轮询物体激活 |
| wait-until-log | `wait-until-log "过滤词" [timeout 3s]` | 轮询日志 |
| wait-until-true | `wait-until-true "UCMD bool 表达式" [timeout 5s]` | 轮询任意谓词（严格 bool；求值错≠假） |
| log | `log "消息" [info\|warning\|error]` | 时间线上的 agent 可见锚点 |
| pause_editor | `pause_editor [true\|false]` | 播放态冻结/恢复（编排屏障） |
| stop_play | `stop_play` | 退出 Play（本脚本随后按设计 aborted 收尾） |
| screenshot | `screenshot ["路径.png"]` | 截 Game 视图（异步；后接 wait 10f） |
| profiler_record / profiler_stop | `profiler_record ["文件.data"]` … | 性能录制对（会话文件或内存缓冲） |
| repeat | `repeat N <动作>` 或 `repeat N { … }` | 固定次数循环 |

## 编排范式：USL 段 → pause 屏障 → UCMD 工具 → 观察 → 再驱动

```usl
click Canvas/Panel/OpenBtn          # 驱动到关键时刻
log "arrived — pausing for computation"
pause_editor true                    # 屏障：冻结世界(player loop 停,编辑循环仍活)
```

暂停后 `execute_script`(UCMD)照常可用——在冻结的确定性世界里计算/摆设/断言，
然后用 `play_mode` 或 execute_script 解除暂停提交下一段 USL(下一段的
ScriptStarting 会自动解除上段遗留暂停)。**长暂停要把 timeout_sec 开大**：
超时时钟走墙钟，暂停期间照计。

## 三条基本规则

1. **坐标是渲染画面像素**（编辑器=Game 视图尺寸、Player=游戏窗口分辨率，`Screen.width×height`——**不是物理显示器分辨率**），左下原点——但优先用路径定位，坐标是次要手段；CanvasScaler 换算在 Unity 侧发生，不要自己换算
2. **行与行隐式隔 1 帧**——上一行的结果对下一行可见（布局重建在帧末）
3. **失败默认早停**：行级加 `?` 容忍失败继续跑，加 `!` 严格要求命中（遮挡即失败）

## 后端与能力

- `--backend=auto`（默认）按脚本与场景输入模块自动选择；
- `--backend=dispatch`（ExecuteEvents）恒可用但不含键盘族；
- `--backend=injected`（Input System 虚拟设备）覆盖键盘族与轮询 Input 的游戏逻辑，需工程含 Input System 包。

能力探测见 `usl_status` 的 `input_backends` 字段。

## 失败了怎么办

- 错误四要素（行号/原因/上下文救济/补救指向）在 `usl_status` 的 `error` 字段——路径失败会列出父节点实际子物体
- **un_hittable**（injected 播放态）→ 目标在屏幕外或被 ScrollRect viewport 裁掉，真实用户也点不到；先 `scroll` 滚进视口再交互，`?` 可容忍跳过（dispatch 后端是捷径语义：警告并照发）
- `module_not_tracking`（injected 播放态）→ 退出再进一次 Play，重新提交脚本，不要原样重试
- 遮挡告警想变成硬失败 → `!` 严格模式

## 章节索引

| section | 内容 |
|---------|------|
| `reference` | 语言参考全集：词法形态、动词全表、目标语法、帧语义、等待与超时、后端、错误语义 |
| `examples` | 完整可运行示例（绑定演练场靶标） |
