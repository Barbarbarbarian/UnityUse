# UCMD 脚本与 C# 兼容性说明

回顾 UCMD 脚本语言的设计理念：

> - 兼容 C# 语法：适配人类已有知识、LLM 训练语料，无需 LLM 和人类额外学习
> - 与 Unity C# 行为一致：同一段代码，在 UCMD 解析器执行，与作为 C# 源码文件的一部分被 Unity 执行，结果应当一致

但是实际情况比理想状况更复杂，而且复杂的方式不止一种。例如对于操作编辑器删除场景物体的任务，Agent 很容易生成类似的语句：
```csharp
Object.Destroy(ObjToBeDestroy); // Assume ObjToBeDestroy exists (not "fake null")
```
如果在编辑器下完全按照 Unity C# 的方式来执行：`Object.Destroy` 的延迟销毁挂在帧末，而编辑模式没有帧循环——ObjToBeDestroy 可能永远不会从编辑器里消失。脚本执行的行为和结果确实符合相应 C# 代码在被 Unity 执行时的语义，但这是 Agent 所期待的行为吗？UCMD 在编辑器下将其改调 `Undo.DestroyObjectImmediate`（立即销毁，且可撤销）。

另一类问题方向相反：代码完全合法、执行也"成功"，后果却可能静默偏离预期——典型如反射写入序列化字段（绕过 Undo 与脏标记管线，写入可能不落盘或被旧序列化快照覆盖）。对这类"合法但危险/易错"的路径，UCMD 的答案是**统一拦截并指路正确通道**（如 `PropUtils.SetProperty` / `DebugUtils.SetFieldValue`），完整拦截类目收录在[安全限制章节](Embedded/script_ref/safety.md)，本文不展开。

因此，UCMD 在少数情况下与 Unity 执行 C# 代码的行为刻意不一致——有时比 C# 更贴心（编辑器语境的立即销毁与撤销），有时比 C# 更严格（拦截合法但后果错误的路径），有时更宽容（放行 Agent 语料里的常见写法）——来让脚本的执行更符合实际使用时的预期。

## 本文档的范围

本文档记录 **在 UCMD 中合法、但移植到 C# 源码文件中执行时不合法或行为不同的情况**——即 C# 开发者把 UCMD 脚本当作 C# 代码时可能踩到的兼容性坑。

> **不在本文档范围内**：C# 合法但 UCMD 不支持/禁止的特性（如变量遮蔽、`out`/`ref`、安全限制等）属于 UCMD 语言本身的约束，见[安全限制章节](Embedded/script_ref/safety.md)。

> **1.0 冻结契约**：本文档记录的差异与宽松行为自 1.0 起逐条冻结（NU-71 逐条签字，决策记录见 DesignDecisions——维护者本地文档，不入库）——后续版本不得收紧或改变任何标注【1.0 起冻结】的条目；语义破坏的唯一合法边界是主版本线（NU-68 替代政策），安全修复例外。冻结只约束已签条目，不追溯新增条目。

## 1. 匿名对象实现差异（语法兼容，运行时有差异）【1.0 起冻结】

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

## 2. Unity 对象 null 比较（设计差异）【1.0 起冻结】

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

## 3. 编辑器模式下的撤销支持（行为增强）【1.0 起冻结】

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
| 属性赋值 | `Undo.RecordObject` + 赋值（`UnityEngine.Object` 目标——序列化成员走 SerializedObject 通道，无同名序列化字段的属性走反射兜底，两条路都记录 Undo 并标脏；纯 C# 对象无 Undo 概念，直接赋值） | 直接赋值 |

**C# 最佳实践**：
```csharp
// 如需撤销支持，手动使用 Undo API
Undo.DestroyObjectImmediate(obj);
Undo.AddComponent<Rigidbody>(go);
Undo.RecordObject(go.transform, "Set Position");
go.transform.position = newPos;
```

---

## 4. 属性访问支持私有字段（行为增强）【1.0 起冻结】

```ucmd
// 访问 [SerializeField] 私有字段
var rigidbody = go.GetComponent<Rigidbody>();
rigidbody.mass = 10;  // UCMD: 可访问序列化的私有字段
```

**说明**：UCMD 对 Unity 对象的属性访问使用 `SerializedObject`，可以访问 `[SerializeField]` 标记的私有字段。

**存储权威校验**：按名字找到的序列化字段，必须真的是该属性的存储，否则不用它。Unity 里有两类属性不满足——属性值由别的字段派生（`RectTransform.localPosition` 的 x/y 来自锚点，写 `m_LocalPosition` 只剩 z），或属性被子类重写后改读另一个字段（`TextMeshProUGUI.color` 读 `m_fontColor`，按名字却命中基类的 `m_Color`）。这类读写改走属性自己的 setter/getter（编辑模式下同样可撤销，并把对象标记为 dirty）。判定只降级不升级：属性与命中的托管字段不在同一个类型里声明 → 直接改走属性；同声明、但值类型槽"写进去、属性读出来却不是请求值" → 还原该次写入后改走属性。只是存储形态不同而值等价的槽（LayerMask、按整数存的枚举）仍走序列化通道。

**反射不可用**：`GetField`/`GetProperty`/`SetValue`/`BindingFlags` 等反射调用会被拦截并报错（错误信息会直接给出替代写法）。请使用以下方式：

```ucmd
// ✗ 错误写法（SetValue 被拦截，错误信息含 PropUtils/DebugUtils 指路）：
// var list = new List<int> { 1, 2, 3 };
// typeof(List<int>).GetField("_size", BindingFlags.NonPublic | BindingFlags.Instance)
//                  .SetValue(list, 0);

// ✓ 正确写法：
PropUtils.SetProperty(light, "m_Intensity", 5);   // Editor，支持 Undo 和 [SerializeField] 私有字段
var v = PropUtils.GetProperty(light, "m_Intensity");
DebugUtils.Dump(light);                            // 只读查看对象的全部字段/属性/方法
```

**C# 最佳实践**：
```csharp
// 使用 SerializedObject 访问私有字段
var serializedObject = new SerializedObject(component);
var property = serializedObject.FindProperty("mass");
property.floatValue = 10;
serializedObject.ApplyModifiedProperties();
```
注：UnityUse 提供了 PropUtils 类，可被 UCMD 和 C# 脚本显式调用来访问、设置属性（包括被序列化的私有字段）

---

## 5. 条件位置的完整 truthiness（行为增强）【1.0 起冻结】

所有条件位置（`if`/`while`/`for`/三元 `?:`/`&&`/`||`/`!`）统一按以下规则求值：

