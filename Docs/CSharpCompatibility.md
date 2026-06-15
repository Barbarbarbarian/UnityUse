# UCMD 脚本与 C# 兼容性说明

回顾 UCMD 脚本语言的设计理念：

> - 兼容 C# 语法：适配人类已有知识、LLM 训练语料，无需 LLM 和人类额外学习
> - 与 Unity C# 行为一致：同一段代码，在 UCMD 解析器执行，与作为 C# 源码文件的一部分被 Unity 执行，结果应当一致

但是实际情况与理想状况比更复杂。如对于操作编辑器删除场景物体的任务，LLM 很容易生成类似的语句：
```csharp
Object.Destroy("ObjToBeDestroy");
```
如果在编辑器下，完全按照 Unity C# 的方式来被执行，ObjToBeDestroy 可能不会从编辑器里消失。脚本执行的行为和结果确实符合相应 C# 代码在被 Unity 执行时的语义，但这是 LLM 所期待的那样吗？ 因此，UCMD 放弃了完全兼容 C# 语法，在少数情况下与 Unity 执行 C# 代码行为不一致，来让脚本的执行更符合实际使用时的预期。

本文档记录 **UCMD 脚本代码移植到 C# 源码文件中执行时，运行结果可能不一致的情况**。

## 1. 匿名对象实现差异（语法兼容，运行时有差异）

```ucmd
var obj = new { name = "Hero", level = 10 };

// 两种访问方式 UCMD 都支持
obj.name;        // ✅ 点号语法
obj["name"];     // ✅ 索引器语法
```

**差异说明**：

| 特性 | UCMD | C# |
|------|------|-----|
| 内部实现 | `Dictionary<string, object>` | 编译器生成的强类型类 |
| `obj.name` | ✅ 支持（字典键访问） | ✅ 支持（属性访问） |
| `obj["name"]` | ✅ 支持 | ❌ 编译错误（无索引器） |
| 运行时类型检查 | 无（值为 object） | 有（强类型属性） |
| 动态添加键 | ✅ `obj.newKey = value` | ❌ 编译错误 |

**C# 最佳实践**：
```csharp
// C# 中只能使用点号语法
var obj = new { name = "Hero", level = 10 };
obj.name;        // ✅ 正确
// obj["name"];  // ❌ 编译错误

// 如需动态键值，使用 Dictionary
var dict = new Dictionary<string, object> {
    { "name", "Hero" },
    { "level", 10 }
};
dict["name"];    // ✅ 正确
dict["newKey"] = "value";  // ✅ 支持动态添加
```

---

## 2. Unity 对象 null 比较（设计差异）

```ucmd
var destroyedObj = ...; // 已被 Destroy() 的 Unity 对象
if (destroyedObj == null) { }
// UCMD: true
// C#: 可能是 false（取决于比较方式）
```

**说明**：这是**正确的设计**。UCMD 使用 Unity 的 `==` 运算符，正确处理 Unity 的"假 null"（被 `Destroy()` 的对象在 C# 引用层面不为 null，但在 Unity 语义中为 null）。

**C# 最佳实践**：
```csharp
// 使用 Unity 的 == 运算符（而非 object.ReferenceEquals）
if (destroyedObj == null) { }  // 正确
```

---

## 3. 编辑器模式下的撤销支持（行为增强）

UCMD 在 Unity 编辑器非播放模式下，对部分操作自动添加撤销支持：

```ucmd
// 销毁对象
Object.Destroy(obj);
// UCMD (编辑器模式): 使用 Undo.DestroyObjectImmediate，支持 Ctrl+Z 撤销
// C#: 使用 Object.Destroy，不支持撤销

// 添加组件
go.AddComponent<Rigidbody>();
// UCMD (编辑器模式): 使用 Undo.AddComponent，支持撤销
// C#: 使用 AddComponent，不支持撤销

// 设置属性
go.transform.position = new Vector3(0, 0, 0);
// UCMD (编辑器模式): 先调用 Undo.RecordObject，支持撤销
// C#: 直接设置，不支持撤销
```

**差异说明**：

| 操作 | UCMD (编辑器模式) | C# |
|------|-------------------|-----|
| `Object.Destroy` | `Undo.DestroyObjectImmediate` | `Object.Destroy` |
| `AddComponent<T>()` | `Undo.AddComponent` | `AddComponent` |
| 属性赋值 | `Undo.RecordObject` + 赋值 | 直接赋值 |

