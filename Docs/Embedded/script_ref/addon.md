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

| 标签             | 用途    | 必需  | 示例                                                    |
| -------------- | ----- | --- | ----------------------------------------------------- |
| `@name`        | 显示名称  | ✅   | `// @name 创建立方体`                                      |
| `@description` | 功能描述  | ✅   | `// @description 在指定位置创建一个立方体`                        |
| `@param`       | 参数定义  | 可选  | `// @param position : Vector3 = {x:0,y:0,z:0} "初始位置"` |
| `@category`    | 分类    | 可选  | `// @category 场景操作`                                   |
| `@returns`     | 返回值说明 | 可选  | `// @returns 创建的 GameObject`                          |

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

**类型收敛**：注入值按 `@param` **声明类型**收敛，不按 JSON 到达形态落地——`7.0` 传给 `: int` 参数得到整型（`rowFrom / 2` 是整除），`2` 传给 `: float` 参数得到浮点（`ratio / 2` 是浮点除）；不可无损转换的值（`: int` 收到 `1.5`、类型不符的字符串/布尔）**显式报错并列出参数名**，绝不静默截断。探针实证背景：此前注入字面量按运行时类型生成，`7.0` 曾使 `: int` 参数静默走浮点除。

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
// 从对象当前 shader 克隆一份——渲染管线无关（URP/Built-in 都成立），不依赖项目资产
var material = new Material(renderer.sharedMaterial.shader);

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
