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
  - [create_game_object](#create_game_object)
  - [add_component](#add_component)
- [日志](#日志)
  - [get_logs](#get_logs)
- [资产管理](#资产管理)
  - [get_asset_thumbnail](#get_asset_thumbnail)
  - [add_prefab](#add_prefab)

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

### create_game_object

创建新的 GameObject。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `name` | string | 否 | 物体名称。默认为 `GameObject` |
| `pos_x` | float | 否 | X 坐标。默认为 0 |
| `pos_y` | float | 否 | Y 坐标。默认为 0 |
| `pos_z` | float | 否 | Z 坐标。默认为 0 |
| `parent_path` | string | 否 | 父物体路径（不带前导斜杠，如 `Parent` 或 `Parent/Child`）。默认为场景根目录 |
| `components` | string[] | 否 | 初始组件类型列表（如 `Rigidbody`, `BoxCollider`） |

#### 返回

```json
{
  "success": true,
  "game_object": {
    "name": "MyObject",
    "path": "MyObject",
    "active": true,
    "child_count": 0,
    "components": ["Transform", "Rigidbody", "BoxCollider"]
  }
}
```

#### 错误

| 错误码 | 说明 |
|--------|------|
| `PARENT_NOT_FOUND` | 父物体不存在 |

#### 示例
```
// 创建空物体
create_game_object(name: "EmptyObject")

// 在指定位置创建带组件的物体
create_game_object(
  name: "PhysicsCube",
  pos_x: 0,
  pos_y: 5,
  pos_z: 0,
  components: ["Rigidbody", "BoxCollider"]
)

// 创建为子物体
create_game_object(
  name: "ChildObject",
  parent_path: "Parent"
)
```

---

### add_component

为指定 GameObject 添加组件。支持内置组件和自定义 MonoBehaviour 脚本。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `path` | string | 是 | 物体路径 |
| `component_type` | string | 是 | 组件类型名称（如 `Rigidbody`, `BoxCollider`, 自定义脚本名） |
| `component_namespace` | string | 否 | 命名空间（如 `MyGame.Scripts`）。若不指定，自动搜索常用命名空间 |

#### 支持的常见组件类型

- 物理：`Rigidbody`, `BoxCollider`, `SphereCollider`, `CapsuleCollider`, `MeshCollider`, `CharacterController`
- 渲染：`MeshRenderer`, `MeshFilter`, `Light`, `Camera`, `SpriteRenderer`
- 音频：`AudioSource`, `AudioListener`
- 动画：`Animator`, `Animation`
- UI：`Canvas`, `RectTransform`, `Image`, `Button`, `Toggle`, `Slider`, `Scrollbar`, `ScrollRect`
- UI (TextMesh Pro)：`Text`, `InputField`, `Dropdown`（自动使用 TMP 版本）
- 其他：`ParticleSystem`, `TrailRenderer`, `LineRenderer`
- 自定义脚本：支持任意 MonoBehaviour 子类

#### 命名空间搜索顺序

1. 如果指定了 `component_namespace`，优先在该命名空间中查找
2. 自动搜索以下常用命名空间：`UnityEngine`, `UnityEngine.UI`, `TMPro`, `UnityEngine.AI`
3. 扫描用户脚本程序集（Assembly-CSharp 等）

#### 返回

```json
{
  "success": true,
  "component_type": "Rigidbody"
}
```

#### 错误

| 错误码 | 说明 |
|--------|------|
| `OBJECT_NOT_FOUND` | 指定路径的物体不存在 |
| `INVALID_COMPONENT_TYPE` | 组件类型不存在 |

#### 示例

```
// 添加内置组件
add_component(path: "/Cube", component_type: "Rigidbody")

// 添加自定义脚本（自动搜索命名空间）
add_component(path: "/Player", component_type: "PlayerController")

// 添加自定义脚本（指定命名空间）
add_component(
  path: "Enemy",
  component_type: "EnemyAI",
  component_namespace: "MyGame.Enemies"
)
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

## 资产管理

### get_asset_thumbnail

获取指定 Asset 的缩略图。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `asset_path` | string | 是 | 资产路径（相对于 Assets 目录） |
| `size` | int | 否 | 缩略图尺寸。默认为 128 |

#### 返回

```json
{
  "asset_path": "Assets/Prefabs/Player.prefab",
  "thumbnail": "base64 encoded image data",
  "width": 128,
  "height": 128
}
```

#### 错误

| 错误码 | 说明 |
|--------|------|
| `ASSET_NOT_FOUND` | 指定资产不存在 |

#### 示例

```
get_asset_thumbnail(asset_path: "Assets/Prefabs/Player.prefab")
```

---

### add_prefab

将 Prefab 实例化到场景中。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `prefab_path` | string | 是 | Prefab 资产路径 |
| `parent_path` | string | 否 | 父物体路径。默认为根级别 |
| `position` | object | 否 | 位置 {x, y, z} |
| `rotation` | object | 否 | 旋转 {x, y, z}（欧拉角） |
| `name` | string | 否 | 实例名称。默认使用 Prefab 名称 |

#### 返回

```json
{
  "success": true,
  "instance": {
    "name": "Player",
    "path": "/Player"
  }
}
```

#### 错误

| 错误码 | 说明 |
|--------|------|
| `ASSET_NOT_FOUND` | Prefab 不存在 |
| `PARENT_NOT_FOUND` | 父物体不存在 |

#### 示例

```
// 在根级别添加 Prefab
add_prefab(prefab_path: "Assets/Prefabs/Enemy.prefab")

// 在指定位置添加
add_prefab(
  prefab_path: "Assets/Prefabs/Player.prefab",
  position: { x: 0, y: 1, z: 0 },
  parent_path: "/Characters"
)
```

---

## 日志

### log

获取 Unity 编辑器中的日志。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `count` | int | 否 | 获取的日志条数。默认为 50 |
| `level` | string | 否 | 日志级别过滤：`all`、`error`、`warning`、`log`。默认为 `all` |
| `since` | string | 否 | 起始时间（ISO 8601 格式） |

#### 返回

```json
{
  "logs": [
    {
      "timestamp": "2024-01-15T10:30:00Z",
      "level": "warning",
      "message": "Material uses unsupported shader"
    }
  ],
  "count": 1
}
```

#### 示例

```
// 获取最近 50 条日志
log()

// 只获取错误日志
log(level: "error", count: 10)
```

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