**C# 最佳实践**：
```csharp
// 如需撤销支持，手动使用 Undo API
Undo.DestroyObjectImmediate(obj);
Undo.AddComponent<Rigidbody>(go);
Undo.RecordObject(go.transform, "Set Position");
go.transform.position = newPos;
```

---

## 4. 属性访问支持私有字段（行为增强）

```ucmd
// 访问 [SerializeField] 私有字段
var rigidbody = go.GetComponent<Rigidbody>();
rigidbody.mass = 10;  // UCMD: 可访问序列化的私有字段
```

**说明**：UCMD 对 Unity 对象的属性访问使用 `SerializedObject`，可以访问 `[SerializeField]` 标记的私有字段。普通 C# 反射无法访问私有字段（除非使用 `BindingFlags.NonPublic`）。

**C# 最佳实践**：
```csharp
// 使用 SerializedObject 访问私有字段
var serializedObject = new SerializedObject(component);
var property = serializedObject.FindProperty("mass");
property.floatValue = 10;
serializedObject.ApplyModifiedProperties();
```
注：UnityUse 提供了 PropUtil 类，可被 UCMD 和 C# 脚本显式调用来访问、设置属性（包括被序列化的私有字段）

---

## 5. 安全限制（有意限制）

UCMD 出于安全考虑，禁止部分操作：

| 禁止的操作 | 说明 |
|------------|------|
| 文件流操作 | `FileStream`, `StreamReader/Writer`, `BinaryReader/Writer` 等 |
| 网络操作 | `HttpClient`, `WebClient`, `Socket` 等 |
| 进程操作 | `Process.Start`, `Process.Kill` 等 |
| 反射操作 | `Assembly`, `MethodInfo`, `TypeInfo` 等反射类型被禁止 |

`System.IO.File`/`Directory` 的只读白名单方法已开放（路径限于工程目录），详见第 13 节。

**C# 最佳实践**：这些操作在 C# 中可用，但 UCMD 脚本中会被 `SafetyChecker` 或运行时检查拒绝。

---

## 6. 变量遮蔽禁止（有意限制）

UCMD 禁止在嵌套作用域中声明与外层作用域同名的变量：

```ucmd
var x = 1;
{
    var x = 2;  // ❌ 错误：Variable 'x' is already declared in an outer scope and cannot be redeclared.
}
```

**差异说明**：

| 特性 | UCMD | C# |
|------|------|-----|
| 变量遮蔽 | ❌ 禁止 | ✅ 允许 |

**C# 最佳实践**：
```csharp
// C# 允许变量遮蔽，但 UCMD 禁止
var x = 1;
{
    var x = 2;  // ✅ C#: 合法; ❌ UCMD: 错误
}

// UCMD 需要使用不同的变量名
var x = 1;
{
    var y = 2;  // ✅ 正确
}
```

---

## 7. null 值在条件中视为 false（行为增强）

```ucmd
GameObject go = null;
if (go) { print("not null"); }
// UCMD: 正常执行，条件为 false
// C#: 正常执行（Unity 对象有 implicit operator bool）
```

**技术背景**：Unity 对象通过 `implicit operator bool` 支持 `if (obj)` 语法，编译器会自动调用该运算符。但 UCMD 作为动态类型语言，运行时没有类型信息，无法判断变量是否为 Unity 对象，因此无法触发隐式转换。

**决策**：UCMD 将 `null` 直接视为 `false`，统一处理所有情况。并且这个行为的不一致在绝大多数情况下，不会带来困扰。

**差异说明**：

| 情况 | UCMD | C# |
|------|------|-----|
| `if (gameObject)` | ✅ 隐式 bool 转换 | ✅ Unity 对象支持 |
| `if (null)` | ✅ 视为 `false` | ❌ 编译错误（非 Unity 类型） |
| `if (destroyedObj)` | ✅ 视为 `false`（Unity "假 null"） | ✅ 视为 `false`（implicit operator） |

**理由**：LLM 容易生成 `if (go)` 这样的代码。UCMD 将 `null` 视为 `false`，确保无论 `go` 是 Unity 对象还是普通对象，代码都能正常运行。

