# UnityUse Workflow Guide

> **Read on demand**: this page = process orientation and workflows (start here); `script_ref(section)` = complete UCMD language reference and section index; `usl_ref(section)` = USL sequence scripts; `script_ref(section: "csharp_diff")` = behavioral differences from C#; `script_ref(section: "safety")` = safety boundaries and blocked categories.

## Quick Start

### 1. Scan available connections (optional)
```
scan()
```
This returns a list of all available Unity editor instances.

### 2. Pair with a Unity editor (optional)
If there is only one Unity instance, the tool pairs automatically. With multiple instances, the CLI auto-disambiguates by current working directory, while MCP requires explicit selection:
```
pair()  // auto-pair (only when there is a single instance; with multiple, the CLI auto-disambiguates by cwd when it uniquely contains one)
pair(project_path: "/path/to/MyProject")  // explicit pairing (also accepts a path suffix 'Dev/MyProject' or a directory name; instances are identified by project_path)
```
After pairing, other tools automatically connect to the paired instance.

> **💡 Reuse first, then script**: the `pair()` result includes a list of **existing Addons** in the project (name/description/category).
> This is the fastest way to learn a project's reusable scripts — **every time you take on a new task, check this list first** to see whether a ready-made Addon can be reused directly.
> When you spot a good match, use `list_addons(query: ...)` to look up its path and parameters, then call it with `execute_script(script_path: ...)`,
> avoiding a new from-scratch script every time (the list does not include test scripts inside packages).

### 3. Use tools directly
The MCP Server uses a stateless connection mode — each tool call establishes a connection automatically and disconnects when done. You can call tools directly without connecting manually:
```
list_hierarchy()  // connects, executes, disconnects automatically
```

### 4. Explore the scene
```
list_hierarchy()  // list root-level objects
list_hierarchy(depth: -1)  // list all objects recursively
get_object(scene_path: "Main Camera")  // get object details
find_objects(query: "Enemy")  // search objects
```

### 5. Check available scripts (strongly recommended: always read before writing scripts)
Before writing a new script, **always** check whether the project already has a ready-made Addon you can reuse directly. `pair()` returned a brief list; here you can look up paths and parameters by keyword:
```
list_addons()                       // list all
list_addons(query: "create")        // fuzzy filter by name/description/category
```
Once you find a suitable Addon, reuse it directly via `execute_script(script_path: ...)`; only consider writing a temp script when no Addon matches (see "Temp script workflow" below).

### 6. Execute scripts
**File vs inline — choose by reusability**:
- **Reusable/multi-line logic** → write a `.ucmd` file (or use an Addon directly), run with `execute_script(script_path: ...)`
- **1-3 line one-off probes/verification** → `execute_code(code: ...)` inline — no file round-trip, no `Temp/` litter, no delete_on_success accidental-deletion trap

```
execute_script(script_path: "create_cube.ucmd")
execute_code(code: 'log(GameObject.Find("Main Camera").name);')
```

> **Note**: `execute_script(script_path: ..., delete_on_success: true)` **deletes the script file** on success — meant for temp scripts; do not enable it for scripts you need to re-run. On failure, inline code is automatically dumped to `Temp/last_error_code.ucmd`; fix it and re-run via `execute_script`.

### UCMD can't express it? Drop to C# (fallback)

When UCMD cannot express a task, write real C# (e.g. `Assets/Editor/MyHelper.cs` with public static methods — Editor APIs OK there), compile it via `refresh_assets`, and call it back: `execute_code(code: 'return MyHelper.DoThing("x");')` (new files: import first via `execute_code` with `AssetDatabase.ImportAsset(path, ForceSynchronousImport)`; the compile triggers a domain reload — wait for it). Rules: **fallback only** when the UCMD workflow can't handle a task, not the default; the C# runs as project code — **the UCMD sandbox does not apply** (mind security); **clean up** task helpers when done (+ `refresh_assets`).

### 7. Verify the effect actually landed
**"Command succeeded" ≠ "effect happened"** — choose the verification method by action type:

| What to verify | How to verify |
|---|---|
| General results | `get_logs()` / `get_logs(level: "error")` |
| Compilation after editing .cs | `refresh_assets` returns `task_id` + PRE-REFRESH `script_compile` (unimported additions/deletions are invisible); the Task completion carries the final post-state verdict. `raced_assemblies` = an edit saved mid-compile is missing from the dll → refresh again; an unchanged dll mtime after a content-identical edit is normal. On `failed`: `failed_assemblies` are the assemblies that failed in the LAST compile round — fix those (the note and `first_error` lead with the root); `blocked_assemblies` / `blocked_by` are assemblies skipped because an upstream dependency failed (their earlier errors are stale — leave them until the root is fixed) |
| Async command results (refresh/tests/USL/screenshots) | commands return a `task_id` immediately — **poll `status(task_id: "<id>")`** until it reaches completed/failed/cancelled (MCP has no blocking-wait tool; each poll is one tool call, ~1s cadence is fine). Legacy markers are detail channels; `get_logs(since: "<response timestamp>", filter: "task completed id=<id>")` works if you prefer log filtering |
| Visual state | `capture_screenshot(view: "game")` — but for factual checks prefer reading back with `get_object`; screenshots are for visual confirmation |
| Scene side effects | `list_hierarchy` / `get_object` against expectations — **changes made before a failure are not rolled back**; `unity_console_errors` in the error response is a clue that Unity silently rejected something |

