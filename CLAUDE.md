# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Unity MCP Server enables AI Agents to interact with Unity Editor through the Model Context Protocol (MCP). The project consists of two components:

- **UnityMcpServer**: .NET 8.0 MCP Server (C#) - interfaces with AI Agents via stdio
- **EditorSidePackage**: Unity Editor plugin (C#) - interfaces with Unity via Editor API

Communication between components uses named pipes with a length-prefixed JSON protocol.

## Common Commands

```bash
# Build MCP Server
cd UnityMcpServer && dotnet build

# Test with MCP Inspector
cd UnityMcpServer && npx @modelcontextprotocol/inspector dotnet run

# Or from root:
npx @modelcontextprotocol/inspector dotnet run -p UnityMcpServer
```

## Architecture

```
AI Agent ──[MCP/stdio]──> UnityMcpServer ──[named pipe]──> EditorSidePackage ──[Unity API]──> Unity Editor
```

### Key Design Decisions

1. **Stateful MCP Server**: Maintains connection state to Unity; does not auto-reconnect
2. **No Client Wrapper**: `ConnectionManager` directly holds `NamedPipeClientStream`; protocol logic in static `PipeProtocol` class
3. **AOT Serialization**: Uses `System.Text.Json` Source Generator (`UnityMcpJsonContext`) - never use generic `JsonSerializer.Serialize()` without JsonContext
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
2. Register corresponding command in `EditorSidePackage/Editor/McpService.cs` via `_commandHandler.RegisterCommand()`
3. Implement command handler that returns serializable results
4. Update `Docs/Tools.md`

## Important Implementation Notes

### MCP Server (UnityMcpServer)

- Always use `JsonSerializer.Serialize(obj, UnityMcpJsonContext.Default.Type)` - never use generic overload
- Add new serializable types to `Models/JsonContext.cs`
- Tools return JSON strings; MCP framework handles the response

### Editor Side Package (Unity)

- `JsonUtility` cannot serialize `object?` fields or anonymous types - use concrete `[Serializable]` classes
- All Unity API calls must go through `MainThreadDispatcher.Dispatch()` when invoked from background threads
- Pipe server runs in background thread via `Task.Run()`; events are dispatched to main thread

## Plan Documentation Maintenance

When starting work on a plan item and after completing it, update the corresponding checkboxes in the plan documents:

- [IMPLEMENTATION.md](IMPLEMENTATION.md) - Main implementation plan
- [EditorSidePackage/TODO.md](EditorSidePackage/TODO.md) - Editor Side Package tasks
- [UnityMcpServer/TODO.md](UnityMcpServer/TODO.md) - MCP Server tasks

Mark items as:
- `[ ]` - Not started
- `[x]` - Completed

## Documentation

- [Architecture](Docs/ARCHITECTURE.md) - Full system design
- [Tools](Docs/Tools.md) - Available MCP tools
- [Implementation Plan](IMPLEMENTATION.md) - Progress tracking
- [MCP Server Design](UnityMcpServer/src/Docs/DESIGN.md)
- [Editor Package Design](EditorSidePackage/Docs/DESIGN.md)