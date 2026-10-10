# UCMD 脚本语言说明

UCMD 是为 AI Agent 的生成和使用特别优化的、语法高度兼容 Unity C# 的脚本语言，专用于在 Unity 编辑器和打包后的 Player 中执行自动化操作、调试等任务。UCMD 为命令式、解释型语言，改完即跑，无需域重载；脚本经沙箱执行——沙箱是安全纵深的一层：名单制防御、非隔离边界，不应执行不可信来源的脚本。

## 概述

UCMD 脚本语言的核心设计理念为：

除了少数例外情况：
- 兼容 C# 语法：适配人类已有知识、LLM 训练语料，无需 LLM 和人类额外学习
- 与 Unity C# 行为一致：同一段代码，在 UCMD 解析器执行，与作为 C# 源码文件的一部分被 Unity 执行，结果应当一致

例外情况详见 [UCMD 与 C# 兼容性说明](CSharpCompatibility.md)。

脚本执行器采用解释执行模式，经过词法分析 → 语法分析 → 安全检查 → 执行四个阶段。脚本运行在沙箱环境中，有超时限制和循环次数限制，确保不会阻塞 Unity 编辑器。

执行完成后，结果包含：
- `total_execution_time_ms`：总执行时间（毫秒）
- `slow_statement_warnings`：慢语句警告列表（超过阈值的语句）
- `return_value`：返回值（最后一个表达式的值）

## 设计目标

### 优势

- **C# 兼容语法**：无需学习新语言，LLM 生成方便，与 Unity C# 代码互通
- **安全沙箱**：禁止危险操作（网络、进程等），文件系统仅允许指定目录内的只读访问
- **批量执行**：一次调用可完成多个操作，效率高
- **可复用**：脚本即代码，可保存为 Addon 复用
- **可调试**：可在 [Script Debugger](ScriptDebugger.md) 中手动运行和调试。系统已拥有基础的调试设施（一次检查多个错误、报错时展示上下文、单步执行、变量监视和行高亮。）
- **部分功能可在运行时执行**：可用于运行时调试、热更新等功能

### 限制

- **无类定义**：不支持自定义类、结构体、接口
- **无闭包**：函数只能访问自己的参数、局部变量和全局（顶层）变量，看不到调用者的局部变量——因此调用链上的父子函数可以放心使用同名局部变量（与 C# 直觉一致）
- **异常处理降级（无真实捕捉）**：`try`/`catch`/`finally`/`throw` **可解析、可执行**，但语义降级——`try` 块按普通块顺序执行，`catch`/`finally` 子句与 `throw` 语句被丢弃（解析时有 `[ScriptExecutor] ... degraded` 警告日志）。try 体内的运行时错误**照常终止脚本**（不会被捕捉）。目的是让 LLM 生成的含 try-catch 脚本免改写直接执行；需要错误恢复时仍应写 `if` 预检
- **类型声明（2026-08 扩展）**：支持 `var`、基本类型关键字（`int`/`float`/`string`/`bool`）、显式类型名，以及**泛型变量声明**（`List<int> l = ...`、`Dictionary<string, int> d`）与**数组类型声明**（`int[] a`、`System.String[] s`，含 `is`/`as` 的 `T[]` 后缀）

### Non-goals（不做的事情）

- **不是完整的 C#**：不追求 100% C# 兼容性，仅覆盖常见编辑器操作场景
- **不支持声明方法、复杂数据结构、模块**：仅支持函数定义（推荐顶层），不支持类方法、Lambda、匿名函数和委托
- **不是通用脚本语言**：专用于 Unity 编辑器场景操作，不具备通用性
- **不追求性能**：脚本主要用于让 LLM 编写并执行以自动化操作 Unity 编辑器，比人工操作快就行
- **不支持复杂类型推断**：泛型、委托等高级特性支持有限

## 基本语法

### 命名空间导入

使用 `using` 指令导入命名空间，避免重复书写完全限定名：

```csharp
// 导入命名空间（必须在脚本顶部）
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// 导入后可使用短名称
var scene = SceneManager.GetActiveScene();
var btn = GetComponent<Button>();
```

**常用命名空间**：
- 默认 `using` 导入（无需显式导入，作用等同 C# using）：`System.Linq`、`UnityEngine`；编辑器下额外默认导入 `UnityEditor`（Player 构建不导入，编辑器 API 在 Player 中本就不可用）
- 其他常用命名空间（`UnityEngine.UI`、`UnityEngine.SceneManagement`、`TMPro`、`System.Collections.Generic` 等）的常用类型经内置短名缓存可达（`Button`/`List<>` 等可直接写），但并非 using 导入
- 编辑器下 `AssetDatabase`、`EditorApplication` 等编辑器 API 短名直达，无需 `using UnityEditor;`（显式写仍被接受，与默认导入去重）；子命名空间类型（如 `UnityEditor.PackageManager.*`）不因此可达，与 C# using 语义一致

### 变量声明

```csharp
// 类型推断（推荐）
var name = "Cube";
var count = 10;
var position = new Vector3(0, 5, 0);

// 内置类型
int health = 100;
float speed = 5.5f;
string message = "Hello";
bool isVisible = true;

// 显式类型（Unity 类型）
GameObject enemy = new GameObject("Enemy");
Button saveBtn = null;
Transform playerTransform = player.transform;
```

**说明：** 分号**严格必需**（2026-10 起，breaking change）：所有简单语句——包括 `using`/`break`/`continue`/`return`/`throw`——必须以 `;` 结束；块结构语句（`if`/`while`/`for`/`foreach`/函数体）由 `{}` 界定，不需要分号。行尾是运算符、`.`、逗号或开括号时表达式跨行延续（换行对词法器就是空白）。缺分号会得到定向报错 `Expected ';' (UCMD requires semicolons after statements …)`，位置指向下一 token（CS1002 风格）并注明语句结束行；其他语法错误不受影响。

### 数据类型

| 类型 | 示例 |
|------|------|
| 整数 | `42`, `0`, `-10` |
| 浮点数 | `3.14`, `2.5f`, `1e10` |
| 字符串 | `"hello"`, `"world\n"` |
| 字符 | `'a'`, `'\n'`（char 字面量） |
| 布尔 | `true`, `false` |
| 空值 | `null` |
| 数组 | `new[] { 1, 2, 3 }`, `new Vector3[] { ... }` |
| 匿名对象 | `new { name = "Player", hp = 100 }` |

### 字符串插值

支持 C# 风格的插值字符串，洞内可以是任意表达式：

```csharp
var name = "Cube";
var x = 3.14159;
Debug.Log($"created {name} at {x}");        // created Cube at 3.14159

// 格式说明符（脱糖为 string.Format）
Debug.Log($"x={x:F2}");                     // x=3.14
Debug.Log($"hex={255:X2}");                 // hex=FF

// 对齐（正数右对齐，负数左对齐）
Debug.Log($"[{x,10:F1}]");                  // [       3.1]

// 字面花括号：'{{' 转义为 '{'
Debug.Log($"{{{name}}}");                   // {Cube}
```

与 C# 的两点差异：

- 插值文本中的转义处理 `\"` 与 `\uXXXX`/`\UXXXXXXXX`（2026-10 起与普通字符串对齐），`\n` 等其他转义保持字面两个字符（需要换行请用 `"\n"` 字符串拼接）
- 单个 `}` 直接是字面量，没有 `}}` 转义（`$"{{{x}}}"` 输出 `{值}}`）

### 转义序列（2026-10）

字符串字面量支持：`\n`、`\t`、`\r`、`\\`、`\"`、**`\uXXXX`**（4 位十六进制 → 单个 UTF-16 码元，代理区码位产出孤立代理项）、**`\UXXXXXXXX`**（8 位 → Unicode 标量值，BMP 外自动成代理对）：

```csharp
Debug.Log("45\u00B0, H\u207A, \u2248 2.67");   // 45°, H⁺, ≈ 2.67
var emoji = "\U0001F600";                       // 😀（Length == 2，代理对）
```

- **未知/无效转义保持宽松**（不报错）：普通字符串吞反斜杠、余下原样（`"\u12G4"` → `u12G4`，位数不足或非十六进制同此）；插值字符串除 `\"` 与 `\u`/`\U` 外连反斜杠原样保留
- **不支持 `\x` 变长转义**（C# 的 `\x` 歧义大，刻意不做）
- 字符字面量支持 `'\u00B0'` 形式（仅 `\uXXXX`；`\U` 产出代理对塞不进单个 char，C# 同样拒绝——保持词法错误）

### 字符字面量

支持 `'x'`、`'\n'`、`'\\'`、`'/'`、`'\u00B0'` 等字符字面量。等价于 C# 的 `char`：

```csharp
var path = "Assets/Foo".Replace('\\', '/');   // '\\' 是 char，等价于 (char)92
var sep = '/';
```

### 数组

```csharp
// 隐式类型数组（推荐）
var positions = new[] { new Vector3(-2, 0, 0), new Vector3(0, 0, 0), new Vector3(2, 0, 0) };
var names = new[] { "RedCube", "BlueCube", "YellowCube" };
var empty = new object[0];

// 显式类型数组
var positions2 = new Vector3[] {
    new Vector3(-10, 0, -10),
    new Vector3(10, 0, -10),
    new Vector3(10, 0, 10),
    new Vector3(-10, 0, 10)
};

// 指定大小的数组
var enemies = new GameObject[5];
var scores = new int[10] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

// 数组访问
var first = positions[0];
var currentName = names[i];

// 在 foreach 中遍历
foreach (var name in names) {
    // ...
}
```

> ✅ **数组类型声明已支持（2026-08）**：`int[] a = new int[]{1,2};`、`string[] names;`（无初始化器为 null）、`System.String[] dotted` 均可。`new T[]{...}` 现在产出强类型 `T[]`（此前为 `object[]`），`Split(new char[]{','})` 等需要具体类型数组的 API 直接可用。带类型声明的裸数组简写 `int[] a = {1,2};` 同样支持（2026-09）。

### 匿名对象

匿名对象用于创建键值对结构，常用于传递参数或组织数据。与 C# 语法完全一致。

```csharp
// 基本用法
var config = new { name = "Player", health = 100, speed = 5.0f };

// 属性使用 `=` 分隔（与 C# 一致）
// 访问属性使用索引器语法 `obj["key"]`
var playerName = config["name"];
var attack = player["stats"]["attack"];
```

**注意事项：**
- 属性用 `=` 或 `:` 分隔均可（`new { name = "x" }` / `new { name: "x" }`；字符串键 `new { "key" = 1 }` 也合法）
- 匿名对象在运行时表示为 `Dictionary<string, object>`
- 访问属性使用索引器语法 `obj["key"]`

### 运算符

```csharp
// 算术运算
var sum = 1 + 2;
var diff = 5 - 3;
var product = 4 * 2;
var quotient = 10 / 2;
var remainder = 7 % 3;

// 一元负号（2026-10）：数值照常；定义了 op_UnaryNegation 的类型直接取反（Vector3/2/4 均支持）
var v = new Vector3(1, 2, 3);
var n = -v;                 // (-1.0, -2.0, -3.0)
// 未定义该运算符的类型（Transform/Quaternion/Color 等）报错，不静默

// 比较运算
var isEqual = a == b;
var isNotEqual = a != b;
var isLess = a < b;
var isLessOrEqual = a <= b;
var isGreater = a > b;
var isGreaterOrEqual = a >= b;

// 逻辑运算
var andResult = true && false;
var orResult = true || false;
var notResult = !true;

// 位运算（2026-09）：| & ^ ~，优先级与 C# 一致（&& < | < ^ < & < ==）
var flags = BindingFlags.NonPublic | BindingFlags.Instance;   // 枚举 flags 组合
var masked = flags & ~BindingFlags.Instance;                  // 掩码清除
var bits = 5 | 3;
// 注：<< >> 移位仍不支持；枚举间 + / - 按 C# 语义保持拒绝

// 自增/自减（语句与表达式位置均可：arr[i++]、var n = count++）
i++;    // 后缀自增
++i;    // 前缀自增
i--;    // 后缀自减
--i;    // 前缀自减

// 类型判断与默认值（2026-08）
var isStr = obj is string;        // is T → bool（null is T 为 false；不支持 is T x 绑定）
var zero = default(int);          // default(T) → 类型默认值
var name = nameof(items);         // nameof(x) → 标识符名字符串（点分名取最后一段）

// 多变量声明（2026-08）
var a = 1, b = 2, c = 3;
int x = 10, y = 20;

// null 条件访问（?.）和 null 合并（?? / ??=）
var name = obj?.name;            // obj 为 null 时返回 null
var comp = obj?.GetComponent<Rigidbody>();  // 泛型方法也支持
var result = value ?? "default"; // value 为 null 时取默认值
x ??= "fallback";                // x 为 null 时才赋值
```

### 类型转换

```csharp
// C 风格强制类型转换（转换失败抛出异常）
var f = 3.14f;
var i = (int)f;           // 3

// 数值类型转换
var d = (double)10;       // 10.0
var l = (long)3.14f;      // 3

// Unity Vector 转换
var v3 = new Vector3(1, 2, 3);
var v2 = (Vector2)v3;     // (1, 2)
var back = (Vector3)v2;   // (1, 2, 0)

// as 类型转换（转换失败返回 null）
var rb = collider as Rigidbody;
var component = obj as Transform;

// 安全转换模式
if (obj as Collider != null) {
    // obj 是 Collider 类型
}
```

**两种转换的区别：**

| 转换方式 | 失败行为 | 适用场景 |
|----------|----------|----------|
| `(Type)expr` | 抛出异常 | 确定类型可以转换时使用 |
| `expr as Type` | 返回 null | 不确定类型，需要安全检查 |

**支持的转换：**
- 数值类型：`int` ↔ `float` ↔ `double` ↔ `long` ↔ `short` ↔ `byte`
- Unity Vector：`Vector2` ↔ `Vector3`
- 引用类型：组件、GameObject 等类型兼容转换
- `IConvertible` 类型：支持 `Convert.ChangeType` 的类型

### 条件表达式

```csharp
// if 语句
if (cube != null) {
    cube.SetActive(true);
}

// if-else 语句
if (count > 0) {
    // ...
} else {
    // ...
}

// 三元条件表达式
var result = x > 0 ? "positive" : "non-positive";
```

### 循环

```csharp
// for 循环
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
}

// foreach 循环
foreach (var item in items) {
    // ...
}

// while 循环
while (count > 0) {
    count--;
}
```

### 对象创建

```csharp
// 创建 GameObject
var cube = new GameObject("Cube");

// 创建 Unity 内置类型
var pos = new Vector3(1, 2, 3);
var rot = new Quaternion(0, 0, 0, 1);
var color = new Color(1, 0, 0, 1);

// 创建泛型类型
var list = new List<string>();
var dict = new Dictionary<string, int>();

// 使用完全限定类型名（避免命名冲突）
var obj = new UnityEngine.GameObject("Test");
```

**类型解析规则：**
1. 优先匹配 `using` 导入的命名空间中的类型
2. 其次匹配常用命名空间（`UnityEngine`, `UnityEngine.UI`, `TMPro` 等）
3. 支持完全限定名（如 `UnityEngine.SceneManagement.SceneManager`）
4. 唯一后缀兜底（2026-10）：裸短名若在全部已加载类型中恰有一个全名以 `.短名`/`+短名` 结尾，直接解析为该类型；多于一个命中（命名空间歧义）则拒绝解析，报错列出全部候选及所在程序集。另见 SKILL.md「项目 C# 互操作」一节（asmdef 不能引用 Assembly-CSharp 的陷阱与 `[UnityUse][asmdef]` 诊断标记）

### 成员访问

```csharp
// 属性访问
transform.position
cube.transform.position.x

// 静态属性访问
Color.red
Vector3.zero
Time.deltaTime
```

### 方法调用

```csharp
// 实例方法
cube.SetActive(true);
cube.AddComponent<Rigidbody>();

// 泛型方法
GetComponent<Rigidbody>();
cube.GetComponent<MeshRenderer>();

// 静态方法
GameObject.Find("Main Camera");
Shader.Find("Standard");

// 使用类型关键字的静态方法（小写类型名也支持）
string.Format("{0} + {1} = {2}", 1, 2, 3);  // 返回 "1 + 2 = 3"
int.Parse("42");                             // 返回 42

// 可选参数（未提供的参数使用默认值）
var ray = camera.ScreenPointToRay(position);  // 第三个参数 camera 使用默认值

// 枚举参数（支持 int 或 string）
cube.GetComponent<Renderer>().shadowCastingMode = 2;      // 使用 int
cube.GetComponent<Renderer>().shadowCastingMode = "On";   // 使用 string

// 扩展方法（需先 using 扩展方法所在的命名空间）
using System.Linq;
var count = items.Count();                // LINQ Count 扩展方法
var first = items.FirstOrDefault();        // LINQ FirstOrDefault
```

**参数解析规则：**
- 可选参数：未提供时使用方法的默认值
- 枚举参数：支持 `int` 索引或 `string` 名称

**静态 API 的泛型形式（2026-10 实测全量可用）**——`Object.FindObjectOfType<T>()` / `FindObjectsOfType<T>()`、`ScriptableObject.CreateInstance<T>()`、`EditorGUIUtility.GetBuiltinResource<T>()` 等均支持泛型调用，类型实参**含点分形式**：

```csharp
var dir = FindObjectOfType<ATPSynthaseDemo.CameraDirector>();   // 点分类型实参 OK
using ATPSynthaseDemo;
var dir2 = FindObjectOfType<CameraDirector>();                  // using + 短名 OK
var all = FindObjectsOfType<CameraDirector>();
var data = ScriptableObject.CreateInstance<MyScriptableData>();
```

注意：这些方法的**裸点分实参形式**（`FindObjectOfType(ATPSynthaseDemo.CameraDirector)`）不支持——裸类型名实参仅 `GetComponent`/`AddComponent` 等内置包装函数解包（见类型定界表）。

**扩展方法：**
- 扩展方法定义在 `using` 导入的命名空间中的静态类内，与 C# 行为一致
- 调用语法与实例方法相同，解析器在实例方法查找失败后自动搜索扩展方法
- 第一个参数（`this` 修饰的参数）自动绑定为目标对象，无需显式传入
- 支持泛型扩展方法（如 `GetComponent<T>()`）
- 搜索范围限于脚本中 `using` 导入的命名空间

### 函数定义

支持顶层函数定义，用于封装可复用逻辑。语法类似 C# 的静态方法声明。

```csharp
// 基本函数定义和调用
void CreateCube(string name, float x, float y, float z) {
    var go = new GameObject(name);
    go.transform.position = new Vector3(x, y, z);
}

var a = CreateCube("A", 0, 1, 0);
```

**返回类型位置（2026-10 批次二）**：三种形态等价可解析——C# 风格类型在前、`function` 关键字（返回类型在关键字后）、裸 `function`：

```csharp
float Scale(float x) { return x * 2; }          // C# 风格（推荐）
function float Scale(float x) { return x * 2; } // function + 返回类型
function Scale(x) { return x * 2; }             // 无类型标注（参数与返回类型均为装饰性）
```

**参数规则：**
- 类型标注支持：关键字类型（`int`、`float`、`string`、`bool`）、任意标识符类型（`GameObject`、`Vector3`、自定义类型名）、泛型类型（`List<string>`）、点分隔类型（`UnityEngine.Vector3`）
- 类型标注为装饰性，运行时忽略

**返回值：**
- 返回类型声明为装饰性（`void` 关键字或任意类型标识符），运行时忽略
- 函数体中使用 `return` 语句返回值；

**特性：**
- 支持前向引用（函数可在定义之前调用）
- 支持递归（调用深度上限 50 层）
- 用户函数优先级高于内置全局函数
- 函数不能重复定义

**限制：**
- 函数声明不能带访问修饰符（`public`/`private`/`static` 等直接报语法错误）；返回类型与参数类型标注则是支持的
- 函数体内也可以定义函数（会注册为全局函数，但注册发生在外层函数**执行时**——外层未执行前不可调用，因此推荐一律顶层定义）
- 函数作用域是隔离的：只能访问自己的参数/局部变量与全局（顶层）变量，看不到调用者的局部变量；调用链上的父子函数各自声明同名局部变量（如各写 `for (var i ...)`)完全合法
- 不支持 `yield`、异步、`out`/`ref` 参数

