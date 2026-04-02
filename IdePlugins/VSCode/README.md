# UCMD VSCode 语法高亮

为 VSCode 提供 `.ucmd` 文件的语法高亮支持。

## 安装

### 方式一：符号链接（开发时推荐）

将扩展目录链接到 VSCode 扩展目录，修改后无需重新安装：

```powershell
# Windows
New-Item -ItemType SymbolicLink -Path "$env:USERPROFILE\.vscode\extensions\nova-unity-mcp.ucmd-syntax-0.1.0" -Target "IdePlugins\VSCode\ucmd-syntax"
```

### 方式二：复制目录

直接将 `ucmd-syntax` 文件夹复制到 VSCode 扩展目录：

```powershell
# Windows
Copy-Item -Recurse "IdePlugins\VSCode\ucmd-syntax" "$env:USERPROFILE\.vscode\extensions\nova-unity-mcp.ucmd-syntax-0.1.0"
```

安装后重启 VSCode，打开任意 `.ucmd` 文件即可看到语法高亮。颜色方案复用 VSCode 的 C# 配色，无需额外配置。

## 功能

- 语法高亮（关键字、字符串、注释、数字、Unity 类型等）
- 括号自动补全
- 注释切换（`Ctrl+/` 单行注释，`Shift+Alt+A` 块注释）

## 支持的语法元素

- 关键字：`var`、`if`、`for`、`foreach`、`while`、`new`、`using` 等
- 内置类型：`int`、`float`、`string`、`bool`
- 字符串：普通字符串 `"..."` 和插值字符串 `$"..."`
- 注释：单行 `//`（含 Addon 元数据标签如 `@name`、`@param`）、多行 `/* */`
- 数字字面量：`42`、`3.14f`、`1e10`
- 布尔/null 字面量：`true`、`false`、`null`
- 内置函数：`print`、`log`、`warn`、`error`、`dump` 等
- Unity 类型：`GameObject`、`Transform`、`Vector3` 等
- 内置工具类：`PropUtils`、`DebugUtils`、`EditorUtils`
