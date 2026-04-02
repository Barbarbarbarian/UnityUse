# UCMD JetBrains 语法高亮

为 JetBrains IDE（Rider、IntelliJ 等）提供 `.ucmd` 文件的语法高亮支持，基于 TextMate Bundles 机制。

## 安装

1. 打开 IDE 设置：**Settings → Editor → TextMate Bundles**
2. 点击 **+ Add** 按钮
3. 选择 `UCMD.tmbundle` 目录
4. 点击 **OK** 保存

安装后，打开任意 `.ucmd` 文件即可看到语法高亮。颜色方案复用 IDE 的 C# 配色，无需额外配置。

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