与 C# 的差异详见 [CSharpCompatibility.md 第 14 节](CSharpCompatibility.md)。

### 属性赋值

```csharp
cube.transform.position = new Vector3(0, 5, 0);
cube.name = "NewName";
renderer.material.color = Color.red;
```

> **Prefab 实例提示**：编辑器非 Play 模式下，对 Unity 对象序列化字段的赋值（含 `PropUtils.SetProperty`）走 `SerializedObject`。若目标是场景中的 prefab 实例，写入会在 Console 输出一条 `[PropUtils] prefab override created/updated: '<属性>' on '<对象>' ...` 日志（可通过 `get_logs --filter` 读取），说明本次赋值使实例偏离 prefab 源（`created` = 新增偏离，`updated` = 该属性本已偏离）。注意：写回与源一致的值并**不会**自动移除 override（SerializedObject 的 Apply 不做该清理），需要还原时用 `PrefabUtility.RevertPrefabInstance`（或 Inspector 右键 Revert）；查询现有 override 用 `get_object` 的 `include_prefab_overrides`；整体应用到 prefab 用 `PrefabUtility.ApplyPrefabInstance`。

## 内置变量

| 变量 | 类型 | 说明 |
|------|------|------|
| `gameObject` | GameObject | 上下文物体（通过 `context_object_path` 指定） |
| `transform` | Transform | 上下文物体的 Transform |

