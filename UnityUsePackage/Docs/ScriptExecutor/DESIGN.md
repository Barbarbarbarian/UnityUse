# Script Executor 架构设计

## 概述

Script Executor 是一个轻量级的脚本解释器，允许 AI Agent 通过简化的 C# 风格语法操作 Unity 场景。采用**解释执行模式**（非动态编译），避免触发 Unity AppDomain 重载。

脚本语法详细说明请参阅 [ScriptLanguage.md](../../../../Docs/ScriptLanguage.md)。

---

## 架构概览

```
┌─────────────────────────────────────────────────────────────────────┐
│                           Script Executor                            │
├─────────────────────────────────────────────────────────────────────┤
│  ┌─────────┐    ┌─────────┐    ┌─────────────┐    ┌─────────────┐ │
│  │  Lexer  │───▶│  Parser │───▶│SafetyChecker│───▶│  Executor   │ │
│  │         │    │         │    │             │    │             │ │
│  │ 文本 →  │    │Token →  │    │   AST →     │    │  AST → 结果  │ │
│  │ Token[] │    │  AST    │    │  安全 AST   │    │             │ │
│  └─────────┘    └─────────┘    └─────────────┘    └──────┬──────┘ │
│       │              │              │                    │         │
│       ▼              ▼              ▼                    ▼         │
│  ┌──────────────────────────────────────────────────────────────┐ │
│  │                      Execution Context                        │ │
│  │  • Variables (用户变量)  • BuiltinVariables (预定义变量)       │ │
│  │  • Result (结果数据)     • 资源限制计数器                      │ │
│  └──────────────────────────────────────────────────────────────┘ │
└─────────────────────────────────────────────────────────────────────┘
                                    │
                                    ▼
                    ┌───────────────────────┐
                    │   Unity Editor API    │
│   • GameObject.Find/CreatePrimitive       │
│   • Component.AddComponent/GetComponent   │
│   • UnityEditor.Selection/AssetDatabase   │
└───────────────────────────────────────────┘
```

---

## 核心组件

### 1. Lexer（词法分析器）

**文件**: `Lexer.cs`

**职责**: 将脚本文本转换为 Token 序列

**实现特点**:
- 单遍扫描，不预读
- 完整的行号/列号追踪（用于错误定位）
- 支持字符串转义序列（`\n`, `\t`, `\"`, `\\`）
- 数值字面量自动识别 int/float

**Token 类型** (`TokenType.cs`):
```csharp
// 关键字
Var, Int, Float, String, Bool, If, Else, For, Foreach, While,
New, Null, True, False, Return, In

// 字面量
Number, StringLiteral, Boolean

// 运算符
Plus, Minus, Asterisk, Slash, Percent,          // + - * / %
Equal, EqualEqual, BangEqual,                    // = == !=
Less, LessEqual, Greater, GreaterEqual,          // < <= > >=
AmpersandAmpersand, PipePipe, Bang,              // && || !
PlusPlus, MinusMinus                             // ++ --

// 分隔符
LeftParen, RightParen, LeftBrace, RightBrace,   // ( ) { }
LeftBracket, RightBracket,                      // [ ]
Dot, Comma, Semicolon, Colon, Question          // . , ; : ?
```

---

### 2. Parser（语法分析器）

**文件**: `Parser.cs`

**职责**: 将 Token 序列解析为抽象语法树（AST）

**实现特点**:
- 递归下降解析器
- 支持多错误收集（`ParseWithErrors()`）
- 错误恢复机制（`Synchronize()`）
- 支持泛型方法调用（`GetComponent<Rigidbody>()`）
- 支持类型关键字作为标识符（`string.Format`）

**表达式优先级**（从高到低）:
```
1. 后缀: obj.member, obj[index], obj.method(), i++
2. 前缀: ++i, --i, -x, !x
3. 乘法: *, /, %
4. 加法: +, -
5. 比较: <, <=, >, >=
6. 相等: ==, !=
7. 逻辑与: &&
8. 逻辑或: ||
9. 条件: ?:
10. 赋值: =
```

**AST 节点** (`Ast/` 目录):

