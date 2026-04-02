# Nova Unity MCP - 实施计划

> **相关文档**
> - [架构设计](Docs/ARCHITECTURE.md)
> - [工具说明](Docs/Tools.md)

---

## 项目进度概览

| 模块 | 状态 | 计划文件 |
|------|------|----------|
| Unity Package | ✅ 完成 | [NovaUnityMcpPackage/PLAN.md](NovaUnityMcpPackage/PLAN.md) |
| MCP Server | ✅ 完成 | [UnityMcpServer/PLAN.md](UnityMcpServer/PLAN.md) |
| Skill 文档 | ✅ 完成 | [NovaUnityMcpSkill/](NovaUnityMcpSkill/) |

---

## 第一阶段：基础设施 ✅

### Editor Side Package

- [x] 创建包结构（package.json、目录结构）
- [x] 实现命名管道服务端
- [x] 实现命令处理器框架
- [x] 实现 MCP Control Panel（编辑器面板）

> 详细计划：[NovaUnityMcpPackage/PLAN.md](NovaUnityMcpPackage/PLAN.md)

### Unity MCP Server

- [x] 实现命名管道枚举（NamedPipeEnumerator）
- [x] 实现消息协议（PipeProtocol）
- [x] 实现连接状态管理（ConnectionManager）
- [x] 实现连接工具（scan, connect, disconnect）

> 详细计划：[UnityMcpServer/PLAN.md](UnityMcpServer/PLAN.md)

---

## 第二阶段：连接工具 ✅

- [x] 实现 `scan` 工具（MCP Server）
- [x] 实现 `connect` 工具（MCP Server）
- [x] 实现 `disconnect` 工具（MCP Server）
- [x] 联调：scan → connect → disconnect 完整流程

---

## 第三阶段：场景操作工具 ✅

### Editor Side Package 命令实现

- [x] 实现 `list_hierarchy` 命令（列举场景物体）
- [x] 实现 `get_object` 命令（获取物体详情）
- [x] 实现 `find_objects` 命令（搜索场景物体）
- [x] 路径格式统一为不带前导斜杠

### Unity MCP Server 工具实现

- [x] 实现 `list_hierarchy` 工具
- [x] 实现 `get_object` 工具
- [x] 实现 `find_objects` 工具

### 联调

- [x] 场景浏览功能联调

---

## 第四阶段：扩展工具 ✅

- [x] 实现 `get_logs` 工具（获取 Unity 日志）

---

## 第五阶段：Addon 系统 ✅

采用**脚本驱动**设计：通过 `list_addons` 发现脚本，通过 `execute_script(script_path, args)` 调用脚本。

### Unity MCP Server

- [x] 实现 `list_addons` 工具（返回 Markdown 表格，包含 path 字段）
- [x] 扩展 `execute_script` 支持 `args` 参数注入

### Addon 文件格式

- [x] 定义 `.ucmd` 扩展名和元数据注释格式

---

## 第六阶段：Script Executor 模块 ✅

脚本执行器允许 AI Agent 通过 C# 风格语法操作 Unity 场景。

> **设计文档**: [NovaUnityMcpPackage/Docs/ScriptExecutor/DESIGN.md](NovaUnityMcpPackage/Docs/ScriptExecutor/DESIGN.md)

### Editor Side Package

- [x] 实现词法分析器 (Lexer)
- [x] 实现语法分析器 (Parser)
- [x] 实现执行引擎 (Executor)
- [x] 实现安全检查器 (SafetyChecker)
- [x] 实现内置函数库
- [x] 实现 `execute_script` 命令

### Unity MCP Server

- [x] 实现 `execute_script` 工具

---

## 完成标准 ✅

- [x] 所有工具功能正常
- [x] 编辑器面板可正常使用
- [x] AI Agent 可成功连接并操作 Unity
- [x] 错误处理完善，有清晰的错误信息

---

## 第七阶段：UCMD VSCode DAP 调试器 ✅

通过 VSCode Debug Adapter Protocol 实现可视化调试体验。

> **架构**：VSCode UI ──[DAP]──> Debug Adapter (Node.js) ──[Named Pipe]──> Unity SteppableExecutor

### Unity 端

- [x] SteppableExecutor 增加断点支持（`_breakpoints`、`SetBreakpoints()`、`StepUntilBreakpointOrCompletion()`）
- [x] 新建 `DebugCommands.cs`（debug_start/step/continue/stop/set_breakpoints/get_state）
- [x] 在 `UnityUseService.cs` 中注册 6 个调试命令
- [x] StepResult 添加 `HitBreakpoint` 字段

### VSCode 端

- [x] `unityPipe.ts` — Named Pipe 客户端（长度前缀 JSON 协议）
- [x] `debugAdapter.ts` — DAP 会话实现（LoggingDebugSession 子类）
- [x] `extension.ts` — 扩展入口
- [x] `tsconfig.json` — TypeScript 配置
- [x] `package.json` 添加 debuggers/breakpoints 贡献点和依赖
