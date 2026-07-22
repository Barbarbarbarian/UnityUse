# UCMD 新解析器（ANTLR）有意放松限制清单 — 已完成

状态：**全部完成（2026-07-22）**。差分 harness 最终结果：

```
total=198 accept_both=156 reject_both=34 reject_pos_match=31 reject_pos_mismatch=3 relaxed=8 FAILED=0
```

原则（不变）：**只放松，不收紧**。所有旧解析器合法的脚本，新解析器产出结构完全一致的 AST（156 个正例零差异）；放松仅使以前被拒绝的合理写法变为合法。`corpus/relaxed/` 下 8 个用例为"旧解析器拒绝、新解析器接受"的有意分歧。

## 已实施的放松项（用户确认"全修"）

- [x] **for 表达式初始化 bug**（怪癖 #1）：`for (i = 0; i < 10; i++)` 曾被旧解析器错误拒绝（表达式初始化未消费分号导致头部槽位错位）。语法修复：`forInit` 的表达式分支现在消费自己的分号。语料：`corpus/relaxed/for_expr_init.ucmd`
- [x] **泛型类型参数多参/嵌套**（怪癖 #13）：方法调用、泛型类型引用、`new` 全面复用递归规则 `genericParamArgs`（此前仅参数类型与 cast 支持）。`Foo<A, B>()`、`Foo<List<int>>()`、`new Dictionary<string, List<int>>()`、`Generic<A, B>.Member` 均合法。语料：`corpus/relaxed/generics.ucmd` 等 3 个
- [x] **`as` 支持泛型**（怪癖 #15）：`obj as List<int>`、`obj as Dictionary<string, int>`。语料：`corpus/relaxed/as_generic.ucmd`
- [x] **匿名对象支持冒号**：`new { x: 10 }`（文档示例原写法，旧实现要求 `=`）。`objectProperty` 接受 `EQUAL | COLON`。语料：`corpus/relaxed/anonymous_colon.ucmd`
- [x] **表达式可跨行**：删除 builder 中复刻旧实现的 "Expression cannot span multiple lines" 校验（含三元、方法链、初始化表达式、实参列表）。语料：`corpus/relaxed/multiline_expr.ucmd`、`multiline_init.ucmd`

## 保持不变的旧行为（有意照抄）

- 分号：变量声明/表达式语句**总是**需要分号（仅 `using`/`break`/`continue`/`return` 可省略）。文档此前"EOF/`}` 前可选"的说法错误，已修正
- 函数声明返回类型仅允许单个 token（`void F()`/`int F()`/`MyType F()`），点分隔返回类型仍被拒绝（怪癖 #11）
- 其余 14 项怪癖（节点位置规则、插值段切分、`using A.;` 容忍、数字字面量宽容等）全部按差分结果照抄，见 `ANTLR-MIGRATION-REPORT.md`

## Editor 端验证

`Temp/smoke_relaxed.ucmd` 在运行中的 Editor（2022.3.62f2c1，ANTLR 路径）端到端通过：
`for=3; dict=42; as=hello; anon=10; ternary=big`
