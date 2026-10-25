# 语言支持定界与已知陷阱

UCMD 是 C# 语法的子集，出于实现复杂度与单线程执行模型考虑，部分 C# 特性不支持或降级支持；LLM 在生成脚本时应主动避免，改用替代方案。**“已支持”条目是能力参考，不是安全豁免**——敏感操作的拦截见 [safety.md](safety.md)。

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
| **try-catch / throw** | **已支持** | `catch` 按子句顺序匹配（无参全匹配；类型按 as-is 或被包裹异常的 InnerException 链命中——`catch (InvalidOperationException)` 能捕到反射调用抛出的内层异常）、`catch (T ex)` 绑定异常实例、`finally` 在正常/出错/穿透路径均执行；`throw expr;` 要求 Exception 实例、裸 `throw;` 在 catch 内重抛。每个被捕获的异常会写一条 `exception caught` 日志（get_logs 可见）并附 EXCEPTION_CAUGHT hint——静默吞错可观测 |
| **Lambda 表达式（`=>`）** | **表达式体已支持** | `x => x + 1`、`(a, b) => a - b`、`() => 42`：参数动态绑定（不写类型），闭包观察行为同 C#（双向写可见、foreach 每次迭代独立捕获）。委托白名单：Func/Action/Predicate/Comparison（0-2 参）——事件委托（UnityAction 等）与自定义委托类型清晰报错；可存进脚本内类型化变量（`System.Func<string,bool> f = ...`，惰性令牌照常直呼/传参），脚本结束后晚调用报干净错误（不逃逸脚本生命周期）；真委托值（含类型化集合元素 `cap[0]`）一律惰性不可直呼（见上节委托值封禁）。`Select`/`OrderBy` 结果经 object 回填；`Cast<T>()` 需显式类型实参。语句体 `x => { ... }` 仍不支持（LAMBDA_SYNTAX 提示指路） |
| **LINQ 带 Lambda 方法** | **已支持** | `using System.Linq;` 后 `Where`/`Select`/`Any(谓词)`/`OrderBy`/`Find`/`Exists`/`RemoveAll`/`Sort(比较器)` 全可用。边界：`Select` 结果元素为 object（强类型聚合如 `Sum()` 先物化再转换） |
| **async / await** | `await` 被当变量名 | UCMD 同步执行，无需异步；用协程或回调 |
| **switch 语句** | **已支持** | 经典语句形态：case 按节顺序求值对比（非常量 case 可用）、default 兜底、**非末节必须显式收尾**（`break;`/`return`/`throw`/`continue`——漏写是解析错误且报错指路，2026-10 收紧；仅末节可隐式退出）、break 只退 switch、每节独立作用域。`goto case` 与 switch 表达式（C# 8）不在范围 |
| **lock 语句** | `Variable 'lock' is not declared` | UCMD 单线程执行，无需同步锁 |
| **嵌套函数（局部函数）** | 能解析也能执行（外层函数执行后注册为全局函数），但注册时机依赖外层调用，容易误判 | 推荐一律提取为顶层函数 |
| **访问调用者的局部变量** | 函数作用域隔离：只能读自己的参数/局部量与全局（顶层）变量，调用链父子函数同名局部变量互不冲突 | 需要的数据通过参数传入、结果用返回值带出 |
| **数组类型声明** | **已支持**：`int[]`、`System.String[]`（含 is/as 的 `T[]` 后缀） | — |
| **is 运算符（不带变量绑定）** | **已支持**：`obj is T` 返回 bool（`null is T` 为 false）。带绑定的模式匹配（`obj is T x`）仍不支持 | 模式匹配用 `var t = obj as T; if (t != null) ...` |
| **位运算符 `& \| ^ ~`** | **已支持**：优先级与 C# 一致（`&& < \| < ^ < & < ==`）；枚举按底层类型计算后回填、整数正常、浮点操作数报错；`枚举 \| 整数` 放宽可用（C# 需显式转换） | `<< >>` 移位**已支持**：C# 语义（左操作数定型/提升、右操作数低 5/6 位掩码、算术右移）；枚举操作数按底层值参与结果为整数（宽松）；枚举间 `+`/`-` 按 C# 语义保持拒绝（先 `(int)` 转换） |
| **typeof 运算符** | **已支持**：`typeof(T)` 返回 `System.Type` 实例，读反射链（`.GetFields()`/`.GetField("n", BindingFlags.NonPublic)`/`.Name`）直接可用；写/Invoke 仍被拦截（见"反射操作"行） | 实例的类型用 `obj.GetType()` |
| **对象 / 集合初始化器**（`new T { X = 1 }`、`new List<int> { 1, 2 }`） | **已支持** | — |
| **命名参数**（`Foo(arg: 1)`） | `Unexpected token: ':'` | 按位置传参 |
| **泛型类型声明**（含点分基名） | **已支持**：`List<int> l`、`Dictionary<string, int> d`、`System.Collections.Generic.List<int> l` 均可 | — |
| **纯点分类型声明**（`UnityEngine.UI.Button b`、`TMPro.TMP_Text t`） | **不支持（实测定界）**：声明语句报 `Unexpected token: '<命名空间段>'`；泛型后缀是判别因素（上行走通、本行失败）。点分名在**表达式位**正常（`GetComponent(TMPro.TMP_Text)`、`new UnityEngine.Vector3(...)`）；**函数参数标注**接受点分（装饰性） | `var` + 右侧表达式；或 `using` + 短名；或泛型形式 |
| **静态方法的裸点分类型实参**（`FindObjectOfType(X)`、`CreateInstance(X)`） | **不支持**：裸类型名实参仅内置包装函数（`GetComponent`/`AddComponent`）解包 TypeReference；原生静态方法期望 `System.Type` 不解包（报错已改为指路文案） | 泛型形式 `X<T>()`（含点分实参）或 `X(typeof(T))` |
| **foreach 非可迭代对象**（`foreach (Transform x in someGameObject)`） | **报错**：与 C# 一致（CS1579 的运行时等价）——集合既不实现 IEnumerable 也无公开无参 `GetEnumerator` 时报错并指向 `.transform` / `GetComponents<T>()`；此前是静默迭代零次的 no-op | 迭代子物体用 `<gameObject>.transform`；组件用 `GetComponents<T>()` |
| **foreach 循环变量类型标注不匹配**（`foreach (Transform c in stringList)`） | **报错**：与 C# 一致（CS0030 的运行时等价）——标注此前解析后被静默丢弃，错型 item 带着错误类型进循环体、晚爆在别处或静默"成功"；标注类型不可解析同样报诊断 | 标注与元素类型一致，或用 `var` |
| **显式类型声明初始化器不兼容**（`int x = 1.5f;`、`Component comp = go;`） | **报错**：与后续赋值同一 `IsTypeCompatible` 判定（CS0029 风格）——此前声明静默收下不兼容值，后续对同变量赋值反而报错（行为撕裂）。隐式数值宽化（`float f = 1;`）与子类→父类照常允许 | 需要收窄时显式转换：`(int)1.5f`；GameObject/Component 是兄弟类型，需各自正确标注 |
| **Destroy/DestroyImmediate 非法参数**（`Destroy(go.name)`、`Destroy(123)`、无参） | **报错**：与 C# 一致（CS1503/CS7036）——此前静默 no-op、脚本"成功"。`Destroy(null)` 保留 Unity 语义（合法 no-op） | 销毁 Unity 对象本体；Destroy(null) 语义与 Unity 一致 |
| **default 运算符** | **已支持**：`default(T)` 返回类型默认值（值类型零值 / 引用 null）。`default` 字面量（不带括号的 C# 7 形式）仍不支持 | 裸 `default` 写 `default(T)` |
| **delegate / event** | 被当变量名 | 不支持自定义委托/事件 |
| **yield** | 被当变量名 | 用 `List` 收集结果后返回 |
| **unsafe / 指针** | 无法书写 | 不支持 |
| **using 资源语句（IDisposable）** | 只支持 `using Namespace;` 指令，不支持 `using (var x = ...) {}` | 显式调用 `Dispose()`（极少需要） |
| **`?[` null 条件索引器** | 语法错乱 | 用 `if (x != null) v = x[i];` 显式判空 |
| **GameObject 实例 Find（`go.Find("Child")`）** | **不存在**（2026-10 移除吸收特例） | GameObject 没有实例 Find；幻觉调用报错即指路。子物体：`go.transform.Find(name)`（返回 **Transform**，可直接链 transform 成员；能找到未激活子物体；斜杠路径 `"A/B"` 可用；需要 GameObject 时 `.gameObject`）。全场景按名：`GameObject.Find(name)`（仅激活物体） |

