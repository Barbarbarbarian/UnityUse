# 设计决策

> 本文档面向项目维护者和贡献者，记录 UnityUse 的设计理念和边界。

---

## 核心理念：Script is (Almost) All You Need

> "Less, but Better." — Dieter Rams

UnityUse 采用"精简工具 + 脚本驱动"的设计理念：与其为每个 Unity API 包装独立工具，**工具只做需要专门后端或结构化返回的高频操作（截图、点击、测试、日志、性能分析），任意 Unity API 操作的长尾交给脚本**。脚本系统有两套，按域分工：**UCMD**（C# 风格通用命令脚本——状态摆设、批量操作、查询断言）和 **USL**（时间线式时序脚本——刻意极简：无变量无表达式，帧语义优先，见 [USL.md](USL.md)）。

### 为什么脚本优先，而不是全面工具包装？

| 考量 | 脚本方式 | 工具包装方式 |
|------|----------|--------------|
| **上下文占用** | 一个脚本工具即可表达任意操作 | 每种操作一个专用工具 |
| **学习成本** | LLM 已知，人类熟悉 | 需要学习自定义 API |
| **批量操作** | 一次执行多个操作 | 多次往返通信 |
| **可组合性** | 返回值可直接传给后续步骤 | 难以优雅地传递中间结果 |
| **可扩展性** | 无需修改核心代码 | 每个新需求都要加工具 |
| **可调试性** | 脚本可独立调试 | 工具行为难以复现 |
| **可复用性** | 脚本即 Addon | 工具无法复用 |

**示例：**

```csharp
// 脚本方式：完全兼容 C#，可批量操作，操作命令可组合，返回值直接传递、自然流畅，可保存、调试、后续复用、扩展
var rb = cube.AddComponent<Rigidbody>();
rb.mass = 10;
rb.useGravity = false;
```

```
// 工具包装方式（作为对比）：
add_component(cube_id, "Rigidbody") → 返回 component_id
set_property(component_id, "mass", 10) → 需要额外的 ID 管理
set_property(component_id, "useGravity", false)
```

---

## 四层架构

UnityUse 的能力分为四层：

```
┌─────────────────────────────────────────────────────────────────┐
│                    内置工具 (MCP/CLI)                            │
│  scan, list_hierarchy, get_object, execute_script, ...         │
├─────────────────────────────────────────────────────────────────┤
│                    内置工具类 (脚本可调用)                        │
│  PropUtils, ...                                                │
├─────────────────────────────────────────────────────────────────┤
│                    Addon (可复用的参数化脚本)                     │
│  create_game_object.ucmd, create_toggle.ucmd, ...              │
├─────────────────────────────────────────────────────────────────┤
│                    Unity API (脚本直接调用)                      │
│  GameObject, Transform, Rigidbody, AssetDatabase, ...           │
└─────────────────────────────────────────────────────────────────┘
```

- **内置工具**：MCP Server 或 CLI 提供的顶层命令
- **内置工具类**：脚本中可调用的静态方法，封装高频操作的便捷接口
- **Addon**：用户/LLM 编写的可复用脚本，支持参数化，通过 `list_addons` 发现
- **Unity API**：脚本直接调用，无需额外封装

---

## 内置工具 vs 脚本

### 什么是内置工具

内置工具（Builtin Tools）是指 MCP Server 或 CLI 提供的顶层命令：
- **共有**：MCP 与 CLI 暴露同一套核心工具面（`scan`/`pair`/`execute_script`/`click_ui`/USL 三命令等）——完整清单见 [ARCHITECTURE.md](ARCHITECTURE.md) 工具表；接口真相由代码渲染的 `help` / tools/list schema 承载，本文档不复制清单防漂移
- 文档工具（`workflow`/`script_ref`/`usl_ref`）同为双侧同名命令

### 什么是脚本

脚本是用户/LLM 编写的 UCMD 代码，通过 `execute_script` 执行，直接调用 Unity API 或内置工具类。

### 内置工具的判断标准

**应该作为内置工具：**

1. **会经常被用到** - 高频操作
2. **通常独立使用，不与其他功能组合** - 原子性
3. **系统级操作** - 连接管理（`scan`, `pair`, `connect`）
4. **元信息获取** - 可用脚本列表（`list_addons`）、日志查看（`get_logs`）

**示例分析：**

| 操作 | 经常用 | 独立使用 | 应该是内置工具？ |
|------|:------:|:--------:|:----------------:|
| `list_hierarchy` | ✓ | ✓ | ✓ 查看场景结构 |
| `get_object` | ✓ | ✓ | ✓ 查看物体详情 |
| `capture_screenshot` | ✓ | ✓ | ✓ 让 LLM 了解场景状态 |
| `AddComponent` | ✓ | ✗ | ✗ 通常与 new GameObject 等组合 |
| `new GameObject` | ✓ | ✗ | ✗ 通常与设置属性等组合 |

**应该通过脚本实现：**

1. **创建/修改场景对象** - `new GameObject()`, `AddComponent()`
2. **修改属性** - `transform.position = ...`
3. **批量操作** - 循环创建、批量修改
4. **复合操作** - 创建 + 配置 + 关联的完整流程

---

## 内置工具类：脚本可调用的静态方法

### 为什么需要内置工具类

某些高频操作虽然可以通过 Unity API 实现，但使用起来不够便捷。内置工具类提供**可组合使用的方便方法**，解决这些常见需求。

### 内置工具类的定位

内置工具类是脚本中可调用的静态方法，封装复杂操作为简洁接口：

```csharp
// 设置私有字段值需要 SerializedObject，直接调用太繁琐
// PropUtils 封装了这些细节，提供简洁接口
PropUtils.SetProperty(component, "moveSpeed", 10.0f);
```

### 内置工具类的判断标准

**应该添加内置工具类：**

1. **高频操作，但直接调用 Unity API 太繁琐**
   - 序列化属性访问 → `PropUtils`

2. **可组合使用，能在脚本中与其他操作配合**

**不应该添加内置工具类：**

1. **简单的 Unity API 调用** - 脚本直接写即可
2. **可以用现有工具类组合实现的功能** - 保持精简
3. **项目特定的业务逻辑** - 用户自己写脚本或 Addon

### 现有内置工具类

| 工具类 | 用途 | 为什么需要 |
|--------|------|------------|
| `PropUtils` | 访问/修改序列化属性（含 `[SerializeField]` 私有字段） | 需要 SerializedObject，支持 Undo |

### 潜在的内置工具类（待评估）

| 工具类 | 用途 | 必要性评估 |
|--------|------|------------|
| `AssetUtils` | 资产导入/导出/刷新 | ⚠️ 可能过于宽泛，需细化 |
| `PrefabUtils` | Prefab 操作封装 | ❌ 脚本可直接调用 PrefabUtility |
| `EditorUtils` | 通用编辑器操作 | ❌ 过于宽泛，需具体化 |

---

## Addon：可复用的参数化脚本

### Addon 的定位

Addon 是脚本的**可复用形态**。临时脚本经过参数化改造后，可以保存为 Addon，供后续复用、分享或积累。

### Addon 的适用场景

1. **可复用的工作流** - 将常用操作封装为 Addon，避免重复编写
    - 场景布局模板（创建 UI 面板、对话框）
    - 批量操作流程（批量重命名、批量设置材质）

2. **可改造的模板** - 用户可根据自身需求修改 Addon
    - 调整参数默认值
    - 修改实现细节
    - 组合多个 Addon 形成新工作流

3. **可分享的知识** - Addon 可在团队或社区中分享
    - 团队内部的最佳实践
    - 社区贡献的工具集

4. **项目特定需求** - 满足用户自身特有的业务场景
    - 特定组件的配置脚本
    - 项目特有的场景生成逻辑

### Addon 的优势

1. **无需修改 UnityUse 本身** - 扩展功能不需要修改核心代码，保持系统稳定
2. **不污染项目 C# 代码库** - Addon 是 `.ucmd` 脚本文件，不是 C# 代码
    - 不增加编译时间
    - 不引入编译错误
    - 可轻松删除、分享、版本控制
    - 保持项目代码库干净
3. **易于"固化"为正式 C# 代码** - UCMD 语法完全兼容 C#
    - 非常常用的操作可以改写为项目正式的 Editor 工具
    - 渐进式流程：临时脚本 → Addon → 正式 C# 工具

### Addon vs 临时脚本

| 考量 | 临时脚本 | Addon |
|------|----------|-------|
| **生命周期** | 一次性使用，执行后删除 | 长期保存，多次使用 |
| **参数化** | 固定值 | 支持参数，灵活配置 |
| **可发现性** | 无 | 通过 `list_addons` 发现 |
| **文档** | 通常无 | 有元数据（名称、描述、参数说明） |
| **适用场景** | 探索、调试、一次性操作 | 重复任务、团队协作、知识积累 |

---

## Non-Goals（不做的事情）

明确边界，避免功能膨胀。

### 1. 不追求 100% C# 兼容性

**原因：**
- UCMD 是简化的脚本语言，不是完整 C#
- 目标是覆盖常见编辑器操作场景，而非通用编程

**不支持：**
- 类定义、结构体、接口
- 事件回调存储与委托值写入（lambda 双形态——表达式体/语句体——均已支持：动态参数 + Func/Action/Predicate/Comparison 白名单，见 [CSharpCompatibility.md](CSharpCompatibility.md) §21）
- 命名参数；switch 语句、switch 表达式、声明模式（`is T x` 绑定、`case T x when`）与 try-catch/throw 均已支持真语义
- 复杂类型推断（lambda 参数动态绑定，方法泛型推断有限）

> 注：早期版本"不支持 try-catch / 仅 var（无显式类型声明）"的限制均已解除（显式类型声明、真语义 try-catch），此处按现状更新。

### 2. 不为每个 Unity API 包装工具

**原因：**
- 工具定义占用 LLM 上下文
- 维护成本高，跟随 Unity 版本更新困难
- 脚本可以直接调用 Unity API

**替代方案：**
- 使用 `execute_script` 调用任意 Unity API
- 通过 Addon 封装常用操作

### 3. 不支持运行时执行（主要场景）

**原因：**
- 设计目标是编辑器自动化，不是运行时脚本
- 安全限制依赖编辑器 API（如 SerializedObject）

**例外：**
- 部分功能在运行时可降级工作（如反射回退）

### 4. 不追求极致性能

**原因：**
- 脚本主要用于 LLM 编写并执行，比人工操作快即可
- 解释执行模式，不可能达到编译性能

**已做的性能优化：**
- 反射成员缓存（10-50x 加速重复访问）
- 预加载常用 Unity 类型

### 5. 不支持热重载

**原因：**
- 脚本修改后重新执行即可
- 增加复杂性，收益不明显

### 6. 不做通常由 Agent、其他程序或 MCP 提供的功能

**原因：**
- UnityUse 专注于 Unity 编辑器操作
- 避免与现有工具重复，保持精简
- 安全沙箱是核心设计目标，防止脚本破坏项目或系统

**不包括：**

| 功能 | 由谁提供 |
|------|----------|
| 文件读写、代码编辑 | Agent（Read, Write, Edit） |
| Shell 命令执行 | Agent（Bash） |
| 网络请求 | Agent 或其他 MCP（WebSearch, WebFetch） |
| 进程管理 | Agent 或系统工具 |
| 数据库操作 | 其他 MCP |
| 版本控制 | Git CLI 或其他 MCP |

**脚本中禁止的操作：**
- 文件流访问（`FileStream`, `StreamReader/Writer` 等）
- 网络操作（`HttpClient`, `Socket`）
- 进程操作（`Process.*`）
- 反射写 / 任意 `Invoke` / `Assembly` 装载（读侧放行，见决策记录）

**脚本中有限允许的操作：**
- `System.IO.File`/`Directory` 只读白名单方法（路径限于工程目录及 Unity 应用数据目录），详见决策记录

---

## 决策记录

### 2026-03-16: workflow 和 script_ref 文档工具

**问题：** AI Agent 如何了解 MCP Server 的使用方法和脚本语法？

**决策：** 添加 `workflow` 和 `script_ref` 两个 MCP 工具，返回内置文档。

**理由：**
- AI Agent 无法直接访问项目文档文件
- 通过工具调用获取文档，无需外部依赖
- 文档与代码同版本，始终保持同步
- `script_ref` 支持按章节获取（basic、types、control、builtin、safety、addon）

**实现：**
- `workflow()` - 返回完整使用流程指南
- `script_ref(section?)` - 返回脚本语言参考，可选指定章节

**替代方案：** 让 Agent 通过 `SKILL.md` 文件了解用法，但需要额外配置 Skill 路径。

### 2026-03-16: PropUtils 内置工具类

**问题：** 如何让脚本访问 `[SerializeField]` 私有字段？

**决策：** 添加 `PropUtils` 内置工具类，封装 `SerializedObject` 操作。

**理由：**
- 直接使用反射无法访问私有字段（除非使用 `BindingFlags.NonPublic`）
- `SerializedObject` 是 Unity 编辑器的标准方式，支持 Undo
- 封装为静态方法后，语法简洁：`PropUtils.SetProperty(comp, "speed", 10.0f)`
- 同时支持 UCMD 脚本和 C# 代码显式调用

**实现：**
- `SetProperty(target, path, value)` - 设置属性值
- `GetProperty(target, path)` - 获取属性值
- `HasProperty(target, path)` - 检查属性是否存在
- `GetPropertyType(target, path)` - 获取属性类型名

**后续增强（2026-03-17）：** 通过 EditorPropertyHelper 实现无感集成，普通属性访问语法自动使用 SerializedObject。

### 2026-03-17: 未声明变量检查

**问题：** `Debug.Log(undeclared)` 静默返回 `null` 而不报错

**决策：** 抛出 `ScriptRuntimeException`

**理由：**
- 静默失败导致拼写错误难以发现
- 与 C# 语义一致
- 帮助用户在开发阶段发现问题

### 2026-03-17: EditorPropertyHelper 无感集成

**问题：** 如何让用户无感使用 SerializedObject 访问属性？

**决策：** 在 `EvaluateMemberAccess` 和 `AssignValue` 中自动使用 EditorPropertyHelper

**理由：**
- 用户无需了解 SerializedObject 细节
- 自动支持 Undo 和 `[SerializeField]` 私有字段
- 与普通属性访问语法一致

### 2026-03-17: GameObject InstanceId 支持

**问题：** 使用路径（如 `Parent/Child`）引用物体时，同名物体无法区分。

**决策：** 添加 `instance_id` 参数，优先于路径使用。

**理由：**
- `instance_id` 在场景中全局唯一，不会重复
- 路径在同名物体时可能产生歧义
- `EditorUtility.InstanceIDToObject` 可直接通过 ID 获取物体
- 可通过 `list_hierarchy --show-id` 查看 ID

**实现：**
- `GameObjectInfo` 添加 `instance_id` 字段
- `get_object` 添加 `instance_id` 参数，优先于 `path`
- `find_objects` 添加 `instance_id` 返回值

### 2026-03-17: capture_screenshot 相关功能

**问题：** 
- 是否应支持截图功能？
- 作为内置工具、还是 ucmd 插件、还是可被插件调用的工具类？
- 截图功能应支持 Scene View 还是 Game View？
- 如何设计参数？

**决策：**
- 应当支持，并以内置工具方式提供
- 应同时支持 Scene View 和 Game View
- 添加 `view` 参数，可选 `scene`（默认）或 `game`
- Scene View 支持 `target_path`/`target_instance_id` 参数对准物体
- Game View 忽略 target 参数，使用 Main Camera 渲染
- 文件名前缀区分视图类型：`scene_screenshot_` vs `game_screenshot_`

**理由：**
- Game View 截图适合 UI 调试，能看到实际运行效果
- Scene View 截图适合编辑器操作，支持相机对准物体
- 统一工具入口，通过参数区分行为，避免工具膨胀
- 符合"独立使用"的内置工具标准

### 2026-03-18: MCP Server 无状态连接模式

**问题：** MCP Server 使用有状态连接，Unity 编译代码时管道断开，需要手动重连。

