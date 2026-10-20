# UIS 输入脚本速成

UIS（Unity Input Script）是时间线式输入模拟脚本：一行一个动作，`//` 注释，唯一块构造是 `repeat`——**无变量、无表达式、无 if**，自适应逻辑属于 agent 编排循环。运行：`UnityUse input_script <file.uis> --wait`（或 MCP 工具 `run_input_script`）。本页读完即可写出绝大多数 UI 自动化脚本；细节见文末章节索引。

## 最小工作脚本

```uis
// 点击 → 等面板出现 → 点击确认（路径定位，无需坐标）
click Canvas/Panel/OpenBtn
wait-until-active Canvas/Panel/ConfirmBtn timeout 5s
click Canvas/Panel/ConfirmBtn
```

保存为 `.uis` 后 `input_script <file> --wait` 执行；失败默认早停并给出四要素错误（见下）。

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
| repeat | `repeat N <动作>` 或 `repeat N { … }` | 固定次数循环 |

## 三条基本规则

1. **坐标是屏幕像素、左下原点**——但优先用路径定位，坐标是次要手段；CanvasScaler 换算在 Unity 侧发生，不要自己换算
2. **行与行隐式隔 1 帧**——上一行的结果对下一行可见（布局重建在帧末）
3. **失败默认早停**：行级加 `?` 容忍失败继续跑，加 `!` 严格要求命中（遮挡即失败）

## 后端与能力

`--backend=auto`（默认）按脚本与场景输入模块自动选择；`dispatch`（ExecuteEvents）恒可用但不含键盘族；`injected`（Input System 虚拟设备）覆盖键盘族与轮询 Input 的游戏逻辑，需工程含 Input System 包。能力探测见 `input_status` 的 `input_backends` 字段。

## 失败了怎么办

- 错误四要素（行号/原因/上下文救济/补救指向）在 `input_status` 的 `error` 字段——路径失败会列出父节点实际子物体
- `module_not_tracking`（injected 播放态）→ 退出再进一次 Play，重新提交脚本，不要原样重试
- 遮挡告警想变成硬失败 → `!` 严格模式

## 章节索引

| section | 内容 |
|---------|------|
| `verbs` | 动词全表与帧语义 |
| `targeting` | 目标语法（路径/@偏移/scene: 限定/裸坐标）与坐标系 |
| `timing` | 帧语义与时序原则 |
| `waits` | 等待原语与超时语义 |
| `errors` | 错误四要素、严重度修饰符、遮挡语义 |
| `backends` | dispatch / injected 能力矩阵与选择 |
| `examples` | 完整可运行示例（绑定演练场靶标） |
