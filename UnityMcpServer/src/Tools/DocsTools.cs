using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class DocsTools
{
    [McpServerTool, Description("获取 UnityUse MCP 的工作流程指南。**重要：在开始工作前先调用此工具了解使用流程**。当你不知道如何开始使用这个 MCP 时，调用此工具获取详细的使用流程说明。")]
    public string Workflow()
    {
        var workflow = @"
# UnityUse MCP 工作流程指南

## 快速开始

### 1. 扫描可用连接（可选）
```
scan()
```
这会返回所有可用的 Unity 编辑器实例列表。

### 2. 配对 Unity 编辑器（可选）
如果只有一个 Unity 实例，工具会自动配对。如果有多个实例，需要先配对：
```
pair()  // 自动配对（仅当只有一个实例时）
pair(pipe_name: ""unity_use_myproject"")  // 指定配对
```
配对后，其他工具会自动连接到已配对的实例。

### 3. 直接使用工具
MCP Server 使用无状态连接模式，每次工具调用自动建立连接、执行完毕后断开。你可以直接调用工具，无需手动连接：
```
list_hierarchy()  // 自动连接、执行、断开
```

### 4. 探索场景
```
list_hierarchy()  // 查看根级别物体
list_hierarchy(depth: -1)  // 递归查看所有物体
get_object(path: ""Main Camera"")  // 获取物体详情
find_objects(query: ""Enemy"")  // 搜索物体
```

### 5. 查看可用脚本
在编写新脚本前，先检查是否有现成的 Addon：
```
list_addons()
```

### 6. 执行脚本操作
使用 `execute_script` 执行 UCMD 脚本来操作场景：
```
execute_script(script_path: ""create_cube.ucmd"")
```

### 7. 检查执行结果
```
get_logs()  // 查看最近日志
get_logs(level: ""error"")  // 只看错误
```

---

## 典型工作流程

### 场景探索流程
```
1. scan() → 发现可用实例（可选）
2. pair() → 配对（多个实例时需要）
3. list_hierarchy(depth: -1) → 了解场景结构
4. get_object(path: ""..."") → 检查特定物体
```

### 脚本执行流程
```
1. list_addons() → 查找现有 Addon
2. execute_script(script_path: ""..."") → 执行脚本
3. get_logs() → 检查执行结果
```

### 临时脚本工作流
对于一次性操作：
```
1. 编写临时脚本到 Temp/temp.ucmd
2. execute_script(script_path: ""Temp/temp.ucmd"", delete_on_success: true)
3. 脚本执行成功后自动删除
```

---

## 路径格式说明

场景物体路径格式：
- 根级别物体：`ObjectName`（无前导斜杠）
- 嵌套物体：`Parent/Child/GrandChild`
- 空格需引号：`""Main Camera""`

示例：
```
get_object(path: ""Main Camera"")
get_object(path: ""Player/Weapons/Sword"")
```

---

## 常见操作脚本示例

### 创建物体
```csharp
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.name = ""MyCube"";
cube.transform.position = new Vector3(0, 5, 0);
```

### 查找并修改
```csharp
var player = GameObject.Find(""Player"");
player.transform.position = new Vector3(10, 0, 0);
```

### 批量操作
```csharp
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}
```

### 访问组件
```csharp
var cube = GameObject.Find(""Cube"");
var rb = cube.AddComponent<Rigidbody>();
rb.mass = 10f;
rb.useGravity = true;
```

---

## 注意事项

1. **自动连接**：工具会自动连接到已配对的 Unity 实例
2. **项目名变化**：如果 Unity 项目名称变化，需要重新调用 `pair()` 配对
3. **脚本路径**：支持绝对路径和相对于项目根目录的路径
4. **安全限制**：脚本不能访问文件系统、网络、进程等危险操作
5. **主线程执行**：所有操作都在 Unity 主线程执行，不会阻塞编辑器
6. **版本控制**：建议在 `.gitignore` 中添加 `.unityuse/` 目录，配对配置是本地环境特定的

---

## 问题排查

### 无法连接到 Unity

**症状**：调用工具返回 ""No Unity instance found"" 或 ""Connection failed""

**排查步骤**：
1. 确认 Unity 编辑器正在运行
2. 确认 UnityUsePackage 已安装到 Unity 项目
3. 调用 `scan()` 检查是否能看到 Unity 实例
4. 如果看不到，检查 Unity Console 是否有错误日志

**常见原因**：
- Unity 编辑器未启动或正在编译
- UnityUsePackage 未正确安装
- Unity 项目名称包含特殊字符（会被替换为下划线）

### 项目名称变化导致无法连接

**症状**：返回 ""Project name changed from 'xxx' to 'yyy'""

**解决方案**：
```
pair(pipe_name: ""unity_use_newprojectname"")
```
这会更新配对配置到新的项目名称。

### 多个 Unity 实例不知道选哪个

**症状**：返回 ""Multiple Unity instances found (N): ...""

**解决方案**：
1. 调用 `scan()` 查看所有可用实例
2. 选择目标实例的 pipe_name
3. 调用 `pair(pipe_name: ""unity_use_xxx"")` 配对

### 脚本执行失败

**症状**：`execute_script` 返回错误

**排查步骤**：
1. 调用 `get_logs(level: ""error"")` 查看详细错误
2. 检查脚本语法是否正确（调用 `script_ref()` 获取语法参考）
3. 检查脚本路径是否正确
4. 检查是否使用了禁止的操作（文件、网络、进程等）

**常见脚本错误**：
- 变量未声明直接使用
- 类型不匹配
- 调用不存在的方法或属性
- 使用了 `File.*`、`Process.*` 等禁止的 API

### Unity 连接管道断开

**说明**：这是正常现象。可能用户在使用调试器进行单步调试，这会造成管道由于进程无响应而断开。

**解决方案**：无需处理。下次工具调用会自动重新连接。如果项目名称未变化，配对配置仍然有效。

---

## 获取更多帮助

- 调用 `script_ref()` 获取完整的脚本语言参考
- 调用 `script_ref(section: ""types"")` 获取特定章节的参考
";
        return workflow.Trim();
    }

    [McpServerTool, Description("获取 UCMD 脚本语言参考。**建议在编写脚本前先调用此工具了解语法规范**。可选参数 section 指定要获取的章节：basic（基础语法）、types（数据类型）、control（控制流）、builtin（内置功能）、safety（安全限制）、addon（Addon 格式）。不指定则返回完整参考。")]
    public string ScriptRef(string? section = null)
    {
        var sections = new Dictionary<string, string>
        {
            ["basic"] = GetBasicSyntaxSection(),
            ["types"] = GetTypesSection(),
            ["control"] = GetControlFlowSection(),
            ["builtin"] = GetBuiltinSection(),
            ["safety"] = GetSafetySection(),
            ["addon"] = GetAddonSection()
        };

        if (!string.IsNullOrEmpty(section) && sections.TryGetValue(section.ToLower(), out var specificSection))
        {
            return specificSection;
        }

        // 返回完整参考
        return $@"
# UCMD 脚本语言完整参考

{GetBasicSyntaxSection()}

---

{GetTypesSection()}

---

{GetControlFlowSection()}

---

{GetBuiltinSection()}

---

{GetSafetySection()}

---

{GetAddonSection()}

---

## 章节索引

调用 `script_ref(section: ""..."")` 获取特定章节：
- `basic` - 基础语法
- `types` - 数据类型
- `control` - 控制流
- `builtin` - 内置功能（如设置序列化私有属性）
- `safety` - 安全限制
- `addon` - Addon 文件格式
";
    }

    private static string GetBasicSyntaxSection()
    {
        return @"
## 基础语法

### 变量声明（仅 var）
```csharp
var name = ""Cube"";
var count = 10;
var position = new Vector3(0, 5, 0);
```

### 运算符
```csharp
// 算术：+ - * / %
var sum = 1 + 2;

// 比较：== != < <= > >=
var isEqual = a == b;

// 逻辑：&& || !
var result = true && false;

// 自增/自减：++ --
i++;
```

### 类型转换
```csharp
// C 风格强制转换（失败抛异常）
var i = (int)3.14f;         // 3
var v2 = (Vector2)v3;       // Vector3 -> Vector2

// as 转换（失败返回 null）
var rb = collider as Rigidbody;
var t = obj as Transform;

// 数值转换
var d = (double)10;         // int -> double
var f = (float)3.14;        // double -> float
```

### 成员访问
```csharp
transform.position
cube.transform.position.x
Color.red
Vector3.zero
```

### 方法调用
```csharp
// 实例方法
cube.SetActive(true);

// 泛型方法
GetComponent<Rigidbody>();

// 静态方法
GameObject.Find(""Main Camera"");

// 字符串/数值方法
string.Format(""{0} + {1}"", 1, 2);
int.Parse(""42"");
```

### 属性赋值
```csharp
cube.transform.position = new Vector3(0, 5, 0);
cube.name = ""NewName"";
```

### 字符串插值
```csharp
var name = ""Player"";
var msg = $""Hello, {name}!"";  // ""Hello, Player!""
```

### 注释
```csharp
// 单行注释
/* 多行注释 */
```
";
    }

    private static string GetTypesSection()
    {
        return @"
## 数据类型

### 基本类型
| 类型 | 示例 |
|------|------|
| 整数 | `42`, `0`, `-10` |
| 浮点数 | `3.14`, `2.5f`, `1e10` |
| 字符串 | `""hello""`, `""world\n""` |
| 布尔 | `true`, `false` |
| 空值 | `null` |

### 数组
```csharp
// C# 风格隐式类型数组
var positions = new[] { new Vector3(-2, 0, 0), new Vector3(0, 0, 0) };
var names = new[] { ""Red"", ""Blue"", ""Yellow"" };
var empty = new[] { };

// 显式类型数组（也支持）
var arr = new int[] { 1, 2, 3 };

// 访问
var first = positions[0];
var length = positions.Length;  // 或 .Count
```

### Unity 类型
```csharp
var pos = new Vector3(1, 2, 3);
var rot = new Quaternion(0, 0, 0, 1);
var color = new Color(1, 0, 0, 1);
var go = new GameObject(""Name"");
```

### 匿名对象
```csharp
// C# 风格匿名对象
var config = new { name = ""Player"", health = 100, speed = 5.0f };

// 嵌套结构
var player = new {
    name = ""Hero"",
    position = new { x = 0, y = 0, z = 0 },
    stats = new { attack = 10, defense = 5 }
};

// 访问（支持点号和索引器两种方式）
var playerName = config.name;        // 推荐，C# 兼容
var playerHealth = config[""health""]; // 也支持
```
";
    }

    private static string GetControlFlowSection()
    {
        return @"
## 控制流

### 条件语句
```csharp
if (cube != null) {
    cube.SetActive(true);
}

if (count > 0) {
    // ...
} else {
    // ...
}

// 三元表达式
var result = x > 0 ? ""positive"" : ""non-positive"";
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
";
    }

    private static string GetBuiltinSection()
    {
        return @"
## 内置变量和函数

### 内置变量
| 变量 | 类型 | 说明 |
|------|------|------|
| `gameObject` | GameObject | 上下文物体（通过 context_object_path 指定） |
| `transform` | Transform | 上下文物体的 Transform |

### 内置函数
| 函数 | 说明 |
|------|------|
| `print(msg)` / `log(msg)` | 输出日志 |
| `warn(msg)` / `logWarning(msg)` | 输出警告 |
| `error(msg)` / `logError(msg)` | 输出错误 |
| `dump()` | 输出所有变量值（调试用） |

### 内置工具类：PropUtils

用于访问、修改包括标注为 `[SerializeField]` 的私有字段在内的序列化字段，可用于配置 Inspector 中暴露的参数。

> **命名空间**：`using UnityUse.Editor;` 或使用完全限定名

| 方法 | 说明 |
|------|------|
| `SetProperty(target, path, value)` | 设置属性值 |
| `GetProperty(target, path)` | 获取属性值 |
| `HasProperty(target, path)` | 检查属性是否存在 |
| `GetPropertyType(target, path)` | 获取属性类型名 |

**示例：**
```csharp
using UnityUse.Editor;

var player = Find(""/Player"").GetComponent<PlayerController>();

// 设置值
PropUtils.SetProperty(player, ""moveSpeed"", 10.0f);
PropUtils.SetProperty(player, ""maxHealth"", 100);
PropUtils.SetProperty(player, ""isInvincible"", true);

// 设置引用
var target = Find(""/Enemy"");
PropUtils.SetProperty(player, ""target"", target);

// 设置枚举（int 或 string）
PropUtils.SetProperty(player, ""difficulty"", 2);
PropUtils.SetProperty(player, ""difficulty"", ""Hard"");

// 读取值
var speed = PropUtils.GetProperty(player, ""moveSpeed"");

// 检查存在
if (PropUtils.HasProperty(player, ""specialAbility"")) {
    PropUtils.SetProperty(player, ""specialAbility"", true);
}
```

**支持的类型：**
- 基本类型：`int`, `float`, `bool`, `string`
- 向量：`Vector2`, `Vector3`, `Vector4`
- 其他：`Color`, `Quaternion`, `Rect`, `Bounds`, `AnimationCurve`
- 引用：`GameObject`, `Component` 等 UnityEngine.Object

### 内置工具类：DebugUtils

运行时调试工具类，使用反射获取任意 C# 对象的内部状态（包括私有字段）。

> **命名空间**：`using UnityUse.Runtime;` 或使用完全限定名 `UnityUse.Runtime.DebugUtils`

| 方法 | 说明 |
|------|------|
| `GetFieldValue(obj, fieldName)` | 获取字段值（含私有字段） |
| `SetFieldValue(obj, fieldName, value)` | 设置字段值（谨慎使用） |
| `HasField(obj, fieldName)` | 检查字段是否存在 |
| `GetFieldNames(obj)` | 获取所有字段名称 |
| `GetPropertyValue(obj, propName)` | 获取属性值 |
| `SetPropertyValue(obj, propName, value)` | 设置属性值 |
| `GetPropertyNames(obj)` | 获取所有属性名称 |
| `HasMethod(obj, methodName)` | 检查方法是否存在 |
| `GetTypeSummary(obj)` | 获取类型信息摘要 |
| `Dump(obj, maxDepth, includeProps)` | 转储对象状态为字符串 |

**示例：**
```csharp
using UnityUse.Runtime;

// 获取私有字段值
var player = Find(""/Player"").GetComponent<PlayerController>();
var speed = DebugUtils.GetFieldValue(player, ""moveSpeed"");

// 设置私有字段（谨慎使用）
DebugUtils.SetFieldValue(player, ""moveSpeed"", 15.0f);

// 获取所有字段名称
var fields = DebugUtils.GetFieldNames(player);

// 转储对象状态（深度调试）
var dump = DebugUtils.Dump(player, 2);
print(dump);
```

**PropUtils vs DebugUtils：**
| 特性 | PropUtils | DebugUtils |
|------|-----------|------------|
| 适用对象 | 仅 Unity.Object | 任意 C# 对象 |
| Undo 支持 | ✅ | ❌ |
| 运行时可用 | ❌ 仅编辑器 | ✅ |

### 常用 Unity API
```csharp
// 创建物体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
var go = new GameObject(""Name"");

// 查找物体
var player = GameObject.Find(""Player"");
var mainCam = GameObject.Find(""/Main Camera"");

// 组件操作
var rb = cube.AddComponent<Rigidbody>();
var renderer = cube.GetComponent<MeshRenderer>();

// 激活状态
cube.SetActive(true);

// 销毁
Destroy(cube);
```
";
    }

    private static string GetSafetySection()
    {
        return @"
## 安全限制

以下操作被禁止：

- 文件系统：`File.*`, `Directory.*`, `Path.*`
- 网络：`WebClient`, `HttpClient`, `Socket`
- 进程：`Process.*`
- 反射：`Reflection.*`, `Type.*`
- 动态代码：`Assembly.*`, `Activator.*`

### 语言限制
- 不支持类定义、结构体、接口
- 不支持方法（函数）、Lambda 表达式、委托等
- 不支持 try-catch 异常处理
- 支持 `var`、基本类型关键字（`int`/`float`/`string`/`bool`）或显式类型名声明变量
- 不支持泛型类型参数（如 `Dictionary<string, int>`）
- 匿名对象内部实现为字典，支持点号和索引器两种访问方式

### 执行特性
- 可选参数：未提供的方法参数使用默认值
- 枚举参数：支持 int 索引或 string 名称
- 完全限定类型名：支持 `UnityEngine.Vector3` 格式
- 执行时间报告：返回 `total_execution_time_ms` 和 `slow_statement_warnings`
";
    }

    private static string GetAddonSection()
    {
        return @"
## Addon 文件格式

Addon 使用 `.ucmd` 扩展名，可在文件开头添加元数据注释。

### 文件结构
```ucmd
// @name 显示名称
// @description 功能描述
// @category 分类名称
// @param name : type = default ""参数说明""
// @returns 返回值说明

var result = DoSomething();
return result;
```

### 元数据标签
| 标签 | 必需 | 示例 |
|------|------|------|
| `@name` | ✅ | `// @name 创建立方体` |
| `@description` | ✅ | `// @description 创建一个立方体` |
| `@param` | 可选 | `// @param position : Vector3 = new { x = 0, y = 0, z = 0 } ""位置""` |
| `@category` | 可选 | `// @category 场景操作` |
| `@returns` | 可选 | `// @returns 创建的 GameObject` |

### 参数类型
`string`, `int`, `float`, `bool`, `Vector3`, `Vector2`

### 完整示例
```ucmd
// @name 创建彩色立方体
// @description 在指定位置创建彩色立方体
// @param name : string = ""Cube"" ""立方体名称""
// @param position : Vector3 = new { x = 0, y = 0, z = 0 } ""初始位置""
// @param color_name : string = ""red"" ""颜色 (red/green/blue)""

var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.name = name;
cube.transform.position = position;

var renderer = cube.GetComponent<MeshRenderer>();
var material = new Material(Shader.Find(""Standard""));

if (color_name == ""red"") {
    material.color = Color.red;
} else if (color_name == ""green"") {
    material.color = Color.green;
} else {
    material.color = Color.blue;
}

renderer.material = material;
return cube;
```

### 调用带参数的 Addon
```
execute_script(
  script_path: ""create_colored_cube.ucmd"",
  args: {
    name: ""MyCube"",
    position: new { x = 5, y = 0, z = 0 },
    color_name: ""blue""
  }
)
```
";
    }
}