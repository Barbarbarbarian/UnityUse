---
name: unity-use
description: 使用 UnityUse CLI 工具通过命令行控制 Unity 编辑器。Use when 用户需要操作 Unity 场景、创建物体、修改组件、查看层级结构、执行脚本或通过命令行与 Unity 交互时。关键词：Unity, CLI, 命令行, UnityUse, 场景, GameObject, Transform。
allowed-tools: Bash(UnityUse *), Read, Write, Edit, Glob, Grep
---

# Nova Unity Use CLI Skill

此 skill 帮助你使用 UnityUse CLI 工具通过命令行和 UCMD 脚本控制 Unity 编辑器。

## 前置条件

1. Unity 编辑器已打开并加载项目
2. NovaUnityMcpPackage 已安装到 Unity 项目

## CLI 路径

```bash
# 默认发布路径（相对于 skill 目录）
<skill_dir>/bin/UnityUse.exe

# 或添加到 PATH 后直接使用
UnityUse <command>

# 查看所有命令简介
UnityUse help

# 查看命令详细用法
UnityUse help <command>
```

## 工作流程

### 1. 连接 Unity 编辑器

```bash
# 扫描可用实例
UnityUse scan

# 自动连接（仅一个实例时）
UnityUse connect

# 连接到指定项目
UnityUse connect unity_mcp_myproject
```

### 2. 探索场景

```bash
# 查看场景层级
UnityUse list_hierarchy

# 递归查看所有物体
UnityUse list_hierarchy --depth=-1

# 获取物体详情
UnityUse get_object "Main Camera"

# 搜索物体
UnityUse find_objects Enemy
```

### 3. 发现可用脚本

**在编写新脚本之前，务必先检查是否有现成的 Addon 可用：**

```bash
# 列出所有可用的脚本
UnityUse list_addons
```

**优先使用现有 Addon**，避免重复编写：
```bash
# 使用发现的 Addon
UnityUse execute_script UcmdScripts/create_game_object.ucmd
```

### 4. 执行脚本

```bash
# 从文件执行脚本
UnityUse execute_script myscript.ucmd

# 带上下文执行（gameObject 变量绑定到指定物体）
UnityUse execute_script modify.ucmd --context "Player"

# 执行成功后删除脚本
UnityUse execute_script temp.ucmd --delete-on-success

# 带参数执行（使用 --args 传递 JSON 参数）
UnityUse execute_script create_game_object.ucmd --args '{"name": "Cube", "position": {"x": 0, "y": 1, "z": 0}}'
```

**参数化脚本示例：**

```csharp
// @name 创建 GameObject
// @description 创建一个新的 GameObject
// @param name : string = "GameObject" "物体名称"
// @param position : Vector3 = {x:0, y:0, z:0} "初始位置"

var newGo = new GameObject(name);
newGo.transform.position = position;
return newGo;
```

调用：
```bash
UnityUse execute_script create_game_object.ucmd --args '{"name": "Enemy", "position": {"x": 10, "y": 0, "z": 5}}'
```

**Windows CMD.exe 注意:**
```cmd
# JSON 字符串用双引号包裹，内部双引号需转义
UnityUse execute_script create_game_object.ucmd --args "{\"name\":\"Enemy Name\",\"position\":{\"x\":10,\"y\":0,\"z\":5}}"
```

**Windows PowerShell (推荐):**
```powershell
$args = '{"name": "Enemy", "position": {"x": 10, "y": 0, "z": 5}}'
UnityUse execute_script create_game_object.ucmd --args $args
```

**Linux/macOS:**
```bash
UnityUse execute_script create_game_object.ucmd --args '{"name": "Enemy", "position": {"x": 10, "y": 0, "z": 5}}'
```

## 可用命令速查

| 命令 | 说明 |
|------|------|
| `scan` | 扫描本地所有可用的 Unity 实例 |
| `connect [pipe_name]` | 连接到 Unity 实例 |
| `list_hierarchy [path] [--depth=N]` | 列出场景层级结构 |
| `get_object <path>` | 获取场景物体的详细信息 |
| `find_objects <query> [--max-results=N]` | 按名称搜索场景物体 |
| `execute_script <path> [--context <path>]` | 执行 C# 风格脚本文件 |
| `get_logs [--count=N] [--level=LEVEL]` | 获取 Unity Console 日志 |
| `list_addons [dir]` | 列出可用的 MCP 插件 |

## 脚本语言要点

UCMD 脚本是 C# 的简化子集。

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
| `gameObject` | 上下文物体（通过 --context 指定） |
| `transform` | 上下文物体的 Transform |
| `log(msg)` / `Debug.Log(msg)` | 输出日志 |
| `warn(msg)` / `Debug.LogWarning(msg)` | 输出警告 |
| `error(msg)` / `Debug.LogError(msg)` | 输出错误 |

## 临时脚本工作流

对于一次性操作，使用临时脚本：

1. 将脚本写入 `Temp/` 目录
2. 执行并设置 `--delete-on-success`

```bash
# 创建临时脚本 Temp/create_cubes.ucmd
# 执行并自动删除
UnityUse execute_script Temp/create_cubes.ucmd --delete-on-success
```

## 路径格式说明

- 场景路径格式：`ObjectName` 或 `Parent/Child/GrandChild`
- **不带前导斜杠**
- 包含空格的名称需要用引号包裹

```bash
UnityUse get_object "Main Camera"
UnityUse get_object "Player/Weapons/Sword"
```

## 自动连接

如果未配置连接，所有命令会自动尝试连接：
- 发现 0 个实例：提示用户打开 Unity
- 发现 1 个实例：自动连接并保存配置
- 发现多个实例：提示用户使用 `connect` 命令选择

## 查看日志

```bash
# 获取最近 50 条日志
UnityUse get_logs

# 获取最近 10 条错误日志
UnityUse get_logs --count=10 --level=error

# 只看警告
UnityUse get_logs --level=warning
```

## 安全限制

脚本**不支持**以下操作：

- 文件系统访问 (`File.*`, `Directory.*`)
- 网络操作 (`WebClient`, `HttpClient`)
- 进程操作 (`Process.*`)
- 反射操作 (`Reflection.*`)
- 类定义、Lambda、try-catch

## 调试技巧

1. 使用 `log()` 或 `Debug.Log()` 输出调试信息
2. 使用 `get_logs` 查看 Unity Console 日志
3. 执行脚本后用 `get_logs` 检查是否有错误

## 典型工作流程

```
1. scan                    # 发现可用实例
2. connect                 # 建立连接
3. list_hierarchy          # 了解场景结构
4. get_object <path>       # 查看特定物体
5. execute_script <file>   # 执行操作脚本
6. get_logs                # 检查执行结果
```

## 错误处理

| 退出码 | 含义 |
|--------|------|
| 0 | 成功 |
| 1 | 一般错误（连接失败、命令执行失败）|
| 2 | 参数错误 |
| 3 | 配置错误 |

## 完整参考
- 脚本语言参考：[references/ScriptLanguage.md](references/ScriptLanguage.md)