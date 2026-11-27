# UCMD Script Language Crash Course

UCMD is an interpreted, C#-based scripting language: edit and run immediately, no compile or domain-reload wait, runs inside a sandbox. This page is the language crash course — once you have read it you can handle the vast majority of Unity operation tasks; deeper details are in the section index at the end.

## Minimal working loop (create → modify → inspect → destroy)

```csharp
// Create
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);

// Components: get, add, modify via generics
cube.AddComponent<Rigidbody>();
var rb = cube.GetComponent<Rigidbody>();
rb.mass = 10f;

// Find (active objects only! For inactive, use the tool-side find_objects)
var player = GameObject.Find("Player");

// Destroy (takes effect immediately in the Editor and is Undo-able; deferred to end of frame in Play mode)
UnityEngine.Object.Destroy(cube);
```

## Language baseline

- **Type-checking model**: interpreted execution, members resolved by runtime type — var binds to the runtime type of its initializer (after `var x = 5`, `x = "s"` raises an implicit-conversion error), explicit annotations constrain conversion by the annotated type; `var x = null` and initializers that are null at runtime (e.g. a missed `Find`) do not bind and stay dynamic; type errors are **only reported when execution reaches that statement** (statements before it have already taken effect). Assignment-compatibility checks are **same-direction as C# but narrower** (numeric widening only to long/float/double; C#-legal widenings such as `byte→int` are rejected; for null-binding rules see the csharp_diff behavior-difference table)
- **Statements strictly end with `;`** (including `using`/`break`/`continue`/`return`/`throw`); block statements are delimited by `{}`; a missing semicolon reports `Expected ';'`. **Statements may span lines** (a line break is plain whitespace): break after an operator/dot/comma/open bracket, or start the next line with the operator — both C# styles parse
- **String literals**: a regular string `"..."` cannot contain a raw line break — the quote must close on the same line (an unterminated string reports `Unterminated string literal` at the opening quote plus an `UNTERMINATED_STRING` hint; this is the usual cause of a "multi-line statement" parse error — the statement is fine, the string is not). Write `\n` for a line break, or use a verbatim string `@"..."` (no escape processing, `""` for one quote, may span lines — the natural form for Windows paths like `@"C:\Assets"`) or an interpolated string `$"..."` (may span lines)
- **Declarations**: `var` is the default recommendation (type binds from the initializer value, same semantics as C# var); primitives (`int i;`), short names resolved via using (`Button b;`), **pure dotted names** (`TMPro.TMP_Text t;`, binds null when there is no initializer), generics (`List<int> l;`, `System.Collections.Generic.List<int> l;`) and array forms can all be explicit; dotted names also work in argument/expression position (`GetComponent(TMPro.TMP_Text)`)
- **Default imports**: `UnityEngine`, `System`, `System.Collections.Generic` (bare `List<T>`/`Dictionary<K,V>` work directly); the Editor additionally imports `UnityEditor`. **`System.Linq` requires an explicit `using`**; extension methods match namespaces exactly (using is not recursive). Bare `File`/`Directory`/`Path` are ambiguous short names — for IO use the fully-qualified `System.IO.File` (read-only whitelist, see safety)
- **Supported**: string interpolation `$"..."`, verbatim strings `@"..."`, `?.`/`??`/`?[` (null-conditional access and indexing), ternary, `as`/`is` type tests and declaration patterns (`o is T x`, binds null on miss), switch type patterns (`case T x when <condition>`), bitwise ops and shifts `<< >>`, `typeof(T)`, object/collection initializers, array declarations and the `int[] a = {1,2}` shorthand, jagged arrays (`new int[n][]` with per-row `new int[m]`, chained indexing `g[i][j]`), `do`-`while`, `switch` (non-final sections must end with an explicit `break`/`return`/`throw`/`continue`; the final section may exit implicitly; cases may be non-constant), lambdas (expression-bodied `x => x + 1` and statement-bodied `x => { ... }`, both usable as LINQ predicates; typed delegate conversion covers `Func`/`Action` at all .NET arities up to 16 parameters plus `Predicate<T>`/`Comparison<T>` — `System.Func<int,int,int,int,int,int,int,int> factory = (a,b,c,d,e,f) => ...` works; dynamic invocation of untyped lambdas (`var f = (a,b,c,...) => ...; f(...)`) has no arity limit; Unity event delegates like `UnityAction` stay outside the whitelist — lambdas must not escape the script's lifetime), switch expressions (`x switch { <pattern> => <value>, _ => <fallback> }`), try/catch/finally/throw with real semantics, the `using (var x = f()) {}` resource statement (Dispose guaranteed), top-level functions (recursion depth 50)
- **Not supported**: named arguments, coroutines/threads, class definitions (the five modifiers `public` etc. are absorbed and discarded at declaration sites, see the top-level functions entry), rectangular multi-dimensional arrays (`new int[3,4]`, `int[,]` — use jagged `int[][]` or `List<List<T>>`; the `MULTIDIM_ARRAY` llm_hint fires on these forms), nested-brace jagged initializers (`new int[][] { {1,2} }` — build sized with per-row assignment instead)
- **Reflection**: reads allowed (`typeof`/`GetType()`/`GetField(s)`/`GetValue`); writes and arbitrary `Invoke` are blocked → field writes go through `PropUtils.SetProperty` (serialized fields, Undo) or `DebugUtils.SetFieldValue` (plain C# objects)
- **Top-level functions**: `int Fib(int n) { ... }` or `function Fib(n) { ... }`; return types accept the full type grammar — dotted and generic forms work (`UnityEngine.Vector3 GetPos() { ... }`, `List<int> GetL() { ... }`); recursion depth capped at 50; functions defined inside a function body register as globals once the outer function has executed. Modifiers (`public`/`private`/`protected`/`internal`/`static`, combinable) at function and typed-declaration sites are **discarded at parse time** — they run, but omitting them outright is cleaner; semantic keywords such as `async`/`virtual` are not absorbed (parse error)

## Common API quick reference

| Task | Syntax |
|------|------|
| Find object (active only) | `GameObject.Find("Player")` |
| Find everything (including inactive) | `Object.FindObjectsOfType<T>(true)` |
| Components | `GetComponent<T>()` / `AddComponent<T>()` / `GetComponentsInChildren<T>()` |
| Serialized field write (Undo) | `PropUtils.SetProperty(comp, "fieldName", value)` |
| Private field read | `PropUtils.GetProperty` / `DebugUtils.GetFields` / `Dump` |
| Plain C# object field write | `DebugUtils.SetFieldValue(obj, "name", value)` |
| Output | `log()` / `print()` / `warn()` / `error()` / `dump()` |
| Type diagnostics | `findType("X")` / `canResolveType("X")` / `listTypesInAssembly` |

## Four high-frequency pitfalls

1. **var binds to the runtime type of the initializer** — `var x = 5; x = "s";` raises an implicit-conversion error (same verdict as C# var); to reuse a variable across types use `var x = null;` (the only unconstrained form)
2. **`GameObject.Find` does not include inactive objects** — when a lookup fails, first suspect the target is inactive and use `find_objects`
3. **Object-creation cap of 512 per script** (counts UnityEngine.Object only) — the error offers two ways out (split into batches / raise the cap) and lists the last 3 created objects; objects created before the failure are not rolled back
4. **A failed script leaves orphan objects behind** — a `ScriptableObject.CreateInstance` followed by a later failure leaves the instance in memory; a subsequent `AssetDatabase.SaveAssets()` can absorb it into an asset (renderer feature lists grow a NULL entry). Fix: `list.RemoveAll(f => f == null)` before re-adding, and clean up created-but-unattached objects after a failure (the `LAST_CREATED_OBJECTS` hint names them)

## Safety boundary

Networking, processes, the registry, file writes outside the project, reflection writes/arbitrary `Invoke`, and the member-level blocklist (`OpenURL`/`EditorApplication.Exit`/dialogs etc.) are all blocked; `System.IO` is a read-only whitelist within the project only. List-based defense in depth, **not an isolation boundary — do not execute untrusted scripts**.

## Section index

| section | Content |
|---------|------|
| `builtin` | Type visibility and member access, built-in variables/functions, type-argument forms for component APIs, PropUtils/DebugUtils/TmpUtils |
| `csharp_diff` | Behavior differences from C#: unsupported features, semantic differences, error shapes |
| `safety` | Safety model, blocked categories, execution limits |
| `addon` | Addon file format, metadata tags, parameter injection |
