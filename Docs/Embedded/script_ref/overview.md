# UCMD 脚本语言速成

UCMD 是解释执行的 C# 基底脚本语言：改完即跑，无编译与域重载等待，在沙箱内运行。本页是语言速成——**读完即可上手绝大多数 Unity 操作任务**；更深的细节见文末章节索引。

## 最小工作循环（创建 → 改 → 查 → 删）

```csharp
// 创建
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);

// 组件：泛型取、加、改
cube.AddComponent<Rigidbody>();
var rb = cube.GetComponent<Rigidbody>();
rb.mass = 10f;

// 查找（只找激活物体！inactive 用工具端 find_objects）
var player = GameObject.Find("Player");

// 销毁（编辑器内即时生效且可撤销；Play 模式帧末延迟）
UnityEngine.Object.Destroy(cube);
```

## 语言基线

- **类型检查模型**：解释执行、成员按运行时类型解析——var 按初始化值运行时类型绑定（`var x = 5` 后 `x = "s"` 报隐式转换错）、显式标注按标注约束转换；`var x = null` 与运行时为 null 的初始化器（如 `Find` 未命中）不绑定保持动态；类型错误**执行到该语句才报**（此前语句已生效）。赋值兼容检查与 C# **同向但更窄**（数值拓宽仅到 long/float/double，`byte→int` 这类 C# 合法拓宽被拒；null 绑定规则另见 csharp_diff 行为差异表）
- **语句严格以 `;` 结尾**（含 `using`/`break`/`continue`/`return`/`throw`）；块语句由 `{}` 界定；缺分号报 `Expected ';'`
- **声明**：`var` 为默认推荐（类型按初始化值绑定，语义同 C# 的 var）；基元（`int i;`）、using 解析的短名（`Button b;`）、**纯点分**（`TMPro.TMP_Text t;`，无初始化绑 null）、泛型（`List<int> l;`、`System.Collections.Generic.List<int> l;`）与数组形态均可显式；点分名在参数/表达式位置同样可用（`GetComponent(TMPro.TMP_Text)`）
- **默认导入**：`UnityEngine`、`System`、`System.Collections.Generic`（裸 `List<T>`/`Dictionary<K,V>` 直达）；编辑器下另有 `UnityEditor`。**`System.Linq` 需显式 `using`**；扩展方法按精确命名空间匹配（using 不递归）。裸 `File`/`Directory`/`Path` 是歧义短名，IO 用全限定 `System.IO.File`（只读白名单，见 safety）
- **已支持**：字符串插值 `$"..."`、`?.`/`??`/`?[`（null 条件访问与索引）、三元、`as`/`is` 判型与声明模式（`o is T x`，未命中绑 null）、switch 类型模式（`case T x when 条件`）、位运算与移位 `<< >>`、`typeof(T)`、对象/集合初始化器、数组声明与 `int[] a = {1,2}` 简写、`do`-`while`、`switch`（非末节须显式 `break`/`return`/`throw`/`continue` 收尾，末节隐式退出；case 可非常量）、lambda（表达式体 `x => x + 1` 与语句体 `x => { ... }`，LINQ 谓词均可用）、switch 表达式（`x switch { 模式 => 值, _ => 兜底 }`）、try/catch/finally/throw 真语义、`using (var x = f()) {}` 资源语句（Dispose 保证）、顶层函数（递归深度 50）
- **不支持**：语句体 lambda（`x => { ... }`）、`x?[0]`、命名参数、协程/线程、类定义（`public` 等五修饰词在声明位被丢弃吸收，见顶层函数条）
- **反射**：读放行（`typeof`/`GetType()`/`GetField(s)`/`GetValue`）；写与任意 `Invoke` 拦截 → 字段写走 `PropUtils.SetProperty`（序列化字段，Undo）或 `DebugUtils.SetFieldValue`（纯 C# 对象）
- **顶层函数**：`int Fib(int n) { ... }` 或 `function Fib(n) { ... }`；递归限深 50；函数体内定义的函数在外层执行后注册为全局。修饰词（`public`/`private`/`protected`/`internal`/`static`，可叠加）在函数与类型化声明位**解析时丢弃**——能跑，直接省略更干净；`async`/`virtual` 等语义词不吸收（解析错误）

## 常用 API 速查

| 任务 | 写法 |
|------|------|
| 找物体（仅激活） | `GameObject.Find("Player")` |
| 全量查找（含 inactive） | `Object.FindObjectsOfType<T>(true)` |
| 组件 | `GetComponent<T>()` / `AddComponent<T>()` / `GetComponentsInChildren<T>()` |
| 序列化字段写（Undo） | `PropUtils.SetProperty(comp, "fieldName", value)` |
| 私有字段读 | `PropUtils.GetProperty` / `DebugUtils.GetFields` / `Dump` |
| 纯 C# 对象字段写 | `DebugUtils.SetFieldValue(obj, "name", value)` |
| 输出 | `log()` / `print()` / `warn()` / `error()` / `dump()` |
| 类型诊断 | `findType("X")` / `canResolveType("X")` / `listTypesInAssembly` |

## 三大高频陷阱

1. **var 按初始化值的运行时类型绑定**——`var x = 5; x = "s";` 报隐式转换错（与 C# 的 var 同判）；跨类型复用变量用 `var x = null;`（唯一无约束形态）
2. **`GameObject.Find` 不含 inactive 物体**——找不到先怀疑目标未激活，用 `find_objects`
3. **对象创建上限 512/脚本**（只数 UnityEngine.Object）——错误会给出分批/提额两条出路并列出最后 3 个创建；失败前对象不回滚

## 安全边界

网络、进程、注册表、工程外文件写、反射写/任意 `Invoke`、成员级黑名单（`OpenURL`/`EditorApplication.Exit`/对话框等）一律拦截；`System.IO` 仅工程内只读白名单。名单制纵深防御，**非隔离边界——不要执行不可信脚本**。

## 章节索引

| section | 内容 |
|---------|------|
| `builtin` | 类型可见性与成员访问、内置变量/函数、组件 API 类型实参形态、PropUtils/DebugUtils/TmpUtils |
| `csharp_diff` | 与 C# 的行为差异：不支持特性、语义差异、报错形态 |
| `safety` | 安全模型、被拦截类目、执行限制 |
| `addon` | Addon 文件格式、元数据标签、参数注入 |
