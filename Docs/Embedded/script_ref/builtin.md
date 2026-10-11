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