| 值 | 真假 |
|----|------|
| `bool` | 本身 |
| `null` | false |
| Unity 对象（`UnityEngine.Object`） | 非"假 null"（含已销毁检查，走 Unity 重载的 `==`） |
| `string` | 非空 |
| 数值（int/float/double/...） | 非 0 |
| 集合（`ICollection`/数组/`IEnumerable`） | 有元素 |
| 其余非 null 对象 | **true** |

```ucmd
GameObject go = null;
if (go) { print("not null"); }        // false（Unity 假 null）
if ("hello") { }                       // true（非空字符串）
var l = new List<int>();
if (l) { }                             // false（空集合）；Add 后为 true
if (count) { }                         // count > 0 时 true（非 0 数值）
```

**与 C# 的关系**：这是**有意放松**——C# 仅允许有 `implicit operator bool` 的类型（如 Unity 对象）直接做条件；`if (str)`、`if (list)`、`if (count)` 在 C# 里是编译错误，在 UCMD 里按 Python/JS 风格的 truthiness 运行。动机：LLM 高频生成这些写法（历史版本仅支持 bool/null/Unity 对象，其余抛 "Cannot implicitly convert"）。

**技术背景**：Unity 对象通过 `implicit operator bool` 支持 `if (obj)` 语法，编译器会自动调用该运算符。UCMD 作为动态类型语言，运行时按上方 truthiness 表显式判定。

**C# 最佳实践（写回 C# 时注意）**：
```csharp
// 显式检查 null（推荐，适用于所有类型）
if (go != null) { }
if (list != null && list.Count > 0) { }

// 隐式检查仅适用于 Unity 对象；string/list/数值的隐式条件是 C# 编译错误
if (unityObj) { }
```

---

## 6. UCMD 内置全局函数（LLM 兼容性, 行为增强）【1.0 起冻结】

UCMD 提供了几个内置全局函数，不属于 C# 或 Unity API。其中 `print`/`log`/`warn`/`error` 主要兼容 LLM 常见输出模式，`dump` 为调试扩展，`parseJson` 为数据解析：

```ucmd
print("Hello");          // 输出到控制台和脚本结果
log("Hello");            // print 的别名
warn("Warning!");        // 输出警告（前缀 [Warning]）
error("Error!");         // 输出错误（前缀 [Error]）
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
| `warn(msg)` | ✅ 全局函数 | ❌ 需 `Debug.LogWarning()` |
| `error(msg)` | ✅ 全局函数 | ❌ 需 `Debug.LogError()` |
| `parseJson(json)` | ✅ 全局函数，返回 `Dictionary`/`List` | ❌ 不存在（需 `JsonSerializer`/`JObject.Parse`） |
| `dump()` | ✅ 输出所有变量 | ❌ 不存在 |

> **已移除**：`Schedule`/`CancelRules`/`ListRules`——编排职能不属于 UCMD（脚本是同步单发的短命计算，与 lambda 生命周期闩锁同一哲学）。引擎本体保留在 Editor 侧（`TriggerRuleManager`），作为未来 USL 时间线编排的底座。延时/条件流程目前由 agent 侧编排承担：拆多次调用 + `get_logs` 轮询完成标记。

---

## 7. 类型解析与默认导入（行为差异）【1.0 起冻结】

UCMD 采用 **using-only 解析**（核心短名表 CoreTypeNames 已移除）：类型短名按与 C# 相同的心智模型解析——using 导入什么就看见什么，全局命名空间类型正常查找即命中，全程序集唯一的短名由唯一后缀兜底接住。

### 类型解析优先级

| 优先级 | 类型名称格式 | 示例 | 说明 |
|--------|------------|------|------|
| 1 | 完全限定名 | `System.Collections.Generic.List<string>` | 直接解析 |
| 2 | using 命名空间组合（默认集 + 显式） | `List`, `Vector3`, `Button`（写了 `using UnityEngine.UI;` 时） | 按插入顺序首个命中者胜出；默认集见下方 |
| 3 | 全局命名空间**顶层**类型 | `QuitButton`, `MyHelper` | 无 `namespace` 声明的**顶层**类型按短名解析（first-match-wins）——与 C# 一致：全局类型在正常查找即命中，压过 using 导入的同名类型。嵌套类型不参加（2026-11-11 修复：全局类的嵌套类型 `Namespace` 也是 null，曾以短名入索引劫持裸名——装了 ASE 的工程里裸 `Rect` 被静默解析到 `WindowsUtil+Rect` 而非 `UnityEngine.Rect`）；嵌套类型走 `Parent.Nested` 全名或唯一后缀兜底 |
| 4 | 唯一后缀兜底 | `NavMeshAgent`, `TMP_Text` | 裸短名在全程序集恰有一个 `命名空间.短名` 匹配时解析；多个命中（如 `Button`：UI 与 UIElements 同名）报歧义并列出全部候选与 using 建议 |

### 默认导入集（无需显式 using）

- `UnityEngine`（所有上下文）
- `UnityEditor`（**仅编辑器**——Player 构建经 `#if UNITY_EDITOR` 编译剔除，编辑器 API 在 Player 中本就不可用）：编辑器下 `AssetDatabase`、`EditorApplication` 等短名直达，显式 `using UnityEditor;` 仍被接受（与默认导入去重）；子命名空间类型（如 `UnityEditor.PackageManager.*`）不因此可达，语义与 C# using 一致
- `System.Collections.Generic`：裸 `List<T>`/`Dictionary<K,V>` 等泛型集合无需 using（.NET ImplicitUsings 同源）
- `System`：裸 `String`/`Convert`/`Action`/`Math` 等基础类型顺序确定（不再是后缀碰运气——大写 `String`、`Action` 等在编辑器域是后缀歧义名，`Math` 在装了 Unity.Mathematics 的工程会撞名；usings 命中先于后缀兜底，全部消歧）。扩展方法发现为**精确命名空间匹配**（与 C# 的 using 不递归一致），默认导入 System 不会连带放出 `System.Linq` 的扩展方法

刻意不进默认集的（其余命名空间一律显式 `using`，与真实 Unity C# 一致）：

- **`System.IO`**：避免遮蔽用户项目的 `Path`/`File` 类；`System.IO.File` 等对脚本开放全限定形式（只读白名单 + 工程根沙箱）
- **`System.Linq`**：缺 using 时错误直接给出 using 建议（见第 12 节）。扩展方法按精确命名空间匹配（此前按前缀匹配，`using X` 会连带放出 `X.*` 子树扩展——实测子树里只有 Unity 内部设施如 `PackageManager.UI.Internal.*`，却在默认导入 System 时漏出整个 `System.*` 扩展面冲垮 LINQ 门控，故改为精确）

