# UnityUse 工作流程指南

> **按需选读**：本页 = 流程定向与工作流（从这里开始）；`script_ref(section)` = UCMD 语言全集与章节索引；`usl_ref(section)` = USL 时序脚本；`script_ref(section: "csharp_diff")` = 与 C# 的行为差异；`script_ref(section: "safety")` = 安全边界与拦截类目。

## 快速开始

### 1. 扫描可用连接（可选）
```
scan()
```
这会返回所有可用的 Unity 编辑器实例列表。

### 2. 配对 Unity 编辑器（可选）
如果只有一个 Unity 实例，工具会自动配对。多个实例时 CLI 会按当前工作目录自动消歧，MCP 需要显式指定：
```
pair()  // 自动配对（仅当只有一个实例时；CLI 多实例时按 cwd 唯一包含自动消歧）
pair(project_path: "/path/to/MyProject")  // 指定配对（也接受路径尾 'Dev/MyProject' 或目录名；实例以 project_path 标识）
```
配对后，其他工具会自动连接到已配对的实例。

> **💡 先复用，再写脚本**：`pair()` 的返回结果会附带项目内已有的 **Addon 清单**（name/description/category）。
> 这是了解项目可复用脚本的最快途径——**每次接到新任务，优先对照这个清单**，看是否有现成 Addon 可直接复用。
> 看到合适的，用 `list_addons(query: ...)` 查它的路径和参数，再用 `execute_script(script_path: ...)` 调用，
> 避免每次都从零写新脚本（清单不含 package 内测试脚本）。

### 3. 直接使用工具
MCP Server 使用无状态连接模式，每次工具调用自动建立连接、执行完毕后断开。你可以直接调用工具，无需手动连接：
```
list_hierarchy()  // 自动连接、执行、断开
```

### 4. 探索场景
```
list_hierarchy()  // 查看根级别物体
list_hierarchy(depth: -1)  // 递归查看所有物体
get_object(scene_path: "Main Camera")  // 获取物体详情
find_objects(query: "Enemy")  // 搜索物体
```

### 5. 查看可用脚本（强烈建议：写脚本前必看）
在编写新脚本前，**务必**先检查项目里是否有现成的 Addon 可以直接复用。`pair()` 已返回简要清单，这里可按关键词查路径和参数：
```
list_addons()                       // 列出全部
list_addons(query: "create")        // 按 name/description/category 模糊过滤
```
找到合适的 Addon 后直接用 `execute_script(script_path: ...)` 复用；只有确实没有匹配的 Addon 时，才考虑写临时脚本（见下方「临时脚本工作流」）。

### 6. 执行脚本操作
**文件 vs 内联——按复用性选**：
- **可复用/多行逻辑** → 写 `.ucmd` 文件（或直接用 Addon），`execute_script(script_path: ...)` 执行
- **1-3 行一次性探针/验证** → `execute_code(code: ...)` 内联——免文件往返、不留 `Temp/` 垃圾、无 delete_on_success 误删陷阱

```
execute_script(script_path: "create_cube.ucmd")
execute_code(code: 'log(GameObject.Find("Main Camera").name);')
```

> **注意**：`execute_script(script_path: ..., delete_on_success: true)` 成功后会**删除脚本文件**——临时脚本用，确要复跑的脚本别开。失败时内联代码自动转储到 `Temp/last_error_code.ucmd`，修正后 `execute_script` 重跑即可。

### 7. 验证效果真的落地了
**"命令成功" ≠ "效果发生"**——按动作类型选验证方式：

| 验证什么 | 怎么验 |
|---|---|
| 一般结果 | `get_logs()` / `get_logs(level: "error")` |
| 改 .cs 后的编译 | `refresh_assets` 返回 timestamp → `get_logs(since: "<ts>", level: "error")` |
| 异步命令结果（refresh/测试） | `get_logs(since: "<ts>", filter: "run_tests finished")` 轮询 marker（见步骤 8） |
| 视觉状态 | `capture_screenshot(view: "game")`——但事实判断优先 `get_object` 读回，截图用于目视确认 |
| 场景副作用 | `list_hierarchy` / `get_object` 对照预期——**失败前的变更不回滚**，报错响应里的 `unity_console_errors` 是 Unity 静默拒绝的线索 |

