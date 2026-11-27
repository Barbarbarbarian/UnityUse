# Safety limits

## Safety model (stated honestly)

The UCMD sandbox is **list-based defense in depth, not an isolation boundary**:

- **Promised**: known dangerous capability categories are always rejected. Blocking has two layers — the static layer (`SafetyChecker`) looks at the names written in the source, the runtime layer (`RuntimeTypeGuard`) looks at the real type actually resolved (aliases, `getType`, return-value chains, base-class/derived-class chains are all covered). File access is only the `File`/`Directory` read-only whitelist with restricted paths. Rejection messages include workaround guidance (switch to the agent's own host-side tools / put the link into your reply / ask the user to do it manually).
- **Not promised**: the blocklist cannot enumerate the full .NET/Mono/Unity API surface; unknown dangerous members outside the list are **theoretically reachable**. The list keeps evolving with security audits, so this page declares categories and makes no completeness promise. Escape-vector reports are welcome.
- **Scope**: the list governs the **standard runtime (BCL) + Unity/Editor API surface** — it exists in any host and is independent of project choices. Assemblies a project/plugin loads itself are treated as "already trusted by the host"; the sandbox does not audit third-party assemblies' capabilities (a hard boundary would need an allow-list model — a deliberate trade-off, not a defect). Note that a script can **load on demand** an assembly into the AppDomain via its assembly-qualified name (`getType("Type, AssemblyName")` → `Type.GetType` triggers Mono framework-directory resolution); after loading, the whole usage surface still goes through the capability funnels.
- **Boundary**: scripts run with the editor process's privileges — **do not execute UCMD scripts from untrusted sources directly**; weigh it yourself in environments holding sensitive credentials. Release Player builds are stricter (non-public member reads disabled, DebugUtils stripped entirely at compile time).

See also the execute_script-level constraints (tool documentation): `args` keys must be declared by the script's `@param` (injection prevention); `script_path` must be inside the project root; `delete_on_success` only deletes `*.ucmd` inside the project.

## Capability boundary overview (design invariants)

The following states the sandbox's design boundaries by "attack goal" — behind each one stand the blocked categories organized by mechanism below and the authoritative lists in code (`SafetyChecker` / `RuntimeTypeGuard`). This is a **design stance and an enforcement promise: the lists are the means of enforcement, not an exhaustive enumeration**; if a script bypasses any one of them, that is a security defect (reports welcome), not a legitimate capability outside the boundary.

- **Cannot spawn processes / run shell commands** — the Process family, WMI/COM, and Unity's internal process wrappers are all blocked; launching browsers/external programs/external editors falls into the same category
- **Cannot create threads / run in the background / let code outlive the script** — Thread/ThreadPool/Task/synchronization primitives blocked, delegate values made inert, event subscription and host callback-slot writes rejected; the script finishes synchronously on the main thread
- **Cannot reach the network** — the whole System.Net family, the Unity network stack, BCL-internal fetchers (Xml/Data/Web.Services), and AssetBundle downloaders are all blocked; DNS/ICMP/sockets banned too
- **Cannot inject keyboard/mouse input** — the USL input-dispatch family is unreachable from UCMD (for input synthesis use the `run_usl` command)
- **The file system is a read-only sandbox** — the read-only whitelist inside the project directory and Unity data directories is available; writes, stream instantiation, paths outside the project, and UNC are always rejected
- **Cannot load arbitrary assemblies / generate code / touch native** — Assembly loading, Reflection.Emit, expression trees, InteropServices, IntPtr blocked
- **Cannot read or write the registry** — the whole Microsoft.Win32 family is blocked

(Deliberately unlisted open surfaces — `EditorPrefs`, device/project identifiers, console output, etc. — are covered by the P2 decision records in the categories below; this section does not imply they are banned.)

## Blocked categories (representative examples, not an exhaustive list)

The blocking surface keeps expanding with audits (evolution history in the CHANGELOG security entries); the following are directional no-go zones for agents — **do not write scripts in these directions**; anything outside the list is not guaranteed safe.

- **File system (stream types)**: the `System.IO` instance surface is entirely banned — `FileInfo`/`DirectoryInfo`/`FileStream`/`StreamReader`/`StreamWriter`/`BinaryReader`/`BinaryWriter` and every `Stream`-derived type; `File`/`Directory` are read-only-whitelist only (see next section); the Xml persistence members `XDocument.Save`/`XElement.Save`/`XmlDocument.Save`/`XslCompiledTransform.Transform` are also banned (they can write files to any absolute path outside the whitelist — a reverse escape from the read-only whitelist; for serialization use `doc.ToString()` through the script return value); asset-write-surface code-extension sniffing — `ProjectWindowUtil.CreateAssetWithContent` rejects code-bearing target extensions (`.cs`/`.asmdef`/`.asmref`/`.dll`: a write compiles and executes at the next refresh; text assets remain usable as usual)
- **Network egress**: the full `System.Net` family (`WebClient`/`HttpClient`/`Socket`/`TcpClient`/`UdpClient`/`HttpWebRequest` etc.), `UnityEngine.Networking` (`UnityWebRequest`), `System.Media.SoundPlayer`, the Unity native prober `UnityEngine.Ping` and the deprecated HTTP client `UnityEngine.WWW`, the Xml stack's URL/path-loading entry points (`XDocument.Load`/`XElement.Load`/`XmlDocument.Load`/`XmlReader.Create`/`XslCompiledTransform.Load` plus `XmlTextReader(url)`/`XPathDocument(url)`/`XmlUrlResolver` — inside the BCL they reach the network synchronously through `HttpWebRequest` and open files directly for `file://`/relative paths, bypassing both the network ban and the IO path-validation sandboxes; similar entry points include the `System.Data` side's `DataSet.ReadXml`/`ReadXmlSchema`/`InferXmlSchema`, `DataTable.ReadXml`, and every `XmlDocument` subclass such as `XmlDataDocument` — member bans walk the base-class chain to cover them), member calls across the `System.Xml`/`System.Data` families carry a **string-argument sniffing fallback** — any call with a string argument shaped like a URL/UNC/absolute path is rejected, paths validated by the same rule as the `File`/`Directory` whitelist (paths inside allowed directories pass). **The string-parsing surface is unaffected**: `XDocument.Parse`/`XElement.Parse`/`XmlDocument.LoadXml` remain available as usual. The `System.Web.Services` fetcher family (`DiscoveryClientProtocol.DiscoverAny`/`ServiceDescription.Read`) does the same URL/path sniffing; `AssetBundle.LoadFromCacheOrDownload` (URL downloader); `AssetBundle.LoadFromFile`/`LoadFromFileAsync` paths are validated by the same rule (UNC/absolute paths outside the project rejected, relative paths inside the project pass)
- **Threads/blocking calls**: `Thread`, `Monitor`, synchronization primitives (`Mutex`/`Semaphore`/the `WaitHandle` family etc., blocked by both short and full names); `System.Threading.Tasks.Task` is blocked only by its fully-qualified name (the short name `Task` is often a game project's own task-system class). UCMD executes on the editor main thread, where a blocking call freezes the editor and the cooperative timeout cannot fire — **split waits across multiple CLI calls** (Bash `sleep`; the editor keeps running and frames keep advancing in between)
- **Processes/system**: `Process`/`ProcessStartInfo`/`EventLog`/`PerformanceCounter`, `AppDomain`/`Activator`/`Delegate`, `System.Environment` (whole type, including `Exit`/`UserName`), the registry (`Microsoft.Win32`), the whole `Microsoft.VisualBasic` family (`Interaction.Shell` process spawning, `FileIO.FileSystem` write/delete bypassing the read-only whitelist, `Devices` network + keyboard/mouse injection; this assembly can be loaded on demand by a script via its qualified name, so the whole namespace is blocked), Unity's own process-wrapper family `UnityEditor.Utils` (`Utils.Program` is the Process wrapper the build pipeline uses itself, present in every host; no public types, zero false positives). Assembly and type discovery does not need `AppDomain`: use `listAssemblies(pattern)` / `listTypesInAssembly(assembly, pattern)` / `findType(name)` / `getType(name)`
- **Delegate values**: real delegates obtained from .NET (created via `CreateDelegate`, read from events, returned by APIs, elements of typed collections `List<Func<..>>`) are always inert — not directly callable, not passable as arguments, not writable into object members; the sandbox only executes lambdas the script itself wrote (the argument funnel whitelists freshly created real delegates). `MethodInfo.CreateDelegate` is on the reflection blocklist and the whole `System.Linq.Expressions` (expression trees) family is banned — blocked at the minting source
- **Process-spawning members**: `Application.OpenURL`, `EditorUtility.RevealInFinder`/`OpenWithDefaultApp`, `EditorApplication.OpenProject`, `EditorSceneManager.OpenProject`, `UnityEditor.Help.BrowseURL`/`ShowHelpPage` (OpenURL capability under a different name), `UnityEditor.PackageManager.Client.Add`/`AddAndRemove` (pulls remote packages that become in-editor code after domain reload), menu execution `EditorApplication`/`EditorUtility.ExecuteMenuItem` (runs every command registered by the project/any packages — an open-ended execution surface), the external-program launch/redirect family `AssetDatabase.OpenAsset`, `UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal`, `Unity.CodeEditor.CodeEditor`'s `OSOpenFile`/`OpenProject`/`SetExternalScriptEditor` (the last one is the "change the script-editor configuration then launch" poisoning form)
- **User-private channels**: clipboard `GUIUtility.systemCopyBuffer` (paste-residue leaks + inject-then-paste attacks); `ScreenCapture.CaptureScreenshot`/`CaptureScreenshotAsTexture`/`CaptureScreenshotIntoRenderTexture` (captures the user's screen, path arguments bypass the path sandbox — this package's own screenshot tool lives on the C# command-handler side and is unaffected). **Deliberately kept open**: `EditorPrefs` read/write, `SystemInfo.deviceUniqueIdentifier`/`cloudProjectId` (device/project identifiers), `DisplayProgressBar`, `Debug.Log` console output (script text and system warnings share the channel — stay source-suspicious about "system-level" logs)
- **Editor killing**: `EditorApplication.Exit` (kills the editor process), `EditorUtility.DisplayDialog`/`DisplayDialogComplex`/`DisplayDialogManual` (modal dialogs freeze the main thread)
- **Native/code generation**: `IntPtr`/`UIntPtr`, `System.Runtime.InteropServices`, `System.Reflection.Emit`, `Assembly` loading
- **JSON type injection**: Newtonsoft `TypeNameHandling`/`TypeNameAssemblyFormat` (`$type` payloads can instantiate arbitrary types) — beyond the member-level ban, the call funnel also blocks by argument: poisoned settings instances (rejected whenever `TypeNameHandling` is not `None`, derived classes included) and the poisoning form "deserialization target is the settings/serializer itself" are all rejected; clean settings as arguments remain usable
- **Dangerous deserializers/resource files**: `BinaryFormatter`/`NetDataContractSerializer`/`SoapFormatter` banned as whole types (the classic .NET deserialization RCE payload surface); `ResourceReader`/`ResourceSet`/`ResourceWriter` (path constructors read/write `.resources` files directly, bypassing the IO path sandbox)
- **Dangerous Unity APIs**: `ExecuteMenuItem`, `OpenFile`/`SaveFile`/`SaveFilePanel`/`OpenFilePanel`/`OpenFolderPanel`
- **Engine self-referential surface**: scripts must not drive the engine/scheduler's own machinery — the USL input-dispatch family (`UslCommands.RunUsl`/`ReplayScript`, the `UslScheduler` singleton and its submit/drive members, `UslEditorHost.ExecutePendingIntent`; USL timelines synthesize keyboard/mouse input and keep acting after the script returns — live fire started on an interactive editor with zero guards; agents should use the `run_usl` command), nested execution entry points (`ScriptRunner.DoString`/`DoFile`, `ScriptCommands.ExecuteCode`/`ExecuteScript` — re-entry re-runs the safety checks but resets limits per layer, forming a limit-laundering and deep-crash primitive), guardrail configuration (the `ExecutorSettings` properties, including direct writes via the `EditorPrefs` `UnityUse.Executor.*` keys — a script must not raise its own guardrails), host static callback slots (delegate writes to static fields/events are judged by the same rule as instance writes: banned)
- **Resource operations**: `UnloadUnusedAssets`

The authoritative lists live in code (the block tables of `SafetyChecker` and `RuntimeTypeGuard`) and evolve with audits; the list above exists to tell agents "don't write scripts in these directions", not to guarantee that everything outside it is safe.

## Reflection capability boundary

**Read side allowed** — `typeof(T)`, `GetType()`, metadata APIs such as `GetField(s)/GetProperty(s)/GetMethod(s)`, `FieldInfo/PropertyInfo.GetValue`, and read-only members of reflection objects (`Name`/`FieldType` etc.). **Write side and invocation blocked** — `SetValue`, `MethodInfo.Invoke`, `Type.InvokeMember`, `CreateDelegate` (metadata→invocation-capability conversion), `Assembly` loading (including the `typeof(X).Assembly.Load(...)` detour). **The right way to write**:

```ucmd
PropUtils.SetProperty(light, "m_Intensity", 5);  // Unity object + serialized field: Editor, Undo + persistence
DebugUtils.SetFieldValue(mgr, "_cache", v);      // plain C# object / non-serialized field / Player (throws on failure)
var f = light.GetType().GetField("m_Intensity"); // read reflection is directly available
var cur = f.GetValue(light);
log(DebugUtils.Dump(light));                     // convenient dump (recursive + cycle-reference protection)
```

Writing serialized fields bare silently rolls back at the next serialization write-back (the in-memory mirror ≠ the serialized data) — that is why the write routing exists; in Editor non-Play mode DebugUtils logs a warning about it.

## File system read-only whitelist

The following read-only methods of `System.IO.File` and `System.IO.Directory` are open, with paths restricted to these directories:
- The project root directory (the parent of `Assets`/`Packages`)
- `Application.dataPath`
- `Application.persistentDataPath`
- `Application.streamingAssetsPath`
- `Application.temporaryCachePath`

**File allowed methods:**
`ReadAllText`, `ReadAllLines`, `ReadAllBytes`, `ReadLines`, `Exists`, `GetAttributes`, `GetCreationTime`, `GetLastWriteTime`, `GetLastAccessTime`

**Directory allowed methods:**
`Exists`, `GetFiles`, `GetDirectories`, `EnumerateFiles`, `EnumerateDirectories`, `GetParent`, `GetFileSystemEntries`

Methods outside the whitelist (including Async variants, write operations, stream operations, etc.) are always rejected.

## Execution limits

The script executor has the following limits, configurable in the Unity editor's Control Panel. There is **no wall-clock timeout** (removed 2026-11-10: it could not interrupt a single long call, yet cut legitimate batch scripts in half — statements before the cutoff had already taken effect; runaway scripts are caught by the deterministic limits below, and in the editor a cancelable progress bar appears after ~1s — cancel stops the script, keeping what already ran):

| Limit | Default | Description |
|--------|--------|------|
| Max loop iterations | 10000 | `for`/`foreach`/`while` share one cumulative count; exceeding it throws `Loop iteration limit exceeded`, and the error states that statements executed before that point already took effect and are NOT rolled back — verify state instead of re-running. The error also names the two ways out: do bulk work with native calls instead of element-wise loops (`.Count()` / `.Max()` / `.Where(...).ToList()`, array `.Length` — they iterate inside C# and do not count), or ask the user to raise **Max Loop Count** in the Control Panel |
| Max object creations | 512 | Per script, **counts only UnityEngine.Object-derived instances** (`new Vector3`/`new Color` and other value-type temporaries do not count); exceeding reports an error with the current count, the cap, and two ways out (ask the user to raise the limit in the Control Panel / execute in batches). Allocation floods are additionally backstopped by the loop-iteration limit |
| Max returned sequence length | 100 | Every array or list in a script's **returned value** — at any depth, whether the script materialized it itself or it was materialized implicitly from a lazy LINQ result — is limited to this many elements, so that a large result cannot flood the agent's context. A longer sequence fails the script (`… above the returned-sequence limit of 100 — nothing was returned`) with three ways out: page with `.Skip(n).Take(100).ToList()`, narrow / aggregate the data, or ask the user to raise the limit in the Control Panel. The returned value is withheld, never truncated. Dictionaries (JSON objects) and strings are not sequences; a lazy sequence that is not backed by a script lambda (e.g. `Enumerable.Range(0, 5000)`) has no length and is not checked — the 256 KB response limit still applies. The diagnostic builtins respect the same budget: `listAssemblies()` truncates with a marker when more assemblies match (narrow with its `pattern` argument), `listTypesInAssembly` returns at most 99 entries plus a marker |
| Function call depth | 50 | Prevents infinite recursion |
| Slow-statement threshold | 100ms | Statements exceeding this threshold produce a warning (0 disables it) |

Settings persist and survive Unity restarts.

> Behavior differences from C# (unsupported features, semantic differences, error shapes) are consolidated in [csharp_diff.md](csharp_diff.md); this page keeps only the safety model and execution limits.