> **与旧核心短名表时代的差异**——`Button`/`Slider`/`Toggle` 等 UI 类型不再裸用直达（歧义报错，加 `using UnityEngine.UI;` 即恢复）；裸 `Math` 从 UnityEngine.Mathf 翻转为 `System.Math`（`Mathf` 本就可裸用）；用户项目全局命名空间类型现在压过默认导入的同名类型（C# 语义）。

### 非默认命名空间类型使用方式

```ucmd
// ✅ 正确：全局命名空间类型（无 namespace 声明）可直接用短名
var comp = go.GetComponent<MyCustomType>();  // MyCustomType 没有 namespace

// ❌ 错误：有命名空间的类型若不在默认集、非唯一后缀，不能直接使用短名
var obj = new MyCustomType();  // 若 MyCustomType 在某个 namespace 下且存在同名歧义

// ✅ 正确：使用完全限定名
var obj = new MyNamespace.MyCustomType();

// ✅ 正确：使用 using 指令
using MyNamespace;
var obj = new MyCustomType();

// ✅ 正确：类型诊断（不确定类型是否能解析时）
if (canResolveType("MyCustomType")) {
    print("可解析");
} else {
    print(findType("MyCustomType"));  // Type.ToString() 即实际全名
}
```

### 设计理由

1. **透明可推理**：解析行为与 C# 心智模型一致（using 决定可见性），不再依赖一张对用户和 agent 都不可见的短名映射表
2. **可维护**：无需手工维护 200+ 条映射（旧表已含指向不存在类型的死条目）
3. **C# 保真**：全局类型压过 using、歧义报错列候选，均与真实 C# 行为对齐

---

## 8. 泛型方法的非标准类型参数语法（LLM 兼容性）【1.0 起冻结】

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
| `GetComponent("T")` | ✅ 字符串参数（自动解析类型，消费脚本 `using`） | ❌ 返回 `Component`（非泛型） |
| `GetComponent(T)` | ✅ 类型标识符参数（自动提取类型） | ❌ 编译错误 |
| `GetComponent(typeInstance)` | ✅ 运行时 `System.Type` 实例（如 `Type.GetType(...)` 的返回值） | ✅ `Type` 重载 |

注：`typeof(T)` 已支持（内置函数，返回 `System.Type` 实例，见 §17）；运行时动态类型仍可用 `Type.GetType(...)` 取实例后传入，或直接用泛型/字符串语法。

**支持的方法**：
- `GetComponent`, `GetComponents`
- `GetComponentInChildren`, `GetComponentsInChildren`
- `GetComponentInParent`, `GetComponentsInParent`
- `AddComponent`

> **边界（评测实测定界）**：裸类型名实参的宽容**仅限上列内置包装函数**（它们解包内部的 TypeReference 值）。原生静态方法期望 `System.Type`、不解包——`FindObjectOfType(X)` / `FindObjectsOfType(X)` / `CreateInstance(X)` / `GetBuiltinResource(X)` 会失败，报错直接指路：用泛型形式 `X<T>()`（**含点分类型实参**，`FindObjectOfType<NS.Type>()` 实测可用）或 `X(typeof(T))`。这与 C# 一致（C# 中裸类型名作实参同样编译错误）。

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

**同族宽容：声明上的访问/静态修饰词（2026-10 吸收批次，"支持但不鼓励"）**

`public` / `private` / `protected` / `internal` / `static`（可叠加）出现在**函数声明与类型化声明的类型位之前**时被语法层解析并丢弃，AstBuilder 不入 AST：

```ucmd
public void Setup() { ... }              // 等价于 void Setup() { ... }
private static int Calc(int n) { ... }   // 等价于 int Calc(int n) { ... }
public int counter = 5;                  // 等价于 int counter = 5;
```

**边界（刻意不对称）**：吸收集仅限五个对全局函数语义为空的词——顶层函数本就全局、无类模型，丢弃无语义损失。语义词与类模型暗示词**不吸收**，照常解析错误：`async`（吸收等于静默改写异步意图，ASYNC_SYNTAX 提示指路）、`virtual`/`override`/`abstract`/`partial`（暗示抄类成员代码）、`unsafe`。词本身保持合法标识符地位（`var public = 5` 不受影响）——仅位置吸收，不进关键字表。

**推荐**：直接省略修饰词。吸收是给 C# 肌肉记忆的缓冲垫，不是特性——修饰词在 UCMD 没有任何可观察效果。

---

## 9. UnityEngine.Object 静态方法的全局回退（LLM 兼容性）【1.0 起冻结】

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

注意：全局回退只挂在 `UnityEngine.Object` 上。`GameObject.Find` / `CreatePrimitive` / `FindGameObjectWithTag` 等静态方法必须写显式前缀（`GameObject.Find("Player")`），裸写 `Find("Player")` 会报 "Method not found on type UnityEngine.Object"。

**C# 最佳实践**：
```csharp
// C# 中需要使用完整限定
UnityEngine.Object.Destroy(go);
GameObject.Find("Player");
GameObject.FindGameObjectWithTag("Enemy");
```

---

## 10. 内置上下文变量（LLM 兼容性，行为增强）【1.0 起冻结】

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

## 11. 顶层函数定义（功能子集）【1.0 起冻结】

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
| 嵌套函数定义 | ✅ 允许（外层函数执行时注册为全局函数，外层未执行前不可调用） | ✅ 支持局部函数（C# 7+），词法作用域 |
| 闭包 | ❌ 函数作用域隔离：可读全局（顶层）变量，看不到调用者局部变量（父子函数同名局部变量不冲突） | ✅ 局部函数和 Lambda 支持词法闭包 |
| 变量遮蔽 | ❌ 禁止 | ✅ 允许 |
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

## 12. LINQ 与扩展方法（行为差异）【1.0 起冻结】

`System.Linq` 需要显式 `using System.Linq;`（不在默认导入集，与 C# 一致——默认集与排除理由见第 7 节）。缺 using 时 LINQ 扩展方法解析失败，错误会直接给出 using 建议。