## 内置函数

| 函数 | 说明 |
|------|------|
| `print(message)` / `log(message)` | 输出日志到结果区（result.output），并同步写 `Debug.Log`（2026-09 起双通道，`get_logs` 可查） |
| `warn(message)` | 输出警告日志 |
| `error(message)` | 输出错误日志 |
| `parseJson(jsonString)` | 解析 JSON 字符串，返回 `Dictionary`/`List`/原始值 |
| `dump()` | 输出当前所有变量的值 + 源代码上下文，用于调试 |
| `dump(expr)` | 输出指定表达式的值 + 源代码上下文 |
| `dump(expr1, expr2, ...)` | 输出多个表达式的值（带变量名）+ 源代码上下文 |
| `Schedule(spec)` | **Editor only** 登记触发规则（延时/帧号/条件 → 原子动作序列），返回规则 id，详见下节 |
| `CancelRules(names或ids)` / `CancelRules()` | **Editor only** 取消规则（按名字/id；无参清除全部），返回取消数 |
| `ListRules()` | **Editor only** 返回活跃规则的 JSON 快照 |

### 类型诊断函数

用于排查类型解析问题（如 `GetComponent<T>()` 报"无法解析类型"）。所有函数返回字符串或字符串列表，不返回 `Type` 对象。

