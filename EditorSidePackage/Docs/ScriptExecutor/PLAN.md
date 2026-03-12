# Script Executor 实施计划

> **设计文档**: [DESIGN.md](DESIGN.md)

---

## 概述

Script Executor 模块允许 AI Agent 通过简化的 C# 风格语法操作 Unity 场景。本文档详细规划实施步骤。

---

## 1. 基础模型层

### 1.1 Token 类型定义

- [ ] 创建 `TokenType.cs`
  - [ ] 定义 Token 类型枚举：`Identifier`, `Keyword`, `Number`, `String`, `Operator`, `Punctuation`, `EOF`
  - [ ] 定义关键字列表：`var`, `if`, `else`, `for`, `foreach`, `new`, `true`, `false`, `null`

### 1.2 AST 节点定义

- [ ] 创建 `Ast/` 目录
- [ ] 创建 `Ast/AstNode.cs` - 基类
- [ ] 创建 `Ast/Statements.cs`
  - [ ] `VarDeclaration` - 变量声明
  - [ ] `Assignment` - 赋值语句
  - [ ] `ExpressionStatement` - 表达式语句
  - [ ] `IfStatement` - if 语句
  - [ ] `ForStatement` - for 循环
  - [ ] `ForEachStatement` - foreach 循环
  - [ ] `BlockStatement` - 代码块
- [ ] 创建 `Ast/Expressions.cs`
  - [ ] `LiteralExpression` - 字面量（数字、字符串、布尔）
  - [ ] `IdentifierExpression` - 标识符
  - [ ] `BinaryExpression` - 二元运算
  - [ ] `MemberAccessExpression` - 成员访问
  - [ ] `MethodCallExpression` - 方法调用
  - [ ] `NewObjectExpression` - 对象创建
  - [ ] `TypeReferenceExpression` - 类型引用（泛型方法）

### 1.3 结果模型

- [ ] 创建 `Models/ScriptResult.cs`
  - [ ] `ScriptResult` - 执行结果
  - [ ] `ScriptError` - 错误信息（含行号、列号）
  - [ ] `ExecutionResult` - 内部执行上下文

---

## 2. 词法分析器 (Lexer)

### 2.1 核心 Lexer

- [ ] 创建 `Lexer.cs`
  - [ ] `Tokenize(string source)` - 主入口
  - [ ] `ReadNumber()` - 读取数字（int, float）
  - [ ] `ReadString()` - 读取字符串
  - [ ] `ReadIdentifier()` - 读取标识符/关键字
  - [ ] `ReadOperator()` - 读取运算符
  - [ ] `SkipWhitespace()` - 跳过空白
  - [ ] `SkipComment()` - 跳过注释

### 2.2 单元测试

- [ ] 创建 `LexerTests.cs`（可选，可在 Unity Editor 中测试）
  - [ ] 测试数字解析
  - [ ] 测试字符串解析
  - [ ] 测试标识符和关键字
  - [ ] 测试运算符
  - [ ] 测试边界情况

---

## 3. 语法分析器 (Parser)

### 3.1 核心 Parser

- [ ] 创建 `Parser.cs`
  - [ ] `Parse(List<Token> tokens)` - 主入口，返回语句列表
  - [ ] `ParseStatement()` - 解析语句
  - [ ] `ParseVarDeclaration()` - 解析变量声明
  - [ ] `ParseAssignment()` - 解析赋值
  - [ ] `ParseIfStatement()` - 解析 if 语句
  - [ ] `ParseForStatement()` - 解析 for 循环
  - [ ] `ParseForEachStatement()` - 解析 foreach 循环
  - [ ] `ParseBlock()` - 解析代码块
  - [ ] `ParseExpression()` - 解析表达式
  - [ ] `ParseMemberAccess()` - 解析成员访问
  - [ ] `ParseMethodCall()` - 解析方法调用
  - [ ] `ParseNewObject()` - 解析对象创建

### 3.2 语法验证

- [ ] 实现错误恢复机制
- [ ] 实现语法错误报告（行号、列号）

---

## 4. 安全检查器 (SafetyChecker)

### 4.1 黑名单检查

- [ ] 创建 `SafetyChecker.cs`
  - [ ] 定义禁止的类型黑名单
  - [ ] 定义禁止的方法黑名单
  - [ ] `Validate(AstNode node)` - 验证 AST 节点
  - [ ] `CheckTypeReference(string typeName)` - 检查类型引用
  - [ ] `CheckMethodCall(string methodName)` - 检查方法调用

### 4.2 资源限制

- [ ] 实现执行超时检查
- [ ] 实现循环次数限制
- [ ] 实现对象创建计数

---

## 5. 执行引擎 (Executor)

### 5.1 执行上下文

- [ ] 创建 `ExecutionContext.cs`
  - [ ] 变量作用域管理（`Dictionary<string, object>`）
  - [ ] 预定义变量注册
  - [ ] 执行状态跟踪（超时、计数器）

### 5.2 核心 Executor

- [ ] 创建 `Executor.cs`
  - [ ] `Execute(List<Statement> statements, ExecutionContext context)` - 主入口
  - [ ] `ExecuteVarDeclaration()` - 执行变量声明
  - [ ] `ExecuteAssignment()` - 执行赋值
  - [ ] `ExecuteIfStatement()` - 执行 if 语句
  - [ ] `ExecuteForStatement()` - 执行 for 循环
  - [ ] `ExecuteForEachStatement()` - 执行 foreach 循环
  - [ ] `EvaluateExpression()` - 求值表达式
  - [ ] `EvaluateMemberAccess()` - 求值成员访问
  - [ ] `EvaluateMethodCall()` - 执行方法调用
  - [ ] `CreateObject()` - 创建对象

### 5.3 反射工具

