# USL Language Reference

## Script Form (Lexical)

- **One verb per line**; `//` line comments (the only comment form at the lexical level); the only block construct is `repeat N { … }` — **no variables, no control flow** (adaptive logic belongs to the agent orchestration loop)
- Durations must carry a unit: `30f` (frames, counted at 60fps) / `500ms` / `2s` — `wait 5` is a syntax error
- Paths containing spaces/special characters and expressions containing extra-lexical tokens (`> < ( )`) **must be quoted** (`screenshot "path.png"`, `wait-until-true "…"`)
- Verbs come in two families: **input verbs** (click/drag/type etc., physical input simulation, bound by the physical-fidelity contract) and **action verbs** (log/pause_editor/stop_play/screenshot/profiler etc., world and editor operations, no raycast/target semantics)

## Complete Verb Table

| Verb | Form | Frame Semantics |
|------|------|--------|
| move | `move <target>` | Teleports the pointer + hover dispatch, 1 frame |
| click | `click [left\|right\|middle] <target>` | down → 1 frame → up, spans 2 frames |
| key | `key down\|up <key name>` | 1 frame each (**P2**: requires the injected backend) |
| tap | `tap <key name>` | spans 2 frames (**P2**) |
| type | `type [@<target>] "text"` | one frame per character (**P2**) |
| drag | `drag <target> -> <target> [over Nf]` | down → interpolated movement (default 10 frames) → up |
| hold | `hold <key name> <duration>` | down → duration → up (**P2**) |
| scroll | `scroll [target] ±N` | wheel N ticks (positive = up); target omitted = at the current pointer, 1 frame |
| wait | `wait <duration>` | 30f=frames / 500ms / 2s |
| wait-until-active | `wait-until-active <path> [timeout 5s]` | polls the active state frame by frame |
| wait-until-log | `wait-until-log "filter" [timeout 5s]` | polls logs emitted after the script started (excluding the driver's own step echo lines) |
| wait-until-true | `wait-until-true "UCMD bool expression" [timeout 5s]` | polls any UCMD bool predicate; the expression must be quoted (contains > < ( ) and other extra-lexical tokens); strict bool, no truthiness; an evaluation failure is reported as step_failed (with the execute_script verification remedy) ≠ false |
| log | `log "message" [info\|warning\|error]` | timeline anchor, visible in get_logs (with the [USL] prefix) — marks key phases / self-certifies progress |
| pause_editor | `pause_editor [true\|false]` | freezes/resumes the editor in play mode (default true). What freezes is the player loop — the timeline itself also stops (that loop is its pump) and continues after an external resume; the edit loop is unaffected and execute_script remains available (orchestration barrier). The timeout clock runs on wall time: raise timeout_sec for planned long pauses |
| stop_play | `stop_play` | exits Play mode; the submitted script then finishes as aborted (its lifecycle is bound to the Play session, §13 — by design, not a failure) |
| screenshot | `screenshot ["path.png"]` | captures the Game view (path optional, relative to the project root; **must be quoted** — a bare word contains no `.`). Written to disk asynchronously at frame end: follow with `wait 10f` before reading the file. Same semantics as the capture_screenshot tool — the run snapshot's note carries the output path and the capture task id (backend/frame receipt: `status --task-id <id>`). Disclosure: the screencapture backend reads the Game view as composited on screen, so in a foreground editor an editor window overlapping the Game view can be baked into the image — cross-check suspicious content with capture_screenshot before treating it as scene problem |
| profiler_record | `profiler_record ["file.data"]` | starts performance recording; with a path = Profiler session file (.data), omitted = memory buffer. Pairs with profiler_stop |
| profiler_stop | `profiler_stop` | stops performance recording |
| repeat | `repeat N <single verb>` or `repeat N { … }` | fixed count, unconditional exit |

Key name = the Unity KeyCode enum name (no prefix): `key down LeftControl`, `tap Space`, `hold W`.

**Action verbs** (log/pause_editor/stop_play/screenshot/profiler_*) have no raycast/target semantics:
a `'!'` modifier is meaningless and is rejected by the validation layer; `'?'` tolerates editor-only unavailability (in a Player build with no editor host, it fails closed).

## Target Syntax and Coordinate System

The coordinate system is **unique**: rendered-frame pixels (editor = Game view size, Player = game window resolution, `Screen.width×height` — **not the physical monitor resolution**), origin bottom-left, y up. No normalization, no percentages, no top-left-origin flip.

| Syntax | Meaning |
|------|------|
| `Canvas/Panel/OKBtn` | Path (the default form, no prefix needed; clicks its screen center) |
| `OKBtn` | Single-segment path |
| `scene:MainScene/Canvas/Btn` | Scene-qualified (disambiguates identically named roots across scenes; for DDOL managers use `scene:DontDestroyOnLoad/...`) |
| `@Canvas/HUD/StartBtn` | @ is explicit sugar, same as the path |
| `@Canvas/HUD/StartBtn +0,-40` | Element center + pixel offset (40px up) |
| `"Scroll View/Content/SlotA"` | Quoted path: the name contains spaces/special characters (copy straight from list_hierarchy) |
| `960,540` | Bare screen coordinates (**in edit mode neither backend lands for real**: dispatch fails explicitly — raycast unavailable; injected reports completed but the input module ignores it, a silent no-op. For input verbs to actually hit → go to Play. Always prefer path targeting for positioning) |

**Path addressing shares its semantics with the other scene commands (get_object/list_hierarchy/find_objects)**:
everything goes through SceneAddress — the path returned by get_object (with its leading slash) can be copied and used directly;
for identically named roots across multiple scenes, the first in load order wins (use the scene: prefix to disambiguate). Interaction verbs require the target
to be activeInHierarchy and **raycast-hittable** — for off-screen targets or ones clipped by the ScrollRect viewport,
injected fails explicitly (`scroll` them into the viewport first), while dispatch keeps the shortcut semantics (warn and send anyway);
see the error semantics section for failure causes and handling.

**Priority**: path/@path → screen_rect from get_object → annotated screenshot (last resort).
The CanvasScaler/camera conversion chain happens only on the Unity side — never convert UI-local coordinates yourself.
3D objects (with a Collider/Renderer) work through paths too (bounds projection; the camera used is reported).

## Frame Semantics

Default timing principle: **stay close to physical reality** — reproduce the normal input distribution of the game under test, produce no mutated input.

- Between lines: an implicit 1-frame gap. This is the constructive guarantee that "the previous line's result is visible to the next"
  (Canvas layout rebuilds at frame end — click → new UI appears → clicking the new UI needs the inter-frame gap).
- `click`/`tap`: down and up are in separate frames. Same-frame down+up would let polling code (GetKeyDown) see
  a low-frequency untested state, so it is never produced.
- `type`: down/up per character, in separate frames.
- `hold W 30f`: explicit duration, overrides the implicit rule.
- `wait`: stacks on top of the implicit inter-frame gap.
- Throughput: 1-2 frames per line ≈ 30-60 actions per second at 60fps — already superhuman speed.
- Edit mode: a "frame" = one tick of EditorApplication.update; play mode = the player loop.

## Waits and Timeouts

For wait-family forms and frame semantics see the complete verb table above. A timeout fails by default (`finished_reason=wait_failed`);
the `?` suffix downgrades it to tolerated continuation: `wait-until-active? @Boss 3s` = wait at most 3 seconds, skip if it never appeared.

## Backend Capabilities

| Backend | Verbs | Status |
|------|------|------|
| dispatch (ExecuteEvents) | click / drag / move / wait* / repeat | ✅ always available |
| injected (Input System virtual devices) | all (including key / tap / hold / type) | ✅ available when the project contains the Input System package |

Backend selection: the `backend` parameter, auto (default; heuristic: the script contains keyboard verbs → injected; otherwise a scene EventSystem
using InputSystemUIInputModule → injected, legacy module → dispatch) / dispatch / injected.
Capability detection: the `usl` section of status (input_backends field).

**Backend semantics differ between edit mode and Play mode**: dispatch dispatches directly via `ExecuteEvents`, so it lands for real on
uGUI even in edit mode (except the `!` that depends on raycast verification — see the error semantics section). injected only writes virtual device state; UI events are
produced by InputSystemUIInputModule's processing, and that per-frame processing exists only in Play mode — **in edit mode, injected
verbs report completed but produce no UI events at all (a silent no-op)**. To make input actually hit the UI, use dispatch in edit mode
(or path targeting), and always run cross-frame input sequences / the keyboard family in Play.

injected covers: game logic that polls Input (direct reads of Mouse.current / Keyboard.current) +
uGUI driven by InputSystemUIInputModule. Note: typing text into uGUI fields (type) requires the project's own
InputSystemUIInputModule to be configured (a standard Input System project already is); projects on the legacy
StandaloneInputModule see only device state and no UI events — use click (dispatch) or
fill_inputfield instead. While running, it coexists with real physical devices (as a different device); exclusive test sessions are recommended.
**The play-mode virtual devices are shared at Play-session level** (one Mouse/Keyboard pair per session, reused across scripts;
during a script run the real mouse/keyboard are temporarily disabled and restored when it ends, torn down on exiting Play) — injecting
several scripts in a row never leaves device bindings dangling.
Input recording (initiated by a human via the Input Recorder panel / the Ctrl+Alt+R hotkey, no agent entry point) likewise depends on
the Input System (the capture layer lives in a conditional assembly); the recording artifact path is obtained via get_logs --filter "input_record finished" (the marker carries path=).

## Error Semantics

A failed intermediate step (target missing, `!` occlusion, wait timeout) **early-stops by default**: the world freezes at the point where the causal chain breaks
(with pause_on_finish), and later lines do not run — continuing to click on a wrong premise may corrupt state.

The four elements of an error report (the error of usl_status):
1. **Location**: line number + verb + the offending argument
2. **Reason**: see the reason detail table below
3. **Contextual relief**: a path failure lists the parent's actual children (the fix is often right there in the error)
4. **Remediation pointer**: whether to call find_objects, scroll, or add `?`

Failure reason details (the reason field of error and failures[]):

| Reason | Meaning | Handling |
|------|------|------|
| `target_not_found` | the path does not exist (the error attaches the parent's actual children) | fix the path from the list; use `find_objects` to find inactive objects |
| `un_hittable` | the target is active but off-screen, or clipped by the ScrollRect viewport mask — the raycast cannot hit it and a real user could not click it either (injected only) | `scroll` it into the viewport before interacting; `?` tolerates and skips |
| `occluded` | the target is in the hit chain but not the raycast top — the click would land on the topmost element | dispatch warns and sends anyway by default (shortcut targeting; the finished marker carries `warnings=N`); for "must hit the target" add `!`; injected events are delivered to the topmost element per the raycast landing point, matching where a real user's click would land |
| `wait_timeout` | wait-until-* was not satisfied within the timeout | raise the timeout or change the polling condition |
| `module_not_tracking` | injected play mode: the input module is not tracking the synthetic mouse (a scene change mid-run, or module warm-up in the first second or two after entering Play) — detected automatically before focusing/dispatching, blocking "fake success" | exit and re-enter Play once and resubmit the script; do not retry as-is |

Inactive targets are not interactable (the same on both backends) — use wait-until-active to wait for activation.

Severity modifiers (uniform across all verbs): the default sits in the middle (failure early-stops, occlusion warns); `?` steps down (failure is downgraded to a warning and the run continues);
`!` steps up (even occlusion fails — the physical meaning of "must hit": a real click only ever lands on the raycast top). **In edit mode raycast/occlusion
cannot be verified — `!` on a path target always fails explicitly** (`raycast skipped: edit mode — occlusion unverifiable
here; manual play-mode behavior may differ`) — scripts that need `!` must run in Play.

Parse errors are all reported at once (including nearest-verb suggestions); the script does not start.