| 节点类型 | 用途 | 关键属性 |
|----------|------|----------|
| `LiteralExpression` | 字面量 | `Value`, `Type` (int/float/string/bool/null) |
| `IdentifierExpression` | 变量名 | `Name` |
| `BinaryExpression` | 二元运算 | `Left`, `Operator`, `Right` |
| `UnaryExpression` | 一元运算 | `Operator`, `Operand` |
| `IncrementExpression` | 自增/自减 | `Operand`, `IsPrefix` |
| `MemberAccessExpression` | 成员访问 | `Target`, `MemberName` |
| `MethodCallExpression` | 方法调用 | `Target`, `MethodName`, `Arguments`, `TypeArgument` |
| `NewObjectExpression` | 对象创建 | `TypeName`, `Arguments` |
| `IndexerExpression` | 索引访问 | `Target`, `Index` |
| `ConditionalExpression` | 三元条件 | `Condition`, `TrueExpression`, `FalseExpression` |
| `ArrayLiteralExpression` | 数组字面量 | `Elements` |
| `VarDeclaration` | 变量声明 | `Name`, `Initializer` |
| `Assignment` | 赋值 | `Target`, `Value` |
| `IfStatement` | 条件语句 | `Condition`, `ThenBranch`, `ElseBranch` |
| `ForStatement` | for 循环 | `Initializer`, `Condition`, `Iterator`, `Body` |
| `ForEachStatement` | foreach 循环 | `VariableName`, `Iterable`, `Body` |
| `WhileStatement` | while 循环 | `Condition`, `Body` |
| `BlockStatement` | 代码块 | `Statements` |

---

### 3. SafetyChecker（安全检查器）

**文件**: `SafetyChecker.cs`

**职责**: 静态分析 AST，阻止危险操作

**禁止的类型**:
```csharp
// 文件操作
System.IO.File, Directory, FileStream, StreamReader, StreamWriter

// 网络操作
System.Net.WebClient, HttpClient, Socket, TcpClient, UdpClient

// 进程操作
System.Diagnostics.Process, ProcessStartInfo

// 反射
System.Reflection.Assembly, MethodInfo, TypeInfo

// 不安全代码
System.IntPtr, System.UIntPtr
```

**禁止的方法**:
```csharp
// 反射方法
Invoke, InvokeMember, GetMethod, GetProperty, GetField

// 危险 Unity API
ExecuteMenuItem, OpenFile, SaveFile, SaveFilePanel, OpenFilePanel, OpenFolderPanel

// 资源操作
Resources.UnloadUnusedAssets
```

---

### 4. Executor（执行引擎）

**文件**: `Executor.cs`

**职责**: 遍历 AST，执行语句和表达式

**执行上下文** (`ExecutionContext`):
```csharp
class ExecutionContext
{
    Dictionary<string, object> Variables;           // 用户变量
    Dictionary<string, object> BuiltinVariables;    // 预定义变量
    ScriptResultData Result;                        // 结果数据
    DateTime StartTime;                             // 开始时间
    int TimeoutMs = 5000;                           // 超时时间
    int LoopCount;                                  // 循环计数
    int MaxLoopCount = 10000;                       // 最大循环次数
    int ObjectCreateCount;                          // 对象创建计数
    int MaxObjectCreateCount = 100;                 // 最大对象创建数
}
```

**预定义变量** (`BuiltinFunctions.RegisterVariables`):

| 变量名 | 类型 | 说明 |
|--------|------|------|
| `gameObject` | GameObject | 当前选中物体 |
| `transform` | Transform | 当前选中物体的 Transform |
| `Selection` | SelectionWrapper | 编辑器选择 API |
| `Time` | TimeWrapper | 时间 API |
| `Debug` | DebugWrapper | 日志 API |
| `Input` | InputWrapper | 输入 API |
| `Physics` | PhysicsWrapper | 物理 API |
| `Vector3` | Vector3Wrapper | Vector3 静态属性 |
| `Vector2` | Vector2Wrapper | Vector2 静态属性 |
| `Quaternion` | QuaternionWrapper | Quaternion 静态方法 |
| `Color` | ColorWrapper | Color 静态属性 |
| `PrimitiveType` | PrimitiveTypeWrapper | 基础类型枚举 |

**特殊对象处理**:
- **GameObject**: 特殊处理 `SetActive`, `AddComponent`, `GetComponent`, `Find` 等方法
- **Component**: 支持组件方法调用
- **TypeReference**: 静态成员访问（如 `Vector3.zero`）

---

### 5. BuiltinFunctions（内置函数库）

**文件**: `BuiltinFunctions.cs`

**职责**: 提供全局方法和静态方法调用支持

**全局方法**:
```csharp
print/log(msg)      // 输出到 Result.output
warn(msg)           // 警告输出
error(msg)          // 错误输出
dump()              // 输出所有变量值
```

**Unity API 支持**:
```csharp
// GameObject
GameObject.Find(name)
GameObject.CreatePrimitive(type)
GameObject.FindGameObjectWithTag(tag)
GameObject.FindGameObjectsWithTag(tag)

// Object
Object.Destroy(obj)
Object.DestroyImmediate(obj)
Object.Instantiate(original)
Object.FindObjectsOfType<T>()
Object.FindObjectOfType<T>()

// 编辑器 API（仅编辑器模式）
AssetDatabase.Refresh()
AssetDatabase.LoadAssetAtPath<T>(path)
AssetDatabase.CreateAsset(asset, path)
PrefabUtility.InstantiatePrefab(prefab)
PrefabUtility.SaveAsPrefabAsset(go, path)
```