| 函数 | 说明 |
|------|------|
| `findType(name)` | 按短名或全名查找类型，返回完全限定名（`FullName`）**字符串**；未找到返回 `null` |
| `getType(name)` | 同 `findType` 的查找逻辑，但返回**真实的 `System.Type` 实例**（未找到返回 `null`），可直接 `.GetProperty(...)` / `.GetField(...)`。要拿全名字符串才用 `findType` |
| `canResolveType(name)` | 检查沙箱能否解析此类型名，返回 `true`/`false`（与 `GetComponent<T>()` 使用的解析逻辑一致） |
| `listAssemblies()` | 列出所有已加载的程序集名称，返回字符串列表 |
| `listTypesInAssembly(asmName, pattern?)` | 列出指定程序集中匹配的类型全名。`pattern` 支持 `*` 通配，结果上限 100 条 |

```csharp
// 诊断流程：当 GetComponent<T>() 报"无法解析类型"时
var fullName = findType("CastScreenButton");
var t = getType("CastScreenButton");   // System.Type 本体：t.GetProperty("x") 可直接用
print(fullName);  // 如 "Modules.CastScreen.CastScreenButton"

if (!canResolveType("CastScreenButton")) {
    print("沙箱无法解析，需用全名或加 using");
}

// 探索程序集内的类型
foreach (var n in listTypesInAssembly("Assembly-CSharp", "*Button*")) {
    print(n);
}
```

### parseJson

解析 JSON 字符串，递归转换为 UCMD 原生类型：

| JSON 类型 | UCMD 类型 |
|-----------|-----------|
| Object | `Dictionary<string, object>` |
| Array | `List<object>` |
| String | `string` |
| Integer | `int`（或 `long`） |
| Float | `double` |
| Boolean | `bool` |
| Null | `null` |

```csharp
var data = parseJson("{\"name\":\"Hero\",\"level\":10}");
print(data.name);        // Hero（点号语法）
print(data["level"]);     // 10（索引器语法）
print(data.nested.key);   // 嵌套访问

var arr = parseJson("[1, 2, 3]");
print(arr[0]);            // 1
foreach (var item in arr) { print(item); }

// 与文件读取配合
var content = System.IO.File.ReadAllText("Assets/config.json");
var config = parseJson(content);
print(config.someKey);
```

注意：当 JSON key 是 UCMD 关键字（如 `int`、`float`、`bool`、`null`）时，必须使用索引器语法 `data["int"]`，不能用点号语法。

### 触发规则：Schedule / CancelRules / ListRules（Editor only）

登记"当 X 成立时，原子执行一串动作并留下可轮询证据"的规则。触发器与动作都在 **Unity 主线程逐帧判定**，锚点在登记时刻由服务端快照——脚本的执行时机即锚点，agent 的轮询延迟不影响触发精度。触发时输出 marker 日志 `[UnityUse] ===== <规则名>: {结果 JSON} =====`，用 `get_logs --filter <规则名>` 轮询终态。

```csharp
// 进入 play 后第 5 秒暂停编辑器并停止采样、分析 Profiler 数据
// （操作与登记同上下文 = 零窗口期锚点）
var stress = new GameObject("Stress");
// ... 生成负载 ...

Schedule(new {
    name = "sample_5s",
    anchor = "play_start",
    trigger = new { type = "delay_seconds", value = 5.0 },
    actions = new object[] {
        "pause_editor",
        "profiler_stop",
        new { type = "profile_analyze", dump_path = ".unityuse/profiles/sample.txt" }
    }
});
```

**触发器**（`trigger`）：

| type | 判定 | 说明 |
|------|------|------|
| `delay_seconds` | `Time.time - 锚点 >= value` | 游戏时间（受 timescale 影响，仅 play 中推进） |
| `delay_realtime` | 墙钟 >= value | 不受 timescale 影响，任何模式可用 |
| `delay_frames` | `帧数差 >= value` | 帧边界精确 |
| `frame_index` | `Time.frameCount >= value` | 当前域的绝对帧号（注意：编辑器的帧计数器随域重载归零） |
| `condition` | UCMD bool 表达式为真 | `expr` 必填；`every_frames` 节流求值；`expire_frames` 超时保护（到期未触发按失败终结） |

**锚点**（顶层 `anchor` 字段，默认 `"registration"`）：`"play_start"` 用 EnteredPlayMode 快照——晚登记不影响"play 第 X 帧/X 秒"语义；目标已过则登记立即报错（换更大的目标重试），不会静默错过。

**动作**（`actions`，字符串简写或对象）：`pause_editor`（`value` 默认 true）、`stop_play`、`profiler_record`（`session_file` 给路径则录 .data 文件——需 Unity 2023.1+，旧版本自动降级内存缓冲并在 marker 里注明；不给路径为内存缓冲模式）、`profiler_stop`、`profile_analyze`（`frames`/`top`/`dump_path`，同 profile_analyze 命令）、`run_script`（`code`）、`schedule`（`spec` 嵌套登记下一条规则，时间线编排）、`log`（`message`/`level`）。

**其他字段**：`repeat = { interval_frames, count }` 触发后冷却重判（count>0 为总次数上限，默认一次性）；`on_error = "abort_rest"|"continue"` 动作失败策略（默认中止剩余动作）。同名规则**替换**（幂等重跑语义）。规则表镜像 `SessionState`，域重载后恢复；条件表达式在登记时即做 parse + 安全检查，错误当场抛出。

```csharp
// 条件式：帧耗时超过 40ms 时暂停并定格取证
Schedule(new {
    name = "catch_spike",
    trigger = new {
        type = "condition",
        expr = "Time.deltaTime > 0.04",
        every_frames = 5,
        expire_frames = 3000
    },
    actions = new [] { "pause_editor", "profiler_stop" }
});

// 查询与取消
print(ListRules());
CancelRules("catch_spike");
```

## 内置 Editor 工具类

脚本可使用 `PropUtils` 工具类来访问、修改包括标注为 `[SerializeField]` 的私有字段在内的序列化字段，可用于配置 Inspector 中暴露的参数。

> **命名空间**：`PropUtils`、`DebugUtils` 和 `TmpUtils` 都是 UCMD 的**隐式类型别名，可直接使用，无需 `using`**（也可写完全限定名 `UnityUse.Editor.PropUtils` / `UnityUse.Runtime.DebugUtils` / `UnityUse.Runtime.TmpUtils`）

### PropUtils 方法

| 方法 | 说明 |
|------|------|
| `PropUtils.SetProperty(target, propertyPath, value)` | 设置序列化属性值 |
| `PropUtils.GetProperty(target, propertyPath)` | 获取序列化属性值 |
| `PropUtils.HasProperty(target, propertyPath)` | 检查属性是否存在 |
| `PropUtils.GetPropertyType(target, propertyPath)` | 获取属性类型名称 |

### 使用示例

