# Behavior differences from C#

UCMD is highly syntax-compatible with Unity C#; this page only lists **places that currently behave differently from C#** — behavior consistent with C# (including features that were once unsupported and are now aligned) is no longer recorded; for the capability quick reference see [overview.md](overview.md).

Error-shape hint: unregistered C# keywords (`await`, `lock`, `delegate`, etc.) are treated as ordinary identifiers by the lexer, so errors look like `Unexpected token: {X}` or `Variable 'x' is not declared` rather than "feature not supported".

Security blocking (reflection writes, arbitrary `Invoke`, the file system, the member blocklist) also deviates from C# behavior; it is consolidated in [safety.md](safety.md).

## Not supported (C# supports, UCMD rejects)

| Syntax | Behavior | Alternative |
|------|------|------|
| `await` / `lock` | Treated as variable names (`Variable 'lock' is not declared`) | UCMD executes synchronously on a single thread; no async/locking needed |
| Named arguments `Foo(arg: 1)` | `Unexpected token: ':'` (rejection semantics frozen at 1.0; a later version may still add them as a purely additive feature — no valid 1.0 script changes meaning, per the NU-68 replacement policy). A `NAMED_ARGUMENTS` llm_hint fires on this parse failure | Pass arguments positionally |
| Rectangular arrays `int[,]`, `new int[3,4]` | Not supported — the `MULTIDIM_ARRAY` hint fires and points to the alternatives (frozen at 1.0) | Use jagged `int[][]` (`new int[n][]` + per-row `new int[m]`) or `List<List<T>>` |
| Nested-brace jagged initializers `new int[][] { {1,2} }` / `int[][] g = { {1}, {2} };` | Not supported (parse error — flat initializers cannot express nested rows; frozen at 1.0) | Use the sized form `new int[n][]` with per-row assignment, or `List<List<T>>` |
| `default` literal (paren-less form) | Not supported (`default(T)` works) | `default(T)` |
| delegate / event declarations | Treated as variable names | Custom delegates/events not supported |
| `yield` | Treated as a variable name | Collect results into a `List` and return it |
| unsafe / pointers | Treated as variable names (unsafe blocks/pointer syntax not supported; the pointer surface has separate security blocking) | — |
| `goto case` | Not supported | if-else chain / `return` per section (switch expressions are supported, see below) |
| Switch-expression arm-order semantics | **Supported** (C# 8, 2026-10): the first matching arm in arm order is evaluated; constant/null (UnityEquals, cross-type same as `==`), type + binding + when guard, discard `_` (a textual predicate; `_` in other positions remains an identifier); no match errors and suggests a discard fallback arm (the runtime equivalent of C#'s SwitchExpressionException) | Constant patterns must be compile-time constants; non-exhaustiveness is a compiler warning |
| Class definitions | Not supported | Top-level functions + built-in/resolved types |
| `out` / `ref` arguments | Not supported (an `OUT_REF_PARAM` llm_hint points at the alternatives) | Bring results back via return values (multiple results via arrays/anonymous objects) |
| Bare dotted type argument on static methods `FindObjectOfType(X)` | Bare type-name arguments are unwrapped from TypeReference only by the built-in wrapper functions (`GetComponent`/`AddComponent`); native static methods do not unwrap | `X<T>()` (dotted arguments included) or `X(typeof(T))` |

## Behavioral differences (syntax exists, semantics differ)

| Topic | UCMD | C# |
|------|------|-----|
| When variable type constraints are checked | var and explicit annotations follow the same rule: var binds to the runtime type of its initializer (`var x = 5` binds Int32), explicit annotations bind to the annotation; assigning an incompatible value fails **when execution reaches that statement** (statements before it have already taken effect — the error only aborts subsequent execution). Note that initializers null at runtime (`var go = GameObject.Find(x)` missing the target) likewise do not bind — under the most common Unity idiom the strictness is exactly absent | Whole program rejected at compile time (CS0029/CS0266) |
| `var x = null` | Allowed and unbound, stays unconstrained (any type can be assigned later) — deliberate leniency for when the runtime has no type to bind (a literal null follows the same rule as the runtime null in the previous row) | Compile error CS0828 (no type to infer) |
| Declaration pattern `obj is T x` | **Supported** (2026-10), **always binds**: on hit binds the value, on miss binds null (typed T) — the interpreter has no definite-assignment analysis, so the negate-and-early-return idiom (`if (!(o is T x)) return; x...`) works directly; misusing the variable in the miss branch yields a clean typed-null NRE rather than a compile error; bound variables are subject to assignment checks as type T (var bindings follow the same rule) | Compile-time definite-assignment analysis: referencing the pattern variable in the miss branch is a compile error |
| Switch type pattern `case T x (when <condition>)` | **Supported** (2026-10): type tests in section order; on hit, binds and then evaluates the when guard (bound variables usable inside the guard); a false guard keeps scanning later labels; binding happens only on a hit (in the switch's enclosing scope); `case null:` uses the existing non-constant case mechanism | Cases must be compile-time constants (C# 7 type patterns are equally supported on the C# side); pattern-variable scope is limited to the section |
| Access/static modifiers on declarations | `public`/`private`/`protected`/`internal`/`static` (combinable) are **parsed and discarded** at function and typed-declaration sites — they run; omitting them is recommended (top-level functions are global anyway and there is no class model, so discarding loses no semantics); `async`/`virtual`/`override`/`abstract`/`partial`/`unsafe` are not absorbed and produce the usual parse error | Modifiers carry visibility/static semantics (and C# top-level statements disallow modifiers) |
| Cross-type `==` | Statically incomparable type pairs (`5 == "hello"`, `"a" == 1`) are legal and return False without an error; enums and integers compare by value (`mode == 1`). Switch case comparison uses the same `==` semantics (string/enum/numeric cross-type comparisons work) | Compile error CS0019 |
| Nested functions | Register as global functions once the outer function has executed (registration timing depends on the outer call); functions never capture the caller's locals — data comes in via parameters and results go out via return values | Local functions capture outer locals within scope |
| Lambda delegate conversion | Only Func/Action (up to 16 parameters)/Predicate/Comparison/Converter; event delegates (UnityAction etc.) and other custom delegate types error; closures do not escape the script lifetime (calling after the script ends gives a clean error) | Any delegate type; closures live indefinitely |
| LINQ result elements | `Select`/`OrderBy` result elements are object (strongly-typed aggregations like `Sum()` materialize first, then convert); `Cast<T>()` needs an explicit type argument; sequences are lazy — call `.ToList()` before returning one (a sequence still backed by a script lambda cannot be enumerated after the script ends). Generic **instance** methods take no type inference: write the type argument explicitly (`list.ConvertAll<string>(p => ...)`; the bare call errors with the signature to fill) | Strong type inference |
| `catch (T)` matching | Additionally matches along the wrapped exception's InnerException chain (`catch (InvalidOperationException)` catches the inner exception thrown by a reflection call) | Matches only the exception's own runtime type |
| Side effects of caught exceptions | Every caught exception writes one `exception caught` log (visible in get_logs) + an EXCEPTION_CAUGHT hint | None |
| Switch case expressions | Non-constant allowed (evaluated and compared in section order); the final section may exit implicitly (non-final sections must terminate explicitly, matching C#) | Cases must be compile-time constants; all sections must terminate explicitly |
| Bitwise ops and enums | `enum \| integer` needs no explicit cast; enums in shifts participate by their underlying value and the result is an integer | Explicit cast required |
| Enum arguments and enum assignment | Accepts an `int` index or a `string` name directly (`shadowCastingMode = 2` / `= "On"`) | Explicit conversion required (`(ShadowCastingMode)2` / `Enum.Parse`) |
| Switch section scope | Each section independent (the same variable name may be re-declared in different sections) | The whole switch shares one scope |
| Property/field assignment on Unity objects | Serialized fields go through `SerializedObject` (same channel as the Inspector, Undo supported); writes that produce an override on a prefab instance log one Console line | Direct memory write (Undo requires explicit `Undo.RecordObject`); reflection writes are separately blocked by the sandbox |
| Unknown/invalid escape sequences | Leniently swallows the backslash (`"\u12G4"` → `u12G4`, no error — Windows paths like `"C:\Users\x"` can be written directly) | Compile error CS1009 |
