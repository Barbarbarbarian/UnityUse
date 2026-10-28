# UcmdBehaviour — UCMD 脚本绑定 MonoBehaviour

> **状态：实验性特性**——可用但文档不再展开、缺陷修复进排队（共享核心回归除外）；真实工作流出现时可转正。本页按现状维护，内容随实现更新。


## 概述

UcmdBehaviour 将 UCMD 脚本绑定到 GameObject 上，在 Unity 生命周期（Awake、Start、Update 等）自动调用脚本中的对应函数，且跨调用保持变量状态。通过 `// @param` front matter 定义可注入变量，在 Inspector 中展示并允许编辑。主要用于热更新和运行时调试。

## 类层次

```
MonoBehaviour
  └── UcmdBehaviour (abstract)       — 生命周期转发，变量注入
        ├── UcmdInlineBehaviour      — 脚本存储在序列化文本字段
        └── UcmdFileBehaviour        — 脚本从 StreamingAssets 文件加载
```

### UcmdBehaviour（abstract 基类）

核心职责：
- 在生命周期事件中调用脚本中同名函数
- 管理 `LifecycleExecutor` 的初始化和变量状态
- 处理 `// @param` 参数注入

子类通过 `LoadScript()` 提供脚本来源，通过生命周期开关控制哪些事件会转发到脚本。

### UcmdInlineBehaviour

Inspector 中直接编辑脚本文本。适合简短脚本和快速迭代。

### UcmdFileBehaviour

从 StreamingAssets 目录加载 `.ucmd` 文件。适合较长脚本和版本管理。Inspector 提供：
- 路径输入 + 浏览按钮 + 打开按钮
- 自动解析 `// @param` 并显示参数编辑区

## 参数注入

脚本通过 front matter 声明可注入变量（与 Addon 格式一致）：

```ucmd
// @param speed : float = 5.0 "Rotation speed"
// @param color : string = "red" "Target color"

var currentSpeed = speed;

void Update() {
    transform.Rotate(0, currentSpeed, 0);
}

void Start() {
    Debug.Log("Starting with speed: " + speed);
}
```

**初始化流程：**

1. `LoadScript()` 获取原始脚本
2. `ScriptParameterHelper.ParseParamMetadata()` 解析 `// @param` 注释
3. `ScriptParameterHelper.InjectParameters()` 将参数注入为 `var` 声明
4. `LifecycleExecutor.Initialize()` 执行注入后的脚本，变量进入全局 scope
5. Inspector 通过 `GetVariable()` / `SetVariable()` 读写变量值

## 生命周期

### 执行顺序

```
UcmdBehaviour.Awake()
  └─ InitializeExecutor()
       ├─ LoadScript()
       ├─ InjectParameters()
       └─ LifecycleExecutor.Initialize()
            ├─ ANTLR 解析 → AntlrAstBuilder → SafetyChecker
            ├─ 预扫描注册所有函数声明
            └─ 执行顶层非函数语句    ← var 声明等只执行一次
  └─ TryCall("Awake")              ← 脚本中的 void Awake()

UcmdBehaviour.Start()  → TryCall("Start")
UcmdBehaviour.Update() → TryCall("Update")   // 默认关闭，需手动开启
...
```

### 生命周期开关

每个生命周期事件都有对应的开关，默认只有 Awake 和 Start 启用：

| 事件 | 默认 |
|------|------|
| Awake | ✓ |
| Start | ✓ |
| OnEnable | ✗ |
| OnDisable | ✗ |
| OnDestroy | ✗ |
| Update | ✗ |

Update 默认关闭是因为 UCMD 解释执行的每帧调用性能敏感，用户需按需开启。

### Domain Reload

`_executor` 标记为 `[NonSerialized]`，Editor Enter Play Mode 后为 null。首次生命周期调用时通过 `EnsureInitialized()` 自动重新初始化。

## 热重载

运行时可通过 `Reload()` 方法重新加载脚本：

```csharp
// 重新加载，不保留变量
behaviour.Reload(preserveVariables: false);

// 重新加载，保留同名变量的值
behaviour.Reload(preserveVariables: true);
```

UcmdInlineBehaviour 的 Inspector 提供 Reload 按钮。热重载流程：

1. 快照当前全局 scope 变量（如果 preserveVariables）
2. 调用 `LoadScript()` 获取新内容，重新初始化
3. 恢复同名变量（如果 preserveVariables）

## 状态保持

`LifecycleExecutor` 在 `Initialize()` 时执行顶层语句注册变量和函数，之后通过 `CallFunction()` 反复调用函数，全局 scope 中的变量在整个生命周期内持续存在。

每次 `CallFunction` 前自动重置计时器和计数器（`StartTime`、`LoopCount`、`ObjectCreateCount`、`IsTimeout`），避免累积值导致误判超时。

## 上下文物体

UcmdBehaviour 自动将自身 GameObject 作为上下文物体，脚本中可直接访问：

- `gameObject` — 组件所附的 GameObject
- `transform` — 对应的 Transform

无需手动指定 `context_object_path`。

## 内部架构

### 三个执行器

| 执行器 | 执行模型 | 用途 |
|--------|----------|------|
| Executor | 一次性：全量执行 → 返回结果 | MCP execute_script 命令 |
| SteppableExecutor | 帧栈模型：单步、断点、暂停 | Script Debugger |
| LifecycleExecutor | 持久化：初始化一次 → 反复调用函数 | UcmdBehaviour |

三者共享 `ExecutorBase` 的表达式求值和语句执行逻辑，差异在于状态生命周期和执行粒度。

### ScriptParameterHelper

从 `ScriptCommands`（Editor）提取到 Runtime 的工具类，提供参数解析和注入功能：

- `ParseParamMetadata()` — 解析 `// @param` 注释
- `InjectParameters()` — 生成 `var` 声明并注入到脚本正文之前
- `ValueToLiteral()` — 值转 UCMD 字面量

`ScriptCommands` 中的同名方法已改为调用此类的转发。