```csharp
// 添加 using 语句（或使用完全限定名 UnityUse.Editor.PropUtils）
using UnityUse.Editor;

// 获取组件并设置序列化字段
var player = Find("/Player").GetComponent<PlayerController>();

// 设置值类型字段
PropUtils.SetProperty(player, "moveSpeed", 10.0f);
PropUtils.SetProperty(player, "maxHealth", 100);
PropUtils.SetProperty(player, "isInvincible", true);

// 设置引用字段
var target = Find("/Enemy");
PropUtils.SetProperty(player, "target", target);

// 设置枚举字段（支持 int 或 string）
PropUtils.SetProperty(player, "difficulty", 2);
PropUtils.SetProperty(player, "difficulty", "Hard");

// 设置嵌套字段
PropUtils.SetProperty(player, "config.attackDamage", 25.5f);

// 读取属性值
var speed = PropUtils.GetProperty(player, "moveSpeed");
print($"Current speed: {speed}");

// 检查属性是否存在
if (PropUtils.HasProperty(player, "specialAbility")) {
    PropUtils.SetProperty(player, "specialAbility", true);
}
```

### 支持的属性类型

- 基本类型：`int`, `float`, `bool`, `string`
- 向量类型：`Vector2`, `Vector3`, `Vector4`
- 其他类型：`Color`, `Quaternion`, `Rect`, `Bounds`, `AnimationCurve`
- 整数向量：`Vector2Int`, `Vector3Int`, `BoundsInt`
- 枚举：支持 `int` 索引或 `string` 名称
- 引用：`GameObject`, `Component`, `Material` 等 `UnityEngine.Object` 子类

### 注意事项

- 仅在 Unity 编辑器模式下可用
- 修改会自动注册到 Undo 系统，支持撤销
- 无法设置 `readonly` 或非序列化字段

## 内置运行时工具类

### DebugUtils 方法

> **命名空间**：使用前需添加 `using UnityUse.Runtime;` 或使用完全限定名 `UnityUse.Runtime.DebugUtils`

`DebugUtils` 是运行时调试工具类，使用反射获取对象的内部状态（包括私有字段）。与 `PropUtils` 不同，本类可用于任何 C# 对象，不限于 Unity.Object。

| 方法 | 说明 |
|------|------|
| `DebugUtils.GetFieldValue(obj, fieldName)` | 获取字段值（包括私有字段） |
| `DebugUtils.SetFieldValue(obj, fieldName, value)` | 设置字段值（谨慎使用） |
| `DebugUtils.HasField(obj, fieldName)` | 检查字段是否存在 |
| `DebugUtils.GetFieldNames(obj)` | 获取所有字段名称 |
| `DebugUtils.GetPropertyValue(obj, propertyName)` | 获取属性值 |
| `DebugUtils.SetPropertyValue(obj, propertyName, value)` | 设置属性值 |
| `DebugUtils.GetPropertyNames(obj)` | 获取所有属性名称 |
| `DebugUtils.HasMethod(obj, methodName)` | 检查方法是否存在 |
| `DebugUtils.GetTypeSummary(obj)` | 获取类型信息摘要 |
| `DebugUtils.Dump(obj, maxDepth, includeProperties)` | 将对象状态转储为格式化字符串 |

### 使用示例

```csharp
// 添加 using 语句（或使用完全限定名 UnityUse.Runtime.DebugUtils）
using UnityUse.Runtime;

// 获取任意对象的私有字段值
var player = GameObject.Find("Player").GetComponent<PlayerController>();
var privateSpeed = DebugUtils.GetFieldValue(player, "moveSpeed");
print($"Private moveSpeed: {privateSpeed}");

// 设置私有字段（谨慎使用）
DebugUtils.SetFieldValue(player, "moveSpeed", 15.0f);

// 检查字段是否存在
if (DebugUtils.HasField(player, "secretBonus")) {
    print("Player has secret bonus!");
}

// 获取所有字段名称
var fields = DebugUtils.GetFieldNames(player);
print($"Player fields: {string.Join(\", \", fields)}");

// 获取类型信息摘要
var summary = DebugUtils.GetTypeSummary(player);
print($"Type: {summary.TypeName}, Base: {summary.BaseType}");
print($"Fields: {summary.FieldCount}, Properties: {summary.PropertyCount}");

// 转储对象完整状态（用于深度调试）
var dumpResult = DebugUtils.Dump(player, maxDepth: 2);
print(dumpResult);
```

### PropUtils vs DebugUtils

| 特性 | PropUtils | DebugUtils |
|------|-----------|------------|
| 适用对象 | 仅 Unity.Object | 任意 C# 对象 |
| 访问方式 | SerializedObject | 反射 |
| Undo 支持 | ✅ 支持 | ❌ 不支持 |
| 运行时可用 | ❌ 仅编辑器 | ✅ 可用 |
| 主要用途 | 配置 Inspector 属性 | 运行时调试/检查 |

### TmpUtils 方法

> **命名空间**：隐式类型别名（无需 `using`），完全限定名 `UnityUse.Runtime.TmpUtils`

`TmpUtils` 是 TMP 感知的 UI 文本/控件工具：对 TMP 程序集做字符串反射探测（零编译期依赖），路由判定为 `TmpRenderable`（TMP 程序集在 **且** `TMP_Settings.defaultFontAsset` 非空——Essentials 未导入时 TMP 文本不渲染，一律回落 legacy）。运行时常驻（player 可用），失败显式抛错。

| 方法 / 属性 | 说明 |
|------|------|
| `TmpUtils.TmpAvailable` | TMP 程序集是否存在（不代表可渲染） |
| `TmpUtils.TmpRenderable` | 路由判定：程序集在且默认字体资产非空 |
| `TmpUtils.AddText(go, text [, fontSize] [, align, color])` | 新建文本组件，`TmpRenderable` 时 TMP 优先、legacy 兜底；重载按参数个数解析 |
| `TmpUtils.AddTmpText(go, text, fontSize, align, color)` | 强制创建 TextMeshProUGUI（Essentials 缺失时结构照建但不渲染） |
| `TmpUtils.AddLegacyText(go, text, fontSize, align, color)` | 强制创建 legacy Text（显式设内置字体） |
| `TmpUtils.ReplaceWithTmp(legacyText)` | 把 legacy Text 替换为 TMP 并保持 text/字号/颜色/对齐/样式/换行/bestFit；不可渲染时抛错 |
| `TmpUtils.CreateButton(res)` / `CreateDropdown(res)` / `CreateInputField(res)` | 复合控件工厂路由：可渲染走 TMP_DefaultControls，否则 uGUI DefaultControls；参数仍是 `DefaultControls.Resources` |

```csharp
// 按可用性创建文本（TMP 工程 → TextMeshProUGUI，无 TMP 工程 → Text）
var label = TmpUtils.AddText(go, "Score: 0", 18, TextAnchor.MiddleLeft, Color.white);

// 把旧 legacy 按钮的 Text 换成 TMP（保持设定；仅限无人引用的朴素标签）
var btn = GameObject.Find("Canvas/Button");
var oldTxt = btn.GetComponentInChildren<Text>();
if (oldTxt != null) TmpUtils.ReplaceWithTmp(oldTxt);

// 控件工厂路由（内部文字组件随之切换到 TMP / legacy）
var go = TmpUtils.CreateButton(res);
```

> ⚠️ **替换顺序陷阱**：TextMeshProUGUI 与 legacy Text 不能共存——对已含 Text 的 GameObject 先 `AddComponent<TMP>` 会得到 null（TMP 组件自毁）。`ReplaceWithTmp` 已内置「先删后加 + 设定先行捕获」；自己写脚本时同理。InputField/Dropdown 的 textComponent/captionText 引用不能逐组件替换，须整体换工厂。