**C# 最佳实践**：
```csharp
// 显式检查 null（推荐，适用于所有类型）
if (go != null) { }

// 隐式检查（仅适用于 Unity 对象）
if (go) { }
```

---

## 8. UCMD 内置全局函数（LLM 兼容性, 行为增强）

UCMD 提供了几个内置全局函数，不属于 C# 或 Unity API。其中 `print`/`log`/`warn`/`error` 主要兼容 LLM 常见输出模式，`dump` 为调试扩展，`parseJson` 为数据解析：

```ucmd
print("Hello");          // 输出到控制台和脚本结果
log("Hello");            // print 的别名
warn("Warning!");        // 输出警告（前缀 [Warning]）
logWarning("Warning!");  // warn 的别名
error("Error!");         // 输出错误（前缀 [Error]）
logError("Error!");      // error 的别名
parseJson(jsonString);   // 解析 JSON，返回 Dictionary/List/原始值
dump();                  // 输出所有变量名和值
dump(expr);              // 输出指定表达式的值 + 调用处的代码上下文
dump(a, b, c);           // 输出多个值（带变量名）+ 代码上下文
```

**差异说明**：

| 函数 | UCMD | C# |
|------|------|----|
| `print(msg)` | ✅ 全局函数 | 仅 `MonoBehaviour` 子类可用 |
| `log(msg)` | ✅ 全局函数 | ❌ 不存在 |
| `warn(msg)` / `logWarning(msg)` | ✅ 全局函数 | ❌ 需 `Debug.LogWarning()` |
| `error(msg)` / `logError(msg)` | ✅ 全局函数 | ❌ 需 `Debug.LogError()` |
| `parseJson(json)` | ✅ 全局函数，返回 `Dictionary`/`List` | ❌ 不存在（需 `JsonSerializer`/`JObject.Parse`） |
| `dump()` | ✅ 输出所有变量 | ❌ 不存在 |

---

## 9. 类型解析策略（行为差异）

UCMD 使用**核心类型短名缓存**策略，确保常用类型的短名称解析不受第三方插件类型污染影响。

### 类型解析优先级

| 优先级 | 类型名称格式 | 示例 | 说明 |
|--------|------------|------|------|
| 1 | 完全限定名 | `System.Collections.Generic.List<string>` | 直接解析，不受缓存影响 |
| 2 | 核心短名称 | `List`, `Dictionary`, `GameObject` | 从核心类型映射表解析 |
| 3 | 全局命名空间类型 | `QuitButton`, `MyHelper` | 无 `namespace` 声明的全局类型，按短名兜底解析（first-match-wins） |
| 4 | using 命名空间组合 | （需脚本中声明 using） | 扩展非核心类型 |

> **注意**：核心短名称优先级高于全局命名空间类型，确保核心类型（如 `List`、`Button`）始终解析正确，不受项目自定义的全局类型污染。若同一短名在多个程序集中存在多个全局类型，取第一个找到的（不报歧义）。

### 核心类型列表

核心类型包括：
- **C# 泛型集合**：`List`, `Dictionary`, `HashSet`, `Queue`, `Stack`, `LinkedList` 等
- **C# 常用类型**：`Tuple`, `Guid`, `DateTime`, `TimeSpan`, `StringBuilder` 等
- **Unity 核心类型**：`GameObject`, `Transform`, `Vector3`, `Quaternion`, `Color` 等
- **Unity UI**：`Canvas`, `Image`, `Button`, `Text` 等

完整列表参见 `CoreTypeNames.cs`。

### 非核心类型使用方式

```ucmd
// ✅ 正确：全局命名空间类型（无 namespace 声明）可直接用短名
var comp = go.GetComponent<MyCustomType>();  // MyCustomType 没有 namespace

// ❌ 错误：有命名空间的非核心类型不能直接使用短名
var obj = new MyCustomType();  // 若 MyCustomType 在某个 namespace 下

// ✅ 正确：使用完全限定名
var obj = new MyNamespace.MyCustomType();

// ✅ 正确：使用 using 指令（如果脚本支持）
using MyNamespace;
var obj = new MyCustomType();

// ✅ 正确：类型诊断（不确定类型是否能解析时）
if (CanResolveType("MyCustomType")) {
    print("可解析");
} else {
    print(FindType("MyCustomType"));  // 查看实际全名
}
```