### 8. Run tests
After changing code, use `scan_tests` to discover relevant tests, then `run_tests` to verify:
```
// Scan all EditMode tests (returns assembly -> fixture -> test case tree)
scan_tests()

// Scan all modes (EditMode + PlayMode metadata)
scan_tests(test_mode: "both")

// Run all EditMode tests
run_tests()

// Run a specific fixture (use the full_name returned by scan_tests)
run_tests(fixture_name: "MyGame.PlayerTests")

// Run a single test case
run_tests(test_name: "MyGame.PlayerTests.TakeDamage_ReducesHealth")

// Terminal truth: one Task per submission. status(task_id) carries the summary;
// legacy scan_test/run_tests finished markers still carry the full tree/failure details.
status(task_id: "<task_id>")
```

> **Note**: both commands are asynchronous and return `task_id` immediately. NUnit test failures still complete the Task (the counts are the result); compile/stale/start failures terminate as `failed`. `run_tests` supports EditMode only.
>
> **Waiting (MCP-specific)**: there is no blocking-wait tool on this surface — **you are the polling loop**. Call `status(task_id: "...")` per tool roundtrip (~1s cadence is fine) until completed/failed/cancelled, or scope `get_logs(since: "<response timestamp>", filter: ...)` with the response's envelope timestamp. All three clients (CLI / MCP / DSH) end at the same unified Task lifecycle; only the polling loop's home differs — CLI blocks inside `await_log`, MCP polls from the agent, DSH blocks inside the plugin with `wait=true`.

---

## Typical Workflows

### Scene exploration workflow
```
1. scan() → discover available instances (optional)
2. pair() → pair (needed when there are multiple instances)
3. list_hierarchy(depth: -1) → understand the scene structure
4. get_object(scene_path: "...") → inspect a specific object
```

### Script execution workflow
```
0. The Addons list from pair() → first scan it for ready-made reusable scripts
1. list_addons(query: ...) → look up paths and parameters by keyword (write a new script only when nothing matches)
2. execute_script(script_path: "...") → run the script (Addon first, temp script second)
3. get_logs() → check the execution result
```

### Temp script workflow
For one-off operations:
```
1. Write a temp script to Temp/temp.ucmd
2. execute_script(script_path: 'Temp/temp.ucmd', delete_on_success: true)
3. The script is deleted automatically after it runs successfully
```

### Input-driven testing workflow (UI/game interaction)
To simulate user actions (click/drag/wait), use USL sequence scripts — **on first use, call usl_ref() for a syntax crash course**:
```
1. usl_ref()                              → crash course + verb quick reference + section index
2. run_usl(code: 'click Canvas/Panel/OKBtn', wait: true)   → inline single-line actions directly
   or: write a .usl to Temp/ and submit via script_path (multi-line scripts, with delete_on_success)
3. status()                         → usl section: final state / progress / errors, four essentials (on failure it lists the parent node's children)
4. When you need assertions: get_object to check state (the screen_rect field provides ground-truth screen coordinates)
```
Key points: coordinates = screen pixels with a bottom-left origin, prefer paths for targets; intermediate-step failures stop early by default (`?` tolerates / `!` is strict);
for one-shot operations (single click / text field fill), keep using click_ui / fill_input_field — more efficient.

### Test-driven workflow
Verify after changing code:
```
1. scan_tests() → returns task_id; status(task_id) / scan_test finished marker carries the tree
2. Find the fixture or test case related to your change in the test tree
3. run_tests(fixture_name: "...") → returns task_id; wait for task completed / query status(task_id)
4. Check passed/failed; on failures, locate the problem via message + stack_trace
```

---

## Path Format Notes

Scene object path format:
- Root-level objects: `ObjectName` (no leading slash)
- Nested objects: `Parent/Child/GrandChild`
- Spaces need quotes: `"Main Camera"`

Examples:
```
get_object(scene_path: "Main Camera")
get_object(scene_path: "Player/Weapons/Sword")
get_object(asset_path: "Assets/Prefabs/Player.prefab")
```

---

## Common Operation Script Examples

### Create an object
```csharp
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.name = "MyCube";
cube.transform.position = new Vector3(0, 5, 0);
```

### Find and modify
```csharp
var player = GameObject.Find("Player");
player.transform.position = new Vector3(10, 0, 0);
```

### Batch operations
```csharp
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}
```

### Access components
```csharp
var cube = GameObject.Find("Cube");
var rb = cube.AddComponent<Rigidbody>();
rb.mass = 10f;
rb.useGravity = true;
```

