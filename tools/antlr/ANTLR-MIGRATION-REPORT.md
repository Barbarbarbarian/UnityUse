# ANTLR4 UCMD Parser — Differential Migration Report

**Scope:** replace the hand-written Lexer+Parser frontend of UCMD
(`UnityUsePackage/Runtime/ScriptExecutor/`) with an ANTLR4-generated parser that
produces the *existing* AST node types. All work lives under `tools/`; nothing
under `UnityUsePackage/` was modified.

## Final results (acceptance run)

```
total=195 accept_both=156 reject_both=39 reject_pos_match=36 reject_pos_mismatch=3 FAILED=0
```

- **195 corpus inputs**, parsed by both the legacy parser and ANTLR+AstBuilder.
- **Accept/reject parity: 195/195 (100%).** Zero parity failures.
- **156 accepted inputs: 100% structural AST identity** — reflection-based
  canonical comparison over every public property/field of every node,
  including `Line`/`Column` on all nodes, `List<object>` interpolation
  segments, and `(Key, Value)` tuples of object-literal properties. Zero diffs.
- **39 rejected inputs: 36/39 first-error line/column match.** The 3 remaining
  are documented divergences below.
- `dotnet build` clean (0 errors).

Corpus composition (`tools/UcmdHarness/corpus/`):

| dir | count | source |
|---|---|---|
| `addons/` | 7 | all `UnityUsePackage/Addons/*.ucmd` |
| `parser-tests/` | 72 | script literals extracted from `ParserTests.cs` (61) and `ExecutorFunctionTests.cs` (11) via `--extract` |
| `scripts/` | 18 | `Test/UcmdScripts/*.ucmd` + `Runtime/Test/*.ucmd` (incl. `test_errors.ucmd` multi-error file) |
| `negative/` | 40 | quirk-pinning probes (for-init bug, bare `{}`, missing `;`, `??=`, interp cases, …) |
| `edge/` | 67 | hand-written positives/negatives: nested & multi-line interpolation, `{{` escapes, casts, generics, ternary chains, CRLF, tabs, Unicode identifiers, unterminated string/comment/interp, single `&`/`|`/`$`, do-while/switch/lambda/class rejects; **degraded try-catch (2026-08)**: positives e30–e38 (was n20_try, flipped reject→accept by design) + rejects n22 (`try{}` without catch/finally) / n23 (`catch ()`) |

## Deliverables

- `tools/antlr/UcmdLexer.g4`, `tools/antlr/UcmdParser.g4` — the grammar (split, see below).
- `tools/UcmdHarness/Gen/` — ANTLR 4.13.2 generated C# (`UcmdLexer.cs`, `UcmdParser.cs`, visitor) via the repo-pinned JDK + jar command from the brief.
- `tools/UcmdHarness/AntlrAstBuilder.cs` — parse-tree → existing-AST visitor.
- `tools/UcmdHarness/AntlrDriver.cs` — lexer/parser plumbing, error collection, legacy-position error strategy.
- `tools/UcmdHarness/Program.cs` — differential comparator (`RunDiff`), `--dump` / `--dump-antlr`, `--extract` corpus extractor.
- `tools/UcmdHarness/AstSerializer.cs` — reflection-based canonical AST comparer with first-difference paths (e.g. `$.Statements[0].Parameters[1].TypeName`).
- `tools/UcmdHarness/corpus/` — 195 corpus files (+ `probes/` scratch dir used during development).

## Grammar design decisions

**Split lexer/parser grammars.** Lexer modes are only allowed in lexer
grammars, and string interpolation needs a mode → `UcmdLexer.g4` +
`UcmdParser.g4` with `options { tokenVocab = UcmdLexer; }`.

**Precedence: layered rules, not left-recursion.** The expression grammar is a
rule-per-level hierarchy (assignment → ternary → `??` → `||` → `&&` → `as` →
equality → comparison → additive → multiplicative → unary → postfix → primary)
that mirrors the legacy recursive-descent structure exactly. This guarantees
identical trees including the tricky bits: right-associative `=` and `?:`,
a *full* expression (assignment-level) in the ternary middle branch, and `as`
binding tighter than `&&` but looser than `==`.

