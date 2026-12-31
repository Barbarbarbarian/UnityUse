English | [简体中文](README.zh-CN.md)

# UnityUse

> Script is (almost) All You Need.

UnityUse lets your AI agent drive Unity smoothly, efficiently, and safely. Two purpose-built scripting languages — UCMD, the Unity operation command language, and USL, the Unity sequence language — cut tool-call rounds, execution wall-time, and token spend; a deliberately small set of tools backstops the work scripts don't do efficiently. With it, your AI agent runs the full loop of Unity operations — configure, modify, verify:

- Inspect project and scene information
- Build scenes, configure components in batch
- Reuse existing scripts (Addons) for common operations
- Run test suites, enter Play mode for automated testing, verify changes and debug through logs and screenshots
- Interleave work across multiple agent sessions; work on multiple Unity projects in parallel
- Combine all of the above with your harness's built-in tools (Claude Code, DeepSeek Harness, etc.) and whatever other MCP servers and Skills you have configured on it, to deliver complete features in Unity autonomously

UnityUse ships three harness integration surfaces (pick one): MCP, Skill/CLI, DeepSeek Harness plugin

<p align="center">
  <img src="Docs/Img/ATP_synthase_Demo.gif" width="720" alt="ATP synthase rotating-catalysis teaching demo GIF"/>
  <br>
  <em>An ATP-synthase rotating-catalysis teaching demo built end-to-end by an AI agent with UnityUse. As shown: 211 GameObjects (789 serialized objects) carrying 33 instances of 9 purpose-built MonoBehaviours across 227 serialized-field slots; a 260k-vertex lipid bilayer; 23 world labels; a 9-button Chinese HUD. The whole scene is built by 7 UCMD scripts; owing to UCMD's sandbox-security limits, loop-count cap and syntax expressiveness, the scripts call one editor-side C# helper only for mesh-editing operations; Play-mode behaviour lives in 12 runtime C# classes (9 MonoBehaviours + 3 static helpers); 129 EditMode tests guard all of it. Geometry is measured per-chain from cryo-EM structure 6J5J (1 unit = 1 nm); the mechanism — 8 H⁺ and 3 ATP per turn, protons riding the ring between the a-subunit half-channels, β cycling loose → tight → open every 120° — matches the cited literature. An earlier iteration of this scene served as the reference for the cross-tool benchmark below (the GIF shows the scene in its current state).</em>
</p>

## Why UnityUse

> "Less, but Better." — Dieter Rams