## 注释

```csharp
// 单行注释

/*
 * 多行注释
 */
```

## 程序集与类型访问范围

UCMD 是**解释执行**（反射），不是编译到某个固定程序集——脚本可以访问**运行时已加载的所有程序集**中的类型，包括：

- **UnityEngine**：`GameObject`, `Transform`, `Camera`, `Vector3` 等
- **UnityEditor**（仅 Editor 环境）：`Selection`, `AssetDatabase` 等
- **项目程序集**：`Assembly-CSharp` 及自定义 asmdef 程序集
- **Package 程序集**：只要 Package 已被加载（如 Cinemachine、TextMeshPro、URP 等），其类型即可直接用短名或全名访问

```csharp
// 第三方 Package 类型可直接用（前提：Package 已安装并加载）
var vc = cam.GetComponent<CinemachineVirtualCamera>();
var composer = vc.GetCinemachineComponent<CinemachineComposer>();
```

使用要点：

- **方法/属性名必须与 C# API 完全一致**（大小写敏感）。写错名字会得到 `Method not found` / `Member not found` 错误——此时先用 `listTypesInAssembly` / `findType` 确认类型名，再核对 API 文档中的准确拼写
- **只能访问 public 成员**。私有/受保护成员（含 `[SerializeField]` 私有字段）用 `PropUtils.GetProperty/SetProperty`（Editor）或 `DebugUtils`（只读）
- **类型解析失败时**（如 `GetComponent<T>()` 报"无法解析类型"）：用 `findType(name)` 查全名，或加 `using` 指令，见下方"类型诊断函数"
- **探索可用类型**：`listAssemblies()` 列程序集，`listTypesInAssembly(asm, "*关键词*")` 列类型，`findType(name)` 查全名

> 注意：类型可访问 ≠ 方法可调用。部分类型的部分 API 受安全沙箱限制（见"安全限制"）。

## 安全限制

### 安全模型（如实声明）

UCMD 沙箱是**名单制纵深防御，不是隔离边界**：

- **承诺**：已知危险能力类目一律拒绝。拦截分两层——静态层（`SafetyChecker`）看源码里写的名字，运行时层（`RuntimeTypeGuard`）看实际解析出的真实类型（别名、`getType`、返回值链、基类链/派生类都收口）。文件访问仅 `File`/`Directory` 只读白名单且限制路径。拒绝消息附变通指引（改用 agent 自己的 host 侧工具 / 把链接放进回复 / 请用户手工执行）。
- **不承诺**：黑名单无法穷尽 .NET/Mono/Unity 的 API 面，名单之外的未知危险成员**理论上可达**。名单随安全审计持续演进（2026-10 两轮审计各封掉一批逃逸向量），因此这里按类目声明、不做完备性承诺。发现逃逸向量欢迎报告。
- **边界**：脚本以编辑器进程权限运行，**不要对不可信来源的 UCMD 脚本直接执行**；持有敏感凭据的环境请自行权衡。Release Player 构建更严（非公共成员读禁用、DebugUtils 编译期整类剔除）。

另见 execute_script 层约束（[Tools 文档](Tools.md)）：`args` 键必须由脚本 `@param` 声明（防注入）；`script_path` 必须位于工程根内；`delete_on_success` 仅删工程内 `*.ucmd`。

### 被拦截的类目（代表例，非完备清单）

- **文件系统（流类型）**：`System.IO` 实例面全禁——`FileInfo`/`DirectoryInfo`/`FileStream`/`StreamReader`/`StreamWriter`/`BinaryReader`/`BinaryWriter` 及一切 `Stream` 派生类型；`File`/`Directory` 仅只读白名单（见下节）
- **网络出网**：`System.Net` 全族（`WebClient`/`HttpClient`/`Socket`/`TcpClient`/`UdpClient`/`HttpWebRequest` 等）、`UnityEngine.Networking`（`UnityWebRequest`）、`System.Media.SoundPlayer`
- **线程/阻塞调用**：`Thread`、`Monitor`、同步原语（`Mutex`/`Semaphore`/`WaitHandle` 族等，短名/全名都拦）；`System.Threading.Tasks.Task` 仅拦全限定名（短名 `Task` 常是游戏项目任务系统的自有类）。UCMD 在编辑器主线程执行，阻塞调用会冻结编辑器且协作式超时无法触发——**等待请拆分多次 CLI 调用**（Bash `sleep`，期间编辑器照常运行、帧照常推进）
- **进程/系统**：`Process`/`ProcessStartInfo`/`EventLog`/`PerformanceCounter`、`AppDomain`/`Activator`/`Delegate`、`System.Environment`（整类型，含 `Exit`/`UserName`）、注册表（`Microsoft.Win32`）
- **进程衍生成员**：`Application.OpenURL`、`EditorUtility.RevealInFinder`/`OpenWithDefaultApp`、`EditorApplication.OpenProject`、`EditorSceneManager.OpenProject`
- **编辑器杀伤**：`EditorApplication.Exit`（杀编辑器进程）、`EditorUtility.DisplayDialog`/`DisplayDialogComplex`/`DisplayDialogManual`（模态冻结主线程）
- **原生/代码生成**：`IntPtr`/`UIntPtr`、`System.Runtime.InteropServices`、`System.Reflection.Emit`、`Assembly` 装载
- **JSON 类型注入**：Newtonsoft `TypeNameHandling`/`TypeNameAssemblyFormat`（`$type` 载荷可实例化任意类型）
- **危险 Unity API**：`ExecuteMenuItem`、`OpenFile`/`SaveFile`/`SaveFilePanel`/`OpenFilePanel`/`OpenFolderPanel`
- **资源操作**：`UnloadUnusedAssets`

权威名单在代码（`SafetyChecker` 与 `RuntimeTypeGuard` 的封禁表），随审计演进；上表给 agent 的用途是"别往这些方向写脚本"，不是保证表外一切安全。

### 反射能力边界（2026-09 能力分面）

**读侧放行**——`typeof(T)`、`GetType()`、`GetField(s)/GetProperty(s)/GetMethod(s)` 等元数据 API、`FieldInfo/PropertyInfo.GetValue` 与反射对象的只读成员（`Name`/`FieldType` 等）。**写侧与调用拦截**——`SetValue`、`MethodInfo.Invoke`、`Type.InvokeMember`、`Assembly` 装载（含 `typeof(X).Assembly.Load(...)` 绕行）。**写入的正确方式**：

```ucmd
PropUtils.SetProperty(light, "m_Intensity", 5);  // Unity 对象+序列化字段：Editor，Undo+持久化
DebugUtils.SetFieldValue(mgr, "_cache", v);      // 纯 C# 对象/非序列化字段/Player（失败抛错）
var f = light.GetType().GetField("m_Intensity"); // 读反射直接可用
var cur = f.GetValue(light);
log(DebugUtils.Dump(light));                     // 便捷转储（递归+循环引用保护）
```

裸写序列化字段会在下次序列化回写时静默回滚（内存镜像 ≠ 序列化数据），这是写路由存在的原因；编辑器非播放模式下 DebugUtils 对此有警告日志。

### 文件系统只读白名单

`System.IO.File` 和 `System.IO.Directory` 的以下只读方法已开放，路径限制在以下目录内：
- 工程根目录（`Assets`/`Packages` 的上级目录）
- `Application.dataPath`
- `Application.persistentDataPath`
- `Application.streamingAssetsPath`
- `Application.temporaryCachePath`

