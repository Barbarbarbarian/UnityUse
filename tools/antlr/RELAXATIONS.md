# UCMD 新解析器（ANTLR）有意放松限制清单 — 已完成

> **历史文档（2026-08 更新）**：旧手写解析器已删除，本文记录的是迁移期间（2026-07）
> ANTLR 相对 legacy 的有意放松，作为行为演进的存档。`corpus/relaxed/` 下的用例如今
> 与普通正例无差别（legacy 已不存在，无所谓"分歧"）；差分 harness 的 corpus 模式
> 已由 `--dump-corpus` 前后 diff 仪式取代（见 AGENTS.md 语法工作流）。

状态：**全部完成（2026-07-23）**。差分 harness 最终结果：

```
total=201 accept_both=156 reject_both=35 reject_pos_match=32 reject_pos_mismatch=3 relaxed=10 FAILED=0
```

原则（不变）：**只放松，不收紧**。所有旧解析器合法的脚本，新解析器产出结构完全一致的 AST（156 个正例零差异）；放松仅使以前被拒绝的合理写法变为合法。`corpus/relaxed/` 下 10 个用例为"旧解析器拒绝、新解析器接受"的有意分歧。

## 已实施的放松项（2026-07-22，用户确认"全修"）

- [x] **for 表达式初始化 bug**（怪癖 #1）：`for (i = 0; i < 10; i++)` 曾被旧解析器错误拒绝（表达式初始化未消费分号导致头部槽位错位）。语法修复：`forInit` 的表达式分支现在消费自己的分号。语料：`corpus/relaxed/for_expr_init.ucmd`
- [x] **泛型类型参数多参/嵌套**（怪癖 #13）：方法调用、泛型类型引用、`new` 全面复用递归规则 `genericParamArgs`（此前仅参数类型与 cast 支持）。`Foo<A, B>()`、`Foo<List<int>>()`、`new Dictionary<string, List<int>>()`、`Generic<A, B>.Member` 均合法。语料：`corpus/relaxed/generics.ucmd` 等 3 个
- [x] **`as` 支持泛型**（怪癖 #15）：`obj as List<int>`、`obj as Dictionary<string, int>`。语料：`corpus/relaxed/as_generic.ucmd`
- [x] **匿名对象支持冒号**：`new { x: 10 }`（文档示例原写法，旧实现要求 `=`）。`objectProperty` 接受 `EQUAL | COLON`。语料：`corpus/relaxed/anonymous_colon.ucmd`
- [x] **表达式可跨行**：删除 builder 中复刻旧实现的 "Expression cannot span multiple lines" 校验（含三元、方法链、初始化表达式、实参列表）。语料：`corpus/relaxed/multiline_expr.ucmd`、`multiline_init.ucmd`

## 已实施的放松项（2026-07-23，agent 反馈驱动）

- [x] **char 字面量**：`'x'`、`'\n'`、`','` 等。旧词法器将 `'` 视为 Unknown token 直接拒绝，导致 `"a,b".Split(',')` 这类最基础的调用报错。新增 `CHAR` token 与 `charLiteral` 解析，AST 为 `LiteralExpression`（`LiteralType.Char` 新枚举值）。配套修复：实例方法重载选择此前不支持可选参数填充与 `params` 打包（`Split(char, StringSplitOptions = None)` 永远轮不到、params 数组重载直接 InvalidCast），现在按 C# 规则优先非 params 重载并正确打包尾部实参。语料：`corpus/relaxed/char_literal.ucmd`；反例：`corpus/negative/char_unterminated.ucmd`
- [x] **插值格式说明符与对齐**：`$"{x:F2}"`、`$"{x,5}"`、`$"{x,-5:0.00}"`。旧解析器拒绝洞内的 `:` 和 `,`。语法上 `interpPart` 增加 `interpAlignment`/`interpFormat`，AST 构建时脱糖为 `string.Format("{0[,align][:fmt]}", expr)`——不新增 AST 节点，Executor/SafetyChecker 零改动。语料：`corpus/relaxed/interp_format.ucmd`

## 保持不变的旧行为（有意照抄）

- 分号：变量声明/表达式语句**总是**需要分号（仅 `using`/`break`/`continue`/`return` 可省略）。文档此前"EOF/`}` 前可选"的说法错误，已修正
- 函数声明返回类型仅允许单个 token（`void F()`/`int F()`/`MyType F()`），点分隔返回类型仍被拒绝（怪癖 #11）
- 插值文本的转义仍只处理 `\"`（`\n` 等保持字面两个字符）；`{{` 转义为 `{`，但单个 `}` 就是字面量（无 `}}` 转义）——与 C# 有差异，改变它们会影响现有合法脚本的输出，维持现状
- 其余 14 项怪癖（节点位置规则、插值段切分、`using A.;` 容忍、数字字面量宽容等）全部按差分结果照抄，见 `ANTLR-MIGRATION-REPORT.md`

## Editor 端验证

`Temp/smoke_relaxed.ucmd` 在运行中的 Editor（2022.3.62f2c1，ANTLR 路径）端到端通过：
`for=3; dict=42; as=hello; anon=10; ternary=big`

2026-07-23 追加：`"a,b,c".Split(',').Length == 3`、`$"x={x:F2} padded={x,10:F1} hex={255:X2}"` 端到端通过；`ExecutorRelaxedSyntaxTests`（10 个执行测试）纳入包内测试套件。
