using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class DocsTools
{
    [McpServerTool(Title = "Workflow Guide", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("获取 UnityUse MCP 的工作流程指南。**重要：在开始工作前先调用此工具了解使用流程**。当你不知道如何开始使用这个 MCP 时，调用此工具获取详细的使用流程说明。")]
    public string Workflow()
    {
        var workflow = @"
# UnityUse MCP 工作流程指南

## 工具分级

debug 档工具（click_ui、fill_input_field）默认未注册；需要 UI 交互调试时，让用户在 MCP server 配置里设环境变量 UNITYUSE_MCP_DEBUG=1（全开）或 UNITYUSE_MCP_DEBUG=click_ui,fill_input_field（按名开），重启会话生效。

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
get_object(scene_path: ""Main Camera"")  // 获取物体详情
find_objects(query: ""Enemy"")  // 搜索物体
```

### 5. 查看可用脚本（强烈建议：写脚本前必看）
在编写新脚本前，**务必**先检查项目里是否有现成的 Addon 可以直接复用。`pair()` 已返回简要清单，这里可按关键词查路径和参数：
```
list_addons()                       // 列出全部
list_addons(query: ""create"")        // 按 name/description/category 模糊过滤
```
找到合适的 Addon 后直接用 `execute_script(script_path: ...)` 复用；只有确实没有匹配的 Addon 时，才考虑写临时脚本（见下方「临时脚本工作流」）。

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

### 8. 运行测试
修改代码后，用 `scan_test` 发现相关测试，再用 `run_tests` 验证：
```
// 扫描所有 EditMode 测试（返回程序集→夹具→用例树）
scan_test()

// 扫描所有模式（EditMode + PlayMode 元数据）
scan_test(test_mode: ""both"")

// 运行所有 EditMode 测试
run_tests()

// 运行指定夹具（使用 scan_test 返回的 full_name）
run_tests(fixture_name: ""MyGame.PlayerTests"")

// 运行单个用例
run_tests(test_name: ""MyGame.PlayerTests.TakeDamage_ReducesHealth"")

// 轮询结果（用 stub 返回的 timestamp）
get_logs(since: ""<timestamp>"", filter: ""scan_test finished"")   // 扫描结果
get_logs(since: ""<timestamp>"", filter: ""run_tests finished"")   // 运行结果
```

> **注意**：`scan_test` 和 `run_tests` 都是异步的——立即返回 stub（含 timestamp），实际结果通过标记日志输出，需用 `get_logs` 轮询。`run_tests` 仅支持 EditMode（PlayMode 域重载导致回调丢失）。

---

## 典型工作流程

### 场景探索流程
```
1. scan() → 发现可用实例（可选）
2. pair() → 配对（多个实例时需要）
3. list_hierarchy(depth: -1) → 了解场景结构
4. get_object(scene_path: ""..."") → 检查特定物体
```

### 脚本执行流程
```
0. pair() 的 Addons 清单 → 先扫一眼有无现成可复用的脚本
1. list_addons(query: ...) → 按关键词查路径和参数（无匹配才写新脚本）
2. execute_script(script_path: ""..."") → 执行脚本（优先 Addon，其次临时脚本）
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
模拟用户操作（点击/拖拽/等待）时用 UIS 输入脚本——**首次使用先调用 uis_ref() 获取语法速览**：
```
1. uis_ref()                              → 速览即全语言（10 个动词的时间线）
2. run_input_script(code: 'click Canvas/Panel/OKBtn', wait: true)   → 单行动作直接内联
   或: 写 .uis 到 Temp/ 后 script_path 提交（多行脚本，配 delete_on_success）
3. get_input_status()                     → 终态/进度/错误四要素（失败会列出父节点子物体）
4. 需要断言时：get_object 查状态（screen_rect 字段提供屏幕坐标真值）
```
要点：坐标=屏幕像素左下原点、目标优先用路径；中间步骤失败默认早停（`?` 容忍/`!` 严格）；
单发操作（单次点击/填充文本框）继续用 click_ui / fill_inputfield 更省。

### 测试驱动工作流
修改代码后验证：
```
1. scan_test() → 获取 stub timestamp，轮询 get_logs 获取测试树
2. 在测试树中找到与修改相关的 fixture 或 test case
3. run_tests(fixture_name: ""...""}) → 获取 stub timestamp，轮询 get_logs 获取运行结果
4. 检查 passed/failed，有失败则根据 message + stack_trace 定位问题
```

---

## 路径格式说明

场景物体路径格式：
- 根级别物体：`ObjectName`（无前导斜杠）
- 嵌套物体：`Parent/Child/GrandChild`
- 空格需引号：`""Main Camera""`

示例：
```
get_object(scene_path: ""Main Camera"")
get_object(scene_path: ""Player/Weapons/Sword"")
get_object(asset_path: ""Assets/Prefabs/Player.prefab"")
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
4. **安全限制**：`System.IO.File` 和 `System.IO.Directory` 的只读方法已开放（路径限于工程目录），仍禁止网络、进程等危险操作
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
4. 检查是否使用了禁止的操作（文件修改、网络、进程等）

**常见脚本错误**：
- 变量未声明直接使用
- 类型不匹配
- 调用不存在的方法或属性
- 类名缺少 using 或未使用完全限定名 → 用 `findType(""X"")` 查全名，`canResolveType(""X"")` 检查沙箱能否解析
- 使用了 `Process.*` 等禁止的 API
- 使用了不支持的语言特性（Lambda、try-catch、switch、lock 等），详见 `script_ref(section: ""safety"")`

### 测试扫描/运行无结果

**症状**：`scan_test` 返回空列表或 `run_tests` 的 marker log 中 `total: 0`

**排查步骤**：
1. 确认项目中安装了 Unity Test Framework 包（`com.unity.test-framework`）
2. 确认测试程序集的 `asmdef` 包含 `UNITY_INCLUDE_TESTS` define constraint
3. `scan_test(test_mode: ""both"")` 尝试两种模式——Runtime 测试程序集（`includePlatforms: []`）属于 PlayMode，默认 `test_mode: ""edit""` 扫不到
4. `scan_test(assembly_name: ""...""}` 时确认程序集名不含 `.dll` 后缀

### 测试 marker log 一直不出现

**症状**：轮询 `get_logs` 很久都找不到 `scan_test finished` 或 `run_tests finished` marker

**原因**：
- `scan_test`：`RetrieveTestList` 是帧驱动异步的，如果回调注册后 Unity 主线程被长时间阻塞（编译、大场景加载），回调会延迟
- `run_tests`：测试运行本身耗时较长；如果测试死循环或阻塞主线程，marker 永远不会出现

**解决方案**：
- 等待 `refresh_assets` 编译完成后再执行测试
- 检查 `get_logs(level: ""error"")` 是否有测试框架异常
- 如果超时，在 Unity Editor 中手动打开 Test Runner 窗口检查测试状态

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

    [McpServerTool(Title = "UCMD Language Reference", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("获取 UCMD 脚本语言参考。**首次编写脚本前建议调用（无参数返回语法速览，含与 C# 的关键差异）**。涵盖变量声明、控制流、类型系统、内置函数、安全限制、插件编写。")]
    public string ScriptRef([Description("章节选择：basic（基础语法）/ types（类型系统）/ control（控制流）/ builtin（内置函数）/ safety（安全限制）/ addon（Addon 格式）。默认 null 返回速览")] ScriptRefSection? section = null)
    {
        var sectionKey = section?.ToString().ToLowerInvariant();
        var sections = new Dictionary<string, string>
        {
            ["basic"] = GetBasicSyntaxSection(),
            ["types"] = GetTypesSection(),
            ["control"] = GetControlFlowSection(),
            ["builtin"] = GetBuiltinSection(),
            ["safety"] = GetSafetySection(),
            ["addon"] = GetAddonSection()
        };

        if (!string.IsNullOrEmpty(sectionKey) && sections.TryGetValue(sectionKey, out var specificSection))
        {
            return specificSection;
        }

        // 返回速览指南
        return @"
# UCMD 脚本速览

UCMD 语法被有意设计为尽可能与 C# 一致：

```csharp
// using 导入命名空间（常用命名空间已自动导入）
using UnityEngine.UI;
using My.Custom.Namespace;

// var 类型推断 / 内置类型关键字 / 显式类型名
var count = 10;
float speed = 5.0f;
string msg = ""Hello"";
GameObject go = new GameObject(""MyObj"");

// new 对象（含泛型）、数组、匿名对象
var pos = new Vector3(1, 2, 3);
var list = new List<string>();
var arr = new[] { ""Red"", ""Blue"" };
var sizes = new int[5];
var config = new { name = ""Player"", hp = 100 };

// 成员访问、方法调用、泛型方法、属性赋值
var player = GameObject.Find(""Player"");
var rb = player.GetComponent<Rigidbody>();       // 泛型方法
player.transform.position = new Vector3(0, 5, 0);
player.SetActive(false);

// 字符串插值
var info = $""{player.name}: ({pos.x}, {pos.y}, {pos.z})"";

// 类型转换
var f = (int)3.14f; // (Type) 强转抛异常，
var collider = player.GetComponent<Collider>();
var body = collider as Rigidbody; // as 失败返回 null

// if-else / 三元表达式
if (rb != null) {
    rb.mass = 10f;
} else {
    print(""No Rigidbody"");
}
var label = count > 0 ? ""positive"" : ""zero or negative"";

// null 安全运算符
var name = obj?.name ?? ""Unnamed"";  // ?. null 条件访问，?? null 合并
obj?.SetActive(true);                 // ?. null 条件方法调用
value ??= ""fallback"";               // ??= null 合并赋值

// for / foreach / while
for (var i = 0; i < 5; i++) {
    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.transform.position = new Vector3(i * 2, 0, 0);
}

foreach (var child in transform) {
    print(child.name);
}

// 设置 [SerializeField] 私有字段
var ctrl = player.GetComponent<PlayerController>();
PropUtils.SetProperty(ctrl, ""_moveSpeed"", 10.0f);

// 类型诊断（GetComponent 报""无法解析类型""时使用）
var fullName = findType(""PlayerController"");     // 返回全名或 null
var ok = canResolveType(""PlayerController"");      // 检查沙箱能否解析

// return 返回值
return player;
```

## 不支持

Lambda、switch、lock、async/await、类定义。LINQ 仅支持无参方法（`First`/`Count`/`Reverse` 等），不支持带 Lambda 的方法（`Where(x => ...)`）。`System.IO.File`/`Directory` 仅允许工程目录内的只读白名单方法，仍禁止网络/进程操作。反射**读**已放行（`typeof` / `GetType()` / `GetField(s)` / `FieldInfo.GetValue` 等）；反射**写**与任意 `Invoke`、`Assembly` 装载被拦——字段写入用 PropUtils（Unity 对象序列化字段，Undo+持久化）或 DebugUtils.SetFieldValue（纯 C# 对象/非序列化/Player），详见 `script_ref(section: ""safety"")`。

## 章节索引

调用 `script_ref(section: ""..."")` 获取特定章节的详细参考：
- `basic` - 变量声明、运算符、类型转换、方法调用
- `types` - 数据类型、数组、匿名对象
- `control` - if/for/foreach/while
- `builtin` - 内置变量、PropUtils、DebugUtils
- `safety` - 安全限制、语言限制
- `addon` - Addon 文件格式
";
    }

    [McpServerTool(Title = "UIS Language Reference", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("获取 UIS 输入脚本语言参考。**首次编写输入脚本前调用（无参数返回完整速览——UIS 是刻意保持微小的语言，速览即全部语法）**。")]
    public string UisRef([Description("章节选择：verbs（动词）/ targeting（目标定位）/ timing（时间）/ waits（等待）/ errors（错误处理）/ backends（后端）/ examples（示例）。默认 null 返回完整速览")] UisRefSection? section = null)
    {
        var sectionKey = section?.ToString().ToLowerInvariant();
        var sections = new Dictionary<string, string>
        {
            ["verbs"] = GetUisVerbsSection(),
            ["targeting"] = GetUisTargetingSection(),
            ["timing"] = GetUisTimingSection(),
            ["waits"] = GetUisWaitsSection(),
            ["errors"] = GetUisErrorsSection(),
            ["backends"] = GetUisBackendsSection(),
            ["examples"] = GetUisExamplesSection()
        };

        if (!string.IsNullOrEmpty(sectionKey) && sections.TryGetValue(sectionKey, out var specific))
        {
            return specific;
        }

        return @"
# UIS 输入脚本速览（完整语法）

UIS 是时间线式输入编排语言——无变量、无表达式、无 if（自适应逻辑属于 agent 编排循环）。
一行一个动作，`//` 注释，唯一块构造是 repeat。

```uis
click Canvas/Panel/OKBtn              // 路径点击
click @Canvas/HUD/StartBtn +0,-40     // @path + 偏移（元素中心上方 40px）
click! @Canvas/OKBtn                  // ! 严格：必须点中（遮挡即失败）
click? @Canvas/Popup1                 // ? 容忍：失败降级为警告继续跑
click 960,540                         // 屏幕坐标（像素，左下原点）
drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f
wait 30f                              // 30f=30帧 / 500ms / 2s
wait-until-active Canvas/ResultPanel timeout 5s
wait-until-log ""saved"" timeout 3s
repeat 5 click @Canvas/HUD/NextBtn    // 单语句体
repeat 3 {                            // 块体（换行分隔，无分号）
    click @Canvas/Slot +0,-60
    wait 8f
}
```

## 帧语义（默认贴近物理真实）

行与行之间隐式隔 1 帧（上一行的结果对下一行可见）；click 的 down/up 分帧跨 2 帧；
编辑模式的""帧"" = EditorApplication.update 的一个 tick。

## 坐标约定

**屏幕像素，左下原点，y 向上**（与 get_object 的 screen_rect、click_ui 的 --pos 一致）。
不支持归一化坐标。目标优先用路径；需要坐标时从 get_object 的 screen_rect 取真值，不要视觉估算。

## 执行语义

中间步骤失败**默认早停**（依赖链断裂处世界冻结，便于定位）；`?` 逐行容忍。
单飞：同一时刻仅一个脚本。提交时同步解析——语法错误全量返回、脚本不启动。

## 章节索引

调用 `uis_ref(section: ""..."")` 获取详情：
- `verbs` - 全部动词与参数形态
- `targeting` - 目标语法与坐标系
- `timing` - 帧语义详解
- `waits` - 等待原语与状态感知
- `errors` - 错误四要素与早停/容忍
- `backends` - 后端能力（dispatch / injected）与 P1 键盘限制
- `examples` - 完整示例脚本
";
    }

    private static string GetUisVerbsSection()
    {
        return @"
## 动词全表

| 动词 | 形态 | 帧语义 |
|------|------|--------|
| move | `move <目标>` | 瞬移指针+hover 分发，1 帧 |
| click | `click [left\\|right\\|middle] <目标>` | down → 1 帧 → up，跨 2 帧 |
| key | `key down\\|up <键名>` | 各 1 帧（**P2**：需注入后端） |
| tap | `tap <键名>` | 跨 2 帧（**P2**） |
| type | `type [@<目标>] ""文本""` | 每字符分帧（**P2**） |
| drag | `drag <目标> -> <目标> [over Nf]` | down → 插值移动（默认 10 帧）→ up |
| hold | `hold <键名> <时长>` | down → 时长 → up（**P2**） |
| scroll | `scroll [目标] ±N` | 滚轮 N 刻度（正=向上）；目标缺省=当前指针处，1 帧 |
| wait | `wait <时长>` | 30f=帧 / 500ms / 2s |
| wait-until-active | `wait-until-active <路径> [timeout 5s]` | 逐帧轮询激活态 |
| wait-until-log | `wait-until-log ""过滤词"" [timeout 3s]` | 轮询日志 |
| repeat | `repeat N <单动词>` 或 `repeat N { … }` | 固定次数、无条件退出 |

键名 = Unity KeyCode 枚举名（不带前缀）：`key down LeftControl`、`tap Space`、`hold W`。
时长必须带单位（f/ms/s）；`wait 5` 是语法错误。
";
    }

    private static string GetUisTargetingSection()
    {
        return @"
## 目标语法与坐标系

坐标系**唯一**：屏幕像素，左下原点，y 向上。无归一化、无百分比、无左上原点翻转。

| 写法 | 含义 |
|------|------|
| `Canvas/Panel/OKBtn` | 路径（默认形态，无需前缀；点击其屏幕中心） |
| `OKBtn` | 单段路径 |
| `scene:MainScene/Canvas/Btn` | 场景限定（多场景同名根消歧；DDOL 管理器用 `scene:DontDestroyOnLoad/...`） |
| `@Canvas/HUD/StartBtn` | @ 是显式糖，同路径 |
| `@Canvas/HUD/StartBtn +0,-40` | 元素中心 + 像素偏移（上 40px） |
| `""Scroll View/Content/SlotA""` | 引号路径：名字含空格/特殊字符（list_hierarchy 复制即用） |
| `960,540` | 裸屏幕坐标（点击依赖射线，编辑模式不可用——用路径） |

**路径寻址与其他场景命令（get_object/list_hierarchy/find_objects）同一语义**：
统一走 SceneAddress——get_object 返回的 path（带前导斜杠）可直接复制使用；
多场景同名根按加载顺序取第一个（需要消歧时用 scene: 前缀）。交互动词要求目标
activeInHierarchy（错误区分""未找到""与""找到但未激活""——后者提示 wait-until-active）。

**优先级**：路径/@path → get_object 的 screen_rect → 带标注截图（最后手段）。
CanvasScaler/相机换算链只在 Unity 侧发生——永远不要自己换算 UI 局部坐标。
3D 物体（有 Collider/Renderer）路径同样可用（bounds 投影，报告所用相机）。
";
    }

    private static string GetUisTimingSection()
    {
        return @"
## 帧语义

默认时序原则：**贴近物理真实**——复现被测游戏的正常输入分布，不产生变异输入。

- 行与行之间：隐式隔 1 帧。这是""上一行的结果对下一行可见""的构造性保证
  （Canvas 布局重建在帧末——click → 新 UI 出现 → click 新 UI 需要隔帧）。
- `click`/`tap`：down、up 分帧。同帧 down+up 会让轮询代码（GetKeyDown）看到
  低频未测试状态，不产生。
- `type`：每字符 down/up 分帧。
- `hold W 30f`：显式时长，覆盖隐式规则。
- `wait`：叠加在隐式隔帧之上。
- 吞吐：1-2 帧/行 ≈ 60fps 下每秒 30-60 动作，已是超人速度。
- 编辑模式：""帧"" = EditorApplication.update 的一个 tick；播放态 = player loop。
";
    }

    private static string GetUisWaitsSection()
    {
        return @"
## 等待原语

| 形式 | 语义 |
|------|------|
| `wait 30f` / `wait 500ms` / `wait 2s` | 空转等待（帧按 60fps 折算） |
| `wait-until-active Canvas/ResultPanel [timeout 5s]` | 逐帧轮询物体出现（激活） |
| `wait-until-log ""saved"" [timeout 3s]` | 轮询 Unity 日志包含过滤词（脚本开始之后的日志） |

超时默认失败（finished_reason=wait_failed）；`?` 后缀降级为容忍继续：
`wait-until-active? @Boss 3s` = 最多等 3 秒，没出现就跳过。
";
    }

    private static string GetUisErrorsSection()
    {
        return @"
## 错误四要素与执行语义

中间步骤失败（目标不存在、`!` 遮挡、wait 超时）**默认早停**：世界冻结在因果链断裂处
（配 pause_on_finish），后续行不执行——在错误前提下继续点击可能破坏状态。

错误报告四要素（get_input_status 的 error）：
1. **位置**：行号 + 动词 + 出错参数
2. **原因**：target_not_found / occluded / wait_timeout / **module_not_tracking** ...
3. **上下文救济**：路径失败列出父节点实际子物体（修正往往就在错误里）
4. **补救指向**：该调 find_objects 还是加 `?`

严重度修饰符：默认居中（失败早停、遮挡告警）；`?` 降档（失败降级为警告继续）；
`!` 升档（遮挡也失败——""必须点中""的物理含义：真实点击只会落在射线顶）。

解析错误一次性全报（含最近动词建议），脚本不启动。

**遮挡/不可见目标（dispatch 捷径语义，2026-10 强化通报）**：默认严重度下 dispatch 后端
仍会触发被遮挡/射线不可达的目标（捷径定位），但警告文案与 failures[] 会**明确告知
""真实用户的输入到不了它，人工操作行为可能不同""**，完成 marker 在有警告时携带
`warnings=N`。要物理真实：加 `!`（遮挡即失败），或用 injected 后端（事件按射线落点
分发，天然物理忠实）。隐藏（inactive）目标两后端都直接失败，不在捷径范围内。

**module_not_tracking（环境性显式失败，injected 后端播放态）**：脚本本身没问题，但
输入模块没有在跟踪合成鼠标（调度器完成 ≠ 游戏落地）。典型诱因：Play 中途换过场景、
进 Play 后头一两秒的模块暖机、设备重绑定。**修复：退出再进一次 Play，重新提交脚本**
（一次干净重进即可）。click/drag/type 聚焦前与 scroll 分发前会自动检测并显式报错——
见到它说明系统替你拦下了""假成功""，照提示重进 Play 即可，不要原样重试。
";
    }

    private static string GetUisBackendsSection()
    {
        return @"
## 后端能力（P2 现状）

| 后端 | 动词 | 状态 |
|------|------|------|
| dispatch（ExecuteEvents） | click / drag / move / wait* / repeat | ✅ 恒可用 |
| injected（Input System 虚拟设备） | 全部（含 key / tap / hold / type） | ✅ 工程含 Input System 包时可用 |

后端选择：`backend` 参数 auto（默认，启发式：脚本含键盘动词→injected；否则场景 EventSystem
用 InputSystemUIInputModule→injected、legacy 模块→dispatch）/ dispatch / injected。
能力探测：get_input_status 的 `input_backends` 字段。

injected 覆盖：轮询 Input 的游戏逻辑（Mouse.current / Keyboard.current 直读）+
InputSystemUIInputModule 驱动的 uGUI。注意：uGUI 文本落框（type）需要工程自身的
InputSystemUIInputModule 带配置（标准 Input System 工程已具备）；legacy
StandaloneInputModule 的工程只见设备状态、不见 UI 事件——用 click（dispatch）或
fill_inputfield 替代。运行期间与真实物理设备并存（不同 device），建议测试会话独占。
输入录制（由人经 Input Recorder 面板 / Ctrl+Alt+R 热键发起，无 agent 入口）同样依赖
Input System（捕获层在条件程序集）；录制产物路径经 get_logs --filter ""input_record finished"" 获取（marker 携带 path=）。
";
    }

    private static string GetUisExamplesSection()
    {
        return @"
## 完整示例

可运行的示例脚本随包位于 `Packages/<包名>/Samples~/*.uis`（可直接 `run_input_script(script_path: ...)` 试跑），
构建演练场：执行 `input_playground` addon（list_addons 可见）。

```uis
// 登录流程（type 需 injected 后端；纯 click 流程任何后端可跑）
click UisPlayground/MainPanel/OpenDialogBtn
wait-until-active UisPlayground/MainPanel/DialogPanel timeout 5s
click UisPlayground/MainPanel/DialogPanel/ConfirmBtn
```

```uis
// 批量关弹窗（可选步骤用 ?）+ 主操作
click? @Canvas/Popup1
click? @Canvas/Popup2
click   @Canvas/MainHUD
```

```uis
// 背包整理：拖拽 + 循环
drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f
repeat 4 {
    click @Canvas/HUD/SortBtn
    wait 8f
}
```

```uis
// 等结果并严格确认（遮挡/未出现即失败）
wait-until-log ""level complete"" timeout 30s
click! @Canvas/Result/NextBtn
```
";
    }

    private static string GetBasicSyntaxSection()
    {
        return @"
## 基础语法

### 变量声明
```csharp
// 类型推断（推荐）
var name = ""Cube"";
var count = 10;
var position = new Vector3(0, 5, 0);

// 内置类型关键字
int health = 100;
float speed = 5.5f;
string message = ""Hello"";
bool isVisible = true;

// 显式类型名（Unity 类型）
GameObject enemy = new GameObject(""Enemy"");
Button saveBtn = null;
Transform playerTransform = player.transform;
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

// null 安全：?. ?? ??=
var name = obj?.name;           // ?. null 条件访问
var val = input ?? ""default"";   // ?? null 合并
count ??= 0;                    // ??= null 合并赋值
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
GetComponent<My.Namespace.Player>();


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

// 指定大小的数组
var enemies = new GameObject[5];
var scores = new int[10] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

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

// 泛型类型
var list = new List<string>();
var dict = new Dictionary<string, int>();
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
## 内置变量、工具类

### 内置变量
| 变量 | 类型 | 说明 |
|------|------|------|
| `gameObject` | GameObject | 上下文物体（通过 context_object_path 指定） |
| `transform` | Transform | 上下文物体的 Transform |

### 内置函数
| 函数 | 说明 |
|------|------|
| `dump()` | 输出所有变量（用户变量 + 内置变量） |
| `dump(expr1, expr2, ...)` | 输出指定表达式的值，并显示调用处的源代码上下文（前后各 2 行）。支持多个参数 |
| `print(expr)` / `log(expr)` | 输出文本 |
| `parseJson(jsonString)` | 解析 JSON 字符串，返回 `Dictionary`/`List`/原始值。Object → `Dictionary<string, object>`，Array → `List<object>`，String/Integer/Float/Boolean/Null → 对应原生类型 |

### 类型诊断函数
用于排查类型解析问题（如 `GetComponent<T>()` 报无法解析类型）。所有函数返回字符串或字符串列表。

| 函数 | 说明 |
|------|------|
| `findType(name)` | 按短名或全名查找类型，返回完全限定名（`FullName`）字符串；未找到返回 `null`。如 `findType(""CastScreenButton"")` → `""Modules.CastScreen.CastScreenButton""` |
| `getType(name)` | 同 `findType` 的查找逻辑，但返回**真实的 `System.Type` 实例**（未找到返回 `null`），可直接接 `.GetProperty(...)` / `.GetField(...)` 等读反射。需要全名字符串时才用 `findType` |
| `canResolveType(name)` | 检查沙箱能否解析此类型名，返回 `true`/`false`。与实际 `GetComponent<T>()` 等使用的解析逻辑一致 |
| `listAssemblies()` | 列出所有已加载的程序集名称，返回字符串列表 |
| `listTypesInAssembly(asmName, pattern?)` | 列出指定程序集中匹配的类型全名。`pattern` 支持 `*` 通配（如 `""Cast*""`、`""*Button""`），结果上限 100 条。如 `listTypesInAssembly(""Assembly-CSharp"", ""Cast*"")` |

**诊断流程**：当 `GetComponent<T>()` 报无法解析类型时：
```csharp
// 1. 确认类型是否存在、全名是什么
var fullName = findType(""CastScreenButton"");
var t = getType(""CastScreenButton"");            // 真实 System.Type，可 t.GetProperty(""..."")
print(fullName);  // 如 ""Modules.CastScreen.CastScreenButton""

// 2. 检查沙箱能否解析
if (!canResolveType(""CastScreenButton"")) {
    print(""沙箱无法解析，需用全名或加 using"");
}

// 3. 探索程序集内的类型
foreach (var n in listTypesInAssembly(""Assembly-CSharp"", ""*Button*"")) {
    print(n);
}
```

> **调试技巧**：脚本报错或结果不如预期时，在关键位置插入 `dump(变量名)` 查看程序状态。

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

运行时调试工具类，访问任意 C# 对象的内部状态（包括私有字段）。定位：**指定写通道**（PropUtils 覆盖不到的：纯 C# 对象、非序列化运行时字段、Player 构建）+ 便捷读/转储。

> **命名空间**：`using UnityUse.Runtime;` 或使用完全限定名 `UnityUse.Runtime.DebugUtils`

| 方法 | 说明 |
|------|------|
| `GetFieldValue(obj, fieldName)` | 获取字段值（含私有字段） |
| `SetFieldValue(obj, fieldName, value)` | 设置字段值（失败抛错并说明原因；对 Unity 对象的序列化字段裸写会警告可能被回滚，建议 PropUtils） |
| `HasField(obj, fieldName)` | 检查字段是否存在 |
| `GetFieldNames(obj)` | 获取所有字段名称 |
| `GetPropertyValue(obj, propName)` | 获取属性值 |
| `SetPropertyValue(obj, propName, value)` | 设置属性值（失败抛错） |
| `GetPropertyNames(obj)` | 获取所有属性名称 |
| `HasMethod(obj, methodName)` | 检查方法是否存在 |
| `GetTypeSummary(obj)` | 获取类型信息摘要 |
| `Dump(obj, maxDepth, includeProps)` | 转储对象状态为字符串（递归 + 循环引用保护） |

反射读（`typeof` / `GetType()` / `GetField` / `FieldInfo.GetValue` 等）已直接放行，无需经过 DebugUtils——它保留的是**便捷拼写 + Dump 格式化 + 写通道**的价值。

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
Debug.Log(dump);
```

**PropUtils vs DebugUtils 写入决策：**
| 特性 | PropUtils | DebugUtils |
|------|-----------|------------|
| 适用对象 | 仅 Unity.Object（序列化字段） | 任意 C# 对象（含非序列化字段） |
| Undo 支持 | ✅ | ❌（内存写，不持久化） |
| 运行时可用 | ❌ 仅编辑器 | ✅ |
| 失败语义 | 报错并给替代方案 | 抛错并说明原因（2026-09 起） |

> 反射**读**（`typeof`/`GetField`/`GetValue`）已直接放行，两条通道保留的价值是**写侧路由**（正确的持久化/撤销语义）与便捷 API（`Dump` 等）。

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

### 安全模型（如实声明）

UCMD 沙箱是**名单制纵深防御，不是隔离边界**：

- **承诺**：已知危险能力类目一律拒绝。拦截分两层——静态层（SafetyChecker）看源码里写的名字，
  运行时层（RuntimeTypeGuard）看实际解析出的真实类型（别名、`getType`、返回值链、
  基类链/派生类都收口）。文件访问仅 `File`/`Directory` 只读白名单且限制路径。
  拒绝消息附变通指引（改用你自己的 host 侧工具 / 把链接放进回复 / 请用户手工执行）。
- **不承诺**：黑名单无法穷尽 .NET/Mono/Unity 的 API 面，名单之外的未知危险成员**理论上可达**。
  名单随安全审计持续演进（2026-10 两轮审计各封掉一批逃逸向量），因此这里按类目声明、
  不做完备性承诺。发现逃逸向量欢迎报告。
- **边界**：脚本以编辑器进程权限运行，**不要对不可信来源的脚本直接执行**；持有敏感凭据的
  环境请自行权衡。Release Player 构建更严（非公共成员读禁用、DebugUtils 编译期整类剔除）。

execute_script 层另有约束：`args` 键必须由脚本 `@param` 声明（防注入）；`script_path`
必须位于工程根内；`delete_on_success` 仅删工程内 `*.ucmd`。

### 被拦截的类目（代表例，非完备清单）

- **出网**：`System.Net` 全族、`UnityEngine.Networking`（UnityWebRequest）、`System.Media.SoundPlayer`
- **进程/系统**：`Process`/`ProcessStartInfo`/`EventLog`/`PerformanceCounter`、`AppDomain`/`Activator`/`Delegate`、`System.Environment`（整类型）、注册表（`Microsoft.Win32`）
- **进程衍生成员**：`Application.OpenURL`、`EditorUtility.RevealInFinder`/`OpenWithDefaultApp`、`EditorApplication.OpenProject`、`EditorSceneManager.OpenProject`
- **编辑器杀伤**：`EditorApplication.Exit`、`EditorUtility.DisplayDialog`（模态冻结主线程）
- **原生/代码生成**：`IntPtr`/`UIntPtr`、`System.Runtime.InteropServices`、`System.Reflection.Emit`、`Assembly` 装载
- **线程/阻塞**：`Thread`、同步原语、`Monitor`、`WaitHandle` 族；`Task` 仅拦全限定名（短名常是项目自有类）
- **文件写/流**：`System.IO` 实例面全禁（`FileInfo`/`DirectoryInfo`/流类型）；`File`/`Directory` 仅只读白名单（见下）
- **JSON 类型注入**：Newtonsoft `TypeNameHandling`/`TypeNameAssemblyFormat`
- **危险 Unity API**：`ExecuteMenuItem`、`Open*`/`Save*` 面板族、`UnloadUnusedAssets`

权威名单在代码（`SafetyChecker` 与 `RuntimeTypeGuard` 的封禁表），随审计演进。

### 反射能力边界（2026-09 能力分面）

按能力（而非拼写）划界：

**允许（读侧）**：
- `typeof(T)`、`obj.GetType()`
- `Type` 的元数据 API：`GetField(s)` / `GetProperty(s)` / `GetMethod(s)` / `GetMember(s)` / `GetInterfaces` / `GetCustomAttributes` 等
- 反射对象只读成员与取值：`FieldInfo.Name / FieldType / GetValue`、`PropertyInfo.PropertyType / CanRead / GetValue`、`MethodInfo.Name / ReturnType`

**禁止（写 / 任意调用 / 装载）**：
- `FieldInfo/PropertyInfo.SetValue` —— 写走指定写通道（见下方决策树）
- `MethodInfo.Invoke` / `ConstructorInfo.Invoke` / `Type.InvokeMember`（任意私有方法调用，有编辑器稳定性风险）
- `Assembly` 类型及一切装载形态（`Assembly.Load/LoadFrom/LoadFile`，含 `typeof(X).Assembly.Load(...)` 绕行形态）

**写入决策树**（运行时拦截文案同样包含此指引）：
- 目标是 Unity 对象 + 序列化字段（`[SerializeField]` 私有 / 组件公共字段）→ `PropUtils.SetProperty(obj, ""fieldName"", value)`（Editor：Undo + 持久化）
- 纯 C# 对象 / 非序列化运行时字段 / Player 构建 → `DebugUtils.SetFieldValue(obj, ""fieldName"", value)`

注意：对序列化字段做裸写（非 SerializedObject 路径）改的是内存镜像，编辑器下次序列化回写时会静默回滚——这是写路由存在的原因。`GetValue` 可能触发属性 getter 的副作用；IL2CPP/Player 构建上被 stripped 的类型读反射可能失败（编辑器不受影响）。

### 文件系统只读白名单

`System.IO.File` 和 `System.IO.Directory` 的以下只读方法已开放，路径限制在工程目录内：

**File 允许的方法：**
`ReadAllText`, `ReadAllLines`, `ReadAllBytes`, `ReadLines`, `Exists`, `GetAttributes`, `GetCreationTime`, `GetLastWriteTime`, `GetLastAccessTime`

**Directory 允许的方法：**
`Exists`, `GetFiles`, `GetDirectories`, `EnumerateFiles`, `EnumerateDirectories`, `GetParent`, `GetFileSystemEntries`

**路径规则：**
- 相对路径按工程根目录（`Assets`/`Packages` 的上级目录）解析
- 绝对路径必须以工程根目录为前缀
- 路径中 `..` 会被解析，越界访问会被拒绝

### 语言限制

- 不支持类定义、结构体、接口
- 不支持 try-catch 异常处理（提前用 if 判断避免异常路径）
- 支持顶层 C# 风格函数定义，但不支持嵌套函数定义、闭包、`yield`、异步、Lambda 表达式（`=>`）、委托
- **LINQ 仅支持无参方法**（`First`/`Last`/`Count`/`Reverse`/`Any`/`Contains`/`ToArray` 等）；不支持带 Lambda 的方法（`Where(x => ...)`/`Select(x => ...)` 等），筛选/映射请用 `for`/`foreach` 循环
- 不支持 `switch`（用 if/else if 链）、`lock`（单线程无需）、`using (...) {}`（只支持 using 指令）
- `is`（2026-08）、`typeof`（2026-09）、`default(T)`（2026-08）已支持；`is T x` 模式绑定不支持
- 支持 `var`、基本类型关键字（`int`/`float`/`string`/`bool`）或显式类型名声明变量
- 泛型类型参数支持方法调用和对象创建（如 `GetComponent<T>()`、`new List<string>()`）
- 匿名对象内部实现为字典，支持点号和索引器两种访问方式

### 执行限制
- 循环迭代上限：默认 10000 次（`for`/`foreach`/`while` 共享累计，超出报 `Loop iteration limit exceeded`）
- 对象创建上限：512 个/脚本（超出报错，信息含当前上限与两条出路：请求用户在 Control Panel 提额，或分批执行）
- 函数调用深度：50 层
- 执行超时：5000 ms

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
## 插件（Addon）文件格式

Addon 也是标准的 UCMD 脚本。它以 `.ucmd` 扩展名，但需在文件开头添加元数据注释以被 UnityUse 正确识别。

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