# USL Sequence Script Crash Course

USL (Unity Sequence Language) is a cross-frame sequence language: one action per line, **no variables, no control flow** (adaptive logic belongs to the agent orchestration loop).
Verbs come in two families:
- **Input verbs** (click/drag/type etc., physical input simulation, bound by the physical-fidelity contract — occluded/hidden targets are reported or rejected)
- **Action verbs** (log/pause_editor/stop_play/screenshot/profiler etc., world and editor operations).

Run: `UnityUse usl <file.usl>` (or the MCP tool `run_usl`; MCP `wait=true` blocks client-side). One accepted run returns one `task_id` — wait for `task completed id=<task_id>` or query `status --task-id`.

**Boundary with UCMD**: UCMD governs what the world "is like" (synchronous single-frame computation/manipulation), USL governs "when what happens" (cross-frame sequences). Decision trichotomy: observe → tools (get_object etc.); manipulate/compute → `execute_script`; sequence → `run_usl`.

## Minimal Working Script

```usl
// click → wait for the panel to appear → click confirm (path targeting, no coordinates needed)
click Canvas/Panel/OpenBtn
wait-until-active Canvas/Panel/ConfirmBtn timeout 5s
click Canvas/Panel/ConfirmBtn
```

Save as `.usl`, then run `usl <file>` and await its Task; on failure it early-stops by default and reports the four-element error (see below).

## Verb Quick Reference

| Verb | Form | Notes |
|------|------|------|
| click | `click [left\|right\|middle] <target>` | down → 1 frame → up |
| drag | `drag <target> -> <target> [over Nf]` | down → interpolated movement (default 10 frames) → up |
| move | `move <target>` | Teleports the pointer + hover dispatch |
| scroll | `scroll [target] ±N` | Wheel N ticks (positive = up) |
| type / key / tap / hold | `type [@<target>] "text"` etc. | Keyboard family — **requires the injected backend** |
| wait | `wait <duration>` | 30f=frames / 500ms / 2s (unit mandatory) |
| wait-until-active | `wait-until-active <path> [timeout 5s]` | Polls object activation |
| wait-until-log | `wait-until-log "filter" [timeout 3s]` | Polls logs |
| wait-until-true | `wait-until-true "UCMD bool expression" [timeout 5s]` | Polls any predicate (strict bool; evaluation error ≠ false) |
| log | `log "message" [info\|warning\|error]` | Agent-visible anchor on the timeline |
| pause_editor | `pause_editor [true\|false]` | Play mode freeze/resume (orchestration barrier) |
| stop_play | `stop_play` | Exits Play (this script then finishes as aborted by design) |
| screenshot | `screenshot ["path.png"]` | Captures the Game view (async; follow with wait 10f); receipt in the snapshot note (output path + capture task id) |
| profiler_record / profiler_stop | `profiler_record ["file.data"]` … | Performance recording pair (session file or memory buffer) |
| repeat | `repeat N <action>` or `repeat N { … }` | Fixed-count loop |

## Orchestration Paradigm: USL Segment → pause Barrier → UCMD Tools → Observe → Drive Again

```usl
click Canvas/Panel/OpenBtn          # drive to the key moment
log "arrived — pausing for computation"
pause_editor true                    # barrier: freeze the world (player loop stopped, edit loop still alive)
```

After pausing, `execute_script` (UCMD) remains fully available — compute/arrange/assert in the frozen deterministic world,
then unpause with `play_mode` or execute_script and submit the next USL segment (the next segment's
ScriptStarting automatically clears the pause left behind by the previous one). **For long pauses, raise timeout_sec**:
the timeout clock runs on wall time and keeps counting through the pause.

## Three Ground Rules

1. **Coordinates are rendered-frame pixels** (editor = Game view size, Player = game window resolution, `Screen.width×height` — **not the physical monitor resolution**), origin bottom-left — but prefer path targeting; coordinates are the secondary means; CanvasScaler conversion happens on the Unity side, never convert it yourself
2. **Lines are implicitly 1 frame apart** — the previous line's result is visible to the next line (layout rebuild happens at frame end)
3. **Failure early-stops by default**: append `?` on a line to tolerate failure and keep going, append `!` to strictly require a hit (occlusion = failure)

## Backends and Capabilities

- `--backend=auto` (default) selects automatically based on the script and the scene's input module;
- `--backend=dispatch` (ExecuteEvents) always available but lacks the keyboard family;
- `--backend=injected` (Input System virtual devices) covers the keyboard family and game logic that polls Input; requires the project to contain the Input System package.

Capability detection: the `usl` section of `status` (input_backends field).

## What to Do on Failure

- The four error elements (line number/reason/contextual relief/remediation pointer) are in the `error` field of `status`'s usl section — a path failure lists the parent's actual children
- **un_hittable** (injected play mode) → the target is off-screen or clipped by the ScrollRect viewport, and a real user could not click it either; `scroll` it into the viewport before interacting; `?` tolerates and skips (the dispatch backend keeps the shortcut semantics: warn and send anyway)
- `module_not_tracking` (injected play mode) → exit and re-enter Play once and resubmit the script; do not retry as-is
- To make the occlusion warning a hard failure → `!` strict mode

## Section Index

| section | Content |
|---------|------|
| `reference` | Full language reference: lexical form, complete verb table, target syntax, frame semantics, waits and timeouts, backends, error semantics |
| `examples` | Complete runnable examples (bound to the playground targets) |
