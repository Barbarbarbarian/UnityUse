---
name: unity-use
slug: unity-use
displayName: UnityUse — Unity control for AI agents
version: "1.0.2"
summary: Let AI agents drive Unity end-to-end — scenes, tests, screenshots, UI timing — via UCMD/USL scripts and a lean CLI.
description: Control Unity Editor via the UnityUse CLI tool. Use immediately when users mention Unity, scene operations, GameObject manipulation, component modification, hierarchy inspection, script execution, or Unity workflow automation (creating/deleting objects, Transforms, components, batch operations, scene management).
license: Apache-2.0
compatibility: Bundles the UnityUse CLI (bin/); targets Unity 2021.3+ Editor or built Runtime Players on Windows/macOS/Linux
tags:
  - unity
  - gamedev
  - ai-agents
  - automation
allowed-tools: Bash(UnityUse *) Read Write Edit Glob Grep
metadata:
  author: cyberMaestro
  homepage: https://github.com/Barbarbarbarian/UnityUse
  openclaw:
    requires:
      bins:
        - UnityUse
---

# UnityUse CLI Skill

This skill controls Unity (Editor + built Runtime Players) via the UnityUse CLI and UCMD scripts — local Named Pipe or LAN TCP.

## Document Map (read on demand)

| When to read | What |
|---|---|
| Before writing ANY UCMD script | "Script Language Essentials" below (this file) |
| Full language details / declaration forms / semicolon boundaries | [references/script_ref/overview.md](references/script_ref/overview.md) — crash course + section index; one file per section (builtin/csharp_diff/safety/addon), same source the script_ref tool serves |
| UCMD vs C# behavioral differences | [references/script_ref/csharp_diff.md](references/script_ref/csharp_diff.md) (concise); [references/CSharpCompatibility.md](references/CSharpCompatibility.md) (in-depth) |
| Built Player / remote debugging | [references/RuntimePlayer.md](references/RuntimePlayer.md) |
| First-time project setup (install the Unity package) | [references/install.md](references/install.md) — per-shell extraction + four-state install guidance |

## Prerequisites

1. Unity Editor is open with a project loaded, **or** a built Player has the `UnityUseRuntimeServer` component
2. UnityUsePackage is installed in the Unity project — if not, see [references/install.md](references/install.md) (the zip is bundled in this skill)

## CLI Path

```bash
<skill_dir>/bin/UnityUse         # default publish path (.exe on Windows; relative to skill dir)
UnityUse help                    # list all available commands
UnityUse help <command>          # detailed help
UnityUse version                 # CLI version + build commit + protocol version (same as: UnityUse --version)
```

## Command Quick Reference

