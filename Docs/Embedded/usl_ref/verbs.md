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
| repeat | `repeat N <单动词>` 或 `repeat N { … }` | 固定次数、无条件退出 |

键名 = Unity KeyCode 枚举名（不带前缀）：`key down LeftControl`、`tap Space`、`hold W`。
时长必须带单位（f/ms/s）；`wait 5` 是语法错误。