**File 允许的方法：**
`ReadAllText`, `ReadAllLines`, `ReadAllBytes`, `ReadLines`, `Exists`, `GetAttributes`, `GetCreationTime`, `GetLastWriteTime`, `GetLastAccessTime`

**Directory 允许的方法：**
`Exists`, `GetFiles`, `GetDirectories`, `EnumerateFiles`, `EnumerateDirectories`, `GetParent`, `GetFileSystemEntries`

白名单之外的方法（包括 Async 版本、写操作、流操作等）一律拒绝。

## 执行限制

脚本执行器有以下限制，可在 Unity 编辑器的 Control Panel 中配置：

| 限制项 | 默认值 | 说明 |
|--------|--------|------|
| 超时时间 | 5000ms | 脚本执行的最大时间 |
| 最大循环次数 | 10000 | `for`/`foreach`/`while` 共享累计，超过抛 `Loop iteration limit exceeded` |
| 最大对象创建数 | 512 | 按脚本计，**只计 UnityEngine.Object 派生实例**（GameObject/Component/资产对象——2026-10 批次二口径修正：`new Vector3`/`new Color` 等值类型临时量不计，逐像素纹理重写不再触线）；超出报错并附当前计数、上限与两条出路（请求用户在 Control Panel 提额 / 分批执行）。分配洪水另由循环迭代上限兜底 |
| 函数调用深度 | 50 | 防止无限递归 |
| 慢语句阈值 | 100ms | 超过此阈值的语句会产生警告（0 表示禁用） |

配置会持久化保存，重启 Unity 后保持。

## 语言限制

UCMD 是 C# 语法的子集，出于安全、实现复杂度和单线程执行模型考虑，不支持以下 C# 特性。LLM 在生成脚本时应主动避免，改用替代方案。

> **为什么报错信息不友好**：未注册的关键字（如 `try`/`switch`/`lock`）会被词法分析器当作普通标识符（变量名），因此错误通常表现为 `Unexpected token: {X}` 或 `Variable 'try' is not declared`，而非"不支持该特性"。脚本执行后会附带 `llm_hints` 字段提示常见错误模式。

### 变量遮蔽禁止

UCMD 禁止在嵌套作用域中声明与外层作用域同名的变量：

```ucmd
var x = 1;
{
    var x = 2;  // ❌ 错误：Variable 'x' is already declared in an outer scope and cannot be redeclared.
}

// ✅ 正确：使用不同的变量名
var y = 1;
{
    var z = 2;
}
```

### 不支持（或降级支持）的 C# 特性清单

| 特性 | 状态 | 说明与替代方案 |
|------------|---------|---------|
| **try-catch / throw** | **降级支持** | 可解析执行：`try` 块按普通块运行，`catch` 被丢弃（有降级警告日志）、异常照常终止脚本；**`finally` 是真语义**——try 块正常完成、出错或控制流穿透时均执行。需要错误恢复时提前用 `if` 判断（如 `File.Exists` 先判断再读） |
| **Lambda 表达式（`=>`）** | 不支持 | `=>` 被切成 `=` + `>`，导致语法错乱。提取为顶层函数，或用显式 `for`/`foreach` 循环 |
| **LINQ 带 Lambda 方法** | 同上（`Where(x => ...)`/`Select(x => ...)` 不可用） | 无参 LINQ（`First`/`Count`/`Reverse` 等）可用；筛选/映射用循环 |
| **async / await** | `await` 被当变量名 | UCMD 同步执行，无需异步；用协程或回调 |
| **switch 语句** | `Variable 'switch' is not declared` | 用 `if` / `else if` / `else` 链 |
| **lock 语句** | `Variable 'lock' is not declared` | UCMD 单线程执行，无需同步锁 |
| **嵌套函数（局部函数）** | 能解析也能执行（外层函数执行后注册为全局函数），但注册时机依赖外层调用，容易误判 | 推荐一律提取为顶层函数 |
| **访问调用者的局部变量** | 函数作用域隔离：只能读自己的参数/局部量与全局（顶层）变量，调用链父子函数同名局部变量互不冲突 | 需要的数据通过参数传入、结果用返回值带出 |
| **数组类型声明** | **已支持（2026-08）**：`int[]`、`System.String[]`（含 is/as 的 `T[]` 后缀） | — |
| **is 运算符（不带变量绑定）** | **已支持（2026-08）**：`obj is T` 返回 bool（`null is T` 为 false）。带绑定的模式匹配（`obj is T x`）仍不支持 | 模式匹配用 `var t = obj as T; if (t != null) ...` |
| **位运算符 `& \| ^ ~`** | **已支持（2026-09）**：优先级与 C# 一致（`&& < \| < ^ < & < ==`）；枚举按底层类型计算后回填、整数正常、浮点操作数报错；`枚举 \| 整数` 放宽可用（C# 需显式转换） | `<< >>` 移位仍不支持；枚举间 `+`/`-` 按 C# 语义保持拒绝（先 `(int)` 转换） |
| **typeof 运算符** | **已支持（2026-09）**：`typeof(T)` 返回 `System.Type` 实例，读反射链（`.GetFields()`/`.GetField("n", BindingFlags.NonPublic)`/`.Name`）直接可用；写/Invoke 仍被拦截（见"反射操作"行） | 实例的类型用 `obj.GetType()` |
| **对象 / 集合初始化器**（`new T { X = 1 }`、`new List<int> { 1, 2 }`） | **已支持（2026-09）** | — |
| **命名参数**（`Foo(arg: 1)`） | `Unexpected token: ':'` | 按位置传参 |
| **泛型类型声明**（含点分基名） | **已支持（2026-08）**：`List<int> l`、`Dictionary<string, int> d`、`System.Collections.Generic.List<int> l` 均可 | — |
| **纯点分类型声明**（`UnityEngine.UI.Button b`、`TMPro.TMP_Text t`） | **不支持（2026-10 实测定界）**：声明语句报 `Unexpected token: '<命名空间段>'`；泛型后缀是判别因素（上行走通、本行失败）。点分名在**表达式位**正常（`GetComponent(TMPro.TMP_Text)`、`new UnityEngine.Vector3(...)`）；**函数参数标注**接受点分（装饰性） | `var` + 右侧表达式；或 `using` + 短名；或泛型形式 |
| **静态方法的裸点分类型实参**（`FindObjectOfType(X)`、`CreateInstance(X)`） | **不支持**：裸类型名实参仅内置包装函数（`GetComponent`/`AddComponent`）解包 TypeReference；原生静态方法期望 `System.Type` 不解包（2026-10 评测实测，报错已改为指路文案） | 泛型形式 `X<T>()`（含点分实参）或 `X(typeof(T))` |
| **foreach 非可迭代对象**（`foreach (Transform x in someGameObject)`） | **报错（2026-10）**：与 C# 一致（CS1579 的运行时等价）——集合既不实现 IEnumerable 也无公开无参 `GetEnumerator` 时报错并指向 `.transform` / `GetComponents<T>()`；此前是静默迭代零次的 no-op | 迭代子物体用 `<gameObject>.transform`；组件用 `GetComponents<T>()` |
| **foreach 循环变量类型标注不匹配**（`foreach (Transform c in stringList)`） | **报错（2026-10）**：与 C# 一致（CS0030 的运行时等价）——标注此前解析后被静默丢弃，错型 item 带着错误类型进循环体、晚爆在别处或静默"成功"；标注类型不可解析同样报诊断 | 标注与元素类型一致，或用 `var` |
| **显式类型声明初始化器不兼容**（`int x = 1.5f;`、`Component comp = go;`） | **报错（2026-10）**：与后续赋值同一 `IsTypeCompatible` 判定（CS0029 风格）——此前声明静默收下不兼容值，后续对同变量赋值反而报错（行为撕裂）。隐式数值宽化（`float f = 1;`）与子类→父类照常允许 | 需要收窄时显式转换：`(int)1.5f`；GameObject/Component 是兄弟类型，需各自正确标注 |
| **Destroy/DestroyImmediate 非法参数**（`Destroy(go.name)`、`Destroy(123)`、无参） | **报错（2026-10）**：与 C# 一致（CS1503/CS7036）——此前静默 no-op、脚本"成功"。`Destroy(null)` 保留 Unity 语义（合法 no-op） | 销毁 Unity 对象本体；Destroy(null) 语义与 Unity 一致 |
| **default 运算符** | **已支持（2026-08）**：`default(T)` 返回类型默认值（值类型零值 / 引用 null）。`default` 字面量（不带括号的 C# 7 形式）仍不支持 | 裸 `default` 写 `default(T)` |
| **delegate / event** | 被当变量名 | 不支持自定义委托/事件 |
| **yield** | 被当变量名 | 用 `List` 收集结果后返回 |
| **unsafe / 指针** | 无法书写 | 不支持 |
| **using 资源语句（IDisposable）** | 只支持 `using Namespace;` 指令，不支持 `using (var x = ...) {}` | 显式调用 `Dispose()`（极少需要） |
| **`?[` null 条件索引器** | 语法错乱 | 用 `if (x != null) v = x[i];` 显式判空 |

