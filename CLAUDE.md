# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Nova Unity MCP enables AI Agents to interact with Unity Editor through the Model Context Protocol (MCP). The project consists of four components:

- **UnityMcpServer**: .NET 8.0 MCP Server (C#) - interfaces with AI Agents via stdio
- **NovaUnityMcpPackage**: Unity Editor plugin (C#) - interfaces with Unity via Editor API
- **UnityUseCore**: .NET 8.0 shared library (C#) - common models and services shared between MCP Server and CLI
- **UnityUseCli**: .NET 8.0 CLI tool (C#) - command-line interface for controlling Unity without MCP

Communication between components uses named pipes with a length-prefixed JSON protocol.

## Common Commands

```bash
# Build entire solution
dotnet build

# Build MCP Server only
cd UnityMcpServer && dotnet build

# Build CLI tool only
cd UnityUseCli && dotnet build

# Test MCP Server with MCP Inspector
cd UnityMcpServer && npx @modelcontextprotocol/inspector dotnet run

# Or from root:
npx @modelcontextprotocol/inspector dotnet run -p UnityMcpServer

# Run CLI tool
cd UnityUseCli && dotnet run -- scan
```

## Architecture

```
AI Agent ──[MCP/stdio]──> UnityMcpServer ──[named pipe]──> NovaUnityMcpPackage ──[Unity API]──> Unity Editor
```

### Key Design Decisions

1. **Stateful MCP Server**: Maintains connection state to Unity; does not auto-reconnect
2. **No Client Wrapper**: `ConnectionManager` directly holds `NamedPipeClientStream`; protocol logic in static `PipeProtocol` class
3. **Reflection-based JSON Serialization**: Uses `JsonSerializerIsReflectionEnabledByDefault` for simpler development; JSON uses snake_case naming to match Unity's `JsonUtility`
4. **Thread Model**: Unity API must be called on main thread; `MainThreadDispatcher` schedules operations from background pipe threads

### Message Protocol

```
┌──────────────┬───────────────────┐
│ Length (4B)  │   Content (N B)   │
│  Int32 LE    │   UTF-8 JSON      │
└──────────────┴───────────────────┘
```

Transmission mode: `PipeTransmissionMode.Byte`

### Named Pipe Paths

| Platform | Path Format |
|----------|-------------|
| Windows | `\\.\pipe\unity_mcp_<project_name>` |
| Unix | `/tmp/unity_mcp_<project_name>` |

## Adding New Tools

1. Create tool class in `UnityMcpServer/src/Tools/` with `[McpServerToolType]` and `[McpServerTool]` attributes
2. Register corresponding command in `NovaUnityMcpPackage/Editor/McpService.cs` via `_commandHandler.RegisterCommand()`
3. Implement command handler that returns serializable results
4. Update `Docs/Tools.md`

## Shared Components (UnityUseCore)

UnityUseCore contains shared models and services used by both MCP Server and CLI:

- **Models**: Data models for commands, responses, and Unity objects
- **Services**: Connection management, pipe protocol, logging, pipe enumeration

When modifying shared components, ensure both MCP Server and CLI continue to work.

## CLI Tool (UnityUseCli)

UnityUseCli provides a stateless command-line interface for controlling Unity:

- **Design**: See `UnityUseCli/src/DESIGN.md`
- **Configuration**: Uses `.unityuse/connection` file for persistent connection settings
- **Commands**: Mirrors MCP tools (`list_hierarchy`, `get_object`, `execute_script`, etc.)

CLI commands should maintain parity with MCP tools where applicable.

## Important Implementation Notes

### MCP Server (UnityMcpServer)

- Use `JsonSerializer.Serialize(obj, JsonOptions)` with snake_case naming policy for Unity compatibility
- Tools return JSON strings; MCP framework handles the response

### Editor Side Package (Unity)

- `JsonUtility` cannot serialize `object?` fields or anonymous types - use concrete `[Serializable]` classes
- All Unity API calls must go through `MainThreadDispatcher.Dispatch()` when invoked from background threads
- Pipe server runs in background thread via `Task.Run()`; events are dispatched to main thread

## Plan Documentation Maintenance

**重要规则：每次提交前均需保证文档与代码同步。**

When starting work on a plan item and after completing it, update the corresponding checkboxes in the plan documents:

- [PLAN.md](PLAN.md) - Main implementation plan
- [NovaUnityMcpPackage/PLAN.md](NovaUnityMcpPackage/PLAN.md) - Editor Side Package tasks
- [UnityMcpServer/PLAN.md](UnityMcpServer/PLAN.md) - MCP Server tasks

Mark items as:
- `[ ]` - Not started
- `[x]` - Completed

## Documentation

- [Architecture](Docs/ARCHITECTURE.md) - Full system design
- [Tools](Docs/Tools.md) - Available MCP tools
- [Script Language](Docs/ScriptLanguage.md) - Script syntax reference
- [Script Debugger](Docs/ScriptDebugger.md) - Built-in script debugging tool
- [Implementation Plan](PLAN.md) - Progress tracking
- [MCP Server Design](UnityMcpServer/src/Docs/DESIGN.md)
- [Editor Package Design](NovaUnityMcpPackage/Docs/DESIGN.md)
- [CLI Design](UnityUseCli/src/DESIGN.md) - CLI tool design and usage