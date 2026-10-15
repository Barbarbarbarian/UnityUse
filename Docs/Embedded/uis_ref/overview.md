# UIS 输入脚本速览（机械生成）

各章节全文经 `uis_ref(section)` 获取；本速览为章节首段的自动拼接。

| section | 预览 |
|---|---|
| `backends` | \| 后端 \| 动词 \| 状态 \| \|------\|------\|------\| \| dispatch（ExecuteEvents） \| click / drag / move / wait* / repeat \| ✅ 恒可用 \| \| injected（Input System 虚拟设备） \| 全部（含 key / tap / hold / type） \| ✅ 工程含 … |
| `errors` | 中间步骤失败（目标不存在、`!` 遮挡、wait 超时）**默认早停**：世界冻结在因果链断裂处 （配 pause_on_finish），后续行不执行——在错误前提下继续点击可能破坏状态。 |
| `examples` | 可运行的示例脚本随包位于 `Packages/<包名>/Samples~/UIS/*.uis`（可直接 `run_input_script(script_path: ...)` 试跑）， 构建演练场：执行 `input_playground` addon（list_addons 可见）。 |
| `targeting` | 坐标系**唯一**：屏幕像素，左下原点，y 向上。无归一化、无百分比、无左上原点翻转。 |
| `timing` | 默认时序原则：**贴近物理真实**——复现被测游戏的正常输入分布，不产生变异输入。 |
| `verbs` | \| 动词 \| 形态 \| 帧语义 \| \|------\|------\|--------\| \| move \| `move <目标>` \| 瞬移指针+hover 分发，1 帧 \| \| click \| `click [left\\\|right\\\|middle] <目标>` \| down → 1 帧 → up，跨 2 帧 \| \| key \| `key down\\\|… |
| `waits` | \| 形式 \| 语义 \| \|------\|------\| \| `wait 30f` / `wait 500ms` / `wait 2s` \| 空转等待（帧按 60fps 折算） \| \| `wait-until-active Canvas/ResultPanel [timeout 5s]` \| 逐帧轮询物体出现（激活） \| \| `wait-until-log "saved" … |