**C# 最佳实践**：
```csharp
// C# 中所有类型都可以通过短名访问（如果有 using）
using MyNamespace;
var obj = new MyCustomType();  // ✅ 正确

// 或者使用完全限定名
var obj = new MyNamespace.MyCustomType();  // ✅ 正确
```

### 设计理由

1. **避免类型污染**：第三方插件可能定义与核心类型同名的类型（如 `List`），短名缓存确保核心类型始终解析正确
2. **性能优化**：核心类型查找 O(1)，无需遍历命名空间
3. **显式依赖**：非核心类型需要显式指定命名空间，代码意图更清晰

---

## 10. 泛型方法的非标准类型参数语法（LLM 兼容性）

UCMD 支持 LLM 常见的非标准 GetComponent/AddComponent 调用语法：

```ucmd
// LLM 经常生成的非标准写法
go.GetComponent("Rigidbody");        // 字符串作为类型参数
go.GetComponent(Rigidbody);          // 类型标识符作为参数（缺少 typeof）
go.AddComponent("BoxCollider");      // 字符串作为类型参数
```

**差异说明**：

| 语法 | UCMD | C# |
|------|------|-----|
| `GetComponent<T>()` | ✅ 标准泛型语法 | ✅ 标准泛型语法 |
| `GetComponent(typeof(T))` | ✅ typeof 语法 | ✅ typeof 语法 |
| `GetComponent("T")` | ✅ 字符串参数（自动解析类型） | ❌ 返回 `Component`（非泛型） |
| `GetComponent(T)` | ✅ 类型标识符参数（自动提取类型） | ❌ 编译错误 |

**支持的方法**：
- `GetComponent`, `GetComponents`
- `GetComponentInChildren`, `GetComponentsInChildren`
- `GetComponentInParent`, `GetComponentsInParent`
- `AddComponent`

**C# 最佳实践**：
```csharp
// 标准泛型语法（推荐）
var rb = go.GetComponent<Rigidbody>();
var collider = go.AddComponent<BoxCollider>();

// typeof 语法（动态类型时使用）
var type = Type.GetType("UnityEngine.Rigidbody");
var rb = go.GetComponent(type);
```

**设计理由**：
LLM 训练语料中存在 `GetComponent("TypeName")` 这种写法，与其要求 LLM 完全避免，不如兼容这种常见模式，提升用户体验。

---

## 11. UnityEngine.Object 静态方法的全局回退（LLM 兼容性）

在 C# 中，`Instantiate`、`Destroy`、`FindObjectOfType` 等方法定义在 `UnityEngine.Object` 上，而非 `GameObject`。Unity 脚本通常通过 `using UnityEngine;` 引入后直接调用：

```csharp
// C# 中通过 using UnityEngine 引入 Object 类
Object.Destroy(go);
Object.Instantiate(go);
Object.FindObjectOfType<Rigidbody>();
```

UCMD 在解析无目标的全局方法调用时，会依次尝试全局方法、`UnityEngine.Object` 静态方法、`GameObject` 静态方法，确保即使 LLM 没有显式写出 `Object.` 前缀，这些方法也能正常工作：

```ucmd
// UCMD 中以下两种写法都支持
Destroy(go);                    // ✅ 全局回退到 UnityEngine.Object.Destroy
Object.Destroy(go);             // ✅ 通过 Object 类型解析

Instantiate(go);                // ✅ 全局回退到 UnityEngine.Object.Instantiate
FindObjectOfType<Rigidbody>();  // ✅ 全局回退到 UnityEngine.Object.FindObjectOfType
```

**注意**：如第 3 节所述，`Destroy` 在编辑器模式下会被自动替换为 `Undo.DestroyObjectImmediate`，此行为同样适用于全局回退路径。

**完整全局回退方法列表**：