---

## 执行流程

```
┌──────────────┐
│  脚本字符串   │
└──────┬───────┘
       │
       ▼
┌──────────────┐     ┌─────────────────┐
│    Lexer     │────▶│ List<Token>     │
│              │     │ (含行号/列号)    │
└──────────────┘     └─────────────────┘
       │
       ▼
┌──────────────┐     ┌─────────────────┐
│    Parser    │────▶│ Program (AST)   │
│              │     │ - Statements[]  │
└──────────────┘     │ - Expressions[] │
       │             └─────────────────┘
       ▼
┌──────────────────┐
│  SafetyChecker   │
│  - 检查禁止类型   │
│  - 检查禁止方法   │
└────────┬─────────┘
         │
         ▼
┌──────────────────┐
│    Executor      │
│  - 初始化上下文   │
│  - 注册预定义变量 │
│  - 执行语句      │
│  - 反射调用      │
└────────┬─────────┘
         │
         ▼
┌──────────────────┐
│  ScriptResult    │
│  - success       │
│  - result.data   │
│  - error         │
└──────────────────┘
```

---

## 错误处理

### 错误类型

| 阶段 | 异常类型 | 说明 |
|------|----------|------|
| 词法分析 | 无 | Lexer 不抛出异常，遇到未知字符生成错误或跳过 |
| 语法分析 | `ScriptParseException` | 语法错误，包含行号/列号 |
| 安全检查 | `ScriptSafetyException` | 访问禁止类型/方法 |
| 执行期 | `ScriptRuntimeException` | 运行时错误（空引用等） |

### 错误恢复

Parser 使用 **Panic Mode** 错误恢复：
1. 遇到错误时记录错误信息
2. 跳过 token 直到找到同步点（分号、右花括号、语句关键字）
3. 继续解析后续语句

---

## 安全机制

### 1. 静态检查（SafetyChecker）
- 遍历 AST 检查禁止的类型名和方法名
- 在编译期阻止危险代码

### 2. 运行时限制（ExecutionContext）

| 限制 | 默认值 | 检查点 |
|------|--------|--------|
| 执行超时 | 5 秒 | `CheckTimeout()` - 每个语句前检查 |
| 最大循环次数 | 10,000 | `CheckLoopLimit()` - 每次循环迭代检查 |
| 最大对象创建数 | 100 | `CheckObjectCreateLimit()` - new 表达式检查 |

### 3. 调用栈过滤

执行期异常时，Executor 会过滤掉解释器内部的栈帧：
```csharp
// 过滤包含 "UnityMcp.ScriptExecutor" 的栈帧
// 只保留用户代码相关的调用栈
```

---

## 数据模型

### ScriptResult

```csharp
class ScriptResult
{
    bool success;                    // 是否成功
    ScriptResultData result;         // 成功时的结果数据
    ScriptError error;               // 失败时的错误信息
}

class ScriptResultData
{
    string message;                  // 结果消息
    List<ScriptObjectInfo> objects;  // 创建/修改的对象
    List<string> output;             // 输出日志
    object return_value;             // 最后一个表达式的值
}

class ScriptError
{
    int line;                        // 错误行号
    int column;                      // 错误列号
    string message;                  // 错误消息
    string code;                     // 代码片段
    string phase;                    // 错误阶段
    string stack_trace;              // 调用栈
}
```

---

## 文件结构

```
NovaUnityMcpPackage/Runtime/ScriptExecutor/
├── Lexer.cs                    # 词法分析器
├── Parser.cs                   # 语法分析器
├── Executor.cs                 # 执行引擎
├── SafetyChecker.cs            # 安全检查器
├── BuiltinFunctions.cs         # 内置函数和包装器
├── ReflectionHelper.cs         # 反射辅助工具
├── Token.cs                    # Token 定义
├── TokenType.cs                # Token 类型枚举
├── Ast/
│   ├── AstNode.cs              # AST 节点基类
│   ├── Expressions.cs          # 表达式节点（10+ 种）
│   └── Statements.cs           # 语句节点（8+ 种）
└── Models/
    └── ScriptResult.cs         # 执行结果和执行上下文
```

---

## 扩展指南

### 添加新的内置方法

在 `BuiltinFunctions.cs` 中：

```csharp
public static object InvokeGlobalMethod(...)
{
    switch (methodName)
    {
        case "myMethod":
            // 实现逻辑
            return result;
    }
    return null;
}
```

### 添加新的预定义变量

在 `BuiltinFunctions.RegisterVariables` 中：

```csharp
public static void RegisterVariables(ExecutionContext context)
{
    context.BuiltinVariables["myVariable"] = new MyWrapper();
}
```

### 添加安全检查规则

在 `SafetyChecker.cs` 中：

```csharp
private static readonly HashSet<string> ForbiddenTypes = new()
{
    "MyNamespace.DangerousType"
};
```
