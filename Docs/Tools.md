# 工具

本文档列举了 MCP Server 可用的工具和其使用说明。

> **相关文档**
> - [架构设计](ARCHITECTURE.md) - 整体架构说明
> - [场景物体路径约定](ARCHITECTURE.md#unity-场景物体路径) - 路径格式说明

---

## 目录

- [连接管理](#连接管理)
  - [scan](#scan)
  - [connect](#connect)
  - [disconnect](#disconnect)
- [场景操作](#场景操作)
  - [list_hierarchy](#list_hierarchy)
  - [get_object](#get_object)
  - [find_objects](#find_objects)
- [日志](#日志)
  - [get_logs](#get_logs)
- [脚本执行](#脚本执行)
  - [execute_script](#execute_script)
- [Addon](#addon)
  - [list_addons](#list_addons)
  - [call_addon](#call_addon)
  - [reload_addons](#reload_addons)

---

## 连接管理

### scan

扫描潜在连接的命名管道。命名管道由编辑器端 Package 创建。每个命名管道对应一个 Unity 编辑器实例。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `query_name` | string | 否 | 项目名称的一部分。如果不指定，则列举所有潜在可用的命名管道。 |

#### 返回

```json
{
  "pipes": [
    {
      "name": "unity_mcp_myproject",
      "project_name": "MyProject",
      "project_path": "C:/Projects/MyProject"
    }
  ]
}
```

#### 示例

```
// 扫描所有可用连接
scan()

// 搜索名称包含 "demo" 的项目
scan(query_name: "demo")
```

---

### connect

连接到指定的 Unity 编辑器实例。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `pipe_name` | string | 是 | 命名管道名称（从 `scan` 获取） |

#### 返回

```json
{
  "success": true,
  "project_name": "MyProject",
  "unity_version": "2022.3.1f1"
}
```

#### 错误

| 错误码 | 说明 |
|--------|------|
| `PIPE_NOT_FOUND` | 指定的命名管道不存在 |
| `CONNECTION_FAILED` | 连接建立失败 |
| `ALREADY_CONNECTED` | 已经连接到其他项目 |

#### 示例

```
connect(pipe_name: "unity_mcp_myproject")
```

---

### disconnect

断开与当前 Unity 编辑器的连接。

#### 参数

无

#### 返回

```json
{
  "success": true
}
```

#### 错误

| 错误码 | 说明 |
|--------|------|
| `NOT_CONNECTED` | 当前没有活跃的连接 |

---

## 场景操作

### list_hierarchy

列举指定层级下的场景物体。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `path` | string | 否 | 场景物体路径。默认为 `/`（根级别） |
| `depth` | int | 否 | 递归深度。默认为 1，-1 表示不限制 |
| `include_inactive` | bool | 否 | 是否包含非活动物体。默认为 true |

#### 返回

```json
{
  "path": "/",
  "children": [
    {
      "name": "Main Camera",
      "path": "/Main Camera",
      "active": true,
      "child_count": 0
    },
    {
      "name": "Canvas",
      "path": "/Canvas",
      "active": true,
      "child_count": 3
    }
  ]
}
```

#### 示例

```
// 列举根级别物体
list_hierarchy()

// 列举 Canvas 下的直接子物体
list_hierarchy(path: "Canvas")

// 递归列举所有层级
list_hierarchy(path: "", depth: -1)
```

---

### get_object

获取指定场景物体的详细属性。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `path` | string | 是 | 场景物体路径 |

#### 返回

```json
{
  "path": "/Main Camera",
  "name": "Main Camera",
  "active": true,
  "layer": 0,
  "tag": "MainCamera",
  "child_count": 0,
  "components": ["Transform", "Camera", "AudioListener"],
  "component_details": [
    {
      "type": "Transform",
      "properties": "position: (0.00, 1.00, -10.00), rotation: (0.00, 0.00, 0.00), scale: (1.00, 1.00, 1.00)"
    },
    {
      "type": "Camera",
      "properties": "clear_flags: Skybox, field_of_view: 60.0, near_clip: 0.3, far_clip: 1000, orthographic: false"
    }
  ]
}
```

#### 错误

| 错误码 | 说明 |
|--------|------|
| `OBJECT_NOT_FOUND` | 指定路径的物体不存在 |
| `INVALID_PATH` | 路径格式无效 |

#### 示例

```
get_object(path: "/Main Camera")
```

---

### find_objects

按名称搜索场景物体。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `query` | string | 是 | 搜索关键词（模糊匹配物体名称） |
| `include_inactive` | bool | 否 | 是否包含非活动物体。默认为 true |
| `max_results` | int | 否 | 最大返回结果数。默认为 100 |

#### 返回

```json
{
  "query": "Enemy",
  "results": [
    {
      "name": "Enemy_01",
      "path": "/Enemies/Enemy_01",
      "active": true
    }
  ],
  "count": 1
}
```

#### 示例

```
// 按名称搜索
find_objects(query: "Button")

// 搜索并限制结果数
find_objects(query: "Enemy", max_results: 10)
```

---

### get_logs

获取 Unity Console 日志。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `count` | int | 否 | 返回的最大日志数量。默认为 50 |
| `level` | string | 否 | 日志级别过滤：`all`/`error`/`warning`/`log`。默认为 `all` |

#### 返回

```json
{
  "success": true,
  "logs": [
    {
      "timestamp": "2024-01-15T10:30:00Z",
      "level": "warning",
      "message": "Material uses unsupported shader",
      "stack_trace": "at UnityEngine.Material..."
    }
  ],
  "count": 1
}
```

> **注意**：Error 和 Exception 级别的日志会包含 `stack_trace` 字段。

#### 示例
```
// 获取最近 100 条日志
get_logs(count: 100)

// 只获取错误日志
get_logs(level: "error")

// 获取最近 20 条警告
get_logs(count: 20, level: "warning")
```

---

## 脚本执行

### execute_script

执行 C# 风格脚本操作 Unity 场景。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `script` | string | 否* | 脚本内容（与 script_path 二选一） |
| `script_path` | string | 否* | 脚本文件路径（与 script 二选一） |
| `context_object_path` | string | 否 | 上下文物体路径（如 'Main Camera'） |

\* `script` 和 `script_path` 必须提供其中之一

#### 支持的语法

```csharp
// 变量声明
var cube = new GameObject("Cube");
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);

// 属性访问
transform.position
cube.transform.position.x

// 属性赋值
cube.transform.position = new Vector3(0, 5, 0);

// 方法调用
cube.SetActive(true);
cube.AddComponent<Rigidbody>();

// 泛型方法
GetComponent<Rigidbody>();

// 控制流
if (cube != null) {
    cube.SetActive(true);
}
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
}

// 三元条件表达式
var result = x > 0 ? "positive" : "non-positive";
var grade = score >= 90 ? "A" : score >= 80 ? "B" : "C";

// 自增/自减
i++;
++i;

// 数值字面量
var a = 42;        // 整数
var b = 3.14;      // 浮点数
var c = 2.5f;      // 浮点数（f 后缀）
var d = 1e10;      // 科学计数法
var e = 2.5E+3;    // 科学计数法（带符号）
```

#### 返回

```json
{
  "success": true,
  "result": {
    "message": "Created 3 objects",
    "objects": [
      {"name": "Cube", "path": "Cube", "instance_id": 12345}
    ],
    "output": [
      "Created cube at (0, 5, 0)"
    ]
  },
  "script_path": "Scripts/create_objects.mcp"
}
```

#### 错误

| 错误码 | 说明 |
|--------|------|
| `PARSE_ERROR` | 脚本语法错误 |
| `SAFETY_VIOLATION` | 脚本包含禁止的操作 |
| `RUNTIME_ERROR` | 执行时发生错误 |
| `FILE_NOT_FOUND` | 脚本文件不存在 |

#### 示例

```
// 直接执行脚本
execute_script(script: 'var cube = new GameObject("Cube"); cube.transform.position = new Vector3(0, 5, 0);')

// 从文件执行脚本
execute_script(script_path: 'Scripts/create_cube.mcp')

// 在指定物体上下文中执行
execute_script(script: 'SetActive(true);', context_object_path: 'Main Camera')
```

---

## Addon

Addon 是可复用的脚本模块，支持参数化调用。

### list_addons

列出所有可用的 Addon。

#### 参数

无

#### 返回

```json
{
  "addons": [
    {
      "id": "create_game_object",
      "name": "创建 GameObject",
      "description": "创建一个新的 GameObject",
      "category": "场景操作",
      "parameters": [
        {
          "name": "name",
          "type": "string",
          "default_value": "GameObject",
          "description": "新物体名称"
        }
      ]
    }
  ],
  "count": 1
}
```

#### 示例

```
list_addons()
```

---

### call_addon

调用指定的 Addon。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `addon_id` | string | 是 | Addon 标识符（如 `create_game_object`） |
| `args` | object | 否 | 参数对象 |

#### 返回

```json
{
  "success": true,
  "addon_id": "create_game_object",
  "addon_name": "创建 GameObject",
  "result": { ... },
  "output": ["Created GameObject: Cube"]
}
```

#### 示例

```
// 调用 Addon 创建物体
call_addon(addon_id: "create_game_object", args: {"name": "Cube", "position": {"x": 0, "y": 1, "z": 0}})
```

---

### reload_addons

重新加载 Addon 列表。在添加或修改 Addon 文件后调用。

#### 参数

无

#### 返回

```json
{
  "success": true,
  "count": 5
}
```

#### 示例

```
reload_addons()
```

---

## Addon 文件格式

Addon 文件使用 `.ucmd` 扩展名，放置在项目任意位置的 `Addons` 目录下。

```ucmd
// @name 创建 GameObject
// @description 创建一个新的 GameObject
// @category 场景操作
// @param name : string = "GameObject" "新物体名称"
// @param position : Vector3 = {x:0, y:0, z:0} "初始位置"
// @param parent_path : string = null "父物体路径（可选）"
// @returns 创建的 GameObject

var newGo = new GameObject(name);
newGo.transform.position = position;

if (parent_path != null) {
    var parent = Find(parent_path);
    if (parent != null) {
        newGo.transform.parent = parent.transform;
    }
}

return newGo;
```

### 元数据标签

| 标签 | 用途 | 必需 |
|------|------|------|
| `@name` | 显示名称 | ✅ |
| `@description` | 功能描述 | ✅ |
| `@param` | 参数定义 | 可选 |
| `@category` | 分类 | 可选 |
| `@returns` | 返回值说明 | 可选 |

### 参数格式

```
@param <name> : <type> [= <default>] ["<description>"]
```

支持的类型：`string`, `int`, `float`, `bool`, `Vector3`, `Vector2`

---

## 资产管理

### get_asset_thumbnail

---

## 错误处理

所有工具在发生错误时返回统一的错误格式：

```json
{
  "success": false,
  "error": {
    "code": "ERROR_CODE",
    "message": "详细错误描述"
  }
}
```

常见错误码：

| 错误码 | 说明 |
|--------|------|
| `NOT_CONNECTED` | 未连接到 Unity 编辑器 |
| `CONNECTION_LOST` | 与 Unity 编辑器的连接断开 |
| `TIMEOUT` | 操作超时 |
| `INVALID_PATH` | 场景路径无效 |
| `OBJECT_NOT_FOUND` | 指定的 GameObject 不存在 |
| `ASSET_NOT_FOUND` | 指定的资产不存在 |
| `COMMAND_ERROR` | Unity 端执行命令时出错 |