### 已知 LLM 陷阱

1. **LINQ + Lambda**：LLM 训练语料中 LINQ 总与 Lambda 绑定出现，容易写出 `arr.Where(x => x > 3)`。请改用 `foreach` 循环。
2. **try-catch 包裹**：LLM 习惯用 try-catch 处理可能失败的操作。现在这类脚本**可以免改写直接执行**（catch 被忽略、异常照常终止脚本并返回错误信息；**finally 会真执行**——正常/出错/控制流穿透时均运行），但**catch 分支里的恢复逻辑不会运行**——若脚本依赖 catch 做回退，请改为 `if` 预检（如 `File.Exists` 先判断再读）；finally 用于清理的场景可保留。
3. **typeof 判断类型**：`if (x.GetType() == typeof(T))` 已可直接使用（typeof 2026-09 起支持，Type 实例可比较）；更惯用的替代是 `x is T` 或 `x.GetType().Name == "T"`。
4. **switch 分发**：LLM 喜欢用 switch 处理多分支。UCMD 中用 `if`/`else if`/`else` 链。

## 完整示例

```csharp
// 创建红、蓝、黄三个立方体
var positions = new[] { new Vector3(-2, 0, 0), new Vector3(0, 0, 0), new Vector3(2, 0, 0) };
var colors = new[] { Color.red, Color.blue, Color.yellow };
var names = new[] { "RedCube", "BlueCube", "YellowCube" };

for (var i = 0; i < 3; i++) {
    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.name = names[i];
    cube.transform.position = positions[i];

    var renderer = cube.GetComponent<MeshRenderer>();
    var material = new Material(Shader.Find("Standard"));
    material.color = colors[i];
    renderer.material = material;
}
```

## 编程调用

除了通过 MCP 工具执行，UCMD 脚本也可以从 C# 代码中直接调用。`ScriptRunner` 提供了类似 `LuaEnv.DoFile` 的 API：

```csharp
using UnityUse.ScriptExecutor;

// 从 StreamingAssets 加载并执行
var result = ScriptRunner.DoFile("scripts/hello.ucmd");

// 带参数执行
var result = ScriptRunner.DoFile("scripts/spawn.ucmd", new Dictionary<string, object> {
    { "count", 10 },
    { "name", "Enemy" }
});

// 执行字符串
var result = ScriptRunner.DoString("Debug.Log(\"hello\");");

// 检查结果
if (result.success) {
    Debug.Log($"返回值: {result.result?.return_value}");
} else {
    Debug.LogError($"Line {result.error?.line}: {result.error?.message}");
}
```

**路径解析规则：**
- 绝对路径直接使用
- 相对路径基于 `Application.streamingAssetsPath` 解析

**适用场景：** InGameDebugConsole 等运行时调试工具中的命令执行。

## Addon 文件格式

Addon 文件使用 `.ucmd` 扩展名，放置在项目任意位置。文件开头可以添加元数据注释，用于在 `list_addons` 中显示脚本信息。

### 文件结构

```ucmd
// === 元数据区（注释行） ===
// @name 显示名称
// @description 功能描述
// @category 分类名称
// @param name : type = default "参数说明"
// @returns 返回值说明

// === 脚本正文 ===
var result = DoSomething();
return result;
```

### 元数据标签

| 标签 | 用途 | 必需 | 示例 |
|------|------|------|------|
| `@name` | 显示名称 | ✅ | `// @name 创建立方体` |
| `@description` | 功能描述 | ✅ | `// @description 在指定位置创建一个立方体` |
| `@param` | 参数定义 | 可选 | `// @param position : Vector3 = {x:0,y:0,z:0} "初始位置"` |
| `@category` | 分类 | 可选 | `// @category 场景操作` |
| `@returns` | 返回值说明 | 可选 | `// @returns 创建的 GameObject` |

### 参数格式

```
@param <name> : <type> [= <default>] ["<description>"]
```

**支持的基本类型：**
- `string` - 字符串
- `int` - 整数
- `float` - 浮点数
- `bool` - 布尔值
- `Vector3` - 三维向量
- `Vector2` - 二维向量

**类型收敛（2026-10）**：注入值按 `@param` **声明类型**收敛，不按 JSON 到达形态落地——`7.0` 传给 `: int` 参数得到整型（`rowFrom / 2` 是整除），`2` 传给 `: float` 参数得到浮点（`ratio / 2` 是浮点除）；不可无损转换的值（`: int` 收到 `1.5`、类型不符的字符串/布尔）**显式报错并列出参数名**，绝不静默截断。探针实证背景：此前注入字面量按运行时类型生成，`7.0` 曾使 `: int` 参数静默走浮点除。

**默认值格式：**
- 字符串：`"default value"`
- 数值：`42`, `3.14`
- 布尔：`true`, `false`
- 向量：`{x:0, y:1, z:0}`

### 完整示例

```ucmd
// @name 创建彩色立方体
// @description 在指定位置创建带有指定颜色的立方体
// @category 场景操作
// @param name : string = "Cube" "立方体名称"
// @param position : Vector3 = {x:0, y:0, z:0} "初始位置"
// @param color_name : string = "red" "颜色名称 (red/green/blue)"
// @returns 创建的 GameObject

var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.name = name;
cube.transform.position = position;

var renderer = cube.GetComponent<MeshRenderer>();
var material = new Material(Shader.Find("Standard"));

// 根据参数选择颜色
if (color_name == "red") {
    material.color = Color.red;
} else if (color_name == "green") {
    material.color = Color.green;
} else if (color_name == "blue") {
    material.color = Color.blue;
} else {
    material.color = Color.white;
}

renderer.material = material;
return cube;
```

### 调用带参数的 Addon

通过 `execute_script` 工具调用 Addon 并传入参数：

```
execute_script(
  script_path: "McpScripts/create_colored_cube.ucmd",
  args: {
    name: "MyCube",
    position: {x: 5, y: 0, z: 0},
    color_name: "blue"
  }
)
```

参数会自动注入为脚本变量：

```csharp
// 自动生成的参数注入代码
var name = "MyCube";
var position = Vector3(5, 0, 0);
var color_name = "blue";

// 脚本正文
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
// ...
```