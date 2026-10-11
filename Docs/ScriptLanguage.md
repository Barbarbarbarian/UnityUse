# UCMD 脚本语言

> **指针页**：语言内容以章节文件为单一源（`Docs/Embedded/script_ref/`，同一份文件编译进 CLI/MCP/DSH 二进制并由 `script_ref(section)` 工具服务；技能包发布时整目录拷入 `references/script_ref/`）。本页只做导航，不含内容——改语法文档请改章节文件。

| 章节 | 内容 | 文件 |
|---|---|---|
| 概览 | 设计理念速览 + 章节索引（机械生成） | [overview.md](Embedded/script_ref/overview.md) |
| 基础语法 | 声明/运算符/字符串/数组/常用操作 | [basic.md](Embedded/script_ref/basic.md) |
| 类型系统 | 命名空间/类型访问范围/程序集边界 | [types.md](Embedded/script_ref/types.md) |
| 控制流与示例 | 完整示例脚本 | [control.md](Embedded/script_ref/control.md) |
| 内置功能 | 内置变量/函数/PropUtils/DebugUtils | [builtin.md](Embedded/script_ref/builtin.md) |
| 安全与限制 | 安全模型/执行限制/语言限制定界表 | [safety.md](Embedded/script_ref/safety.md) |
| Addon 格式 | 元数据/参数定义/编程调用 | [addon.md](Embedded/script_ref/addon.md) |

相关：[C# 兼容性差异](CSharpCompatibility.md) ｜ [语法指针页（ANTLR 文法）](ScriptGrammar.md) ｜ [已知坑](KnownGotchas.md)