**Cast vs. parens.** `castExpression` is listed before `postfixExpression` in
`unaryExpression`; ALL(*) resolves `(a + b) * c` to parens and `(int)x` to cast,
and picks cast on genuine ambiguity (`(a)(b)`), exactly like the legacy
try-cast-first/backtrack strategy. Cast type names support nested generics
(`(Dictionary<string, List<int>>)x`) — method-call type args and `new` type
args are single non-nested dotted names, matching the legacy.

**String interpolation (the hard part).** `$"` pushes `InterpMode`; in default
mode every `{` self-pushes `DEFAULT_MODE` and every `}` pops (depth-guarded in
`@lexer::members`, so a stray `}` is a syntax error instead of a mode-stack
underflow exception). Tokens mirror the legacy sub-lexer stream:
`INTERP_TEXT` runs, `INTERP_ESC_LBRACE` for `{{` (a *separate* token because
the legacy lexer flushes the pending text segment at every `{`), hole
`{` → `LBRACE` + push, closing `"` → `INTERP_END`. The builder reproduces the
legacy segment list exactly — including empty segments (`$"{1}"` →
`["", 1, ""]`), dropped empty holes (`$"a{}b"` → `["a","b"]`), single-segment
simplification to `LiteralExpression`, and the sub-lexer coordinate system:
hole expression positions are remapped to
`line = interpStartLine + (line − holeStartLine)`,
`column = column within the trimmed hole text`. An
`INTERP_END → INTERP_START` map restores the legacy invariant that *every*
token of an interpolated string carries the `$` position (needed for
right-operand-end node positions and the multi-line check).

**Semicolons follow the code, not the docs.** `;` is mandatory for var
declarations and expression statements everywhere (legacy
`ConsumeSemicolonOrError` always throws); only `using`, `break`, `continue`,
`return` allow omission. `using A.;` with a trailing dot is accepted (legacy
silently consumes it).

**Legacy lookahead heuristics became predicates** (`@parser::members`, used by
ALL(*) during prediction): `IsFunctionDeclarationAhead` (3-token func-decl
pattern), `IsExplicitTypeDeclarationAhead` (incl. the newline+statement-keyword
boundary rule), `IsNonDottedTypeKeywordAhead` (type keyword commits to var decl
unless followed by `.`), `IsForVarKeywordAhead` (var/int/float commit in
for-headers), `IsObjectLiteralAhead` (statement-level `{` heuristic),
`IsReturnBoundaryAhead` (bare `return` only before `;`/`}`/EOF),
`GenericTypeRefFollows` (`Type<T>` only when `>` is followed by `.`/`?.`/`[` —
so `a < b > c` stays a comparison chain).

**Builder-side legacy validations** (grammar accepts, builder reports, same
message + position): the "Expression cannot span multiple lines" initializer
check (with the `new[] {`/`new {`/`new T[] {` allow-list), "Array creation
must have either a size expression or an initializer", and number-literal
conversion failures (`1e`, overflows) reported at the token *after* the number
with the raw .NET exception message.

**Unknown characters** (`&`, `|`, lone `$`) produce an `UNKNOWN` token like the
legacy lexer, so failure happens in the parser with legacy-like positions.
Unterminated plain strings lex tolerantly (missing closing quote) and fail on
the missing `;`, like legacy; unterminated block comments run to EOF.

## Error handling / multi-error collection

- A collecting `IAntlrErrorListener` on both lexer and parser; **any** lexer
  error, syntax error (including recovery events) or builder error = parse
  failure. This is what guarantees accept/reject parity.
- Multi-error collection is preserved via ANTLR's built-in recovery (the
  `test_errors.ucmd` file with 6 planted errors yields 6 errors from both
  parsers). Recovery *paths* differ from legacy `Synchronize()`, so only the
  **first** error's line/column is compared (36/39 match).
- A custom `DefaultErrorStrategy` reproduces legacy error positions:
  - single-token expectations (`;`, `)`, …) → end of the previous token
    (legacy `prev.Column + prev.Value.Length`);
  - `(`/IDENTIFIER expectations (legacy `Expect()` helper) and
    "Unexpected token"-style failures (expression-start expected sets) → the
    offending token;
  - no-viable-alternative → end of the token preceding the dead-end token;
  - `LegacyValueLength` replicates the legacy lexer quirk that
    operator/punctuation tokens carry *empty* values and string token values
    exclude quotes — both affect legacy column math.

