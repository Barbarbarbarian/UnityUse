# NovaUnityUse 功能边界（Limitations）

> 本文档从**实际工作流视角**列出 NovaUnityUse 做不到、做不好或只能绕行的事，如实声明。
> 机制类边界（安全类目定界表、语言不支持清单、产品 Non-Goals）的权威版本在各自文档，
> 本文只在指针节索引、不重复。配套阅读：[用户手册](UserManual.md)、[C# 兼容性](CSharpCompatibility.md)、[UCMD 语言速成](Embedded/script_ref/overview.md)。

> **多数条目存在 C# 兜底路径**：写 C# 文件（公共静态方法）、`refresh_assets` 编译后经 `execute_code` 调用，具体实现由 agent 决定——可覆盖跨帧、等待、沙箱受限 API 类的限制；Frame Debugger 类管线内省与产品 Non-Goals 连 C# 也无法绕过。兜底代码是项目代码（**不受 UCMD 沙箱约束**），仅作兜底、注意安全、用后清理。

## 1. 图形与渲染调试：没有 Frame Debugger 类能力

- 无法逐 draw call 检查一帧——渲染顺序、谁在画什么、overdraw、pass 结构都不可见。"这个物体为什么没被画出来 / 为什么画了两次 / 被谁挡住了"没有打包诊断。
- 现有的排查手段只有：截图目测 + 脚本零散读取（Camera/Renderer/LOD 状态、`GeometryUtility` 视锥测试、`Renderer.isVisible`）——逐项验证，费轮次且不保证定位。
- 视觉断言只有**截图一条通道**（模型读图），没有结构化的布局查询——"这些按钮是否对齐/间距均匀"需要逐个 `get_object` 取 `screen_rect` 自行计算（批量布局查询 `get_ui_layout` 未实现）。

## 2. 性能分析：Profiler 集成只读且有限

- `profile_analyze` 只读编辑器 Profiler 缓冲，**不控制录制**——开始/停止/采集窗口由人在 Profiler 窗口操作。
- 输出是**聚合榜**（最热路径、self 耗时、GC 榜）——没有逐帧调用树下钻、没有 GPU 段分析、没有内存分配时间线。
- Profiler 开启本身会扭曲被测性能；跨帧的 FPS/帧时间采样缺失（`1f/Time.smoothDeltaTime` 只是单帧估计）——"现在多少帧"没有可靠的工具面答案。

## 3. 等待与后台任务：条件等待只能轮询

- UCMD 脚本在单个帧/tick 内同步跑完，不能跨帧；等待类调用（`Thread.Sleep` 等）被沙箱封禁（执行模型细节见 [script_ref](Embedded/script_ref/overview.md)）。
- "等光照烘焙完成""等某个条件成立"只能由 agent 反复轮询——每轮一次完整往返。
- 无法订阅运行时事件："Console 一出现 error 就抓现场快照"这类自动化目前不可表达。
- 长批处理脚本不受墙钟超时限制（由确定性限额兜底），可以一次跑完；但"发出去、完成时通知我"的机制不存在。

## 4. 测试：PlayMode 测试无法通过工具驱动

- `run_tests` 仅支持 EditMode 测试（TestRunnerApi 回调在域重载中丢失）——工程的 PlayMode 测试请走 headless 方式或手动执行。
- 依赖工程安装 Unity Test Framework（`com.unity.test-framework`）。

## 5. 构建与发布：没有构建工具面

- 打包（BuildPlayer）、构建设置管理、构建产物清单没有工具化。可用 `execute_script` 调用 `BuildPipeline.BuildPlayer` 变通（长构建可以完整跑完，客户端超时后可经 `await_log` 恢复结局），但没有结构化的构建设置、进度与产物面。

## 6. 多场景与多会话

- 所有命令在 Unity 主线程**串行排队**——多会话是交错执行（interleave），不是并行。
- 所有会话共享同一个 **active scene** 与**全局 Undo 栈**（A 会话可撤销 B 的编辑）；新建物体默认落 active scene。
- Play 模式转换影响所有会话（域重载波及全部连接）；多会话场景下进入 Play 应视为独占操作。
- 同一工程同时只能打开一个编辑器实例（Unity 工程锁定）；"参照 A 项目配置 B 项目"请开两个不同工程的编辑器。
- 没有场景状态 diff——"刚才那轮改动改了什么"需要前后各拉一次 `list_hierarchy` 自行比对。

## 7. Editor 与 Player 的差异

同一套工具面覆盖 Editor 与打包后的 Runtime Player，但存在结构性差异：

| 能力 | Editor | Runtime Player |
|------|--------|----------------|
| `refresh_assets` / `play_mode` / `scan_test` / `run_tests` / `find_references` / `profile_analyze` | ✓ | ✗（明确报错） |
| 截图 | Scene / Game 视图 | 仅 Game 视图（ScreenCapture，异步落盘） |
| 日志 | Console 全量 + 环形缓冲 | 环形缓冲（4000 条）；完整日志须读 Player.log |
| `list_addons` | ✓ | 通常为空（打包不含 .ucmd 源） |
| 交互命令（click_ui / fill / USL） | ✓ | ✓（USL 注入后端需 Input System） |

## 8. 平台与兼容性边界

- Unity 2021.3 或更高版本；Windows 深度验证，macOS 实测可用，Linux 为实验性支持。
- USL 注入后端需要工程安装 Input System 包；无头批处理（batchmode/-nographics）下无 UI 能力（无截图预览、无取消进度条，USL 明确拒绝）。
- 解释执行：性能目标是"比人工操作快、比 agent 轮询快"，不是编译级性能；单条长原生调用的耗时由被调用的 Unity API 决定。

## 9. 如实声明的残留风险

- Unity 侧**静默拒绝**的形态无法穷尽——响应中的 `unity_console_errors` 是线索通道，不是完整保证；关键操作建议读回状态验证。
- **新增/换名 embedded 包后，首次 `refresh_assets` 可能整体报成功却未导入该包**（Unity 包解析滞后；后续 `run_tests` 会以缺失该包测试程序集的覆盖完成全绿）。缓解已内建：`run_tests` 结果按程序集分列用例数（`assemblies[]`），包级变更后对比上次运行的 total 与程序集清单；纪律是等 `task completed` 标记、不以 `get_logs --level=error` 零条目当编译通过（详见 SKILL Top Gotcha #12）。包解析检测的本体修复在 1.0.x/1.1 排期。
- **失焦编辑器里，仅靠 `Update` 提交的绘制（RenderPrimitives/RenderMesh 类）在截图中缺席或陈旧**：失焦下 player loop 可实测冻结（帧计数不动），`capture_screenshot` 仍返回 success。缓解已内建：scene-target marker 披露 `backend`/`frame_before`/`frame_after`（前后相等 = 零帧出图）；纪律是截图前先经 `execute_code` 提交绘制、用两次 `Time.renderedFrameCount` 读数判帧（详见 SKILL Top Gotcha #13）。
- 脚本失败前的语句**已生效且不回滚**（错误信息会披露这一点）；Play 模式下的场景写入不随退出 Play 持久（写入时响应有显式披露）。
- 后台（失焦）编辑器的截图存在平台差异（macOS 不重绘后台窗口，走慢速回退路径）；`profile_analyze` 的编辑器数据受 Interaction Mode 节流影响，不可外推真机。
- **不要执行不可信来源的脚本**——UCMD 沙箱是名单制纵深防御，不是隔离边界（`System.IO` 仅开放只读白名单方法，路径限于工程目录）；随插件捆绑的 C# 程序集完全不受沙箱约束，须按普通第三方代码对待。类目定界表见 [safety](Embedded/script_ref/safety.md)。

## 指针：权威边界清单在其他文档

- **安全类目定界表**（网络/进程/文件/反射/成员拦截）：[safety](Embedded/script_ref/safety.md)
- **语言面不支持清单**（命名参数、类定义、协程、事件回调白名单、`goto case` 等）：[script_ref](Embedded/script_ref/overview.md) 与 [CSharpCompatibility](CSharpCompatibility.md)
- **USL 边界**（时间线不是图灵完备语言、OS 级注入永久非目标、batchmode 拒绝）：`usl_ref` 工具 与 仓库 `Docs/USL.md`
- **产品 Non-Goals**（不做 Harness / 资产生成 / 简单 API 包装 / 字节码 VM）：README 常见问题 与 仓库 `Docs/DesignDecisions.md`
