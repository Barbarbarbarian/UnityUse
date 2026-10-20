# UIS 输入脚本速览

UIS（Unity Input Script）是时间线式输入模拟脚本：一行一个动作，`//` 注释，唯一块构造是 `repeat`——**无变量、无表达式、无 if**，自适应逻辑属于 agent 编排循环。本速览为各章节的导读，**章节全文经 `uis_ref(section)` 获取**；设计原理与决策记录见仓库 `Docs/UISInputScript.md`。

| section | 内容 | 何时读 |
|---------|------|--------|
| `verbs` | 动词全表（move/click/key/tap/type/drag/hold/scroll/wait*/repeat）与帧语义 | 写任何脚本前先读 |
| `targeting` | 目标语法（路径/@偏移/scene: 限定/裸坐标）与坐标系约定 | 定位目标失败时 |
| `timing` | 帧语义与时序原则（行间隔帧、click 跨 2 帧） | 时序行为不符预期时 |
| `waits` | wait / wait-until-active / wait-until-log | 等待超时或轮询类问题时 |
| `errors` | 错误四要素、`?`/`!` 严重度、遮挡语义、module_not_tracking | 脚本失败后的第一站 |
| `backends` | dispatch / injected 后端能力与选择 | 键盘类动词不可用 / Input System 相关问题时 |
| `examples` | 完整可运行示例（绑定演练场靶标） | 需要可照抄骨架时 |