### 已知 LLM 陷阱

1. **LINQ + Lambda**：`arr.Where(x => x > 3)` 等谓词/选择器形态已直接可用（`using System.Linq;` 不能少）。仍要避开的是语句体 lambda（`x => { ... }`）——多语句逻辑用 foreach/for 或顶层函数。
2. **try-catch 包裹**：LLM 习惯用 try-catch 处理可能失败的操作，现在**完整支持**（catch 匹配与处理器执行、finally 清理、throw/重抛均按 C# 语义；步进调试器中 try-catch 整块原子执行）。被捕获的异常会在控制台留 `exception caught` 日志——轮询 get_logs 可见错误恢复的全轨迹。
3. **typeof 判断类型**：`if (x.GetType() == typeof(T))` 已可直接使用（typeof 2026-09 起支持，Type 实例可比较）；更惯用的替代是 `x is T` 或 `x.GetType().Name == "T"`。
4. **switch 分发**：switch 语句已支持——**非末节必须显式收尾**（`break;`/`return`/`throw`/`continue`，漏写是解析错误、报错指路），仅末节可隐式退出；无 fallthrough，`goto case` 不支持。
5. **`go.Find(...)` 不存在**：LLM 常幻觉 GameObject 实例 Find（混合 `GameObject.Find` 与 `transform.Find` 的产物）。GameObject 没有实例 Find——子物体用 `go.transform.Find(name)`（返回 Transform，能找到未激活子物体，要 GameObject 时 `.gameObject`），全场景用 `GameObject.Find(name)`（仅激活物体）。报错文案即指路。
