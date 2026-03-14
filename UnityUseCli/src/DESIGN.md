# Nova Unity Use CLI 设计文档

## 概述

Nova Unity Use CLI 是用来通过命令行界面来控制 Unity 的程序。LLM 可借助这个 CLI 工具来操作 Unity，实现自动化控制。此命令行工具也可供人类使用。

本文档描述 Unity Use 命令行解释程序的设计，包括架构、与 Nova Unity MCP 的不同、配置持久化方案等。

## 架构

```
AI Agent --Shell(UnityUse COMMAND ARGS)--> UnityUse(本程序) --Named Pipe--> Unity Editor Side Package
```

## 与 MCP 的不同

最大的不同是，Nova Unity MCP 是**有状态**的，但此 CLI 工具不是。每次启动程序执行内部 CLI 命令时，程序都会先尝试连接已配置的 Unity 实例，连接成功后，将命令发送给 Unity 端侧。端侧返回结果后，由此命令行工具输出到控制台并退出。即类似 HTTP 协议那样的无状态连接。

## 配置持久化方案

### 推荐方案：项目级配置文件

**存储位置**：`.unityuse/connection`（相对于当前工作目录）

**文件格式**（纯文本，仅保存管道名称）：
```
unity_mcp_MyProject
```

**选择理由**：
- 天然支持多 Agent/多实例隔离（通过不同工作目录）
- 实现简单，跨平台兼容
- 易于版本控制（可加入 .gitignore）
- 可被人类阅读和手动编辑

### 备选方案

| 方案 | 存储位置 | 适用场景 |
|------|----------|----------|
| 环境变量 | `UNITY_USE_PIPE` | CI/CD 临时覆盖 |
| 用户级配置 | `%LOCALAPPDATA%/UnityUse/config.json` | 跨项目共享默认配置 |

### 配置优先级

```
环境变量 UNITY_USE_PIPE > .unityuse/connection > 交互式提示
```

### 性能说明

现代操作系统对频繁读写小文件有优化机制：
- **页缓存**：文件数据常驻内存，读取相当于内存访问
- **延迟写入**：写操作异步刷盘，不会阻塞程序

对于 CLI 工具的使用场景（进程启动是主要开销），文件 I/O 不会成为性能瓶颈。

## 命令列表

### connect - 连接配置

```bash
# 无参数 - 自动扫描并连接
UnityUse connect
# 发现单个实例：
#   输出: 已发现 Unity 实例：unity_mcp_MyProject，已记录到 .unityuse/connection
# 发现多个实例：
#   输出: 发现多个 Unity 实例：
#         1. unity_mcp_ProjectA
#         2. unity_mcp_ProjectB
#         请使用 UnityUse connect <管道名> 指定实例
# 未发现实例：
#   输出: 未发现可用的 Unity 实例，请确保 Unity 编辑器已打开

# 带参数 - 指定管道名
UnityUse connect unity_mcp_MyProject
# 输出: 已指定 Unity 实例：unity_mcp_MyProject
```

### 其他命令

所有其他命令在执行前会自动尝试连接已配置的管道：

```bash
UnityUse list_hierarchy [path] [--depth=n]   # 列举场景层级
UnityUse get_object <path>                    # 获取指定场景物体的详细信息
UnityUse find_objects <query>                 # 搜索场景物体
UnityUse execute_script <code>                # 执行 C# 风格脚本
UnityUse get_logs [--count=n]                 # 获取 Unity Console 日志
UnityUse list_addons [dir]                    # 列出可用的 MCP 插件
UnityUse run <file>                           # 执行脚本文件（批处理）
```

**路径格式说明**：
- 场景路径格式如 `'Main Camera'` 或 `'Parent/Child'`，**不带前导斜杠**
- 包含空格的物体名需要用引号包裹或转义

## 典型使用流程

```bash
# 1. 初始配置（每个项目只需执行一次）
cd /path/to/unity/project
UnityUse connect
# 输出: 已发现 Unity 实例：unity_mcp_MyProject，已记录到 .unityuse/connection

# 2. 执行各种命令（自动使用已配置的连接）
UnityUse list_hierarchy                         # 列举场景根层级
UnityUse get_object "Main Camera"               # 获取主相机详情
UnityUse execute_script "find('Cube').transform.position = Vector3.zero;"
UnityUse find_objects Player                    # 搜索场景中的 Player

# 3. 多项目切换
cd /path/to/another/project
UnityUse connect unity_mcp_Other                # 为这个项目配置另一个 Unity 实例
UnityUse list_hierarchy --depth=2
```

## 多 Agent 操作多 Unity 实例

通过**工作目录隔离**实现天然隔离：

```
Agent A (CWD: /ProjectA)
  └─ 读取 /ProjectA/.unityuse/connection → 连接到 Unity A

Agent B (CWD: /ProjectB)
  └─ 读取 /ProjectB/.unityuse/connection → 连接到 Unity B
```

### 配置隔离方案对比

| 方案 | 实现方式 | 优点 | 缺点 |
|------|----------|------|------|
| **工作目录隔离** | 每个项目有自己的 `.unityuse/` | 天然隔离，无需额外逻辑 | 需要在正确的目录执行 |
| 实例别名系统 | 配置文件中保存多个 `name=pipe` 映射 | 可以在任意目录切换实例 | 需要额外管理命令 |

**推荐**：工作目录隔离（简单、符合 Unix 哲学）

## 开发规范

### 添加新命令

1. 在 `Commands/` 目录下创建新类，继承 `Command`
2. 在构造函数中设置名称、描述、用法
3. 实现验证和执行逻辑
4. 在 `Program.cs` 中注册命令

```csharp
public class MyCommand : Command
{
    public MyCommand() : base(
        name: "mycommand",
        description: "My command description",
        usage: "mycommand <arg>",
        validator: args => args.Length == 1,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        // 1. 读取配置获取管道名
        // 2. 连接管道
        // 3. 发送命令
        // 4. 输出结果
    }
}
```

### .gitignore 建议

```gitignore
# Unity Use CLI 配置
.unityuse/
```

## 错误处理

```bash
# 未配置连接时执行命令
UnityUse list_hierarchy
# 输出: 错误：未配置 Unity 连接。请先运行 UnityUse connect
# 退出码: 1

# 配置的管道无法连接
UnityUse list_hierarchy
# 输出: 错误：无法连接到 Unity 实例 unity_mcp_MyProject，请确保 Unity 编辑器已打开
# 退出码: 1

# 命令执行失败
UnityUse get_object NonExistentObject
# 输出: 错误：未找到物体 'NonExistentObject'
# 退出码: 1
```

## 退出码约定

| 退出码 | 含义 |
|--------|------|
| 0 | 成功 |
| 1 | 一般错误（连接失败、命令执行失败等）|
| 2 | 参数错误（用法不正确）|
| 3 | 配置错误（未配置连接等）|