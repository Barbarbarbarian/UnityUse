---
name: nova-unity
description: 使用 Nova Unity MCP 操作 Unity 编辑器。当用户需要操作 Unity 场景、创建物体、修改组件、查看层级结构或执行 Unity 编辑器任务时使用此 skill。关键词：Unity, GameObject, Transform, 场景, Prefab, Inspector。
allowed-tools: Bash(dotnet *), Read, Write, Edit, Glob, Grep
---

# Nova Unity MCP Skill

此 skill 帮助你使用 Nova Unity MCP 与 Unity 编辑器进行交互。

## 工作流程

### 1. 连接 Unity 编辑器

```
// 自动配对（仅一个 Unity 实例时）
pair()

// 扫描可用实例
scan()

// 配对到指定项目
pair(pipe_name: "unity_use_myproject")
```

### 2. 探索场景

```
// 查看场景层级
list_hierarchy()

// 递归查看所有物体
list_hierarchy(depth: -1)

// 获取物体详情
get_object(scene_path: "Main Camera")

// 获取播放态常驻对象（DontDestroyOnLoad 场景，如 Enviro 等管理器）
get_object(scene_path: "scene:DontDestroyOnLoad/Enviro 3")

// 列出 DontDestroyOnLoad 场景的根对象
list_hierarchy(path: "scene:DontDestroyOnLoad")

// 搜索物体（范围含所有已加载场景与 DontDestroyOnLoad；DDOL 结果的 path 为 scene: 限定形式，可直接回查）
find_objects(query: "Enemy")

// 查找引用了某物体的所有场景物体
find_references(target_path: "Player")

// 截取 Scene/Game 视图截图
capture_screenshot()
```

### 3. 发现可用脚本

**在编写新脚本之前，务必先检查是否有现成的 Addon 可用：**

```
// 列出所有可用的脚本
list_addons()
```

返回示例：
```
| Path | Name | Category | Description | Parameters |
|------|------|----------|-------------|------------|
| `McpScripts/create_game_object.ucmd` | Create GameObject | 场景操作 | 创建GameObject | `name: string`, `position: Vector3` |
| `McpScripts/create_cube.ucmd` | Create Cube | Primitive | 创建立方体 | `position: Vector3={x:0,y:0,z:0}` |
```

**优先使用现有 Addon**，避免重复编写：
```
// 使用发现的 Addon
execute_script(script_path: "McpScripts/create_game_object.ucmd", args: { name: "Player", position: {x: 0, y: 1, z: 0} })
```

### 4. 执行操作（脚本驱动）

Nova Unity MCP 采用**脚本驱动**设计。大多数操作通过 `execute_script` 完成：

**决策流程**：
1. 先调用 `list_addons()` 查看是否有可复用的脚本
2. 如果有匹配的 Addon，使用 `execute_script(script_path: "...", args: {...})`
3. 如果没有，再编写临时脚本

```
// 从文件执行脚本
execute_script(script_path: "McpScripts/create_cube.ucmd")

// 带参数执行
execute_script(
  script_path: "McpScripts/create_colored_cube.ucmd",
  args: { name: "MyCube", position: {x: 0, y: 5, z: 0}, color_name: "blue" }
)
```

### 5. 运行测试

发现和运行项目中的 NUnit 测试。两者都是异步的，先返回 stub（含 timestamp），再通过 `get_logs` 轮询 marker 获取结果：

```
// 扫描所有 EditMode 测试（返回程序集→夹具→用例树）
scan_test()

// 扫描所有模式（EditMode + PlayMode）
scan_test(test_mode: "both")

// 只扫描指定程序集
scan_test(assembly_name: "MyGame.Tests")

// 运行所有 EditMode 测试
run_tests()

// 运行指定夹具（使用 scan_test 返回的 full_name）
run_tests(fixture_name: "MyGame.PlayerTests")

// 运行单个用例
run_tests(test_name: "MyGame.PlayerTests.TakeDamage_ReducesHealth")

// 轮询结果（用 stub 中的 timestamp）
get_logs(since: "<timestamp>", filter: "scan_test finished")   // 扫描结果
get_logs(since: "<timestamp>", filter: "run_tests finished")   // 运行结果
```

> **注意**：`run_tests` 仅支持 EditMode（PlayMode 域重载导致 TestRunnerApi 回调丢失）。

## 脚本语言要点

UCMD 脚本是 C# 的简化子集，支持：

### 变量声明（仅 var）

```csharp
var cube = new GameObject("Cube");
var position = new Vector3(0, 5, 0);
var count = 10;
```

### 常用操作

```csharp
// 创建基础物体
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);

// 查找物体
var player = GameObject.Find("Player");
var mainCam = GameObject.Find("/Main Camera");  // 使用路径

// 修改属性
cube.transform.position = new Vector3(0, 5, 0);
cube.name = "MyCube";

// 添加组件
cube.AddComponent<Rigidbody>();
cube.AddComponent<BoxCollider>();

// 获取组件
var rb = cube.GetComponent<Rigidbody>();
rb.mass = 10f;
rb.useGravity = true;

// 设置活动状态
cube.SetActive(true);

// 销毁物体
Destroy(cube);
```

