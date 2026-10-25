# Script Debugger 脚本调试器

## 概述

Script Debugger 是 Unity Use Package 内置的脚本调试工具，提供可视化界面用于编写、测试和调试 MCP 脚本。

![Script Debugger 界面](ScriptDebugger.png)

## 功能特性

### 1. 脚本编辑

- **语法高亮**：支持 C# 风格脚本的语法着色
- **元数据解析**：自动识别脚本头部的文档注释（@name, @description, @param 等）
- **参数注入**：支持通过 UI 输入脚本参数

### 2. 执行模式

#### 普通执行
点击 **▶ Run** 按钮直接运行脚本，在结果区域显示输出。

#### 单步调试
点击 **▶▶ Debug** 进入调试模式：

- **⏭ Step**：逐行执行脚本
- **⏹ Stop**：终止调试会话
- **当前行高亮**：绿色背景高亮显示正在执行的代码行
- **Variables**：每步执行后自动显示所有变量的当前值

### 3. 变量监视

执行或调试过程中自动显示：

- **User variables**：脚本中定义的变量及其值
- **Built-ins**：预定义的 Unity 对象（gameObject, transform, Selection 等）

## 使用流程

### 编写脚本

```csharp
// @name 测试脚本
// @description 测试算术运算功能
// @category 测试
// @param none

// 基础运算
var a = 1 + 2 * 3;
var b = (1 + 2) * 3;
var c = 10 / 3;
var d = 10.0 / 3;
var e = 10 % 3;

Debug.Log("算术: a=" + a + " b=" + b + " c=" + c + " d=" + d + " e=" + e);
```

### 单步调试

1. 点击 **▶▶ Debug** 开始调试
2. 观察当前行高亮位置
3. 点击 **⏭ Step** 逐行执行
4. 查看每步的 Variables 变化
5. 发现问题可点击 **⏹ Stop** 终止调试

### 查看结果

执行完成后在结果区域查看：
- 执行状态（成功/失败）
- 输出日志
- 变量最终状态
- 创建的对象列表

## 文件操作

### 新建脚本
点击 **New** 创建空白脚本模板。

### 打开脚本
点击 **Open** 浏览并打开 `.ucmd` 格式的脚本文件。

### 保存脚本
点击 **Save** 或 **Run && Save** 将脚本保存到项目目录。

默认保存位置：`<项目根>/UcmdScripts/`（与 Assets 同级；Save As 面板默认落在这里）

## 脚本格式

### 元数据注释

```csharp
// @name 脚本名称
// @description 脚本功能描述
// @category 分类名称
// @param 参数名 : 类型 = "默认值" "参数描述"
```

### 支持的参数类型

| 类型 | 说明 | 示例 |
|------|------|------|
| `string` | 字符串 | `"defaultValue"` |
| `int` | 整数 | `42` |
| `float` | 浮点数 | `3.14` |
| `bool` | 布尔值 | `true` / `false` |

## 调试技巧

### 使用 dump() 查看变量

在脚本中调用 `dump()` 函数可打印所有变量到输出：

```csharp
var a = 1;
var b = 2;
dump();  // 输出所有变量值
```

### 监视特定对象

使用 `Debug.Log()` 输出中间结果：

```csharp
var obj = GameObject.Find("Player");
Debug.Log("找到对象: " + obj.name);
obj.transform.position = Vector3.zero;
```

### 快速测试代码片段

在调试器中快速验证表达式：

```csharp
// 测试 Vector3 运算
var v1 = new Vector3(1, 2, 3);
var v2 = Vector3.up * 10;
var result = v1 + v2;
dump();
```

## 常见问题

### 变量未定义错误
确保在使用变量前已用 `var` 声明：
```csharp
// 错误
x = 10;

// 正确
var x = 10;
```

### 对象查找失败
`GameObject.Find()` 在场景根层级查找，路径分隔符使用 `/`：
```csharp
// 查找根层级物体
var player = GameObject.Find("Player");

// 查找子物体
var child = GameObject.Find("Player/Hand/Weapon");
```

### 单步调试行号偏移
由于 Unity Editor 的 GUI 渲染机制，行高亮可能存在轻微偏移，但不影响实际执行位置。

## 快捷键

目前不支持键盘快捷键，所有操作通过界面按钮完成。

## 相关文档

- [脚本语言章节目录](../../Docs/Embedded/script_ref/overview.md) - 脚本语言完整语法说明（`script_ref` 工具同源）
- [架构设计（含 ScriptExecutor）](../../Docs/ARCHITECTURE.md) - 系统与脚本执行器架构