| Advantage | What it means |
| --- | --- |
| **Lean context** | No tool-per-Unity-API wrapping — the LLM's attention stays available for your project. The long tail of arbitrary Unity API calls goes to the script-execution tool; the rest of the tool set stays deliberately small, doing only what scripts can't do, can't easily do well, or do every day |
| **Scene scripting (UCMD)** | The purpose-built **UCMD** language for Unity editor and runtime operations. Highly C#-compatible syntax. Covers scene building, object assignment and wiring, with agent-friendly error messages; interpreted — edit the script and it runs, no compile or domain-reload waits; lives outside Assets/ and never enters the project's assemblies. Ships with its own reference docs, so the agent can consult them at any time |
| **Batch efficiency** | One script performs many operations, with no per-step round-trips; scripts are code — debuggable, parameterizable, reusable, packageable (Addons). Ships with Addons for common operations (like creating UI elements) |
| **A safety boundary you can trust** | The script sandbox blocks high-risk operations: network access, processes, file operations outside the project, JSON type injection, and more |
| **Timing scripts (USL)** | The purpose-built **Unity Sequence Language (USL)** orchestrates frame-level input timing — key presses, clicks, drags, holds, and combinations — plus editor actions |
| **Background editor automation** | After enabling Control Panel's "allow background running" (or a script opt-in), agent commands keep executing in an unfocused EditMode (idle updates throttle down), and Play mode keeps advancing while unpaused. The script sandbox also blocks APIs that pop modal dialogs (so you don't arrive at your desk in the morning to find the agent blocked by a save-scene prompt) |
| **Keeps working across domain reloads** | Stateless short-lived connections have no fear of the domain-reload blackout — long workflows (edit code → refresh → retest → verify in Play mode) never need a manual reconnect or editor restart (measured head-to-head against similar tools: zero human interventions across the whole benchmark cycle) |
| **Multi-session, multi-editor** | Connections are stateless and released after each call, so multiple agent sessions and multiple editor instances work in parallel without holding each other; supports workflows that need several editors open at once, like configuring project B's scene by reference to project A's |
| **Older Unity versions** | Unity 2022.3 (fully verified); Unity 2021.3 LTS (experimental). Legacy projects don't have to upgrade Unity to adopt it |
| **Runtime Player support** (experimental) | Drives packaged Runtime Players, not just the Unity editor — live debugging and LAN remote control (experimental) |
| **Cross-platform** | Windows (x64), macOS (x64 / ARM64), Linux (x64) |
| **Zero external dependencies** | No uv, pip, npm, or any other package manager to install — the release archives are self-contained and work out of the box (the one npm-distributed piece is the optional TypeScript CLI edition, see [The TypeScript CLI](#the-typescript-cli-edition)) |
| **Multiple ways in** | Agent Skill, CLI, MCP, DeepSeek plugin (DSH) — pick one. Works with various harness products, avoiding vendor lock-in |
| **Editor enhancements** | Hierarchy context menu, built-in Script Debugger, reusable Addon scripts — valuable without any AI attached |


The author benchmarked UnityUse against similar products on efficiency metrics. The benchmark task: rebuild a feature-complete ATP-synthase teaching demo scene from a written formal spec. The efficiency metrics are total tokens per chain (uncached input + cached input + output) and tool-call rounds — the two numbers that directly drive cost and execution time. Each product ran the task three times (n=3), on the same model, with context isolated via subagents. All products completed the task, and UnityUse led on every efficiency metric:

- **Total tokens (n=3 mean)**: UnityUse 8.4M–10.9M; alternatives 16.7M–24.5M
- **Tool-call rounds (n=3 mean)**: UnityUse **58.3–74.3** per chain; the four alternatives **113.0–139.3** per chain

<p align="center">
  <img src="Docs/Img/bench-tokens.png" width="49%" alt="Total tokens per chain (n=3 mean): UnityUse CLI/MCP/DSH 9.4M/8.4M/10.9M; four alternatives 16.7M–24.5M"/>
  <img src="Docs/Img/bench-rounds.png" width="49%" alt="Tool-call rounds per chain (n=3 mean): UnityUse CLI/MCP/DSH 65.3/58.3/74.3; four alternatives 113.0–139.3"/>
</p>

Full methodology and per-item data (quality-parity criteria, anti-cheat rules, cache-randomness effects on token counts, tokens per acceptance check, reference cost) live in the [v1.0.0 release notes](https://github.com/Barbarbarbarian/UnityUse/releases/tag/v1.0.0#performance).

## How UnityUse fits with a harness
A typical harness setup with UnityUse attached, covering the complete Unity development workflow:

```mermaid
flowchart LR
    AGENT["Harness (Claude Code / DeepSeek Harness etc. — pick one)"]

    subgraph NU["UnityUse integration (pick one)"]
        direction LR
        SKILL["Agent Skill<br/>(CLI + reference docs)"]
        MCPS["MCP Server"]
        DSH["DSH plugin"]
    end

    subgraph NATIVE["Built-in harness tools"]
        direction LR
        NT1["File editing<br/>(code, config files)"]
        NT2["Shell<br/>(filesystem management, running other programs)"]
        NT3["Web search & fetch<br/>(docs, references)"]
        NT4["Knowledge base<br/>(cross-session text / vector / multimodal extraction · storage & retrieval)"]
        NT5["Task planning / subagent management"]
    end

    subgraph OTHER["Other plugins / MCP / Skills (install as needed)"]
        direction LR
        O1["Asset creation<br/>(generate models / textures / audio)"]
        O2["DOCX / XLSX document skills<br/>(reading specs / config parameters)"]
        O3["IM / email / collaboration platforms"]
    end

    subgraph UNITY["Unity project"]
        direction LR
        PKG["UnityUsePackage<br/>UCMD · USL · Unity tool surface"]
        U1["Unity Editor / Player"]
    end

    AGENT --> NU
    AGENT --> NATIVE
    AGENT --> OTHER
    NU <--> PKG
    PKG -->|"Unity API"| U1

    %% Three-column layout: AGENT (left, rank0) → three groups stacked at rank1 (middle column) → Unity project (right, rank2+).
    %% Note: invisible pinning edges (~~~) split the groups onto different ranks horizontally in LR mode — the root cause of the earlier layout failure; do not add them back

    classDef nu fill:#2d7d46,stroke:#1a5c30,color:#ffffff,font-weight:bold
    class SKILL,MCPS,DSH,PKG nu
    style NU stroke:#2d7d46,stroke-width:2.5px
```

## Getting started

### Prerequisites

- Unity 2022.3 (fully verified); Unity 2021.3 LTS works but is an experimental target (see [Experimental features](#experimental-features))
- An AI harness that supports Skills / MCP (Claude Code, DeepSeek Harness, etc.)

No .NET, Python, or Node runtime to install — the release artifacts are self-contained executables (only building from source needs the .NET 10 SDK and PowerShell; see [Development](#development)). The optional TypeScript CLI edition below is the one path that does want Node — everything in Steps 1–3 does not.

### Step 1: download and unpack a release

Download a release from the [Releases](https://github.com/Barbarbarbarian/UnityUse/releases) page (e.g. `UnityUse_<version>_win-x64.zip`) and unpack it:

| Unpacked directory/file | Contents |
|------|------|
| `unity-use/` | CLI executable + SKILL.md + reference docs (for the Agent Skill integration) |
| `unity_use_mcp/` | `UnityMcpServer.exe` (for the MCP integration) |
| `unity_use_package/` | UnityUsePackage (install into the Unity project) |
| `Limitations.md`, `THIRD-PARTY-NOTICES.md` | Index of capability boundaries; third-party license notices (ANTLR/ModelContextProtocol/Microsoft.Extensions etc.) |
| `UserManual.md`, `IdePlugins/`, etc. | User manual, `.ucmd` syntax-highlighting IDE plugins |

> **macOS**: browser downloads carry the GateKeeper quarantine flag - after extracting, run `xattr -dr com.apple.quarantine <extracted dir>` once (or System Settings > Privacy & Security > Allow Anyway).

### Step 2: install the Unity package

- Package Manager (Window > Package Manager) → `+` → "Add package from disk..." → pick `unity_use_package/package.json` from the unpacked directory; or copy that directory straight into the Unity project's `Packages/` folder
- Or hand it to the agent: with the Agent Skill integration, the bundled SKILL.md knows how to install the package from `unity_use_package.zip` in the skill directory — "set up this Unity project" suffices (the import runs when the editor gains focus)
- Install the dependency `com.unity.nuget.newtonsoft-json` via the Package Manager

### Step 3: connect your harness

> All three surfaces are equivalent (the same UnityUse service and the same tool surface behind them); pick whichever fits your harness ecosystem. UnityUse only fills in the Unity piece of the puzzle — it combines with your harness's built-in tools and other plugins rather than replacing them.

- **Agent Skill/CLI** — no resident process: prefer your harness's native skill-install flow (an "Install Skill" button picking the skill directory), or point the AI agent's skills directory at `unity-use/`; the agent discovers it and drives Unity through the UnityUse CLI.
- **MCP** — register `UnityMcpServer` in the agent's MCP configuration, following your harness's own instructions. Claude Code's `.mcp.json`, for example:

```json
{
  "mcpServers": {
    "unity-use": {
      "command": "C:/path/to/<unpacked-dir>/unity_use_mcp/UnityMcpServer.exe"
    }
  }
}
```

- **DeepSeek plugin (DSH)** — the native integration for DeepSeek Harness users: install `unityuse-client-plugin-dsh-<version>.tgz` from the release into DeepSeek Harness, and the same core tools surface as host-native tools (no schema discovery needed), in-process with the harness, with structured errors and hints passed through natively.

All three surfaces carry the `workflow` / `script_ref` / `usl_ref` self-serve documentation tools.

> **Acceptance check**: in Unity, **Tools > UnityUse > Control Panel** should show the service running; then give the AI one instruction: "list the objects in the open Unity scene".

### The TypeScript CLI

The same CLI command surface also ships as a dependency-free Node bundle on npm — for skill platforms that reject binaries, or anywhere `npx` beats downloading an archive:

```sh
npm install -g unityuse    # or: npx unityuse <command>
```

Same commands, same flags, same `--json` contract and exit codes as the .NET CLI — parity is CI-locked by golden cases recorded from the .NET engine and re-shot from every build. `unityuse version` prints a build string ending in `.ts` so the two engines are never confused. Requires Node 18+ (or bun) and the Unity package installed editor-side; connection pairing behaves exactly like the .NET CLI. Development details live in [UnityUseTsCli/AGENTS.md](UnityUseTsCli/AGENTS.md).

## Use cases

> Many scene operations need the AI to know where an object is first: right-click the object in the Hierarchy → **GameObject > UnityUse > Copy Scene Path**, and paste the copied `Path/To/Object(InstanceID: 123)` into the prompt.

- **Detect open projects**: "Which Unity projects are open right now?"
- **Create objects in a scene**: "Create a dialog in the scene's Canvas with a title, a description, an OK button, and a Cancel button"
- **Build a simple scene**: (assuming ProBuilder is imported) "Build a castle in the open Unity project's scene — use ProBuilder or Primitive geometry." Ready-made scripts live in `UnityUsePackage/Samples~/UCMD/`: `castle.ucmd` (Primitive version) and `castle_pb.ucmd` (ProBuilder version); call them with `execute_script` or through the UCMD Script Debugger to reproduce the image below
- **Configure a scene**: (copy the object path first) "Configure the ToBeConfigBehaviour components on all children of Path/To/ObjsToConfig(InstanceID: 0123456) according to the file @C:\Path\To\UnityProject\Configs\LevelConfig.csv"
- **Use a custom Addon**: "Use @C:\Path\To\UnityProject\UcmdAddons\BatchConfig.ucmd and follow the instructions in @"C:\Path\To\UnityProject\Docs\Spec.md" to configure the current scene."
- **Debugging**: (copy the object path first) "Path/To/Panel(InstanceID: 012345) doesn't show up after clicking Path/To/Button(InstanceID: 6543210) — why? The editor is in Play mode and paused; take a look"
- **Write code, configure the scene, test — closed loop**: "Implement the complete feature: clicking Path/To/Button(InstanceID: 012345) in the scene pops up a dialog showing "Hello UnityUse!", closed by clicking "OK". Test and verify it when done"
- **UI timing operations**: "In Play mode, drag the item in inventory SlotA to SlotB, and the moment the settlement panel appears, click Confirm" — frame-level timing goes into a `.usl` script for Unity to execute per frame (see the USL section under "Scripting")
- **A full demo built autonomously from an empty project**: "From an empty scene (UI asset pack only), build an ATP-synthase rotating-catalysis teaching demo: F0/F1 structure and proton flow, β three-state cycle, counter, interactive UI, three camera positions, plus tests and a README — mechanism-correct (8 H⁺ and 3 ATP per turn)." Four iterations drove the whole build through UnityUse alone, zero manual edits throughout; the hero GIF above shows the demo in its current state
- **Multi-round iteration on human acceptance feedback**: hand the findings over one by one ("the slider won't drag", "ADP+Pi should be two separate models", "the γ cam phase is out of sync with the state wave"), demanding "fix each item with numeric verification (0.000 minimum distance between path and channel markers), all tests passing, zero regressions" — the same agent across multiple rounds closed all 13/13 items

![Actual output of the simple-scene case: two castles built from primitives and from ProBuilder respectively](Docs/Img/Castles.png)

*The image above is the actual output of the "build a simple scene" case — one prompt, two castles, one from primitives and one from ProBuilder (Unity Scene view).*

## Core tools

#### Connection
| Tool              | Runtime | Description                                                                                       |
| --------------- | :-----: | ------------------------------------------------------------------------------------------------ |
| `scan` / `pair` |    ✓    | Scan for and pair with Unity instances (no pair on DSH — connections come from the session cwd / project argument; local pipes always scan; LAN requires UDP discovery explicitly enabled on both ends, or a direct host:port) |
#### Scene exploration & reading
| Tool | Runtime | Description |
| --- | :-----: | ------ |
| `list_hierarchy`                      |    ✓    | List the scene hierarchy                                                                 |
| `get_object`                          |    ✓    | Detailed properties of a GameObject                                                     |
| `find_objects`                        |    ✓    | Search scene objects (name / component type)                                                        |
| `find_references`                     |    -    | Find every scene object referencing a given object (Editor only)                                          |
#### Script execution & reuse
| Tool | Runtime | Description |
| --- | :-----: | ------ |
| `execute_script`                      |    ✓    | **Execute a script (the core tool)**                                                           |
| `execute_code`                        |    ✓    | Run inline UCMD code (1–3 line probes; failures dump Temp/last_error_code.ucmd)                   |
| `list_addons`                         |    -    | List available Addon scripts                                                         |
#### UI interaction & timing automation
| Tool | Runtime | Description |
| --- | :-----: | ------ |
| `click_ui`                            |    ✓    | Click a UI element (dispatch backend: raycast validation + pointer event sequence; edit mode degrades to dispatch only)                         |
| `fill_input_field`                    |    ✓    | Fill input-field text (TMP and legacy types; CLI namesake)                          |
| `run_usl`                             |    ✓    | Run a USL timing script; one task_id per accepted run (CLI namesake)                                  |
#### Async & observation
| Tool | Runtime | Description |
| --- | :-----: | ------ |
| `get_logs`                            |    ✓    | Fetch Unity Console logs (ring buffer on Runtime)                                     |
| `await_log`                           |    -    | CLI only — block until a log entry appears (currently single-connection polling; reload-surviving reconnect tolerance and MCP parity are planned)      |
| `status`                              |    -    | Instance snapshot; the editor additionally supports `--task-id` for a single task and `--tasks` for active/recent tasks                    |
| `version`                             |    -    | CLI version, build commit, and protocol version (`--version` / `-v` synonyms); purely local, never touches Unity — cross-check against `status`'s `package_version`      |
| `capture_screenshot`                  |    ✓    | Screenshot; the async path returns a task_id, terminated by file landing or timeout (Runtime uses ScreenCapture)                  |
#### Project iteration: compile · test · profile
| Tool                | Runtime | Description                                                                     |
| ----------------- | :-----: | ---------------------------------------------------------------------- |
| `refresh_assets`  |    -    | Refresh and compile; returns task_id + pre-state; the Complete marker carries the final verdict from after the domain reload (Editor only) |
| `scan_tests`       |    -    | Scan NUnit tests (async task + compatibility marker, Editor only)                           |
| `run_tests`       |    -    | Run NUnit tests (async task; NUnit failures still report completed, EditMode only)                 |
| `play_mode`       |    -    | Enter/exit Play mode (Editor only; the task survives the domain reload it triggers)                               |
| `profile_analyze` |    -    | Profiler frame analysis (Editor only; CLI namesake)                                       |
#### Self-serve docs
| Tool | Runtime | Description |
| --- | :-----: | ------ |
| `workflow` / `script_ref` / `usl_ref` |    -    | Self-serve documentation tools (content embedded in the binaries, usable offline; the CLI integration also ships the same files in a references/ directory)                    |

#### Surface differences (CLI / MCP / DSH)

The underlying contract is identical across the three, and the tool sets are nearly identical. The main differences are call shape and the availability of blocking tools:

| Dimension       | MCP Server                        | DSH plugin                                                        |
| -------- | --------------------------------- | ------------------------------------------------------------- |
| Call shape     | MCP tools (snake_case, self-describing schema)     | Host-native `unity_use_*` tools (no schema discovery)                            |
| Waiting      | No blocking waits — the agent polls `status(task_id)` | `wait=true` (play_mode / run_usl) polls status inside the plugin; one call to terminal state          |
| Per-call time ceiling | Bound by the host harness's wall clock (tens of seconds to minutes)       | No host wall clock                                                         |
| Result shape     | Structured JSON (errors array)               | Structured errors/hints passed through natively                                                  |
| Distinctive      | Resident server process; the tool schema is the documentation        | In-process with the host                                                        |
| Cost/limits    | One resident server process per session                 | DeepSeek Harness only; no pair (connections come from the session cwd / project argument) |

The authoritative reference is built into the tools themselves:
- CLI: `UnityUse help <command>`
- MCP: the tools/list schema
- DSH: the host-native `unity_use_*` tool descriptions

## Scripting

### UCMD (Unity command script): the AI-driven main path

`execute_script` is the core entry point for AI-driven Unity work. C#-style scripts call any Unity API directly:

```csharp
// Create an object
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.transform.position = new Vector3(0, 5, 0);

// Add a component
cube.AddComponent<Rigidbody>();

// Set the material
var renderer = cube.GetComponent<MeshRenderer>();
var mat = new Material(renderer.sharedMaterial.shader);
mat.color = Color.red;
renderer.sharedMaterial = mat;

// Batch-create
for (var i = 0; i < 10; i++) {
    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
    sphere.transform.position = new Vector3(i * 2, 0, 0);
}
```

Throwaway-script workflow: the AI writes a temp script file (e.g. `Temp/xxx.ucmd`) → calls `execute_script(script_path: "Temp/xxx.ucmd", delete_on_success: true)` → the file is cleaned up automatically on success.

#### Addons: reusable parameterized UCMD scripts

An Addon is a `.ucmd` script with `@name`/`@param` metadata — one script that the AI can invoke directly via `execute_script(args: ...)`, or that a human can run by hand:

```
// @name Create GameObject
// @description Creates a new GameObject
// @param name : string = "GameObject" "Object name"
// @param position : Vector3 = {x:0, y:0, z:0} "Initial position"

var newGo = new GameObject(name);
newGo.transform.position = position;
return newGo;
```

Built-in Addons cover UI element generation (toggle/slider/scroll_view/dropdown/input_field/button), scene-object operations, asset queries, an input playground, and more; the `list_addons` tool lists the Addons in the project directories, filterable by name/description. Write a `.ucmd` file with `@name`/`@param` metadata, save it in a project directory, and the `list_addons` tool discovers it.

### USL (Unity Sequence Language): frame-level timing automation

An AI agent's observe–decide round-trips take seconds; a game's reaction window is frames. Timing operations like "click Confirm the moment the panel appears" or "hold for 30 frames, then release" can never be hit by per-step agent polling. USL (Unity Sequence Language) dispatches the whole sequence in one shot, scheduled per frame inside the Unity process:

```usl
// Login flow: focus the field → type character by character → submit → wait for the main HUD
type @Canvas/Login/UserField "agent@test.dev"
type @Canvas/Login/PassField "s3cret"
click @Canvas/Login/SubmitBtn
wait-until-active Canvas/MainHUD timeout 5s
```

- **Line-oriented timing language**: one action per line (click / drag / hold / type / key / scroll / wait…), targets by object path first (`@Canvas/HUD/StartBtn`), coordinate system pinned to screen pixels with the origin at bottom-left. Default timing stays physically honest — implicit frame gaps between lines, click press and release on separate frames; no single-frame down+up mutations a real player would never produce
- **The wait family queries game state**: `wait-until-active` / `wait-until-log` / `wait-until-true "<UCMD bool expression>"` — timing scripts can query arbitrary game state through UCMD expressions (a one-way bridge: USL queries state; UCMD never drives input)
- **Explicit failure semantics**: an intermediate-step failure stops the run by default; `?` marks a line as best-effort, `!` marks it as must-hit; `pause_on_finish` freezes the editor after the run (Editor only) — "the world only advances while the script drives it": the agent asserts and computes in that paused, deterministic world, then submits the next segment
- **Two backends, auto-selected**: dispatch (uGUI event dispatching, usable in edit and play mode) and injected (Input System virtual devices, visible to the real input pipeline — the game's own polling code sees the input too; experimental). Live run state is queryable in `status`'s usl section (USL runs finish in seconds and have no external abort command — a runaway run is bounded by wait timeouts)
- **Human-in-the-loop**: the editor's built-in Input Recorder records real human input into `.usl` scripts ([recorder guide](Docs/USLRecorder.md)) — a human demonstrates once, the agent verifies and repeats it N times; runnable samples in `UnityUsePackage/Samples~/USL/`

Run: submit with `run_usl` — one task_id per accepted run; terminal state via `await_log "task completed id=<task_id>"` or `status --task-id` (progress also lives in status's usl section). Syntax and execution semantics are available to the agent through `usl_ref`; the full design is in the [USL design doc](Docs/USL.md).


## Works without AI too

These entry points work directly inside the Unity editor, with no AI integration at all:

| Entry point                                                         | Description                                                                                                               |
| ---------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| **Script Debugger** (`Tools/UnityUse/Script Debugger`) | A full script IDE: syntax validation, multi-error collection, execution, **step debugging** (Step Into / Run To Line), variable snapshots, parameter panel                                              |
| **Addon browser** (`Tools/UnityUse/Browse Addons...`)      | Browse/search all Addons in a popup window, one-click open                                                                                             |
| **UcmdFileBehaviour** component (experimental)                             | Attach to a GameObject and bind a `.ucmd` file; functions in the script like `Awake`/`Start`/`Update` map automatically onto Unity lifecycle events; hot-reload after editing the script at runtime (Inspector button, same-named variables preserved) |
| **UcmdInlineBehaviour** component (experimental)                           | The script lives directly in an Inspector TextArea — no external file, ideal for quick prototypes; hot-reload too                                                               |

Typical uses: quick prototype validation, designers writing simple interactive behaviors, runtime hotfixes.

## Experimental features

The following features are **usable, but experimental**:

- **Runtime Player support** (the Player side of both platforms): functional and manually verified, but the comparative benchmark work centered on the editor; networking/beacon/sandbox differences got thinner investment
- **Script step debugging** (SteppableExecutor + Script Debugger): limits like atomic try-catch execution are long-standing
- **UcmdBehaviour components** (UcmdFile/UcmdInline): a side branch that runs UCMD scripts through MonoBehaviour lifecycle methods at runtime — orthogonal to the agent mainline
- **IDE plugins** (VSCode debug adapter + JetBrains syntax package): downstream of step debugging, for handwritten `.ucmd` scenarios
- **Trigger rule engine** (editor-side `TriggerRuleManager`): the UCMD builtin entry was removed (orchestration is not a scripting language's job); the engine is retained as the substrate for a future USL timeline-orchestration design — no external entry point until it settles
- **USL injected backend** (`--backend=injected`): needs the Input System package and input-module tracking state; environment-sensitive — the dispatch backend and the USL language itself are the stable surface
- **Unity 2021.3 LTS support**: compilation and the headless test suite pass fully (including version-guard closure of 2022-only APIs), but field verification is thin; 2022.3 is the battle-tested baseline
- **UCMD Addon packs**: a graphics/debug pack (frame_frozen_probe, mesh_renderer_inventory, read_render_texture, ssao_settings, unowned_mesh_audit — smoke-level verification) and a UI-controls pack (create_dropdown, create_scroll_view, create_slider, create_toggle, create_input_field — create_slider has dedicated tests, the rest have no systematic coverage). All field-used, none thoroughly tested; non-shared-surface issues queue under the experimental policy instead of blocking releases
- **Linux support**: the release pipeline can produce linux-x64 archives; the CLI has real author usage debugging a Player in an offline Linux VM, but editor driving, MCP, and the rest of the full surface are not systematically verified

## Development

```bash
# Build the whole solution
dotnet build

# Build release artifacts (CLI/MCP binaries + Unity package + docs; layout in Getting started)
pwsh ./publish.ps1              # default win-x64; -Platform all | linux-x64 | osx-x64 | osx-arm64

# Full Unity-package test suite (headless, no editor needed; the first run imports and is slow)
pwsh tools/headless-tests/run-tests.ps1

# Build the DSH plugin package (dsh-plugin, collected by the root publish script)
cd dsh-plugin && pnpm build && pnpm pack && cd ..
```

UCMD grammar/executor changes go through the dump-diff corpus regression (`tools/UcmdHarness`); versioning, release, and doc-sync conventions are in [AGENTS.md](AGENTS.md).

## Build provenance & auditability

CLI/MCP ship as .NET self-contained executables, so users can run them with no dependencies or frameworks to install. The release artifacts **intentionally** keep their debug symbols, so you can audit the binaries for security risk. The symbol files can be deleted at any time without affecting function.  
`SHA256SUMS` in the release directory records the SHA-256 of every archive in each release. You can build from source with the same-version .NET SDK and verify the binaries you received against the checksums.

## FAQ

> Q: **We're still on Unity 2022 LTS — can we use it?**  
> A: Yes. Many of the author's own projects are on Unity 2022 and 2021, and UnityUse is deeply integrated into the author's own workflow for maintaining those older projects.

> Q: **What is the relationship between UnityUse and XXX MCP/CLI/Skill?**  
> A: UnityUse was written from scratch to solve the author's own work pain points and has been improved continuously over months. It is not based on any existing official or third-party project, so other solutions' features and limitations may not apply to this project. This project has no affiliation with Unity Technologies or the Tuanjie engine (Unity China).

> Q: **Unity officially ships an MCP/CLI/Skill too — how does UnityUse differ?**  
> A: The official offerings differ in scope: the official MCP is an interface into Unity; the CLI centers on driving project creation, CI, and similar business flows; the Skill focuses on providing Unity domain knowledge — and they require Unity 6 or newer. UnityUse's MCP and CLI capabilities are close to equivalent, and its Skill is a wrapper over the CLI. UnityUse's minimum version is Unity 2021. The official offering includes asset-creation features; UnityUse does not provide those.

> Q: **Which surface should I use — Skill, CLI, MCP, or the DSH plugin?**  
> A: The backends are completely identical across surfaces, the capabilities highly converged, and all carry their own help docs. Async commands (refresh assets / tests / screenshot / USL) return a task_id immediately on all three surfaces and reach terminal state via status — immune to host wall-clock limits. Differences worth knowing:
> - MCP: the interface format enforces structured data — tool calls usually succeed at a higher rate, with fewer command-character escaping problems — but each agent session runs and keeps one UnityUse MCP process alive; and harnesses generally cap a single tool call by wall clock (tens of seconds to minutes), so long-running synchronous operations don't fit MCP (async commands unaffected).
> - CLI/Skill: the CLI is a command-line program usable by human users, while deeply optimized for agent workflows. It doesn't need to stay resident in memory. The Skill wraps the "CLI program + manual" into a form that's simpler to configure in harness products. The CLI carries its own help docs and works without the Skill wrapper. The trade-off: character-escaping parse problems are more likely. Exit codes distinguish error types, handy for shell-script branching. The CLI also runs entirely outside harness products — the author has used it by hand to debug a Unity-built program in an offline Linux VM with no harness installed.
> - DSH plugin: in-process with DeepSeek Harness, structured errors and hints pass through natively; waiting commands (Play/USL) support wait=true for terminal state in a single call, and the native tool surface has no host wall clock (timeout_sec capped at 3600s, wait budget uncapped). But only one harness product — DeepSeek Harness — can use it.
> - Long-operation picks: long-running synchronous operations (builds, large batch scripts, long waits) are not recommended over MCP (host wall-clock cap) — call the CLI from the host shell (--timeout up to 3600s) or the DSH plugin surface (no host wall clock); this is also the usual shape for CI scenarios.
>
> The author personally uses the CLI most, mainly because debugging, improving, and updating it is more convenient. The author makes no special recommendation of any surface.

> Q: **What models can use it smoothly?**  
> A: The author uses GLM 5.x, Kimi K3, and DeepSeek v4.x. Models with native vision are recommended. UnityUse post-processes UGUI object output to include layout information, so even a model without vision can, in most cases, build and debug UI without trouble.

> Q: **Why not use C#, Lua, or another existing language as the script?**  
> A: C# has several traits that unfit it as a Unity editor-operation language:
> - It can trigger domain reloads that cost tens of seconds, during which human and agent alike can only wait
> - Roslyn-based dynamic compilation can't unload the code from memory until the editor closes
> - A moment's carelessness mixes editor-operation code into business code, and it enters the .NET assemblies
> - C# is too powerful — the safety and controllability of executed code can't be guaranteed
>
> Lua is skipped not because the author dislikes it (Programming in Lua by Roberto Ierusalimschy is a book the author has read repeatedly), but because:
> - It doesn't look like C#, diverging from the Unity-related corpus LLMs train on most
> - Lua's own data structures gap with C#'s
> - Each different Unity binding layer brings its own extra pitfalls
> - Script safety then depends on the host configuring the Lua VM sandbox correctly (trimming os/io libraries as needed) — a large configuration surface, easy to get wrong
>
> A purpose-built UCMD brings these benefits:
>  - No recompile, no domain reload. Many scripts are use-once-and-discard; writing and running UCMD never waits tens of seconds for a reload before each execution, and nothing stays resident in process memory afterward
>  - Can live outside the Assets directory, never mixing into business code or entering the .NET assemblies
>  - Generated scripts stay lean: common namespaces like UnityEngine are imported by default — no using directives, class definitions, or other template code
>  - A customizable safety model: disable sensitive APIs, cap maximum object creation and execution time, and so on
>  - An addon system: a script is itself a reusable addon, callable with parameters
>  - Highly C#-compatible syntax: easy for LLMs to generate from their Unity C# training corpus, and if someday you do want a UCMD script as a real C# script, it converts easily — in most cases it pastes straight in unchanged
>  - Tolerant syntax with guided errors: LLMs make mistakes. Owning the language makes it easy to accept code a C# compiler would reject but that is actually unambiguous, and to shape the error messages so the LLM gets back on track in as few rounds as possible
>
> As a fallback: if you truly hit a task UCMD can't finish, you can still write a C# script, import it into the current assembly via the refresh_assets tool, and call the freshly-imported C# code from a UCMD script. For safety and efficiency reasons, UCMD is still recommended for the vast majority of editor-operation tasks; use the C# path only as the fallback when UCMD genuinely can't cope.

> Q: **Does UCMD need to be learned separately?**  
> A: UCMD is a language highly similar to C# but not identical, so yes, it needs learning. But every surface of UnityUse carries its own reference docs, making it easy for the agent to learn before working; the agent's learning cost amortizes across long-task rounds; and good error guidance lets the agent return to track quickly after mistakes. Alternatives not built on a custom scripting language have their own learning costs too — loading tool descriptions into context, for instance, also spends tokens and adds tool-call rounds. On balance, the author judges that UCMD's advantages outweigh the burden of its learning cost.

> Q: **Does UnityUse support / plan to build XXX feature?**  
> A: UnityUse focuses on being the bridge between harness products and the Unity editor, letting AI agents use Unity smoothly. The following capabilities fit better with the harness itself or with tools plugged into the harness:
> - A full harness product. It will not become "an OpenClaw / Claude Code for driving Unity" — instead, you plug UnityUse into the harness you already prefer: no data migration, no major rework of work habits, and your freedom to choose a harness stays fully preserved.
> - Tools that harness products normally integrate themselves, like file-editing tools and filesystem-management tools
> - Asset-generation pipelines, like 3D-model and texture generation beyond what the Unity API offers

> Some features contradict UnityUse's design philosophy and positioning, so they are deliberately not built:
> - Thin wrappers of Unity APIs, like creating a GameObject
> - A UCMD bytecode compiler or bytecode VM: UCMD's position is a scripting language for agents operating the Unity editor and runtime; the performance gains of bytecode execution don't cover the costs of the added complexity and debugging difficulty
> - Fuller hot-reload support, module references, custom classes, coroutine/thread/Task scheduling for UCMD: these violate UCMD's position as "an agent-facing Unity editor and runtime operation language", and C# should not be reinvented. Within the principle of not violating UCMD's position, future evolution will narrow the syntax gaps with C# as much as possible.

> Q: **Can a UCMD addon I downloaded from the internet carry a virus?**  
> A: The UCMD execution environment already disables or restricts a wide range of unsafe C# and Unity features — filesystem, process, and network APIs among them. The project has been through multiple rounds of internal red-team testing and fixed many security issues found along the way. Even so, there is no guarantee that every possible malicious attack shape has been enumerated. **Note: this protection covers the UCMD script itself only** — if an addon bundles C# assemblies or installs as a Unity Package, that C# code compiles into the editor, outside the UCMD sandbox, and must be treated like any third-party code. So the general rule — trust no executable or script downloaded from the internet — applies to this project too.

## Documentation

- [User manual](Docs/UserManual.md) - installation, configuration, and full feature reference
- [Design decisions](Docs/DesignDecisions.md) - design philosophy, architecture boundaries, and non-goals
- [Highlights](Docs/Highlights.md) - the complete highlights list (AI error engineering / grounding / USL / sandbox / debugging & regression)
- [Architecture](Docs/ARCHITECTURE.md) - system architecture and transport details
- [Script language](Docs/Embedded/script_ref/overview.md) - UCMD crash course and section index (same source as the `script_ref` tool)
- [C# compatibility](Docs/CSharpCompatibility.md) - behavioral differences between UCMD and C#
- [Capability boundaries](Docs/Limitations.md) - what the system can't do and won't promise (security / execution model / tool surface / product non-goals index)
- [USL timing scripts](Docs/USL.md) - the USL language design spec
- [USL input recorder](Docs/USLRecorder.md) - record live operations into .usl scripts
- [Script debugger](UnityUsePackage/Docs/ScriptDebugger.md) - the built-in Unity script debugging tool
- [Agent Skill](UnityUseSkill/Template/SKILL.md) - the AI agent Skill definition

## License

Apache License Version 2.0