---

## Notes

1. **Auto-connection**: tools connect automatically to the paired Unity instance
2. **Project name changes**: when the same project's named pipe is renamed (e.g. a package upgrade changes the hash name), the config self-heals via project_path; only switching to a **different** project requires calling `pair()` again
3. **Script paths**: both absolute paths and paths relative to the project root are supported
4. **Safety limits**: read-only methods of `System.IO.File` and `System.IO.Directory` are allowed (paths restricted to the project directory); network, process, and other dangerous operations remain forbidden
5. **Main-thread execution**: all operations run on the Unity main thread and do not block the editor
6. **Version control**: add the `.unityuse/` directory to `.gitignore`; the pairing config is specific to the local environment

---

## Troubleshooting

### Cannot connect to Unity

**Symptom**: tool calls return "No Unity instance found" or "Connection failed"

**Troubleshooting steps**:
1. Confirm the Unity editor is running
2. Confirm UnityUsePackage is installed in the Unity project
3. Call `scan()` to check whether Unity instances are visible
4. If none are visible, check the Unity Console for error logs

**Common causes**:
- The Unity editor is not started or is compiling
- UnityUsePackage is not installed correctly
- The Unity project name contains special characters (they are replaced with underscores)

### Pairing config points to a dead named pipe

**Explanation**: when package upgrades or similar events change the named pipe name (`unity_use_<project_name>_<8-char_path_hash>`), the old config points at a pipe that no longer exists.

**Solution**:
Usually no action needed — for the same project the config self-heals via `project_path` (it re-points automatically and announces this on stderr). Only when you really want to switch to a different project:
```
pair(project_path: "/path/to/newprojectname")
```

### Multiple Unity instances and not sure which to choose

**Symptom**: returns "Multiple Unity instances found (N): ..."

**Solution**:
1. Call `scan()` to see all available instances (each with project_path / unity_version / responding)
2. Take the target instance's project path (scan output identifies instances by project_path)
3. Call `pair(project_path: "/path/to/target/project")` to pair; when your working directory is the target project, the CLI also auto-disambiguates by cwd

### Script execution fails

**Symptom**: `execute_script` returns an error

**Troubleshooting steps**:
1. Call `get_logs(level: "error")` to see the detailed error
2. Check the script syntax (call `script_ref()` for the syntax reference)
3. Check that the script path is correct
4. Check whether forbidden operations are used (file modification, network, process, etc.)

**Common script errors**:
- Using a variable without declaring it first
- Type mismatch
- Calling a nonexistent method or property
- Batch data comes from a JSON manifest → `System.IO.File.ReadAllText(path)` + `parseJson(text)` (Dictionary/List natives), then loop-expand and cross-check `created == items.Count` before returning — never hand-roll `Split('|')` positional encodings
- Class name missing a using directive or not fully qualified → use `getType("X")` / `findType("X")` (both return the `System.Type`; `"" + t` gives the full name; a bare short name shared by several types errors with the candidate list — use the full name it prints), `canResolveType("X")` to check whether the sandbox can resolve it
- Using forbidden APIs such as `Process.*`
- Using unsupported language features (statement-bodied lambdas, lock, async/await, etc.) — see `script_ref(section: "csharp_diff")` for details

### Test scan/run yields no results

**Symptom**: `scan_tests` returns an empty list, or the `run_tests` marker log shows `total: 0`

**Troubleshooting steps**:
1. Confirm the Unity Test Framework package (`com.unity.test-framework`) is installed in the project
2. Confirm the test assembly's `asmdef` includes the `UNITY_INCLUDE_TESTS` define constraint
3. `scan_tests(test_mode: "both")` tries both modes — Runtime test assemblies (`includePlatforms: []`) belong to PlayMode and are missed by the default `test_mode: "edit"`
4. With `scan_tests(assembly_name: "...")`, confirm the assembly name has no `.dll` suffix

### Test marker log never appears

**Symptom**: polling `get_logs` for a long time never surfaces the `scan_test finished` or `run_tests finished` marker

**Causes**:
- `scan_tests`: `RetrieveTestList` is frame-driven and asynchronous; if the Unity main thread is blocked for a long time after the callback is registered (compilation, large scene loading), the callback is delayed
- `run_tests`: the test run itself can take a long time; if a test loops forever or blocks the main thread, the marker never appears

**Solutions**:
- Wait for `refresh_assets` compilation to finish before running tests
- Check `get_logs(level: "error")` for test framework exceptions
- On timeout, manually open the Test Runner window in the Unity Editor to check test status

### Unity connection pipe dropped

**Explanation**: this is normal. The user may be stepping through code in a debugger, which can drop the pipe because the process stops responding.

**Solution**: no action needed. The next tool call reconnects automatically. If the project name has not changed, the pairing config is still valid.

---

## Getting More Help

- Call `script_ref()` for the full script language reference (with section index); `script_ref(section: "csharp_diff")` for behavioral differences from C#
