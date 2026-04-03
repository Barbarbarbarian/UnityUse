# UCMD VSCode 扩展

为 VSCode 提供 `.ucmd` 文件的语法高亮和调试支持。

## 安装

### 方式一：VSIX 安装（推荐）

使用发布包中的 `.vsix` 文件安装：

```powershell
code --install-extension ucmd-syntax-0.2.0.vsix
```

或在 VSCode 中按 `Ctrl+Shift+P`，输入 `Install from VSIX...`，选择 `.vsix` 文件。

安装后重启 VSCode，打开任意 `.ucmd` 文件即可使用。

### 方式二：符号链接（开发时推荐）

将扩展目录链接到 VSCode 扩展目录，修改后无需重新安装：

```powershell
# Windows
New-Item -ItemType SymbolicLink -Path "$env:USERPROFILE\.vscode\extensions\nova-unity-mcp.ucmd-syntax-0.2.0" -Target "IdePlugins\VSCode\ucmd-syntax"
```

## 功能

- 语法高亮（关键字、字符串、注释、数字、Unity 类型等）
- 括号自动补全
- 注释切换（`Ctrl+/` 单行注释，`Shift+Alt+A` 块注释）
- 调试支持：断点、单步执行、变量检查（需 Unity Editor 运行）

## 调试

1. 确保 Unity Editor 正在运行且已安装 UnityUse Package
2. 在 VSCode 中打开 `.ucmd` 文件
3. 设置断点后按 `F5` 启动调试
4. 可在 `launch.json` 中配置 `args` 传递脚本参数：
   ```json
   {
     "type": "ucmd",
     "request": "launch",
     "name": "Debug UCMD Script",
     "program": "${file}",
     "stopOnEntry": true,
     "args": { "name": "Cube", "count": 3 }
   }
   ```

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
