# UCMD VSCode Extension

Syntax highlighting and debugging support for `.ucmd` files in VSCode.

## Installation

### Option 1: VSIX install (recommended)

Install with the `.vsix` file from the release archive:

```powershell
code --install-extension ucmd-syntax-0.2.0.vsix
```

Or in VSCode press `Ctrl+Shift+P`, run `Install from VSIX...`, and pick the `.vsix` file.

Restart VSCode and open any `.ucmd` file to use the extension.

### Option 2: Symbolic link (recommended during development)

Link the extension directory into the VSCode extensions folder so changes take effect without reinstalling:

```powershell
# Windows
New-Item -ItemType SymbolicLink -Path "$env:USERPROFILE\.vscode\extensions\nova-unity-mcp.ucmd-syntax-0.2.0" -Target "IdePlugins\VSCode\ucmd-syntax"
```

## Features

- Syntax highlighting (keywords, strings, comments, numbers, Unity types, ...)
- Automatic bracket closing
- Comment toggling (`Ctrl+/` line comments, `Shift+Alt+A` block comments)
- Debugging support: breakpoints, stepping, variable inspection (requires a running Unity Editor)

## Debugging

1. Make sure the Unity Editor is running with the UnityUse package installed
2. Open a `.ucmd` file in VSCode
3. Set breakpoints and press `F5` to start debugging
4. Script arguments can be configured in `launch.json`:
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

## Supported Syntax Elements

- Keywords: `var`, `if`, `for`, `foreach`, `while`, `new`, `using`, and more
- Built-in types: `int`, `float`, `string`, `bool`
- Strings: regular `"..."` and interpolated `$"..."`
- Comments: line `//` (including Addon metadata tags like `@name`, `@param`), block `/* */`
- Numeric literals: `42`, `3.14f`, `1e10`
- Boolean/null literals: `true`, `false`, `null`
- Built-in functions: `print`, `log`, `warn`, `error`, `dump`, and more
- Unity types: `GameObject`, `Transform`, `Vector3`, and more
- Built-in utility classes: `PropUtils`, `DebugUtils`, `TmpUtils`
