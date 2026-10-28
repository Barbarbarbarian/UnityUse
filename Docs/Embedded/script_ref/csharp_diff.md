# 与 C# 的行为差异

UCMD 与 Unity C# 语法高度兼容；本页只列**当前与 C# 表现不同的地方**——与 C# 一致的行为（含曾经不支持、现已对齐的特性）不再记录，能力速查见 [overview.md](overview.md)。

报错形态提示：未注册的 C# 关键字（`await`、`lock`、`delegate` 等）会被词法分析器当作普通标识符，报错形如 `Unexpected token: {X}` 或 `Variable 'x' is not declared`，而不是"不支持该特性"。

安全拦截（反射写、任意 `Invoke`、文件系统、成员黑名单）同样偏离 C# 行为，集中在 [safety.md](safety.md)。

## 不支持（C# 支持、UCMD 拒绝）

| 写法 | 表现 | 替代 |
|------|------|------|
| `await` / `lock` | 被当作变量名（`Variable 'lock' is not declared`） | UCMD 同步单线程执行，无需异步/锁 |
| 命名参数 `Foo(arg: 1)` | `Unexpected token: ':'` | 按位置传参 |
| `default` 字面量（无括号形式） | 不支持（`default(T)` 可用） | `default(T)` |
| delegate / event 声明 | 被当作变量名 | 不支持自定义委托/事件 |
| `yield` | 被当作变量名 | 用 `List` 收集结果后返回 |
| unsafe / 指针 | 被当作变量名（unsafe 块/指针语法不支持；指针面另有安全拦截） | — |
| `using (var x = ...)` 资源语句 | 只支持 `using Namespace;` 指令 | 显式调用 `Dispose()` |
| `?[` null 条件索引器 | 语法错误 | `if (x != null) v = x[i];` |
| `goto case` / switch 表达式（C# 8） | 不支持 | if-else 链 / 每节 `return` |
| 类定义 | 不支持 | 顶层函数 + 内置/已解析类型 |
| `out` / `ref` 参数 | 不支持 | 返回值带回（多个结果用数组/匿名对象） |
| 静态方法的裸点分类型实参 `FindObjectOfType(X)` | 裸类型名实参仅内置包装函数（`GetComponent`/`AddComponent`）解包 TypeReference，原生静态方法不解包 | `X<T>()`（含点分实参）或 `X(typeof(T))` |
| 语句体 lambda `x => { ... }` | 解析错误（附 LAMBDA_SYNTAX 提示） | 表达式体 lambda / foreach / 顶层函数 |

## 行为差异（写法存在、语义不同）

| 主题 | UCMD | C# |
|------|------|-----|
| 变量类型约束的检查时机 | var 与显式标注同规则：var 按初始化值运行时类型绑定（`var x = 5` 绑 Int32）、显式标注按标注，赋不兼容值在**执行到该语句时**失败（此前语句已生效——错误只中止其后执行）。注意运行时为 null 的初始化器（`var go = GameObject.Find(x)` 未命中）同样不绑定——最常用的 Unity 惯用法下严格性恰好不存在 | 编译期整段拒绝（CS0029/CS0266） |
| `var x = null` | 允许且不绑定，保持无约束（后续任意类型赋值）——运行时无类型可绑的刻意宽松（字面 null 与上一行的运行时 null 同规则） | 编译错误 CS0828（无类型可推断） |
| 声明模式 `obj is T x` | **已支持**（2026-10），**总是绑定**：命中绑值、未命中绑 null（类型 T）——解释器无确定赋值分析，取反早返回惯用法（`if (!(o is T x)) return; x...`）直接工作，未命中分支误用得类型化 null 的干净 NRE 而非编译错；绑定变量按 T 类型受赋值检查（var 绑定同规则） | 编译期确定赋值分析：未命中分支引用模式变量是编译错 |
| switch 类型模式 `case T x (when 条件)` | **已支持**（2026-10）：按节顺序类型测试，命中绑定后求值 when 守卫（守卫内可用绑定变量），守卫假继续扫后续标签；绑定只在命中时发生（switch 所在作用域）；`case null:` 走既有非常量 case 机制 | case 须编译期常量（C# 7 类型模式在 C# 侧同样支持）；模式变量作用域限本节 |
| 声明上的访问/静态修饰词 | `public`/`private`/`protected`/`internal`/`static`（可叠加）在函数与类型化声明位被**解析并丢弃**——能跑，推荐省略（顶层函数本就全局、无类模型，丢弃无语义损失）；`async`/`virtual`/`override`/`abstract`/`partial`/`unsafe` 不吸收，照常解析错误 | 修饰词有可见性/静态语义（且 C# 顶层语句不允许修饰词） |
| foreach 迭代变量赋值 | 显式标注形态（`foreach (int item in L)`）对 `item` 赋值**静默放行**（不查类型、改的只是槽位局部副本）；var 形态按 var 绑定规则报错 | 编译错误 CS1654（迭代变量不可赋值） |
| 跨类型 `==` | 静态不可比较的类型对（`5 == "hello"`、`"a" == 1`）合法，返回 False 不报错；枚举与整数按值比较（`mode == 1`）。switch 的 case 对比是同一 `==` 语义（字符串/枚举/数值跨类型可用） | 编译错误 CS0019 |
| 嵌套函数 | 外层函数执行后注册为全局函数（注册时机依赖外层调用）；函数一律不捕获调用者局部变量——数据经参数传入、结果用返回值带出 | 局部函数作用域内捕获外层局部量 |
| lambda 委托转换 | 仅 Func/Action/Predicate/Comparison（0-2 参）；事件委托（UnityAction 等）与自定义委托类型报错；闭包不逃逸脚本生命周期（脚本结束后调用报干净错误） | 委托类型任意；闭包存活不限 |
| LINQ 结果元素 | `Select`/`OrderBy` 结果元素为 object（强类型聚合如 `Sum()` 先物化再转换）；`Cast<T>()` 需显式类型实参 | 强类型推断 |
| `catch (T)` 匹配 | 额外沿被包裹异常的 InnerException 链命中（`catch (InvalidOperationException)` 能捕到反射调用抛出的内层异常） | 只匹配异常本身的运行时类型 |
| 被捕获异常的副作用 | 每个被捕获异常写一条 `exception caught` 日志（get_logs 可见）+ EXCEPTION_CAUGHT hint | 无 |
| switch 的 case 表达式 | 允许非常量（按节顺序求值对比）；末节可隐式退出（非末节须显式收尾，与 C# 一致） | case 须编译期常量；所有节须显式收尾 |
| 位运算与枚举 | `枚举 \| 整数` 免显式转换；枚举参与移位按底层值参与、结果为整数 | 需显式转换 |
| 枚举实参与枚举赋值 | 直接接受 `int` 索引或 `string` 名称（`shadowCastingMode = 2` / `= "On"`） | 须显式转换（`(ShadowCastingMode)2` / `Enum.Parse`） |
| switch 的节作用域 | 每节独立（不同节可重复声明同名变量） | 全 switch 共享一个作用域 |
| Unity 对象的属性/字段赋值 | 序列化字段走 `SerializedObject`（Inspector 同通道，支持 Undo）；对 prefab 实例产生 override 时写一条 Console 日志 | 直接内存写（Undo 须显式 `Undo.RecordObject`）；反射写另被沙箱拦截 |
| 未知/无效转义序列 | 宽松吞反斜杠（`"\u12G4"` → `u12G4`，不报错——Windows 路径 `"C:\Users\x"` 可直接写） | 编译错误 CS1009 |
