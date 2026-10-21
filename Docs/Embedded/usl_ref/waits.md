## 等待原语

| 形式 | 语义 |
|------|------|
| `wait 30f` / `wait 500ms` / `wait 2s` | 空转等待（帧按 60fps 折算） |
| `wait-until-active Canvas/ResultPanel [timeout 5s]` | 逐帧轮询物体出现（激活） |
| `wait-until-log "saved" [timeout 3s]` | 轮询 Unity 日志包含过滤词（脚本开始之后的日志） |
| `wait-until-true "GameObject.Find(\"A\") != null" timeout 5s` | 轮询任意 UCMD bool 表达式（严格 bool、无真值判断；求值错按 step_failed 带 execute_script 验证补救——与"假"严格区分） |

超时默认失败（finished_reason=wait_failed）；`?` 后缀降级为容忍继续：
`wait-until-active? @Boss 3s` = 最多等 3 秒，没出现就跳过。
