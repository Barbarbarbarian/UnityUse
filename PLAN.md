# Unity MCP Server - 实施计划

> **相关文档**
> - [架构设计](Docs/ARCHITECTURE.md)
> - [工具说明](Docs/Tools.md)

---

## 项目进度概览

| 模块 | 状态 | 计划文件 |
|------|------|----------|
| Editor Side Package | 场景命令完成 | [EditorSidePackage/PLAN.md](EditorSidePackage/PLAN.md) |
| Unity MCP Server | 场景工具完成 | [UnityMcpServer/PLAN.md](UnityMcpServer/PLAN.md) |
| 集成测试 | 待开始 | - |

---

## 第一阶段：基础设施

### Editor Side Package

- [x] 创建包结构（package.json、目录结构）
- [x] 实现命名管道服务端
- [x] 实现命令处理器框架
- [x] 实现 MCP Control Panel（编辑器面板）

> 详细计划：[EditorSidePackage/PLAN.md](EditorSidePackage/PLAN.md)

### Unity MCP Server

- [x] 实现命名管道枚举（NamedPipeEnumerator）
- [x] 实现消息协议（PipeProtocol）
- [x] 实现连接状态管理（ConnectionManager）
- [x] 实现连接工具（scan, connect, disconnect）

> 详细计划：[UnityMcpServer/PLAN.md](UnityMcpServer/PLAN.md)

---

## 第二阶段：连接工具

- [x] 实现 `scan` 工具（MCP Server）
- [x] 实现 `connect` 工具（MCP Server）
- [x] 实现 `disconnect` 工具（MCP Server）
- [x] 联调：scan → connect → disconnect 完整流程

---

## 第三阶段：场景操作工具

### Editor Side Package 命令实现

- [x] 实现 `list_hierarchy` 命令（列举场景物体）
- [x] 实现 `get_object` 命令（获取物体详情）
- [x] 实现 `find_objects` 命令（搜索场景物体）
- [x] 实现 `create_game_object` 命令（创建新物体，支持任意父路径格式）
- [x] 实现 `add_component` 命令（添加组件，支持任意 MonoBehaviour）
- [x] 路径格式统一为不带前导斜杠

### Unity MCP Server 工具实现

- [x] 实现 `list_hierarchy` 工具
- [x] 实现 `get_object` 工具
- [x] 实现 `find_objects` 工具
- [x] 实现 `create_game_object` 工具
- [x] 实现 `add_component` 工具

### 联调

- [x] 场景浏览功能联调

> **备注**：移除了 AOT 发布配置，改用反射模式 JSON 序列化以简化开发；JSON 序列化统一使用 snake_case 命名策略以兼容 Unity JsonUtility。

---

## 第四阶段：扩展工具

- [x] 实现 `get_logs` 工具（获取 Unity 日志）
- [x] 实现 `set_asset_reference` 工具（设置组件的 Asset 引用属性）
- [ ] 实现 `get_asset_thumbnail` 工具
- [ ] 实现 `add_prefab` 工具

---

## 第五阶段：Addon 系统

Addon 系统允许用户创建可复用的参数化脚本模块。

### Editor Side Package

- [x] 实现 AddonLoader（自动发现 Addons 目录）
- [x] 实现 AddonInfo 模型（解析 .ucmd 文件元数据）
- [x] 实现 AddonCommands（list_addons, call_addon, reload_addons）
- [x] 支持参数注入和类型转换
- [x] 使用 Newtonsoft.Json 解析参数

### Unity MCP Server

- [x] 实现 `list_addons` 工具
- [x] 实现 `call_addon` 工具（支持对象和字符串参数）
- [x] 实现 `reload_addons` 工具

### 示例 Addon

- [x] `create_game_object.ucmd` - 创建 GameObject 示例

> **Addon 文件格式**：使用 `.ucmd` 扩展名，放置在项目任意位置的 `Addons` 目录下。

---

## 第六阶段：Script Executor 模块

脚本执行器允许 AI Agent 通过 C# 风格语法操作 Unity 场景。

> **设计文档**: [EditorSidePackage/Docs/ScriptExecutor/DESIGN.md](EditorSidePackage/Docs/ScriptExecutor/DESIGN.md)
>
> **详细计划**: [EditorSidePackage/Docs/ScriptExecutor/PLAN.md](EditorSidePackage/Docs/ScriptExecutor/PLAN.md)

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

## 第七阶段：完善与测试

- [ ] 错误处理完善
- [ ] 边界情况测试
- [ ] 性能优化
- [ ] 文档最终更新

---

## 完成标准

- [ ] 所有工具功能正常
- [ ] 编辑器面板可正常使用
- [ ] AI Agent 可成功连接并操作 Unity
- [ ] 错误处理完善，有清晰的错误信息