> **Lambda 可用**：表达式体与语句体 lambda 均为合法语法，带谓词/选择器的 LINQ 方法（`Where`/`Select`/`Any(predicate)`/`OrderBy`/`Find`/`Exists`/`RemoveAll`/`Sort(比较器)` 等）全部可用——语义、边界与白名单见[第 21 节](#21-lambda表达式体与语句体)。语句体（`x => { ...; return r; }`）经 `return` 取值，void 体跑副作用。

```ucmd
// 需要 using System.Linq;（与 C# 相同）
using System.Linq;
var arr = new List<int>() { 1, 2, 3, 4, 5 };
arr.Reverse();                          // ✅ 返回 { 5, 4, 3, 2, 1 }（无参形态）
arr.First();                            // ✅ 返回 1
arr.Count();                            // ✅ 返回 5

// ✅ 谓词/选择器形态
arr.Where(x => x > 3).ToList();         // ✅ { 4, 5 }
arr.Select(x => x * 2).ToList();        // ✅ { 2, 4, 6, 8, 10 }（元素为 object，见 §21）
arr.Any(x => x > 3);                    // ✅ true
arr.OrderBy(v => v).First();            // ✅ 1（TKey 经 object 回填，见 §21）
arr.Find(x => x % 2 == 0);              // ✅ 2（List 谓词方法）
arr.Sort((a, b) => b - a);              // ✅ 降序（Comparison 委托）

// 语句体 lambda 同样可用：return 取值 / void 体跑副作用
var f = x => { return x + 1; };         // ✅ f(2) == 3
```

**差异说明**：

| 特性 | UCMD | C# |
|------|------|-----|
| 使用 LINQ 方法 | 需要 `using System.Linq;` | 需要 `using System.Linq;` |
| 无参 LINQ 方法（`First`/`Count`/`Reverse` 等） | ✅ 支持 | ✅ 支持 |
| 表达式体 Lambda 参数 LINQ 方法（`Where`/`Select`/`OrderBy` 等） | ✅ 支持（动态参数——见 §21） | ✅ 支持（静态类型推断） |
| 语句体 Lambda（`x => { ... }`） | ✅ 支持（`return` 经保留通道取值，void 体跑副作用；语义与边界见 §21） | ✅ 支持 |
| `Select` 结果元素类型 | object（TResult 经 object 回填；强类型聚合如 `Sum()` 需先物化再转换，见 §21） | 按选择器静态推断 |
| 扩展方法冲突 | 静默选择第一个匹配项 | 编译错误 CS0121（歧义） |

**注意**：如果第三方库在非 `System.Linq` 命名空间中定义了同名扩展方法（如自定义 `First()`），且脚本通过 `using` 导入了该命名空间，UCMD 会静默选择其中一个（取决于程序集加载顺序），而非像 C# 那样报告歧义错误。

**C# 对照**：
```csharp
// 两边等价；差别只在 Select 结果的元素类型（UCMD=object，见 §21）
using System.Linq;
var arr = new[] { 1, 2, 3, 4, 5 };
arr.Where(x => x > 3).ToList();  // UCMD 与 C# 均支持
```

---

## 13. null 安全运算符（行为一致）

UCMD 支持 `?.`（null 条件访问）、`??`（null 合并）和 `??=`（null 合并赋值），行为与 C# 一致：

```ucmd
// ?. null 条件成员访问和方法调用
obj?.name;
obj?.GetComponent<Rigidbody>();

// ?? null 合并
var result = value ?? "default";

// ??= null 合并赋值
x ??= "fallback";
```

**C# 最佳实践：**
```csharp
// UCMD 和 C# 行为一致
var name = player?.name ?? "Unnamed";
var comp = obj?.GetComponent<Rigidbody>();
x ??= CalculateDefault();
```

## 14. 字符串插值的转义差异（历史差异，均已闭合）【1.0 起冻结】

UCMD 支持 C# 风格插值字符串，包括格式说明符（`{x:F2}`）和对齐（`{x,5}`，脱糖为 `string.Format`）。转义规则历史上与 C# 有两点差异，均已闭合：

1. **（已闭合）**插值文本的转义与普通字符串完全一致：C# 简单转义全集（`\a` `\b` `\f` `\n` `\r` `\t` `\v` `\\` `\"` `\'` `\0`）+ `\uXXXX`/`\UXXXXXXXX` + `\x` 变长十六进制（1-4 位贪婪取位）统一经共享解码器解码——普通字符串、插值文本、char 字面量三形态同表，不可漂移。历史上仅 `\"` 与 `\u`/`\U` 解码、`\n` 等保持字面两字符——LLM 写日志插值 `$"line1\nline2"` 频率极高，字面反斜杠输出属高频踩坑，故闭合。未知/无效转义保持宽松（吞反斜杠留余下字符，`"C:\Users\Public"` 直接可用——对 C# CS1009 的刻意 LLM 友好分歧），三种形态同规则。
2. **（已闭合）`}}` 转义为 `}`**（历史上保持字面两字符——曾是与 C# 相反的已记录分歧，依赖旧行为的脚本见 CHANGELOG BREAKING 条目）。`{{` → `{`（一直与 C# 一致）；单独的 `}` 仍按字面接受（C# 此处报错——保留宽松扩展）；奇数个 `}` 两两配对后余数保持字面（`$"{x}}}}"` → `<x>}}`）：
   ```ucmd
   Debug.Log($"{{{x}}}");   // 输出 {值}（与 C# 一致）
   ```

## 15. try-catch（行为一致）【1.0 起冻结】

try/catch/finally/throw 完整支持（曾为"catch 丢弃、finally 真实"的降级——当时的执行器基础设施不足以安全实现捕捉，见 DesignDecisions）：

- **`try` 块**：按普通块执行
- **`catch` 按子句顺序匹配**：无参 `catch { }` 全匹配；`catch (T)` / `catch (T ex)` 按 `T.IsInstanceOfType(ex)` 匹配，**并额外匹配被包裹异常的 InnerException 链**——反射调用抛出的异常常以包裹形态（`TargetInvocationException` 等）到达，agent 写 `catch (InvalidOperationException)` 期望匹配的是内层真实异常；Inner 链命中时绑定的就是**内层**异常，as-is 命中绑外层本体
- **`finally`**：try 块正常完成、出错（含被捕获/未被捕获）、控制流（break/continue/return）穿透时均执行
- **`throw expr;`**：求值后要求 `System.Exception` 派生实例（否则运行时报错），以原生异常抛出——外层 catch 按真实类型匹配，未被捕获时照常终止脚本并返回错误
- **裸 `throw;`**：仅 catch 处理器内合法（重抛当前异常；在外部为运行时错误）
- **控制流信号不被吞**：`try { return x; } catch { }` 正常返回——执行器用异常过滤器排空 return/break/continue 的控制流信号，裸 catch 不会吞掉它们

**可观测性**（静默吞错的防线）：每个被捕获的异常无条件写一条 `exception caught` 控制台日志（`get_logs --filter "exception caught"` 可见），并附带 `EXCEPTION_CAUGHT` llm_hint——错误恢复的全轨迹对轮询方可见。

```ucmd
var d = new Dictionary<string, int>();
try {
    var v = d["missing"];          // KeyNotFoundException
} catch (System.Collections.Generic.KeyNotFoundException) {
    print("key absent, using 0");
}

try { throw new System.Exception("boom"); }
catch (System.InvalidOperationException) { print("won't hit"); }
catch (System.Exception ex) { print(ex.Message); }   // boom
finally { print("cleanup"); }

// 重抛：内层处理一半，外层收尾
try { try { Risky(); } catch { LogPartial(); throw; } }
catch (System.Exception ex2) { print("final: " + ex2.Message); }
```

**与 C# 的差异**：catch 类型惰性解析（无异常到达时未解析的类型不报错，异常到达时才校验）；步进调试器中 try-catch-finally **整块原子执行**（内部不单步/不断点——异常路由与步进帧栈模型不合，要观察内部过程去掉 try 再单步）。

---

## 16. 位运算符与转换运算符（行为增强）【1.0 起冻结】

### 16.1 位运算符 `| & ^ ~`

语法与优先级按 C# 规范：`|| < && < | < ^ < & < 相等性`，`~` 为一元运算符。求值语义：

| 操作数组合 | 行为 |
|-----------|------|
| 枚举 `|` 枚举 | 按底层类型计算后回填枚举（`E \| E → E`，C# 语义）；flags 组合 `BindingFlags.NonPublic \| BindingFlags.Instance` |
| 枚举 `|` 整数 | **宽松规则**（C# 需显式转换）：按底层计算返回枚举——LLM 写 layer/mask 组合的常见形态 |
| 整数 `|` 整数 | byte/short 提升为 int，任一 long 则 long |
| bool `&` bool | 非短路逻辑（C# 语义，与 `&&` 的短路相对） |
| 浮点操作数 | **拒绝并报错**（与 C# 一致） |
| 用户类型 | 走 `op_BitwiseOr`/`op_BitwiseAnd`/`op_ExclusiveOr`/`op_OnesComplement` 运算符重载 |

**保持拒绝**：枚举间 `+`/`-` 在 C# 中本就不合法，UCMD 同样报错（需 `(int)` 转换后运算）。

移位 `<<`/`>>`：C# 语义——左操作数决定结果类型与提升（byte/short→int、long→long、ulong→ulong），右操作数只用低 5/6 位（`1 << -1` == `1 << 31`），int/long 右移为算术移位（保符号）。宽松点：枚举操作数按底层值参与、结果为整数不回填枚举；浮点操作数报错（与位运算一致）。语法层用 parser 双 token 序列（刻意不加词法 `>>` token——嵌套泛型 `List<List<int>>` 依赖两个独立 `>`）。

```ucmd
using System.Reflection;
var flags = BindingFlags.NonPublic | BindingFlags.Instance;   // (int)flags == 36
var masked = flags & ~BindingFlags.Instance;                  // 掩码清除
var any = p & q | r ^ s;                                      // 与 C# 优先级一致
```

### 16.2 隐式转换命中重载（binder 层）

方法参数匹配失败时，按以下顺序尝试隐式转换（近似 C# 规则的宽松子集）：

1. 内置数值提升（int→float→double 等，既有行为）
2. **枚举 → 底层数值**（宽松规则；C# 中为显式转换）：int 参数的 API 可直接接收枚举值
3. **用户定义 `op_Implicit`**：运算符定义在源或目标类型上（C# 规则），单跳、不与数值提升链式组合

```ucmd
// LayerMask 定义了 implicit operator int —— 直接命中 CheckCapsule(int layerMask) 重载
Physics.CheckCapsule(a, b, 0.1f, Physics.DefaultRaycastLayers);

// 枚举值传 int 参数
Mathf.Max(0, BindingFlags.NonPublic);   // == 32
```

### 16.3 显式转换 `(T)x`

cast 语法在既有数值互转、int→枚举的基础上新增：

- **枚举 → 数值**：`(int)someEnum` 经底层值
- **用户定义转换运算符**：`(int)someLayerMask` 等，`op_Implicit` 与 `op_Explicit` 均可（cast 语法权限；op_Implicit 优先）

绕行方案 `someLayerMask.value` 仍可用，但不再需要记忆内部结构。

### 16.4 数值跨类型相等性（行为增强）

`==` / `!=` 对数值操作数按 C# 提升语义比较（任一 double → double、任一 float → float、整数族 → long），不再要求精确类型匹配：

```ucmd
32f == 32                 // true（此前为 false——装箱 Equals 按精确类型比较）
Mathf.Max(0, 32) == 32    // 不再因重载返回 float 而意外失败
```

动机：隐式转换命中 float 重载后（如 `Mathf.Max(int, 枚举)`）返回值与整型字面量比较的静默失败。

---

## 17. 反射能力边界（行为增强）【1.0 起冻结】

按**能力**（而非拼写）划界，与 C# 的最大差异是写侧与任意调用：

| 能力 | UCMD | C# |
|------|------|-----|
| `typeof(T)` / `obj.GetType()` | ✅（typeof 为语法规则——实参走类型位：点分/泛型/嵌套/数组均支持；返回 `System.Type` 实例） | ✅ |
| `Type.GetField(s)/GetProperty(s)/GetMethod(s)/GetMember(s)/GetInterfaces/GetCustomAttributes` | ✅（含 `BindingFlags.NonPublic`） | ✅ |
| `FieldInfo/PropertyInfo.GetValue`、反射对象只读成员（`Name`/`FieldType`/`CanRead`/`ReturnType`） | ✅ | ✅ |
| `FieldInfo/PropertyInfo.SetValue` | ❌ 拦截（决策树文案） | ✅ |
| `MethodInfo.Invoke` / `ConstructorInfo.Invoke` / `Type.InvokeMember` | ❌ 拦截 | ✅ |
| `Assembly.Load/LoadFrom/LoadFile`（含 `typeof(X).Assembly.Load(...)` 绕行） | ❌ 双层拦截（静态 + 运行时） | ✅ |

**写入决策树**（拦截错误信息包含同样指引）：

```ucmd
// Unity 对象 + 序列化字段 → PropUtils（Editor：Undo + 持久化，经 SerializedObject）
PropUtils.SetProperty(light, "m_Intensity", 5);

// 纯 C# 对象 / 非序列化运行时字段 / Player 构建 → DebugUtils（失败显式抛错）
DebugUtils.SetFieldValue(manager, "_cache", list);
```

设计动机：

- **读侧没有可划的边界**——`DebugUtils.GetFieldValue` 与 `field.GetValue` 能力完全等价（前者内部就是反射实现）：拦截一种拼写，同样的读取换个名字仍然可达，安全增益为零，唯一效果是逼 agent 多走一轮改写。所以读不设界
- **写侧边界由后果决定**——裸写绕过 Undo 与脏标记管线：改动仅存于内存（场景未被标记修改，不落盘，重载即丢），且可能被后续序列化/Inspector 回写覆盖；PropUtils 经 SerializedObject 才有 Undo 与持久化。写路由是为了**正确性**，不只是安全
- **任意 Invoke 是最尖的边缘**——可调任何私有编辑器 API，是崩编辑器的主要风险面
- DebugUtils.SetFieldValue 对 Unity 对象的序列化字段裸写在编辑器非播放模式下输出回滚警告（不阻断）

注意事项：`GetValue` 可能触发属性 getter 副作用（与 `DebugUtils.GetPropertyValue` 等价暴露）；IL2CPP/Player 构建上被 stripped 的类型读反射可能 `MissingMethodException`（编辑器主战场不受影响）；静态字段的读经 `BindingFlags.Static` 可用，**静态写无通道**（出现真实需求再加指定写 API）。

## 18. 浮点字面量类型（行为修正）【1.0 起冻结】

对齐 C# 规范的数值字面量类型（此前无后缀小数被推断为 float）：

| 字面量 | UCMD 类型（旧版） | UCMD 类型（现在，= C#） |
|---|---|---|
| `0.0` / `1e10`（无后缀小数/指数） | Single | **Double** |
| `0.5f` / `0.5F` | Single | Single |
| `2.5d` / `2.5D`（d/D 后缀，新增支持） | 词法不支持 | Double |
| `42`（无后缀整数） | Int32 | Int32 |
| `@"..."`（逐字字符串，新增支持） | 词法不支持 | String（无转义处理、`""` 转义单引号、跨行保留——Windows 路径首选 `@"C:\Assets"`，免去双反斜杠） |

配套语义：
- **算术提升**：任一 double 操作数 → double 运算（`1 + 0.5` 是 double，不再静默走整数/float 路径）；任一 float → float；全整 → int（`7 / 3` 仍是 2）
- **重载解析**：多个数值重载同时可转换时按亲和度评分选最优——`Echo(3.14)` 选 `Echo(float)` 而非声明在前的 `Echo(int)`（截断）；`new Vector3(0.5, 1, 0)` 依赖 binder 的 double→float 隐式收缩，行为不变
- **动机**：字面量以 object 传递（BinaryFormatter 序列化、`params object[]`、反射参数匹配、C# 拆箱要求精确类型）时 Single/Double 差异会变成远程 InvalidCastException（参见测试项目 Docs/pwcfg_generator.ucmd 存档的事故复盘）。直接 API 调用有 binder 隐式提升兜底，越是隐蔽场景危害越大

### 18.1 十六进制整数字面量（行为增强）

支持 C# 形式的十六进制整数：`0xFF`、`0X10`、`0xdeadBEEF`。类型递进与 C# 有意不同：

| 值域 | UCMD 类型 | C# 类型 |
|---|---|---|
| ≤ int.MaxValue | Int32 | int |
| 超 int、≤ long.MaxValue | **Int64** | uint（跳过，见下） |
| 超 long | **UInt64** | ulong |

- **uint 被有意跳过**：UCMD 算术体系（`+ - * / %`、`==`、`++`）只认 int/long/ulong/float/double，产出一个 uint 字面量会让这些运算掉进运算符重载兜底；升 long 保持掩码形态的字面量为正值（`0xdeadBEEF` = 3735928559，而非符号位回绕的负数）
- 大十六进制字面量完整参与算术提升（long/ulong 档已并入 double > float > ulong > long > int 递进）、位运算、相等性比较（任一 ulong → ulong 比较）
- 不支持：U/L 后缀（`0xFFL` 需求出现再加）、十六进制浮点（`0x1.8p3`）、数字分隔符 `_`；`0x` 后无数字是语法错误
- 枚举与数值（含 hex 字面量）的 `==`/`!=` 取枚举底层值做数值比较

## 19. 集合与对象初始化器（行为增强）【1.0 起冻结】

支持 C# 的 `new T(...) { ... }` 初始化器语法（此前 `{` 直接语法错误）：

| 形式 | 语义 |
|---|---|
| `new List<int> { 1, 2, 3 }` | 集合初始化器：逐元素 `Add(item)`（含构造参数并存：`new List<int>(8) { 7, 8 }`） |
| `new Dictionary<K,V> { { k1, v1 }, { k2, v2 } }` | 二元嵌套 brace → `Add(key, value)` |
| `new Foo { Prop = value }` | 对象初始化器：属性/公共字段赋值（Unity 对象经 SerializedObject 通道，`new GameObject("x") { tag = "EditorOnly" }` 可用） |

规则与 C# 对齐的要点：
- 集合初始化器要求类型实现 `IEnumerable` 且有 `Add` 方法（C# 规范判定法），否则报清晰错误
- 集合元素与属性赋值**不能混用**（C# 同样禁止）：`{ 1, Capacity = 2 }` 解析期报错
- 对象初始化器的成员必须可写（只读属性/不存在成员 → 运行期清晰报错）；`:` 分隔符只在匿名对象 `new { x : 1 }` 里可用，类型化对象初始化器要求 `=`
- 元素/属性值可以是任意表达式（变量、算术、索引访问、方法调用）
- 数组初始化器（`new T[] {...}` / `new[] {...}`）行为不变（与 binder 的宽松枚举规则一致）：`myEnum == 0x9`、`(int)myEnum == 0x9` 都成立。C# 编译器直接拒绝 `enum == int`，UCMD 选择放行——否则 layer/flags 场景会静默得到 false
- 替代写法（历史兼容）：`System.Convert.ToInt32("FF", 16)`

---

## 20. 已知运行时宽容（低优先队列，如实记载）【1.0 起冻结】

系统审计后**刻意保留**的静默宽容——低频、修复收益低于破坏面，按 C# 语义它们多为编译错，UCMD 以运行时宽容处理。记载于此供 agent 预期行为。NU-71 逐条签字后本表全部冻结：1.0 起不再"转严格"，唯一的语义破坏边界是主版本线。

| # | 宽容点 | 行为 | C# 对应 | 位置 |
|---|--------|------|----------|------|
| A4【1.0 起冻结】 | 实例方法绑定时 `null` 实参配值类型参数 | 静默传零值/默认值（`AddForce(null)` → Vector3.zero；枚举参数得 0）。静态 binder 已拒绝，仅实例路径宽容 | CS1503/CS0037 | `ReflectionHelper.MemberAccess.cs`（ConvertValue null 分支） |
| A5【1.0 起冻结】 | Dictionary → Vector3/Vector2/Quaternion/Color 转换缺 key | 缺失分量静默置 0（Quaternion/Color 的 w/rgb 置 1），多余 key 忽略 | 无此转换（CS0029） | 同上 |
| A6【1.0 起冻结】 | GetComponent 家族字符串形态的尾参非 bool | `GetComponent("T", 1)` 的第二实参静默忽略，`includeInactive` 默认 false（仅非标准字符串形态可达） | CS1503 | `UnityMethodInvoker.cs` |
| A7【1.0 起冻结】 | Destroy 延迟参数非数值 | 静默 0f（立即销毁）；半记载（XML 注释） | CS1503 | `BuiltinFunctions.Runtime.cs` GetFloatArg |
| A8【1.0 起冻结】 | 跨类型等值比较 `==`/`!=`（`5 == "hello"`、枚举 == 字符串、bool == 字符串等静态不可比配对） | 合法，恒为 False（分支不执行；无警告、不抛错、不强转）——与 Python/Go 运行时等值语义一致。排除：null 比较、数值族互比（§16.4 按值）、枚举-整数（按值）。NU-71 裁决① | CS0019 | `ExecutorBase.Helper.cs` |

同轮已转严格的四项（Destroy 非法参数、foreach 非可迭代、foreach 类型标注、声明初始化器）见[类型定界表](Embedded/script_ref/safety.md)。

---

## 21. Lambda（表达式体与语句体）【1.0 起冻结】

UCMD 支持双形态 lambda。表达式体：`x => x > 3`、`(a, b) => a - b`、`() => 42`、嵌套 `x => y => x + y`；语句体：`x => { ...; return r; }`（`return` 经保留通道退出块并取值，void 体跑副作用；闭包与 LINQ 谓词漏斗对两种形态一致，块体同受 CallDepth 限额与生命周期闩锁覆盖，调试器按整块原子步进）。可出现在 var 初始化器、方法实参、赋值右侧、return 值、插值洞——与 C# 相同的表达式槽位。

**参数动态绑定**（与 C# 的核心差异）：参数不写类型（`(GameObject x) =>` 是语法错误），体内按值的运行时类型解析成员——与 UCMD 其余部分的动态求值一致。

**委托形状白名单**：lambda 只转换为 `System.Func`（0-2 参）、`System.Action`（0-2 参）、`Predicate<T>`、`Comparison<T>`。其余委托类型（含 `UnityAction` 等事件委托、`Converter`、`TimerCallback`…）一律清晰报错——这是"lambda 不做事件订阅/不逃逸脚本生命周期"边界的执行机制：存进**脚本内**的类型化变量合法（见下），存进组件字段后跨脚本使用不承诺。

**闭包语义**（观察行为对齐 C#）：捕获变量而非值——lambda 内外双向写可见；同作用域多个 lambda 共享同一变量；块退出后闭包仍可读写；foreach 每次迭代独立捕获（C# 5+ 语义）。与 C# 的两处可观察差异：① 整条作用域链被捕获而非仅被引用变量（GC 寿命差异，脚本不可见）；② 同块中 lambda 创建**之后**声明的变量，晚调用时对 lambda 可见（C# 编译期即拒绝前向引用——UCMD 宽松一档，方向无害）。

**`Select`/`OrderBy` 的 object 回填**：选择器/键选择器的结果类型无法静态推断（参数是动态的），泛型参数回填为 `object`——`Select` 结果是 `IEnumerable<object>`（元素是装箱值，比较/打印正常）；`OrderBy` 经 `Comparer<object>.Default`（IComparable）排序，数值/字符串键正常，混合键类型按 C# 语义抛错。强类型聚合（`Sum()` 等）没有 `IEnumerable<object>` 重载——物化后转换再累加是正确写法。

**生命周期闩锁**：脚本执行结束后再被调用的 lambda（典型：`Where` 的惰性 `IEnumerable` 存进组件字段后被晚枚举）报干净错误（"invoked after script execution completed"）而非未定义行为。`UcmdBehaviour` 生命周期执行器刻意例外：组件存活期内合法。

**异常冒泡**：lambda 体内异常带体内行列号上抛，可被脚本的 try-catch 按类型捕获（见 §15）；被捕获时同样产生 `EXCEPTION_CAUGHT` hint。

**委托值直呼与类型化存储**：`var f = x => x * 2; f(21);` 成立（变量持有 lambda 令牌时直接调用，参数/返回全动态；实参里的 lambda 也会按需转换，`f(g)` 可组合）。类型化存储是**惰性令牌**：`System.Func<string,bool> isB = s => s.StartsWith("B");` 在声明/赋值/cast 位只校验委托形状（白名单外类型清晰报错），变量里存的是令牌——`isB("x")` 照常直呼，传参时在实参漏斗现造真委托（显式 cast 形态 `(System.Func<string,bool>)(s => ...)` 同效，lambda 需自带括号）。**真委托值一律惰性（委托封禁）**：从 .NET 拿到的委托（反射 `CreateDelegate` 造的、事件读出的、API 返回的，含类型化集合 `new List<Func<int,int>>{...}` 的元素）不可直呼、不可传参、不可写入对象成员——收委托的 API（`Select`/`Sort(comparison)`/`AddListener`…）会在沙盒外调用它，等价于任意方法调用走私；`MethodInfo.CreateDelegate` 已入反射黑名单、`System.Linq.Expressions` 命名空间封禁（铸造源头即拦）。数组/序列的 `Cast<T>()`/`OfType<T>()` 需要显式类型实参（`arr.Cast<GameObject>()`）——泛型参数只活在返回类型里，无可推断。

**不支持**：类型化参数 `(T x) =>`（语法错误——参数动态绑定是本节核心差异）；事件订阅模式（真委托一律惰性，见上）。语句体 `x => { ... }` 已合法，不在此列。

---

## 22. 变量类型绑定与检查时机（行为差异）【1.0 起冻结】

UCMD 变量带**执行期强制的类型绑定**。与 C# 的差异不在"要不要检查"（都检查），在**检查时机**：C# 在编译期整段拒绝（CS0029/CS0266），UCMD 执行到该语句才失败——**此前语句已生效**（部分成功可观测；对 agent 的长脚本，修一行比重写整段便宜）。

| 形态 | 规则 | 实测行为 |
|------|------|----------|
| `var x = 5` | 按初始化值运行时类型绑定（Int32） | 后续 `x = "hello"` / `x = 5.5` 报隐式转换错（"was bound to 'Int32' by its initializing value"） |
| `int i = "hello"` | 按标注约束 | 声明即报错（消息对齐 CS0029，给出显式转换指引） |
| `int x = 1.5f` | 数值窄化没有隐式转换 | 声明即报错（C# 同判，CS0266） |
| `float f = 5` | 数值拓宽走隐式转换，**且值被转换成标注类型** | `f` 是真正的 Single：`f / 2` 得 0.5；`long l = 2147483647; l + 1` 得 2147483648（✅ 与 C# 一致） |
| `byte b = 2` / `b = 3` / `new byte[] { 1, 2, 3 }` / `a[0] = 1` | 范围内的 int 常量表达式隐式转入窄整型（sbyte/byte/short/ushort/uint/ulong） | ✅ 与 C# 一致；常量越界报错（CS0031）；非常量的 int 需要 cast（`byte b = x` → CS0266）；`char c = 65` 同样需要 cast |
| `byte b = 255; b += 1` / `b++` | 复合赋值按 C# 规则：右操作数可隐式转到左边类型时，结果转回左边类型（unchecked） | `b` 得 0；`int i = 1; i += 1.6` 与 C# 一样被拒（CS0266） |
| `foreach (float x in intList)` | 元素按标注类型绑定并转换 | `x` 是真正的 Single（`x / 2` 得 0.5） |
| `var x = null` | **不绑定，保持无约束**——后续任意类型赋值 | C# 编译错误 CS0828；刻意宽松：运行时无类型可绑，"先占位后赋值"是常见写法 |
| 绑定变量赋 `null` | 引用类型绑定放行；值类型绑定拒绝（与显式标注同一规则：`Cannot implicitly convert 'null' to 'Int32'`） | |
| `var go = …; go = transform` | 拒绝（Component 非 GameObject，隐式转换不成立，C# 同判） | |

- **foreach 的 var** 每轮按元素运行时类型重绑定（每轮新作用域，不跨轮泄漏）；显式标注形态逐项按标注类型绑定并转换
- **与函数标注的非对称是刻意的**（对照 §11 的"类型标注为装饰性"）：函数返回/参数标注错误不改变调用行为（调用按名字与实参动态解析），装饰无害；变量类型错误会在后续语句产生真实的类型漂移——错误远离因果行，所以绑定在赋值处拦下
- 全局与函数局部一律适用；隐式转换判定按 C# 的规则（隐式数值转换表 + 常量表达式隐式转换）。方法实参的转换是另一套、更宽松的 binder（§16.2），不受本节约束

**C# 最佳实践（写回 C# 时注意）**：行为几乎一致，唯三处——检查时机在运行时（此前语句已执行）；`var x = null` 在 C# 编译不过（写 `object x = null`）；绑定与约束由解释器在语句边界完成而非编译器。

---

## 23. 隐式类型数组的元素类型推断（1.1.0 起行为变更，C# 对齐）

`new[] { ... }` 的产物从恒 `object[]` 改为 C# 对齐的强类型数组。推断按元素的**运行时类型**折叠：候选只来自元素类型集合，按标准隐式数值表收敛（候选不扩基类——`new[] { d1, d2 }` 两个不同引用类型在 C# 就是 CS0826，编译器实测）。

| 形态 | UCMD 产物 | C# |
|---|---|---|
| `new[] { 1, 2, 3 }` | `int[]`（同型推断） | `int[]` ✅ |
| `new[] { 1, 2.5 }` | `double[]`（数值拓宽，1 → 1d） | `double[]` ✅ |
| `new[] { 1, Convert.ToInt64(5) }` | `long[]`（uint+long 同理 → long） | `long[]` ✅ |
| `new[] { "x", null }` | `string[]`（null 归附引用类型） | `string[]` ✅ |
| `new[] { 1, "a" }` | `object[]`（宽松回退） | CS0826 |
| `new[] { 1, null }` | `object[]`（宽松回退——null 进不了值类型槽） | CS0037 |
| `new[] { d1, d2 }`（不同引用类型） | `object[]`（宽松回退） | CS0826 |
| `new[] { }` / 全部元素 null | `object[]`（宽松回退） | CS0826 |

**行为变更影响（breaking）**：同型/可收敛元素的产物类型变化会传导到 `object[]` 的隐式依赖面——重载选择、`params` 打包、`string.Join` 的重载命中、扩展方法接收者判定（`xs.Select<string, int>(...)` 此前因接收者是 `object[]` 对不上、只能靠定向报错指路，现在正常解析）。异构元素维持 `object[]`：异构数组是 agent 的常用形态（混排汇报、params 打包），UCMD 刻意保留，C# 则直接编译错误。`new T[] { ... }`（显式元素类型）不受影响。

---

## 24. struct 值的成员写入（1.1.0 起行为变更，C# 对齐）

`a.b.c = v` 的链上，`a.b` 求值出一个 struct（值类型）时，再往里的 `.c` 改的是**求值出来的那个值**：它是变量（字段、数组元素）就改得到，是属性 / 索引器 / 方法的返回值就只是一个副本。此前两种情况 UCMD 都落到"对副本写入后静默丢弃"——脚本返回成功，对象什么都没变。现在按 C# 的分界线处理，`+=`、`++`、`--` 与普通赋值同一条路：

| 形态 | UCMD | C# |
|---|---|---|
| `obj.field.x = 5`（`field` 是字段：struct 是变量） | 读-改-写回，字段里的 `x` 真的变了；更深一层的嵌套成员同理 | 合法 ✅ |
| `go.GetComponent<T>().field.x = 5`（链根是方法调用，`field` 是字段） | 同上。链根只求值一次 | 合法 ✅ |
| `obj.prop.x = 5`（`prop` 是属性：返回 struct 的副本） | 运行时错误：指明属性返回的是副本（CS1612），并给出整值替换的写法 | CS1612 编译错误 |
| `go.GetComponent<RectTransform>().localPosition.x = 5`、`rt.localPosition.x++` | 同上，运行时错误 | CS1612 编译错误 |
| `dict["k"].x = 5`、`Vector3.Lerp(a, b, 0.5f).x = 5`（链根本身是计算出来的副本） | 同上，运行时错误 | CS1612 编译错误 |
| `list[0].x = 5`（List 索引器返回副本） | 运行时错误（既有裁定） | CS1612 编译错误 |
| `arr[0].x = 5`（值类型数组的元素是变量） | 读-改-写回（既有行为） | 合法 ✅ |

```ucmd
// ✗ rt.localPosition 是属性，返回 Vector3 的副本——报错，不再静默丢弃
rt.localPosition.x = 1f;
// ✓ 整值替换
var p = rt.localPosition; p.x = 1f; rt.localPosition = p;
```

**行为变更影响（breaking）**：`obj.prop.x = v`、`obj.prop.x++` 此前是"成功但无效"，现在是报错——依赖旧行为（不报错）的脚本会在这一句停下。以类型/命名空间开头的静态链（`Type.Member.x = v`）行为不变。