### Documented error-position divergences (3/39)

1. `n03` — unterminated interpolated string: the legacy lexer *fabricates*
   tokens (sub-lexes the unterminated hole, emits markers) and errors at the
   `$` position; ANTLR correctly reports EOF inside the hole.
2. `n19` — `class Foo { }`: legacy parses `class` as an expression statement
   and errors at end of `class`; ANTLR's statement prediction dies one token
   later (`{`) because every alternative fails downstream (ALL(*) reports
   no-viable-alternative rather than committing to the least-bad alternative).
3. `n24` — `return return;`: legacy reports "Unexpected token: Return" at the
   second `return` (Peek semantics); ANTLR reports no-viable at the statement
   start.

## Legacy parser quirks found (all verified empirically, all replicated unless noted)

1. **`for (i = 0; i < 10; i++)` is a parse error.** An expression for-initializer
   does not consume the first `;`, so the header shifts one slot (condition
   becomes null, the condition text is parsed as iterator, `;` then triggers
   "Expected ')' after for clauses"). Only `var`/`int`/`float` initializers
   work. Also: the second header `;` is optional (`Match` result ignored).
2. **`a = b;` never produces an `Assignment` statement node** — `=` is always
   consumed inside the expression parser (`ExpressionStatement` wrapping
   `AssignmentExpression`). The `Assignment` statement node is compound-only
   (`+= -= *= /= %= ??=`). The desugared compound `BinaryExpression` gets the
   *target's* position, unlike normal binary ops (right-operand-end).
3. **Bare `{ }` at statement level is rejected.** The `IsObjectLiteralStart`
   heuristic classifies `{}`, `{ "k":`, `{ k:` as object literals, but object
   literals can't be parsed there at all → "Unexpected token: LeftBrace".
   `{ 1; }` is a valid block; control-flow bodies skip the heuristic.
4. **Semicolons are *not* optional at EOF or before `}`** for var/expr
   statements (docs claim otherwise). Only `using`/`break`/`continue`/`return`
   omit them.
5. **`return` parses a value whenever the next token isn't `;`/`}`/EOF** —
   `return return;` is an error; `return \n foo;` returns `foo`.
6. **Operator/punctuation tokens carry empty `Value`s**; string token values
   exclude quotes. Legacy error columns ("prev.Column + prev.Value.Length")
   inherit this.
7. **Node positions are asymmetric**: binary/unary/ternary/`as` nodes get the
   *last token of the right operand*; member access/calls/indexers get the
   *target's start*; a parenthesized node copies the inner node's (possibly
   right-end) position; cast gets the `(`.
8. **Interpolation**: all tokens carry the `$` position; hole sub-tokens get
   sub-lexer coordinates (columns relative to the trimmed hole text, *not*
   source-relative). `{{` splits text segments. Only `\"` is unescaped in
   interpolation text (`\t` stays two chars). A single `}` is literal text (no
   `}}` escape). Empty/whitespace-only holes are dropped; comment-only holes
   error. Unterminated interpolation is lexed tolerantly, then errors.
9. **`using A.;` accepted** (trailing dot silently consumed).
10. **Type keywords at statement level commit to var declaration** unless
    followed by `.` (`int + 1;` errors; `int.Parse(x);` works). Yet
    `var x = int;` is fine — `int` is a valid expression primary.
11. **Function declarations need an exact 3-token pattern** (`void F(`,
    `int F(`, `Type F(`); dotted return types are rejected. `void` is accepted
    as a *parameter* type annotation (`IsTypeKeyword` includes `Void`).
12. **`new GameObject` without `()` is valid.** `new T[]` with neither size nor
    initializer is an error. `new T[] { … }` drops the element type
    (`ArrayLiteralExpression` "for backward compatibility").
13. **Generic type args in method calls / type references: single dotted type
    only** — `Foo<A, B>()` and nested `Foo<List<int>>()` are parse errors;
    casts and function parameter types *do* support nesting/multi-args.
14. **Number lexer is tolerant**: `1e`, `1e+`, `1else` lex as numbers and fail
    at literal conversion. `1f` → `float 1`, `007` → `int 7`.
15. **`obj as List<int>` errors**: `as` binds looser than `<`, so parsing stops
    after `obj as List`.
