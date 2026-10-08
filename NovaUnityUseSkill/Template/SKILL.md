---
name: unity-use
description: Control Unity Editor via UnityUse CLI tool. Use immediately when users mention Unity, scene operations, GameObject manipulation, component modification, hierarchy inspection, script execution, command-line Unity control, or automating Unity workflows. Covers creating/deleting objects, modifying Transforms, adding components, batch operations, scene management, and all Unity Editor automation needs.
allowed-tools: Bash(UnityUse *), Read, Write, Edit, Glob, Grep
---

# Nova Unity Use CLI Skill

This skill helps you control Unity (Editor + built Runtime Players) via command line and UCMD scripts using the UnityUse CLI tool. Supports both local Named Pipe and LAN TCP connections.

## Prerequisites

1. Unity Editor is open with a project loaded, **or** a built Player has the `UnityUseRuntimeServer` component
2. UnityUsePackage is installed in the Unity project

## CLI Path

```bash
# Default publish path (relative to skill directory)
<skill_dir>/bin/UnityUse.exe

# Or use directly if added to PATH
UnityUse <command>

# List all available commands
UnityUse help

# Get detailed help for a command
UnityUse help <command>
```

## Workflow

### 1. Pair with Unity

```bash
# Scan for available instances (local NamedPipe + LAN UDP beacon)
UnityUse scan

# Auto-pair (when only one instance exists)
UnityUse pair

# Pair with specific project by name (NamedPipe)
UnityUse pair unity_use_myproject

# Pair with Runtime Player by host:port (TCP)
UnityUse pair 192.168.1.100:62211
```

### 2. Explore Scene

```bash
# View scene hierarchy
UnityUse list_hierarchy

# Recursive view of all objects
UnityUse list_hierarchy --depth=-1

# Get object details
UnityUse get_object "Main Camera"

# Get object details - only the 2-3 fields you need (probes stop paying for full dumps;
# unmatched names land in the result's `missing` list)
UnityUse get_object "Canvas/HudRoot/HeaderPanel/TextSpecies" --props=text,fontSize

# Search objects
UnityUse find_objects Enemy
```

### 3. Discover Available Scripts

**Before writing new scripts, always check for existing Addons:**

```bash
# List all available scripts
UnityUse list_addons
```

**Prefer existing Addons** to avoid duplication:
```bash
# Use discovered Addon
UnityUse execute_script UcmdScripts/create_game_object.ucmd
```

### 4. Execute Scripts

**File vs inline — pick by reuse:**
- **Reusable build logic** → write a `.ucmd` file (or an Addon) and `execute_script` it
- **One-shot probes/verifications (1-3 lines)** → `execute_code` inline — no file round-trip,
  no `Temp/` litter, no `--delete-on-success` trap

```bash
# Execute script from file
UnityUse execute_script myscript.ucmd

# Execute with context (gameObject variable bound to specified object)
UnityUse execute_script modify.ucmd --context "Player"

# Delete script after successful execution
UnityUse execute_script temp.ucmd --delete-on-success

# Keep the script even on success (explicit opt-out; =1/=0 also accepted)
UnityUse execute_script temp.ucmd --delete-on-success=false

# Execute with arguments (pass JSON via --args)
UnityUse execute_script create_game_object.ucmd --args '{"name": "Cube", "position": {"x": 0, "y": 1, "z": 0}}'

# --- Inline code (same executor/semantics as execute_script; error line/column
# --- relative to the passed code; strict semicolons apply) ---
UnityUse execute_code --code 'log(1 + 2);'
UnityUse execute_code 'var v = go.GetComponent(TMPro.TMP_Text); return v.text;'   # positional form

# Multi-line / quotes / Unicode: --code-b64 (UTF-8 base64, decoded client-side —
# zero Windows shell-escaping pain). PowerShell:
$code = @'
var v = go.GetComponent(TMPro.TMP_Text);
log("角度: 45\u00B0");
'@
UnityUse execute_code --code-b64 ([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($code)))

# Pipe form (humans: run any .ucmd without copying it into the project):
Get-Content -Raw probe.ucmd | UnityUse execute_stdin
```

