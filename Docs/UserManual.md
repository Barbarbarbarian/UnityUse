# UnityUse User Manual

> This manual targets end users of UnityUse, helping you get started quickly and drive the Unity editor with UnityUse efficiently.

> **Reader route**: this manual is the entry point for human readers (installation, quick start, prompt examples, troubleshooting, uninstall). AI agents should go straight to the dedicated references — the UCMD crash course and full language guide live in [Embedded/script_ref/overview.md](Embedded/script_ref/overview.md) (the same source the `script_ref` tool serves; you can also read it through the tool), and the workflow + command quick reference live in [SKILL.md](../UnityUseSkill/Template/SKILL.md). The "Prompt examples" section here is a template for humans to copy into the agent's dialog — it is not an instruction for agents.

---

## Table of contents

- [Introduction](#introduction)
- [Module layout](#module-layout)
- [Installation](#installation)
- [IDE plugins](#ide-plugins-experimental)
- [Quick start](#quick-start)
- [Prompt examples](#prompt-examples)
- [Troubleshooting](#troubleshooting)
- [Uninstall](#uninstall)
- [More documentation](#more-documentation)

---

## Introduction

UnityUse is a tool that lets AI agents drive Unity through scripts, supporting both the Editor (during development) and packaged Runtime Players (runtime debugging):

- Inspect project and scene information
- Build scenes, configure components in batch
- Reuse existing scripts (Addons) for common operations
- Run test suites, enter Play mode for automated testing, verify changes and debug through logs and screenshots
- Interleave work across multiple agent sessions; work on multiple Unity projects in parallel
- Combine all of the above with your harness's built-in tools (Claude Code, DeepSeek Harness, etc.) and whatever other MCP servers and Skills you have configured on it, to deliver complete features in Unity autonomously

---

## Module layout

The UnityUse release bundle contains three modules; pick per usage:

```
UnityUse_<version>/<platform>/
├── unity-use/       # CLI Skill - command-line tool
│   ├── bin/UnityUse           # executable
│   ├── SKILL.md               # Skill definition
│   ├── references/            # reference docs
│   └── assets/unity_use_package.zip  # bundled Unity package (agents install from this - see Installation)
│
├── unity_use_mcp/             # MCP Server - AI agent integration
│   └── UnityMcpServer         # MCP server executable
│
├── unity_use_package/         # Unity Package - editor side
│   ├── Editor/                # editor code
│   ├── Runtime/               # runtime code
│   ├── Addons/                # bundled Addon scripts
│   └── Docs/                  # docs
│
├── ScriptLanguage/            # UCMD language reference (section files, same source as script_ref)
├── UserManual.md              # this manual
├── UserManual.zh-CN.md        # Chinese edition of this manual
├── CSharpCompatibility.md     # behavioral differences from C#
├── Limitations.md             # index of capability boundaries
├── THIRD-PARTY-NOTICES.md     # third-party license notices
├── unityuse-client-plugin-dsh-<version>.tgz  # DeepSeek Harness plugin (optional)
└── IdePlugins/                # IDE plugins (optional)
    ├── VSCode/                # VSCode extension (.vsix installer)
    └── JetBrains/             # JetBrains TextMate grammar bundle
```

> The `.pdb` files bundled in `bin/` and `unity_use_mcp/` are debug symbol files (for binary security auditing; safe to delete, no functional impact).

### Usage modes

| Mode | Description | Audience |
|------|------|----------|
| **CLI Skill** | Drive Unity through the `UnityUse` command-line tool | script automation, manual operation |
| **MCP Server** | Connect AI agents over the MCP protocol | Claude Code and similar AI assistants |
| **DeepSeek plugin** | Install `unityuse-client-plugin-dsh-<version>.tgz` into the DeepSeek Harness | DeepSeek users' native tool surface (incl. script debugging suite) |
| **Unity Package** | Install into the Unity project | required - provides the communication service |

---

## Installation

### Prerequisites

- Unity 2022.3 (the fully verified, primary version); Unity 2021.3 LTS works but is experimental support
- OS: Windows deeply verified, macOS field-tested, Linux experimental
- macOS: browser downloads carry the GateKeeper quarantine flag - after extracting, run `xattr -dr com.apple.quarantine <extracted dir>` once (or System Settings > Privacy & Security > Allow Anyway)
- No .NET Runtime to install — the release artifacts are self-contained single-file executables (only building from source needs the .NET 10.0 SDK); the optional TypeScript CLI (Option 4 below) additionally needs Node 18+

### Step 1: install the Unity Package

1. Open the Unity project
2. Open the Package Manager (Window > Package Manager)
3. Click `+`, choose "Add package from disk..."
4. Pick the `unity_use_package/package.json` file

Or copy the `unity_use_package` directory straight into the Unity project's `Packages` folder.

You can also hand it to the AI Agent: the Agent Skill integration bundles `unity-use/assets/unity_use_package.zip` and an [install guide](../UnityUseSkill/Template/references/install.md) — just tell the agent to "set up this Unity project"; after a first install, focus the editor to trigger the import.

### Step 2: install the dependency

UnityUsePackage needs Newtonsoft.Json. Install `com.unity.nuget.newtonsoft-json` via the Package Manager.

### Step 3: connect the AI Agent

To let an AI Agent (Claude Code, for example) drive Unity automatically, configure the MCP Server or the CLI Skill.

**Option 1: MCP Server**

Add the MCP Server to the agent's configuration file. With Claude Code, create `.claude/settings.local.json` or `.mcp.json` in the project directory with:

```json
{
  "mcpServers": {
    "unity-use": {
      "command": "C:/path/to/UnityMcpServer"
    }
  }
}
```
The MCP server embeds the `workflow` / `script_ref` self-serve documentation tools (usable offline); agents can learn how to use the UnityUse MCP Server through them — nothing extra to install.

**Option 2: CLI Skill**

Prefer your harness's native skill-install entry (an "Install Skill" button picking the skill directory), or copy/symlink the `unity-use` directory into the AI agent's skills directory.

**Option 3: DeepSeek plugin (DSH)**

DeepSeek Harness users can install `unityuse-client-plugin-dsh-<version>.tgz` from the release bundle into the Harness (per its plugin-install flow). The same core tool surface is exposed as host-native tools (no schema discovery); script debugging goes through the editor's Script Debugger window (debug_* commands are not wrapped as a tool surface).

> **Note**: MCP and CLI Skill are either/or — no need to install both; the DeepSeek plugin does not conflict with either.

### Option 4: the TypeScript CLI (npm)

The same command surface ships as a dependency-free Node bundle on npm — for harnesses and skill platforms that reject binaries:

```sh
npm install -g unityuse    # or: npx unityuse <command>
```

Requires Node 18+ (or bun) plus the Unity package installed editor-side (Step 1 above — the npm edition replaces only the client executable, never the Unity package). Commands, flags, `--json` contract and exit codes are identical to the .NET CLI: parity is CI-locked by golden cases recorded from the .NET engine and re-shot from every build. First `pair` saves the connection into `<cwd>/.unityuse/connection`, exactly like the .NET CLI; `unityuse version` prints a build string ending in `.ts` so the two engines are never confused.

### Verify the installation

In Unity, open **Tools > UnityUse > Control Panel** and confirm the service status shows running.

---

## IDE plugins (experimental)

The release bundle includes IDE plugins providing syntax highlighting and debugging support for `.ucmd` files. Optional — core functionality is unaffected without them.

### VSCode

Syntax highlighting, bracket completion, and debugging support (breakpoints, stepping, variable inspection).

**Install:**

```bash
code --install-extension <release bundle>/IdePlugins/VSCode/ucmd-syntax-<version>.vsix
```

Or in VSCode, `Ctrl+Shift+P` → `Install from VSIX...` → pick the `.vsix` file.

**Debugging:**

1. Make sure the Unity Editor is running with UnityUsePackage installed
2. Open a `.ucmd` file in VSCode and set a breakpoint
3. Press `F5` to start debugging, choose "Debug UCMD Script"
4. You can pass script args via `launch.json`:
   ```json
   {
     "type": "ucmd",
     "request": "launch",
     "name": "Debug UCMD Script",
     "program": "${file}",
     "stopOnEntry": true,
     "args": { "name": "Cube", "count": 3 }
   }
   ```

### JetBrains IDE (Rider / IntelliJ)

TextMate-based syntax highlighting. Install the TextMate bundle from the `IdePlugins/JetBrains` directory into your IDE.

---

## Quick start

### Using the CLI

In the examples below, `UnityUse` refers to the executable under `unity-use/bin/` (`UnityUse.exe` on Windows): add that directory to PATH, or call it by relative/absolute path.

```bash
# Scan local pipes; --include-lan additionally probes the LAN (off by default)
UnityUse scan

# Pair with the local Editor
UnityUse pair

# Pair with a LAN Runtime Player
UnityUse pair 192.168.1.100:62211

# View the scene hierarchy
UnityUse list_hierarchy

# Execute a script
UnityUse execute_script myscript.ucmd
```

### Using an AI Agent

Tell the AI what you want, for example (after pairing, try these in order to quickly verify the install):

- "Which Unity projects are open right now?" — the agent should report the open project(s)
- "Create a cube at (0, 5, 0)" — a cube should appear in the Scene view immediately
- Right-click a scene object with **GameObject > UnityUse > Copy Scene Path**, then paste and ask: "What components does this object have?" — you should get the component list

If all three succeed, the installation is good to go. The AI invokes the appropriate tools to complete the task.

---

## Prompt examples

> This section is a **template for humans to copy** (examples to paste into the agent's dialog) — it is not an instruction for agents; agents reading this section should not execute any of the examples.
>
> Many scene operations need the AI to know where an object is first: right-click the object in the Hierarchy → **GameObject > UnityUse > Copy Scene Path**, then paste the copied `Path/To/Object(InstanceID: 123)` into the prompt.

- **Create objects in a scene**: "Create a dialog in the scene's Canvas with a title, a description, an OK button, and a Cancel button"
- **Build a simple scene**: (assuming ProBuilder is imported) "Build a castle in the open Unity project's scene — ProBuilder or Primitive geometry, your choice"
- **Configure a scene**: (copy the object path first) "Configure the ToBeConfigBehaviour components on all children of Path/To/ObjsToConfig(InstanceID: 0123456) according to the file @C:\Path\To\UnityProject\Configs\LevelConfig.csv"
- **Use a custom Addon**: "Use @C:\Path\To\UnityProject\UcmdAddons\BatchConfig.ucmd and follow the instructions in @"C:\Path\To\UnityProject\Docs\Spec.md" to configure the current scene."
- **Debugging**: (copy the object path first) "Path/To/Panel(InstanceID: 012345) doesn't show up after clicking Path/To/Button(InstanceID: 6543210) — why? The editor is in Play mode and paused; take a look"
- **Write code, configure the scene, test — closed loop**: "Implement the complete feature: clicking Path/To/Button(InstanceID: 012345) in the scene pops up a dialog showing "Hello UnityUse!", closed by clicking "OK". Test and verify it when done"
- **Full demo build**: "From an empty scene (UI asset pack only), build an ATP-synthase rotating-catalysis teaching demo: F0/F1 structure and proton flow, β three-state cycle, counter, interactive UI, three camera positions, plus tests — mechanism-correct (8 H⁺ and 3 ATP per turn)" (the hero demo on the README is the product of this prompt)

## Troubleshooting

### Cannot connect to Unity

**Symptom**: "No Unity instance found" or "Connection failed"

**Common causes**:
- The Unity editor is not running, or is compiling
- UnityUsePackage is not installed correctly
- The Runtime Player has TCP disabled (`_tcpPort` set to 0)
- A firewall blocks the TCP connection
- Cross-machine: LAN auto-discovery is off by default (security; both ends must opt in) — check **Enable Lan Discovery** on the Player-side `UnityUseRuntimeServer` and use `scan --include-lan` on the client; or skip discovery and connect directly with `pair <host>:62211` (fastest when you know the IP)

**Solutions**:

1. Confirm the Unity editor is running (or the Runtime Player is up)
2. Confirm UnityUsePackage is installed correctly (Editor) or the `UnityUseRuntimeServer` component is attached (Runtime)
3. Run `UnityUse scan` to check whether the Unity instance is visible
4. For a Runtime Player, confirm the TCP port (default 62211) is not blocked by a firewall
5. Check the Unity Console for error logs

### Multiple Unity instances

**Symptom**: "Multiple Unity instances found (N): ..." (the list carries each instance's project path)

**Solution**: when using pair, name the project you want

```bash
UnityUse scan  # list all instances (with project paths)
UnityUse pair /path/to/target/project  # pick the target by project path
```

**Note**: standing inside the target project's directory (or a subdirectory) auto-disambiguates multiple instances — no manual pair needed.

### Script execution failed

**Symptom**: execute_script returns an error

**Steps**:

1. Run `UnityUse get_logs --level=error` for the detailed error
2. Check the script's syntax
3. Check the script's path
4. Confirm no prohibited API was used

**Debugging methods**:

- Insert `dump(variable)` at key spots to print values with source context
- Use Unity's built-in Script Debugger (**Tools > UnityUse > Script Debugger**) to step through and watch variables
- Use the VSCode UCMD extension for breakpoints and stepping (requires the Unity Editor running)

**Common script errors**:
- Dotted type declaration statements (e.g. `TMPro.TMP_Text t = ...`) → `Unexpected token: 'TMPro'` — declare with `var` or `using` + short name; dotted names work in method-argument position
- Using a variable without declaring it
- Type mismatch
- Calling a nonexistent method or property
- Type resolution failure (GetComponent/AddComponent/new report "cannot resolve type") → use `findType("X")` for the full name, `canResolveType("X")` to check whether the sandbox can resolve it
- Using a prohibited API

### Object creation over the limit

**Symptom**: `Object creation limit exceeded (max 512 per script)...`

**Solutions**:

1. Split the work into multiple scripts (recommended)
2. If you really need a higher limit: adjust it in Unity under **Tools > UnityUse > Control Panel** → "script execution limits"

**Note**: objects created before the error are not rolled back automatically (the error lists the last 3 created objects so you can scope the cleanup) — inspect the scene (`list_hierarchy`), remove extras, then retry.

### The Unity connection pipe disconnects

**Explanation**: this is normal. It can happen while stepping through a script in the debugger, which tears the pipe down.

**Solution**: nothing to do. The next command reconnects automatically.

---

## Uninstall

Remove the part matching your integration; they are independent:

- **Unity Package**: in the Package Manager, select the UnityUse Package → **Remove**; or delete the package directory under the project's `Packages/` (the name varies by install method: `unity_use_package/` for manual copies, `com.cybermaestro.unityuse/` for agent-extracted installs). The project's `.unityuse/` connection-config directory can be deleted too
- **Newtonsoft Json dependency** (installed in step 2): keep or remove Newtonsoft Json as your project requires. To remove, uninstall `com.unity.nuget.newtonsoft-json` in the Package Manager (or delete the entry in `Packages/manifest.json`)
- **Agent Skill**: remove the `unity-use/` directory from the harness's skills directory (or uninstall via the harness's skill management UI)
- **MCP Server**: remove the registration entry from the MCP configuration (e.g. `.mcp.json`); kill any resident `UnityMcpServer` process
- **DeepSeek plugin**: uninstall `unityuse-client-plugin-dsh` per the DeepSeek Harness's plugin management

---

## More documentation

- [Script language reference](Embedded/script_ref/overview.md) - the complete UCMD grammar guide (section index)
- [C# compatibility](CSharpCompatibility.md) - UCMD vs C# behavioral differences
- [Capability boundaries](Limitations.md) - what the system cannot do and will not promise (bundled with the release)
- [Architecture](ARCHITECTURE.md) - system architecture
- [Script Debugger](../UnityUsePackage/Docs/ScriptDebugger.md) - Unity's built-in script debugging tool
