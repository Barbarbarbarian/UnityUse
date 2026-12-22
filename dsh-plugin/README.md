# dsh-plugin — DeepSeek Harness plugin for UnityUse

Drives the Unity Editor/Player as a DSH plugin over the **existing stateless UnityUse protocol**
(4-byte length prefix + JSON, one connection per command), as a peer of UnityUseCli —
no protocol changes, no UnityUsePackage changes.

> Editing this plugin's code? Read [AGENTS.md](AGENTS.md) first — module discipline, wire contracts, environment prerequisites, and integration steps all live there.

## Install into a profile

```sh
dsh plugin --profile <name> add <repo>/dsh-plugin
dsh --profile <name> --dump-config   # should show the "# == @unityuse/client-plugin-dsh" layer
```

## Tool surface

**The same tool surface as CLI/MCP** — status (ping), discovery (scan), scene (hierarchy/objects/search/references),
logs, script execution, tests, play mode, click/fill, the three USL commands, plus three doc tools.
The source of truth for the tool list and parameters is each tool's registration schema
(the `register-smoke` test asserts registration completeness); parameter names are the wire-level
snake_case ones. Every tool is a stateless short-lived connection, so the plugin cannot hog a
single-instance pipe and starve CLI/MCP.

For multi-editor / cross-project tasks (e.g. "read settings in project A, apply them in project B"),
first get the project names via `unity_use_scan` (local enumeration, no connection needed),
then target with the `project` parameter.

DSH-specific semantics:

- `wait` / `wait_timeout_sec` are waiting implemented **on the plugin side** (the server DTO has no
  such fields; they are stripped before forwarding) — `run_usl` / `play_mode` both poll
  `status(task_id)` on the stub-returned task_id, and a later run cannot steal the terminal state
  an earlier run is waiting on
- `unity_use_execute_script` is file-shaped on the Editor side (writes a `.ucmd` into the project
  and passes `script_path`; the response carries `data.return_value`/`data.output`);
  `unity_use_execute_code` is inline — the first choice for short probes
- `unity_use_refresh_assets` returns `task_id` and the pre-state; `unity_use_get_logs` filters on
  `task completed id=<task_id>` for completion; `unity_use_status`'s `task_id`/`tasks` parameters
  provide the post-domain-reload pull query, with the completion result's post-state as the final truth
- `unity_use_capture_screenshot`'s async path returns task_id + file_path — treat `status(task_id)` /
  `task completed` as the file's terminal state, and view the image with the host's own image tooling
- The three doc tools (`unity_use_script_ref` / `unity_use_usl_ref` / `unity_use_workflow`) ship a
  local markdown copy with the plugin and need no Unity connection; no arguments returns the overview,
  an unknown section errors and lists the available ones (same behavior as MCP)
- `pair` is not ported (each call resolves its target independently — `.unityuse/connection` +
  the `project` parameter + scan already cover it), nor are the `debug_*` pipe commands
  (MCP/CLI don't wrap them either; script debugging lives in the editor's Script Debugger window)

## Connection and target resolution

The `project` tool parameter matches the hash-stripped basename against live pipes and requires a
unique hit (zero or multiple hits error with the instances listed — bare names are no longer pipe
names themselves); when omitted, the plugin reads `.unityuse/connection` from the current working
directory (the same config file the CLI uses).

## Known boundaries / future

- True server-side event push needs an **additive** Unity-side change (e.g. a dedicated notification
  pipe) with an unchanged wire frame format — deliberately not in this version; the "live" feel
  comes from panels/polling
- `src/dsh/` currently holds only the host-side tools; a web panel (the client half) is the natural
  next extension
- UDP beacon auto-discovery is not implemented (`.unityuse/connection` / explicit project already
  cover the main scenarios)
