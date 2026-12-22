# UCMD JetBrains Syntax Highlighting

Syntax highlighting for `.ucmd` files in JetBrains IDEs (Rider, IntelliJ, ...), built on the TextMate Bundles mechanism.

## Installation

1. Open IDE settings: **Settings → Editor → TextMate Bundles**
2. Click the **+ Add** button
3. Select the `UCMD.tmbundle` directory
4. Click **OK** to save

Once installed, open any `.ucmd` file to see highlighting. Colors reuse the IDE's C# color scheme — no extra configuration needed.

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
