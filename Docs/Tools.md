# 工具

本文档列举了 MCP Server 可用的工具和其使用说明。

> **相关文档**
> - [架构设计](ARCHITECTURE.md) - 整体架构说明
> - [场景物体路径约定](ARCHITECTURE.md#unity-场景物体路径) - 路径格式说明
> - [脚本语言](Embedded/script_ref/) - 脚本语法详细说明（章节目录，`script_ref` 工具同源）

---

## 目录
- [工具分级与注解](#工具分级与注解)
- [连接管理](#连接管理)
  - [scan](#scan)
  - [pair](#pair)
- [场景操作](#场景操作)
  - [list_hierarchy](#list_hierarchy)
  - [get_object](#get_object)
  - [find_objects](#find_objects)
  - [find_references](#find_references)
  - [capture_screenshot](#capture_screenshot)
- [日志](#日志)
  - [get_logs](#get_logs)
- [测试](#测试)
  - [scan_test](#scan_test)
  - [run_tests](#run_tests)
- [性能分析](#性能分析)
  - [profile_analyze](#profile_analyze)
- [模式与交互](#模式与交互)
  - [play_mode](#play_mode)
  - [click_ui](#click_ui)
  - [fill_inputfield](#fill_inputfield)
- [输入脚本](#输入脚本)
  - [run_usl](#run_usl)
  - [usl_status](#usl_status)
  - [usl_abort](#usl_abort)
- [脚本执行](#脚本执行)
  - [execute_script](#execute_script)
  - [list_addons](#list_addons)
  - [refresh_assets](#refresh_assets)
- [调试](#调试)
  - [debug_start](#debug_start)
  - [debug_step](#debug_step)
  - [debug_continue](#debug_continue)
  - [debug_stop](#debug_stop)
  - [debug_set_breakpoints](#debug_set_breakpoints)
  - [debug_get_state](#debug_get_state)
- [帮助文档](#帮助文档)
  - [workflow](#workflow)
  - [script_ref](#script_ref)
  - [usl_ref](#usl_ref)

---

## 工具分级与注解

### 工具注解

所有工具通过 MCP 注解标注行为特征，供宿主自动放行/展示：读类工具（scan/层级查询/get_logs/script_ref 等）标注 `readOnlyHint=true, idempotentHint=true`，写类工具（execute_script/play_mode/click_ui 等）标注 `destructiveHint=true`。工具另有 `title` 供宿主 UI 展示。

### 参数级描述与枚举

参数说明已下沉到 JSON schema 的 `properties[].description`（参数级 `[Description]`），枚举型参数（`level`/`action`/`view`/`section`/`backend` 等）在 schema 中暴露枚举值——传错值在客户端即被校验拒绝，不再消耗一次 Unity 往返。枚举绑定大小写不敏感（`error` 与 `Error` 均可）。

### 命名约定（工具名 / 参数名）

三端的命名规则不同，跨端调用时注意：

| 层 | 工具/命令名 | 参数名 |
|---|---|---|
| MCP 工具 | 方法名 snake_case（如 `ScanTests` → `scan_tests`、`FillInputField` → `fill_input_field`） | **C# 形参原名（camelCase）**，如 `scriptPath`/`maxResults`——以各工具 inputSchema 为准 |
| 管道 JSON 载荷 | Unity 侧命令名（如 `scan_test`、`fill_inputfield`） | snake_case（如 `script_path`/`max_results`） |
| CLI | 命令名 + 短旗标（如 `fill_inputfield --value=...`） | kebab/snake 旗标（见各命令 `--help`） |

> 本文档参数表沿用管道层 snake_case 口径（CLI 与管道共用）；从 MCP 调用时把多词参数改写为 camelCase 即可（如 `target_instance_id` → `targetInstanceId`）。个别工具名在 MCP 与管道/CLI 之间不一致（`scan_tests` vs `scan_test`、`fill_input_field` vs `fill_inputfield`），已在对应条目标注。

---

## 连接管理

MCP Server 使用无状态连接模式：每次工具调用自动建立连接、执行完毕后断开。这样 Unity 编译代码时不会影响下次调用。

### scan

扫描潜在连接的命名管道。命名管道由编辑器端 Package 创建。每个命名管道对应一个 Unity 编辑器实例。

> **默认只枚举本机管道，不触网**（2026-10-21 两端显式开启）：`include_lan=true`（CLI `--include-lan`）才向局域网发 UDP 探测发现远程 Player——且需 Player 侧 `UnityUseRuntimeServer` 勾选 **Enable Lan Discovery**（默认关）。已知目标时直接 `pair <host>:<port>` 无需发现。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `query` | string | 否 | 项目名称的一部分。如果不指定，则列举所有潜在可用的命名管道。 |
| `include_lan` | bool | 否 | 附带局域网 Player 发现（UDP 探测；Player 侧需开启发现响应，默认 false）。 |

#### 返回

```json
{
  "pipes": [
    {
      "name": "unity_use_myproject",
      "project_name": "MyProject"
    }
  ]
}
```

#### 示例

```
// 扫描所有可用连接
scan()

// 搜索名称包含 "demo" 的项目
scan(query: "demo")
```

---

### pair

配对 Unity 编辑器。配对后，其他工具会自动连接到已配对的实例。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `pipe_name` | string | 否 | 命名管道名称（远程 Player 为 `host:port`）。如果不指定，则自动扫描并配对（仅当发现一个实例时自动配对；默认仅本机管道）。 |
| `include_lan` | bool | 否 | 自动扫描附带局域网 Player（UDP 探测；Player 侧需开启发现响应，默认 false）。已知目标时直接传 `host:port` 更简单。 |

#### 返回

```json
{
  "success": true,
  "project_name": "MyProject",
  "unity_version": "2022.3.1f1",
  "pipe_name": "unity_use_myproject",
  "run_in_background": false,
  "editor_interaction_mode": "default",
  "package_is_link": true,
  "package_path": "Packages/UnityUsePackage",
  "addons": [
    { "name": "Create Cube", "description": "创建立方体", "category": "Primitive" }
  ]
}
```

> `run_in_background`（即 `Application.runInBackground`）：为 `false` 时编辑器/播放器**失焦即暂停播放循环**——后台采样、自动化测试、远程驱动等场景必须先开启，否则拿到的帧数据是冻结的。可用 `execute_script` 执行 `Application.runInBackground = true;` 开启（仅影响本次运行，不修改 PlayerSettings）。
>
> `addons`（仅 Editor）：Unity 端随配对验证一并返回的 Addon 清单概要（name/description/category，不含参数定义），agent 无需再单独调 `list_addons` 即可感知可用插件；完整参数定义用 `list_addons` 获取。
>
> `editor_interaction_mode`（仅 Editor，Runtime Player 为 `null`）：编辑器 Interaction Mode（`default`/`no_throttling`/`monitor_refresh_rate`/`custom`）。非 `no_throttling` 时编辑器失焦会被**节流**，后台命令显著变慢（命令派发、USL 回放等都是帧驱动）。人工开启路径：`Tools/NovaUnityUse/Control Panel` 的"允许后台运行"开关（同时解决本项和 `run_in_background`，机器级设置）。
>
> `package_is_link` / `package_path`（仅 Editor）：UnityUse 包是否以 Junction/符号链接形式导入、及其在本项目的导入路径。`true` = 实时联动源码仓库——源码改动会被本编辑器看到，但 Unity 的变更扫描**偶发漏文件**，源码改动后需 `AssetDatabase.ImportAsset(<package_path>/<relpath>, ForceSynchronousImport)` 强制重导入验证；`false` = 普通导入（拷贝/embedded），源码仓库的后续改动与本编辑器无关。

#### 错误

| 错误 | 说明 |
|------|------|
| `No Unity instances found` | 未找到 Unity 实例（请确保 Unity 正运行且 MCP Package 已加载） |
| `Multiple Unity instances found (N): ...` | 发现多个 Unity 实例，请指定 pipe_name 配对 |
| `Connection failed` | 连接验证失败 |

#### 示例

```
// 自动配对（只有一个实例时）
pair()

// 配对指定项目
pair(pipe_name: "unity_use_myproject")
```

---

## 场景操作

### list_hierarchy

列举指定层级下的场景物体。支持已加载场景和 Prefab 资产。

> **可用模式**：Editor ✅ | Runtime ✅ — Runtime 中 `asset_path` 不可用（无 AssetDatabase）；`include_prefab_info` 仅 Editor（含 Play Mode）生效，Runtime 忽略。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `path` | string | 否 | 场景物体路径。默认为 `/`（根级别） |
| `instance_id` | int | 否 | Unity InstanceId，直接按 ID 定位物体，优先级高于 `path` |
| `depth` | int | 否 | 递归深度。默认为 1，-1 表示不限制 |
| `include_inactive` | bool | 否 | 是否包含非活动物体。默认为 true |
| `asset_path` | string | 否 | Prefab 资产路径（如 'Assets/Prefabs/Player.prefab'）。指定后加载 Prefab 并列举其子物体层级。三者同时给出时优先级：`asset_path` > `instance_id` > `path` |
| `scripts_only` | bool | 否 | 是否只显示含 MonoBehaviour 脚本的物体。默认为 false。启用后组件列表只含脚本名并附带 enabled 状态，不含脚本的物体被剪枝 |
| `include_prefab_info` | bool | 否 | 是否为每个节点填充 prefab 实例信息。默认为 false。启用后每个 prefab 实例节点额外返回 `is_prefab_instance`/`prefab_asset_path`/`prefab_asset_type`/`prefab_instance_status`/`nearest_prefab_instance_root`/`outermost_prefab_instance_root`（CLI 树形输出中以 `prefab`/`prefab variant`/`nested prefab` 等标签标注 + asset 路径）。**仅 Editor（含 Play Mode）支持，Runtime 忽略** |

#### 返回

```json
{
  "path": "/",
  "children": [
    {
      "instance_id": 12345,
      "name": "Main Camera",
      "path": "/Main Camera",
      "active": true,
      "child_count": 0
    },
    {
      "instance_id": 12346,
      "name": "Canvas",
      "path": "/Canvas",
      "active": true,
      "child_count": 3,
      "children_truncated": true
    }
  ]
}
```

**层级截断约定**（`children` 字段按条件序列化，未展开时不输出）：

- 节点带 `children_truncated: true`：有子物体但未随本次响应展开（`depth` 截断）。`child_count` 始终是真实子物体数，加大 `depth` 重新调用即可展开。
- `child_count > 0` 但无 `children_truncated` 且 `children` 缺席/条数少于 `child_count`：子物体被 `include_inactive` / `scripts_only` 过滤掉了，加深 `depth` 不会出现更多。

#### 错误

| 错误 | 说明 |
|------|------|
| `Asset not found` | 指定 asset_path 的资产不存在 |
| `Not a Prefab` | asset_path 指向的不是 Prefab |

#### 示例

```
// 列举根级别物体
list_hierarchy()

// 列举 Canvas 下的直接子物体
list_hierarchy(path: "Canvas")

// 递归列举所有层级
list_hierarchy(path: "", depth: -1)

// 列举 Prefab 的子物体层级
list_hierarchy(asset_path: "Assets/Prefabs/Player.prefab")

// 递归列举 Prefab 所有层级
list_hierarchy(asset_path: "Assets/Prefabs/Player.prefab", depth: -1)

// 只列举含 MonoBehaviour 脚本的物体
list_hierarchy(scripts_only: true)

// 全场景递归枚举所有脚本
list_hierarchy(depth: -1, scripts_only: true)

// 只枚举 Canvas 子树下的脚本
list_hierarchy(path: "Canvas", scripts_only: true)

// 标注 prefab 实例（CLI 输出 prefab/prefab variant/nested prefab 标签 + asset 路径）
list_hierarchy(include_prefab_info: true)
```

---

### get_object

获取 GameObject 的详细属性。支持场景中的物体和项目中的 Prefab。

> **可用模式**：Editor ✅ | Runtime ✅ — Runtime 中 `asset_path` 仅支持 Resources 目录内的资产，不含 Prefab GUID 信息；`include_prefab_info`/`include_prefab_overrides` 仅 Editor（含 Play Mode）生效，Runtime 忽略。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `scene_path` | string | 否 | 场景物体路径（如 'Main Camera' 或 'Parent/Child'，不带前导斜杠；也支持 `scene:` 限定地址，见下） |
| `instance_id` | int | 否 | Unity InstanceId |
| `asset_path` | string | 否 | Prefab 资产路径（如 'Assets/Prefabs/Player.prefab'） |
| `include_prefab_info` | bool | 否 | 是否填充 prefab 实例信息。默认为 false。启用后返回 `is_prefab_instance`/`prefab_asset_path`/`prefab_asset_type`（Regular/Variant/Model）/`prefab_instance_status`（Connected/Disconnected）/`nearest_prefab_instance_root`/`outermost_prefab_instance_root`（两者不同则处于嵌套 prefab 内层）。**仅 Editor（含 Play Mode）支持** |
| `include_prefab_overrides` | bool | 否 | 是否展开 prefab override 详情。默认为 false。隐含 `include_prefab_info=true`。返回 override 摘要计数（`has_overrides`/`added_component_count`/`removed_component_count`/`added_gameobject_count`/`object_override_count`）+ `override_scope_root`（override 归属的最外层实例根）+ 详情列表（`prefab_overrides`/`prefab_added_components`/`prefab_removed_components`/`prefab_added_gameobjects`）。**仅 Editor 支持** |
| `children` | bool | 否 | 是否附带子物体导航摘要 `children_summary`：`{"total": N, "truncated": bool, "items": [{id, name, active, childCount, components}]}`。items 为一页 stub（`id` 是 InstanceId，可直接 `get_object --id=` 下钻），上限 100，超限 `truncated=true` 且回传真实 `total`。默认 false（仅 `childCount` + `children_truncated`）。**CLI `--json` 模式下该字段重命名为 `children`** |
| `props` | string[] | 否 | 字段过滤：只返回按名匹配的字段/属性——精确匹配、忽略大小写，条目 key 去 `m_` 前缀后比较（`localPosition` 命中 `m_LocalPosition`）；未命中名进结果 `missing` 列表（按请求序）。派生信息不占字段词表：`m_LocalRotation` 条目自带局部欧拉注记（`note: "euler: …"`，请求该字段即随行返回；旧 `rotation_euler` 假字段键已移除），`layout_source` 是组件级注记（`componentDetails[].note`）。`_truncated`/`_error` 元条目保留。不带时全量转储（行为不变）。**仅 Editor 支持**（Player 连接显式报错）。CLI：`--props=currentAngle,text` |

#### 路径地址语法（所有接受场景路径的参数通用）

`get_object`/`find_objects`/`find_references`/`list_hierarchy`/`execute_script(context)` 等的场景路径参数统一支持：

| 形式 | 语义 |
|------|------|
| `Parent/Child` 或 `/Parent/Child` | 普通路径：在所有**已加载场景**的根对象中解析（含 inactive，同名根逐一尝试；不含 DontDestroyOnLoad） |
| `scene:<场景名>/<相对路径>` | 限定地址：只在指定已加载场景内解析。解决多场景同名根的歧义 |
| `scene:DontDestroyOnLoad/<相对路径>` | DDOL 场景对象寻址（播放态）。如 `EnviroManager` 这类常驻管理器 |
| `scene:<场景名>`（不带相对路径） | 仅 `list_hierarchy`：浏览该场景的根列表（如 `list_hierarchy scene:DontDestroyOnLoad`） |

- 返回结果中的 `scene` 字段标明对象归属场景（DDOL 对象为 `"DontDestroyOnLoad"`）；DDOL 对象的 `path` 直接返回限定形式，可原样回查。
- 未知前缀（如 `asset:`）会**报错并给出指引**（资产用 `asset_path` 参数寻址），不会静默失败。
- 边界：名字含冒号的根对象（如命名为 `a:b` 的物体）会被误判为 scheme 前缀；重名场景取第一个加载的。

> **⚠️ Override 归属层级（嵌套 Prefab）**：Unity 的 `PrefabUtility.GetObjectOverrides`/`GetAddedComponents` 等内部强制走【最外层实例根】（`GetOutermostPrefabInstanceRoot`），没有公开 API 能查询"嵌套实例相对其直接 prefab 源"的 override。因此对嵌套实例查询时，返回的 override 属于外层实例（`override_scope_root` 标明归属）。例如 `MainSceneObj` 内嵌套 `CameraSetup`，查 `CameraSetup` 会显示 `MainSceneObj` 的 override（因为它们修改的对象在 `MainSceneObj` 实例内）。CLI 会在嵌套查询时打印归属说明。若需查"某实例自己持有的 override"，请查 `outermost_prefab_instance_root` 对应的物体。

> 注：三个定位参数至少提供一个。优先级：`asset_path` > `instance_id` > `scene_path`。

#### 返回

**场景 GameObject**：

```json
{
  "instance_id": 12345,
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
      "properties": "position: (0.00, 1.00, -10.00), rotation: (0.00, 0.00), scale: (1.00, 1.00, 1.00)"
    },
    {
      "type": "Camera",
      "properties": "clear_flags: Skybox, field_of_view: 60.0, near_clip: 0.3, far_clip: 1000, orthographic: false"
    }
  ]
}
```

> **子树约定**：`get_object` 按设计不返回子物体层级。`child_count > 0` 时响应带 `children_truncated: true`（与 `list_hierarchy` 的 depth 截断共用该约定），用 `list_hierarchy(path, depth)` 或 `children: true` 下钻。
>
> **结构化属性条目**（仅 Editor）：每个 `component_details[]` 条目附带 `property_entries: [{key, value, display}]`——`key` 为序列化字段名，`value` 为裸值（int/float/bool/string；数组为元素裸值数组，上限 50；对象引用为 InstanceId；无法忠实表达的类型为 `null`），`display` 为人类可读装饰文本（含层名/截断标记）。字段数超 50 时追加 `{"key": "_truncated", "value": 剩余数}` 元条目。CLI `--json` 模式下 `properties` 字段直接替换为该数组。
>
> **屏幕几何计算字段**（Editor/Runtime 均有，附属信息、不影响 get_object 成败）：换算好的屏幕坐标，消费方（LLM/agent）不做 CanvasScaler/相机换算。UI 物体（RectTransform）：`screen_pos`（[x,y] 点击点=矩形中心）+ `screen_rect`（[x,y,w,h] 轴对齐外接矩形）；3D 物体（Collider/Renderer bounds 八角投影）：`screen_pos` + `screen_camera`（投影所用相机名，默认 Camera.main）。`screen_size` 为计算时分辨率上下文 [w,h]；`screen_geometry_note` 为降级/边缘标注（编辑模式布局未驱动、相机背后、无 MainCamera 等），空 = 无异常。**坐标约定：屏幕像素，左下原点，y 向上**——与 click_ui 的 `--pos` 及时序脚本系统（USL，见 [USL.md](USL.md)）一致。prefab 资产（未实例化）与无 RectTransform/Collider/Renderer 的普通空物体不带这些字段。

**Prefab**（额外包含资产元数据）：

```json
{
  "instance_id": 12345,
  "name": "Player",
  "path": "Player",
  "active": true,
  "child_count": 3,
  "components": ["Transform", "MeshRenderer", "BoxCollider"],
  "component_details": [
    {
      "type": "Transform",
      "properties": "position: (0.00, 1.00, 0.00), rotation: (0.00, 0.00), scale: (1.00, 1.00, 1.00)"
    }
  ],
  "asset_path": "Assets/Prefabs/Player.prefab",
  "asset_guid": "a1b2c3d4e5f6...",
  "asset_type": "prefab"
}
```

**场景中的 Prefab 实例**（`include_prefab_info=true` 时额外返回）：

```json
{
  "instance_id": 12346,
  "name": "Enemy",
  "path": "/Enemy",
  "is_prefab_instance": true,
  "prefab_asset_path": "Assets/Prefabs/Enemy.prefab",
  "prefab_asset_type": "Variant",
  "prefab_instance_status": "Connected",
  "nearest_prefab_instance_root": "/Enemy",
  "outermost_prefab_instance_root": "/Enemy"
}
```

**Prefab 实例 + Override 详情**（`include_prefab_overrides=true` 时额外返回）：

```json
{
  "is_prefab_instance": true,
  "has_overrides": true,
  "added_component_count": 1,
  "removed_component_count": 0,
  "added_gameobject_count": 1,
  "object_override_count": 2,
  "prefab_added_components": [{"path": "/Enemy", "type": "EnemyHealth"}],
  "prefab_added_gameobjects": [{"path": "/Enemy/Weapon", "name": "Weapon"}]
}
```

#### 错误

| 错误 | 说明 |
|------|------|
| `OBJECT_NOT_FOUND` | 指定路径的物体不存在 |
| `Asset not found` | 指定 asset_path 的资产不存在 |
| `Not a Prefab` | asset_path 指向的不是 Prefab |

#### 示例

```
// 使用场景路径获取物体
get_object(scene_path: "Main Camera")

// 使用 InstanceId 获取物体
get_object(instance_id: 12345)

// 获取 Prefab 详情
get_object(asset_path: "Assets/Prefabs/Player.prefab")

// 查询场景物体的 prefab 实例状态（is_prefab_instance / asset_path / type / status）
get_object(scene_path: "Enemy", include_prefab_info: true)

// 展开 prefab override 详情（隐含 include_prefab_info=true）
get_object(scene_path: "Enemy", include_prefab_overrides: true)
```

---

### find_objects

搜索场景物体，支持按名称搜索（子串匹配或正则表达式）和按组件类型过滤。

> **可用模式**：Editor ✅ | Runtime ✅ — 行为完全一致。

> **场景覆盖**：全场景搜索包含所有已加载场景**和 DontDestroyOnLoad 场景**（播放态；如各类管理器 `EnviroManager`、`[Debug Updater]` 等常驻对象）。`scene` 字段标明结果归属，DDOL 场景对象的 `path` 为 `scene:DontDestroyOnLoad/...` 限定形式（可直接回查）。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `query` | string | 否* | 搜索关键词（子串匹配物体名称）或正则表达式 |
| `use_regex` | bool | 否 | 是否使用正则表达式匹配名称。默认为 false |
| `type` | string | 否* | 组件类型名称（如 `Rigidbody`、`Camera`、自定义 MonoBehaviour 类名） |
| `path` | string | 否 | 搜索根节点路径。指定后只在该物体及其子物体中搜索 |
| `instance_id` | int | 否 | 搜索根节点 InstanceId。指定后只在该物体及其子物体中搜索（优先于 path） |
| `include_inactive` | bool | 否 | 是否包含非活动物体。默认为 true |
| `max_results` | int | 否 | 最大返回结果数。默认为 100 |

> *至少需要 `query` 或 `type` 其中之一

#### 参数组合行为

| query | type | path/instance_id | 行为 |
|-------|------|------|------|
| 有值 | 空 | 空 | 在全场景按名称搜索 |
| 空 | 有值 | 空 | 在全场景按类型过滤 |
| 有值 | 有值 | 空 | 在全场景同时满足名称和类型 |
| 有值 | 空 | 有值 | 在指定物体下按名称搜索 |
| 空 | 有值 | 有值 | 在指定物体下按类型过滤 |
| 有值 | 有值 | 有值 | 在指定物体下同时满足名称和类型 |

#### 类型名称格式

- **简单名称**：`MyController` - 匹配任意程序集中的同名类
- **完整名称**：`MyGame.Controllers.MyController` - 精确匹配

> 注：如果有多个同名类（不同命名空间），简单名称会返回第一个匹配的。建议使用完整名称避免歧义。

#### 返回

```json
{
  "query": "Enemy",
  "results": [
    {
      "instance_id": 12350,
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
// 按名称搜索（子串匹配）
find_objects(query: "Button")

// 搜索并限制结果数
find_objects(query: "Enemy", max_results: 10)

// 使用正则表达式：匹配以 "Main" 开头的物体
find_objects(query: "^Main.*", use_regex: true)

// 按组件类型过滤：查找所有带 Camera 组件的物体
find_objects(type: "Camera")

// 组合过滤：名字包含 "Main" 且有 Camera 组件
find_objects(query: "Main", type: "Camera")

// 在指定物体下搜索（路径）：只在 Canvas 及其子物体中查找 Button
find_objects(query: "Button", path: "/Canvas")

// 在指定物体下搜索（InstanceId）：在指定物体及其子物体中查找 Collider
find_objects(type: "Collider", instance_id: 12345)

// 在指定物体下按类型搜索：在 Player 物体下查找所有 Collider
find_objects(type: "Collider", path: "/Player")
```

---

### find_references

查找引用了指定 GameObject 的所有场景物体。传入 GameObject 时，自动匹配该 GO 及其上所有 Component，可以捕获直接引用 GO 和引用 GO 上某个 Component 的情况。

> **可用模式**：Editor ✅ | Runtime ❌ — 依赖 SerializedProperty 遍历，需要 Editor API。

> **场景覆盖**：搜索范围包含所有已加载场景**和 DontDestroyOnLoad 场景**（播放态）。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `target_path` | string | 否* | 目标物体路径（如 'Main Camera' 或 'Parent/Child'） |
| `target_instance_id` | int | 否* | 目标 InstanceId（优先于 target_path） |
| `max_results` | int | 否 | 最大返回结果数。默认为 50 |

> *`target_path` 和 `target_instance_id` 至少提供一个

#### 返回

```json
{
  "target": {
    "name": "Main Camera",
    "path": "/Main Camera",
    "instance_id": 12345
  },
  "references": [
    {
      "source": {
        "name": "CameraFollow",
        "path": "/CameraFollow",
        "instance_id": 12350
      },
      "component": "CameraController",
      "property": "targetCamera",
      "matched_type": "Camera"
    }
  ],
  "count": 1
}
```

- `matched_type`：实际匹配到的对象类型（如 `GameObject`、`Camera`、`AudioSource` 等）
- `property`：SerializedProperty 路径，数组元素格式如 `weapons.Array.data[2]`

#### 示例

```
// 查找引用 Main Camera 的所有物体
find_references(target_path: "Main Camera")

// 通过 InstanceId 查找
find_references(target_instance_id: 12345)

// 限制结果数
find_references(target_path: "Player", max_results: 20)
```

---

### capture_screenshot

捕捉 Unity Scene 视图或 Game 视图截图。

> **可用模式**：Editor ✅ | Runtime ✅ — Runtime 仅支持 Game 视图（`ScreenCapture.CaptureScreenshot`），`view`/`target_path` 参数忽略，截图与屏幕显示完全一致。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `target_path` | string | 否 | 目标物体路径（仅 Scene 视图有效，与 target_instance_id 二选一） |
| `target_instance_id` | int | 否 | 目标物体 InstanceId（仅 Scene 视图有效，优先使用） |
| `output_path` | string | 否 | 保存路径（可选，默认项目 Temp 目录） |
| `view` | string | 否 | 视图类型：`scene`（默认）或 `game`。拼错会报错，不再静默回落 Scene 视图 |
| `grid` | int | 否 | grounding 网格间距像素（如 100），**仅 game 视图**：绘制带坐标标签的网格 + 左下角 (0,0) 原点标记——图像自身携带坐标系，可直接读出屏幕坐标 |
| `at_x` | float | 否 | 在指定坐标画十字线的 x（屏幕像素，左下原点；校验环：预测坐标 → 截图目视确认），**仅 game 视图**。MCP 参数名为 `atX` |
| `at_y` | float | 否 | 十字线的 y（同 `at_x`）。MCP 参数名为 `atY` |

> 注：
> - 分辨率跟随视图当前大小，不支持自定义尺寸
> - 如果指定了目标物体（仅 Scene 视图），截图前会自动将 Scene 相机对准该物体
> - 对于 UI 或 2D Sprite 物体，会自动切换为正交模式并调整视口
> - Game 视图截取真实 Game 视图输出（`ScreenCapture.CaptureScreenshot`），包含 Screen Space - Overlay UI 和多相机合成结果；文件在帧末异步写盘，命令返回后需稍候文件才会出现
> - 后台兜底（2026-10-22）：编辑器失焦/最小化时窗口系统不再绘制 GUI 帧，ScreenCapture 等不到"下一帧"——看护在 2.5s 后自动降级为**离屏合成**（显示相机渲进临时 RT；Overlay Canvas 临时切 ScreenSpaceCamera 叠画 UI，随后恢复），不经窗口照样落盘。完成 marker 用 `backend=manual_rt` / `backend=screencapture` 披露实际路径，`ui=` 披露 UI 覆盖三态：`composited`（已叠画）/ `none`（场景无 UI）/ `partial(...)`（存在 worldCamera 不被离屏趟覆盖的 SSC Canvas——此时**不叠画** Overlay，避免"前景在背景缺"的误导性合成，原因列在披露里）；前焦与 Play（后台运行）场景永远走原生路径，UI 完整
> - `grid`/`at_x`/`at_y` 是给视觉 agent 的 grounding 辅助：先用 `grid` 建立坐标系，预测目标坐标后用 `at_x`/`at_y` 画十字验证，再交给 `click_ui` 按坐标点击

#### 返回

```json
{
  "success": true,
  "file_path": "C:/Projects/MyProject/Temp/scene_screenshot_20240115_103000.png",
  "screen_size": [1344, 539],
  "message": "Screenshot is written asynchronously at end of frame; the file may not exist yet — wait a moment before reading it."
}
```

> `message` 仅在异步截图（Game 视图，或指定了目标物体的 Scene 视图）时返回，提醒文件稍候才会写盘；同步截图无此字段。
>
> **MCP 内联图像**：工具返回 MCP 内容块——文本块（上方 JSON 结果）+ 图像块（PNG base64），vision 客户端直接渲染，省一次读盘往返；文件尚未落盘时（game 视图帧末异步写盘）仅返回文本块。CLI 行为不变（仅落盘文件并输出 JSON）。

#### 错误

| 错误 | 说明 |
|------|------|
| `No active Scene view` | 没有打开 Scene 视图窗口 |
| `No Game view found` | 没有打开 Game 视图窗口 |
| `Target object not found` | 指定的目标物体不存在 |
| `Invalid view '<v>'` | `view` 参数拼写错误（必须是 `scene` 或 `game`） |
| `Screenshot failed` | 截图过程中发生错误 |

#### 示例

```
// 捕捉当前 Scene 视图
capture_screenshot()

// 捕捉 Game 视图（包含 UI，适合 UI 调试）
capture_screenshot(view: "game")

// 对准指定物体后截图（Scene 视图）
capture_screenshot(target_path: "Main Camera")

// 保存到指定路径
capture_screenshot(output_path: "./Screenshots/shot.png")

// 使用 InstanceId 指定目标
capture_screenshot(target_instance_id: 12345)

// Game 视图截图保存到指定路径
capture_screenshot(view: "game", output_path: "./Screenshots/game.png")

// grounding：网格建立坐标系 + 十字线验证预测坐标（为 click_ui 做准备）
capture_screenshot(view: "game", grid: 100)
capture_screenshot(view: "game", at_x: 640, at_y: 360)
```

---

## 日志

### get_logs

获取 Unity Console 日志。

> **可用模式**：Editor ✅ | Runtime ✅ — Runtime 使用环形缓冲区（最近 1000 条），完整历史日志路径见 `ping` 返回的 `log_file_path`。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `count` | int | 否 | 返回的最大日志数量。默认为 50，**单次上限 500**（超出按 500 执行，`requested_count` 回显原始请求） |
| `level` | string | 否 | 日志级别过滤：`all`/`error`/`warning`/`log`。默认为 `all` |
| `filter` | string | 否 | 正则表达式，匹配日志消息内容。大小写不敏感 |
| `exclude` | string | 否 | 正则表达式，排除匹配的日志（用于压制每帧重复噪声） |
| `since` | string | 否 | ISO 8601 时间戳，只返回此时间之后的日志（配合 `refresh_assets`/`scan_test`/`run_tests` 返回的 timestamp 使用，精确切分本次操作后的日志）。格式非法返回错误（不会静默忽略——否则轮询方可能拿到上一轮的同名 marker 当本轮结果） |

#### 返回

```json
{
  "success": true,
  "logs": [
    {
      "timestamp": "2024-01-15T10:30:00Z",
      "level": "warning",
      "message": "Material uses unsupported shader",
      "stack_trace": "at UnityEngine.Material...",
      "frame": 41297
    }
  ],
  "count": 1,
  "requested_count": 50,
  "total_matches": 1,
  "truncated": false
}
```

> **注意**：Error 和 Exception 级别的日志会包含 `stack_trace` 字段。
>
> **`frame` 字段（Editor）**：日志所属的 Profiler 帧号（与 `profile_analyze` 的 `frame_index` 同域）。**仅录制期间且帧在流动时打的日志有值**（play 模式，或 edit 模式开了 `profileEditor` 的编辑器帧）——未录制、edit 模式仅开 Record 而无帧推进（此时帧号冻结，注帧会把日志堆到陈旧帧号上，已按不注处理）、旧数据均为 null。两个已知边界：①**每个录制会话的第一帧（frame 0）里的日志无法注帧**（首帧完成前 `lastFrameIndex` 尚为 -1，启动日志会缺帧号——属引导期特例）；②注帧以日志回调时刻的 `lastFrameIndex` 为准，与日志实际所在帧可能存在 ±1 帧的系统偏差（Profiler 帧边界语义所致，一帧 ≈ 16ms，对归因影响有限）。配合 `profile_analyze` 的 `frame_logs` 形成 profiler↔log 帧级联动：卡顿帧自动带出它吐的日志预览，日志反查也知道落在哪一帧。

**截断字段**：

- `total_matches`：缓冲区内满足全部过滤条件的日志总数（环形缓冲上限 1000 条，更早的已被物理丢弃）。
- `truncated`：`true` 表示缓冲区里还有更多匹配未返回（`total_matches > count`），缩小 `since`/`filter`/`level` 范围可聚焦。
- `requested_count`：调用方请求的条数（钳制前）。与 `count` 不一致说明请求超过了单次上限 500。

#### 示例

```
// 获取最近 100 条日志
get_logs(count: 100)
// 只获取错误日志
get_logs(level: "error")
// 获取最近 20 条警告
get_logs(count: 20, level: "warning")
// 过滤包含 NullReference 的日志
get_logs(filter: "NullReference")
// 组合使用：过滤错误中包含 asset 的日志
get_logs(level: "error", filter: "asset")
// 只取某次 refresh_assets 之后的编译错误（timestamp 来自该命令的响应）
get_logs(since: "2026-01-01T12:00:00.1234567+08:00", level: "error")
```

---

## 测试

`scan_test` 和 `run_tests` 用于发现和运行用户项目中的 NUnit 测试。两者都采用**异步 stub + marker log 轮询**模式：命令立即返回 stub（含 `timestamp`），实际操作在后台执行，完成后通过 `Debug.Log` 输出 marker JSON，Agent 用 `get_logs --since <timestamp> --filter` 轮询获取结果。

> **注意**：`run_tests` 当前仅支持 EditMode。PlayMode 因 Unity 域重载导致 TestRunnerApi 回调丢失，暂未支持。`scan_test` 可以通过 `test_mode: "play"` 或 `"both"` 扫描 PlayMode 测试元数据（不需要进入 Play 模式）。

### scan_test

扫描项目中的 NUnit 测试，返回程序集→夹具→用例的结构化树。

> **可用模式**：Editor ✅ | Runtime ❌ — Runtime Player 无 `UnityEditor.TestRunner.dll`。
>
> **命名**：MCP 工具名为 `scan_tests`；管道命令与 CLI 命令名为 `scan_test`（`run_tests` 三端同名）。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `test_mode` | string | 否 | 扫描模式：`edit`（默认）、`play`、`both`。`both` 会合并两种模式的结果 |
| `assembly_name` | string | 否 | 程序集名过滤（如 `MyGame.Tests`，不含 `.dll` 后缀） |
| `category_name` | string | 否 | NUnit `[Category]` 过滤 |

#### 即时响应（stub）

```json
{
  "success": true,
  "status": "started",
  "timestamp": "2026-07-24T10:30:00.1234567+08:00",
  "message": "Test scan started (mode: edit). Use get_logs --since \"...\" --filter \"scan_test finished\" to retrieve results when complete."
}
```

#### 轮询结果（marker log 内容）

```json
{
  "success": true,
  "assemblies": [
    {
      "name": "MyGame.Tests",
      "test_mode": "edit",
      "test_count": 42,
      "fixtures": [
        {
          "name": "PlayerTests",
          "full_name": "MyGame.PlayerTests",
          "test_count": 5,
          "categories": ["Unit"],
          "tests": [
            {
              "name": "Move_Forward",
              "full_name": "MyGame.PlayerTests.Move_Forward",
              "categories": ["Unit"]
            }
          ]
        }
      ]
    }
  ],
  "total_test_count": 42
}
```

> **提示**：结果中的 `full_name` 可直接作为 `run_tests` 的 `test_name` 或 `fixture_name` 参数。

#### 示例

```
// 扫描所有 EditMode 测试
scan_test
// 只扫描指定程序集
scan_test(assembly_name: "MyGame.Tests")
// 扫描所有模式（EditMode + PlayMode）
scan_test(test_mode: "both")
// 轮询结果
get_logs(since: "<timestamp>", filter: "scan_test finished")
```

### run_tests

运行 EditMode NUnit 测试。PlayMode 执行暂不支持（传 `test_mode: "play"` 会返回错误）。

> **可用模式**：Editor ✅ | Runtime ❌ — Runtime Player 无 `UnityEditor.TestRunner.dll`。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `test_mode` | string | 否 | 测试模式。当前仅支持 `edit`（默认）。`play` 暂不支持 |
| `assembly_name` | string | 否 | 程序集名过滤 |
| `fixture_name` | string | 否 | 夹具全限定名过滤（如 `MyGame.PlayerTests`） |
| `test_name` | string | 否 | 用例全限定名过滤 |
| `category_name` | string | 否 | NUnit `[Category]` 过滤 |

#### 即时响应（stub）

```json
{
  "success": true,
  "status": "started",
  "timestamp": "2026-07-24T10:30:00.1234567+08:00",
  "message": "Test run started (EditMode). Use get_logs --since \"...\" --filter \"run_tests finished\" to retrieve results when complete."
}
```

#### 轮询结果（marker log 内容）

```json
{
  "passed": 40,
  "failed": 2,
  "skipped": 0,
  "total": 42,
  "duration_ms": 3200.0,
  "failures": [
    {
      "name": "MyGame.PlayerTests.TakeDamage_ReducesHealth",
      "message": "Expected 50 but got 40",
      "stack_trace": "at MyGame.PlayerTests.TakeDamage_ReducesHealth() in Assets/Tests/PlayerTests.cs:line 42"
    }
  ]
}
```

#### 示例

```
// 运行所有 EditMode 测试
run_tests
// 运行指定程序集
run_tests(assembly_name: "MyGame.Tests")
// 运行指定夹具
run_tests(fixture_name: "MyGame.PlayerTests")
// 运行单个用例
run_tests(test_name: "MyGame.PlayerTests.TakeDamage_ReducesHealth")
// 按 Category 过滤
run_tests(category_name: "Unit")
// 轮询结果
get_logs(since: "<timestamp>", filter: "run_tests finished")
```

---

## 性能分析

### profile_analyze

读取 Unity Profiler 缓冲，分析窗口内主线程耗时最高的几帧并给出归因详情（最热调用路径 / self-time 榜 / GC 分配榜）。**半自动流程——采样时机由人工决定**：需先在 Unity 的 Profiler 窗口录制并复现到目标场景，本工具只读缓冲、不控制采集（开/关录制都不做）。三个需要请求人工协助的时点：**缓冲无帧数据** → 请用户在 Profiler 窗口录制目标场景后重试；**`is_recording=false` 但有数据** → 数据可能陈旧，与用户确认录制的场景与时间；**`gpu_time_available=false` 且需要 GPU 侧归因** → 请用户在 Profiler 窗口开启 GPU Profiler 模块后重新录制。与 `get_logs` 同级的同步读，无异步轮询。

> **可用模式**：Editor ✅ | Runtime ❌（Runtime 未注册该命令）

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `frames` | int | 否 | 扫描最近多少帧（默认 120，上限 300；按缓冲实际存量截断，Profiler 缓冲默认约 300 帧，录制太久旧帧会被滚掉） |
| `top` | int | 否 | 输出最差几帧的详情（默认 3，上限 5） |
| `dump_path` | string | 否 | 生成文本深读报告到项目内（**受众是 agent**：摘要 JSON 不够定位时，对报告文件做 grep/分段读取；人类分析直接看 Profiler 窗口更直观）。`"auto"`（CLI 裸 `--dump`）→ `Logs/profile_analyze_<时间戳>.txt`；相对路径按项目根解析，目录不存在会创建；**解析后必须位于项目根内，`..` 逃逸与越界绝对路径会被拒绝**（返回 `dump_error`，不影响主结果） |

#### 返回

```json
{
  "success": true,
  "capture": {
    "frames_scanned": 120, "first_frame": 41234, "last_frame": 41353,
    "unity_version": "2022.3.62f1", "is_recording": true, "gpu_time_available": false
  },
  "window": { "min_ms": 13.5, "avg_ms": 16.7, "max_ms": 59.0 },
  "worst_frames": [
    {
      "frame_index": 41297, "total_ms": 59.03, "gpu_ms": 0.0,
      "wait_ms": 0.5, "wait_pct_of_frame": 0.8, "wait_dominant": false,
      "hot_path": [
        { "depth": 0, "marker": "Main Thread",       "total_ms": 59.03, "self_ms": 0.02, "pct_of_frame": 100.0 },
        { "depth": 1, "marker": "EditorLoop",        "total_ms": 49.75, "self_ms": 49.75, "pct_of_frame": 84.3 }
      ],
      "top_self_time": [
        { "marker": "EditorLoop",  "count": 2,   "total_ms": 49.89, "self_ms": 49.89, "gc_bytes": 0 },
        { "marker": "GC.Alloc",    "count": 2110, "total_ms": 0.16, "self_ms": 0.16,  "gc_bytes": 1471468 }
      ],
      "top_gc_alloc": [ ],
      "user_markers": [
        { "marker": "Assembly-CSharp.dll!Modules.Foo::Bar.Update() [Invoke]", "count": 1, "total_ms": 12.0, "self_ms": 0.3, "gc_bytes": 1024 }
      ],
      "neighbor_frames": [
        { "frame_index": 41292, "ms": 16.2 }, { "frame_index": 41293, "ms": 15.9 },
        { "frame_index": 41294, "ms": 16.1 }, { "frame_index": 41295, "ms": 15.7 },
        { "frame_index": 41296, "ms": 58.4 }, { "frame_index": 41297, "ms": 59.03 },
        { "frame_index": 41298, "ms": 17.0 }
      ]
    }
  ],
  "truncated": false,
  "dump_path": "C:\\...\\Logs\\profile_analyze_20260825_161015.txt"
}
```

字段说明：
- `window`：扫描窗口的主线程帧时间统计——`max` 与 `avg` 差距大说明窗口内有尖刺
- `capture.gpu_time_available`：false 时各帧 `gpu_ms=0` 只表示未测（GPU Profiler 模块未开等），不代表 GPU 真没花时间
- `worst_frames[].hot_path`：最热路径脊柱——从线程根沿"最重子级"一路下钻，直接回答"这帧的时间花在谁身上"
- `worst_frames[].top_self_time` / `top_gc_alloc`：按 marker 名跨树聚合的平铺榜（每帧 top 10；入榜阈值 self ≥ max(0.5ms, 帧时间 1%)，极快帧退化为按总耗时取 3 条）
- `worst_frames[].user_markers`：用户程序集热点小榜（过滤 Unity/系统程序集后 top 5，按 total 降序）——用户代码 self 往往很小排不进平铺榜，但这里直接回答"我的哪些函数参与了这个帧"
- `worst_frames[].wait_ms` / `wait_pct_of_frame` / `wait_dominant`：呈现等待（WaitForPresent/Semaphore 族）占比；`wait_dominant=true` 的正确读法见下方规则 2
- `worst_frames[].render_thread_available` / `render_thread_ms` / `render_markers`：渲染线程侧读——主线程在 WaitForPresent 时，渲染线程才是真正干活的一方（纹理上传等）；`render_markers` 为该线程 self 榜 top 10（`Gfx.UploadTexture` 之类会在这里现形），线程枚举不可用时 `available=false`
- `worst_frames[].frame_logs` / `frame_logs_total`：**该帧吐出的日志**（与 log 联动）——按 `LogEntry.frame == frame_index` 帧号精确 join（非时钟估算）；`frame_logs` 为预览 top 15（Error/Exception 带 stack_trace），`frame_logs_total` 为该帧全部条数。日志环只有 1000 条，久远帧的日志可能已被滚掉（`total=0` 属正常而非无日志）；全量查看走 `get_logs`（条目自带 `frame` 字段）
- `worst_frames[].neighbor_frames`：该帧 ±5 帧的时间序列——单帧尖刺还是持续抬升、恢复用了几帧，一眼可见
- `truncated`：扫描提前停止（超过 ~500ms 预算或缓冲滚动），数据是部分窗口
- `dump_path` / `dump_error`：仅当传了 `dump_path` 参数时出现；dump 报告比 JSON 更全（平铺榜 top 50 + 全量 marker 聚合表，`marker|calls|total_ms|self_ms|gc` 管道分隔），是 agent 的深读数据源——建议 grep/分段定位而非全文载入（全量表可达数千行）

**读榜规则**（重要，写进 agent 的推理依据）：
1. marker 的 `total_ms` 含子级时间，父子条目会重叠——定位"谁吃的时间"以 `self_ms` 为主；`count` 为该 marker 此帧内采样次数（跨树位置合计）
2. `wait_dominant=true`（WaitForPresent/Semaphore 主导）时：**先看 `neighbor_frames` 里相邻前一帧**——若前一帧也是耗时高峰，元凶在前一帧的 CPU 提交（本帧只是等渲染线程追完上一帧的工作）；整个窗口普遍等待才是真 GPU bound。再看**两个最差帧的 `render_markers`**：等待帧渲染线程很薄 + 前一帧渲染线程很厚（如 `Gfx.UploadTexture` 上千次）→ 一次性纹理上传是主体；渲染线程也薄 → 查 GPU/驱动侧
3. `count / frames` 比值高（如每帧几十次）→ 循环内的重复调用，配合代码检索定位
4. Editor 里的数字不可外推真机（CPU/GC/IL2CPP 全不同），只做相对排名归因；堆栈提取、Console 写入、JIT 都是 Editor 放大项

#### 错误

| 错误 | 说明 |
|------|------|
| `Profiler 缓冲中无帧数据。这是半自动流程：请让用户在 Unity 的 Profiler 窗口启用录制...` | Profiler 无数据——请求用户录制目标场景后重试（agent 转述此信息，不要自行开启录制） |
| `Profiler API unavailable: ...` | `UnityEditorInternal.ProfilerDriver`（2019.1+）在当前 Unity 版本不可用；包内由 `ProfilerDriverAdapter` 统一防御 |
| `dump_path escapes the project root ...` | dump 路径越界被沙箱拒绝 |

#### 示例

```
// 人工在 Profiler 录制后，读取最近 120 帧、最差 3 帧的归因
profile_analyze()
// 只看最近 60 帧、最差 2 帧
profile_analyze(frames: 60, top: 2)
// 同时导出完整文本报告
profile_analyze(dump_path: "auto")
```

CLI：

```bash
UnityUse profile_analyze                        # 120 帧 / top 3
UnityUse profile_analyze --frames=60 --top=2
UnityUse profile_analyze --dump                 # 自动名落 Logs/
UnityUse profile_analyze --dump=Reports/slow.txt
```

---

## 模式与交互

### play_mode

进入/退出 Play 模式（仅 Editor）。语义为"先响应、后执行"：命令立即返回 stub，实际切换由 PendingActionQueue 在下一帧执行（进入/退出都会触发域重载，管道短暂断开后自动恢复）。

> **可用模式**：Editor ✅ | Runtime ❌

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `action` | string | 否 | `enter` / `exit` / `toggle`（默认 toggle） |
| `wait` | bool | 否 | 等待切换完成（轮询 `ping.is_playing`）后再返回。默认 false。MCP 与 CLI 均可用（CLI 旗标 `--wait`） |
| `wait_timeout_sec` | int | 否 | 等待超时秒数，默认 120（仅 `wait=true` 时有效；CLI 旗标 `--timeout`） |

#### 即时响应

```json
{
  "success": true,
  "status": "scheduled",
  "mode": "play",
  "message": "Play mode switch to 'play' scheduled. Confirm via ping is_playing, or get_logs --filter \"play mode changed\"."
}
```

`status` 还可能为 `noop`（已在目标模式）/ `busy`（已有切换在进行中）。

#### 示例

```
play_mode --action=enter --wait
play_mode --action=exit --wait --timeout=180
play_mode                     # toggle
```

---

### click_ui

点击 uGUI 元素（dispatch 后端）：计算目标屏幕中心 → EventSystem 射线验证（遮挡诊断）→ ExecuteEvents 分发 PointerEnter/Down/Up/Click 事件序列。

**覆盖**：监听器链路、射线遮挡。不经过输入模块，也不驱动 Update 里轮询 `Input.mousePosition` 的逻辑（需后续 `--real` 注入后端，当前返回明确的未实现错误）。

**编辑模式**：事件分发可用；射线验证降级跳过（结果中 `raycast_validation: "skipped: ..."`），`--require-hit` 在无法验证时失败关闭。Play 模式下完整验证。

> **可用模式**：Editor ✅（编辑与 Play 均可） | Runtime ✅

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `path` | string | 条件 | 目标路径（与 `instance_id` / `x,y` 三选一；统一寻址语法见[路径地址语法](#路径地址语法所有接受场景路径的参数通用)，支持 scene: 限定与 DDOL） |
| `instance_id` | int | 条件 | 目标实例 ID（Editor 精确解析；Runtime 退化为全场景扫描） |
| `x`, `y` | float | 条件 | 直接指定屏幕坐标（`--pos=x,y`，依赖射线，编辑模式不可用） |
| `button` | string | 否 | `left`（默认）/ `right` / `middle` |
| `no_raycast` | bool | 否 | 跳过射线验证，纯分发 |
| `require_hit` | bool | 否 | 射线未命中目标时失败（默认告警并继续分发） |
| `real` | bool | 否 | 预留：注入后端（当前返回 not-yet-implemented 错误） |
| `space` | string | 否 | 预留：`ui`（默认）/ `auto`；`world` 当前返回未支持错误 |

#### 返回

```json
{
  "success": true,
  "backend": "dispatch",
  "target_path": "Canvas/Panel/OKButton",
  "screen_pos": [553.0, 289.0],
  "raycast_validation": "ok",
  "raycast_top": "Canvas/Panel/OKButton/Text (TMP)",
  "raycast_hit_target": true,
  "blocked": false,
  "handlers_invoked": ["pointerEnter", "pointerDown", "pointerUp", "pointerClick"],
  "warning": null
}
```

#### 示例

```
click_ui "Canvas/Panel/OKButton"
click_ui --id=123456
click_ui --pos=960,540
click_ui "Canvas/Item" --button=right
click_ui "Canvas/Blocked" --require-hit
```

---

### fill_inputfield

填充输入框文本。`TMP_InputField` 与 `UnityEngine.UI.InputField` 双类型透明支持（类型探测自动，响应报告 `field_type`）。

> **命名**：MCP 工具名为 `fill_input_field`（该工具默认不注册，见[工具分级与注解](#工具分级与注解)）；管道/CLI 命令名为 `fill_inputfield`。

**语义：arrange（状态摆设）**——程序化赋值**绕过字符校验器与长度上限**（validator 在键盘事件处理里跑、characterLimit 钳制在 Append 里，setter 都不走；这是特性不是缺陷）。测试需要"字段已有该值"的前置状态时用它；要验证游戏对输入的处理（校验、长度限制、逐字符逻辑）不要用它——等输入脚本系统的 `type` 动词（规划中，见 [USL.md](USL.md) §12）。

**事件语义**：赋值触发 `onValueChanged`（setter 原生通知）；`onEndEdit`/`onSubmit` **不随赋值触发**——大量游戏在 end-edit（失焦/回车）才提交值，此时必须 `submit=true` 补发。相同值不重复赋值、不触发任何事件（`value_changed=false`）。

**编辑模式**：可用（纯数据赋值 + Undo，不依赖 EventSystem）。Editor 侧赋值带 Undo 记录。

> **可用模式**：Editor ✅（编辑与 Play 均可） | Runtime ✅

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `path` | string | 条件 | 目标路径（与 `instance_id` 二选一；统一寻址语法，支持 scene: 限定与 DDOL） |
| `instance_id` | int | 条件 | 目标实例 ID |
| `value` | string | 是 | 写入的文本 |
| `submit` | bool | 否 | 补发 `onEndEdit`/`onSubmit`（默认 false；游戏在 end-edit 提交值时必需） |

#### 返回

```json
{
  "success": true,
  "target_path": "Canvas/Dialog/NameField",
  "field_type": "tmp",
  "previous_value": "",
  "value": "Player One",
  "value_changed": true,
  "events_fired": ["onValueChanged", "onEndEdit", "onSubmit"],
  "note": null
}
```

`field_type`：`tmp` / `legacy`。`value_changed=false` 时 `note` 注明"值未变化，未触发事件"。成员不存在的情形（如 legacy 无 `onSubmit`）在 `note` 注明跳过。

#### 示例

```
fill_inputfield "Canvas/Dialog/NameField" --value="Player One"
fill_inputfield --id=123456 --value="hello" --submit
```

MCP：`fill_input_field(path: "Canvas/Dialog/NameField", value: "Player One", submit: true)`

---

## 输入脚本

USL（Unity Sequence Language）——跨帧时序序列：输入动词（move/click/drag/scroll/type/key 等 12 个）+ 动作动词（log/pause_editor/stop_play/screenshot/profiler_record/profiler_stop）+ wait 族（wait/wait-until-active/wait-until-log/wait-until-true/repeat），无变量无控制流（自适应逻辑属于 agent 编排循环）。完整设计与语言规范见 [USL.md](USL.md)；agent 侧语法参考走 `usl_ref()` 工具（速览即全语言）。

### run_usl

提交 USL 脚本，Unity 侧**逐帧执行**（行间隔 1 帧、click 跨 2 帧贴近物理真实）。提交形态照抄 execute_script；提交时同步解析（语法错误**全量**返回、脚本不启动、文件保留）。单飞：同一时刻仅一个脚本。

**执行语义**：中间步骤失败**默认早停**（世界冻结在断裂处便于定位）；`?` 后缀逐行容忍；`!` 后缀严格要求命中（遮挡即失败——真实点击只落在射线顶）。错误四要素：行号/动词/原因/上下文救济（路径失败列出父节点实际子物体）。

**坐标**：屏幕像素，左下原点。目标优先路径（`Canvas/Panel/Btn`、`@Canvas/Panel/Btn ±dx,dy`、`scene:场景名/...` 限定含 DDOL——与 get_object 等[同一寻址语法](#路径地址语法所有接受场景路径的参数通用)，get_object 返回的带斜杠路径可直接用）；坐标从 get_object 的 `screen_rect` 取真值。交互动词要求目标 activeInHierarchy（错误区分未找到/找到但未激活）。

> **可用模式**：Editor ✅（编辑态 = EditorApplication.update 驱动；播放态 = player loop） | Runtime ✅（自动设 runInBackground）
>
> **CLI**：`usl <file> [--code=<src>] [--timeout=N] [--wait] [--no-pause] [--delete-on-success] [--backend=...]` —— `--wait` 对应 `wait`，`--no-pause` 即 `pause_on_finish:false`（无正向 `--pause-on-finish` 旗标，默认开启）。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `script_path` / `code` | string | 二选一 | 文件（绝对/项目根/自动补 `.uis`）或内联源码 |
| `timeout_sec` | number | 否 | 调用级超时（默认 60，上限 3600，另受全局上限钳制） |
| `wait` | bool | 否 | 阻塞到终态（短脚本推荐；MCP 层独立短连接轮询） |
| `wait_timeout_sec` | int | 否 | 等待超时（默认 120） |
| `delete_on_success` | bool | 否 | 成功后删除脚本文件（临时脚本工作流） |
| `pause_on_finish` | bool | 否 | 默认 **true**（Editor 播放态：跑完暂停编辑器——"世界只在脚本驱动期间前进"，回合制断言；下个脚本提交时自动恢复） |
| `backend` | string | 否 | `auto`（默认，启发式：脚本含 key/tap/hold/type → injected；否则场景 EventSystem 用 InputSystemUIInputModule → injected、legacy StandaloneInputModule 或无模块 → dispatch）/ `dispatch`（ExecuteEvents，uGUI 事件直达）/ `injected`（Input System 虚拟设备，真实输入管线，**覆盖轮询 Input 的游戏逻辑**；需工程含 Input System 包，能力探测见 usl_status 的 `input_backends`） |

> **键盘动词（P2）**：`key down|up <键名>`、`tap <键名>`、`hold <键名> <时长>`、`type [@目标] "文本"`（大写经 Shift 组合的真实路径）——需要 injected 后端；uGUI 文本落框还需工程的 InputSystemUIInputModule 带配置（标准 Input System 工程已具备；legacy StandaloneInputModule 只见设备状态不见 UI 事件）。

#### 返回（提交）

```json
{ "success": true, "status": "started", "total_lines": 4, "backend": "dispatch",
  "script_path": "Temp/login.usl",
  "message": "Input script started (4 lines, backend: dispatch). Poll usl_status..." }
```

解析失败：`status: "parse_error"` + `parse_errors: [{line, column, message, hint}]`（全量，含最近动词建议）。

#### 示例

```
usl Temp/login.usl --wait
usl --code="click @Canvas/HUD/StartBtn"
```

```usl
click UslPlayground/MainPanel/OpenDialogBtn
wait-until-active UslPlayground/MainPanel/DialogPanel timeout 5s
click UslPlayground/MainPanel/DialogPanel/ConfirmBtn
```

---

### usl_status

查询脚本状态（无参数；CLI 命令名 `usl_status`）。终态字段：`finished_reason`（end/step_failed/wait_failed/timeout/aborted/**domain_reload**——进出 Play 杀死脚本后 status 报 aborted 而非凭空消失）、`error`（四要素）、`failures`（`?` 行降级警告 + 遮挡告警）、`input_state_clean`（任何终态都释放了按住的输入）。

```json
{ "status": "failed", "finished_reason": "step_failed",
  "current_line": 2, "total_lines": 1, "events_dispatched": 1, "elapsed_ms": 24.8,
  "input_state_clean": true,
  "error": { "line": 2, "verb": "click", "message": "target occluded (raycast top: CancelBtn) — a real click would land on 'CancelBtn'", "remedy": "'!' requires raycast hit..." } }
```

---

### usl_abort

中止运行中的脚本（无参数）：下一帧边界生效，**释放所有按住的键/按钮**（拖拽中途补发 endDrag，不留悬空输入）。对 idle 是无害 no-op。

```
input_abort
```

---

## 脚本执行

### execute_code

内联执行 UCMD 代码——与 `execute_script` **同一执行器与语义**（对象创建上限 512、PARTIAL_RESULTS 失败提示、错误行号/列**相对传入代码**计算、严格分号），但没有文件环节。评测实证探针/验证类调用占执行 ~60% 且全是 1-3 行短脚本——文件形态的"写文件→执行"两次调用、`Temp/` 垃圾与 `--delete-on-success` 陷阱就此消除。

> **可用模式**：Editor ✅ | Runtime ✅（Player 侧本就支持 `code` 载荷）— 但 Editor 侧独有 llm_hints / unity_console_errors 捕获 / PARTIAL_RESULTS 提示；Runtime 侧为 ScriptRunner.DoString 直达路径（与 execute_script 的 Runtime 差异一致）。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `code` | string | 是 | UCMD 源码字符串（行号相对此字符串计算） |
| `context_object_path` | string | 否 | 上下文物体路径（绑定 `self`） |
| `args` | object | 否 | 参数注入（与 execute_script 相同的 `@param` 约定） |

#### CLI 三种载荷形态

```bash
unity_use execute_code --code 'log(1 + 2);'                  # 单行（Windows 引号转义坑，见 caveat）
unity_use execute_code --code-b64 <utf8-base64>              # 多行/引号/Unicode 主力形态（CLI 侧解码）
Get-Content -Raw code.ucmd | unity_use execute_stdin         # 管道形态（人类临时调试最顺手）
```

- **审计线**：内联代码没有磁盘 trail；Unity console 在每次执行（成功/失败）回显代码（超长截断 ~500 字符）——`get_logs --filter "execute_code"` 可查
- **失败转储**：执行失败（解析/安全/运行期任何一层）时，出错代码原样落到 `Temp/last_error_code.ucmd`（固定名，每次失败覆盖），响应的 llm_hints 带 `CODE_DUMPED_TO_FILE` 提示路径——agent 只改出错部分即可 `execute_script Temp/last_error_code.ucmd` 重跑，无需整段重传；提示同时建议：若 `--code` 形态频繁踩 Windows 转义坑，改走脚本文件路径 / `--code-b64` / `execute_stdin`
- **无路径沙箱限制**（代码不经文件系统）、无 `--delete-on-success`、失败不落 Temp 副本（回显 + 转储即审计）
- 选型：可复用的构建脚本落盘 `.ucmd`/addon 走 `execute_script`；一次性探针走内联

### execute_script

执行 C# 风格脚本操作 Unity 场景。详细的语法说明请参阅 [脚本语言文档](Embedded/script_ref/basic.md)（章节目录与 `script_ref` 工具同源）。

> **⚠️ 域重载警告**：脚本内直接做播放态切换（`isPlaying = true/false`）或资产导入/保存（`AssetDatabase.ImportAsset/Refresh/SaveAssets`）等操作会触发 Unity 域重载（重新编译），**中止本次 execute_script 调用**——后续行不执行、调用可能看似挂起。播放态切换请改用 [`play_mode`](#play_mode) 工具（立即返回 stub、域重载后安全续跑）；资产操作建议拆分多次调用，用 `refresh_assets` 返回的时间戳 + `get_logs(since:)` 收集新编译错误。带此类操作的脚本执行时会附 DOMAIN_RELOAD 提示。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `script_path` | string | 是 | 脚本文件路径（**必须在 Unity 工程根目录内**，见下） |
| `context_object_path` | string | 否 | 上下文物体路径（如 'Main Camera'） |
| `args` | object | 否 | 参数字典，在脚本开头注入为对应变量（**键必须由脚本 `@param` 声明**，见下） |
| `delete_on_success` | bool | 否 | 执行成功后删除脚本文件（仅限工程内 `*.ucmd`，默认 false） |

#### 脚本路径支持

- 相对于项目根目录: `Scripts/test.ucmd`（推荐）
- 相对于 Assets 目录: `Scripts/test.cs`
- 工程根内的绝对路径: `C:/Projects/MyProject/Temp/test.ucmd`
- ⚠️ **沙箱限制**：解析结果必须位于工程根目录内。工程外路径与 `../` 越界路径会被拒绝——需要执行工程外的脚本时，先把文件复制进工程（如 `Temp/`）再以相对路径引用。

#### 参数注入

`args` 的键会被注入为脚本开头的 `var` 声明，因此**只能是脚本顶部 `@param` 元数据声明过的参数名**（`// @param name : string = "default"`），未声明的键会被拒绝（防注入）。字符串值会做全量转义，数值固定以区域无关格式生成字面量。

> **args 载荷形态**：标准形态是 JSON 对象；**也接受"JSON 编码的对象字符串"**（如 `"args": "{\"a\": 7}"`——某些宿主/模型面会把 JSON 参数序列化成字符串发出，此前这种形态被静默丢弃、脚本回落 `@param` 默认值）。其余形态（数值/数组/非 JSON 字符串）会**显式报错**并说明正确写法，不再静默回落。

```json
{
  "args": {
    "position": {"x": 0, "y": 5, "z": 0},
    "name": "Cube"
  }
}
```
会生成：
```csharp
var position = Vector3(0, 5, 0);
var name = "Cube";
```

#### 支持的语法（简版）

```csharp
// 变量声明
var cube = new GameObject("Cube");
// 属性访问与赋值
cube.transform.position = new Vector3(0, 5, 0);
// 方法调用（含泛型）
GetComponent<Rigidbody>();
// 控制流
if (cube != null) { cube.SetActive(true); }
for (var i = 0; i < 10; i++) { /* ... */ }
// 三元条件表达式
var result = x > 0 ? "positive" : "non-positive";
// 数组字面量
var positions = [new Vector3(-2, 0, 0), new Vector3(0, 0, 0), new Vector3(2, 0, 0)];
var names = ["RedCube", "BlueCube", "YellowCube"];
```

> 完整语法说明请参阅 [脚本语言文档](Embedded/script_ref/)（章节目录）。

> **类型解析出错时**：GetComponent/AddComponent 报"无法解析类型"时，错误信息会区分原因（类型不存在 / 在命名空间中）。可在脚本中调用诊断函数排查：`findType("X")` 查全名、`canResolveType("X")` 检查能否解析。
>
> **LINQ**：无参方法（`First`/`Count`/`Reverse`/`Contains` 等）与带 lambda 谓词/选择器的方法（`Where(x => ...)`/`Select`/`OrderBy`/`Find` 等，2026-10 起）均支持——需 `using System.Linq;`（Find/Exists/RemoveAll/Sort 为 List 实例方法无需 using）。完整语言定界见 `script_ref(section: "safety")`。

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

> **捕获上限**：`output`（`log`/`print`/`dump` 输出）最多捕获 **500 行且累计 64KB**，`objects`（创建对象记录）最多 **200 条**——防止超大响应撞协议 256KB 上限导致整个命令失败。超限部分被丢弃且不影响脚本执行，分别通过 `output_truncated`/`objects_truncated` 字段（仅截断时出现）回显被丢弃的数量。

#### 错误

| 错误 | 说明 |
|------|------|
| `PARSE_ERROR` | 脚本语法错误 |
| `SAFETY_VIOLATION` | 脚本包含禁止的操作 |
| `RUNTIME_ERROR` | 执行时发生错误 |
| `FILE_NOT_FOUND` | 脚本文件不存在 |

#### 示例

```
// 从文件执行脚本
execute_script(script_path: 'Scripts/create_cube.ucmd')

// 带参数执行
execute_script(script_path: 'create_cube.ucmd', args: { position: {x: 0, y: 5, z: 0} })

// 临时脚本工作流（执行成功后自动删除）
execute_script(script_path: 'Temp/temp.ucmd', delete_on_success: true)
```

---

### list_addons

列出工程内所有可用的 Addon（带 `@name`/`@param` 元数据的 `.ucmd` 脚本）。

> **可用模式**：Editor ✅ | Runtime ✅ — 扫描由 Unity 端执行（AddonScanner），因此**需要已连接的 Unity 实例**（配对响应中的 `addons` 字段可免这次调用，见 [pair](#pair)）。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `query` | string | 否 | 按名称/描述/分类模糊过滤的关键字（不区分大小写）。CLI 旗标 `--query/-q` |

#### 返回

JSON：`{ count, addons: [{ path, name, description, category, parameters }] }`。`parameters` 为该 addon `@param` 元数据的结构化定义（名称/类型/描述/默认值），可直接用于构造 `execute_script` 的 `args`。

扫描范围：递归扫工程根（覆盖 `Assets/`、`Packages/` 及自定义目录），自动排除 `Temp/`、`Library/` 等非 addon 目录和测试脚本。CLI 输出为 Markdown 表格（`addons` 命令，短别名 `addons`）。

#### 示例

```
// 列出所有插件
list_addons()

// 按关键字过滤
list_addons(query: "ui")
```

---

### refresh_assets

强制刷新 Unity 资产数据库，触发脚本编译。异步触发，立即返回。

> **可用模式**：Editor ✅ | Runtime ❌

#### 参数

无。

#### 返回

```json
{ "success": true, "timestamp": "2026-10-02T10:30:00.1234567+08:00" }
```

`timestamp`（ISO 8601）早于实际刷新时刻——agent 在等待编译完成后可将其作为 `get_logs` 的 `since` 参数，精确切分本次刷新后的编译报错日志。交叉连接（junction/symlink 导入的包）改动可能漏过变更扫描，见 [pair](#pair) 的 `package_is_link` 说明。

> **副作用边界**：`refresh_assets` 只做"强制同步刷新 + 请求编译"，**不会删除磁盘上的任何目录**（含外部文件系统侧创建的空目录——活编辑器全命令流实测两轮，空目录被正常导入并生成 .meta；生产代码中没有任何资产目录删除路径）。若你发现 `IsValidFolder` 返回 True 但磁盘目录不存在、或 `CreateAsset` 报 "Parent directory must exist"，那是**外部进程**（如 git 基线还原）绕过 Unity 删了目录，AssetDatabase 缓存与磁盘脱节——用文件系统工具重建目录即可恢复，无需反复重试 CreateFolder（缓存命中会静默返回旧 guid，磁盘依旧没有目录）。建议 CreateFolder 与 CreateAsset 写在**同一条脚本**里，缩小脱节窗口。

---

## 调试

调试命令用于交互式单步执行 UCMD 脚本，支持断点、单步、变量检查。VSCode Debug Adapter 通过这些命令实现可视化调试体验。

> **注意**：调试命令通过 Named Pipe 直接发送，不在 MCP Server 端封装为工具。可通过 CLI 或自定义客户端使用。

### debug_start

初始化调试会话。解析脚本并创建 `SteppableExecutor` 实例。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `script_content` | string | 是 | 脚本内容 |
| `context_object_path` | string | 否 | 上下文物体路径 |
| `breakpoints` | int[] | 否 | 初始断点行号列表 |

#### 返回

```json
{
  "success": true,
  "session_id": "debug_1",
  "total_statements": 5,
  "current_line": 1,
  "current_column": 1,
  "is_complete": false
}
```

---

### debug_step

执行单条语句。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `session_id` | string | 是 | 调试会话 ID |

#### 返回

```json
{
  "success": true,
  "is_complete": false,
  "current_line": 3,
  "current_column": 1,
  "statement_description": "var x = 10",
  "return_value": null,
  "hit_breakpoint": false,
  "has_error": false,
  "error_message": null,
  "execution_time_ms": 0.5,
  "variables": {
    "user_variables": { "x": "10" },
    "builtin_variables": {}
  }
}
```

---

### debug_continue

运行到下一个断点或执行完成。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `session_id` | string | 是 | 调试会话 ID |

#### 返回

与 `debug_step` 相同，`hit_breakpoint` 为 true 时表示命中断点。

---

### debug_stop

终止调试会话。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `session_id` | string | 是 | 调试会话 ID |

#### 返回

```json
{ "success": true }
```

---

### debug_set_breakpoints

设置断点（替换所有已有断点）。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `session_id` | string | 是 | 调试会话 ID |
| `breakpoints` | int[] | 是 | 断点行号列表 |

#### 返回

```json
{
  "success": true,
  "breakpoints": [3, 7, 12]
}
```

---

### debug_get_state

获取当前调试状态（行号、变量等）。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `session_id` | string | 是 | 调试会话 ID |

#### 返回

```json
{
  "success": true,
  "line": 5,
  "column": 1,
  "is_complete": false,
  "variables": {
    "user_variables": { "x": "10", "name": "\"Cube\"" },
    "builtin_variables": {}
  }
}
```

---

## Addon 文件格式

Addon 文件使用 `.ucmd` 扩展名。放置在项目任意位置。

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

## 错误处理

所有工具在发生错误时返回统一的错误格式：

```json
{
  "success": false,
  "errors": [
    {
      "line": 5,
      "column": 10,
      "message": "错误信息"
    }
  ]
}
```

---

## 帮助文档

### workflow

获取 UnityUse 的工作流程指南。当 AI Agent 不知道如何开始使用 NovaUnityUse 时，调用此命令获取详细的使用流程说明（CLI 命令与 MCP 工具同源同内容，内容内嵌、离线可用）。

#### 参数

无

#### 返回

Markdown 格式的工作流程指南，包含：
- 快速开始步骤
- 典型工作流程（场景探索、脚本执行、临时脚本）
- 路径格式说明
- 常见操作脚本示例
- 注意事项

#### 示例

```
workflow()
```

---

### script_ref

获取 UCMD 脚本语言参考文档。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `section` | string | 否 | 指定要获取的章节。不指定则返回完整参考 |

#### 可用章节

| 章节值 | 说明 |
|--------|------|
| `basic` | 基础语法（变量、运算符、成员访问等） |
| `types` | 数据类型（基本类型、数组、Unity 类型） |
| `control` | 控制流（条件语句、循环） |
| `builtin` | 内置功能（内置变量、内置函数、PropUtils、DebugUtils、类型诊断函数） |
| `safety` | 安全限制（禁止的操作、语言限制、执行限制） |
| `addon` | Addon 文件格式（元数据、参数定义） |

#### 示例

```
// 获取完整参考
script_ref()

// 获取基础语法章节
script_ref(section: "basic")

// 获取 PropUtils 使用说明
script_ref(section: "proputils")
```

---

### usl_ref

获取 USL 时序脚本语言参考（CLI：`usl_ref`）。**首次编写时序脚本前调用**——USL 是刻意保持微小的语言，无参数返回的完整速览即全部语法。

#### 参数

| 参数 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `section` | string | 否 | 指定要获取的章节。不指定则返回完整速览 |

#### 可用章节

| 章节值 | 说明 |
|--------|------|
| `verbs` | 动词全表（move/click/key/tap/type/drag/hold/scroll/wait/wait-until-*/repeat） |
| `targeting` | 目标定位（路径/坐标/`?` 探测/`!` 严格模式） |
| `timing` | 时间（帧/秒、settle） |
| `waits` | 等待（wait-until-active/wait-until-log 等） |
| `errors` | 错误处理（四要素 error、失败语义） |
| `backends` | 输入后端（simulate/injected） |
| `examples` | 示例 |

#### 示例

```
// 完整速览
usl_ref()

// 只看动词
usl_ref(section: "verbs")
```