### 8. 运行测试
修改代码后，用 `scan_test` 发现相关测试，再用 `run_tests` 验证：
```
// 扫描所有 EditMode 测试（返回程序集→夹具→用例树）
scan_test()

// 扫描所有模式（EditMode + PlayMode 元数据）
scan_test(test_mode: "both")

// 运行所有 EditMode 测试
run_tests()

// 运行指定夹具（使用 scan_test 返回的 full_name）
run_tests(fixture_name: "MyGame.PlayerTests")

// 运行单个用例
run_tests(test_name: "MyGame.PlayerTests.TakeDamage_ReducesHealth")

// 轮询结果（用 stub 返回的 timestamp）
get_logs(since: "<timestamp>", filter: "scan_test finished")   // 扫描结果
get_logs(since: "<timestamp>", filter: "run_tests finished")   // 运行结果
```

> **注意**：`scan_test` 和 `run_tests` 都是异步的——立即返回 stub（含 timestamp），实际结果通过标记日志输出，需用 `get_logs` 轮询。`run_tests` 仅支持 EditMode（PlayMode 域重载导致回调丢失）。

---

## 典型工作流程

### 场景探索流程
```
1. scan() → 发现可用实例（可选）
2. pair() → 配对（多个实例时需要）
3. list_hierarchy(depth: -1) → 了解场景结构
4. get_object(scene_path: "...") → 检查特定物体
```

### 脚本执行流程
```
0. pair() 的 Addons 清单 → 先扫一眼有无现成可复用的脚本
1. list_addons(query: ...) → 按关键词查路径和参数（无匹配才写新脚本）
2. execute_script(script_path: "...") → 执行脚本（优先 Addon，其次临时脚本）
3. get_logs() → 检查执行结果
```

### 临时脚本工作流
对于一次性操作：
```
1. 编写临时脚本到 Temp/temp.ucmd
2. execute_script(script_path: 'Temp/temp.ucmd', delete_on_success: true)
3. 脚本执行成功后自动删除
```

### 输入驱动测试流程（UI/游戏交互）
模拟用户操作（点击/拖拽/等待）时用 USL 时序脚本——**首次使用先调用 usl_ref() 获取语法速览**：
```
1. usl_ref()                              → 速成 + 动词速查 + 章节索引
2. run_usl(code: 'click Canvas/Panel/OKBtn', wait: true)   → 单行动作直接内联
   或: 写 .usl 到 Temp/ 后 script_path 提交（多行脚本，配 delete_on_success）
3. usl_status()                     → 终态/进度/错误四要素（失败会列出父节点子物体）
4. 需要断言时：get_object 查状态（screen_rect 字段提供屏幕坐标真值）
```
要点：坐标=屏幕像素左下原点、目标优先用路径；中间步骤失败默认早停（`?` 容忍/`!` 严格）；
单发操作（单次点击/填充文本框）继续用 click_ui / fill_inputfield 更省。

### 测试驱动工作流
修改代码后验证：
```
1. scan_test() → 获取 stub timestamp，轮询 get_logs 获取测试树
2. 在测试树中找到与修改相关的 fixture 或 test case
3. run_tests(fixture_name: "...") → 获取 stub timestamp，轮询 get_logs 获取运行结果
4. 检查 passed/failed，有失败则根据 message + stack_trace 定位问题
```

---

## 路径格式说明

场景物体路径格式：
- 根级别物体：`ObjectName`（无前导斜杠）
- 嵌套物体：`Parent/Child/GrandChild`
- 空格需引号：`"Main Camera"`

示例：
```
get_object(scene_path: "Main Camera")
get_object(scene_path: "Player/Weapons/Sword")
get_object(asset_path: "Assets/Prefabs/Player.prefab")
```

---

## 常见操作脚本示例

### 创建物体
```csharp
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.name = "MyCube";
cube.transform.position = new Vector3(0, 5, 0);
```

### 查找并修改
```csharp
var player = GameObject.Find("Player");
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
var cube = GameObject.Find("Cube");
var rb = cube.AddComponent<Rigidbody>();
rb.mass = 10f;
rb.useGravity = true;
```

---

## 注意事项

1. **自动连接**：工具会自动连接到已配对的 Unity 实例
2. **项目名变化**：同一工程管道改名（如包升级换哈希名）时配置会按 project_path 自愈；换成**另一个**工程才需要重新调用 `pair()` 配对
3. **脚本路径**：支持绝对路径和相对于项目根目录的路径
4. **安全限制**：`System.IO.File` 和 `System.IO.Directory` 的只读方法已开放（路径限于工程目录），仍禁止网络、进程等危险操作
5. **主线程执行**：所有操作都在 Unity 主线程执行，不会阻塞编辑器
6. **版本控制**：建议在 `.gitignore` 中添加 `.unityuse/` 目录，配对配置是本地环境特定的