**决策：** 改为无状态连接模式，每次工具调用自动建立连接、执行完毕后断开。

**理由：**
- Unity 编译 C# 代码时 Editor 脚本重新加载，管道必然断开
- 无状态模式下下次工具调用自动重连，用户无感知
- 与 CLI 模式一致，统一用户体验
- 无需 `connect`/`disconnect` 工具，简化 API
- 配对配置保存在 `.unityuse/connection` 文件中

**实现：**
- `StatelessToolBase` 基类封装自动连接逻辑
- 自动检测项目名变化并提示重新配对
- `pair` 工具替代原来的 `connect`，仅保存配置

### 2026-03-20: 脚本语法 C# 兼容性设计

**问题：** UCMD 脚本语法应与 C# 保持多大程度的兼容性？

**决策：** UCMD 脚本语法**尽可能兼容 C#**，在少数情况下为了实用性做出增强。

**兼容性原则：**

1. **语法层面** - 采用 C# 语法：
   - 变量声明：`var x = 10;` / `int x = 10;`
   - 数组：`new[] { 1, 2, 3 }` / `new int[] { 1, 2, 3 }`
   - 匿名对象：`new { name = "Hero", level = 10 }`
   - 控制流：`if`, `for`, `foreach`, `while`
   - 运算符：`++`, `--`, `+=`, `? :`, `?.`

2. **行为层面** - 与 Unity C# 行为一致：
   - 整数除法：`5 / 2` → `2`（int）
   - 类型检查：条件必须是 bool，`if (obj)` 需要显式 `!= null`（但 Unity 对象支持隐式 bool 转换）
   - 索引越界：抛出异常而非返回 null

3. **有意的差异** - 为实用性做出的增强：
   - 匿名对象内部实现为 `Dictionary<string, object>`，支持索引器访问和动态添加键
   - 编辑器模式下自动添加 Undo 支持（Destroy、AddComponent、属性赋值）
   - 使用 SerializedObject 访问 `[SerializeField]` 私有字段
   - `null` 值在条件中视为 `false`（`if (go)` 对 null 不报错）

**理由：**
- LLM 已有 C# 知识，无需额外学习
- 脚本可以直接复制到 C# 中运行（除少数增强功能外）
- 降低认知负担，提升开发效率

**相关文档：** `Docs/CSharpCompatibility.md`

### 2026-03-23: 禁止变量遮蔽

**问题：** 是否允许在嵌套作用域中声明与外层作用域同名的变量（variable shadowing）？

**决策：** 禁止变量遮蔽。如果变量已在外层作用域声明，内层作用域再次声明同名变量将抛出异常。

**理由：**
- 虽然禁止遮蔽是 C# 的"安全子集"（不遮蔽的代码在 C# 中完全合法），但仍符合"与 C# 兼容"的原则
- 多层循环和多级作用域本就不该重用循环变量名
- 作为操作脚本/插件使用时，外部代码修改变量名导致与已有内部变量重名，从而引发编译错误的情况不常见
- 防止 LLM 无意中生成遮蔽代码，避免意外行为
- 更可预测的行为：每个变量名在可见范围内唯一，更容易理解代码意图

**错误示例：**
```csharp
var x = 1;
{
  var x = 2;  // 错误：Variable 'x' is already declared in an outer scope and cannot be redeclared.
}
```

**正确做法:**
```csharp
var x = 1;
{
  var y = 2;  // 使用不同的变量名
}
```

### 2026-03-24: 支持泛型方法的非标准语法（LLM 兼容性）

**问题：** LLM 经常生成以下非标准的 GetComponent 调用语法：

```csharp
// LLM 常见的非标准写法
GetComponent("Rigidbody");           // 字符串作为类型参数
GetComponent(Rigidbody);             // 类型标识符作为参数（缺少 typeof）
AddComponent("BoxCollider");         // 字符串作为类型参数
```

标准 C# 语法应该是：
```csharp
GetComponent<Rigidbody>();           // 泛型语法
GetComponent(typeof(Rigidbody));     // typeof 语法
```

**决策：** 支持从参数中提取类型的非标准语法，让 LLM 生成的代码能正常执行。

**理由：**
- LLM 训练语料中存在这种写法，难以完全避免
- 用户复制粘贴的代码可能使用这种格式
- 与其要求 LLM 记住正确语法，不如兼容常见错误
- 不影响标准语法的正常使用

**实现：**
- `UnityMethodInvoker` 检测 `GetComponent` 等方法的首参数类型
- 如果首参数是字符串，尝试解析为类型名
- 如果首参数是 `TypeReference`（类型标识符），直接使用该类型
- 提取类型后，剩余参数继续正常处理

**支持的方法：**
- `GetComponent`, `GetComponents`
- `GetComponentInChildren`, `GetComponentsInChildren`
- `GetComponentInParent`, `GetComponentsInParent`
- `AddComponent`

**示例：**
```csharp
// 以下写法现在都能正常工作
go.GetComponent("Rigidbody");
go.GetComponent(Rigidbody);
go.AddComponent("BoxCollider");
go.GetComponentInChildren("Collider", true);
```

### 2026-04-16: 默认导入 System.Linq

**问题：** LINQ 扩展方法（`Where`、`Select`、`First`、`Reverse` 等）是 C# 中操作集合的基本手段。UCMD 脚本中必须写 `using System.Linq;` 才能使用，增加了 Agent 的认知负担，但并没有安全收益。

**决策：** 将 `System.Linq` 加入 `ExecutionContext` 的默认 using 列表，脚本中无需显式声明即可直接使用 LINQ 扩展方法。

**理由：**
- UCMD 定位为 Agent 脚本，不是通用编程语言；Agent 生成 `.Where()`、`.Select()` 是自然操作
- UCMD 已有 implicit 默认命名空间的先例（如 `UnityEngine` 核心类型不需要 using）
- `System.Linq` 的扩展方法通过 `FindExtensionMethod` 按需发现和缓存，implicit 引入不会影响性能或引入安全问题
- 省去一行 `using System.Linq;` 减少了 Agent 生成代码时的 token 开销和出错可能

**实现：**
- `ExecutionContext` 构造函数中初始化 `DefaultNamespaces` 数组，包含 `"System.Linq"`
- 将默认命名空间添加到 `Usings` 列表

**已知局限：**
- 扩展方法冲突时 UCMD 采用 first-match-wins 策略（遍历程序集顺序），不像 C# 编译器那样报告歧义错误
- 这不是本次引入的新问题，而是 `FindExtensionMethod` 本身的设计局限，实际发生概率极低

**相关文档：** `Docs/CSharpCompatibility.md` 第 15 节

### 2026-04-10: 有限开放 System.IO 只读能力

**问题：** 配置 Unity 时经常需要读取配置文件（如 `ProjectSettings/*.asset`、JSON 配置、Shader 源码等），但 SafetyChecker 完全禁止 `System.IO.File`/`Directory`，导致脚本无法完成这类常见任务。

**决策：** 从 SafetyChecker 移除 `System.IO.File`/`Directory` 的禁令，改为运行时白名单拦截，仅允许只读方法且路径限于工程目录及四个 Unity 应用路径（dataPath、persistentDataPath、streamingAssetsPath、temporaryCachePath）。

**理由：**
- 只读操作潜在危害有限，不会修改文件或系统状态
- 配置 Unity 时读取项目文件是高频需求
- 通过路径沙箱（限制在工程目录及 Unity 应用路径内）进一步缓解安全风险
- LLM Agent 和用户可直接使用 `System.IO.File.ReadAllText(...)` 等 API，无需学习新的工具类

**实现：**
- SafetyChecker 不再拦截 `File`/`Directory` 类型（流类型仍被禁止）
- `BuiltinFunctions.InvokeStaticMethod` 在运行时检查方法白名单
- 白名单：File 9 个方法 + Directory 7 个方法，其余一律拒绝
- 相对路径按工程根目录（`Assets`/`Packages` 的上级目录）解析，`..` 越界拒绝

### 2026-07-22: 解析器前端迁移到 ANTLR4

**问题：** 手写递归下降解析器（`Lexer.cs`/`Parser.cs`）逐渐成为演进的瓶颈：

- 每加一项语法都要小心翼翼地改递归下降代码，成本高、易出错
- 存在一些历史遗留的不合理限制（如三元表达式不可换行、方法链不可跨行），修正它们在手写解析器里同样费劲
- 报错信息粗糙，行列定位不可靠，Agent 排错困难

**决策：** AST 创建部分替换为 ANTLR4 生成的解析器。`.g4` 文法文件成为语法的唯一事实源；旧手写解析器已于 2026-08 完全移除（含 `ScriptRunner.ParserImplementation` 运行时开关与差分测试基准），全部消费方统一走 ANTLR。

**理由：**

- 文法声明式表达，新增/调整语法只改 `.g4` 再重新生成，远比改手写解析器安全
- ANTLR 的错误恢复和行列报告更好，为后续精细化报错打底
- 借迁移之机修复旧限制：不合理的行为（表达式换行等）按"修对"处理，而不是照抄旧行为；有意放松的语法逐项记录在 `tools/antlr/RELAXATIONS.md`
- 正确性不靠信心而靠差分验证：`tools/UcmdHarness` 用语料库对比新旧解析器输出，接受用例要求 AST 逐字段一致（198 例，仅 8 例有意放松）
- ANTLR 运行时（`Antlr4.Runtime.Standard.dll`）在 IL2CPP Player 上实测可用

**实现：**

- 文法：`tools/antlr/UcmdLexer.g4` + `UcmdParser.g4`（唯一事实源，重新生成命令见 `tools/antlr/ANTLR-MIGRATION-REPORT.md`）
- 生成代码提交在 `UnityUsePackage/Runtime/ScriptExecutor/Antlr/Gen/`（禁止手改）
- `AntlrDriver` + `AntlrAstBuilder` 把 ANTLR 解析树映射到**既有** AST 节点类型，Executor/SteppableExecutor/SafetyChecker 三个访问者零改动
- 所有消费方（ScriptRunner、单步调试、UcmdBehaviour、Script Debugger 校验）统一走 ANTLR
- 语法变更工作流已固化到 `AGENTS.md`（改文法 → 生成 → 语料差分 → 同步包 → 冒烟验证）

**替代方案：** 继续打磨手写解析器——可行但每项改进的收益递减，且无法解决"改语法高风险"的根本问题；改用 Roslyn 等真 C# 编译——曾评估，与 UCMD 的定位（免编译、安全沙箱、LLM 友好的宽松语法）不符。

**后续：** 观察期后计划删除 legacy 解析器，语料期望固化为 golden files。

### 2026-09-07: 静态 API 拦截器瘦身（只保留行为增强型特例）

**问题：** `BuiltinFunctions` 对 GameObject/AssetDatabase/PrefabUtility/EditorApplication/EditorUtility/Selection/Object 的静态方法做逐 case 拦截，其中约七成是纯转发——用一份**更差的平行实现**复刻了通用反射路径（`FindBestMethod`）已有的能力（三层重载匹配、枚举/默认值/params 处理、显式 `<T>` + using 消费）。这批平行实现是错误温床：using bug（静态泛型不消费脚本 `using`）、`FindObjectOfType<T>(true)` 的 `includeInactive` 被吞、`Instantiate` 多参重载静默丢 `position/rotation/parent`、`Destroy(obj, delay)` 丢延迟、`SaveAsPrefabAsset`/`SaveFilePanel` 守卫越界、`GetPrefabAssetType` 把枚举磨成 string 等，全部只存在于拦截器侧——反射侧从来没坏过。

**决策：** 删除全部纯转发拦截器（`BuiltinFunctions.Editor.cs` 整个文件 + `InvokeGameObjectStaticMethod` + Object 的 `FindObjectOfType`/`FindObjectsOfType` case），这些 API 统一走 `FindBestMethod`。只保留三个"反射给不出等价行为"的特例：

- **Debug.Log/LogWarning/LogError**：双写 Console + 脚本结果 output（需要 ExecutionContext，反射拿不到）
- **Destroy/DestroyImmediate**：编辑器非播放模式改调 `Undo.DestroyObjectImmediate`（换 API 换撤销语义）
- **Instantiate**：泛型方法且脚本通常不写显式 `<T>`，通用反射空类型实参时无法实例化泛型定义（保留手写的 5 个重载分发）

`UnityMethodInvoker` 的类型提取（`GetComponent("字符串")`/`GetComponent(标识符)`/`GetComponent(Type实例)`）不在本轮范围——那是 LLM 非标准语法的入口，有独立存在价值。

**理由：**

- 一份实现 = 一份错误面；拦截器侧缺测试覆盖、靠 case-by-case 打补丁生长
- 反射路径的错误提示更全（列候选重载 + 指出首个不匹配参数），拦截器的静默降级（丢参/丢返回值）是"预期不符"的直接来源
- Unity API 演进时零维护成本（反射自适应新重载）
- 历史包袱可弃：属性当方法调用的死代码（`Selection.get_*`、`EditorApplication.isPlaying()`）无任何调用方

**验证：** 650 条 headless 全量回归通过（含删除前新增的 Find*/Instantiate/CreatePrimitive 反射路径等价性用例），MyGame 实测 repro/addon/parity 脚本全部通过。

**行为变更（有意）：** `PrefabUtility.GetPrefabAssetType/GetPrefabInstanceStatus` 返回枚举而非字符串（与 C# 一致）；未匹配任何重载的调用现在报"方法存在但重载不匹配"而非静默降级；裸全局 `Find(...)` 等此前文档宣称的 GameObject 回退实际从未生效（回退只挂 UnityEngine.Object），文档表格已修正。

**替代方案：** 逐个修拦截器的参数透传（已作为独立一轮完成并验证）——但平行实现的问题会反复再生；给 `FindBestMethod` 加通用泛型推断后连 `Instantiate` 拦截也可删——与 `MethodResolution.cs` 已记录的"不做通用合一（过度设计）"决策冲突，未采纳。

### 2026-09-08: 反射系统按能力分面（读放行 / 写走指定写通道 / 调用与装载全拦）

**问题：** LLM 生成的诊断脚本高频携带反射（`BindingFlags`、`GetField`、`typeof`），四层拦截（SafetyChecker 类型名单、ReflectionCallGuard 运行时守卫、LlmHintChecker 提示、typeof 显式报错）全部拒绝——但读侧能力早已通过 `DebugUtils.GetFieldValue` 等白名单等价泄出，边界是"拼写神学"，每次撞墙都是纯改写往返。同时提示系统开始与现实脱节（P1 位运算修复后 `BindingFlags` 已是一等公民，hint 仍在告警"不支持反射"）。

**决策：** 按**能力**而非拼写划界——

- **读放行**：`typeof(T)`（返回原生 Type 实例）、`GetType()`、`Type.Get*` 元数据 API、`FieldInfo/PropertyInfo.GetValue` 与反射对象只读成员。理由：与 DebugUtils 等价暴露，拦拼写无安全增益；读侧的组合价值（遍历/过滤）正是 LLM 诊断脚本的形态
- **写拦截 + 决策树路由**：`SetValue` 拦截，错误信息给出决策树——Unity 对象+序列化字段 → `PropUtils.SetProperty`（Undo+持久化）；纯 C# 对象/非序列化/Player → `DebugUtils.SetFieldValue`。理由：**写的边界是工程而非神学**——裸写序列化字段改内存镜像，下次序列化回写静默回滚；PropUtils 不是 SetValue 的包装而是语义不同的通道
- **调用与装载全拦**：`MethodInfo/ConstructorInfo.Invoke`、`Type.InvokeMember`（任意私有编辑器 API = 崩编辑器主风险面）；`Assembly.Load` 系双层拦截（静态文本 + 运行时 `typeof(X).Assembly.Load(...)` 绕行形态）
- **DebugUtils 修缮**：写失败显式抛错（原静默 `return false` 是静默失败家族成员）；序列化字段裸写在编辑器非播放模式警告回滚风险；`GetFields/GetProperties/GetMethods` 降 internal（返回的反射对象对脚本半残，脚本面用 `GetFieldNames` 等）
- **LlmHintChecker** 触发正则缩窄到真拦截形态（`SetValue`/`InvokeMember`/`Assembly.Load`），删除 `BindingFlags`/`System.Reflection`/`GetType().GetXxx`/`GetValue` 四个误报源