- [ ] 创建 `ReflectionHelper.cs`
  - [ ] `GetProperty(object target, string propertyName)` - 获取属性值
  - [ ] `SetProperty(object target, string propertyName, object value)` - 设置属性值
  - [ ] `InvokeMethod(object target, string methodName, object[] args)` - 调用方法
  - [ ] `CreateInstance(Type type, object[] args)` - 创建实例
  - [ ] `ResolveType(string typeName)` - 解析类型名称

---

## 6. 内置函数库 (BuiltinFunctions)

### 6.1 预定义变量

- [ ] 创建 `BuiltinVariables.cs`
  - [ ] 注册 `transform` - 当前选中物体的 Transform
  - [ ] 注册 `gameObject` - 当前选中物体的 GameObject
  - [ ] 注册 `Selection` - Unity Selection API
  - [ ] 注册 `Time` - Unity Time API
  - [ ] 注册 `Debug` - Unity Debug API

### 6.2 预定义方法

- [ ] 创建 `BuiltinMethods.cs`
  - [ ] `GameObject.Find(string name)` - 查找物体
  - [ ] `GameObject.CreatePrimitive(PrimitiveType type)` - 创建基础物体
  - [ ] `FindObjectsOfType<T>()` - 查找所有指定类型
  - [ ] `Instantiate(Object prefab)` - 实例化
  - [ ] `Destroy(Object obj)` - 销毁对象
  - [ ] `AddComponent<T>()` - 添加组件（当前物体）
  - [ ] `GetComponent<T>()` - 获取组件（当前物体）
  - [ ] `HasComponent<T>()` - 检查组件是否存在

---

## 7. 命令入口 (ScriptCommands)

### 7.1 MCP 命令

- [ ] 创建 `ScriptCommands.cs`
  - [ ] `ExecuteScript(string? parametersJson)` - 执行脚本命令
  - [ ] 解析参数：`script`（脚本内容）、`context_object_path`（上下文物体路径）
  - [ ] 调用 Lexer → Parser → SafetyChecker → Executor
  - [ ] 序列化结果为 JSON

### 7.2 MCP 注册

- [ ] 在 `McpService.cs` 中注册命令
  ```csharp
  _commandHandler.RegisterCommand("execute_script", ScriptCommands.ExecuteScript);
  ```

### 7.3 MCP Server 工具

- [ ] 在 `UnityMcpServer/src/Tools/` 创建 `ScriptTools.cs`
  - [ ] `ExecuteScript` 工具方法
- [ ] 更新 `UnityMcpServer/src/Models/Models.cs`
  - [ ] 添加 `ExecuteScriptParameters`
  - [ ] 添加 `ExecuteScriptResponse`

---

## 8. 集成与测试

### 8.1 基础测试

- [ ] 测试词法分析
  ```csharp
  var tokens = new Lexer().Tokenize("var x = 10;");
  // 验证 tokens
  ```
- [ ] 测试语法分析
  ```csharp
  var ast = new Parser().Parse(tokens);
  // 验证 AST 结构
  ```
- [ ] 测试执行引擎
  ```csharp
  var result = new Executor().Execute(ast, context);
  // 验证执行结果
  ```

### 8.2 端到端测试

- [ ] 测试创建物体
  ```csharp
  var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
  cube.transform.position = new Vector3(0, 5, 0);
  ```
- [ ] 测试循环
  ```csharp
  for (var i = 0; i < 5; i++) {
      var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
  }
  ```
- [ ] 测试条件语句
  ```csharp
  var player = GameObject.Find("Player");
  if (player != null) {
      player.SetActive(true);
  }
  ```
- [ ] 测试安全限制
  - [ ] 验证禁止的类型被拦截
  - [ ] 验证超时机制有效
  - [ ] 验证循环次数限制

### 8.3 MCP Inspector 测试

- [ ] 通过 MCP Inspector 调用 `execute_script` 工具
- [ ] 验证返回格式正确

---

## 9. 文档更新

- [ ] 更新 `Docs/Tools.md` - 添加 `execute_script` 工具文档
- [ ] 更新 `PLAN.md` - 标记模块完成
- [ ] 更新 `EditorSidePackage/PLAN.md` - 标记任务完成

---

## 实施顺序

建议按以下顺序实施：

```
Phase 1: 基础设施
├── 1.1 Token 类型
├── 1.2 AST 节点
└── 1.3 结果模型

Phase 2: 分析器
├── 2.1 Lexer
└── 3.1 Parser

Phase 3: 执行核心
├── 4.1 SafetyChecker
├── 5.1 ExecutionContext
├── 5.2 Executor
└── 5.3 ReflectionHelper

Phase 4: 集成
├── 6.1 BuiltinVariables
├── 6.2 BuiltinMethods
└── 7.1 ScriptCommands

Phase 5: 测试与文档
├── 8.1 基础测试
├── 8.2 端到端测试
└── 9. 文档更新
```

---

## 预估工作量

| 阶段 | 预估时间 |
|------|----------|
| Phase 1: 基础设施 | 2-3 小时 |
| Phase 2: 分析器 | 4-6 小时 |
| Phase 3: 执行核心 | 4-6 小时 |
| Phase 4: 集成 | 2-3 小时 |
| Phase 5: 测试与文档 | 2-3 小时 |
| **总计** | **14-21 小时** |

---

## 风险与缓解

| 风险 | 影响 | 缓解措施 |
|------|------|----------|
| 反射性能问题 | 执行慢 | 缓存反射结果，预编译常用类型 |
| 语法边界情况 | 解析错误 | 完善测试用例，增量迭代 |
| 安全漏洞 | 恶意脚本 | 严格黑名单，多层检查 |
| Unity API 兼容性 | 不同版本行为不同 | 限制 API 范围，版本检测 |