16. **for-headers commit on `var`/`int`/`float`**: `for (int.Parse(x); …)` is
    rejected even though it would be a valid expression.

## Docs vs. implementation discrepancies (ScriptGrammar.md / ScriptLanguage.md / AGENTS.md)

- **Docs show `for (i = 0; i < count; i++)` as a supported example — it is
  rejected by the implementation** (quirk 1). The EBNF's
  `AssignmentOrExpression` initializer clause does not reflect the
  semicolon-consumption asymmetry.
- **AGENTS.md / docs: "expression statements require `;` except at EOF or
  before `}`"** — the implementation always requires it (quirk 4).
- **Docs EBNF `GenericArguments ::= "<" DottedTypeName {"," DottedTypeName}* ">"`
  and the `Dictionary<string,int>.Comparer` example** — multi-arg generic type
  arguments are actually rejected in method calls and type references
  (quirk 13); `new` supports multi-arg but no nesting; only casts/params match
  the documented generality.
- **Docs anonymous-object example `new { "x": 10, "y": 20 }` uses `:`** — the
  implementation requires `=` ("Expected '=' after property name"); `:` is
  rejected everywhere.
- **Docs EBNF `ReturnType ::= … | TypeName` with dotted `TypeName`** — the
  implementation takes exactly one token as the return type.
- **Docs: interpolated strings "support `{{` and `}}` escapes"** — `}}` is not
  special (a single `}` is already literal); `{{` works but splits text
  segments (quirk 8).
- Docs precedence table (`as` between `&&` and `==`, `??` above `||`, ternary
  right-assoc) — **verified correct** against the implementation.

## Notes for the next milestone

- Grammar has no lambdas (`=>` does not lex), no `do`/`switch`/`class`/`try` —
  matching current UCMD; all verified as rejects in the corpus.
- The generated parser + `Antlr4.Runtime.Standard` are harness-side only; the
  spike already proved ANTLR 4.13 runs inside the Unity Editor. IL2CPP player
  validation is still pending (tracked in the milestone todo list).