**威胁模型假设：** 脚本半可信（agent 生成、用户可见结果与可回滚）。若未来纳入"脚本内容不可信"场景（prompt injection），写/调用侧的白名单拼写守门作为集中审计点仍有价值，可重新收紧。

**明确不做：** 静态字段写通道（无真实需求，出现再加指定写 API）；`MethodInfo.Invoke` 任何形式的放行。

**验证：** headless 全量回归（含改写的 Guard/Hint 管线测试与新增 Boundary 套件）；MyGame 实测读链、拦截文案、DebugUtils 抛错；script_ref 文档同步后 republish。

**替代方案：** 全面放行反射（写侧的序列化回滚陷阱与编辑器稳定性不可接受）；维持现状只修提示误报（读侧改写往返的摩擦持续存在，且 hint 与行为的矛盾会训练 agent 忽略提示）。

### 2026-09-16: print/log/warn/error 改为双通道输出（行为变更）

**决策**：`print()`/`log()`/`warn()`/`error()` 此前只写 `result.output`（execute_script 响应），不写
Unity 控制台——`get_logs` 永远查不到，agent 轮询观测脚本执行时会漏掉全部 print 输出（真实事故）。
现与 `Debug.Log` 拦截器的既定双写行为对齐：result.output 保留（向后兼容），同时写
`Debug.Log` / `Debug.LogWarning` / `Debug.LogError`。

**备选与否决理由**：仅改文档/LLM hint（提示"print 不进 get_logs"）——把一致性缺陷转嫁给
每个新会话的 agent 去记忆，观测性损失持续存在；控制台刷屏担忧经评估不成立：脚本中 print
量级通常个位数到几十行，Unity 控制台可折叠、域重载清空。

### 2026-09-16: 输入脚本系统（UIS→USL，2026-10-21 更名）设计定稿

**问题：** agent 驱动的 UI/游戏测试存在时序鸿沟——一轮"观察-决策"往返以秒计，游戏反应窗口以帧计。`click_ui` 这类单发命令无法编排"按住 30 帧、等面板出现再点击"的跨帧序列；UCMD 的同步单帧执行模型（SafetyChecker 封禁阻塞、墙钟超时）表达不了时间语义，塞进去等于把执行器改成协程调度。

**决策：** 新增与 UCMD 并立的输入脚本系统（Unity Input Script，`.uis`），完整规范见 [USL.md](USL.md)。要点：脚本编译为输入事件时间线、帧调度器逐 Tick 推进、可插拔后端（dispatch = ExecuteEvents 复用 click_ui；injected = Input System 虚拟设备 + 绝对 StateEvent）；收敛红线"时间线不是语言"——无变量/表达式/if，自适应逻辑留给 agent 编排循环；坐标系钉死屏幕像素/左下原点 + `@path` 目标糖让坐标成为次要选项；默认时序贴近物理真实（行间隔帧、click 跨 2 帧——单帧 down+up 对轮询代码是低频未测试状态）；中间步骤失败默认早停，`?`/`!` 行级严重度修饰符，无全局续跑无 try 块；`pause_on_finish` 用 `EditorApplication.isPaused`（拒绝 timeScale=EPSILON），配 `paused_by_us` 所有权实现"世界只在脚本驱动期间前进"；单飞三命令接口（run_usl / usl_status / usl_abort），提交形态照抄 execute_script、执行语义异步（wait 短连接轮询 + marker 日志双通道）；错误四要素（位置/原因/上下文救济/补救指向）+ 解析错误一次性全报。解析走 ANTLR 小语法 + NUnit 单测，不带 UCMD 的 harness/corpus 设施；两语法共享 Antlr4.Runtime.Standard.dll 但互不 import，系统间是单向桥（UIS 经 UCMD 表达式查询状态，UCMD 永不驱动输入）。分期：P0 `fill_inputfield` + `get_object screen_rect`（零依赖先行）→ P1 DSL + 调度器 + dispatch → P2 注入后端 + 能力探测 + 截图标注 → P3 v-later 清单（wait-until-true、addon 复用、step_frame 等）。

**验证：** P0（`fill_inputfield` + `get_object` 的 `screen_rect`/`screen_pos`，含共享助手 `UiScreenGeom`）、P1（ANTLR 语法 + 时间线驱动 + 帧调度器双宿主 + dispatch 后端 + 三命令三层 + `usl_ref`）与 P2（注入后端：Input System 虚拟设备 + StateEvent、条件 asmdef、`key/tap/hold/type`、`backend` 参数、能力探测、`click_ui --real` 糖化、截图 `--grid`/`--at` 标注）已实现：headless 全量回归 762 通过 / 0 失败 / 3 忽略（注入测试条件编译——headless 宿主无 Input System 包自动出局，带包工程跑）；MyGame 演练场 Play 模式狗食通过（成功流 / 严格遮挡检测 / 默认告警 / pause_on_finish 与隐式恢复 / 域重载存活 / InputProbe 证实 hold 30f 帧级精确、tap+type 设备层全可见 / `--real` 异步完成 / 网格标注截图目检）。P3（wait-until-true、addon 复用、step_frame 等）按分期实现后逐段验证（Player 狗食、IL2CPP）。

**替代方案：** 输入编排并入 UCMD（需重构 Executor/SteppableExecutor/SafetyChecker 三个 AST 访问者的执行模型，且时序语法塞进 C# 子集徒增 LLM 生成负担，否决）；手写行式解析器（运输链对空白敏感语法不友好、路线图上的块结构与嵌入式表达式使纯行式前提消失，评审后否决改用 ANTLR）。

### 2026-10-05: 编辑器下默认导入 UnityEditor

**问题：** 编辑器自动化是 UCMD 的主战场（`execute_script` 绝大多数调用面向 Editor），但 `AssetDatabase`、`EditorApplication`、`EditorSceneManager` 等高频编辑器类型不在 `CoreTypeNames` 短名缓存里，短名直接报 "Use of undeclared variable"，Agent 必须记得补 `using UnityEditor;` 或写全限定名——纯认知负担，无安全收益。

**决策：** `ExecutionContext.DefaultNamespaces` 在 `#if UNITY_EDITOR` 下追加 `"UnityEditor"`（列于 `UnityEngine` 之后，保持既有解析优先级）：编辑器下默认导入，Player 构建编译剔除——该程序集在 Player 中本就不存在，导入也无从解析。

**理由：**
- 与 2026-04-16 默认导入 System.Linq 同理：UCMD 是 Agent 脚本，省一行 using 就是省 token 和出错面
- 编辑器 API（AssetDatabase/Undo/Selection/EditorSceneManager）本就是脚本的高频使用面，此前已可经显式 using 或全限定名到达
- 安全面零变化：RuntimeTypeGuard 按"解析后的 Type + 成员黑名单"拦截（`EditorUtility.RevealInFinder`、`EditorApplication.Exit` 等照拦），SafetyChecker 静态层无 UnityEditor 条目——默认导入不改变任何东西的可达性，只省去仪式
- 变更只放宽不收紧：此前合法的脚本全部保持合法（显式 `using UnityEditor;` 与默认导入去重共存），只有原先报错的缺 using 脚本变得可用

**实现：**
- 生效路径复用现有机制：`ReflectionHelper.ResolveType(name, usings)` 的 usings 组合循环（精确 `{ns}.{typeName}`，子命名空间类型不因此可达，与 C# using 语义一致）+ `FindExtensionMethod` 命名空间前缀扫描（`UnityEditor.*` 扩展方法在编辑器下默认可见）
- 回归测试：`Executor_EditorType_WithoutUsing_ResolvesInEditor`（用不在 `CoreTypeNames` 缓存的 `AssetDatabase` 证明默认 using 生效）；原 `Executor_As_GenericType_MissingUsing_DiagnosesNamespace` 的缺 using 样本从 `AssetDatabase` 换成子命名空间的 `EditorSceneManager`（必加载的 CoreModule；`PackageManagerClient` 实测其程序集在 headless 批处理域未加载）

**相关文档：** `Docs/Embedded/script_ref/overview.md` 语言基线（默认导入）、`Docs/CSharpCompatibility.md` 第 7 节（2026-10-14 起默认导入与类型解析合并同章）

### 2026-10-14: 移除核心短名表（CoreTypeNames），类型解析纯 using 化

**问题：** 项目初期 UCMD 定位为简单脚本，用一张 211 条的短名→全名映射表（`CoreTypeNames.cs`）规避解析复杂度让项目尽早可用。两个基础机制成熟后（默认导入 + 2026-10 的全程序集唯一后缀兜底），这张表从承重墙退化成半冗余覆盖层，且带来三重代价：对用户与 agent 不透明（`CoreTypeNames` 排在 usings **之前**——脚本写了 `using My.Utils;` 且项目自有 `Image` 类时裸 `Image` 仍被表劫持到 `UnityEngine.UI.Image`）、维护腐化（表内 `Sphere`/`AnimatorController` 指向不存在的类型、`ParticleEmitter` 系是 Unity 4 遗物、`Networking` 系解析完即被 RuntimeTypeGuard 封禁命名空间拦截）、agent 每次调试解析器都可能把 362 行映射表读进 context。

