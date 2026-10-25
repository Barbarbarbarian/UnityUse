## 概述

UCMD 脚本语言的核心设计理念为：

除了少数例外情况：
- 兼容 C# 语法：适配人类已有知识、LLM 训练语料，无需 LLM 和人类额外学习
- 与 Unity C# 行为一致：同一段代码，在 UCMD 解析器执行，与作为 C# 源码文件的一部分被 Unity 执行，结果应当一致

例外情况详见 `UCMD 与 C# 兼容性说明`。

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
- **可调试**：可在 `Script Debugger` 中手动运行和调试。系统已拥有基础的调试设施（一次检查多个错误、报错时展示上下文、单步执行、变量监视和行高亮。）
- **部分功能可在运行时执行**：可用于运行时调试、热更新等功能

### 限制

- **无类定义**：不支持自定义类、结构体、接口
- **无闭包**：函数只能访问自己的参数、局部变量和全局（顶层）变量，看不到调用者的局部变量——因此调用链上的父子函数可以放心使用同名局部变量（与 C# 直觉一致）
- **异常处理降级（无真实捕捉）**：`try`/`catch`/`finally`/`throw` **可解析、可执行**，但语义降级——`try` 块按普通块顺序执行，`catch`/`finally` 子句与 `throw` 语句被丢弃（解析时有 `[ScriptExecutor] ... degraded` 警告日志）。try 体内的运行时错误**照常终止脚本**（不会被捕捉）。目的是让 LLM 生成的含 try-catch 脚本免改写直接执行；需要错误恢复时仍应写 `if` 预检
- **类型声明**：支持 `var`、基本类型关键字（`int`/`float`/`string`/`bool`）、显式类型名，以及**泛型变量声明**（`List<int> l = ...`、`Dictionary<string, int> d`）与**数组类型声明**（`int[] a`、`System.String[] s`，含 `is`/`as` 的 `T[]` 后缀）

### Non-goals（不做的事情）

- **不是完整的 C#**：不追求 100% C# 兼容性，仅覆盖常见编辑器操作场景
- **不支持声明方法、复杂数据结构、模块**：仅支持函数定义（推荐顶层）与表达式体 lambda（`x => x + 1`），不支持类方法与语句体 lambda
- **不是通用脚本语言**：专用于 Unity 编辑器场景操作，不具备通用性
- **不追求性能**：脚本主要用于让 LLM 编写并执行以自动化操作 Unity 编辑器，比人工操作快就行
- **不支持复杂类型推断**：lambda 参数动态绑定（不写类型），泛型支持有限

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
- 默认 `using` 导入（无需显式导入，作用等同 C# using，按插入顺序即优先级）：`UnityEngine`；编辑器下额外 `UnityEditor`（Player 构建不导入，编辑器 API 在 Player 中本就不可用）；`System.Collections.Generic`（裸 `List<T>`/`Dictionary<K,V>` 直接用）；`System`（裸 `String`/`Convert`/`Action`/`Math` 顺序确定）。`UnityEngine` 排最前，裸 `Object`/`Random` 仍解析到 UnityEngine 侧。其余 `System.*`（含 `System.Linq`）一律显式 `using`——与真实 Unity C# 一致；扩展方法按**精确命名空间**匹配（using 不递归），默认导入 `System` 不会连带放出 `System.Linq` 扩展。不在默认集、全程序集**唯一**的短名（如 `TextMeshProUGUI`、`NavMeshAgent`）经后缀兜底解析（唯一性是工程相关的：同名即歧义报错列候选）；裸 `File`/`Directory`/`Path` 是歧义短名，IO 请用全限定 `System.IO.File`（只读白名单 + 工程根沙箱）
- 其他命名空间（`UnityEngine.UI`、`UnityEngine.SceneManagement`、`TMPro` 等）：显式 `using` 后短名直达；未 using 时靠**唯一后缀兜底**——裸短名在全程序集恰好唯一（如 `TextMeshProUGUI`、`NavMeshAgent`）仍可解析，多个同名（如 `Button`：UI 与 UIElements）报歧义并列出候选与 using 建议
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