- Regeneration command (HISTORICAL — 2026-10-16: the harness no longer keeps a
  local `Gen/`; regenerate straight into the package with the single live
  command at the bottom of this file. Any Java 11+ works — Temurin JDK 21 is
  installed at `C:\Program Files\Eclipse Adoptium\jdk-21.0.11.10-hotspot\bin\java.exe`,
  Unity's bundled OpenJDK 11 is a fallback):
  ```
  java -jar tools/antlr/antlr-4.13.2-complete.jar -Dlanguage=CSharp \
    -package UcmdHarness.Antlr.Gen -visitor -o tools/UcmdHarness/Gen \
    tools/antlr/UcmdLexer.g4 tools/antlr/UcmdParser.g4
  ```
- Run the differential: `cd tools/UcmdHarness && dotnet run -- corpus`.

---

# Phase 2 — Intentional relaxations (2026-07-22)

Five user-approved relaxations were applied on top of the parity baseline; the
differential harness gained a `relaxed` classification (files under
`corpus/relaxed/` may be legacy-reject/antlr-accept). Final run:

```
total=198 accept_both=156 reject_both=34 reject_pos_match=31 reject_pos_mismatch=3 relaxed=8 FAILED=0
```

| # | Relaxation | Change |
|---|---|---|
| 1 | `for (i = 0; ...)` expression initializer (legacy quirk 1 bug) | `forInit` expression alternative consumes its own `SEMI` |
| 2 | Multi-arg/nested generic type args in calls, type refs, `new` (quirk 13) | unified on recursive `genericParamArgs` rule; builder renders legacy string format via `BuildGenericParamArg` |
| 3 | `as` with generic types (quirk 15) | `asTypeName` accepts `genericParamArgs?` |
| 4 | Anonymous object `:` separator | `objectProperty : (IDENTIFIER \| STRING) (EQUAL \| COLON) expression` |
| 5 | Multi-line expressions (ternary, method chains, initializers) | `CheckMultilineInitializer` builder validation removed |

Three pre-existing corpus cases that pinned the old restrictions moved to
`corpus/relaxed/` (`n12_generic_twoargs`, `as_generic`, `generic_two_args`,
`multiline_init`).

# Unity integration (2026-07-22)

- Generated parser committed to `UnityUsePackage/Runtime/ScriptExecutor/Antlr/Gen/`
  (namespace `UnityUse.ScriptExecutor.Antlr.Gen`); `AntlrDriver.cs` (public) and
  `AntlrAstBuilder.cs` copied alongside; ANTLR runtime at
  `UnityUsePackage/Runtime/Plugins/Antlr/Antlr4.Runtime.Standard.dll`.
- Switch: `ScriptRunner.ParserImplementation` (`Legacy` | `Antlr`) — Editor
  defaults to `Antlr`, Player defaults to `Legacy` pending IL2CPP validation.
  Honored by both `ScriptRunner.ExecuteInternal` (Runtime) and
  `ScriptCommands.ExecuteScript` (Editor MCP path).
- Editor smoke tests passed on Unity 2022.3.62f2c1: full-feature script, addon
  (`create_game_object.ucmd` with `@param` injection), parse-error reporting,
  and all five relaxations end-to-end.

Regeneration — THE single live command (2026-10-16: the package is the only
target; the harness compiles the package's `Antlr/` sources directly via its
csproj Includes, so there are no copies to sync — a harness build validates
the shipped code):

```
java -jar tools/antlr/antlr-4.13.2-complete.jar -Dlanguage=CSharp \
  -package UnityUse.ScriptExecutor.Antlr.Gen -visitor \
  -o UnityUsePackage/Runtime/ScriptExecutor/Antlr/Gen \
  tools/antlr/UcmdLexer.g4 tools/antlr/UcmdParser.g4
```

(after regenerating, or after editing `AntlrAstBuilder.cs`/`AntlrDriver.cs`
(which live only in the package), build the harness to validate —
`cd tools/UcmdHarness && dotnet build` — and force-reimport in the Editor;
junctioned package changes may not be picked up by a plain
`AssetDatabase.Refresh`.)

Still pending: IL2CPP player validation (Player defaults to Legacy until then).

## 2026-08 更新：legacy 前端已删除

上文的 "Player defaults to Legacy" 等表述已过时（IL2CPP 验证早已通过）。2026-08 起
ANTLR 是唯一前端，旧手写 lexer/parser（`Lexer.cs`/`Token.cs`/`Parser.cs`/`Parser/`）
连同 `ScriptRunner.ParserImplementation` 回退开关、`LexerTests`/`ParserTests` 与
TestHelper 的差分断言一并移除。理由：legacy 自身带 bug（本文"relaxations"一节记录
的就是它们），作为差分参照系会锚定错误行为；行为回归改由 Executor 测试套件约束，
解析回归改由本 harness 的 `--dump-corpus` 前后 diff 仪式兜底（见 AGENTS.md）。

保留物：`TokenType.cs`（AST 的算符表示，非 legacy 遗物）；`corpus/`（dump 仪式的
输入集）；本文与 `RELAXATIONS.md`（历史存档）。

## 2026-08 更新：try-catch 降级支持（解析接受、语义降级）

为减少 LLM 会话内"解析失败 → 改写 → 重跑"的往返，`tryStatement`/`throwStatement`
加入语法（`TRY`/`CATCH`/`FINALLY`/`THROW` 关键字）：**只解析、不捕捉**。
AstBuilder（harness 与包内两份）把 try 语句映射为其 try 块（普通 BlockStatement），
catch/finally 子句与 throw 语句丢弃；包内副本对每处降级打
`Debug.LogWarning`（harness 副本无 UnityEngine，保持无日志）。

设计约束（详见 `UcmdParser.g4` 注释与 CSharpCompatibility.md 第 15 节）：

- 与 C# 一致要求至少一个 catch 或 finally（`try{}` 仍拒绝，corpus n22）
- `catch ()` 空括号仍拒绝（n23）；`catch {}` / `catch (T)` / `catch (T ex)` /
  多 catch / 嵌套 / `finally` 均接受（e30–e38）
- 裸 `throw;` 与 `throw expr;` 均接受并丢弃（`throw` 的表达式不求值）
- 执行器、SafetyChecker、SteppableExecutor、T4/AST 零改动（无新 AST 节点）；
  `try { break; }` 等控制流经普通块语义自然正确

dump-diff：唯一翻转为 n20_try → e30_try（改名，reject→accept，按设计）；
其余既有 corpus 零变化。`LlmHintChecker` 的 TRY_CATCH 提示规则移除。
