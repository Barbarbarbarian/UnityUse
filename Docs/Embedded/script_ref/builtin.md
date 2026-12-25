## Type visibility and member access

- Types from **all assemblies loaded at runtime** are accessible: `UnityEngine` / `UnityEditor` (Editor environment only), `Assembly-CSharp` and custom asmdef assemblies, installed-and-loaded Package assemblies (Cinemachine, TextMeshPro, URP, etc.). Resolution paths: default imports, explicit `using`, or the unique-short-name fallback across all assemblies (see [overview.md](overview.md) language baseline)
- **Public members are directly accessible** (methods/properties/fields). For **Unity objects in Editor non-Play mode**, dot reads/writes route through `SerializedObject` first (the Inspector's own channel) — private `[SerializeField]` fields included, with Undo and persistence. The field found for a name must be the property's real storage: when it is not (`rt.localPosition` on a RectTransform is derived from the anchors; `TextMeshProUGUI.color` draws from its own field) the write goes through the property's own setter instead — Undo-able too — and the read uses its getter. Private/protected members elsewhere go through `PropUtils` (Editor, Undo) or `DebugUtils` (read-only; **Release Players block non-public reads** — introspect in a Development build instead). When the routed path fails, the error names the right tool: `Use PropUtils.GetProperty/SetProperty for serialized private fields`
- Method/property names are **exactly identical to the C# API** (case-sensitive). A wrong name reports `Method not found` / `Member not found` — first confirm the type name with `findType` / `listTypesInAssembly`, then check the API spelling
- Type accessible ≠ method callable: some APIs are blocked by the security sandbox (see [safety.md](safety.md))

```csharp
// Third-party Package types can be used directly (prerequisite: the Package is installed and loaded)
var vc = cam.GetComponent<CinemachineVirtualCamera>();
var composer = vc.GetCinemachineComponent<CinemachineComposer>();
```

## Built-in variables

| Variable | Type | Description |
|------|------|------|
| `gameObject` | GameObject | Context object (specified via `context_object_path`) |
| `transform` | Transform | The context object's Transform |

## Built-in functions

| Function | Description |
|------|------|
| `print(message)` / `log(message)` | Writes a log line to the result area (result.output) and also to `Debug.Log` (dual channel, queryable via `get_logs`) |
| `warn(message)` | Writes a warning log |
| `error(message)` | Writes an error log |
| `parseJson(jsonString)` | Parses a JSON string, returns `Dictionary`/`List`/primitive values |
| `writeText(path, text)` | Writes text (UTF-8, no BOM) into the scratch directory `<project>/Temp/UnityUse` (Editor only; ephemeral — wiped on editor restart; size-budgeted) and returns the absolute path written. Read back with `File.ReadAllText` |
| `writeBytes(path, bytes)` | Writes raw bytes (e.g. `tex.EncodeToPNG()`) under the same scratch policy and returns the absolute path written. Read back with `File.ReadAllBytes` |
| `dump()` | Outputs the values of all current variables + source code context, for debugging |
| `dump(expr)` | Outputs the value of the given expression + source code context |
| `dump(expr1, expr2, ...)` | Outputs the values of multiple expressions (with variable names) + source code context |

**Bare calls without a target** resolve in the order user functions → built-in functions in the table above → `UnityEngine.Object` static methods: `Destroy(obj)`, `Instantiate(prefab)`, `FindObjectOfType<T>()`, `FindObjectsOfType<T>()`, `DontDestroyOnLoad(go)` etc. need no `Object.` prefix; user functions have the highest priority.

### Type-argument forms of the component APIs

The `GetComponent` family (`GetComponent`/`GetComponents`/`GetComponentInChildren`/`GetComponentsInChildren`/`GetComponentInParent`/`GetComponentsInParent`) and `AddComponent` accept four equivalent type-argument forms:

```csharp
var rb = go.GetComponent<Rigidbody>();          // generic (recommended, C# form)
var rb2 = go.GetComponent(Rigidbody);           // bare type name
var rb3 = go.GetComponent("Rigidbody");         // string type name
var rb4 = go.GetComponent(typeof(Rigidbody));   // System.Type instance
```

`AddComponent` never fails on an already-present component of a duplicate-forbidding type (e.g. the `MeshRenderer` auto-added by TextMesh's `RequireComponent`): it returns the existing instance and appends an `ADDCOMPONENT_DUPLICATE_SKIPPED` llm_hint. For engine-native types Unity may still log its own one-line "Can't add component" error for the rejected duplicate — the script is not affected and the llm_hint explains that line. Types that allow multiple instances (e.g. `AudioSource`) still add a second component.

On type-resolution failure the error includes candidates and a using suggestion; for troubleshooting the string/bare-name forms use the [type diagnostic functions](#type-diagnostic-functions).

### Type diagnostic functions

For troubleshooting type-resolution problems (e.g. `GetComponent<T>()` reporting "cannot resolve type"). All functions return strings or string lists, never a `Type` object.

| Function | Description |
|------|------|
| `findType(name)` | Loose domain lookup: finds a type by short or full name across ALL loaded assemblies and returns the **real `System.Type`** (null when not found; `"" + t` gives the full name) — the "does this type exist in the domain" diagnostic, sibling of `canResolveType`. A bare short name that several loaded types share **errors and lists the candidates** instead of guessing (`Button`/`Image`/`Toggle`/`Slider` exist in both `UnityEngine.UI` and `UnityEngine.UIElements`) — pass the full name. A name ending in `Attribute` that misses is retried once without the suffix: Unity names its attribute classes suffix-less (`SerializeField`, `HideInInspector`, `ContextMenu` are the actual class names — C# rejects the suffixed spelling too), so the returned type shows the real name |
| `getType(name)` | The PRIMARY type-lookup builtin: resolves like the sandbox does (`ResolveType`, honoring `using` directives and the built-in short-name mapping), then falls back to the same cross-assembly search — with the same ambiguity rule when the `using` directives do not settle the name, and the same suffix-less `Attribute` twin retry as `findType` (diagnostic layer only — `typeof()` in scripts stays C#-strict). Returns `System.Type` (null when not found), directly usable for `.GetProperty(...)` / `.GetField(...)` and for feeding `Type`-parameter overloads (`GetComponent(t)` / `AddComponent(t)`). `findType` and `getType` agree on the return type — picking the wrong name costs nothing |
| `canResolveType(name)` | Checks whether the sandbox can resolve this type name, returns `true`/`false` (same resolution logic as `GetComponent<T>()`); a name ending in `Attribute` that does not resolve is retried once without the suffix (Unity's attribute classes are suffix-less — probe with the real name shown by `findType`) |
| `listAssemblies(pattern?)` | Lists loaded assembly names, returns a string list. `pattern` supports `*` wildcards (e.g. `"Unity*"`, `"*Mcp*"`). Loaded assemblies easily exceed a hundred, so the result is sized to be returnable as is: when more names match than fit the returned-sequence limit, the list is truncated and ends with a marker — narrow with a pattern |
| `listTypesInAssembly(asmName, pattern?)` | Lists the matching type full names in the given assembly. `pattern` supports `*` wildcards; results are capped at the returned-sequence limit minus one (99 by default) followed by a marker line — use a more precise pattern to see the rest |

```csharp
// Diagnostic flow: when GetComponent<T>() reports "cannot resolve type"
var t = getType("CastScreenButton");   // the System.Type: t.GetProperty("x") and GetComponent(t) work directly
print(t);        // Type.ToString() is the full name, e.g. "Modules.CastScreen.CastScreenButton"
// findType("CastScreenButton") returns the same System.Type via the loose cross-assembly search
// findType("Button") ERRORS: the short name is ambiguous — the message lists every candidate
// (UnityEngine.UI.Button, UnityEngine.UIElements.Button, ...); use findType("UnityEngine.UI.Button")

if (!canResolveType("CastScreenButton")) {
    print("Sandbox cannot resolve it; use the full name or add a using");
}

// Explore the types inside an assembly
foreach (var n in listTypesInAssembly("Assembly-CSharp", "*Button*")) {
    print(n);
}
```

### parseJson

Parses a JSON string, recursively converting to UCMD native types:

| JSON type | UCMD type |
|-----------|-----------|
| Object | `Dictionary<string, object>` |
| Array | `List<object>` |
| String | `string` |
| Integer | `int` (or `long`) |
| Float | `double` |
| Boolean | `bool` |
| Null | `null` |

```csharp
var data = parseJson("{\"name\":\"Hero\",\"level\":10}");
print(data.name);        // Hero (dot syntax)
print(data["level"]);     // 10 (indexer syntax)
print(data.nested.key);   // nested access

var arr = parseJson("[1, 2, 3]");
print(arr[0]);            // 1
foreach (var item in arr) { print(item); }

// Combined with file reading
var content = System.IO.File.ReadAllText("Assets/config.json");
var config = parseJson(content);
print(config.someKey);

// Manifest-driven batch assembly (the standard pattern for data-driven building):
// read the whole manifest, expand it with parseJson, and CROSS-CHECK counts —
// a hand-rolled Split('|') positional encoding instead is how items get silently
// skipped (33 components missed with zero errors in a real benchmark run)
var raw = System.IO.File.ReadAllText("Assets/manifests/atp/S1.json");
var manifest = parseJson(raw);          // Dictionary<string, object>
var items = manifest["items"];          // List<object>
var created = 0;
foreach (var item in items) {
    var go = new GameObject(item["name"]);   // dot syntax works on parsed dicts too
    created = created + 1;
}
// created vs items.Count agreement is the cheap cross-assertion that catches
// silently-skipped work; assert it explicitly before returning
if (created != items.Count) { throw "assembled " + created + " of " + items.Count; }
```

Note: when a JSON key is a UCMD keyword (such as `int`, `float`, `bool`, `null`), you must use the indexer syntax `data["int"]`; the dot syntax does not work.

## Built-in Editor utility classes

Scripts can use the `PropUtils` utility class to access and modify serialized fields, including private fields marked `[SerializeField]`; useful for configuring parameters exposed in the Inspector.

> **Namespace**: `PropUtils`, `DebugUtils` and `TmpUtils` are all **implicit type aliases of UCMD, usable directly without `using`** (you may also write the fully-qualified names `UnityUse.Editor.PropUtils` / `UnityUse.Runtime.DebugUtils` / `UnityUse.Runtime.TmpUtils`). These builtins are **UCMD-only**: they are package-internal types, callable from UCMD scripts but not from user C# assemblies (the script channel is contract-locked by tests).

### PropUtils methods

| Method | Description |
|------|------|
| `PropUtils.SetProperty(target, propertyPath, value)` | Sets a serialized property value. The write dispatches on the slot's `propertyType`, and several value forms are accepted per slot kind: Vector2/3/4 slots take component strings (`"x,y"`, `"x,y,z"`, `"x,y,z,w"`), Integer/Float/Boolean slots take numeric/boolean strings (`"0"`, `"2.5"`, `"true"`), String slots take any scalar (it lands as its string form — a coerced `0` still writes `"0"`), enum slots treat a NUMBER as the member VALUE, never as a member index (member names still select by name), and Character slots take a char, a single-character string, or a character code (InputField's `m_AsteriskChar` family); unparseable input for a numeric slot is rejected with an error naming the slot type instead of a raw conversion exception |
| `PropUtils.SetProperties(target, "path1", value1, "path2", value2, ...)` | Batch-writes several serialized fields atomically — one SerializedObject/Apply/Undo; any failing pair throws (pair index + path + reason) BEFORE anything persists, so there are never partial writes. One exception, said in the error when it applies: a pair that goes through a property's own setter (see the routing rule above) cannot be validated up front — such pairs run at their position in the argument order, and when a later pair fails they have already been applied (`Other pairs were already applied or will not be applied.`). Returns an echo result: `result.count` (fields written) plus `result.fields` — a per-field read-back list with `path`, `requested`, `readBack`, `valueSet` (false = the landed value differs from what you asked for — fix it in the same turn, not at external acceptance) and `warning` (semantic warnings, e.g. an enum number that would select a different member if read as an index) |
| `PropUtils.GetProperty(target, propertyPath)` | Gets a serialized property value |
| `PropUtils.HasProperty(target, propertyPath)` | Checks whether the property exists |
| `PropUtils.GetPropertyType(target, propertyPath)` | Gets the property's type name |

**Array fields** (NU-19): whole-array assignment (`SetProperty(target, "field", arrayOrList)`) rewrites the array element-by-element — object-reference arrays accept `null` elements (persisted as `{fileID: 0}`); arrays of inline `[Serializable]` classes reject `null` elements loudly (Unity cannot store them — construct each element, e.g. `new ViewPreset()`). To grow an array, write its size: `PropUtils.SetProperty(target, "fieldName.Array.size", n)` — appended inline-class elements materialize with serialized default values (zeros; field initializers do not run), ready for per-element writes via `"fieldName.Array.data[i]..."` paths. Keep every step on the PropUtils/SerializedObject channel; mixing raw reflection field writes with PropUtils element writes desyncs persistence (elements can be lost on save — the run3g S4 lesson).

**Raw `SerializedProperty` writes & the slot-family trap** (the run3j + run3l lessons, corrected by isolated probing): `var p = so.FindProperty("m_Type"); p.floatValue = 2;` is a plain member assignment — syntactically legal and NOT sandbox-blocked — but the typed setter must match the slot's representation family. Integer-family setters (`intValue`, `boolValue`, `longValue` …) write Integer/Boolean/LayerMask/Enum/Character slots (`intValue = 1` on `m_Enabled` works — the 0/1 you see in scene YAML is only the on-disk form); every cross-family write is silently rejected — an Enum slot rejects `floatValue`, a Float slot rejects `intValue`, a Color slot rejects both (one console error per attempt, the field stays unset — 261 such errors in one benchmark run came from exactly this, initially misattributed to Boolean slots). When a raw typed write IS rejected, the response's `llm_hints` carries a `RAW_SERIALIZEDPROPERTY_TYPE_MISMATCH` entry attributing every rejected write (property path, slot type, line, attempt count — the value was NOT written); read it before blaming "flaky" batch behavior. Single fields: `PropUtils.SetProperty` (dispatches on the slot type); multiple fields: `PropUtils.SetProperties(target, "path1", value1, ...)` — atomic, one Undo entry. Setting `arraySize` directly is fine (legitimate resize idiom).

### Usage example

```csharp
// Add the using directive (or use the fully-qualified name UnityUse.Editor.PropUtils)
using UnityUse.Editor;

// Get the component and set serialized fields
var player = GameObject.Find("Player").GetComponent<PlayerController>();

// Set value-type fields
PropUtils.SetProperty(player, "moveSpeed", 10.0f);
PropUtils.SetProperty(player, "maxHealth", 100);
PropUtils.SetProperty(player, "isInvincible", true);

// Set reference fields
var target = Find("/Enemy");
PropUtils.SetProperty(player, "target", target);

// Set enum fields (int or string)
PropUtils.SetProperty(player, "difficulty", 2);
PropUtils.SetProperty(player, "difficulty", "Hard");

// Set nested fields
PropUtils.SetProperty(player, "config.attackDamage", 25.5f);

// Read a property value
var speed = PropUtils.GetProperty(player, "moveSpeed");
print($"Current speed: {speed}");

// Check whether a property exists
if (PropUtils.HasProperty(player, "specialAbility")) {
    PropUtils.SetProperty(player, "specialAbility", true);
}
```

### Supported property types

- Primitives: `int`, `float`, `bool`, `string`
- Vector types: `Vector2`, `Vector3`, `Vector4`
- Other types: `Color`, `Quaternion`, `Rect`, `Bounds`, `AnimationCurve`
- Integer vectors: `Vector2Int`, `Vector3Int`, `BoundsInt`
- Enums: support an `int` index or a `string` name
- References: `GameObject`, `Component`, `Material` and other `UnityEngine.Object` subclasses

### Notes

- Only available in Unity Editor mode
- Modifications are automatically registered with the Undo system and support Undo
- **Play Mode scene writes are session-only**: the execute result carries `play_session_only=true` and `persistence_note`; they are not saved to the scene asset and are discarded on Play exit. To persist, exit Play, reapply, and save the scene. Asset/ScriptableObject writes do not produce this notice
- `readonly` and non-serialized fields cannot be set
- In Editor non-Play mode, assigning serialized fields on prefab instances in the scene (including ordinary property assignment) creates/updates an override and logs `[PropUtils] prefab override created/updated: '<property>' on '<object>'` to the Console (queryable via `get_logs --filter`). Writing back a value identical to the source does **not** automatically remove the override — revert with `PrefabUtility.RevertPrefabInstance` (or right-click Revert in the Inspector); query existing overrides via `get_object`'s `include_prefab_overrides`; apply wholesale with `PrefabUtility.ApplyPrefabInstance`

## Built-in runtime utility classes

### DebugUtils methods

> **Namespace**: add `using UnityUse.Runtime;` or use the fully-qualified name `UnityUse.Runtime.DebugUtils` before use

`DebugUtils` is a runtime debugging utility class that uses reflection to reach an object's internal state (including private fields). Unlike `PropUtils`, this class works on any C# object, not limited to Unity.Object.

> **Raw reflection writes to persistent assets are disclosed** (Editor): `DebugUtils.SetFieldValue` (and plain member assignment that falls back to reflection) bypasses the dirty-marking pipeline — `AssetDatabase.SaveAssets()` silently skips objects that are not dirty, so the change would live only in memory. When a script writes a persistent asset object this way and the change would stay in memory — the object is still not dirty when the script ends and the asset was not saved after the write — the `execute_*` response carries a `PERSISTENT_WRITE_NOT_DIRTIED` hint naming the objects; call `EditorUtility.SetDirty(obj)` on each before saving, or write through `PropUtils` (SerializedObject marks dirty automatically).

| Method | Description |
|------|------|
| `DebugUtils.GetFieldValue(obj, fieldName)` | Gets a field value (including private fields) |
| `DebugUtils.SetFieldValue(obj, fieldName, value)` | Sets a field value (use with care; on persistent assets see the disclosure note above) |
| `DebugUtils.HasField(obj, fieldName)` | Checks whether the field exists |
| `DebugUtils.GetFieldNames(obj)` | Gets all field names |
| `DebugUtils.GetPropertyValue(obj, propertyName)` | Gets a property value |
| `DebugUtils.SetPropertyValue(obj, propertyName, value)` | Sets a property value |
| `DebugUtils.GetPropertyNames(obj)` | Gets all property names |
| `DebugUtils.HasMethod(obj, methodName)` | Checks whether the method exists |
| `DebugUtils.GetTypeSummary(obj)` | Gets a type-information summary |
| `DebugUtils.Dump(obj, maxDepth, includeProperties)` | Dumps the object's state into a formatted string |

### Usage example

```csharp
// Add the using directive (or use the fully-qualified name UnityUse.Runtime.DebugUtils)
using UnityUse.Runtime;

// Read a private field of any object
var player = GameObject.Find("Player").GetComponent<PlayerController>();
var privateSpeed = DebugUtils.GetFieldValue(player, "moveSpeed");
print($"Private moveSpeed: {privateSpeed}");

// Set a private field (use with care)
DebugUtils.SetFieldValue(player, "moveSpeed", 15.0f);

// Check whether a field exists
if (DebugUtils.HasField(player, "secretBonus")) {
    print("Player has secret bonus!");
}

// Get all field names
var fields = DebugUtils.GetFieldNames(player);
print($"Player fields: {string.Join(\", \", fields)}");

// Get a type-information summary
var summary = DebugUtils.GetTypeSummary(player);
print($"Type: {summary.TypeName}, Base: {summary.BaseType}");
print($"Fields: {summary.FieldCount}, Properties: {summary.PropertyCount}");

// Dump the object's full state (for deep debugging)
var dumpResult = DebugUtils.Dump(player, maxDepth: 2);
print(dumpResult);
```

### PropUtils vs DebugUtils

| Feature | PropUtils | DebugUtils |
|------|-----------|------------|
| Applies to | Unity.Object only | Any C# object |
| Access mechanism | SerializedObject | Reflection |
| Undo support | ✅ Yes | ❌ No |
| Available at runtime | ❌ Editor only | ✅ Yes |
| Main use | Configuring Inspector properties | Runtime debugging/inspection |

### TmpUtils methods

> **Namespace**: implicit type alias (no `using` needed); fully-qualified name `UnityUse.Runtime.TmpUtils`

`TmpUtils` is a TMP-aware UI text/widget utility: it probes the TMP assemblies via string-based reflection (zero compile-time dependency); the routing verdict is `TmpRenderable` (TMP assemblies present **and** `TMP_Settings.defaultFontAsset` non-null — when Essentials is not imported TMP text does not render, everything falls back to legacy). Resident at runtime (usable in players); failures throw explicitly.

| Method / Property | Description |
|------|------|
| `TmpUtils.TmpAvailable` | Whether the TMP assemblies exist (does not imply renderable) |
| `TmpUtils.TmpRenderable` | Routing verdict: assemblies present and default font asset non-null |
| `TmpUtils.AddText(go, text [, fontSize] [, align, color])` | Creates a new text component — TMP first when `TmpRenderable`, legacy fallback; overloads resolved by argument count |
| `TmpUtils.AddTmpText(go, text, fontSize, align, color)` | Force-creates TextMeshProUGUI (when Essentials is missing the structure is still built but does not render) |
| `TmpUtils.AddLegacyText(go, text, fontSize, align, color)` | Force-creates legacy Text (explicitly sets the built-in font) |
| `TmpUtils.ReplaceWithTmp(legacyText)` | Replaces a legacy Text with TMP while keeping text/font size/color/alignment/style/wrapping/bestFit; throws when not renderable |
| `TmpUtils.CreateButton(res)` / `CreateDropdown(res)` / `CreateInputField(res)` | Composite-widget factory routing: renderable goes to TMP_DefaultControls, otherwise uGUI DefaultControls; the parameter is still `DefaultControls.Resources` |

```csharp
// Create text by availability (TMP project → TextMeshProUGUI, no TMP project → Text)
var label = TmpUtils.AddText(go, "Score: 0", 18, TextAnchor.MiddleLeft, Color.white);

// Replace an old legacy button's Text with TMP (keeps settings; plain labels nothing references only)
var btn = GameObject.Find("Canvas/Button");
var oldTxt = btn.GetComponentInChildren<Text>();
if (oldTxt != null) TmpUtils.ReplaceWithTmp(oldTxt);

// Widget factory routing (the inner text component switches to TMP / legacy accordingly)
var go = TmpUtils.CreateButton(res);
```

> ⚠️ **Replacement-order pitfall**: TextMeshProUGUI and legacy Text cannot coexist — calling `AddComponent<TMP>` on a GameObject that already has a Text yields null (the TMP component self-destructs). `ReplaceWithTmp` already builds in "remove first, then add, with settings captured first"; apply the same pattern in your own scripts. The textComponent/captionText references of InputField/Dropdown cannot be swapped component-by-component — replace the whole widget via the factory.