---

## 问题排查

### 无法连接到 Unity

**症状**：调用工具返回 "No Unity instance found" 或 "Connection failed"

**排查步骤**：
1. 确认 Unity 编辑器正在运行
2. 确认 UnityUsePackage 已安装到 Unity 项目
3. 调用 `scan()` 检查是否能看到 Unity 实例
4. 如果看不到，检查 Unity Console 是否有错误日志

**常见原因**：
- Unity 编辑器未启动或正在编译
- UnityUsePackage 未正确安装
- Unity 项目名称包含特殊字符（会被替换为下划线）

### 配对配置指向失效管道

**说明**：包升级等导致管道名变化（`unity_use_<项目名>_<8位路径哈希>`）后，旧配置指向不存在的管道。

**解决方案**：
通常无需处理——同一工程时配置按 `project_path` 自愈（自动重指向并在 stderr 宣布）。确要换目标工程时：
```
pair(project_path: "/path/to/newprojectname")
```

### 多个 Unity 实例不知道选哪个

**症状**：返回 "Multiple Unity instances found (N): ..."

**解决方案**：
1. 调用 `scan()` 查看所有可用实例（每个实例带 project_path / unity_version / responding）
2. 选择目标实例的工程路径（scan 输出即以 project_path 标识实例）
3. 调用 `pair(project_path: "/path/to/target/project")` 配对；站在目标工程目录里时 CLI 也会按 cwd 自动消歧

### 脚本执行失败

**症状**：`execute_script` 返回错误

**排查步骤**：
1. 调用 `get_logs(level: "error")` 查看详细错误
2. 检查脚本语法是否正确（调用 `script_ref()` 获取语法参考）
3. 检查脚本路径是否正确
4. 检查是否使用了禁止的操作（文件修改、网络、进程等）

**常见脚本错误**：
- 变量未声明直接使用
- 类型不匹配
- 调用不存在的方法或属性
- 类名缺少 using 或未使用完全限定名 → 用 `findType("X")` 查全名，`canResolveType("X")` 检查沙箱能否解析
- 使用了 `Process.*` 等禁止的 API
- 使用了不支持的语言特性（语句体 lambda、lock、async/await 等），详见 `script_ref(section: "csharp_diff")`

### 测试扫描/运行无结果

**症状**：`scan_test` 返回空列表或 `run_tests` 的 marker log 中 `total: 0`

**排查步骤**：
1. 确认项目中安装了 Unity Test Framework 包（`com.unity.test-framework`）
2. 确认测试程序集的 `asmdef` 包含 `UNITY_INCLUDE_TESTS` define constraint
3. `scan_test(test_mode: "both")` 尝试两种模式——Runtime 测试程序集（`includePlatforms: []`）属于 PlayMode，默认 `test_mode: "edit"` 扫不到
4. `scan_test(assembly_name: "...")` 时确认程序集名不含 `.dll` 后缀

### 测试 marker log 一直不出现

**症状**：轮询 `get_logs` 很久都找不到 `scan_test finished` 或 `run_tests finished` marker

**原因**：
- `scan_test`：`RetrieveTestList` 是帧驱动异步的，如果回调注册后 Unity 主线程被长时间阻塞（编译、大场景加载），回调会延迟
- `run_tests`：测试运行本身耗时较长；如果测试死循环或阻塞主线程，marker 永远不会出现

**解决方案**：
- 等待 `refresh_assets` 编译完成后再执行测试
- 检查 `get_logs(level: "error")` 是否有测试框架异常
- 如果超时，在 Unity Editor 中手动打开 Test Runner 窗口检查测试状态

### Unity 连接管道断开

**说明**：这是正常现象。可能用户在使用调试器进行单步调试，这会造成管道由于进程无响应而断开。

**解决方案**：无需处理。下次工具调用会自动重新连接。如果项目名称未变化，配对配置仍然有效。

---

## 获取更多帮助

- 调用 `script_ref()` 获取完整的脚本语言参考（含章节索引）；`script_ref(section: "csharp_diff")` 看与 C# 的行为差异