**决策：** 删除 `CoreTypeNames`（表 + 解析分支两处 + 错误文案），默认导入集扩为 `UnityEngine`、`UnityEditor`（编辑器 `#if`）、`System.Collections.Generic`、`System`（`System` 曾因扩展方法前缀扫描冲突短暂撤出，同日扩展发现改为精确匹配后回归，见下一条）。附带修复：`MapTypeAlias`（int→Int32）此前只在内层解析生效，usings 组合循环拿原始 `int` 拼 `System.int` 必然 miss——旧核心表（Int32→System.Int32）恰好兜住这个洞，删表后暴露，映射已提到外层入口。新解析栈：别名 → 全限定 → 泛型（点分路径自动补 `` `N `` arity）→ **usings（默认集+显式，插入序即优先级）** → 全局命名空间类型 → 唯一后缀兜底（歧义报错列候选 + using 建议）。`UnityEngine` 排最前：裸 `Object`/`Random` 钉在 UnityEngine 侧（与旧表结果一致）。

**理由：**
- 透明可推理：解析行为与 C# 心智模型一致（using 决定可见性），LLM 按真实 C# 训练，写 using 本就是自然习惯
- 默认集取 .NET 6 ImplicitUsings 安全子集（SCG）；`System`/`System.IO`（IO 同前遮蔽理由；System 因扩展前缀扫描副作用）与 `System.Linq`（真实 Unity C# 显式习惯，缺 using 有 llm_hint）维持不进——既有决策继续成立
- 全局类型压过 using 导入（旧表时代是"表压过全局"）恰是 C# 真实规则：全局命名空间类型在正常查找即命中，using 只在查找失败时被咨询——语义修正而非破坏

**破坏面（一次性切换，错误自愈导向）：** 裸 `Button`/`Slider`/`Toggle`（UI 与 UIElements 同名）从直达变为歧义报错（列候选 + `using UnityEngine.UI;` 建议，一行自愈——真实 C# 中两个 using 并存本就报歧义）；裸 `Math` 从 `UnityEngine.Mathf` 翻转为 `System.Math`（`Mathf` 本就裸用可达）；`ObservableCollection`/`ConcurrentDictionary` 等非默认命名空间类型靠唯一后缀（大多唯一）或显式 using。既有 addon/samples 全部带显式 using，零影响（盘点实证）。

**验证：** `ExecutorUsingOnlyResolutionTests`（默认集覆盖、Button 歧义自愈、全局压过 using 的 C# 语义 twin 探针、后缀接管非默认命名空间、Math 语义判别）；6 个用裸 UI 类型的既有测试脚本加 `using UnityEngine.UI;`（顺便实证迁移方式）；headless 全量 + 基准 live editor e2e。

**替代方案：** 表降级为"usings 之后的兜底"（保留表即保留不透明，只是换个位置，否决）；过渡期保留表做 deprecation 警告源（与"删表"目标自相矛盾，否决）；保留 `ResolveImplicitTypeAlias` 的 PropUtils/DebugUtils/TmpUtils 三个裸短名（包自身内置 API 面，类比 C# 的 `Math`，文档声明即可——采纳保留）。

### 2026-10-14: 扩展方法发现改为精确命名空间匹配（using 不递归）

**问题：** `FindExtensionMethod` 按**前缀**匹配命名空间（`using X` 连带放出 `X.*` 子树的扩展方法，2026-10-05 "UnityEditor.* 扩展默认可见"即此机制）。这与 C# 不一致（C# 的 using 不递归），也让 `System` 无法进默认导入集——前缀扫描会漏出整个 `System.*` 扩展面（`System.Linq` 免 using 可用，冲垮 LINQ 显式 using 契约），`String`/`Convert`/`Action`/`Math` 等基础短名只能靠环境相关的后缀兜底（大写 `String` 撞 `SerializedPropertyFilters+String`、`Math` 在装 Unity.Mathematics 的工程撞名、`Action` 撞 `System.Xml.XsltOld.Action`）。

**决策：** 匹配改为 `type.Namespace == ns` 精确相等；`System` 回归默认导入集。

**爆炸半径实测（UnityHarnessBenchmark 活编辑器，生产同款检测 `GetCustomAttributesData`）：** `UnityEngine.*` 子树 33 个 / `UnityEditor.*` 子树 38 个扩展类失去"父命名空间 using 即可见"——样本全部是 Unity 内部设施（`PackageManager.UI.Internal.*`、`Experimental.Animations.*` Playable/Job 绑定、`Profiling.Memory.Experimental.*`），无一属于 agent API 面；且明星类 `AnimationPlayableExtensions` 的 Play/Stop 系列在编辑器域连反射都不可见，实际可消费面更小。收益：`System` 确定性回归（上述歧义全部消解），扩展可见性与 C# 心智模型一致。

**验证：** `ExecutorUsingOnlyResolutionTests` 新增扩展精确性三测（父命名空间 using 不泄漏子命名空间扩展 / 精确 using 可用 / LINQ 无 using 仍门控）+ System 基础类型确定性（大写 `String`、`Action` 直达）。

### 2026-10-14: try-catch 真语义（降级退役）

**问题：** 2026-08 起 try-catch 为降级形态（catch 子句与 throw 被 AstBuilder 丢弃、finally 真实）——当时的复杂度评估认为安全实现捕捉不可行。降级比不实现更危险：`try { risky(); } catch { fallback(); }` 的**恢复逻辑永不执行**，agent 以为有兜底继续跑，制造了与全项目"响亮失败"哲学相悖的静默错误路径；降级警告只在日志/hints 里，基准经验证明 agent 经常忽略。

**重新评估（为什么现在可行）：** 当年的三个难点已被后续基础设施消解——(1) 控制流信号交互（break/continue/return 是 C# 异常，裸 catch 会吞掉它们）：**异常过滤器**一行式解决（`catch (Exception ex) when (ex is not BreakException and not ContinueException and not ReturnException)`）；(2) finally 穿透语义：2026-08 已用 C# try/finally 实现且经穿透测试钉死；(3) 异常值形态：错误已归一收敛到 `ScriptRuntimeException`。真正要新做的只剩 catch 匹配/绑定与 throw 语义。

**决策：** catch 按子句顺序匹配——无参全匹配；`catch (T)` as-is 命中**或经 InnerException 链命中**（agent 写 `catch (InvalidOperationException)` 期望匹配被包裹的内层真实异常；链上命中绑定内层本体，as-is 命中绑外层）；类型惰性解析（异常到达时才校验）。`throw expr;` 要求 Exception 实例、以原生异常抛出（保住外层匹配与顶层报告）；裸 `throw;` 经"当前异常"槽重抛（栈式，支持嵌套），仅 catch 内合法。**可观测性防线**：每个被捕获异常写 `exception caught` 控制台日志 + EXCEPTION_CAUGHT 运行期 hint——静默吞错对轮询方可见。SteppableExecutor 维持整块原子执行（异常路由与步进帧栈不合，不变）。

**破坏面：** catch 从不执行变为执行（依赖降级行为的脚本此前已按"恢复逻辑永不运行"写——真语义只会让它们按 C# 预期工作）；`throw` 从丢弃变为真抛出。corpus 11 个 try/throw 用例 dump 变化（CatchClauses 进 AST、ThrowStatement 节点、降级 notes 消失），基线已刷新。

**验证：** `ExecutorTryCatchTests` 16 用例（匹配/绑定/Inner 链/子句回落/裸异常可捕/控制流三向穿透/嵌套/重抛/观测 hint）+ 降级 notes 断言翻转 + headless 全量 + 基准 live editor e2e。

---

### 2026-10-16: 表达式体 Lambda（LINQ 谓词解锁）

**问题：** Lambda 缺失是 UCMD 最大能力面缺口——LINQ 只剩无参形态（`Where`/`Select`/`Any(谓词)` 全废）、`List.Find/Exists/RemoveAll/Sort(比较器)` 不可用，agent 从真实 C# 迁移代码时最高频撞墙。当年不做是因为评估为全功能版（语句体 + 类型化参数 + 类型推断 + 回调存储）的多日项目。

**最小切法（三个"不做"砍掉一半复杂度）：** (1) 仅表达式体——LINQ 只需要表达式体，砍掉"回调里执行语句块 + 步进"的全部复杂度；(2) 参数动态绑定——解释器本就按运行时类型解析成员，静态参数类型系统整个跳过；(3) 委托形状白名单（Func/Action/Predicate/Comparison，0-2 参）——白名单同时就是"不做回调存储/事件订阅"边界的**执行机制**（UnityAction 等不在名单即清晰报错）。

**核心机制：** 惰性令牌（求值 lambda 节点返回 `ScriptLambda`：AST+执行器+作用域链快照，不立即转换）+ `ConvertValue` 单漏斗挂载（14 个实参装配点一次全生效）+ 泛型适配工厂经 `MakeGenericMethod` 造真委托（零 System.Linq.Expressions，走代码库既有反射路径）。闭包 = 共享作用域字典（观察行为对齐 C#：双向写、多 lambda 共享、块后存活、foreach per-iteration；无 Lua 式 open/close——堆字典作用域栈让 close 问题不存在）。`OrderBy` 的 TKey/`Select` 的 TResult 经 **object 回填**（两遍策略：严格推断优先，回填仅兜底——现有解析零变化）。生命周期闩锁（`IsExecutionComplete`）把"惰性 IEnumerable 晚枚举"从未定义行为变成干净报错。

**顺带修复的预存缺陷：** 实例方法数量兜底会盲选无法闭合的开放泛型方法（.NET LINQ 迭代器自带 `WhereListIterator<T>.Select<TResult>` 等优化实例方法）——`IsUnclosableGeneric` 过滤后落到扩展路径解析；带 lambda 实参时 `Sort(IComparer)` 抢在 `Sort(Comparison)` 前——`LambdaArgsFitMethod` 委托形参过滤。

**演化点：** 求值体收敛在 `ScriptLambda.InvokeBody` 单一接缝——将来加语句块 = grammar 加 `ARROW block` 备选 + AST 加可空 `BodyBlock` + `InvokeBody` 加 ReturnException 分支（CallUserFunction 骨架现成），约 1 天；步进进入体不做（沿用 try 块原子先例）。

**验证：** `ExecutorLambdaTests` 20 用例（LINQ 全家/闭包语义逐条/白名单边界/闩锁/异常冒泡含 EXCEPTION_CAUGHT/安全递归）+ 3 个 ARROW_FUNCTION hint 测试翻转 + corpus e62/e63/n26-n28 + headless 1197/0/10 + 基准 live editor e2e（真实场景 Where/Select/OrderBy 全链、闭包计数、委托直呼、lambda 异常被 catch、语句体报错+LAMBDA_SYNTAX）。

---

### 2026-10-21: USL 定名与三决定——时间线语言的升格边界

**问题：** schedule 能力从 UCMD 移除后（编排不是计算语言的活），时序编排的归属需要定：进语言、进工具面、还是进新批处理语言？同时"Unity Input Script"之名在语言升格为通用动作时间线后名不副实。

**决策一（命名）：** **USL = Unity Sequence Language**（时序脚本），扩展名 `.usl`，工具族按产物命名 `run_usl` / `usl_status` / `usl_abort` / `usl_ref`。候选字面也评估过：Interaction 判别力弱（UCMD 同样是交互）；Timeline 与 Unity 自家正撞；UAS 与 UIS 视觉近亲——"Sequence" 正是它与 UCMD 的唯一硬分界：**序列 vs 单发**。内部 C# 标识符（UisDriver 等 56 个 Uis* 类型）当天随后续机械批一并改为 Usl*（不留技术债务）——唯一例外是用户级持久键（快捷键 ID、EditorPrefs 前缀）为保用户绑定/设置原样保留。

**决策二（解释口径）：** UCMD 与 USL 的分界**不是**"输入 vs 非输入"（升格后已死），而是"同步单帧计算 vs 跨帧时序序列"——**UCMD 管"世界是什么样"，USL 管"什么时候发生什么"**。三分法给 agent 的决策规则：观察→工具；操纵/计算→`execute_script`；时序→`run_usl`。这条同时解释了 schedule 为何从 UCMD 被踢（编排不属于计算语言）。

**决策三（`run <ucmd>` 永不做）：** USL 保持**无代码时间线**——`run` 这类万能逃生口会（1）把".usl 是惰性回放数据"的信任基线变成"任意代码"（文档宏前车之鉴，发布后加码=信任语义断崖）；（2）无界同步计算污染帧语义（主线程 3 秒=世界冻结 3 秒）；（3）动词策展制度经济性崩塌。**编排范式**：USL 段 → pause 屏障（`pause_on_finish`/`pause_editor`，§8"世界只在脚本驱动期间前进"）→ UCMD 工具（编辑器暂停不冻编辑循环，`execute_script` 畅通）→ 观察 → 再驱动——计算发生在冻结世界里，确定性反而高于帧间穿插。将来若真翻案（需求应为零），受限形态共识已封存：**仅文件路径、单次执行超时钳制、失败吃 `?` 语义、文档标注逃生口**。

**验证：** 本条为决策备案；实施批次（动作动词/wait-until-true/改名 sweep）各自带 headless 与活体验证。

---

### 2026-10-24: LLM 兼容层判据——吸收输入，不发明输出；go.Find 移除

**问题：** `go.Find("Child")` 特例（UnityMethodInvoker 发明的 GameObject 实例方法，转发 `transform.Find` 并解包返回 GameObject）产生摩擦报告：agent 按 `transform.Find` 心智链 Transform 成员，在返回类型处断裂（"Member not found on GameObject"），且特例无任何文档记载。由此引出产品哲学问题：是否应大幅缩减 UnityMethodInvoker 的转发层、让 UCMD 行为尽量贴 C#？

**决策一（判据，非整体缩减）：** 转发层不裁撤，改为逐条审判的判据——**UCMD 可以比 C# 听得懂更多（输入宽容：吸收 LLM 幻觉调用形态，解析到其在 C# 里的真实意图），但不该说出 C# 不会说的话（输出发明：创造 C# 不存在的成员并强加语义）**。输入宽容收敛：返回值对齐调用方意图，心智模型从未被违背，几乎不产生文档摩擦（`GetComponent("T")` 家族，§8 有评测定界背书）；输出发明产生歧义心智：调用方只能靠最近邻类比脑补语义，类比在返回类型/语义处断裂，摩擦永续且需文档抚养。全量审计 UnityMethodInvoker 五族特例：SetActive/SendMessage（真 API + 报错文案增强，零语义偏差）、GetComponent/AddComponent 家族（输入宽容）全部保留；**go.Find 是唯一输出发明标本，移除**。新便利特例的合入门槛由此确立：同一提交必须带 CSharpCompatibility 条目，且输出发明的默认答案是"不做"。

**决策二（移除而非改返回类型）：** 幻觉 `go.Find` 的意图本身歧义——后链 `.localPosition` 的想要 Transform，后链 `.SetActive` 的想要 GameObject——任何固定返回类型都辜负一半使用；改为返回 Transform 是对既有使用方的静默破坏且仍属发明 API。移除 + 定向报错（指路 `go.transform.Find` / `GameObject.Find` 两个真实形态）让幻觉调用一轮自纠后落在可移植的 C# 知识上：**一个教正确写法的错误，好过永久维护的语义偏差 + 永久的文档负担**。旁证：自家 6 个 UI 模板 addon 的 `parent.Find` 全部是 Transform 接收者的原生调用——发明 API 零内部采用，移除零迁移。

**决策三（特例报错文案全英文化）：** SetActive/AddComponent/SendMessage 特例报错文案从中文改为英文——错误会流经各种 locale 的终端与日志管道，中文在其他 locale 下有乱码/不可读风险；本项目其余报错文案本就是英文，这批是遗留不一致，顺带对齐。

**验证：** ExecutorMethodTests 新增 go.Find 重定向断言与英文文案断言；language.md 特性表 + 陷阱 #5、basic.md 子物体查找正字法同步；headless 全量跑绿。

---

### 2026-10-27: 实例寻址以 project_path 为标识（管道名哈希化 + 内部化）

**问题：** 同名工程并开互抢管道（`unity_use_<项目名>` 单键冲突）；`pair` 只认完整管道名，agent 要连对实例必须记忆内部命名约定。

**决策：** 三步走——(1) 管道名加 8 位路径哈希后缀（规范化工程完整路径的 SHA-256 前 8 位；确定性导出：同名工程并开不互抢、域重载/重启不漂移）；(2) `pair`/scan 以 `project_path` 为实例标识——接受完整路径/路径尾/目录名/host:port，多实例时 CLI 按 cwd 唯一包含自动消歧，保存的配置按 `project_path` 自愈（`PairingPolicy.ReresolveConfig`）；(3) scan 默认不再列出管道名（CLI `--verbose` / MCP `include_pipe_name` 留诊断逃生口）——agent 用户面对的标识是工程路径，管道名是内部实现细节。

**理由：** 工程路径是用户与 agent 天然知道且稳定的信息；管道名拼装规则（尤其哈希）无人应记忆。旧配置（纯管道名）继续被接受，自愈路径单向迁移到 project_path 锚点。

**替代方案：** 保留裸名 + 冲突重试（并开场景依然互抢，否决）；给本地管道面加实例元数据广播（需扩协议——路径哈希是零协议变更的解，采纳）。

### 2026-10-27: script_ref / usl_ref 文档模型重构（delta-pack）

**问题：** script_ref 六章节（basic/types/control/builtin/safety/addon）里 basic/types/control 与 agent 自带的 C# 知识大面积重叠——占 token、与 csharp_diff 边界模糊、每次语言演进要同步多处。

**决策：** 语言参考 = agent 的 C# 知识 + delta。script_ref 收敛为无参 overview（速成 + 索引）+ builtin（宿主 API）/ csharp_diff（行为差异）/ safety（边界）/ addon（格式）四章节；usl_ref 收敛为 overview / reference / examples 三章节（Gherkin 式词汇约定前置于 reference 开篇）。被删章节的非冗余事实吸收进保留章节后退役；DocCatalog KnownKeys、MCP 枚举、CLI help、SKILL 文档地图、发布脚本同步收敛。

**理由：** Luau 兼容页 / TypeScript handbook / Gherkin reference 同构——成熟语言面向 agent 的参考只讲 delta 与宿主边界；重复内容必然漂移（本仓库多次实测）。

**验证：** `dotnet run tools/EmbeddedDocsCatalogTests.cs` 门禁绿；dsh 插件注册冒烟同步更新。

---

### 2026-10-28: 纯点分类型声明合法化——"top agent trap" 退役

**问题：** `TMPro.TMP_Text t;` 这类纯点分声明（无泛型/数组后缀）一直是解析错误，SKILL.md 把它标为 Gotcha #2 "top agent trap"。但语法规则层早已允许（`dottedTypeWithSuffix` 的两个后缀本就可选）——缺口纯在语句路由谓词 `IsVarDeclTypeAhead()`：跳过点分前缀后只认 `[ ]`/`<...>` 两种后继。

**决策：** 谓词补第三种后继——点分链后有**悬垂声明符**且以 `;`/`=` 收尾即路由到声明。判别是纯结构性的（无语义探测）：成员写 `a.b.c = v` 的 `=` 紧跟链尾、裸成员表达式 `a.b.c;` 与链式调用 `a.b.c();` 同理，三者都没有悬垂标识符，天然不匹配——表达式路由零漂移（语料实测）。`Button b;` 两段式因无点分前缀（k=2）不进新分支，仍走 `explicitTypeDeclaration`，既有路由零漂移。缺分号的点分声明报干净的 `Expected ';'`（既有再解析探针），类型拼错在执行期报带候选的类型解析错误。

**理由：** 这是纯放宽（此前必失败的脚本变合法），且补的是 agent 从 Unity C# 带来的合法预期——"与 Unity C# 行为一致"契约下，一个 C# 里天经地义的声明形态长期拒绝，是 trap 而非特性。同时 SKILL Gotcha #2 只死一半：它捆绑的"缺分号报 `Expected ';'` 干净无级联"事实保留，改写为新 #2（九条结构不变）；overview 三大陷阱 #1 由 var 绑定语义接棒。

**验证：** 既有语料 dump 零漂移；新增 4 例（e66 三目标形态 / e67 表达式保持 / e68 与数组泛型共存 / n31 缺分号拒绝）入基线；headless 1341/0；活编辑器六探针全绿（含 `TMPro.TMP_Text t;` 绑 null、任务原例带初始化形态、declare-then-assign、成员写/链式调用/裸成员不受损）。

---

### 2026-10-28: 声明修饰词的位置吸收——五词丢弃，语义词照拒；"支持但不鼓励"

**问题：** `public void Foo() { ... }` 这类 C# 式声明是 agent 肌肉记忆的高频事故（解析错且报错指向第二个词、肇事词不可见）。候选处置三条：保留字化（换来干净报错但仍然拒绝、仍烧一轮，且撞"词只在构造上线那天进关键字表"政策——可见性构造永不上线）；维持现状 + CSHARP_FUNCTION_DEF hint（每回合白费一轮）；**位置吸收**（语法层解析丢弃，脚本直接跑）。

**决策：** 位置吸收，吸收集刻意限定五个对全局函数语义为空的词：`public`/`private`/`protected`/`internal`/`static`（可叠加），覆盖函数声明位与类型化声明位（含 var/显式/纯点分全形态）。**语义词照拒**：`async` 吸收等于静默改写异步意图（ASYNC_SYNTAX 已覆盖）；`virtual`/`override`/`abstract`/`partial` 暗示抄类成员代码（后续常伴随 this/基类调用等更多不匹配）；`unsafe` 涉沙盒面。词本身保持合法标识符（`var public = 5` 不受扰）——仅位置吸收，不进关键字表。实现：三条声明规则加可选 `declarationModifiers` 子规则（文本谓词兜底），三个路由谓词统一经 `DeclarationModifierOffset()` 跳过前导修饰词链；AstBuilder 丢弃，AST/安全层零变化。**CSHARP_FUNCTION_DEF hint 同批退役**——吸收后合法脚本即含该模式，无条件正则必然误报（SWITCH_STATEMENT 同款教训）。

**文档体例（"支持但不鼓励"）：** 机制如实记载（csharp_diff 行为差异行 + §8 同族宽容块），但推荐方向单一——省略修饰词；吸收定位为给 C# 肌肉记忆的缓冲垫，不作为特性宣传。

**验证：** 既有语料零漂移；e69（函数位，含叠加与 protected internal）/e70（字段位，含修饰词+纯点分组合）/n32（async/virtual 仍拒）入基线；headless 1342/0；活编辑器六探针（双位吸收执行成功、标识符无扰、async 拒且带 ASYNC_SYNTAX、virtual 拒且无退役 hint 残留）。

---

### 2026-10-28: 模式绑定落地——is 声明模式"总是绑定"，switch 类型模式"命中才绑定"

**问题：** `o is T x` 与 `case T x when c:` 是 C# 高频惯用法（判型+绑定一步完成、取反早返回），UCMD 此前只能 `as` + null check 两步绕行。评估确认两侧判别均结构性干净：`is T` 后的悬垂标识符、case 里"类型+声明符"并置在表达式语法中都不存在歧义形态。

**决策一（is 总是绑定）：** `o is T x` 命中绑值、未命中绑 null（类型 T）——解释器没有 C# 的确定赋值分析，"命中才绑定"会废掉最高频的取反早返回惯用法（`if (!(o is T x)) return; x...`，C# 靠编译期分析知道 return 后 x 已赋值）；总是绑定让两种分支形态都工作，未命中分支误用得到类型化 null 的干净 NRE 而非声明错。与 C# 的可观察差异（未命中分支可引用，C# 编译期拒绝）入差异表。

**决策二（switch 命中才绑定）：** 只有命中的节才执行，天然不存在确定赋分困境；绑定经 BindPatternVariable 落在 switch 语句所在作用域（declare-or-assign：循环内重复求值安全、同节重进不撞"already declared"）。when 守卫在绑定后求值（`case int i when i > 0` 的 C# 语义），守卫假继续扫后续标签。

**决策三（when 上下文化）：** `when` 照 await/async/yield 先例不进关键字表——文本谓词判定（LT(1)=="when" 且后随非 ':'），`case Light when:` 里 when 是合法声明符。模式类型名与 cast 目标同判封禁集（专用文案），无绑定的 `is T` 维持既有行为零漂移。

**验证：** 既有语料零漂移（仅新 AST 字段的 `= null` 机械行）；e71/e72/n33 入基线（261 例）；headless 1354/0（12 个新测试：绑定/早返回/类型检查/循环重绑/守卫取值与坠落/null scrutinee/封禁双形态/when 标识符）；活编辑器六探针全绿。

---

### 2026-10-28: T1 批次——?[ 条件索引器、using 资源语句、foreach 迭代变量只读

**?[ 条件索引器：** `?.` 的镜像补全。判别在 parser 层（QUESTION+LBRACKET 两 token 前瞻——UCMD 无集合表达式，三元 `? [` 不构成冲突）；target 为 null 时短路返回 null 且**索引表达式不求值**（C# 语义，`x?[i++]` 的 i++ 不跑）。AST 上 IndexerExpression 复用 MemberAccess 的 IsConditional 布尔字段先例。

**using 资源语句：** 编辑器自动化的真惯用法底座（`EditorGUI.ChangeCheckScope`/`EditorGUILayout.DisabledScope` 等 IDisposable 块）。两种资源形态（局部声明无分号 / 表达式）由 LA(2) 与形状二分。语义 = try-finally 包块、异常与控制流信号穿透时都先 Dispose、null 资源跳过释放（C# 同判）；Dispose 走普通实例调用漏斗（守卫链照常，未实现 IDisposable 得成员未找到清晰报错）。新 AST 节点 UsingResourceStatement 让 visitor 接口强制覆盖（SafetyChecker/StatementDescriptor 编译期可见），三个执行器 + 步进器四处 switch 单点走基类实现；步进执行沿 try 块整块原子先例。**单资源声明**（C# 多资源形态罕见，从简）。

**foreach 迭代变量只读（真对齐）：** 旧行为是显式标注形态静默放行改槽位副本——C# 是 CS1654 一律拒绝。选择完整对齐而非只给标注槽加类型检查（同型赋值在 C# 同样非法）：VariableBindingKind 新值 LoopVariable，var/标注两形态统一声明为只读槽位（null 元素绑 object 作标记载体），AssignValue 在类型检查之前按来源拒绝并给复制指引。收紧面：循环内改迭代变量的旧脚本（本就与 C# 不符）开始报错。

**验证：** 语料既有零漂移 + 一处负例报错措辞漂移（`using;` 的错误文案随备选分裂变化，均干净单错，接受）；e73/e74/n34 入基线（264 例）；headless 1365/0（+6 新测试、1 个旧断言随只读语义翻转；using 测试靶因 System.IO 实例面封禁改用 DummyDisposable——MemoryStream 不可作测试资源的环境事实）；活编辑器四探针全绿（含真实 ChangeCheckScope 惯用法与索引侧不求值）。

---

### 2026-10-28: T2 批次——switch 表达式与语句体 lambda；裸 default 明确不做

**switch 表达式（C# 8）：** 模式底座（类型模式/绑定/when/UnityEquals）全部复用上一批的构件，新增仅表达式位规则（postfixOp 新算子——scrutinee 在前，与语句形态 `switch (x) {` 结构性不相交）与臂序求值。臂三形态：常量/null、类型+绑定+when 守卫、弃元 `_`——弃元是文本谓词（`_` 后随 `=>`），照 when 先例 `_` 在其余位置保持标识符。无命中报错并建议弃元兜底臂（C# SwitchExpressionException 的运行时等价）。

**语句体 lambda：** 原计划预留的 InvokeBody 单接缝兑现——块分支经 ReturnException 取值（CallUserFunction 同骨架）、void 形态无 return 得 null；CallDepth 限额与生命周期闩锁天然覆盖。**消歧决策：块备选必须排在表达式备选之前**——`{` 既是 block 起始也是对象字面量起始，ALL(*) 歧义取最早备选，排前使 `=>` 后的 `{` 一律按块解析（C# 判定一致；`x => { a = 1 }` 缺分号是 C# 同款错）。步进调试沿用整块原子先例。LAMBDA_SYNTAX 与 SWITCH_EXPRESSION 两个定向提示随合法化退役（"不支持"文案对合法脚本为假）。

**裸 default 明确不做：** 表达式求值无静态目标位，`return default;` 类形态只能给 null——先天语义缺口；`default(T)` 已全覆盖，为低频形态引入缺口特性不值。

**调试插曲（T4 元素语义备忘）：** T4 元组第四元素是"自动初始化的 List 属性索引"——本批误将 LambdaExpression 的 `new[]{0}` 改为 `int[0]`，Parameters 不再自动 new 成 null，产生追踪了一小时的 NRE（解析树完全正确、visitor 内崩）。连同上一批 IsExpression 同位置的误用，两次教训：**改 T4 元组前先弄清第四元素语义，改完 grep 生成物确认 List 初始化器仍在**。

**验证：** e75/e76 入基线（265 例）；n26（语句体 lambda 拒绝用例）随合法化退役；headless 1371/0（6 新测试 + 3 个旧 fixture 随合法化翻转 + 1 个我自己的断言算错修正）；活编辑器五探针全绿（常量臂/类型+when/返回值/void+闭包/LINQ 块谓词）。

### 2026-10-28: CLI 类型化退出码——Retry 语义为设计轴心

**问题：** CLI 任何失败都退出 1，shell/CI 包装器必须解析输出才能分支；且全量盘点发现五个"失败但 exit 0"的静默洞（未知命令、非法参数、解释器层逃逸异常、`run` 批处理文件缺失、`script_ref`/`usl_ref` 未知 section——错误还全打在 stdout），"任何失败非零"的既有契约实际不成立。

**决策：** 退出码 = f(error.type) 纯函数（unity=1 cli=2 connection=3 protocol=4 timeout=5；130=SIGINT、143=SIGTERM-仅Unix），复用信封已有五分类，不引入第二套分类学。映射本体在 `UnityUseCore.ExitCodeMap`（CLI 工程是 self-contained exe，不可被文件式测试引用——NETSDK1151），锁表测试 `tools/ExitCodeMappingTests.cs` 进 CI build job。对标：unity-cli 17 码表只做**结构对齐**（四列表 + "先按码分支再按 error.type 细分"指引 + POSIX 信号码惯例；数值不对标——他们的 EDITOR_UNREACHABLE/AUTH_ERROR 族压缩进我们的 connection=3，撞号不同义处接受并记录）；gh 四码（只为 CI 特判条件单独立码）；sysexits.h 反例（预设计的通用分类学无人采用——分类必须从自家 type 枚举自下而上映射）。否决的替代方案：维持二值 + stderr 机器标签（包装器仍需解析输出）、失败信封嵌全表（对标发现 unity-cli 实际把表挂在 `unity commands` 命令清单里而非每个信封——我们 help 全表 + 信封只加 `exit_code`/`retryable` 两标量）。契约纪律：已发布码永不改义、永不重排；新码从 6 顺延，准入标准 = 存在不解析输出的 wrapper 需要对该失败采取不同行动。

**理由：** Retry（原样重跑能否成功）是 shell 包装器唯一真实的决策轴；五类 type 现成可映射，零新分类。UCMD parse/safety/runtime 全归 unity=1：wrapper 对三者的行动相同（不重试、修输入），细粒度判别是 agent 的事、走信封字段（kind 判别符另行立项，不捆本批）。SIGINT 显式处理对齐 130：默认路径 Windows 以 NTSTATUS 0xC000013A 终止，pwsh 显示 -1073741510，只有 Git Bash 的 msys 映射碰巧给 130；显式 CancelKeyPress 后两端确定性一致。

**验证：** 锁表 22 断言全过（决策表 + 表完整性 + Retry 指引）并接入 CI；活编辑器实测（双编辑器在线，Git Bash `$?` 与 pwsh `$LASTEXITCODE` 双端一致）：bogus/坏 flag/缺参/未知 section/缺批文件→2，pair 死目标与自动配对歧义→3，get_logs→0，execute_code parse 错与 runtime 错→1；`--json` 信封 `exit_code`/`retryable` 两标量在 cli 与 unity 两类信封中确认，help 文本表与 `help --json` 的 `exit_codes` 数组确认；dsh pnpm test 零影响。protocol=4 与 timeout=5 无法在不干扰共享编辑器的前提下实测（前者需伪造坏帧服务器，后者需侵入 Play 模式或长脚本），由锁表测试 + 发射点 type 标注覆盖。

---

### 2026-10-29: NativeAOT 评估与搁置——维持 IL 单文件 + 伴生符号

**问题：** 自包含单文件发布物 74-80MB/个，NativeAOT 可压到 ~10MB 量级且启动瞬时；是否切换发布形态。

**决策：** 暂不做，维持 IL 单文件 + 伴生 pdb（同日落地）。三道坎：①全库反射 JSON 序列化（含匿名类型信封）是 AOT/Trimming 的共同前提债，需迁移 System.Text.Json source-generator（约一会话量 + 全量回归）；②MCP C# SDK 的 AOT 兼容性未知，需 PoC；③NativeAOT 需目标平台链接工具链——本机只能出 win-x64（linux 需 WSL 且未装发行版、macOS 工具链不可能），"全平台 AOT"必须迁 CI tag 构建（与 release provenance 议题天然合并）。启动理由已被实测削弱：温态 p50=45ms（spawn 基线 7ms，CLR 净成本 ~38ms，20 次分布 ±2ms），且 .NET 10 superhost 单文件不再落盘解压（`%TEMP%\.net` 不重建，首启=温态）——体积是唯一剩余动机。

**路线图（重启时的顺序）：** JSON source-gen 现代化（对现状零损）→ win-x64 PoC（trim 分析器列出全部反射点 + 验证 MCP SDK）→ 跨平台走 CI。

**验证：** 启动测量 2026-10-29（温态 p50=45ms/±2ms；首启=温态且解压目录不重建）；体积对照与伴生符号决策见同日发布批次。

---

### 2026-11-06: 编译新鲜度截止线改为"构建起点"——编译窗口台账

**问题：** `script_compile` / run_tests 守卫以"源 mtime 晚于 dll mtime"判 stale。BioMed 实战中 agent 怀疑编译没生效、touch 源文件后陷入死循环：每次 refresh 都 `post_reload_stale`。交接诊断归因于"编辑落进编译窗口"，但日志复原证伪了它——当次编辑早于 refresh，Csc 读的是新内容。UnitySandbox 受控实验复现出三个缺陷：A 内容相同的改动 → Bee 重跑 Csc 得到逐字节相同产物后早截断，不跑 ILPostProcess/CopyFiles，dll mtime 永不前进 → 永久 stale；B 编辑落在 Csc 读源之后、dll 复制之前 → dll 比文件新却不含编辑 → 谎报 up_to_date（Bee 存编译前签名，下一次构建自愈）；C 改坏后恢复原样 → 同样早截断 → 错误台账只认 assemblyCompilationFinished，永不剪枝 → run_tests 永久拒绝。三者同根：Unity 只对"已复制或失败"的程序集发 Finished，早截断发的是 assemblyCompilationNotRequired，dll mtime 与 Finished 事件都不是"编译已覆盖当前内容"的可靠信号。

**决策：** 截止线 = 产出或确认当前 dll 那次构建的 `compilationStarted` 时刻（Unity 在 `BeeDriver.BuildAsync` 返回后同步触发，早于 Bee 进程读源）。按程序集记录 {起点, 终点, 提交时 dll mtime}，落 Library 文件（跨域重载、跨重启）。源 mtime ≤ 起点视为已编入；落在 (起点, 终点] 判 raced（新增 `raced_assemblies`/`raced_files`）；晚于终点为普通 stale。取舍：
- **不用内容哈希：** 有了按起点排序的 mtime，哈希只能多报"同一编辑落在窗口内的哪一侧"，换来的是每次构建对全部源文件做 I/O。
- **失败构建里的 NotRequired 不算验证：** `--continue-on-failure` 下游被上游失败阻塞时也收 NotRequired，旧记录保留；复制成功的程序集照记。
- **记录绑定 dll mtime 校验：** dll 被未观察到的编译改写过（如批处理构建共用 Library）就回退旧判据，最坏情况退化为改前行为，绝不更差。
- **成功构建里的 NotRequired 剪错误台账：** 失败节点每次构建必重跑，所以 NotRequired 说明当前源能编译。
- **协调器 reason/status 不动：** `post_reload_stale` 仅改文案。旧文案"Sources remain newer than compiled dlls"读起来像编译没生效，正是 touch 循环的推手。

**验证：** 2026-11-06 UnitySandbox 实验 A/A2/B/B2/C 修复前后对照（A：failed→completed；B：up_to_date 谎报→stale+raced；C：永久 compile_failed→一次 refresh 清除）；refresh_verify 式三阶段循环（真实改动、touch 循环、循环内竞态）分别在第 1/1/2 轮验证通过；headless 1468/0（新增 17 测，阴性对照确认执行）。

### 2026-11-21: 包类型默认 internal——收窄用户可见 API 面

**问题：** `UnityMcp.Runtime`/`UnityMcp.Editor` 两个程序集有 285 个顶层 public 类型，而 asmdef 默认 `autoReferenced`，junction 进用户项目后用户的 Assembly-CSharp 能看到全部——但其中真正有文档契约的只有一小撮（script_ref 内嵌文档点名的 PropUtils/DebugUtils/TmpUtils、SKILL.md 字面命令的 BackgroundRunManager、文档化宿主 C# API ScriptRunner、用户挂载组件 Ucmd*Behaviour/UnityUseRuntimeServer、随包 addon findType+AddComponent 依赖的三个 TestFixtures）。其余命令处理器、编辑器窗口、USL 机器、executor 内部全是实现细节，public 只是没关门。约束：`UnityUse.Usl.Injection`（无 IVT 的 asmdef 引用方）与两个测试程序集（有 IVT）、Editor 跨 asmdef 用 Runtime（有 IVT）；UCMD 脚本经反射可达的类型面与可见性无关（`GetTypes()` 不过滤、Public 成员标志照常枚举），故收 internal 不改变脚本行为。

**决策：** 按"默认 internal、按契约 public"翻转：引用表脚本枚举顶层 public 声明 + 全语料引用映射（排除 junction 副本/Publish 归档），两个子代理取证文档契约面与 Injection 最小契约，定 29 名白名单后机械翻转，再由编译器级联补齐三类连带 public——① 生成代码锁定的 AST 核心（AstNode/Expression/Statement/LiteralType/TokenType，Gen 不可改）；② 无 IVT 的 Injection 契约家族（IUslBackend/UslRecorder 等 10 类）；③ 公共签名锁定链（ExecutorBase→ExecutionContext→ScriptResultData 等、UcmdBehaviour protected 成员锁 ScriptParameterHelper/LifecycleExecutor）。最终净翻 188 处声明/102 文件。取舍：
- **成员不动，只翻类型声明**：internal 类型的 public 成员等效 internal，diff 最小。
- **Gen 不可手改**：首轮误翻 `Ast/Generated/*.g.cs`（目录段是 Generated 不是 Gen，排除规则漏了），`git checkout` 回滚——CI t4-codegen 的 drift 闸门是兜底。
- **safety.md 的"可见但禁止"五类（UslCommands/UslScheduler/UslEditorHost/ScriptCommands/ExecutorSettings）一并 internal**：沙箱拦截靠 SafetyChecker 名单与类型可见性无关，文档记载仍为真。
- **Server/Core/CLI 不动**：Core 被跨程序集消费必须 public，Server/CLI 是无引用者的叶子可执行程序，可见性无语义。

**验证：** 2026-11-21 headless 全量 `passed=1532 failed=0 ignored=12`（含 UnityUse.Usl.Injection.dll 编译），UcmdHarness 构建零错误；残留顶层 public 恰为白名单 + 级联锁定集；`git diff` 确认 Gen/Generated 零改动。

**同日追加（UCMD-only 内化，用户提案）：** PropUtils/DebugUtils/TmpUtils/BackgroundRunManager 四类进一步收 internal——可见性挡住用户 C# 的意外依赖，UCMD 反射通道（隐式别名 + 全限定名，`GetTypes()` 全量索引 + Public 成员枚举，均与可见性无关）不受影响；`ScriptRunner` 保持 public（addon.md 文档化的宿主 C# API）。此举同时把上一条决策里"脚本可达是实现巧合"的保留意见转为显式契约：新增 `ScriptAliasVisibilityTests`（隐式别名×3 + SKILL 全限定名形态×1，全部只读探针、不改 EditorPrefs、TmpRenderable 只断言返回 bool 不断言值）——任何重构若改变脚本可达性（换 `GetExportedTypes`、加 `IsVisible` 过滤、隐式别名映射漂移），测试先行失败而不是内嵌文档教用户写的脚本静默死亡。四类头注释已标注 UCMD-only 设计意图，防被"修"回 public。

**同日追加二（收尾清点）：** 对外 C# 面清点为 40 类型（设计契约 11 + Injection 契约 10 + 编译器级联锁定 19）。两个疑似无锚点复检：`TypeSummary` 确认无锚（唯一消费者 DebugUtils 已 internal）直接收；`UnityUseCmdHandler` 复检发现被 `UnityUseRuntimeServer.RegisterCommands` 的 protected virtual 签名锚定——该缝零覆写、零外部调用、文档未承诺子类扩展，降为 `internal virtual` 后类型随之收 internal。教训：查锚点不能只看"哪些文件引用"，要看"是否出现在 public/protected 成员签名里"。

### 2026-11-24: NU-71 语言语义 1.0 封盘——三项裁决与冻结契约

**问题：** NU-68（#langver）wontfix 后，语言宽松语义的长期保护缺位——CSharpCompatibility.md 积累的刻意分歧/宽松行为在 1.0 发布后全是 breaking 债。NU-71 要求逐条签字：41 项中 38 项可直接签保留，3 项需用户裁决：①跨类型等值比较、②命名参数、③交错数组。

**决策（三项裁决）：**
- **① 跨类型 `==`/`!=`：签静默 False 冻结。** 依据：Python/Ruby/Lua/Go 的运行时等值通道主流答案即静默 False（JS 强转是唯一反面教材，明确否决）；误判方向 fail-safe——误判 False 只是少走分支由 agent verify 兜住，误判 True 会执行未预期分支；C# 的 CS0019/dynamic 抛错需要静态类型阶段，UCMD 没有。排除项：null 比较、数值族互比（§16.4 按值）、枚举-整数（按值）。CROSS_TYPE_COMPARISON 运行时 hint 本版**不上**：零观测案例 + hint 系统死于误报不死于缺失；列 1.x 候选。签核行落在 §20 A8。
- **② 命名参数：签 1.0"不支持"，推迟至 1.x 作纯加法特性。** 纯加法不欠冻结窗的债（不改变任何 1.0 合法脚本含义，NU-68 替换政策允许）；失败模式是响的（解析错 + 差异表兜底），删名重试一轮自愈，与 ① 的静默语义不同级。冻结三件套：拒绝语义 + 错误文案 + 差异表行（NU-53 继续跟踪，触发器=基准高频踩踏）。可选尾巴：解析失败定向 NAMED_ARGUMENTS hint（AWAIT_SYNTAX 同款，零误报面）随 1.0 文档批。
- **③ 交错数组 `new T[n][]`：本版实现；矩形 `[,]` 与嵌套花括号初始化器签不支持。** 风险评估通过：类型解析层已预置 `[][]` 后缀循环（`TypeResolution.cs:275-289`，支持与泛型组合）；`EvaluateNewArray` 零改动（`ResolveType("int[]")` + `Array.CreateInstance` 天然产出 outer-null-rows，恰为 C# 语义）；链式索引/foreach/.Length 全复用既有路径。改动面：语法六处单后缀 `?`→`*`、两个前瞻谓词 `[]` 跳对循环（唯一静默翻车面）、AstBuilder 拼 ElementTypeName、MULTIDIM_ARRAY hint 收窄至矩形专属 + 测试翻转、新 runtime 测试 + corpus + e19 更新。NU-9 随实现提交关闭。

**决策（冻结机制）：** CSharpCompatibility.md 全部签保留条目标注【1.0 起冻结】（§20 A 表逐行标注——它们曾计划"优先级提升时转严格"，与冻结契约矛盾，引言已改写）；文档头部新增冻结契约段（NU-68 替代政策：主版本线是语义破坏唯一边界，安全修复例外）。**元教训（Casier 侧）：** 票据 title 是名字不是状态板——裁决只落 note，不改门面定语（NU-53 改 title 后已回退）；由此暴露的工具缺口（无 retitle 命令、title 不进 journal/doctor 管理面）登记 CA-20。

**验证：** Casier NU-71/NU-53 双 note + reembed 落库；本批为纯文档提交（CSharpCompatibility / csharp_diff / overview / 本记录），EmbeddedDocsCatalogTests 保持绿；③的实现验证（headless + dump-diff 双门 + live 探针）在紧随的实现提交中完成。

---

### 2026-11-24: 版本兼容放行政策——分层规则与 DEV/LATEST 否决（NU-69 配套）

**问题：** NU-69 落了 protocol_version 槽位后，版本不匹配的放行规则需要定调：客户端与包版本要不要 Major.Minor 完全对上？dogfood 的 dev 包（junction 工作树）要不要用 DEV/LATEST 标记换取放行？

**决策（分层放行规则）：**
- **protocol_version 是唯一可硬闸的层**——且只在高版本侧显式声明不兼容时才拒；v1 时代无此声明，任何组合放行。
- **包版本永不阻塞、不改退出码**（S11"对账只提示"提升为 1.0 冻结契约）：`-dev` 后缀静默放行（dogfood 是常态）；同 Major.Minor 静默放行；Minor 不同（0.x）info 级提示；Major 不同（1.0 后）可见警告仍 exit 0。依据：协议失败模式是逐命令优雅降级（unknown-command 明确报错、STJ/Newtonsoft 双向忽略未知字段），没有配得上硬闸的灾难面。
- **版本号不做兼容判据**：同版本≠同能力（0.2.0 zip 与 dev 树功能差一大批的实证），不同版本≠不兼容。版本号只负责人读/日志/支持诊断；机器决策用能力枚举（S11 plan B：CommandHandler._commands 运行时探测）。
- **DEV/LATEST 否决**：非法 semver（UPM 校验拒绝）、丢版本线信息、LATEST 会对陈旧 junction 说谎。dev 标记的正确形态是 semver 预发布 `0.2.0-dev`（+commit），落点在 S11 的运行时版本报告（Version.g.cs），不在磁盘 package.json——"junction 时滞下磁盘 package.json 会说谎，正在运行的代码必须报自己"。

**验证：** NU-69 实现批（CommandRequest/Response + 包侧 Request/ErrorResponse + 信标三层 stamp；TransportTests +4 双向兼容检查；headless 全量）。

### 2026-11-25: 编译错误归因——台账按轮次分类 + hint 先查程序集图（NU-56）

**问题：** asmdef 工程里编译错误的"程序集归因"会错位，hint 把 agent 派去修错误的文件。BioMed 评测记为 D11（仅一句话记录，现场已不可得）；UnitySandbox 受控复现出全部机制。**A 台账陈旧归因**（影响最大）：上游失败时 Bee 跳过其下游，下游没有 assemblyCompilationFinished 事件、条目不刷新，上一轮的失败被当成本轮失败上报——已修好的程序集仍报 "failed (1 errors)" 并带陈旧错误文本；三个消费面同病（script_compile 裁决、scan_tests.compile_errors、run_tests 门禁），first_error 还是台账字典序首项而非根因。**B** 层 2 hint 无条件断言"缺引用"，而引用其实已存在（真实原因是缺 using，LLM 代码最常见的 CS0246 形态）。**C** 短名有多个所有者时只报 first-match。**D** Editor-only 源的"加引用"在 Editor 里能过但埋下 Player 构建断裂。已排除：事件串线（同时失败的程序集各自归因自己的类型）、BioMed 同名类型指错源（项目短名零碰撞）。

**决策：**
- **归因按编译轮次，不按时间戳**：compilationStarted 开轮，本轮收到失败事件的才是当前失败；其余条目若（经传递）依赖某个本轮失败 → 改判"被阻塞"（`blocked_assemblies` / `blocked_by`），无上游解释 → 按现状上报。
- **NotRequired 即验证**：本轮 NotRequired（产物与上次成功一致）且未被阻塞的条目直接剪枝，即使整次构建失败——修正 CompileWindowLedger 里"失败构建的 NotRequired 一律不当验证"的保守面。实测被跳过的下游也可能发 NotRequired，故阻塞判定优先于"已验证"。
- **图未知一律 fail-closed**：分类与"已验证"剪枝都要求图已知、包含该程序集、其引用集完整；否则保留原上报。宁可多报失败，不可漏报——漏报就是陈旧 dll 上的假绿，正是 D9 防线要堵的。
- **依赖图从 asmdef 资产解析**：UnityEditor.Compilation.Assembly 不暴露 asmdef 之间的引用（compiledAssemblyReferences 只列预编译引用，2022.3 实测），只能读 asmdef 的 references（名字 / GUID / 旧式对象数组）。预编译 DLL 引用经已加载程序集名识别为外部引用，悬空引用把节点标记为"引用未知"。测试程序集没有专用标志（AssemblyFlags 只有 EditorAssembly），按引用 nunit.framework / TestRunner 识别。
- **hint 的结论纪律**：下"缺引用"之前先查图——已引用 → 给出 using 行或全限定名（快照里有全名）；多候选 → 列全并标明哪个能加；加不了 → 说明结构性原因（成环 / 跨 Editor·Tests 边界）。图未知或引用集不完整时退回名字归因，不猜。
- **不新增错误类型词表**：run_tests 门禁的"被上游阻塞"仍报 `compile_failed`——agent 已有识别逻辑对应的动作（修编译再重试）不变，区别由文案承载。
- **被阻塞者仍拒绝启动测试**：它的 dll 是旧的，跑出来的绿不代表当前源码；门禁只是改为指向真正的阻塞点。

**验证：** headless 1599/0（新增 41 例：依赖图 11 / 台账 10 / 裁决 3 / 归因 16 / 门禁文案 1）。UnitySandbox 活体四阶段：五条归因在真实编译图上逐条符合设计（已引用 → `using Nu56.Ns;`、同名双所有者、Editor-only 障碍、引用确实缺失与预定义源沿用原文案）；同一场景修复前后对照——P2 从 failed 移入 blocked_by {SourceA}、first_error 由叶子错误变为根因、还原成与上次成功一致的 Y 经 NotRequired 剪枝消失、修掉根因后 P2 自行恢复。run_tests 门禁文案未能活体触发（位于场景未保存保护检查之后，未替人存盘），抽成纯函数以单测锁定。首测抓到 NamespaceOf 只取到第一个点（产出 `using Nu56;`）——截断的 using 行本身就是一个新的编译错误，已修并加边界用例。沙箱探针已清理。

### 2026-11-27: 响应序列化按构造有界——值类型转换器 + 限深限长 writer（NU-97）

**问题：** run3l 一个基准会话里 Unity 编辑器被杀了两次。失败脚本的响应在序列化时递归八千余帧后 StackOverflowException——.NET 里不可捕获，进程直接死亡，未保存的编辑器状态全部丢失。票面归因为"深层或自引用对象图"并建议 ReferenceLoopHandling；随后的代码交底归因到 UnityObjectConverter 的自定义递归。两份崩溃日志的栈否定了后者：1823 帧里只有 Newtonsoft 自己的 SerializeValue / SerializeObject，没有任何转换器帧；前者不成立——ReferenceLoopHandling.Ignore 早已配置。真正的根因是两件事叠加：

- **失败响应的 return_value 不是脚本的返回值。** 每条语句级表达式（赋值语句也算）都把它的原始值写进 `return_value`，失败时原样进响应。出事脚本在灯光分支里刚执行完 `lt.color = new Color(...)`，随后 `lint[i]` 越界——响应里因此带着一个 Color。
- **Color 按反射序列化是无界的。** 它的 `linear` / `gamma` 每次返回与父节点按值不相等的新 Color。`Ignore` 命中祖先后只是跳过该属性，深度优先遍历随即回溯去走别的分支，越走越深。用默认的 `Error` 本会抛可捕获的异常——把报错变成崩溃的恰恰是 `Ignore`。`Matrix4x4` 的 TRS / Rotate 同理；Vector / Quaternion / Rect / Bounds 只是碰巧安全（归一化后再归一化与父节点按值相等）。

无头实验室里用限深 writer（超界抛普通异常，不溢栈）探测 68 个候选：除纯黑 / 纯白 / 纯红外的全部颜色都无界递归；成功路径同样中招——`return mat.color;`、"最后一条语句是颜色赋值"、返回装颜色的匿名对象。这解释了为什么此前没被频繁撞到：最常用的具名色恰是安全端点。

**决策：**

- **界卡在写入时，而不是写完再判。** 新增 ResponseJson：JsonTextWriter 子类限深（128 层），TextWriter 限长（4M 字符）。超深落既有兜底信封（保留请求 id、声明命令可能已执行、指路 get_logs）；写出途中超长按 RESPONSE_TOO_LARGE 处理。旧的 RESPONSE_TOO_LARGE 是序列化完才判断——对爆栈无效，对内存失控也太晚。CommandHandler 的全部响应序列化走这一个出口。
- **值类型转换器产出紧凑 JSON。** 限深 writer 单独也能止住崩溃，但 `return mat.color;` 会落进兜底信封——脚本执行了，结果却丢了。Color / Color32 → {r,g,b,a}，Vector 族 → {x,y,…}，Quaternion，Rect，Bounds，Matrix4x4 → {eRC}（与 Unity 自己的序列化同名）。只写不读：没有任何路径用这套设置反序列化。
- **保留 ReferenceLoopHandling.Ignore。** 它的用途是容忍真实的引用环（跳过而不是让整个响应失败），是合理的；改回 Error 会让带自引用字典的正常响应整体失败。代价是它对"每层都产生新值"的图无能为力——这类图 Error 和 Ignore 都救不了，所以限深是必需的，不是可选的。
- **转换器不外溢由构造保证。** JsonSettings 配私有的 ContractResolver，不碰 JsonConvert.DefaultSettings。实测（同一进程里先记"别人的代码"的行为，再让 UnityUse 序列化同样的类型，再测）：其他用 Newtonsoft 的代码行为不变，Unity 自己的序列化不受影响，现有的 UnityObjectConverter 也不外漏。实测里这个版本的 Newtonsoft 本就不外漏，私有 resolver 是防将来版本变化的保险。
- **不做"失败响应不再携带 return_value"。** 用户追问"只做这条够不够"时实测：成功路径有同一问题——没有 return 的脚本，最后一条语句是颜色赋值时 return_value 就是那个颜色。这条只堵失败响应，对安全性没有额外贡献；成功路径的"最后一个表达式的值"是文档化语义，保留。

**验证：** headless 1640/0（新增 14 例：值类型紧凑输出、含 NaN 的向量、各类容器、超深链落兜底信封、链在上限内正常序列化、失控输出、普通负载与 JsonConvert.SerializeObject 逐字节一致、不外溢、真实脚本经 execute_code 的成功与失败两条路径）。限深用例用 200 层的有限链——护栏若被拆掉，测试是普通失败而不是进程死亡。UnitySandbox 活体：`return new Color(0.2f, 0.4f, 0.6f, 1f)` 返回 {r,g,b,a}；NU-97 原形的失败脚本正常送达；字典里同装颜色、TRS 矩阵、位置、NaN 向量全部紧凑输出；200 层嵌套字典得到兜底信封（stopped at depth 129）。修复前这些脚本都会杀死编辑器，所以从未在活编辑器上实际触发过崩溃——结论由"return_value 确实是该类型"与"该类型在同一套设置下无界递归"两项已验证事实合成。崩溃当刻的脚本原文未留存（Temp 副本已被重写版覆盖），出事语句是按同变量名的近邻版本与日志变量转储推断的。

### 2026-11-27: 诊断不能把 agent 带偏——未闭合字符串定向报错、行号回调用方坐标、实例泛型方法指引（NU-90 / NU-92 / NU-99）

**问题：** NU-90 报"UCMD 语句不支持跨行续写"，并建议文档写明"语句不可跨行"。失败原件（BioMed 的 `Temp/ERROR_ssao_settings.ucmd`）显示第 45–46 行是一个被裸换行截断的字符串字面量（`… ToString() + "` ⏎ `";`）；同一份文件只把那个裸换行换成 `\n` 转义、其余一行不动就解析通过；三种续行写法在活体上全部成功；真 C# 编译器对同一输入报 CS1010。语句跨行一直合法——报告者是被诊断带偏的，照建议改文档等于把错误结论写进文档。三件事各有一处缺陷：

- **未闭合字符串没有定向诊断。** 词法规则对缺闭合引号是容忍的（`'"'?`），语法分析器看到的是合法 token，只能报"后面的 token 不对"——报出来的是下一行的闭合引号（块内语句 3 条错全落在引号末尾）或 EOF。行尾漏引号的形态甚至被静默接受：`log("hello` ⏎ `);` 按 `log("hello")` 执行。
- **行号带着参数注入的偏移。** 带 `@param` 默认值的脚本在开头拼一段前导（2 行注释 + 每参数一行声明），执行器报出的一切行号整体后移 `2 + N`——50 行的脚本报 `Line 52`。响应里带着 `line_offset`，但只有 Script Debugger 窗口会减它，CLI、MCP 和 agent 无从得知。
- **实例侧泛型方法失败时指向错误方向，且没有位置。** `List<T>.ConvertAll` 的裸调用被三遍匹配跳过（泛型定义、无显式类型实参），落到"检查拼写和参数个数"；写了显式类型实参又卡在 `Converter` 不在 lambda 白名单。该报错的 line/column 是 -1——实例路径的"方法未找到"都如此。静态侧早有专门指引（D18），实例侧没有对应物。

**决策：**

- **未闭合字符串在 token 流上判定，先于一切语法诊断。** `AntlrDriver.FindUnterminatedString`：首个未闭合的字面量 → 单条定向报错定位到字面量起始（常规 / 逐字 / 插值三种文案），其后的语法级联全丢——一个引号没闭合之后，后面所有引号配对都是翻转的。词法规则本身不动。
- **静默形态一并改成报错**（用户裁决："这种情况大概率是 agent 编辑有误"）。这是本批唯一一处"之前接受的输入现在拒绝"，对齐 C# 的 CS1010 / CS1039；corpus 里没有依赖该容忍的正例。
- **提示文案必须写明"语句可以跨行"。** 报错只说"哪里没闭合"，反误判信息走 `UNTERMINATED_STRING` 提示并排在提示列表最前——它是本次失败的直接原因，其余源码级提示只是一般性模式警告。
- **行号在结果边界换算，不动执行器。** `ScriptCommands.RemapLinesToSource` 覆盖 errors 行列、`Expected ';'` 文案里内嵌的行号、code 上下文（按原始脚本重渲）、慢语句警告、`EXCEPTION_CAUGHT` 里的行号；与 `LogScriptFailure` 同在 finally，控制台与响应一致。`line_offset` 归零（Debugger 的减法成为空操作），断点调试仍按注入后坐标。否决的备选是"让注入不占行"（原位替换 `@param` 行，或改走作用域注入）——波及四个消费方和公开契约，为一张诊断票不值。
- **实例侧指引与静态侧对称。** 同名泛型定义的签名、说明不推断、给出显式写法；形参是白名单外委托时把话说全并指路 `Select` / `foreach`。抽成纯函数便于直测。
- **`Converter<,>` 进 lambda 白名单**（用户裁决，风险评估结论为小）：裁决表加一项 + 一个与 `Func<T,TResult>` 同形的适配器，纯加法；事件委托与自定义委托仍在外；闩锁语义不变。范围仅限显式类型实参形态——实例泛型方法的类型推断不做：在扩展方法查找之前回填会抢 LINQ 迭代器类型的实例方法，在之后回填则是一整块新的推断面。
- **无位置的运行期异常回退到当前语句**，与既有的非 SRE 分支同一口径；还没执行任何语句就失败的保持 -1。

**验证：** headless 1675/0（新增 35 例：未闭合字符串 14 例——解析层 12（七种未闭合形态、四组无误报、一条提示文案）+ 命令级 2；行号坐标 5 例，含纯函数直测；Converter 与实例泛型指引 16 例——解析层 14 + 命令级 2）。corpus 基线重生成后与旧基线只差两条报错文案（`n01` / `n03`，本就是拒绝用例）和两个新正例（`e78` 三种续行写法、`e79` 多行逐字与插值字符串），没有 accept/reject 翻转。UnitySandbox 活体（`execute_stdin` 全链路）：NU-90 原件由 `Line 52 … '";'` ×2 + `Expected ';'` 变为单条 `Line 45, Column 148: Unterminated string literal`，`line_offset` 7 → 0；带参数脚本的运行期错误行 6 → 3，code 上下文显示原始脚本；静默形态现在报错；`ConvertAll<string>` / `ConvertAll<int>` 返回正确结果；裸 `ConvertAll` 报定向文案且位置为 `Line 2, Column 1`。首轮 headless 抓到一条测试预期写错——`EXCEPTION_CAUGHT` 的两处行号是 try 语句行与 catch 子句行，不是出错语句行，换算本身正确。过程中踩到一个坑：在本机默认代码页（936）下重定向重生成 corpus 基线，非 ASCII 全部变成 GBK、emoji 变成 `?`，"刷新"diff 出几十条假变化——改用 `chcp 65001` 的 cmd 包装后与 HEAD 只差预期行（已记入 AGENTS.md）。

遗留：NU-100（`return paths.Select(...)` 直接返回惰性迭代器时整个响应塌成兜底信封）当日另行裁决并修复，见下一条。UcmdBehaviour / LifecycleExecutor 走自己的注入路径，行号坐标未动（实验层级）。

### 2026-11-27: 返回的惰性序列在边界实体化——登记而非探测、取声明类型、上限 100（NU-100）

**问题：** `return paths.Select(p => …)` 的值是一个建在脚本 lambda 上的惰性迭代器。它原样进入响应，序列化时才被枚举——此时脚本已结束、生命周期闩锁已关，lambda 调用报错，整个响应塌成兜底信封（`success: false` + "命令可能已部分执行……别重跑"），而脚本其实成功了。匿名对象属性、字典值里的序列同样如此；失败路径上，最后一条语句级表达式的值是惰性序列时，真实错误也被吃掉。不带 lambda 的惰性序列（Skip / Take）不受影响。调查 NU-92 时发现，不是 agent 会话报告的。

是否 showstopper，评估为否：三个工程留盘的 144 个 agent 脚本里没有一个把惰性序列直接返回或存储（基准工程的 24 处 LINQ 全在脚本内消费），后果是丢结果而不是丢数据或崩溃，且已有文档缓解。用户裁决排进 1.0。

**决策（与用户逐点确认）：**

- **边界实体化，而不是"序列化时宽限"。** JSON 序列化器的自然语义是"读到结果时才枚举"，实体化符合这个预期并省一轮往返；放在脚本收尾、闩锁关闭之前，lambda 仍在脚本的限制之内运行。宽限方案（等响应写完再关闩锁）不用遍历，但 lambda 会在脚本的限制之外执行，出错又落回兜底信封，否决。
- **登记而非探测。** 方法调用带 lambda 实参、或接收者/实参已是登记序列（污点沿 Skip / Take / Concat 传播）、且返回非集合的 IEnumerable 时登记。靠探测分不出"建在 lambda 上"和"普通的惰性序列"，试枚举又有副作用。不带 lambda 的惰性序列行为不变。
- **可达性以 return_value 为准，只走数组 / IList / 字典。** UCMD 的匿名对象就是字典，天然覆盖。不进 POCO、不枚举未登记的惰性序列——遍历不到的形态保持现状，不构成回归；被丢弃的查询不枚举，与 C# 一致。
- **类型取序列声明的，不推断。** 即 `IEnumerable<T>` 的 T，取不到用 object：Where / OrderBy 链得 `List<string>`，Select 链得 `List<object>`，都与显式 `.ToList()` 同型。曾讨论"沿 LINQ 链上溯取源头类型"：技术上做得到（迭代器私有字段里有 `_source`），但答非所问——保类型的算子自己就带着类型，类型只在 Select 处丢失，而那里源头给不出答案（`Select(p => p.Length)` 源头是 string、元素是 int）。按元素运行时类型推断、修 NU-101 让 `Select<T>` 可用，推到下个版本。
- **上限 100，超过报脚本级错误并指路分页（`.Skip(n).Take(100).ToList()`），不截断。** 我建议过 1,000（BioMed 主场景恰好 100 个 Transform，100 会卡住"列出全部对象"这类普通查询）；用户裁决保持 100——真返回几千上万个元素大概率是脚本写错了，还会撑爆上下文，让 agent 自己翻页。截断等于返回一份不完整的结果，是静默的错误结果，不做。脚本没有墙钟超时，循环上限（默认 10,000）是唯一的中途停止路径；隐式枚举不经过循环计数，上限必须自带。
- **成功才枚举；失败路径换占位说明。** 脚本失败后不再执行任何脚本代码，同时让真实错误正常送达。
- **隐式行为必须带提示。** 每次实体化挂 `LAZY_SEQUENCE_MATERIALIZED`，写明元素数、这是隐式行为、怎么显式化、上限是多少。
- **"完整结果落盘"的逃生门，现状是宿主侧重定向。** 脚本 IO 只读是有意的设计（`File.WriteAllText` 被拒，文案指向宿主侧文件工具），没有脚本内的 JSON 转储。`UnityUse … --json > out.json` 是现成的等价物（实测 1,000 个对象落成 28KB 合法 JSON），边界是 256KB 响应上限，此前无文档——本批写进 SKILL。脚本内置转储（突破响应上限、MCP 可用）另立票待裁决。

**验证：** headless 1692/0（新增 17 例：声明类型两例、嵌套四层、丢弃不执行、同序列两处引用只物化一次、自引用容器、不带 lambda 不动、污点经非 lambda 算子与静态调用传播、恰好 100 与超限、lambda 体内异常落为脚本错误、失败路径占位且 lambda 一次未跑、完整命令链路四例）。既有闩锁测试改锚到"序列存进对象字段后晚枚举"——闩锁本身不变。首轮 headless 抓到两个真缺陷：实体化超限后构造的失败结果里 return_value 仍是惰性序列，失败响应自己又撞闩锁、落回兜底信封（修法：失败前再过一遍换成占位）；报错文案里 `100 + 1` 被字符串拼接成 "1001"。UnitySandbox 活体（重载后经 `execute_stdin`）：NU-100 原形返回 `["b.txt","d.txt"]` 并带提示；嵌在对象字面量里同样送达；500 个元素 → 脚本级错误（位置在 return 语句）并指路 `.Skip(n).Take(100).ToList()`；惰性表达式之后的越界错误正常送达；`Skip(1)` 不受影响；恰好 100 通过、101 报错。

遗留：序列存在 C# 对象字段里时仍会落兜底信封（遍历不进 POCO，文档已注明）。NU-101（`Select<T>` 显式类型实参报 Method not found）未修。

### 2026-11-27: 返回值序列上限对显式列表生效，并交给用户配置（NU-100 后续）

**问题：** 边界实体化落地后，上限只拦"隐式"这一条路：`return xs.Select(f)` 超过 100 报错，而 `return xs.ToList()` 或任何现成的列表、数组，多大的结果都原样进上下文，直到 256KB 响应上限才被拒——按体积实测那已是六到九万 token 的量级。用户裁决对显式列表也生效，并讨论是否把上限做成控制面板的可配置项。

**决策（与用户确认）：**

- **规则：返回值里每个会被序列化成 JSON 数组的东西，元素数不超过 N。** 数组、List、HashSet 等有长度的集合，任意嵌套深度，`byte[]` 也算。字典是 JSON 对象、字符串不是序列，都不计。不带脚本 lambda 的惰性序列没有长度，不枚举查不了——枚举会让 C# 迭代器的副作用跑两遍——保持现状，由响应大小上限兜底。
- **超限：脚本报错，整个返回值不回传。** 只截掉超限的那一个，失败响应自己就把大列表带出去了；截断则等于返回一份不完整的结果。文案给三条出路：分页、收窄或聚合、请用户调高。
- **上限做成控制面板"Execution Limits"里的一项。** 它化解了 100 与 1000 的分歧：默认值承载用户的策略（保护上下文），确实需要大列表的工程由用户调高。与循环上限是同一个模式——护栏由用户掌握，agent 被告知"请用户调高"。
- **最小 1，没有"无限"。** 隐式实体化没有墙钟超时兜底，必须有界；要放宽就调大数字。
- **不做脚本级覆盖。** 脚本是 agent 写的，脚本级覆盖等于让它自己给自己放行，调整权必须留在用户手里——因此新设置进了 RuntimeTypeGuard 的护栏封禁名单，EditorPrefs 键靠既有的前缀嗅探覆盖。
- **内置函数的产物必须能原样 return。** headless 首轮就暴露了代价：`listAssemblies()` 返回全部已加载程序集（122 个）、`listTypesInAssembly` 返回 100 条加标记，默认上限下两者 return 即报超限。两者改为按同一预算截断（min(100, N−1) 条加标记）；`listAssemblies` 新增可选 pattern——截断之后必须指路过滤，否则被截掉的名字再也拿不到。

**验证：** headless 1706/0（新增 14 例：显式超限、数组 / `byte[]` / HashSet、嵌套、恰好上限、字典与长字符串不计、不带 lambda 的惰性序列不计、上限读自上下文且对隐式与显式同时生效、失败路径整个不回传、设置默认值两端同步、ApplyToContext 传递、最小 1、护栏封禁两条路线、命令链路一例、诊断内置函数三例）。首轮 headless 还抓到一个实现漏洞：HashSet&lt;T&gt; 在 Unity 的 BCL 里不实现非泛型 ICollection，按 ICollection 判断"有长度的集合"会漏掉它——改为按 ICollection&lt;T&gt; / IReadOnlyCollection&lt;T&gt; 取 Count。UnitySandbox 活体十项：500 元素的显式列表与 HashSet 报错、恰好 100 通过、分页可用、300 键的字典不受影响、`listAssemblies()` 默认输出 99 项加标记、pattern 过滤到 10 项、`listTypesInAssembly` 无 pattern 时 99 项加标记、脚本自抬上限的两条路线均被拦、失败路径上超限值不回传且真实错误送达。控制面板的输入框只做了代码走查——无头环境里点不了。

遗留：`DebugUtils.GetFieldNames` / `GetPropertyNames` 等返回列表的内置函数未接预算（字段数超过上限的类型很少见）。NU-101、NU-102 未动。

### 2026-11-27: 诊断类内置函数不猜、扩展方法认显式类型实参、四处报错指向真实原因（NU-43 / NU-98 / NU-101 / NU-104 / NU-105）

**问题：** 1.0 前把存量的 UCMD 票逐张对着当前代码复现，并把会话库里全部 1876 次脚本执行（含 BioMed、WaterTreatment 的真实 agent 会话）做了失败聚类，留下六项小改动。三张存疑票的定性：NU-94 是 agent 用 `tail -8` 截掉了沙箱的拒绝行，把"被封禁"读成"返回空集"；NU-98 的两次失败是命名空间笔误（`MoleculeViewer` 对 `MolecularViewer`），报错的归因其实是对的；NU-43 不是程序集覆盖缺口，是 first-match 取错类型。

**决策（与用户确认）：**

- **`findType` / `getType` 遇到歧义短名报错并列候选，不再返回扫描序第一个。** 这是 D8 族的静默失真，且波及面比票面大：裸项目里 `Button` / `Image` / `Toggle` / `Slider` 全落到 UIElements 版，`Text` 落到 `System.Net.Mime.MediaTypeNames+Text`，`EventSystem` 落到 `UnityEngine.U2D.Interface`；表达式路径对同一个名字却报 "ambiguous" 并列候选。诊断函数给出一个看似确定的错误答案比报错更糟，所以取严格方案而不是"返回第一个并挂 hint"。两个要点：歧义计数用短名索引的原始视图（裸全局类型与同名带命名空间类型并存也算两个——按 FullName 过滤的候选视图看不见全局类型）；`getType` 仍先走沙箱一致的解析，带 `using` 的脚本在命名空间内消歧。代价是 `findType("Vector3")` 这类调用现在报歧义（域里确有 `System.Numerics.Vector3`），`getType("Vector3")` 不受影响（默认导入先解析）——既有测试 `Diagnostic_FindType_CoreType_ShortName` 的断言原本靠的是扫描序碰巧正确，按新规则重写。
- **扩展方法 this 形参的兼容性由推断结果裁决，显式类型实参两种形态都认。** 原守卫 `thisParamType.IsAssignableFrom(targetType)` 对开放泛型 this（`Select` / `OrderBy` 的 `IEnumerable<TSource>`）恒为假，整族在看到实参之前就被挡成 Method not found。统一成 `InferGenericArgs` 的结果：它对非泛型 openType 就是 IsAssignableFrom（`ParallelEnumerable.Cast` 的 receiver 守卫仍在）。实参表按声明序拆开：个数等于泛型参数个数时全量填充（C# 形态 `Select<string, int>`），否则填第一个缺失槽（UCMD 宽松形态 `Select<int>`，即结果元素类型）。显式实参优先于从 this 推断的结果，与 C# 一致。
- **四处报错先点名真实原因，而不是让 agent 去怀疑别处。** 泛型调用的显式类型实参解析失败时先诊断实参（静态侧与实例侧对称，`GetComponent<T>` 族一直如此）；数组 / 列表 / 字符串的非 int 下标点名下标类型（写侧排除 string——`s[0] = 'a'` 的真实原因是不可变）；循环超限文案补设置项与原生替代；`AppDomain` 拦截文案补"枚举程序集 / 找类型"的内置替代。
- **`new[] { ... }` 被造成 object[] 这件事不在本轮修。** 它是实现 NU-101 时撞出来的：C# 推断 `string[]`，UCMD 给 `object[]`，`xs.Select<string, int>(...)` 的接收者就对不上，裸异常是 `Object must implement IConvertible`。只加了定向报错（点名接收者与 this 形参、提示声明元素类型），根因另行立项。
- **NU-104 不放行 byte / short / enum 下标。** 只改诊断，不动接受范围——保持本轮零行为变更面（除前两条）。

**验证：** headless 1728/0/12（新增 22 例：歧义短名报错与候选、using 消歧、全名绕过守卫、全局 / 命名空间同名、`getType("Vector3")`、`Select` 完整与单实参形态、`OrderBy` 显式实参、结果元素类型、解析不了的实参被点名、接收者类型不匹配、静态 / 实例泛型实参诊断、`AppDomain` 指路、其它封禁类型不沾、数组 / 列表 / 字符串非 int 下标读写、循环超限文案）。Unity 编译日志 0 warning。首轮 headless 抓到三处测试写法问题（`List<T>` / `string` 的数字下标经反射兜底本来就能转换、`new[] { ... }` 是 object[]、实例泛型在形参数匹配时走的是既有文案），都是测试按真实行为修正，产品逻辑未改。

遗留：`'<$'` 多字符 char 的定向诊断（NU-43 后半，历史一例，C# 同样拒绝）；`new[] { ... }` 的元素类型推断；`const` / `readonly` 声明修饰符（NU-107）与两处数值字面量文案（NU-106）排 1.1。

### 2026-11-27: 脚本值的类型绑定——兼容即转换、常量表达式按 C# 规则、复合赋值按 C# 回转（NU-112 / NU-106）

**问题：** 复查 NU-106 时发现票面只是冰山一角。(1) 带类型的声明与赋值只做"是否兼容"的校验、原值落槽：`float f = 1` 的 f 是 Int32，`f / 2` 整除得 0，`long l = 2147483647; l + 1` 回绕——文档 §22（1.0 冻结的行为）写的"数值拓宽走隐式转换"没有兑现。(2) 没有 C# 的常量表达式隐式转换：`byte b = 2` 被拒且文案声称 C# 也拒绝；`new byte[] { 1, 2, 3 }` 整句失败，报的是裸异常。(3) `for` 循环变量文法只认 var / int / float（另立 NU-113）。C# 基线全部用 csc 逐条编译核实——过程中两次纠正了我自己的印象：`char c = 65` 是非法的；`int i = 1; i += 1.6` 也是非法的。

**决策（与用户确认）：**

- **兼容即转换。** 声明、赋值、foreach 元素、数组元素共用一个绑定函数（`TryBindToDeclaredType`）：值能按 C# 的隐式转换规则绑定到声明类型，就给出转换后的值；否则报错。隐式数值转换表按 C# 全表（byte→int、char→int、int→long/float/double、float→double …；decimal 不在 UCMD 的数值面里；枚举维持"无隐式转换"）。用户裁决："之前'碰巧能用'的情况绝大多数是有问题的"——拿 float 变量当数组下标这类写法按 C# 语义开始报错，接受。
- **常量表达式隐式转换。** 范围内的 int 常量可绑定到 sbyte / byte / short / ushort / uint / ulong；常量与否按 AST 形态判定（字面量及其负号 / 取反 / 括号 / 算术与位运算组合 / 数值 cast），标识符、成员、方法调用一律不算。越界单独报 CS0031 并给出范围；char 不在其列。四个位置一并覆盖：声明、赋值、数组初始化器、数组 / 列表元素写入。
- **复合赋值按 C# 的回转规则，不是"运算结果一律转回"。** `x op= y` 只在 y 能隐式转到 x 的类型时把结果转回（`byte b = 255; b += 1` 得 0）；`int i = 1; i += 1.6` 被拒（CS0266）。实现上数值的复合赋值进了 `TryExecuteCompoundAssignment`（标识符目标也走它），分别拿到右操作数再判定——首版"整值按声明类型转回"比 C# 宽，被既有测试 `VarBinding_CompoundAssignmentRejected` 拦下后重写。窄整型的 `++` / `--` 顺带支持。
- **文案引用 C# 的真实判罚。** 非数值 CS0029，数值窄化 CS0266，double → float 的字面量 CS0664，常量越界 CS0031。
- **函数参数的数值标注本轮不动。** 评估数据见下，等裁决。

**验证：** headless 1753/0/12（新增 25 例），Unity 编译日志 0 warning，UnitySandbox 活体 18 项。首轮 headless 抓到三件事：byte 变量的 `++` 不被支持（既有缺口，顺带补上）；既有测试 `Declaration_TypeMismatch_ThrowsCS0029Style` 钉着错误的错误码（改为 CS0266 并补非数值对照）；我自己对 C# 复合赋值语义的印象是错的（见上）。

**函数参数数值标注的评估（试改后已还原）：** 试改内容是"标注能解析为数值基元、实参可隐式转换时，绑定参数前物化"。结果：headless 1753/0，无既有测试回归；活体 `function F(float x) { return x / 2; }` 传 1 由 0 变 0.5。暴露的问题有三个——①半套语义：函数体内 `x = 2` 之后标注即失效（参数槽位不带类型，重新赋值按运行时值），与"标注生效"的直觉相悖；要补齐就得给参数槽位登记声明类型，那样函数体内的不兼容赋值会开始报错，等于把文档写明"装饰性"的参数标注整体改成强制。②破坏面：float 参数当数组下标、传给要求 int 的位置（后者经宽松 binder 仍可用）。③成本：每次调用每个带标注的参数多两次类型解析，递归实测每次调用多约 2–5µs，正式实现需要缓存解析结果。历史 1876 次执行里带数值参数标注的函数只有 5 个（全在 BioMed，如 `function SetLight(..., float intensity)`）。

遗留：for 循环变量类型（NU-113）与 const / readonly（NU-107）同属语法改动，排 1.1。

---

### 2026-12-01: 1.x 破坏性变更政策——minor 只做加法、弃用先行、Migration 指引（业界规范调研后成文）

**背景：** 1.0 是首个公开发布版本，发布前的破坏性变更（var 运行时类型绑定、严格分号、`System.*` 显式 using、核心短名表移除、触发器 builtins 移除等）无迁移义务——road to 1.0 的表述已按此处理。发布后需要一个成文的破坏性变更政策，避免每次凭感觉裁量。

**业界调研（2026-12-01）：** Go 1 的兼容承诺放永久文档（*Go 1 and the Future of Go Programs*），release notes 只含 delta，且每个 breaking 条目自带 "Updating:" 迁移说明与 `go fix` 工具；Rust 用 edition 机制（破坏性语言变更打包进 opt-in edition，单编译器多 edition 共存，`cargo fix --edition` 半自动迁移）——即 NU-68 讨论过并裁决不做的 `#langver` 流派；ESLint 破坏性变更与弃用 API 移除只在 major 发生，每个 major 配官方迁移指南（migrate-to-v8/v9/v10），弃用规则先行公告；Python/Kubernetes 为弃用警告先行 N 个版本周期后移除。

**政策（1.x 生效）：**

1. **minor 只做加法**——新增工具、参数、语言能力随时可进；既有名字与参数形状的变更/移除不进 minor
2. **弃用先行**——撤除/变更前，以 llm_hint 弃用警告至少一个 minor 周期：点名替代品与预计移除的 major 版本。llm_hints 是天然的弃用报警通道（agent 实时可见，比人类的 deprecation warning 更有效）
3. **语义破坏累积到下一个 major**——主版本线是唯一合法语义破坏边界（沿 NU-68 裁决，安全修复例外）
4. **Migration 指引**——每个 breaking 的 CHANGELOG 条目附一行 "Migration: ..."（Go 式 Updating 注记）；major 发布配完整迁移文档

**与既有的关系：** 本政策是 NU-68（#langver wontfix、主版本线政策）在发布后语境的执行细则；语言语义冻结本体在 CSharpCompatibility.md 签字契约；release note 的相关表述按 Go 惯例只留指针不放承诺节（2026-12-01 评审裁决）。

---

### 2026-12-02: 分支管理政策——主干直推 + tag 标记发布 + 触发式 release/1.0

**背景：** 1.0.0 发布后进入"补丁波与特性线并存"阶段，分支管理需要成文（此前隐含做法：多 session 直推 master、tag 标记发布、从未开分支）。

**分析：** 关键变量是"1.0.x 修复与 1.1.0 开发是否同时在 master 流动"。补丁波小而有界（5.5 条 hint 级修复），串行清完再放特性，分支开销不值——与 NU-83 步骤 4 的 RC 裁决（"分支隔离收益不抵仪式成本"）同一成本结构。多 session 直推 master 已被整月交错推送验证（零冲突），feature 分支反而破坏该工作流。

**政策（操作规则已同步写入 AGENTS.md 的 Branching 节）：**

1. 主干直推 master，每 commit 为完整单元（无 WIP commit），多 session 并行直推
2. 版本线由 tag 标记（`git tag v1.x.x` + push 即发布动作），不由分支承载
3. `release/1.0` 触发式创建：仅当"1.0.x 修复必须发布但 master 已混入下个 minor 未发布内容"时，从上个 release tag 拉分支、修复落分支、tag 从分支打；master 照常走向下个 minor（天然包含修复）。转公开后常设化为 1.x 维护分支
4. 永不创建该形态之外的长驻版本分支（release/1.1、release/1.2——单维护者扛不动合并债）

**否决项：** feature 分支（破坏多 session 直推模式）；每版本单开分支（合并债）。

---

## 2026-12-07 产品更名：UnityUse（原 NovaUnityUse）

**背景：** "Nova" 前缀自立项起无产品语义，仅取"新"意、用于区分既有的 Unity 控制方案。工程面（CLI 命令 `UnityUse`、exe、程序集与命名空间 `UnityUse.*`）一直就叫 UnityUse，品牌面叫 NovaUnityUse——名实分裂是长期品牌债。转公开（NU-79）前经查证 UnityUse 在 GitHub / npm / PyPI / ClawHub 全线未被占用，是更名的最后零成本窗口。

**决定：** 产品名改为 UnityUse。同步更名：Unity 包 id `com.novaunity.use` → `com.cybermaestro.unityuse`（厂商段取作者标识，遵循 `com.<厂商>.<包名>` 约定；`com.unityuse.*` 形式因视觉上贴近 Unity 保留空间 `com.unity.*` 而否决）、dsh 插件包 `@novaunity/client-plugin-dsh` → `@unityuse/client-plugin-dsh`、发布归档名 `NovaUnityUse_<version>_<platform>` → `UnityUse_<version>_<platform>`、发布树 skill 目录 `unity_use_cli_skill` → `unity-use/`（对齐 Agent Skills 规范 name=目录名的强制项；规范同时禁止 name 字段含下划线，故旧目录名与新 name 永远无法自洽，这是比观感更硬的改名理由）、发现协议探针魔数 `NOVAUNITY_PROBE_V2` → `UNITYUSE_PROBE_V2`（发送/监听同发同改，1.0.0 与改名后实例无法互相发现——零用户期无实际影响）、GitHub 仓库 → `UnityUse`。

**保持不改：** v1.0.0 release 页、`Docs/ReleaseNotes/v1.0.0.md`、CHANGELOG 已发布节、Archived/、本日志既有条目——更名前历史保留原名是诚实记录；`[1.0.1]` 起新名字面世，release note 首行注明 formerly NovaUnityUse。

**代价与缓解：** "Unity" 成为名字的显著部分，商标注意义务高于 Nova 开头——生态惯例（unity-mcp / unity-cli 等第三方工具普遍含 Unity 词根）可接受，FAQ 的"与 Unity Technologies 无关联"声明保留为常设缓解。SkillHub slug 随更名定为 `unity-use`（per-OS 包 `unity-use-<rid>`，NU-168 同步更新）。

---

## 附录：设计模式参考

### 添加新内置工具类的步骤

1. 在 `SafetyChecker.AllowedTypes` 中添加白名单
2. 在 `ExecutorBase` 中注册静态方法
3. 更新 `Docs/Embedded/script_ref/` 对应章节
4. 添加测试脚本

### 添加新 MCP/CLI 工具的步骤

1. MCP Server: 在 `UnityMcpServer/src/Tools/` 创建工具类
2. CLI: 在 `UnityUseCli/src/Commands/` 创建命令
3. Unity Package: 在 `UnityUsePackage/Editor/UnityUseService.cs`（Editor）或 `UnityUsePackage/Runtime/Commands/RuntimeCommands.cs`（Runtime）注册命令处理
4. 更新命令 `help` 元数据与 SKILL.md 快查表（接口真相由代码渲染的 help/schema 承载，不再维护独立工具文档）