**说明：** 分号**严格必需**（breaking change）：所有简单语句——包括 `using`/`break`/`continue`/`return`/`throw`——必须以 `;` 结束；块结构语句（`if`/`while`/`for`/`foreach`/函数体）由 `{}` 界定，不需要分号。行尾是运算符、`.`、逗号或开括号时表达式跨行延续（换行对词法器就是空白）。缺分号会得到定向报错 `Expected ';' (UCMD requires semicolons after statements …)`，位置指向下一 token（CS1002 风格）并注明语句结束行；其他语法错误不受影响。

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

与 C# 的差异（已收窄到一点）：

- 单个 `}` 直接是字面量，没有 `}}` 转义（`$"{{{x}}}"` 输出 `{值}}`）；插值文本的转义处理已与普通字符串完全一致（对齐闭合：`\n`/`\t`/`\r`/`\\`/`\"`/`\uXXXX`/`\UXXXXXXXX` 全部解码）

### 转义序列

字符串字面量支持：`\n`、`\t`、`\r`、`\\`、`\"`、**`\uXXXX`**（4 位十六进制 → 单个 UTF-16 码元，代理区码位产出孤立代理项）、**`\UXXXXXXXX`**（8 位 → Unicode 标量值，BMP 外自动成代理对）：

```csharp
Debug.Log("45\u00B0, H\u207A, \u2248 2.67");   // 45°, H⁺, ≈ 2.67
var emoji = "\U0001F600";                       // 😀（Length == 2，代理对）
```

- **未知/无效转义保持宽松**（不报错）：吞反斜杠、余下原样（`"\u12G4"` → `u12G4`，位数不足或非十六进制同此）——普通字符串与插值字符串同规则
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

> ✅ **数组类型声明已支持**：`int[] a = new int[]{1,2};`、`string[] names;`（无初始化器为 null）、`System.String[] dotted` 均可。`new T[]{...}` 现在产出强类型 `T[]`（此前为 `object[]`），`Split(new char[]{','})` 等需要具体类型数组的 API 直接可用。带类型声明的裸数组简写 `int[] a = {1,2};` 同样支持。

> ✅ **自定义索引器已支持**：`a[i]` 在数组/List、字符串、字典之外，还支持任意类型的**单参公共 `this[]` 索引器**——多条 fast path 未命中时按 `Item` 属性重载选择（参数类型最派生者胜出）后反射读写。典型场景 Newtonsoft JSON：
>
> ```csharp
> using Newtonsoft.Json.Linq;
> var j = JObject.Parse("{\"player\":{\"hp\":100}}");
> var hp = j["player"]["hp"];        // JToken，链式索引
> j["player"]["hp"] = 200;           // 索引器写入同样支持
> ```
>
> 边界：多维/多参索引器不可用（语法只有单个下标表达式）；struct 上的索引器可读，**写会被显式拒绝**（写装箱副本会丢失改动）。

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
var mask = 1 << 10;        // 移位：位掩码常用形态
var layer = (1 << 5) | (1 << 8);
var diff = 5 - 3;
var product = 4 * 2;
var quotient = 10 / 2;
var remainder = 7 % 3;

// 一元负号：数值照常；定义了 op_UnaryNegation 的类型直接取反（Vector3/2/4 均支持）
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

// 位运算：| & ^ ~，优先级与 C# 一致（&& < | < ^ < & < ==）
var flags = BindingFlags.NonPublic | BindingFlags.Instance;   // 枚举 flags 组合
var masked = flags & ~BindingFlags.Instance;                  // 掩码清除
var bits = 5 | 3;
// 移位 << >> 已支持；枚举间 + / - 按 C# 语义保持拒绝

// 自增/自减（语句与表达式位置均可：arr[i++]、var n = count++）
i++;    // 后缀自增
++i;    // 前缀自增
i--;    // 后缀自减
--i;    // 前缀自减

