# UCMD 脚本语言语法规范

> **本文档已精简（2026-07）。** UCMD 的形式语法曾经以 EBNF 完整记录于此，但
> 手写形式语法与实现并存必然漂移（已实证过 7 处不符）。UCMD 前端迁移到 ANTLR4 后，
> **语法只有一个事实源：`.g4` 语法文件**——它由工具校验、由差分测试语料守护。

## 语法的事实源

| 内容 | 位置 |
|------|------|
| 词法/语法规则（准绳实现） | `tools/antlr/UcmdLexer.g4`、`tools/antlr/UcmdParser.g4` |
| 行为语料（正负例 + 有意放松项） | `tools/UcmdHarness/corpus/`（含 `relaxed/` 有意分歧白名单） |
| 差分迁移报告（旧解析器 16 项怪癖、设计决策） | `tools/antlr/ANTLR-MIGRATION-REPORT.md` |
| 有意放松限制清单 | `tools/antlr/RELAXATIONS.md` |
| 差分验证方式 | `cd tools/UcmdHarness && dotnet run -- corpus`（须 `FAILED=0`） |

用户向的语法教程与语义说明（内置变量/函数、PropUtils、安全与执行限制）见
[脚本语言基础语法](Embedded/script_ref/basic.md)；与 C# 的行为差异见
[CSharpCompatibility.md](CSharpCompatibility.md)。

## 运算符优先级（从低到高）

此表已对实现验证过，保留作为速查。完整表达式语法见 `.g4` 文件中的
`assignmentExpression … primaryExpression` 规则层级。

| 优先级 | 运算符 | 结合性 |
|--------|--------|--------|
| 1 (最低) | `=` (赋值) | 右结合 |
| 2 | `?:` (三元条件) | 右结合 |
| 3 | `??` (null 合并) | 左结合 |
| 4 | `\|\|` | 左结合 |
| 5 | `&&` | 左结合 |
| 6 | `as` | 左结合 |
| 7 | `==` `!=` | 左结合 |
| 8 | `<` `<=` `>` `>=` | 左结合 |
| 9 | `+` `-` | 左结合 |
| 10 | `*` `/` `%` | 左结合 |
| 11 | `!` `-` (前缀一元) `++` `--` (前缀) `(Type)` (类型转换) | 右结合 |
| 12 (最高) | `.` `?.` `[]` `()` `++` `--` (后缀) | 左结合 |

## ANTLR 迁移后的关键行为（2026-07 起）

- ANTLR 是唯一解析前端（2026-08 起旧手写解析器已移除，无切换开关）
- 已修复/放松：`for (i = 0; ...)` 表达式初始化、泛型多参/嵌套、`as` 泛型、
  匿名对象冒号分隔符、表达式可跨行
- **try-catch/throw 降级支持（2026-08 起）**：`tryStatement`/`throwStatement` 规则
  使 `try/catch/finally/throw` 可解析，AstBuilder 构造 `TryStatement`（try 块 + finally 块），
  catch 子句与 throw 丢弃——异常照常终止脚本，但 **finally 在 try 块正常完成、出错或
  控制流穿透时均执行**（主执行器用 C# try/finally 实现）。步进调试器中 try 块整块原子执行。
  详见 `UcmdParser.g4` 注释与 [CSharpCompatibility.md 第 15 节](CSharpCompatibility.md)
- 严格分号（2026-10 起，breaking）：所有简单语句（含 `using`/`break`/`continue`/`return`/`throw`）必须以 `;` 结束；块结构语句由 `{}` 界定豁免；行尾运算符/点/逗号/开括号跨行延续。缺分号由 AntlrDriver 补分号重解析探针定向报错（`Expected ';'`，位置=下一 token）
- 函数声明返回类型仅允许单个 token（`void F()`/`int F()`/`MyType F()`）
- 插值字符串：`{{` 转义为字面量 `{`（会切分文本段）；单个 `}` 即为字面量，无需 `}}`
