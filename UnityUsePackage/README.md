# Unity Use Package

The Unity Editor-side package for NovaUnityUse: receives commands from UnityUse clients and executes them against the Unity API. **This package does not drive Unity automation on its own — pair it with the CLI, the MCP Server, or the DeepSeek plugin** (see the root [README](../README.md) for integration options). Without AI, the built-in editor enhancements (Script Debugger, Addon browser, Hierarchy context menu) still work standalone.

> **Related docs**
> - [Design decisions](../Docs/DesignDecisions.md) - design philosophy and decision log
> - [Script Debugger](Docs/ScriptDebugger.md) - the UCMD script debugging tool
> - [Script language](../Docs/Embedded/script_ref/overview.md) - UCMD crash course and section index (same source as the `script_ref` tool)
> - [Architecture](../Docs/ARCHITECTURE.md) - system architecture overview

---

## What it does

- Creates and listens on a named pipe, waiting for CLI / MCP Server / DSH plugin connections
- Receives and executes commands from the CLI or MCP Server
- Calls the Unity Editor API to operate on scenes and assets
- Returns execution results
- Provides an editor panel for visual service control
- Ships the UCMD Script Debugger: write, execute, and step-debug scripts

## Installation

### Option 1: install from disk

1. Open your Unity project
2. Open the Package Manager (Window > Package Manager)
3. Click `+`, choose "Add package from disk..."
4. Pick the `package.json` in this directory

### Option 2: copy directly

Copy this directory into the Unity project's `Packages` folder:

```
YourUnityProject/
├── Assets/
├── Packages/
│   └── UnityUsePackage/   <-- copy here
└── ProjectSettings/
```

## Usage

After installation the package initializes automatically:

1. The named pipe is created on Unity startup
2. The pipe name derives from the project path (`unity_use_<project>_<8-char path hash>`)
3. Connection status shows up in the Unity Console

### Control Panel

Open it via `Tools > NovaUnityUse > Control Panel`:

- **Service status**: whether the named-pipe service is running
- **Pipe name**: the named pipe path currently in use
- **Client connections**: whether any client is connected
- **Start/stop service**: manual control of the named-pipe service
- **Communication log**: recent message traffic

### Manual operations

Via the `Tools > NovaUnityUse` menu:
- Open the Control Panel
- Check the current named-pipe state
- Manually restart the named-pipe service
- View connection logs

## Compatibility

- Unity 2021.3 or newer
- Windows, macOS, Linux
- **Dependency**: Newtonsoft.Json (install `com.unity.nuget.newtonsoft-json` via the Package Manager)

## Troubleshooting

### Named pipe creation fails

- Check whether a pipe with the same name already exists
- Make sure the project name contains no special characters

### Connection drops

- Check that the Unity Editor is still running
- Check the Unity Console for error logs

## License

Apache License Version 2.0
