## Addon file format

Addon files use the `.ucmd` extension and can be placed anywhere in the project. Metadata comments can be added at the top of the file; they display the script's information in `list_addons`.

### File structure

```ucmd
// === Metadata section (comment lines) ===
// @name Display name
// @description What it does
// @category Category name
// @param name : type = default "Parameter description"
// @returns Return value description

// === Script body ===
var result = DoSomething();
return result;
```

### Metadata tags

| Tag            | Purpose               | Required | Example                                                        |
| -------------- | --------------------- | -------- | -------------------------------------------------------------- |
| `@name`        | Display name          | ✅       | `// @name Create Cube`                                         |
| `@description` | What it does          | ✅       | `// @description Creates a cube at the given position`         |
| `@param`       | Parameter definition  | Optional | `// @param position : Vector3 = {x:0,y:0,z:0} "Initial position"` |
| `@category`    | Category              | Optional | `// @category Scene operations`                                |
| `@returns`     | Return value          | Optional | `// @returns The created GameObject`                           |

### Parameter format

```
@param <name> : <type> [= <default>] ["<description>"]
```

**Supported primitive types:**
- `string` - string
- `int` - integer
- `float` - floating-point number
- `bool` - boolean
- `Vector3` - 3D vector
- `Vector2` - 2D vector

**Type coercion**: injected values are coerced to the `@param` **declared type**, not landed as their JSON arrival shape — `7.0` passed to a `: int` parameter yields an integer (`rowFrom / 2` is integer division), `2` passed to a `: float` parameter yields a float (`ratio / 2` is float division); values that cannot be converted losslessly (`: int` receiving `1.5`, type-mismatched strings/booleans) **raise an explicit error naming the parameter**, never silently truncate. Probe-verified background: injection previously generated literals by runtime type, and `7.0` once made a `: int` parameter silently do float division.

**Default value formats:**
- String: `"default value"`
- Numeric: `42`, `3.14`
- Boolean: `true`, `false`
- Vector: `{x:0, y:1, z:0}`

### Full example

```ucmd
// @name Create Colored Cube
// @description Creates a cube with the given color at the given position
// @category Scene operations
// @param name : string = "Cube" "Cube name"
// @param position : Vector3 = {x:0, y:0, z:0} "Initial position"
// @param color_name : string = "red" "Color name (red/green/blue)"
// @returns The created GameObject

var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
cube.name = name;
cube.transform.position = position;

var renderer = cube.GetComponent<MeshRenderer>();
// Clone from the object's current shader — render-pipeline agnostic (holds for both URP/Built-in), no dependency on project assets
var material = new Material(renderer.sharedMaterial.shader);

// Pick the color from the parameter
if (color_name == "red") {
    material.color = Color.red;
} else if (color_name == "green") {
    material.color = Color.green;
} else if (color_name == "blue") {
    material.color = Color.blue;
} else {
    material.color = Color.white;
}

renderer.material = material;
return cube;
```

### Calling an Addon with parameters

Call the Addon via the `execute_script` tool and pass arguments:

```
execute_script(
  script_path: "McpScripts/create_colored_cube.ucmd",
  args: {
    name: "MyCube",
    position: {x: 5, y: 0, z: 0},
    color_name: "blue"
  }
)
```

The parameters are automatically injected as script variables:

```csharp
// Auto-generated parameter injection code
var name = "MyCube";
var position = Vector3(5, 0, 0);
var color_name = "blue";

// Script body
var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
// ...
```

## Programmatic invocation

Besides executing via MCP tools, UCMD scripts can also be called directly from C# code. `ScriptRunner` provides an API similar to `LuaEnv.DoFile`:

```csharp
using UnityUse.ScriptExecutor;

// Load and execute from StreamingAssets
var result = ScriptRunner.DoFile("scripts/hello.ucmd");

// Execute with arguments
var result = ScriptRunner.DoFile("scripts/spawn.ucmd", new Dictionary<string, object> {
    { "count", 10 },
    { "name", "Enemy" }
});

// Execute a string
var result = ScriptRunner.DoString("Debug.Log(\"hello\");");

// Check the result
if (result.success) {
    Debug.Log($"Return value: {result.result?.return_value}");
} else {
    Debug.LogError($"Line {result.error?.line}: {result.error?.message}");
}
```

**Path resolution rules:**
- Absolute paths are used as-is
- Relative paths resolve against `Application.streamingAssetsPath`

**Use cases:** command execution from runtime debugging tools such as InGameDebugConsole.