### 控制流

```csharp
// 条件
if (cube != null) {
    cube.SetActive(true);
}

// 循环
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}

// foreach
var bodies = FindObjectsOfType<Rigidbody>();
foreach (var body in bodies) {
    body.mass = 1.0f;
}
```

### 内置变量和函数

| 变量/函数 | 说明 |
|-----------|------|
| `gameObject` | 上下文物体（通过 context_object_path 指定） |
| `transform` | 上下文物体的 Transform |
| `print(msg)` / `log(msg)` | 输出日志 |
| `warn(msg)` / `error(msg)` | 输出警告/错误 |
| `dump()` / `dump(expr)` | 输出所有变量或指定表达式值 |
| `parseJson(json)` | 解析 JSON 字符串 |
| `findType("X")` | 按短名/全名查找类型，返回全名或 null |
| `canResolveType("X")` | 检查沙箱能否解析此类型名 |
| `listTypesInAssembly("Assembly-CSharp", "Cast*")` | 列出程序集内匹配的类型 |

### 查找物体

```csharp
// 按名称查找（全局）
var player = GameObject.Find("Player");

// 按路径查找子物体
var button = transform.Find("Canvas/Panel/Button");

// 按标签查找
var mainCam = GameObject.FindGameObjectWithTag("MainCamera");
```

## 临时脚本工作流

对于一次性操作，使用临时脚本：

1. 将脚本写入 `Temp/` 目录
2. 执行并设置 `delete_on_success: true`

```
// 创建临时脚本
// 文件：Temp/create_cubes.ucmd

for (var i = 0; i < 5; i++) {
    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.transform.position = new Vector3(i * 2, 0, 0);
}

// 执行并自动删除
execute_script(script_path: "Temp/create_cubes.ucmd", delete_on_success: true)
```

## Addon 复用

对于常用操作，创建 Addon 脚本（`.ucmd` 文件）：

```ucmd
// @name 创建彩色立方体
// @description 在指定位置创建彩色立方体
// @category 场景操作
// @param name : string = "Cube" "立方体名称"
// @param position : Vector3 = {x:0, y:0, z:0} "初始位置"
// @param color_name : string = "red" "颜色名称"

var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.name = name;
cube.transform.position = position;

var renderer = cube.GetComponent<MeshRenderer>();
var material = new Material(Shader.Find("Standard"));

if (color_name == "red") {
    material.color = Color.red;
} else if (color_name == "green") {
    material.color = Color.green;
} else if (color_name == "blue") {
    material.color = Color.blue;
}

renderer.material = material;
return cube;
```

## 常见任务示例

### 批量创建物体

```csharp
var positions = [
    new Vector3(-2, 0, 0),
    new Vector3(0, 0, 0),
    new Vector3(2, 0, 0)
];
var colors = [Color.red, Color.blue, Color.yellow];

for (var i = 0; i < 3; i++) {
    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.transform.position = positions[i];

    var renderer = cube.GetComponent<MeshRenderer>();
    var material = new Material(Shader.Find("Standard"));
    material.color = colors[i];
    renderer.material = material;
}
```

### 查找并修改物体

```csharp
var player = GameObject.Find("Player");
if (player != null) {
    player.transform.position = Vector3.zero;

    var rb = player.GetComponent<Rigidbody>();
    if (rb != null) {
        rb.mass = 10f;
        rb.useGravity = true;
    }
} else {
    warn("Player not found");
}
```

### 操作选中物体

```csharp
// 使用 context_object_path 指定上下文
// 调用：execute_script(script_path: "...", context_object_path: "Main Camera")

// 在脚本中使用 gameObject 和 transform
gameObject.SetActive(false);
transform.position = Vector3.zero;
```

## 安全限制

脚本**不支持**以下操作：

- 文件系统写操作（`System.IO.File`/`Directory` 仅开放工程目录内只读白名单方法）
- 网络操作 (`WebClient`, `HttpClient`)
- 进程操作 (`Process.*`)
- 反射操作 (`Reflection.*`)
- Lambda 表达式、try-catch、switch、lock、async/await、类定义
- LINQ 仅支持无参方法（`First`/`Count`/`Reverse` 等），不支持带 Lambda 的方法（`Where(x => ...)`）

完整限制清单详见 `script_ref(section: "safety")`。

## 调试技巧

1. 使用 `log()` 或 `Debug.Log()` 输出调试信息
2. 使用 `get_logs()` 查看 Unity Console 日志
3. 使用 Script Debugger（Unity 菜单：Tools > Unity MCP > Script Debugger）手动测试脚本
4. 类型解析出错时（GetComponent/AddComponent/new 报"无法解析类型"），用 `findType("X")` 查全名、`canResolveType("X")` 检查沙箱能否解析

## 完整参考

- 工具详细说明：[Docs/Tools.md](Docs/Tools.md)
- 脚本语言参考：[Docs/ScriptLanguage.md](Docs/ScriptLanguage.md)
- 架构设计：[Docs/ARCHITECTURE.md](Docs/ARCHITECTURE.md)