| 全局调用 | 回退目标 |
|---------|---------|
| `Destroy(obj)` | `UnityEngine.Object.Destroy` |
| `DestroyImmediate(obj)` | `UnityEngine.Object.DestroyImmediate` |
| `Instantiate(obj)` | `UnityEngine.Object.Instantiate` |
| `FindObjectOfType<T>()` | `UnityEngine.Object.FindObjectOfType` |
| `FindObjectsOfType<T>()` | `UnityEngine.Object.FindObjectsOfType` |
| `Find(name)` | `GameObject.Find` |
| `CreatePrimitive(type)` | `GameObject.CreatePrimitive` |
| `FindGameObjectWithTag(tag)` | `GameObject.FindGameObjectWithTag` |
| `FindGameObjectsWithTag(tag)` | `GameObject.FindGameObjectsWithTag` |

**C# 最佳实践**：
```csharp
// C# 中需要使用完整限定
UnityEngine.Object.Destroy(go);
GameObject.Find("Player");
GameObject.FindGameObjectWithTag("Enemy");
```

---

## 12. 内置上下文变量（LLM 兼容性，行为增强）

LLM 常在 MonoBehaviour 上下文中生成代码，UCMD 自动注入这些上下文变量以兼容此类输出，且方便在操作编辑器情景下使用：

```ucmd
// gameObject - 当前上下文 GameObject（来自 contextObjectPath 或选中对象）
gameObject.SetActive(true);
gameObject.name;

// transform - 当前上下文 Transform（gameObject.transform 的快捷方式）
transform.position = new Vector3(0, 5, 0);
transform.rotation = Quaternion.identity;
```

**差异说明**：

| 变量 | UCMD | C# |
|------|------|----|
| `gameObject` | ✅ 自动可用 | ❌ 仅 `MonoBehaviour` 中可用 |
| `transform` | ✅ 自动可用 | ❌ 仅 `MonoBehaviour` 中可用 |

**C# 最佳实践**：
```csharp
// MonoBehaviour 中
this.gameObject.SetActive(true);
this.transform.position = new Vector3(0, 5, 0);

// 编辑器脚本中
var go = Selection.activeGameObject;
go.transform.position = new Vector3(0, 5, 0);
```

---

## 13. System.IO 文件系统只读限制（有意限制）

UCMD 有限开放了 `System.IO.File` 和 `System.IO.Directory` 的只读方法，但有以下限制：

### 白名单方法

仅以下方法被允许，其他方法（包括 Async 版本、写操作等）一律拒绝：

| 类型 | 允许的方法 |
|------|-----------|
| `File` | `ReadAllText`, `ReadAllLines`, `ReadAllBytes`, `ReadLines`, `Exists`, `GetAttributes`, `GetCreationTime`, `GetLastWriteTime`, `GetLastAccessTime` |
| `Directory` | `Exists`, `GetFiles`, `GetDirectories`, `EnumerateFiles`, `EnumerateDirectories`, `GetParent`, `GetFileSystemEntries` |

### 路径限制

所有路径必须在工程目录（`Assets`/`Packages` 的上级目录）及其子目录内：

```ucmd
// ✅ 正确：相对路径，在工程目录内
System.IO.File.ReadAllText("Assets/test.txt");
System.IO.Directory.GetFiles("Assets/Scripts");

// ❌ 错误：路径越界
System.IO.File.ReadAllText("../../etc/passwd");
```

### 流类型仍被禁止

`FileStream`、`StreamReader`、`StreamWriter`、`BinaryReader`、`BinaryWriter` 仍被 `SafetyChecker` 拦截。

**差异说明**：

| 特性 | UCMD | C# |
|------|------|-----|
| `File.ReadAllText(...)` | ✅ 白名单方法，路径受限 | ✅ 无限制 |
| `File.WriteAllText(...)` | ❌ 不在白名单 | ✅ 允许 |
| `File.ReadAllTextAsync(...)` | ❌ 不在白名单 | ✅ 允许 |
| `new FileStream(...)` | ❌ SafetyChecker 拦截 | ✅ 允许 |

**C# 最佳实践**：
```csharp
// C# 中 System.IO 无限制
var content = System.IO.File.ReadAllText("Assets/test.txt");
System.IO.File.WriteAllText("output.txt", "data");  // UCMD 中不允许
```

---

## 14. 顶层函数定义（功能子集）

UCMD 支持顶层函数定义，语法类似 C# 的静态方法声明，但存在以下与 C# 的差异：

