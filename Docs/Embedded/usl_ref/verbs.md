## 动词全表

| 动词 | 形态 | 帧语义 |
|------|------|--------|
| move | `move <目标>` | 瞬移指针+hover 分发，1 帧 |
| click | `click [left\\|right\\|middle] <目标>` | down → 1 帧 → up，跨 2 帧 |
| key | `key down\\|up <键名>` | 各 1 帧（**P2**：需注入后端） |
| tap | `tap <键名>` | 跨 2 帧（**P2**） |
| type | `type [@<目标>] "文本"` | 每字符分帧（**P2**） |
| drag | `drag <目标> -> <目标> [over Nf]` | down → 插值移动（默认 10 帧）→ up |
| hold | `hold <键名> <时长>` | down → 时长 → up（**P2**） |
| scroll | `scroll [目标] ±N` | 滚轮 N 刻度（正=向上）；目标缺省=当前指针处，1 帧 |
| wait | `wait <时长>` | 30f=帧 / 500ms / 2s |
| wait-until-active | `wait-until-active <路径> [timeout 5s]` | 逐帧轮询激活态 |
| wait-until-log | `wait-until-log "过滤词" [timeout 3s]` | 轮询日志 |
| wait-until-true | `wait-until-true "UCMD bool 表达式" [timeout 5s]` | 轮询任意 UCMD bool 谓词；表达式必须引号（含 > < ( ) 等词法外 token）；严格 bool 无真值判断；求值失败按 step_failed（带 execute_script 验证补救）≠ 假 |
| log | `log "消息" [info\|warning\|error]` | 时间线锚点，get_logs 可见（带 [USL] 前缀）——标记关键阶段/自证进度 |
| pause_editor | `pause_editor [true\|false]` | 播放态冻结/恢复编辑器（默认 true）。冻结的是 player loop——时间线本身也停（泵就是它），外部恢复后续跑；编辑循环不受影响，execute_script 照常可用（编排屏障）。超时时钟走墙钟：计划长暂停要开大 timeout_sec |
| stop_play | `stop_play` | 退出 Play 模式；提交中的脚本随后按 aborted 收尾（生命周期绑定 Play 会话，§13——设计行为不是失败） |
| screenshot | `screenshot ["路径.png"]` | 截 Game 视图（路径可选，相对工程根；**必须引号**——裸词不含 `.`）。异步帧末落盘：后接 `wait 10f` 再读文件。语义与 capture_screenshot 工具一致 |
| profiler_record | `profiler_record ["文件.data"]` | 开始性能录制；带路径=Profiler 会话文件（.data），缺省=内存缓冲。与 profiler_stop 配对 |
| profiler_stop | `profiler_stop` | 停止性能录制 |

**动作动词**（log/pause_editor/stop_play/screenshot/profiler_*）无射线/目标语义：
`'!'` 修饰符无意义会被校验层拒绝；`'?'` 可容忍 editor-only 不可用（Player 构建无编辑器宿主时失败收口）。
| repeat | `repeat N <单动词>` 或 `repeat N { … }` | 固定次数、无条件退出 |

键名 = Unity KeyCode 枚举名（不带前缀）：`key down LeftControl`、`tap Space`、`hold W`。
时长必须带单位（f/ms/s）；`wait 5` 是语法错误。