> `--code` caveat: Windows command-line parsing consumes backslashes before quotes —
> single-line, quote-free code only. Multi-line or quote-bearing code: `--code-b64` or `execute_stdin`.
> Audit trail: inline code has no disk trail; the Unity console echoes every execution
> (success and failure, truncated to ~500 chars) — `get_logs --filter "execute_code"`.
> On failure the code is dumped to `Temp/last_error_code.ucmd` and the response's
> `CODE_DUMPED_TO_FILE` hint carries the path — edit just the failing part there and
> re-run with `UnityUse execute_script Temp/last_error_code.ucmd` instead of resending
> the whole code. If escaping errors keep biting, prefer a script file + path.

> **Checking results:** On success the CLI prints `Output:` (your `log()`/`print()` lines), `Objects:`, and `Return value:`. It also prints a yellow **`Unity console errors`** block when a Unity internal API rejected an operation (e.g. `PrefabUtility.SaveAsPrefabAsset` on a prefab with a missing script) — `execute_script` still reports success because the script ran, but Unity refused the call. **Always check this block** (or the `result.unity_console_errors` field) before assuming an operation landed.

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

Invocation:
```bash
UnityUse execute_script create_game_object.ucmd --args '{"name": "Enemy", "position": {"x": 10, "y": 0, "z": 5}}'
```

**Windows CMD.exe Note:**
```cmd
# JSON strings must escape internal double quotes
UnityUse execute_script create_game_object.ucmd --args "{\"name\":\"Enemy Name\",\"position\":{\"x\":10,\"y\":0,\"z\":5}}"
```

**Windows PowerShell (Recommended):**
```powershell
$args = '{"name": "Enemy", "position": {"x": 10, "y": 0, "z": 5}}'
UnityUse execute_script create_game_object.ucmd --args $args
```

**Linux/macOS:**
```bash
UnityUse execute_script create_game_object.ucmd --args '{"name": "Enemy", "position": {"x": 10, "y": 0, "z": 5}}'
```

## Command Quick Reference