| Command | Description |
|---------|-------------|
| `scan [query] [--include-lan]` | Scan for Unity instances with live metadata (pipe / project_path / unity_version / responding per instance — `pipe` in JSON is the machine-addressable form for scripts, project_path is the identifier agents should use; dead sockets show as `[not responding]`). Local NamedPipes only by default; `--include-lan` adds LAN Players via UDP probe — the Player must have Enable Lan Discovery checked |
| `pair [project_path\|name\|host:port] [--include-lan] [--token T]` | Pair with a Unity instance: project path (exact/suffix/folder name), full pipe name, or host:port. Auto-pair: the only instance, or with several live the one whose project root contains the cwd (always announced with the project path) |
| `list_hierarchy [path] [--depth=N] [--scripts-only] [--id=N]` | List scene hierarchy (`--depth` negative = unlimited, 0 = root only; scene-qualified paths incl. `scene:DontDestroyOnLoad` — see Scene Object Path Format) |
| `get_object <path\|--id=N> [--props=f1,f2]` | Get detailed info of a scene object (component properties; `--props` limits to named fields — strict as-is names, only the `m_` prefix is stripped). Field names are raw serialized names (`m_LocalPosition`...); `m_LocalRotation` carries an euler note (`note: "euler: (x,y,z)"`, local/Inspector semantics — rendered as an adjacent `── euler:` line in text output). Carries screen geometry (Screen: pos/rect/view[/camera] + note) — rect semantics: UI=four-corner projection, 3D=bounds projection, group=aggregated descendant renderer bounds |
| `find_objects <query> [--type=T] [--regex] [--id=N] [--path=P] [--max-results=N]` | Search scene objects by name/type |
| `find_references <target_path>` | Find objects referencing a target (Editor only) |
| `execute_script <path> [--context <path>] [--args <json>\|--args-file <f>] [--delete-on-success]` | Execute UCMD script file |
| `execute_code --code '...' \| --code-b64 <b64>` | Execute inline UCMD code (1-3 line probes; same semantics as execute_script) |
| `get_logs [--count=N] [--level=LEVEL] [--filter=regex] [--since=TIMESTAMP\|reload] [--exclude=regex]` | Get Unity Console logs (Runtime: ring buffer); `--since=reload` (Editor only) = after the most recent domain boundary (editor start / last domain reload) |
| `await_log --filter=REGEX [--since=TS] [--timeout=SEC]` | Block until a log line matches (stub+marker consumer; 0=hit, 5=timeout retryable; pass the stub's --since for async markers) |
| `refresh_assets` | Force asset refresh + recompile; returns `task_id` + PRE-REFRESH verdict. In Play it first waits for EnteredEditMode, then compiles, and does not resume Play. Completion carries the final post-state and play_mode_before/action/after, plus `script_compile.compiled_assemblies` — the assemblies this refresh actually rebuilt (a brand-new assembly compiled from unimported files is reported there, not as "nothing to compile") |
| `status [--task-id ID \| --tasks]` | One-shot read-only instance snapshot, or query one Task / list active+recent Tasks (no request-id workflow). Editor section includes `package_version` — the version of the UnityUse package inside the project |
| `version` (also `--version` / `-v`) | CLI version, build commit and protocol version — local only, never connects. Compare with `status`'s `package_version` to spot a CLI that is newer than the package inside the project |
| `capture_screenshot [--view=scene\|game] [--output=PATH]` | Capture screenshot; asynchronous paths return `task_id` and complete only when the file verdict is known |
| `play_mode [--action=enter\|exit\|toggle]` | Enter/exit Play mode (Editor only); returns a reload-surviving `task_id`, wait for `task completed id=<id>` |
| `click_ui <path\|--id=N> [--pos=x,y] [--button=...] [--require-hit]` | Click a UI element (dispatch backend: raycast check + PointerEnter/Down/Up/Click; edit mode skips raycast) |
| `run_usl <file> [--backend=...]` | One accepted USL run = one `task_id` (repeat/steps never create sub-Tasks); a running script CANNOT be aborted mid-flight — wait-until steps carry their own timeouts; kill a runaway run by triggering a domain reload (refresh_assets). Progress: `status`'s usl section; terminal truth: `status --task-id` / `task completed` |
| `profile_analyze [--frames=N] [--top=N] [--dump=PATH]` | Analyze recorded Profiler frames (Editor only) |
| `list_addons [--query=Q]` | List available Addon scripts (Unity scans Assets/ + Packages/) |
| `fill_input_field <path\|--id=N> --value=<text> [--submit]` | Fill a TMP_InputField/InputField by path or instance id (arrange semantics; --submit presses enter) |
| `scan_tests [--assembly=NAME] [--test-mode=edit\|play\|both]` | Scan NUnit tests asynchronously; returns `task_id`, full tree remains in the legacy marker |
| `run_tests [--assembly=NAME] [--fixture=NAME] [--test=NAME] [--category=NAME] [--include-tool-tests]` | Run EditMode tests asynchronously; returns `task_id`. NUnit failures still complete the Task (the terminal state carries the first `failures[]` — no marker scrape needed); infrastructure failures terminate failed. Bare run = project-side tests only |

## Workflow

The loop: `scan` → `pair` → `list_hierarchy` → `get_object` → `execute_script` → `get_logs` (check results).

### 1. Pair with Unity

```bash
# Scan for available instances (local NamedPipe + LAN UDP beacon)
UnityUse scan

# Auto-pair (when only one instance exists)
UnityUse pair

# Pair by project path (full path, path suffix like 'Dev/MyGame', or just the folder name)
UnityUse pair /Users/me/Dev/MyGame

# Pair by full pipe name (legacy form, still accepted — scan identifies instances by project path; --json also carries the addressable "pipe" field)
UnityUse pair unity_use_mygame_a1b2c3d4

# Pair with Runtime Player by host:port (TCP)
UnityUse pair 192.168.1.100:62211
```

scan shows nothing for a project you expected? The package may not be installed — see [references/install.md](references/install.md).

#### Auto-Pairing

Unconfigured commands auto-attempt pairing: 0 instances → prompt to open Unity; 1 → auto-pair and save; multiple → auto-pair only the instance whose project root contains the cwd (CLI; announced loudly with the project path and a switch hint), else a structured error lists every instance with its project path — pick with `pair <project-path-or-pipe-name>`. Saved connections self-heal: if the paired pipe is renamed (package upgrade) but the same project root is live, the config is re-pointed automatically (announced on stderr).

### 2. Explore Scene

```bash
# View scene hierarchy
UnityUse list_hierarchy

# Recursive view of all objects
UnityUse list_hierarchy --depth=-1

# Get object details
UnityUse get_object "Main Camera"

# Get only the 2-3 fields you need (unmatched names land in the `missing` list)
UnityUse get_object "Canvas/HudRoot/HeaderPanel/TextSpecies" --props=text,fontSize
UnityUse find_objects Enemy
```

### 3. Discover Available Scripts

**Before writing new scripts, check for existing Addons** (prefer them to avoid duplication):

```bash
UnityUse list_addons
UnityUse execute_script UcmdScripts/create_game_object.ucmd
```

A graphics-debugging addon pack ships alongside the UI/scene templates (frame frozen probe, mesh renderer inventory, RT numeric readback, SSAO feature settings, unowned mesh audit) — experimental in 1.0.

### 4. Execute Scripts

**File vs inline — pick by reuse:**
- **Reusable build logic** → write a `.ucmd` file (or an Addon) and `execute_script` it
- **One-shot probes/verifications (1-3 lines)** → `execute_code` inline — no file round-trip,
  no `Temp/` litter, no `--delete-on-success` trap. **Longer than a few dozen lines → write a .ucmd
  file and use `execute_script` instead**: on failure retries re-send only the path, not the whole
  code (a large inline blob is re-billed in full as output tokens on every retry; the failure dump
  `Temp/last_error_code.ucmd` is the migration starting point)

```bash
UnityUse execute_script myscript.ucmd                              # from file
UnityUse execute_script modify.ucmd --context "Player"             # gameObject var bound to context object
UnityUse execute_script temp.ucmd --delete-on-success              # auto-delete on success (=false keeps it)
UnityUse execute_script addon.ucmd --args '{"name": "Cube", "position": {"x": 0, "y": 1, "z": 0}}'
UnityUse execute_script addon.ucmd --args-file args.json           # JSON file — zero shell escaping

# Inline (same executor/semantics; strict semicolons; error line/column relative to the code):
UnityUse execute_code --code 'log(1 + 2);'
UnityUse execute_code 'var v = go.GetComponent<TMPro.TMP_Text>(); return v.text;'
# Multi-line / quotes / Unicode → --code-b64 (UTF-8 base64, no shell escaping). PowerShell:
$code = @'
var v = go.GetComponent<TMPro.TMP_Text>();
log("angle: 45\u00B0");
'@
UnityUse execute_code --code-b64 ([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($code)))
Get-Content -Raw probe.ucmd | UnityUse execute_stdin               # pipe form (no project copy needed)
```

> `--code` caveat: Windows parsing eats backslashes before quotes — single-line, quote-free code only; multi-line or quote-bearing code → `--code-b64` or `execute_stdin`. On failure the code is dumped to `Temp/last_error_code.ucmd` (hint `CODE_DUMPED_TO_FILE`) — fix just the failing part there and re-run via `execute_script Temp/last_error_code.ucmd`. If escaping keeps biting, use a script file.

**Parameterized Script Example:**

```csharp
// @name Create GameObject
// @description Create a new GameObject
// @param name : string = "GameObject" "Object name"
// @param position : Vector3 = {x:0, y:0, z:0} "Initial position"

var newGo = new GameObject(name);
newGo.transform.position = position;
return newGo;
```

```bash
UnityUse execute_script create_game_object.ucmd --args '{"name": "Enemy", "position": {"x": 10, "y": 0, "z": 5}}'
```

> **Shell quoting for `--args` JSON**: POSIX shells take the single-quoted form above as-is; PowerShell: `$args = '{"name": "Enemy"}'; UnityUse execute_script ... --args $args`; Windows CMD requires escaping internal quotes (`{\"name\":\"Enemy\"}`). Prefer `--args-file <path>` (JSON file, no quoting at all) when escaping fights back.

#### Temporary Script Workflow

Write a one-off script to `Temp/` and run it with `--delete-on-success` (also `=false`/`=1`/`=0`; `=false` keeps the file, other values are rejected):

```bash
UnityUse execute_script Temp/create_cubes.ucmd --delete-on-success
```

#### Checking script success

`execute_script` returns `success=true` only when the script ran to completion without throwing. Three things to know:

- **Exit code**: a failed script (parse/safety/runtime) makes the CLI process exit non-zero (1 / type `unity` — see Error Handling); success exits 0 — shell-level automation can branch on it. On failure the CLI text output leads with `Errors:` (first error + code context + variables) and `Hints:`, then keeps an `Output (printed before the failure)` section (up to 200 lines) — diagnostics already logged before the crash are never lost, no need to re-run with null guards just to recover them — and closes with a one-line `Objects created/modified before the failure: N (last: …)` summary (the full list is in `--json`). Hints also disclose Unity console warnings logged while the script ran (`CONSOLE_WARNINGS`, count + first warning) — a failure whose real cause is only a warning (an API warns, then returns null) is visible there without a blind `get_logs --level=warning` sweep.
- **Empty output is normal**: `log()` inside a branch that didn't run prints `Output: (none — script ran but log()/print() was not reached)` — re-check the script's conditionals before assuming output was lost.
- **Unity may reject an operation without failing the script** (e.g. `PrefabUtility.SaveAsPrefabAsset` on a prefab with a missing script logs a Unity Error but doesn't throw): the rejection appears under `Unity console errors (N)` / the `unity_console_errors` field. Treat that section as "the script ran, but Unity refused an operation — verify the side effect actually happened."
- **Runtime failures are NOT rolled back**: a `PARTIAL_RESULTS` hint means objects created / properties changed before the failure (plus leftovers from earlier attempts) may still be in the scene. Compare `list_hierarchy`/`get_object` against your plan, clean up (`Destroy` / `DestroyImmediate` — both immediate in Editor scripts), then retry.

#### Full results without loading them into context

Every array or list in a returned value is capped at 100 elements by default (`Max Returned Sequence`, Control Panel → Execution Limits), and a response is capped at 256 KB (`RESPONSE_TOO_LARGE` beyond it). When you need data beyond that, do not print it — page the script and write each JSON response to a file on the host, then query it with your own tools:

```bash
UnityUse execute_stdin --json < page.ucmd > result.json     # any command: --json puts the Unity response on stdout
jq '.result.data.return_value | length' result.json          # then filter / aggregate host-side; print only what you need
```

`page.ucmd` selects one page, e.g. `return source.Skip(0).Take(100).Select(x => x.name).ToList();` (next call: `Skip(100)`). Scripts cannot write files themselves (script IO is read-only by design), so this redirect is the sanctioned "dump to JSON file". To return more per call, ask the user to raise the limit.

#### Reading an execute_* result (in this order)

| Field | Meaning | Read it as |
|---|---|---|
| `success` + `errors[]` | The script's own outcome (parse/safety/runtime). Positions are caller-relative (`@param` preamble already remapped out). `success:false` = nothing after the failing statement ran, and **failures are not rolled back** — earlier side effects stand |
| `data.unity_console_errors` | Unity-API failures the script didn't see: an API can LogError and return quietly (e.g. SaveAsPrefabAsset on a prefab with missing scripts). **A script can be `success:true` while Unity rejected the operation** — this field is where that surfaces |
| `llm_hints[]` | Advisory signals, each `{code, message, suggestion, line?, line2?, category}` (`diagnostic`/`result`/`notice`, in that order). Repeats are compressed: identical hints within one response merge with an `(xN in this response)` marker, and a hint already reported earlier in the same Unity session (domain lifetime) comes back as a one-line short form — the `code` is always preserved, the full text was in the first report |

`llm_hints` never changes `success`; treat diagnostics as likely causes to check before retrying, and `PERSISTENT_WRITE_NOT_DIRTIED` / `CONSOLE_WARNINGS`-style notices as follow-ups (SetDirty before SaveAssets; check get_logs for the real cause). For the authoritative trail, cross-check `get_logs` (`--since=<envelope timestamp>` or `--since=reload`) — hints summarize, logs are the source.

### 5. Verifications

After acting, verify the effect actually landed — each row is the check; linked sections carry the details.

| Verify | How |
|---|---|
| Console logs | `UnityUse get_logs` (recent 50, **newest-first**; every entry carries a timestamp, `--json` consumers can restore ascending order with `jq '.result.logs \|= reverse'`); `--level=error` matches everything Unity Console counts as errors — LogError + uncaught exceptions (Exception) + failed assertions (Assert), same semantics as the Console red counter and execute_script's `Unity console errors` section, so an empty error result means the red counter is truly zero (precise single-type filters `assert`/`exception` also exist); level is a **single value** (no `error,warning` OR-combination); `--exclude=REGEX` suppresses per-frame spam (audio listener / EventSystems warnings) that floods the 4000-entry ring buffer and pushes real errors out — read diagnostic logs IMMEDIATELY with a precise `--filter`, don't come back later |
| Play mode transition | `UnityUse play_mode --action=enter` → wait `task completed id=<task_id>` (the ID survives the reload) |
| Script compilation after editing .cs | `UnityUse refresh_assets` → wait its Task completion, then read errors — loop details: [After Editing .cs Files](#after-editing-cs-files-compilation-loop) |
| Async command results (refresh / tests / USL / screenshots) | wait `task completed id=<task_id>` or pull `status --task-id`; legacy markers remain detail channels: [Async Commands & Domain Reloads](#async-commands--domain-reloads) |
| Visual state | `UnityUse capture_screenshot --view=game` — background editors use a slow off-screen fallback (Top Gotcha #5); for facts prefer `get_object` readback |
| Input actually landed | `click_ui` (single action) or `run_usl` (sequence); "completed" ≠ landed — confirm via `get_object` state readback, not just `success:true` |
| UI interaction changes | at least ONE verification through the real event path — `click_ui` on the actual button/toggle. Calling the handler method directly via `execute_code` verifies the handler, NOT the UI wiring: button-only bugs (onClick not hooked, raycast-blocking overlay) pass direct calls and only fail on real clicks (missed in production 2026-10-30; caught only by code audit) |

## Script Language Essentials

UCMD is a command-style, interpreted scripting language based on C# syntax, with deliberate relaxations for LLM-generated code — and these key restrictions:

- **Statements end with `;` (strictly enforced)** — every simple statement, including `using`/`break`/`continue`/`return`/`throw`; block statements (`if`/`while`/`for`/`foreach`/function bodies) are exempt. A missing semicolon is reported as `Expected ';'` pointing at the next token. Expressions continue across lines when a line ends with an operator or `.`
- **Declaration forms** (live-verified): `var` always works (binds the initializer's runtime type, like C#'s `var`; `var x = null;` is the unconstrained form); explicit declarations accept primitives (`int i = 0;`), using-resolved short names (`Button b;`), **plain dotted names** (`TMPro.TMP_Text t;` — declared as null without initializer, `TMPro.TMP_Text t = ...;` with one), and generic/array forms incl. dotted bases (`List<int> l;`, `System.Collections.Generic.List<int> l;`). Dotted statements WITHOUT a dangling declarator stay expressions (`go.transform.position = v;`, `Button.enabled = true;`)
- **Lambdas** (`x => x + 3`, `(a, b) => a - b`) — expression-body AND statement-body (`n => { var r = n * 2; return r; }`; `return` exits the body, void bodies via side effects) — with a delegate whitelist (`Func`/`Action` up to 16 parameters, `Predicate<T>`, `Comparison<T>`, `Converter<T,TResult>`). LINQ methods taking lambda arguments (`Where`/`Select`/`OrderBy`) work with either body form. LINQ results are lazy as in C#; a sequence you `return` while it is still backed by a script lambda (`return xs.Select(f);`, also nested in a dictionary / list / array / object literal) is materialized at the end of the script (hint `LAZY_SEQUENCE_MATERIALIZED`). Every array or list in a returned value is capped at 100 elements by default — materialized by you or implicitly — and a longer one fails with paging guidance (`.Skip(n).Take(100).ToList()`); the cap is the user's to raise (Control Panel → Execution Limits → Max Returned Sequence), never the script's
- Reflection **reads** are allowed (`typeof`, `GetType()`, `GetField(s)`, `GetValue`); reflection **writes** and arbitrary `Invoke` are blocked — writes go through `PropUtils.SetProperty` (serialized fields, Undo) or `DebugUtils.SetFieldValue` (plain C# objects); inspect via `DebugUtils.GetFields`/`Dump`
- Auto-imported: `UnityEngine`, `UnityEditor` (Editor only), `System.Collections.Generic` (bare `List<T>`/`Dictionary<K,V>`), `System` (bare String/Convert/Action/Math resolve deterministically; UnityEngine stays first, so bare `Object`/`Random` stay UnityEngine-side). Everything else — including `System.Linq` — needs an explicit `using`, like real Unity C#. Extension-method discovery matches namespaces EXACTLY (a using is not recursive), so importing System does not leak System.Linq extensions. Bare short names that are globally unique in the loaded domain (e.g. `TextMeshProUGUI`, `NavMeshAgent`) still resolve via unique-suffix fallback — ambiguity is project-dependent and errors list all candidates + a using suggestion (bare `Button` — UI vs UIElements, where loaded). Nested types never hijack a bare name (a global class's nested `Rect` cannot shadow `UnityEngine.Rect`; use `Parent.Nested` for nested types). Bare `File`/`Path`: use `System.IO.File` fully qualified (read-only whitelist, project-root sandbox)

### Example

Verified live in a connected editor. One script, the features agents reach for most:

```csharp
using System.Linq;

// Top-level function: typed params, recursion (depth limit 50), ternary
int Fib(int n) { return n <= 1 ? n : Fib(n - 1) + Fib(n - 2); }

// GameObject.Find is active-only (Gotcha #1); declare-then-assign works via
// null-cast, using + short name, or a plain dotted declaration (see above)
var player = GameObject.Find("Player");
var brightest = (Light)null;
foreach (var l in Object.FindObjectsOfType<Light>()) {
    if (brightest == null || l.intensity > brightest.intensity) { brightest = l; }
}

// Dictionary add-initializer + LINQ + lambda (System.Linq needs an explicit using)
var scores = new Dictionary<string, int> { { "hero", 85 }, { "enemy", 42 }, { "boss", 99 } };
var top = scores.OrderByDescending(kv => kv.Value).First();
var avg = scores.Values.Average();

// Classic switch; non-final sections must end with break/return/throw
var size = "";
switch (scores.Count) {
    case 0: size = "empty"; break;
    case 1: size = "single"; break;
    default: size = "many"; break;
}

// try-catch has real semantics; a typed catch binds the exception
var safeDiv = 0;
try {
    safeDiv = 100 / int.Parse("0");
} catch (DivideByZeroException ex) {
    log($"caught: {ex.GetType().Name}");
    safeDiv = -1;
}

// Reflection reads are allowed (writes route to PropUtils / DebugUtils)
var xType = typeof(Vector3).GetField("x")?.FieldType.Name;

// Scene round-trip: create, configure, read back, destroy
var probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
probe.name = "SyntaxProbe";
probe.transform.position = new Vector3(0, 5, 0);
var rb = probe.AddComponent<Rigidbody>();
rb.mass = 3.5f;                       // float suffix works like C#
rb.useGravity = false;
probe.transform.localScale = new Vector3(2, 2, 2);
log($"probe ready: mass={rb.mass}, isRb={probe.GetComponent<Rigidbody>() is Rigidbody}, Vector3.x is {xType}");
// Behaves differently from Unity C# — see references/script_ref/csharp_diff.md.
// Editor: immediate + undoable; Play: frame-delayed
Destroy(probe);

// Interpolation: format specifiers and \uXXXX escapes work
return $"fib(10)={Fib(10)} avg={avg:F1} top={top.Key}:{top.Value} size={size} safeDiv={safeDiv} playerFound={player != null} \u2713";
```

Return value from the live run: `fib(10)=55 avg=75.3 top=boss:99 size=many safeDiv=-1 playerFound=False ✓`

### Syntax Support Matrix

- String interpolation `$"..."`, null-conditional `?.` and indexing `x?[i]` (index not evaluated on null), null-coalescing `??`
- String escapes `\n` `\t` `\r` `\\` `\"` and **Unicode `\uXXXX` / `\UXXXXXXXX`** in string/interpolated literals (`"45\u00B0"` → `45°`; unknown escapes stay lenient, `\x` not supported); char literals `'x'`, `'\n'`, `'\u00B0'`
- Ternary `cond ? a : b`, `as` casts, `(T)null` null-cast declarations
- Explicit declarations: primitive keywords, using-resolved short names (`Button b = null;`), **plain dotted names** (`TMPro.TMP_Text t;`, `TMPro.TMP_Text t = null;`), and generic forms incl. dotted bases (`List<int> l;`, `System.Collections.Generic.List<int> l;`, `Dictionary<string, int> d;`)
- **Access/static modifiers are parsed and dropped** (`public void Foo() {...}`, `private static int x = 5;`) — works, but omit them; top-level functions are global anyway. `async`/`virtual`/`override`/`abstract`/`partial` are NOT absorbed (parse error)
- **Object / collection initializers**: `new int[]{1,2}`, `new List<int> { 1, 2 }`, `new Dictionary<string, int> { { "k", 1 } }` (add form; indexer form `["k"] = 1` is a parse error)
- **Array-type declarations**: `int[] a = new int[]{1,2};` and bare shorthand `int[] a = {1,2};`
- **`using (var x = f()) { ... }` resource statements** — Dispose is guaranteed via try-finally (including on exceptions and control-flow breaks); editor idioms like `EditorGUI.ChangeCheckScope` / `EditorGUILayout.DisabledScope` work; expression form `using (expr) { ... }` too
- **Switch expressions** (`v switch { 1 => "a", string s when s.Length > 3 => s.Length, _ => "other" }`) — arms in order: constants/null (UnityEquals), type+binding+when guard, discard `_`; no-match throws with discard advice
- **`is` type checks** (returns bool; `null is T` is false) **with declaration pattern** (`o is T x` — always binds: the value on match, typed null otherwise, so the negated early-return idiom works; bound variable is type-checked like `var`) and **switch type patterns** (`case T x when <bool>:`, `case null:`)
- **Bitwise `& | ^ ~` and shifts `<< >>`** (C# precedence and semantics; enum ops via underlying type, shifts use the low 5/6 bits of the right operand)
- **`typeof(T)`** returns `System.Type`; reflection reads (`GetField(s)`/`GetValue`) work on readable members — but the `System.Reflection.Assembly` instance surface is blocked as a whole (GetName/GetTypes included): use listAssemblies / listTypesInAssembly / findType / getType for assembly & type discovery
- Compound assignment `++` / `+=`, array/List indexers, `foreach` / `for` / `while` / **`do`-`while`** (body-first), early `return`
- Indexing `a[i]`: arrays/List + strings (int index), dictionaries, and any single-parameter public `this[]` indexer via reflection (e.g. Newtonsoft `jObj["key"]` read/write/chain)
- Enum member access and **enum values as method parameters** (`EnumType.Member` or numeric cast `(EnumType)0`). Generic method calls (`GetComponentInChildren<T>(true)`) and constructed generics (`new System.Collections.Generic.List<UnityEditor.Foo>()`), including using-resolved type args
- **`GetComponent` / `GetComponents` / `GetComponentInChildren` / `GetComponentInParent` accept fully-qualified and abstract-base type arguments** and return the concrete subclass (`go.GetComponentInChildren(TMPro.TMP_Text)` yields the `TextMeshProUGUI` / `TextMeshPro` on that object). A null/empty result from an abstract-base lookup means the object genuinely has none of that family — the response then carries an `ABSTRACT_LOOKUP_EMPTY` hint naming the object; cross-check with a concrete type or `get_object`. `AddComponent` needs a concrete type (adding an abstract one such as `TMP_Text` is rejected)
- Arrays: element read/write `a[i]`, `.Length`, foreach all work
- Top-level functions: typed (`int Fib(int n) { ... }`) or `function Fib(n) { ... }`; recursion works (depth limit 50). Defining a function inside another function body also runs — it registers as a global function once the outer function executes, so prefer top-level definitions
- Custom serializable structs on Unity components: `vlg.padding = new RectOffset(10, 10, 82, 10)`; on older package versions this fails with "could not be serialized" — then mutate fields in place (`vlg.padding.top = 82`)
- `log(a, b, c)` joins all args with spaces (multi-arg print supported); collection args render element-wise (`[a, b, c]`, dictionaries `{k=v}`, capped at 20 with a `(+N more, M total)` marker) — listAssemblies/listTypesInAssembly results can be logged as is
- `//` comments; expressions may continue on the next line after a binary operator (`1 +\n 2`), but one line per statement is recommended

Not supported (parse or resolution error):

- Named arguments (`Foo(arg: 1)`) — pass arguments positionally

### Built-in Variables and Functions

| Variable/Function | Description |
|-------------------|-------------|
| `gameObject` | Context object (specified via --context) |
| `transform` | Transform of the context object |
| `print(msg)` / `log(msg)` | Output log |
| `warn(msg)` / `error(msg)` | Output warning/error |
| `dump()` / `dump(expr)` | Output all variables or specific expression value + code context |
| `parseJson(json)` | Parse JSON string, returns Dictionary/List/primitives |
| `getType("X")` / `findType("X")` / `canResolveType("X")` | Type lookup returning the real `System.Type` (getType = sandbox-consistent primary, findType = loose cross-assembly diagnostic; `"" + t` = full name; a short name shared by several types errors with the candidate list — pass the full name) / check sandbox resolvability |
| `listAssemblies("Unity*")` / `listTypesInAssembly(asm, "Cast*")` | List loaded assemblies / types matching a `*` wildcard pattern (both accept none; results are sized to be returnable as is — truncated with a marker, narrow with a pattern) |

> **Type resolution errors**: `getType("X")` / `findType("X")` return the `System.Type` itself (feeds `Type`-parameter overloads directly; `"" + t` for the full name), `canResolveType("X")` checks sandbox resolvability.

> **Bare Unity statics**: calls like `Destroy(obj)` / `Instantiate(prefab)` / `FindObjectOfType<T>()` / `DontDestroyOnLoad(go)` resolve through the fallback order **user functions → built-ins → `UnityEngine.Object` statics** — no `Object.` prefix needed. Only `Object` statics work bare (`GameObject.CreatePrimitive` still needs its prefix). Full mechanism: `script_ref builtin`.

### Built-in Editor Utilities: PropUtils

Scripts can use `PropUtils` to access and modify serialized fields, including `[SerializeField]` private fields, for configuring Inspector-exposed parameters:

```csharp
var speed = PropUtils.GetProperty(component, "moveSpeed");
PropUtils.SetProperty(component, "moveSpeed", 10.0f);   // Undo in Edit; Play writes are session-only (result carries play_session_only + persistence_note)
if (PropUtils.HasProperty(component, "target")) { PropUtils.SetProperty(component, "target", someObject); }
var t = PropUtils.GetPropertyType(component, "moveSpeed");  // "Float"
```

## Conventions

### File Paths

| Path | What lives there | Git |
|---|---|---|
| `Temp/` (Unity project) | one-off UCMD scripts (`--delete-on-success` cleans up); failed `execute_code` is dumped to `Temp/last_error_code.ucmd` for fix-and-rerun | ignore — Unity scratch space |
| `.unityuse/` (CLI working directory) | `connection` — the paired target config (self-heals by project_path) | ignore |
| `.unityuse/` (Unity project root) | `session.json` (instance metadata), `logs/` (log ring rehydrated across domain reloads) | ignore |
| `UcmdScripts/` (Unity project root) | default save location for scripts saved from the Script Debugger | your call — user source, not scratch |

### Scene Object Path Format

- Scene path format: `ObjectName` or `Parent/Child/GrandChild`; **no leading slash**; quote names with spaces
- Scene-qualified address: `scene:<SceneName>/<path>` pins resolution to one loaded scene; reserved name `scene:DontDestroyOnLoad` addresses play-mode persistent objects. `find_objects`/`find_references` search DDOL automatically and return qualified paths; `list_hierarchy "scene:DontDestroyOnLoad"` lists that scene's roots. Unknown prefixes (e.g. `asset:`) are rejected with guidance

```bash
UnityUse get_object "scene:DontDestroyOnLoad/Enviro 3"
UnityUse list_hierarchy "scene:DontDestroyOnLoad"
```

## UCMD Can't Express It? Drop to C# (Fallback)

When a task exceeds what UCMD can express, the fallback is to write real C# and call it back:

1. Write `Assets/Editor/MyHelper.cs` (Editor APIs OK there; runtime APIs → any runtime folder) with **public static** methods
2. Compile: `UnityUse execute_code --code 'UnityEditor.AssetDatabase.ImportAsset("Assets/Editor/MyHelper.cs", UnityEditor.ImportAssetOptions.ForceSynchronousImport); UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation();'` — new files need the explicit import (background discovery may pause); this triggers a domain reload, so wait for it before the next call (or just `refresh_assets` and check `script_compile`)
3. Call it: `UnityUse execute_code --code 'return MyHelper.DoThing("x");'` — bare short names resolve like any type

Rules:
- **Fallback only**: prefer UCMD (script / Addon); drop to C# only when the UCMD workflow cannot handle the task — how to implement the C# side is your call
- **Security**: the C# runs as project code — **the UCMD sandbox does not apply**; treat it with the same care as any project source, and never vendor downloaded code without review
- **Cleanup**: delete task helpers when done (or fold them into the project properly), then `refresh_assets`

## Async Commands & Domain Reloads

Cross-frame commands (`refresh_assets`, `run_tests`, `scan_tests`, `play_mode`, asynchronous `capture_screenshot`, `run_usl`/`click_ui --real`) follow the **stub + task_id + terminal marker** contract. Wait for THIS submission with `UnityUse await_log --since "<response timestamp>" --filter "task completed id=<task_id>"` (exit 0 = matched, 5 = wait timed out and is retryable). Fast tasks may finish before your await starts — the `--since` anchor plus exact ID prevents both misses and stale-marker false hits. Caveat: an await that spans a domain reload currently dies with a connection error (single-connection polling) — the task_id is durable, so after a reload just re-issue the same await or `status --task-id` to pull the terminal state. Legacy command markers (run_tests finished, usl finished, screenshot_* finished) remain detail channels, not identity.

**Universal Task rules**: every accepted asynchronous submission returns one `task_id`; scheduled/started/phase/completed logs share it, and completion is idempotent. `status --task-id <id>` is the pull twin; `status --tasks` recovers IDs after a lost stub. Editor Registry state survives domain reloads and clears on Editor restart; Runtime Player Registry is process-memory. Request IDs are transport/debug details, never an agent handle.

**Per-command completion semantics**: refresh completes only after post-import/post-compile verdict; tests/scan complete when the runner finishes (NUnit failed>0 is still `completed`; compile/stale/start failures are `failed`); play_mode completes only at the requested Entered state; Editor screenshots complete on a verified fresh frame (advanced frame counter or successful offscreen fallback) or explicit capture/timeout failure, while Runtime Player screenshots retain fresh non-empty file semantics; one USL run (including repeat and quick click) is exactly one Task, and domain reload terminates it as `cancelled/domain_reload` without resuming.

**run_tests default scope**: a bare `run_tests` (no filters) runs YOUR project's tests only — the tool package's own test assemblies are excluded, and the completion marker carries `note: "tool package tests excluded (N assemblies) — pass --include-tool-tests to include"`. Pass `--include-tool-tests` to run everything. Explicit `--assembly`/`--fixture`/`--test`/`--category` is taken as informed choice and never filtered. Also: `run_tests` refuses to start while the active scene has unsaved changes (Unity's runner would pop a BLOCKING save dialog) — save or discard first, e.g. `execute_script` with `EditorSceneManager.SaveOpenScenes()`.

Compilation and entering Play mode trigger a **domain reload** (static state wiped). UnityUse survives it: pending intents persist (idempotent ones resume; non-replayable ones emit an abort marker — same marker name with `success:false`, e.g. `run_tests finished: {"success":false,"error":"aborted by domain reload"}`), and recent logs are rehydrated, so `--since` filtering works across the boundary — `get_logs --since=reload` scopes to everything after the most recent domain boundary with no timestamp bookkeeping. Your `--filter` always terminates: real result or abort marker. Never poll without a timeout.

State files live under `.unityuse/` (both the CLI working directory and the project root) — paths and .gitignore guidance: [Conventions → File Paths](#conventions).

## After Editing .cs Files (Compilation Loop)

Unity does **not** reliably auto-import changes made outside the editor. After creating/editing scripts on disk, always refresh before running scripts that depend on them:

```bash
# 1. Force refresh + recompile (stops Play mode if active). Copy task_id and timestamp
#    from the response. script_compile here is PRE-REFRESH: brand-new/deleted files not
#    yet imported are invisible to it.
UnityUse refresh_assets

# 2. Wait for THIS task's terminal marker; its result is the final post-import verdict.
#    failed/post_reload_stale with raced_assemblies = an edit was saved while it compiled
#    (the dll lacks it) → just refresh again.
UnityUse await_log --filter "task completed id=<task_id>" --since "<response envelope timestamp>" --timeout 120

# 3. Pull the same terminal truth after reconnect/context loss, or list tasks after a lost stub.
UnityUse status --task-id <task_id>
UnityUse status --tasks
```

> Do **not** rely on `AssetDatabase.Refresh()` inside UCMD scripts — folder-level imports may skip new files, and automatic file discovery can pause while the editor is backgrounded. `refresh_assets` is dispatched through the editor main-loop update, works in background, and forces script compilation explicitly. If compile errors persist across refreshes for types that visibly exist, suspect the asmdef pitfall: an .asmdef cannot reference Assembly-CSharp (Unity silently drops it → CS0246; give that code its own asmdef).

**New/changed asmdef ritual (measured agent friction, 2026-10-30)**: the FIRST refresh after creating or editing an .asmdef often only parses it without compiling — `Library/ScriptAssemblies/<Name>.dll` won't exist yet and types stay unresolved. Run `refresh_assets` a **second** time, then verify the dll actually appeared (host-side `ls Library/ScriptAssemblies/<Name>*` or a `canResolveType` probe AFTER ping is stable — canResolveType returns False mid-domain-reload). A compile error in a TEST assembly additionally hides it from `scan_tests`/`run_tests` — run_tests now fails loudly on that (compile-error ledger) instead of fake-green `total:0`.

**The completion verdict is ground truth — "0 errors" is not, and neither is the dll mtime alone (pipeline-stall discipline, 2026-10-30 real incident)**: `refresh_assets` succeeding proves only that the command was ACCEPTED, not that a compile ran. A refresh stub can be accepted before the pipeline stalls, and `get_logs --level=error` may subsequently return "0 entries" simply because no compile ran — ACCURATE but EMPTY; reading it as "clean" cost a 30-minute blind debugging loop in production. After EVERY code change, read the task completion's `script_compile` (`status --task-id`). It compares each source against the START of the compile that produced or confirmed its dll, which catches two cases a dll mtime cannot: (a) a content-identical edit (touch, git checkout, reverting to the last-good text) recompiles to identical bytes and Unity skips the copy — the dll mtime correctly does NOT move, yet the verdict clears; (b) an edit saved WHILE a compile was running is missing from a dll that is newer than the file — reported as `stale` with `raced_assemblies`/`raced_files`; refresh again and the next compile picks it up. `touch`ing sources never forces anything a refresh doesn't already do. For a REAL content change, zero errors + an unchanged dll mtime (host-side `ls -la Library/ScriptAssemblies/<Name>.dll`) still means no compile ran → inspect the task phase, main-loop heartbeat, modal/import state, compile activity, Play state, and assembly-reload locks. Related stop rule: when the pipe throws repeated `OperationCanceledException` storms, editor state is untrustworthy — STOP verifying, restore first (the `FormatUnresponsiveError` hint in connection failures names the likely causes). run_tests carries this check as a hard guard (stale dll → refuses with `--force` escape), and refresh_assets now runs a stall watchdog: a `refresh_assets DEGRADED` error marker fires when a requested compilation goes ≥120s without starting while sources are newer than their dlls, and the Task then terminates with `error.type=timeout` instead of waiting forever — late events do not rewrite that terminal state. The watchdog is a safety net, not a replacement for reading the completion verdict (its 120s window is blind, and it only covers refresh-triggered requests). The stub's `script_compile` is PRE-REFRESH and cannot see unimported additions/deletions — treat the task completion's post-state verdict as final; repeated `stale` across completed refreshes means edits keep landing mid-compile or a compile is pending/failed, never stall evidence by itself.

## Security Restrictions (summary)

Scripts cannot: network, process spawn, registry, reflection writes/arbitrary `Invoke`, or blacklisted members (`OpenURL`, `EditorApplication.Exit`, dialogs); `System.IO` is a read-only whitelist inside the project. Reflection **reads** are allowed. Deny-list = defense-in-depth, **not an isolation boundary — never run untrusted scripts**. Full boundary and category lists: [references/script_ref/safety.md](references/script_ref/safety.md).

## Runtime Players (Experimental Feature)

UnityUse also connects to **built Players**: add the `UnityUseRuntimeServer` component, build, `scan`/`pair` (TCP via UDP beacon on LAN; beacon name is the readable `unity_use_runtime_<product>`). Command set differs from Editor (no refresh/play/tests; game-view screenshots only; ring-buffer logs) — full table and the Player.log path: [references/RuntimePlayer.md](references/RuntimePlayer.md).

## Top Gotchas (the 13 that cost real agent time)

1. **`GameObject.Find` misses inactive objects** → `find_objects` (includes inactive) or `Transform.Find` on a known-active parent
2. **Missing `;` reports cleanly** — every simple statement ends with `;` (`using`/`break`/`continue`/`return`/`throw` included; blocks exempt); the error is `Expected ';'` pointing at the next token, no cascades. Expressions continue across lines only after an operator or `.`. Plain dotted declarations (`TMPro.TMP_Text t;`) parse fine now — a dotted statement without a dangling declarator (`go.transform.position = v;`) is an expression, and a misspelled dotted type in a declaration surfaces as a type-resolution error with candidates
3. **Object creation limit: 512/script (by default) — only UnityEngine.Object instances count** (GameObject/Component/asset objects; `new Vector3`/`new Color` and other value-type temporaries are free) → the error carries both remedies (user raises it in Control Panel, or split into batches) and names the last 3 creations; objects before the failure are NOT rolled back
4. **`var` binds the initializer's runtime type** — `var x = 5; x = "s";` is an implicit-conversion error (same verdict as C#'s `var`); to reuse a variable across types declare it `var x = null;` (the one unconstrained form)
5. **Game screenshots in a background editor** may use the off-screen fallback when window frames do not advance; this depends on platform, Play and window state, not a universal "background = no rendering" rule → read the `screenshot_gameview finished` marker: `backend=` (`screencapture`|`manual_rt`) + `ui=` (`composited`|`none`|`partial(...)`) tell the path taken and whether UI made it into the image; for facts prefer `get_object` state readback over pixels
6. **`SaveOpenScenes` fails in Play mode** — exit play first
7. **`--delete-on-success` removes the script** — rerunning the path fails file-not-found; use `=false` or `execute_code`
8. **Chained pwsh commands mix output** — split steps or add `echo "=== step ==="` separators; check `$LASTEXITCODE`
9. **`IsValidFolder=True` but the disk folder is missing / `CreateAsset` says "Parent directory must exist"** — an external process (git baseline restore) deleted the folder behind Unity's back; the AssetDatabase cache is now desynced from disk. `refresh_assets` does NOT delete folders. Fix: recreate the folder with file-system tools (or do `CreateFolder` + `CreateAsset` in the SAME script so no window opens between them) — retrying `CreateFolder` alone keeps returning the stale guid
10. **Inline `--code` gets shredded by the shell before Unity sees it** — quotes/generics/multi-line code through Git Bash or pwsh arrive mangled and fail to parse (orphan quote fragments, vanished backslashes). For anything beyond a trivial one-liner, reach FIRST for `execute_code --code-b64` (zero escaping) or pipe a file via `execute_stdin`; on failure the code is dumped to `Temp/last_error_code.ucmd` so you can fix that file and re-run it with `execute_script`
11. **Never use remembered wall-clock times as dll-freshness thresholds** — an agent's memory of its own edit/compile ordering is unreliable (real incident, 2026-10-31: the compile had already succeeded at 02:21:06, the agent's "I edited at 02:25" recollection was inverted, and 20 minutes went into proving a stall that wasn't there — each re-test with the same wrong threshold reinforced the wrong diagnosis). Read `script_compile` instead of reconstructing times: in the stub it is a PRE-REFRESH snapshot of assets already known to the compilation pipeline, so unimported additions/deletions can be invisible; the task completion carries the final post-state. Repeated `stale` after completed refreshes means edits keep landing mid-compile (`raced_assemblies`) or a compile is pending/failed — never stall evidence on its own; a content-identical edit clears after one compile even though the dll mtime does not move. Before declaring "pipeline stalled": verify the relation with the completion's `script_compile` first, then inspect the task phase, main-loop heartbeat, modal/import state, Play state, and assembly-reload locks
12. **A newly added or renamed embedded package can dodge the first refresh entirely** — `refresh_assets` reports success (import/compile/reload all "completed") while the new package directory was never imported, and the immediately-following `run_tests` completes green with that package's test assembly MISSING from the count (real incident: 38/38 green while the renamed package's 30 tests were absent; a re-run after Unity finally discovered the directory scored 68/68). Discipline: wait for the `task completed id=<task_id>` marker — never treat `get_logs --level=error` emptiness as compile-passed evidence — and after package-level changes read the run result's `assemblies[]` per-assembly counts and compare totals against the previous run
13. **Unfocused-editor captures of Update-submitted visuals can be missing or stale** — if the scene's rendering is submitted only from `MonoBehaviour.Update` (RenderPrimitives/RenderMesh), an unfocused editor can freeze the player loop entirely (frame counter stuck) so `capture_screenshot` returns success with the dynamic content absent or showing the last pre-freeze frame. Submit the draw immediately before capture (`execute_code` → the renderer's update call), prefer `--view=game` (its marker carries `backend=` + `frame_before`/`frame_after`; the scene-target marker now carries the same), and judge frame progress with two `Time.renderedFrameCount` reads — equal values mean a frozen loop, not a completed render. Also: an **Edit-mode Game-view capture may lack URP post-processing** (Bloom/tone mapping/vignette) while the same frame rendered directly to an RT and any Play-mode capture include it — the frame is fresh, just un-post-processed; verify visual post effects in Play mode, and never conclude "no effect" from an Edit-mode capture (a pixel-diff against the direct-render or Play-mode capture of the same state is the reliable check)
14. **`run_usl` drag (dispatch backend) follows uGUI `pointerDrag` semantics** — the drag/endDrag/up sequence goes to the handler resolved at begin time via `ExecuteEvents.GetEventHandler<IBeginDragHandler>` (the nearest `IBeginDragHandler` from the hit object up the parent chain, `pointerDrag`/`dragging` set on the event data): parent-hosted handlers (Slider, ScrollRect, drag containers — the uGUI standard pattern) receive the moves, and a child that hosts its own handler (a draggable slot inside a ScrollRect) wins over the parent, exactly as with a real mouse. A drag nobody answered still fails explicitly ("drag delivered nowhere …") instead of reporting `completed` with an inflated `events_dispatched` — after the bubbling fix the only surviving shape is an `IBeginDragHandler` without `IDragHandler` on the same component. Note the `--backend=auto` heuristic: a scene whose EventSystem runs `InputSystemUIInputModule` routes to the injected backend, not dispatch — pass `--backend=dispatch` to exercise this path (experimental tier)

## Unattended / Long-Running Work

**Background running**: unfocused EditMode continues update-driven Agent commands at a reduced rate in every Interaction Mode; No Throttling only removes foreground idle waits. Play Mode continues when `runInBackground=true` and it is not paused. `BackgroundRunManager` durably applies the foreground update preference and Play background setting — it does not bypass modal dialogs, synchronous main-thread work, or system sleep:

```
UnityUse execute_code 'UnityUse.Editor.BackgroundRunManager.SetEnabled(true);'
```

**Known-duration heavy calls** (10s+ single API calls, e.g. mesh/surface building): pass `execute_script|execute_code|execute_stdin --timeout=SEC` (seconds, 1-3600, default 30) so the client waits for the result. The editor BLOCKS while any script runs synchronously — `--timeout` only extends how long the client waits. Scripts have NO wall-clock limit in the executor anymore (the deterministic loop/call-depth/object caps remain; in the editor a cancelable progress bar appears after ~1s — cancelling stops the script keeping what already ran).

**If the client times out anyway** (exit 5): the script KEEPS RUNNING in Unity — the error carries the request id and a `sent at` timestamp. Wait for the real outcome with `UnityUse await_log --filter "<request id>" --since "<sent at>"` (Unity logs the dead response with that id and its success flag when the script finishes); then verify state instead of re-running.

**Longer / fire-and-forget work**: sink the async part into package Editor code and let UCMD only dispatch (the sanctioned pattern — `Task` is sandbox-blocked by design):

1. package Editor static method: `Task.Run(...)` + `EditorApplication.update` polling, logs `"<JOB> DONE"` marker on completion
2. UCMD calls the dispatcher (one fast statement)
3. `get_logs --since "<ts>" --filter "<JOB> DONE"` to collect the result

**Measuring FPS without the Profiler window** (profile_analyze needs the window's recording; unattended it is unavailable): read `Time.frameCount`/`Time.realtimeSinceStartup` in two `execute_code` probes and diff.

**Scene loading in Play mode**: `EditorSceneManager.OpenScene` refuses while playing — `play_mode --action=exit` first.

## Error Handling

CLI only (MCP tools return results — no process exit). Typed exit codes: **branch on the exit code first, then on `error.type`** in the `--json` envelope. `Retry` = re-running the same command unchanged can succeed (code-level guidance; the per-failure truth is `error.retryable` in the envelope).

| Exit Code | type | Retry | Meaning |
|---|---|---|---|
| 0 | — | — | Success |
| 1 | unity | no | Unity-side operation failed (incl. UCMD parse/safety/runtime and business errors) |
| 2 | cli | no | Usage / argument error |
| 3 | connection | yes | Cannot establish or keep the instance connection — retry after the Editor/Player is back |
| 4 | protocol | no | Frame format / serialization violation |
| 5 | timeout | yes | Timed out waiting — retry is usually safe |
| 130 | — | yes | Interrupted by Ctrl+C (SIGINT) |
| 143 | — | yes | Terminated by SIGTERM (Unix only) |

- `--json` failure envelopes carry `error.exit_code` and `error.retryable`; `help --json` embeds the full `exit_codes` table.
- Scripts that asserted `== 1` on failures should test nonzero instead (typed codes; "failure implies nonzero" is unchanged).