// 类型判断与默认值
var isStr = obj is string;        // is T → bool（null is T 为 false；不支持 is T x 绑定）
var zero = default(int);          // default(T) → 类型默认值
var name = nameof(items);         // nameof(x) → 标识符名字符串（点分名取最后一段）

// 多变量声明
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
1. 完全限定名（如 `UnityEngine.SceneManagement.SceneManager`）直接解析
2. `using` 命名空间组合（默认集 `UnityEngine`/编辑器 `UnityEditor`/`System.Collections.Generic` + 脚本显式 using，按插入顺序首个命中者胜出）
3. 全局命名空间类型（无 namespace 声明的项目类型）——与 C# 一致：全局类型压过 using 导入的同名类型
4. 唯一后缀兜底：裸短名若在全部已加载类型中恰有一个全名以 `.短名`/`+短名` 结尾，直接解析为该类型；多于一个命中（命名空间歧义，如裸 `Button`）则拒绝解析，报错列出全部候选、所在程序集与 using 建议。另见 SKILL.md「项目 C# 互操作」一节（asmdef 不能引用 Assembly-CSharp 的陷阱与 `[UnityUse][asmdef]` 诊断标记）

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
GameObject.Find("Main Camera");               // 全场景按名查找（仅激活物体）
Shader.Find("Universal Render Pipeline/Lit");   // URP 工程；Built-in 管线用 "Standard"

// 子物体查找：transform.Find（GameObject 没有实例 Find）
var child = parent.transform.Find("ChildName");     // 返回 Transform，能找到未激活子物体
child.localPosition = new Vector3(0, 1, 0);         // Transform 成员直接链
var childGo = child.gameObject;                     // 需要 GameObject（SetActive 等）时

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

**静态 API 的泛型形式**——`Object.FindObjectOfType<T>()` / `FindObjectsOfType<T>()`、`ScriptableObject.CreateInstance<T>()`、`EditorGUIUtility.GetBuiltinResource<T>()` 等均支持泛型调用，类型实参**含点分形式**：

```csharp
var dir = FindObjectOfType<ATPSynthaseDemo.CameraDirector>();   // 点分类型实参 OK
using ATPSynthaseDemo;
var dir2 = FindObjectOfType<CameraDirector>();                  // using + 短名 OK
var all = FindObjectsOfType<CameraDirector>();
var data = ScriptableObject.CreateInstance<MyScriptableData>();
```

注意：这些方法的**裸点分实参形式**（`FindObjectOfType(ATPSynthaseDemo.CameraDirector)`）不支持——裸类型名实参仅 `GetComponent`/`AddComponent` 等内置包装函数解包（见 [csharp_diff.md](csharp_diff.md) 的不支持表）。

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

**返回类型位置**：三种形态等价可解析——C# 风格类型在前、`function` 关键字（返回类型在关键字后）、裸 `function`：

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

与 C# 的差异详见 `CSharpCompatibility.md 第 14 节`。

### 属性赋值

```csharp
cube.transform.position = new Vector3(0, 5, 0);
cube.name = "NewName";
renderer.material.color = Color.red;
```

> **Prefab 实例提示**：编辑器非 Play 模式下，对 Unity 对象序列化字段的赋值（含 `PropUtils.SetProperty`）走 `SerializedObject`。若目标是场景中的 prefab 实例，写入会在 Console 输出一条 `[PropUtils] prefab override created/updated: '<属性>' on '<对象>' ...` 日志（可通过 `get_logs --filter` 读取），说明本次赋值使实例偏离 prefab 源（`created` = 新增偏离，`updated` = 该属性本已偏离）。注意：写回与源一致的值并**不会**自动移除 override（SerializedObject 的 Apply 不做该清理），需要还原时用 `PrefabUtility.RevertPrefabInstance`（或 Inspector 右键 Revert）；查询现有 override 用 `get_object` 的 `include_prefab_overrides`；整体应用到 prefab 用 `PrefabUtility.ApplyPrefabInstance`。

## 注释

```csharp
// 单行注释

/*
 * 多行注释
 */
```