| Command | Description |
|---------|-------------|
| `scan` | Scan for Unity instances (local NamedPipe + LAN UDP beacon) |
| `pair [name\|host:port]` | Pair with a Unity instance (auto-detects NamedPipe vs TCP) |
| `list_hierarchy [path] [--depth=N] [--scripts-only] [--id=N]` | List scene hierarchy (`--depth` negative = unlimited, 0 = root only; `scene:<Name>` lists that scene's roots incl. DontDestroyOnLoad) |
| `get_object <path\|--id=N>` | Get detailed info of a scene object (includes component properties; path supports `scene:DontDestroyOnLoad/...` qualified addresses) |
| `find_objects <query> [--type=T] [--regex] [--id=N] [--path=P] [--max-results=N]` | Search scene objects by name/type (scope includes DontDestroyOnLoad; DDOL paths return qualified) |
| `find_references <target_path>` | Find objects referencing a target (Editor only) |
| `execute_script <path> [--context <path>]` | Execute UCMD script file |
| `get_logs [--count=N] [--level=LEVEL] [--filter=regex] [--since=TIMESTAMP]` | Get Unity Console logs (Runtime: ring buffer) |
| `refresh_assets` | Force asset refresh + script recompile; returns a timestamp for `get_logs --since` scoping |
| `capture_screenshot [--view=scene\|game] [--output=PATH]` | Capture screenshot (default view: scene in Editor, game in Runtime) |
| `play_mode [--action=enter\|exit\|toggle] [--wait] [--timeout=SEC]` | Enter/exit Play mode (Editor only; `--wait` polls ping until transition completes) |
| `click_ui <path\|--id=N> [--pos=x,y] [--button=left\|right\|middle] [--no-raycast] [--require-hit] [--space=ui\|auto]` | Click a UI element (dispatch backend: raycast validation + pointer event sequence; Edit mode supported with raycast skipped; `--real` accepted but not implemented) |
| `list_addons [--query=Q]` | List available Addon scripts (Unity scans Assets/ + Packages/) |
| `scan_test [--assembly=NAME] [--test-mode=edit\|play\|both]` | Scan NUnit tests (async stub + get_logs polling) |
| `run_tests [--assembly=NAME] [--fixture=NAME] [--test=NAME]` | Run NUnit tests (async stub + get_logs polling, EditMode only) |

## Script Language Essentials

UCMD scripts are a simplified subset of C# with these key restrictions:

- **Statements end with `;` (strictly enforced)** — every simple statement, including `using`/`break`/`continue`/`return`/`throw`; block statements (`if`/`while`/`for`/`foreach`/function bodies) are exempt. A missing semicolon is reported as `Expected ';'` pointing at the next token. Expressions continue across lines when a line ends with an operator or `.`
- Variable declarations prefer `var`; explicit declarations also work for primitive keywords (`int`/`string`/…) and using-resolved short type names (`Button b = null;`), but NOT dotted (`UnityEngine.UI.Button b`) or generic (`List<int> l`) type names
- Lambda expressions (`=>`) are not supported; use `foreach`/`for` loops instead
- Expressions should stay on one line (continuing after a binary operator works, but is not recommended)
- Reflection APIs (typeof/GetType/GetField/get) are blocked by the safety sandbox — use `PropUtils.GetProperty`/`SetProperty` for Unity serialized fields, `DebugUtils.GetFields`/`GetProperties`/`Dump` for object inspection
- Only `UnityEngine` and `System.Linq` are auto-imported everywhere; `UnityEditor` is additionally auto-imported under the Editor. All other namespaces (`TMPro`, `UnityEngine.UI`, project-specific namespaces, etc.) require an explicit `using` declaration or fully qualified type names

### Variable Declaration

```csharp
var cube = new GameObject("Cube");
var position = new Vector3(0, 5, 0);
var count = 10;
```

**Declare-then-assign (e.g. find-in-loop):** use a null cast or an explicit short type name:

```csharp
var target = (UnityEngine.UI.Button)null;
// 或：using UnityEngine.UI; 之后写 Button target = null;
foreach (var b in Object.FindObjectsOfType<UnityEngine.UI.Button>()) {
    if (b.name == "OKButton") { target = b; }
}
```

### Syntax Support Matrix

Confirmed working:

- String interpolation `$"..."`, null-conditional `?.`, null-coalescing `??`
- String escapes `\n` `\t` `\r` `\\` `\"` and **Unicode `\uXXXX` / `\UXXXXXXXX`** in string/interpolated literals (`"45\u00B0"` → `45°`; unknown escapes stay lenient, `\x` not supported)
- Ternary `cond ? a : b`, `as` casts, `(T)null` null-cast declarations
- Char literals `'x'`, `'\n'`, `'\\'`, `'/'`, `'\u00B0'` (single `\uXXXX` escape supported)
- Explicit declarations with primitive keywords (`int i = 0;`) or using-resolved short names (`Button b = null;`)
- Compound assignment `++` / `+=`, array/List indexers, `foreach` / `for` / `while`, early `return`
- Enum member access and **enum values as method parameters** — both `EnumType.Member` (e.g. `PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Complete, InteractionMode.AutomatedAction)`) and numeric cast `(EnumType)0` work. Generic method calls (`GetComponentInChildren<T>(true)`), constructed generics (`new System.Collections.Generic.List<UnityEditor.Foo>()`), including type args resolved via `using` short names
- Arrays: `var a = new int[]{1,2,3};`, `new[]{1,2,3}`, `new GameObject[5]` — element read/write `a[i]`, `.Length`, foreach all work
- Top-level functions: typed (`int Fib(int n) { ... }`) or `function Fib(n) { ... }`; recursion works (depth limit 50). Defining a function inside another function body also runs — it registers as a global function once the outer function executes, so prefer top-level definitions
- Assigning custom serializable structs on Unity components, e.g. `vlg.padding = new RectOffset(10, 10, 82, 10)` (SerializedObject write with reflection fallback). On older package versions this fails with "could not be serialized" — then mutate fields in place instead: `vlg.padding.top = 82`
- `log(a, b, c)` joins all args with spaces (multi-arg print supported)
- `//` comments; expressions may continue on the next line after a binary operator (`1 +\n 2`), but one line per statement is recommended

Not supported (parse or resolution error):

- Object / collection initializers (`new T { X = 1 }`, `new List<int> { 1, 2 }`) — set properties / call `Add()` instead
- Array-type declarations (`int[] a = ...`, `string[] names = ...`) are a parse error at the `[` — declare with `var a = new int[]{...}` instead
- Null-conditional indexing `x?[0]` — use `if (x != null) { ... x[0] ... }`
- Access modifiers on functions (`public` / `static void F() {...}`) — drop the modifier; typed returns and parameters are fine
- `is` type checks / pattern matching — use `as` + null check
- Bitwise operators `& | ^ ~ << >>` (including enum flag OR `A | B`) — single `|`/`&` is an UNKNOWN token; use integer addition + `Enum.ToObject`, or restructure with conditionals
- Named arguments (`Foo(arg: 1)`) — pass arguments positionally
- `typeof(T)` — blocked by the sandbox; use generic overloads (`GetComponent<T>()`, `AssetDatabase.LoadAssetAtPath<T>(path)`) or `findType("Name")` for name lookup
- Dotted / generic type declarations (`UnityEngine.UI.Button b`, `List<int> l`) — use `var`, a short name + `using`, or `(T)null`

### Common Operations

```csharp
// Create basic primitives
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);

// Find objects
var player = GameObject.Find("Player");
var mainCam = GameObject.Find("/Main Camera");  // Use path

// Modify properties
cube.transform.position = new Vector3(0, 5, 0);
cube.name = "MyCube";

// Add components
cube.AddComponent<Rigidbody>();
cube.AddComponent<BoxCollider>();

// Get components
var rb = cube.GetComponent<Rigidbody>();
rb.mass = 10f;
rb.useGravity = true;

// Set active state
cube.SetActive(true);

// Destroy object
Destroy(cube);
```

### Control Flow

```csharp
// Conditionals
if (cube != null) {
    cube.SetActive(true);
}

// Loops
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}

// foreach
var bodies = FindObjectsOfType<Rigidbody>();
foreach (var body in bodies) {
    body.mass = 1.0f;
}
```

### Built-in Variables and Functions

| Variable/Function | Description |
|-------------------|-------------|
| `gameObject` | Context object (specified via --context) |
| `transform` | Transform of the context object |
| `print(msg)` / `log(msg)` | Output log |
| `warn(msg)` / `error(msg)` | Output warning/error |
| `dump()` / `dump(expr)` | Output all variables or specific expression value + code context |
| `parseJson(json)` | Parse JSON string, returns Dictionary/List/primitives |
| `findType("X")` | Find type by short/full name, returns FullName or null |
| `canResolveType("X")` | Check if sandbox can resolve this type name |
| `listAssemblies()` | List loaded assemblies |
| `listTypesInAssembly("Assembly-CSharp", "Cast*")` | List types in assembly matching pattern |

> **Type resolution errors**: When `GetComponent<T>()` or `new TypeName()` fails with "cannot resolve type", use `findType("X")` to get the full name, `canResolveType("X")` to check if sandbox can resolve it.

### Built-in Editor Utilities: PropUtils

Scripts can use `PropUtils` to access and modify serialized fields, including `[SerializeField]` private fields, for configuring Inspector-exposed parameters:

```csharp
// Get serialized field value
var speed = PropUtils.GetProperty(component, "moveSpeed");

// Set serialized field value
PropUtils.SetProperty(component, "moveSpeed", 10.0f);

// Check if property exists
if (PropUtils.HasProperty(component, "target")) {
    PropUtils.SetProperty(component, "target", someObject);
}

// Get property type
var propType = PropUtils.GetPropertyType(component, "moveSpeed");  // "Float"
```

## Temporary Script Workflow

For one-time operations, use temporary scripts:

1. Write script to `Temp/` directory
2. Execute with `--delete-on-success` (boolean switches also accept `=true`/`=false`/`=1`/`=0` — `=false` keeps the file; any other value is rejected with an error)

```bash
# Create temporary script Temp/create_cubes.ucmd
# Execute and auto-delete
UnityUse execute_script Temp/create_cubes.ucmd --delete-on-success
```

## Path Format

- Scene path format: `ObjectName` or `Parent/Child/GrandChild`
- **No leading slash**
- Names with spaces must be quoted
- Scene-qualified address: `scene:<SceneName>/<path>` restricts resolution to one loaded scene; reserved name `DontDestroyOnLoad` addresses play-mode persistent objects (e.g. managers like Enviro). `find_objects`/`find_references` search DDOL automatically; DDOL results return qualified paths you can feed back directly. `list_hierarchy "scene:DontDestroyOnLoad"` lists that scene's roots. Unknown prefixes (e.g. `asset:`) are rejected with guidance — assets use `--asset`/`asset_path`.

```bash
UnityUse get_object "Main Camera"
UnityUse get_object "Player/Weapons/Sword"
UnityUse get_object "scene:DontDestroyOnLoad/Enviro 3"
UnityUse list_hierarchy "scene:DontDestroyOnLoad"
```

## Auto-Pairing

If not configured, all commands will auto-attempt pairing:
- Found 0 instances: Prompt user to open Unity or start the Runtime Player
- Found 1 instance: Auto-pair and save config (NamedPipe or TCP)
- Found multiple instances: Prompt user to use `pair` command to select

## Viewing Logs

```bash
# Get recent 50 logs
UnityUse get_logs

# Get recent 10 error logs
UnityUse get_logs --count=10 --level=error

# View warnings only
UnityUse get_logs --level=warning

# Silence per-frame noise (audio listener / event system warnings flood the ring buffer)
UnityUse get_logs --exclude="audio listener|EventSystems|Haptic"
```

`--exclude=REGEX` suppresses matching messages — essential when Play mode spams the same warning every frame and pushes real errors out of the 1000-entry buffer. Combine with `--level=error` for clean signal.

## Checking script success

`execute_script` returns `success=true` only when the script ran to completion without throwing. Two things to know:

- **Empty output is normal**: if `log()` was inside a branch that didn't execute, you'll see `Output: (none — script ran but log()/print() was not reached)` instead of an Output section. Don't assume output was lost; re-check the script's conditionals.
- **Unity may reject an operation without failing the script**: calls like `PrefabUtility.SaveAsPrefabAsset` on a prefab with a missing script log a Unity Error but don't throw — `execute_script` still returns `success=true`, and the rejection appears under a separate `Unity console errors (N)` section (and the `unity_console_errors` field in the result JSON). Treat that section as "the script ran, but Unity refused an operation — verify the side effect actually happened."
- **Runtime failures are NOT rolled back**: when a script fails mid-execution you'll get a `PARTIAL_RESULTS` hint — objects created / properties changed / assets written before the failure (and leftovers from earlier failed attempts, if this was a retry) may still be in the scene. Compare with `list_hierarchy` / `get_object` against your plan, destroy unwanted objects (`DestroyImmediate`) or ask the user to press Ctrl+Z, and retry only after the scene is clean.

## After Editing .cs Files (Compilation Loop)

Unity does **not** reliably auto-import changes made outside the editor. After creating/editing scripts on disk, always refresh before running scripts that depend on them:

```bash
# 1. Force refresh + recompile (returns a timestamp; stops Play mode if active)
UnityUse refresh_assets

# 2. Check only the NEW logs since the refresh (marker log is always included)
UnityUse get_logs --since="<timestamp>" --level=error
```

> Do **not** rely on `AssetDatabase.Refresh()` inside UCMD scripts — folder-level imports may skip new files, and editor focus states can defer processing. `refresh_assets` is dispatched through the editor main-loop update, works in background, and forces script compilation explicitly.

## Project C# Interop (asmdef Pitfalls)

How UCMD scripts interact with the project's own compiled C# code:

**Accessing project types from UCMD**

- Prefer the **fully qualified name** (`Namespace.ClassName`) or a `using Namespace;` directive at the top of the script.
- Bare **short names work when unambiguous**: if exactly one loaded type's full name ends with `.ShortName`, it resolves automatically. If multiple loaded types share the short name, the error lists **all candidates** with their assemblies — pick one and use its fully qualified name.
- `findType("Name")` returns the fully qualified name; `canResolveType("Name")` checks resolvability.

**asmdef cannot reference Assembly-CSharp (Unity limitation)**

An `.asmdef`'s `references` **cannot** include predefined assemblies (`Assembly-CSharp`, `Assembly-CSharp-Editor`, `...-firstpass`...). Unity **silently drops** such references — no import error, no warning. The failure only surfaces later as orphaned `CS0246` ("type not found") errors in the asmdef assembly, even though the type visibly exists in the project. This can wedge the compile chain: scripts fail, the domain never reloads, and every subsequent change appears to have no effect.

- **Symptom**: CS0246 for a type that exists in the project + compile errors persist + `refresh_assets` never produces a domain reload.
- **Fix**: give the target code its own `.asmdef` and reference *that* from the consuming asmdef, or keep the invoking logic in UCMD scripts (UCMD can access `Assembly-CSharp` types directly via fully qualified names).

**The `[UnityUse][asmdef]` log tag** — this package detects the above at three points and logs with this tag:

1. **On .asmdef import**: references to predefined assemblies (or names/GUIDs that resolve to nothing) are reported immediately, with the CS0246 consequence spelled out. The name/GUID check only covers asmdefs you author under `Assets/` — dangling references inside installed packages (`Packages/`, `Library/PackageCache/`) are Unity's legal optional-dependency pattern (e.g. Recorder referencing HDRP in a URP project) and are not errors.
2. **On compilation failure**: when an asmdef assembly fails with CS0246 for a type that existed in the last successful compilation (snapshot in `Library/UnityUse/lastGoodTypes.json`), the error is attributed: which assembly previously held the type + which asmdef now fails + likely cause + fix steps. A CS0246 for a type *not* in the snapshot is a genuine typo/new type and is left alone (no noise).
3. **In UCMD script errors**: when a type exists in a predefined assembly or a short name is ambiguous, the script error explains the asmdef limitation and the fix instead of a bare "type not found".

## Screenshot Freshness (paused / unfocused editors)

`capture_screenshot --view=game` captures the **next rendered frame** — and the frame pump can be stopped:

- **Play mode + editor unfocused + `Application.runInBackground = false`**: Unity stops pumping the player loop; no new frames render until the editor is focused again.
- **Paused** (`EditorApplication.isPaused`): the game view cannot re-render a fresh frame on this Unity version — a repaint-only capture returns stale pixels.

The capture service guarantees a fresh frame (2026-10 fix):

- **Paused captures**: the editor is automatically unpaused *before* the capture and re-paused after the file lands. This is disclosed in the response (`unpaused: true`) and in the completion log — simulation time advances by roughly one frame during the capture window, which matters if your verification depends on exact sim time.
- **Unfocused captures**: the service keeps forcing repaints + player-loop updates while waiting; if no frame lands within 5s it reports a timeout error with full diagnostics (`isPaused` / `editorFocused` / `runInBackground` / `gameViewOpen`) instead of silently returning a stale frame. Focus the editor and Game view, then retry.
- **Metadata**: the response carries `frame_before`; the console/completion log carries `[UnityUse] capture frame=<N> paused=<bool> file=<path>` and `screenshot_gameview finished: ... frame_before=<N> frame_after=<M> unpaused=<bool>`. If you changed visible state and the frame numbers did not move, suspect a stale capture. Note the counter (`Time.renderedFrameCount`) is a best-effort signal: in play mode it advances per frame; in a fully idle editor it may stay flat — equal values are only a red flag when the scene should have rendered.

## Async Commands & Domain Reloads

Async commands (`refresh_assets`, `run_tests`, `scan_test`) follow a **stub + timestamp + marker** contract: they return immediately with a timestamp; completion is reported as a marker log line. Poll with `get_logs --since "<timestamp>" --filter "<marker>"`.

Compilation and entering Play mode trigger a **domain reload** (static state is wiped). UnityUse survives this:

- **Pending intents persist** across reloads. Idempotent operations (e.g. `refresh_assets`) resume automatically; non-replayable ones emit an **abort marker** — the same marker name with `success:false`:
  ```
  [UnityUse] ===== run_tests finished: {"success":false,"error":"aborted by domain reload",...} =====
  ```
  Your `--filter` always terminates: either the real result or the abort marker arrives. Never poll indefinitely without a timeout.
- **Logs persist**: recent history is rehydrated after reload, so `--since` filtering keeps working across the boundary.

State files live under `.unityuse/` in the CLI's working directory (`connection` — usually the project root) and under `<projectRoot>/.unityuse/` in Unity (`session.json`, `logs/`). Add it to your project's `.gitignore`.

## UI Interaction (click_ui)

`click_ui` clicks uGUI elements without a mouse — for testing and automation:

```bash
# Click by path (raycast-validated in Play mode)
UnityUse click_ui "Canvas/Panel/OKButton"

# Click a screen point directly
UnityUse click_ui --pos=960,540

# Right-click / strict mode (fail if the target is covered by other UI)
UnityUse click_ui "Canvas/Item" --button=right
UnityUse click_ui "Canvas/OKButton" --require-hit
```

How it works (dispatch backend): computes the target's screen center → validates with an `EventSystem` raycast (reports `raycast_top` / `blocked` in the result) → dispatches PointerEnter/Down/Up/Click via `ExecuteEvents`. It exercises handler chains and raycast occlusion, but does **not** go through input modules or drive `Update`-loop `Input.mousePosition` polling — that needs the future `--real` (injected) backend.

**Edit mode:** event dispatch works; raycast validation is skipped (Canvas layout/raycasters only run in Play mode), reported as `raycast_validation: "skipped: ..."` in the result. `--require-hit` fails closed when validation is unavailable.

Typical verify-after-click loop:

```bash
UnityUse click_ui "Canvas/POI/ButtonPrototype(Clone)"   # click
UnityUse get_object "Canvas/DetailPanel"                # assert: Active: True
```

Note: `Destroy()` takes effect at end of frame — split click-then-assert across separate commands (each CLI call pumps frames).

## Edit Mode vs Play Mode

`execute_script` normally runs in **Edit mode**. Behaviors that silently differ from Play mode:

- **Coroutines never run in Edit mode.** Calling an `IEnumerator` method just builds the enumerator — nothing executes it (there is no player loop). Verify such logic by computing the expected values manually, or enter Play mode (`play_mode --action=enter --wait`) first.
- **`Destroy()` is deferred and may never land promptly in Edit mode** (it needs frame updates) — the old and new objects coexist, so measurements double-count (e.g. two stacked clones). Use `DestroyImmediate()` in Edit mode scripts; keep `Destroy()` for Play mode.
- **Canvas/RectTransform layout is not driven in Edit mode** — sizes may read `0×0` or stale template values. That is an environment limitation, not a scene bug; verify layout in Play mode.
- click_ui in Edit mode dispatches events but skips raycast validation (see the click_ui section above).

## Prefab Assets vs Scene Instances

- A scene instance with hundreds of property overrides is heavily customized — **never bulk-apply** overrides; fix the prefab asset itself or the single property you mean to change.
- **Fix the prefab asset, not just the scene instance.** A broken asset re-imposes its bad values on every load, so scene-instance patches keep getting wiped — the "same bug keeps coming back after reload" symptom. Fix the asset first, then re-check instances.
- `PrefabUtility.SaveAsPrefabAsset` **clears nested-instance overrides**: useful for cleaning, but it also unmasks latent prefab bugs those overrides were hiding (verify after saving) and destroys intentional overrides (back up first).
- A prefab shared as a template (e.g. a `*Prototype.prefab`) affects **every module that instantiates it** — one fix lands everywhere, and one regression breaks everywhere.
- Persisting changes: prefab asset edits via `SaveAsPrefabAsset` / `refresh_assets`; scene-instance edits need `EditorSceneManager.SaveScene(SceneManager.GetActiveScene())` in the script (or the user saving the scene).

## Before Bulk Modifications

1. **Back up files you rewrite** (`cp Foo.prefab Temp/Foo.prefab.bak`) — script file rewrites cannot be undone.
2. **Verify old values before writing** (read → compare → write). Scenes often contain several same-name objects (a name search hits multiple `AssemblyModel`s); disambiguate by full scene path or instance id before mutating.
3. After editing `.cs` files or assets: `refresh_assets` → `get_logs --since <timestamp> --level=error` → continue only when clean (see "After Editing .cs Files").

## Security Restrictions

Scripts **do NOT support** the following operations:

- File system: read-only whitelist methods on `System.IO.File`/`Directory` allowed within project directory, `dataPath`, `persistentDataPath`, `streamingAssetsPath`, and `temporaryCachePath`
- Network operations (`WebClient`, `HttpClient`)
- Process operations (`Process.*`)
- Reflection operations (`Reflection.*`)
- Lambda expressions, try-catch, switch, lock, async/await, class definitions
- LINQ only supports parameterless methods (`First`/`Count`/`Reverse`), not Lambda-based (`Where(x => ...)`)

## Debugging Tips

1. Use `log()` or `print()` to output debug info
2. Use `dump()` to inspect all variables at a point in the script
3. Use `findType("X")` / `canResolveType("X")` when type resolution fails
4. Use `get_logs` to view Unity Console logs
5. Check for errors with `get_logs` after script execution

## Typical Workflow

```
1. scan                    # Discover available instances
2. pair                    # Establish pairing
3. list_hierarchy          # Understand scene structure
4. get_object <path>       # Inspect specific object
5. execute_script <file>   # Execute operation script
6. get_logs                # Check execution results
```

## Error Handling

| Exit Code | Meaning |
|-----------|---------|
| 0 | Success |
| 1 | Error (connection failed, command execution failed, invalid arguments) |

## Runtime Live Debug

UnityUse can connect to **built/packaged Unity Players** (standalone Windows/macOS/Linux) for live debugging — not just the Unity Editor.

### How to enable

1. Add the `UnityUseRuntimeServer` component to any GameObject in your scene
2. Build and run the Player
3. Use `UnityUse scan` to discover the runtime instance (NamedPipe locally, or UDP beacon on LAN)
4. Use `UnityUse pair` to connect (auto-detects NamedPipe vs TCP)

### Available commands in Runtime mode

| Command | Supported | Notes |
|---------|-----------|-------|
| `scan` / `pair` | ✅ | Same as Editor; supports TCP via UDP beacon discovery |
| `list_hierarchy` | ✅ | Scene hierarchy (no Prefab/asset_path) |
| `execute_script` | ✅ | UCMD scripts |
| `get_object` | ✅ | `scene_path` / `instance_id` supported; `asset_path` limited to Resources folder |
| `find_objects` | ✅ | Name (substring/regex) and component type search fully supported |
| `list_addons` | ✅ | Same scanner as Editor (project files); built Players usually have no source .ucmd, so results may be empty |
| `click_ui` | ✅ | Dispatch backend, same as Editor |
| `get_logs` | ✅ | Ring buffer (last 1000 entries); supports level/filter/since/count |
| `capture_screenshot` | ✅ | Game view only; uses `ScreenCapture.CaptureScreenshot`, output to temp dir. Remote paths marked `(remote)`. |

> **Note**: The runtime server automatically enables `Application.runInBackground` to keep the pipe responsive when the Player window loses focus.
>
> **Log file**: The CLI has no standalone `ping` command (ping is only used internally for connection handshake and `play_mode --wait` polling), and no way to surface the runtime's `log_file_path`. For full log history beyond the 1000-entry ring buffer, read the Player log directly: on Windows it is `<user>/AppData/LocalLow/<company>/<product>/Player.log` (the path returned by `Application.consoleLogPath`).

## Full Reference
- Script Language Reference: [references/ScriptLanguage.md](references/ScriptLanguage.md)