```ucmd
// UCMD 支持无类型参数
void CreateCube(name, x, y, z) { ... }

// UCMD 支持 function 关键字（等同于 void）
function Greet(name) { ... }

// UCMD 支持带类型参数（类型为装饰性，运行时忽略）
int Add(int a, int b) { return a + b; }

// 类型标注可以是任意标识符，不做校验
void Setup(MyCustomType obj) { ... }
```

**差异说明：**

| 特性 | UCMD | C# |
|------|------|-----|
| 无类型参数 `void Foo(x, y)` | ✅ 支持 | ❌ 编译错误（C# 要求所有参数声明类型） |
| `function` 关键字 | ✅ 等同于 `void` | ❌ 不存在（C# 使用 `void`） |
| 类型标注为装饰性 | ✅ 运行时忽略，无类型检查 | ❌ 编译器强制类型检查 |
| 返回类型为装饰性 | ✅ 运行时忽略 | ❌ 编译器强制返回值匹配 |
| 前向引用 | ✅ 函数可在定义之前调用 | ❌ 方法必须在使用前定义（同一文件内） |
| 用户函数覆盖内置函数 | ✅ 用户定义同名函数优先 | N/A（C# 无此机制） |
| 顶层函数 | ✅ 仅顶层，不可嵌套 | ✅ 支持局部函数（C# 7+） |
| 闭包 | ❌ 不支持 | ✅ 局部函数和 Lambda 支持闭包 |
| 变量遮蔽 | ❌ 禁止（第 6 节） | ✅ 允许 |
| 无 `return` 时的返回值 | ✅ 返回 `null` | ❌ `void` 方法不可返回值；非 void 方法编译错误 |

**C# 最佳实践：**
```csharp
// C# 要求所有参数和返回值有明确的类型
void CreateCube(string name, float x, float y, float z) { ... }
int Add(int a, int b) { return a + b; }

// C# 支持局部函数（嵌套定义）
void Outer() {
    int Inner(int x) { return x * 2; }  // ✅ C# 7+ 局部函数
    Inner(5);
}
```

---

## 15. 默认导入 System.Linq（行为增强）

UCMD 默认导入 `System.Linq` 命名空间，脚本中可直接使用 LINQ 扩展方法，无需显式 `using System.Linq;`：

```ucmd
// 无需 using System.Linq; 即可直接使用
var arr = new[] { 1, 2, 3, 4, 5 };
arr.Where(x => x > 3);       // ✅ 返回 { 4, 5 }
arr.Select(x => x * 2);      // ✅ 返回 { 2, 4, 6, 8, 10 }
arr.Reverse();                // ✅ 返回 { 5, 4, 3, 2, 1 }
arr.First();                  // ✅ 返回 1
arr.Count();                  // ✅ 返回 5
```

**差异说明**：

| 特性 | UCMD | C# |
|------|------|-----|
| 使用 LINQ 方法 | ✅ 无需 using | 需要 `using System.Linq;` |
| 扩展方法冲突 | 静默选择第一个匹配项 | 编译错误 CS0121（歧义） |

**注意**：如果第三方库在非 `System.Linq` 命名空间中定义了同名扩展方法（如自定义 `First()`），且脚本通过 `using` 导入了该命名空间，UCMD 会静默选择其中一个（取决于程序集加载顺序），而非像 C# 那样报告歧义错误。

**C# 最佳实践**：
```csharp
// C# 需要显式 using
using System.Linq;
var arr = new[] { 1, 2, 3, 4, 5 };
arr.Where(x => x > 3).ToList();
```

---

## 16. null 安全运算符（功能子集）

UCMD 支持 `?.`（null 条件访问）、`??`（null 合并）和 `??=`（null 合并赋值），但不支持 `?[`（null 条件索引器）。

```ucmd
// ?. null 条件成员访问和方法调用
obj?.name;
obj?.GetComponent<Rigidbody>();

// ?? null 合并
var result = value ?? "default";

// ??= null 合并赋值
x ??= "fallback";
```

**差异说明：**

| 特性 | UCMD | C# |
|------|------|-----|
| `?[` null 条件索引器 | ❌ 不支持 | ✅ 支持 |

`?.`、`??`、`??=` 的行为与 C# 一致。

**C# 最佳实践：**
```csharp
// UCMD 和 C# 行为一致
var name = player?.name ?? "Unnamed";
var comp = obj?.GetComponent<Rigidbody>();
x ??= CalculateDefault();
```
