# Script Executor 设计文档

## 概述

Script Executor 是一个轻量级的脚本执行引擎，允许 AI Agent 通过简单的 C# 风格语法操作 Unity 场景。使用反射而非动态编译，避免触发 Unity AppDomain 重载。

## 设计目标

1. **安全性** - 不触发 AppDomain 重载,不添加额外依赖
2. **简洁性** - 语法接近 C#, 易于 LLM 生成
3. **可控性** - 只支持预定义的安全操作
4. **可扩展** - 易于添加新命令

## 脚本语法

### 概述
脚本语法是 C# 的简化子集,每行一个语句。

### 支持的语句类型

#### 1. 变量声明与创建对象
```csharp
// 创建空物体
var cube = new GameObject("Cube");

// 创建基础物体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);

// 从路径查找物体
var player = GameObject.Find("Player");

// 查找物体并赋值
var cube = GameObject.Find("Cube");
```

#### 2. 属性访问
```csharp
// 读取属性
transform.position
cube.transform.position
GetComponent<Rigidbody>().mass

// 链式访问
Selection.activeGameObject.transform.position
```

#### 3. 属性赋值
```csharp
transform.position = new Vector3(0, 5, 0);
cube.transform.position = new Vector3(1, 2, 3);
GetComponent<Rigidbody>().mass = 10f;

// 设置多个属性
cube.transform.position = Vector3.zero;
cube.transform.rotation = Quaternion.identity;
```

#### 4. 方法调用
```csharp
// 无参方法
cube.SetActive(true);
cube.SetActive(false);

// 带参方法
cube.AddComponent<Rigidbody>();
cube.AddComponent<BoxCollider>();

// 链式调用
GetComponent<Rigidbody>().AddForce(Vector3.up * 10);
```

#### 5. 组件操作
```csharp
// 添加组件
AddComponent<Rigidbody>();
AddComponent<BoxCollider>();
AddComponent<MeshRenderer>();

// 获取组件
GetComponent<Rigidbody>();
GetComponent<BoxCollider>();

// 检查组件是否存在
HasComponent<Rigidbody>();
```

#### 6. 控制流
```csharp
// if 语句
if (cube != null) {
    cube.SetActive(true);
}

// if-else 语句
if (player != null) {
    player.transform.position = Vector3.zero;
} else {
    Debug.LogWarning("Player not found");
}

// for 循环
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}

// foreach 循环
var bodies = FindObjectsOfType<Rigidbody>();
foreach (var body in bodies) {
    body.mass = 1.0f;
}
```

### 类型系统

#### 基本类型
- `int`, `float`, `bool`, `string`
- `Vector2`, `Vector3`, `Vector4`
- `Quaternion`, `Color`
- `PrimitiveType` (Unity 枚举)

#### 复合类型
- 属性访问链: `transform.position.x`
- 数组初始化: `new int[] {1, 2, 3}`
- 对象初始化: `new Vector3(0, 1, 0)`

### 预定义变量

| 变量 | 类型 | 说明 |
|------|------|------|
| `transform` | Transform | 当前选中物体的 Transform |
| `gameObject` | GameObject | 当前选中物体的 GameObject |
| `Selection` | Selection | Unity 选择 API |
| `Time` | Time | Unity 时间 API |
| `Input` | Input | Unity 输入 API |
| `Physics` | Physics | Unity 物理 API |
| `Debug` | Debug | Unity 日志 API |

### 预定义方法

| 方法 | 说明 |
|------|------|
| `GameObject.Find(string)` | 查找物体 |
| `GameObject.CreatePrimitive(PrimitiveType)` | 创建基础物体 |
| `FindObjectsOfType<Type>()` | 查找所有指定类型物体 |
| `Instantiate(prefab)` | 实例化 Prefab |
| `Destroy(gameObject)` | 销毁物体（延迟销毁） |

> **注意**: `DestroyImmediate()` 是危险方法，不在预定义方法中提供。

## 执行流程

```
┌──────────────┐
│  脚本文本    │
└──────┬───────┘
       │
       ▼
┌──────────────────┐
│  词法分析器      │
│  (Lexer)        │
└──────┬─────────┘
       │
       ▼
┌──────────────────┐
│  语法分析器      │
│  (Parser)        │
└──────┬─────────┘
       │
       ▼
┌──────────────────┐
│  语义分析器      │
│  (Semantic)      │
└──────┬─────────┘
       │
       ▼
┌──────────────────┐
│  执行引擎        │
│  (Executor)     │
└──────┬─────────┘
       │
       ▼
┌──────────────────┐
│  返回结果        │
└──────────────────┘
```

## 安全限制

### 禁止的操作
- 文件操作: `File.*`, `Directory.*`, `FileStream.*`
- 网络操作: `WebClient.*`, `HttpClient.*`, `Socket.*`
- 进程操作: `Process.*`, `ProcessStartInfo.*`
- 反射滥用: `Assembly.*`, `MethodInfo.Invoke` (仅限内部使用)
- 不安全代码: `unsafe`, `fixed`, `DllImport`

### 资源限制
- 执行超时: 5 秒
- 最大循环次数: 10000
- 最大对象创建数: 100

## 返回格式

### 成功
```json
{
  "success": true,
  "result": {
    "message": "Created 3 objects",
    "objects": [
      {"name": "Cube", "path": "Cube", "instance_id": 12345}
    ],
    "output": [
      "var cube = new GameObject(\"Cube\");",
      "cube.transform.position = new Vector3(0, 5, 0);"
    ]
  }
}
```

### 错误
```json
{
  "success": false,
  "error": {
    "line": 3,
    "column": 15,
    "message": "Unknown type 'InvalidType'",
    "code": "var x = new InvalidType();"
  }
}
```

## 文件结构
```
NovaUnityMcpPackage/Editor/Commands/ScriptExecutor/
├── ScriptExecutor.cs      # 主入口
├── Lexer.cs               # 词法分析
├── Parser.cs              # 语法分析
├── Executor.cs            # 执行引擎
├── SafetyChecker.cs       # 安全检查
├── BuiltinFunctions.cs    # 内置函数
└── Models/
    └── ScriptResult.cs    # 结果模型
```

## 示例脚本

### 示例 1: 创建简单物体
```csharp
// 创建一个 Cube 并设置位置
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);
cube.AddComponent<Rigidbody>();
Debug.Log("Created cube at " + cube.transform.position);
```

### 示例 2: 批量操作
```csharp
// 创建 10 个球体
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
    sphere.AddComponent<Rigidbody>();
}
```

### 示例 3: 查找和修改
```csharp
// 查找所有带 Rigidbody 的物体并修改
var bodies = FindObjectsOfType<Rigidbody>();
foreach (var body in bodies) {
    body.mass = 1.0f;
    body.useGravity = false;
}
```

### 示例 4: 条件操作
```csharp
// 查找玩家物体
var player = GameObject.Find("Player");
if (player != null) {
    player.transform.position = Vector3.zero;
    player.SetActive(true);
} else {
    Debug.LogWarning("Player not found");
}
```
