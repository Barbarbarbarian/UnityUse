# Changelog

All notable changes to NovaUnityUse are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

History before 0.2.0 was reconstructed from the git log (project started 2026-03-11).
`v0.0.1-alpha` is the only git tag, so the dates on older sections mark the boundaries of
each version line (Directory.Build.props bumps, kept in lockstep with package.json before
it became a derived field), not official release dates.

## [Unreleased]

- the TypeScript engine published to npm as `unityuse` (`npm i -g unityuse` / `npx unityuse <command>`; engines node >=18, license Apache-2.0, `bin` → the dependency-free `dist/UnityUse.mjs` bundle; the tarball carries the same `references/` docs the engine reads)

## [1.1.0] - 2026-12-28

### Added

- UnityUseTsCli: a second engine for the same CLI command surface — one dependency-free `dist/UnityUse.mjs` bundle (Node 18+, runs under bun) for skill platforms that reject binaries. Parity is mechanical, not aspirational: the command table and `help` texts are the C# engine's frozen baseline (`tools/cli-help-baseline.json`), and 578 golden cases recorded from UnityUse.exe (stdout/stderr/exit codes, wire requests, saved pairing files) are re-shot from every fresh CI build — a C# output change without the TS engine following fails the merge. Built on UnityUseTsCore, the shared TypeScript client library extracted from dsh-plugin (one wire-protocol/transport implementation for both consumers; the import boundary is test-enforced). npm/skill packaging lands as a separate step (NU-173/NU-78); the Unity package and the .NET CLI/MCP are unchanged

### Fixed

- English-only sweep, part 2: the IdePlugins READMEs (VSCode, JetBrains), the dsh-plugin README,
  and the SKILL.md teaching example no longer carry Chinese lines - the remaining
  user-visible surfaces that shipped mixed-language (NU-166)
- `script_ref` / `usl_ref` / `workflow` section names with `..` segments (e.g. `script_ref ../workflow/overview`)
  escaped the embedded-docs catalog and read arbitrary markdown off disk — the result depended on where
  the binary lives. The disk fallback now serves only the nine known catalog keys; anything else is the
  normal "Unknown section" error, matching the TS CLI (NU-178)
- publish: single-platform runs merge checksum lines into the existing `SHA256SUMS` / `SHA256SUMS-skills` (same-version lines from earlier partial runs kept, older versions' lines dropped) instead of truncating the files to this run's platforms and losing the other archives' checksums
- multi-character char literals (`'ab'`, `'<$'` - e.g. PPtr-style field names written as chars) failed with a bare `Unexpected token: '''`; they now fail with one targeted error naming the literal and suggesting a string literal, plus a `MULTI_CHAR_LITERAL` hint (C# rejects them too - CS1012) (NU-109)
- `const`/`readonly` in declaration position (`const int cols = 30;`) now parse instead of failing - the keywords are absorbed and dropped like `public`/`static` (no compile-time constant or read-only semantics is introduced) (NU-107)
- trailing commas in initializer element lists (`new string[] { "a", "b", }`, dictionary/collection/anonymous-object initializers, the `T[] x = { ... , }` shorthand) now parse like C# - the failure masqueraded as a multi-line issue, but the real gap was the trailing comma (multi-line without one has parsed since NU-90); argument lists still reject trailing commas, as C# does (NU-181)
- a function body is now its own declaration space: a function local (or parameter) may share a name with a top-level variable and shadows it inside the function (C# method-local vs field) - previously the declaration conflicted with top-level variables and the error was order-dependent (calls before the top-level declaration ran fine, calls after it threw mid-execution leaving side effects behind); blocks inside the function and top-level blocks keep the old conflict rules (NU-122)
- for-loop variable declarations accept the same type syntax as other declarations (`for (long i = 0; ...)`, dotted/generic/array types) instead of only `var`/`int`/`float` - declared-type binding applies, so `for (long i = 0; ...)` holds a real `Int64` (NU-113)
- enum slots in `PropUtils.SetProperty`/`SetProperties` treat a numeric string as the member VALUE (same channel as an `int` argument), validated against the member values - a number that is also a valid member index selecting a DIFFERENT member logs/echoes a dual-interpretation warning, a number matching neither is rejected listing every member value (run3n: `m_ClearFlags` 2 meant SolidColor but landed Depth as an index) (NU-152)
- unparseable values on numeric slots no longer leak a raw `FormatException` from `PropUtils.SetProperty`/`SetProperties` - Integer/Float/Boolean slots reject with an error naming the slot type and the value (numeric-string input like `"0"`/`"2.5"`/`"true"` remains accepted, and String slots still land any scalar as its string form, so a coerced `0` writes `"0"`) (NU-159)
- the static `RAW_SERIALIZEDPROPERTY_WRITE` hint now states the verified rule instead of a misattribution: `intValue = 1` on a Boolean slot actually WRITES it (isolated live probing; the 261 console errors behind the old "Boolean rejects intValue" claim came from Float/Color/PPtr/vector slots) - integer-family setters (`intValue`/`boolValue`/`longValue` ...) land on Integer/Boolean/LayerMask/Enum/Character slots and cross-family writes are the silent rejections (an Enum slot rejects `floatValue`, a Float slot rejects `intValue`) (NU-111)
- `new[] { ... }` infers its element type like C# (NU-108, **breaking**): same-type elements produce a typed array (`new[] { "a" }` is `string[]`, was always `object[]`), numeric mixes fold over the C# implicit table (`new[] { 1, 2.5 }` → `double[]`, `int`+`long` → `long[]`), and `null` adopts the reference element type (`new[] { "x", null }` → `string[]`). Heterogeneous elements keep the lenient `object[]` fallback (`new[] { 1, "a" }`; C# is CS0826 — likewise value-type+null, which C# rejects as CS0037), and `new T[] {...}` is unchanged. Breaking surface: overload selection, `params` packing, `string.Join` overload hits, and extension-method receiver checks now see the typed array — `xs.Select<string, int>(...)` on inferred `string[]` receivers resolves instead of tripping the receiver-mismatch error; heterogeneous arrays still get that named error (CSharpCompatibility §23)
- type-probe false negatives on Unity's suffix-less attribute classes (NU-180): `findType` / `getType` / `canResolveType` now retry a name ending in `Attribute` once without the suffix — Unity names its attribute classes without the suffix (`SerializeField`, `HideInInspector`, `ContextMenu` are the actual class names, confirmed against the CoreModule index; the suffixed spelling does not exist and C# rejects it too), so the conventional C# habit stopped producing silent `null` reads as "type does not exist". A hit returns the real type (its printed name self-corrects the caller); a miss on both forms stays an honest miss. The retry lives in the diagnostic layer only — `typeof()` and script type resolution remain C#-strict
- `capture_screenshot --view=game` receipts disclose post-processing (NU-146): the result carries `post_processing` (true/false/null) + `post_processing_note`. An Edit-mode Game-view screencapture reports `false` with the reason (the frame is fresh but the path skips URP post-processing on this Unity version — verify volume overrides in Play mode before concluding "no effect"); a Play-mode capture reports `true`; the manual_rt fallback reports the rendered camera's `renderPostProcessing` flag (read via reflection, null = no URP camera data). Previously an Edit-mode capture gave no signal that bloom/tonemapping/vignette were absent, sending post-effect tuning the wrong way
- `run_usl` line-number fields share one coordinate system (NU-140, experimental): `total_lines` now counts physical lines (comments and blanks included — the same lines `current_line` and `parse_errors[].line` number), instead of counting only non-comment statements; and a parse-error receipt carries the physical `total_lines` instead of a constant 0. `current_line` can no longer exceed `total_lines`, and a failed parse's `line` no longer points into a file the receipt claims has zero lines
- dropped stale responses are graded by command kind (NU-144): when the client connection that issued a command is replaced before its response is written (reconnect around a domain-reload/service-restart window), the late response is dropped — read-only commands (ping/status/get_logs/get_object/list_*/find_*/debug_get_state/profile_analyze) log that as routine bookkeeping at info level, while side-effecting commands (execute_script/execute_code/click_ui/fill_inputfield/play_mode/refresh_assets/run_tests/run_usl/scan_test/capture_screenshot/…) escalate to a warning stating the command ALREADY RAN on the Unity side, its response could not be delivered, and a client retry re-runs it — with the request id in the line, so `get_logs --filter <id>` answers "did my request execute" before a blind retry re-runs a non-idempotent script; unknown command names fail closed to the warning. Previously a dropped successful `execute_script` response sat at the same level as ping noise and a timeout-retrying client silently ran the script twice
- the package init log line now points humans at the client install: `Package initialized. Pipe: …` gained a tail — "install the CLI or MCP server to let AI agents drive this editor (docs: …#getting-started)" — so a user who only uses the editor-local enhancements still learns the package is agent-drivable; folded into the existing line because the init pair logs on every domain reload (NU-191)
- the "No Unity instances found. Make sure Unity Editor is running" failure is triaged (NU-190): when a Unity process IS running but no UnityUse pipe is reachable, the `scan` / `pair` / auto-pair failures (text and the `--json` envelope alike) now say the editor is running and the UnityUse package is probably not installed in the open project(s), with the install docs link — previously both machine truths printed the same "start the editor" advice, sending agents to loop on editor checks while the fix was installing the package. The probe is process-name-based ("probably" covers the indistinguishable shapes: package present but service disabled, editor still loading, non-UnityUse project); no editor process → the old text, unchanged. The TypeScript engine prints byte-identical texts, locked by a new golden case that pins the probe (the golden rig sets `UNITYUSE_TEST_UNITY_RUNNING` explicitly for every case, so recordings are identical on machines with and without a live editor)
- `status` compares the versions it already shows (NU-192): when the editor section's `package_version` differs from this CLI's build, the text mode gains a line under the package line — `version skew: CLI <a> vs package <b> — align by updating the older side (CLI: release page; package: UPM/archive)` — and the `--json` document gets `cli_version` + `version_skew: true` appended to the root object by a verbatim string splice (original bytes untouched). Same version or not comparable (Player, legacy package without the field) = zero new output in either mode; the comparison reports inequality only, no direction (prerelease/build-metadata ordering is a tar pit left for a future need). Version skew is the first suspect behind "new command missing / new hint absent / protocol behaving differently", and agents do not diff numbers on their own — the side-by-side display NU-129 added still relied on someone looking. The TypeScript engine mirrors both branches byte-identically (goldens re-recorded; the CLI build identity in the skew outputs normalizes to `<VERSION>`)
- UCMD writes to a Unity component property whose serialized field is not the property's storage land through the property's own setter instead of a same-shaped field guess: `RectTransform.localPosition` on a RectTransform wrote `m_LocalPosition`, whose x/y are derived from the anchors (only z arrived), and `TextMeshProUGUI.color` wrote the base `Graphic.m_Color` while the component draws from `m_fontColor` (no visible effect, and the read-back reported a value that was never drawn). Both take the real accessor path now (Undo-able, the object marked dirty); reading such a property uses the getter too (NU-193/NU-194)
- how a property is recognized as "not stored in its guessed field" (Editor, edit mode): a field found by the `m_`-name guess must be declared by the property's own type, and for value-type slots must hold what the property's getter returns - checked once per (type, member) by a write-and-read-back probe that is reverted. A failed check routes the member to the real setter for the rest of the domain; the verdict only ever demotes the serialized channel, so a slot that merely stores the same value differently (LayerMask, an enum as int) keeps the `SerializedObject` path (NU-193/NU-194)
- a member of a struct value (`a.b.x = v`) silently discarded the write - the script reported success and nothing changed. Chains now follow C#'s variable-vs-copy line: through a field (a variable) the write is a real read-modify-write-back (`d.someVector.x = 5`, also `+=`, `++`, `--`, nested members, and a chain rooted at a call such as `go.GetComponent<T>().someVector.x = 5`); through a property, an indexer or a method result (a copy) it is a targeted runtime error naming CS1612 and the whole-value form (`rt.localPosition.x = 1f`, `rt.localPosition.x++`, `dict["k"].x = 5`). **Breaking** where scripts relied on the silent no-op (NU-197)
- after leaving Play mode, new Console entries were no longer captured (Unity 2022.3 stops delivering `Application.logMessageReceived` to handlers subscribed before the transition, until something subscribes again - in practice the next `execute_*`): the `play_mode --action=exit` completion marker never reached `get_logs` / `await_log`, so a wait on `task completed id=<id>` timed out. Capture is re-armed when edit mode is entered, and the package's own marker emissions verify delivery and fall back to ingesting the line directly (NU-195)
- `await_log` exited 3 (connection lost, retryable) after a SUCCESSFUL wait when an earlier connection attempt inside the reload window had failed - the normal case right after `play_mode --action=enter`: stdout carried the success document while the exit code said failure, so a caller branching on the code retried a wait that had succeeded. A match now ends with exit 0 (both engines) (NU-196)
- `play_mode`'s help no longer claims both directions reload the domain (NU-200): entering does (pipe disconnects briefly); exiting does not (verified on Unity 2022.3 via Editor.log reload counters — the false claim misdirected a completion-marker hunt at NU-195 time). Help baseline re-shot and goldens re-recorded
- an ancestor directory that is a link no longer breaks project-path matching (NU-203): `samePath`/`pathContains` resolved only the LEAF link, so on macOS (where `/var` and `/tmp` are themselves symlinks) two spellings of one place compared unequal — cwd-based instance detection and saved-pairing self-healing failed until an explicit `pair`. Both engines now resolve every level (C#: per-component `ResolveLinkTarget` down to the deepest existing ancestor, the tail kept verbatim for not-yet-created directories; TS: `realpathSync` with the same deepest-existing-ancestor fallback), locked by junction-as-ancestor tests on Windows and symlink checks in CI's ConnectionLogicTests. A link whose target is itself spelled through a link (any absolute link created under macOS `/var` or `/tmp`) resolves all the way, and a path spelled with the other separator resolves exactly like its native spelling
- reflection-fallback member writes on `UnityEngine.Object` targets record Undo and mark dirty (NU-202): `transform.position = v` has no same-named serialized field, so it falls past the SerializedObject channel — that fallback used to write with no undo entry and no dirty flag, contradicting the documented Undo story. The fallback now does `Undo.RecordObject` + `SetDirty` (a failed write leaves no empty undo entry — Unity registers no-op snapshots as nothing), pure C# objects are unchanged, and `PERSISTENT_WRITE_NOT_DIRTIED` now filters at consume time by dirtiness — objects already dirtied by the script (self-dirtying setters included, the NU-189 complaint class; the reflection fallback itself since this change) no longer get the "will not persist" hint, and neither does an asset the script saved itself — after an in-script `AssetDatabase.SaveAssets()` / `SaveAssetIfDirty()` the object is clean again, and the hint would have denied a write that is already on disk; the hint names only objects that are still not dirty when the script ends and whose asset file was not rewritten after the write
- the connected-editor test runner sweeps what the suite leaks (NU-198): running the full package suite in a live project left 67–84 new root objects per round in the host scene (four rounds: 5 → 273 roots — one save bakes them into the user's scene). The runner now snapshots the root set before the run and destroys the additions after (one audit log line), and the R7 probe residue (`Assets/r7_tmp_probe.txt`, whose write can land after the test's finally via the import pipeline) is swept before and after the run plus twice via `delayCall`
- `PropUtils.SetProperty`/`SetProperties` write Character slots (NU-199): the `SerializedPropertyType.Character` dispatch was missing from the generic writer, so `InputField`'s `m_AsteriskChar` (the most common Character member) failed with "does not support property type: Character". A Character slot now accepts a char, a single-character string, or a character code (written through `intValue`, the slot's raw value channel per the NU-111 matrix); anything else is rejected naming the slot type and the expected forms
- exceptions thrown by a script's static calls surface as themselves (NU-199): `InvokeStaticMethod` rethrows the real exception instead of the reflection wrapper — a throwing `PropUtils.SetProperty(...)` now reports its own "SetProperty failed: …" message instead of the useless bare "Exception has been thrown by the target of an invocation". A script's `catch` also matches the real exception type, and control-flow signals from lambdas handed to .NET methods keep their semantics through the same unwrap
- the dsh-plugin bundle declares its DSH 0.4.0 compatibility: peerDependencies bumped to `@deepseek-ai/dsh-tools` / `@deepseek-ai/dsh-util-values` `^0.4.0-rc.1` with `engines` pinned (`node >=22`, `dsh ^0.4.0-rc.1`) — DSH 0.4.0 refused the previously undeclared/stale peers, so plugin installation failed on the DSH 0.4.0-rc.1 line

### Added

- UCMD scratch file writes: `writeText(path, text)` / `writeBytes(path, bytes)` — the script-side write channel, confined to `<project>/Temp/UnityUse` (Editor-only; ephemeral — wiped on editor restart; nothing under it is imported or compiled). Size-budgeted per write and per script via two new Control Panel "Execution Limits" fields (`Max Scratch Write` — the settings are guardrails; scripts that try to raise them are blocked); code/executable-bearing extensions, dotfiles, UNC/device/ADS path forms and junction/symlink paths are rejected; every successful write emits a `[UnityUse] scratch write` audit log line (queryable via `get_logs`). File-system rejection guidance now points scratch-sized needs at these builtins; durable/out-of-project writes remain host-side by design (NU-182)
- `RAW_SERIALIZEDPROPERTY_TYPE_MISMATCH` runtime hint: a typed `SerializedProperty` value setter aimed at an incompatible slot (`floatValue` on an Enum, `intValue` on a Boolean, …) is attributed per write in `llm_hints` - property path, slot type, source line, attempt count, and an explicit "the value was NOT written". Unity's rejection itself is unchanged (a console error + no-op; the script still succeeds), so the response tells the agent exactly which writes did not land instead of leaving anonymous console error counts to guess from; the setter×slot rejection matrix is probed from live Unity and locked by a test, so an engine update that changes the behavior turns the lock red (NU-111)
- Vector2/Vector3/Vector4 serialized slots accept component strings in `PropUtils.SetProperty`/`SetProperties` (`"x,y"`, `"x,y,z"`, `"x,y,z,w"` - the m_RaycastPadding/m_margin/m_maskOffset family), with arity/parse errors naming the expected form (NU-157)
- `PropUtils.SetProperties` returns an echo result instead of a bare count: `result.count` (fields written, the old return) plus `result.fields` with per-field `path`/`requested`/`readBack`/`valueSet`/`warning` - a landed value that differs from the request is flagged in the same response instead of surfacing at external acceptance (NU-154, breaking for scripts that used the int return directly - read `result.count`)
- `execute_*` responses disclose persistent assets modified through plain reflection (`DebugUtils.SetFieldValue`, reflection member-assignment fallback) with a `PERSISTENT_WRITE_NOT_DIRTIED` hint naming the objects - `AssetDatabase.SaveAssets()` silently skips objects that are not dirty, so these in-memory-only changes previously surfaced only at the next external check; PropUtils writes (SerializedObject, auto-dirtied) and scene objects are not flagged (NU-148)
- `get_logs --since=reload` (Editor only): entries after the most recent domain boundary (editor start or the last domain reload) - the natural "what happened since the reload" question without timestamp bookkeeping; on the Player the anchor is a protocol error (no domain reloads there), and ISO-8601 `--since` values are unchanged (NU-84)
- `llm_hints` gain a unified exit policy (NU-115): within one response, identical hints (same code + dedup key) merge into one entry with a `(xN in this response)` marker; across responses, a hint already reported earlier in the same Unity session (domain lifetime - the state lives in the package's memory and clears on domain reload; CLI/MCP/agent hold no state) comes back as a one-line short form (code kept, message/suggestion not repeated) - benchmark-measured, ~82% of hint bytes came from four cross-call repeated codes; hints are ordered diagnostic → result → notice and capped at 12 per response with an explicit `HINTS_TRUNCATED` entry
- `LlmHint` carries structured `line`/`line2`/`category` fields (NU-115): `EXCEPTION_CAUGHT` positions (throw line, catch line) now travel as fields instead of being regex-extracted from the message text; `@param` preamble line remapping uses the fields
- Player `execute_script`/`execute_code` responses carry `llm_hints` (NU-115): previously the Runtime side dropped them entirely - `ScriptRunner` callers get them on `ScriptResult.llm_hints` as well

### Changed

- `run_usl` drag (dispatch backend, experimental) delivers the drag sequence to the handler that acknowledged the begin: drag/endDrag/up now target the `GetEventHandler<IBeginDragHandler>`-resolved receiver — the uGUI `pointerDrag` semantics, with `pointerDrag`/`dragging` set on the event data — so parent-hosted handlers (the uGUI Slider/ScrollRect standard pattern: handler on the parent component, raycast hits the Background/Handle child) actually receive the moves and the slider value changes; previously moves went only to the raycast-hit object itself and the drag failed with the explicit "drag delivered nowhere" disclosure. That failure remains for the one surviving shape: an IBeginDragHandler without IDragHandler on the same component (NU-132, experimental)
- publish.ps1: removed the `-Version` parameter — `Directory.Build.props` is the only version source (the parameter renamed outputs while assemblies and packages carried the props version, a name-vs-content mismatch generator)
- `ADDCOMPONENT_TMP_DEFAULT_FONT` is conditional in the Editor: it fires only when the project actually contains the TMP Essentials `LiberationSans SDF` asset AND the created component's font landed on the bundled no-space `LiberationSansSDF` variant (single-variant projects no longer see the hint); Player builds keep the unconditional static hint (NU-151)
- hint code `HINT-GAMEOBJECT_FIND` renamed to `GAMEOBJECT_FIND` (earlier historical name: `GAMEOBJECT_FIND_INACTIVE`) - the naming now matches the uppercase-snake convention of every other code (NU-115)
- every hint code is now defined exactly once in the `HintCodes` registry, enforced by a source-scan test (an uppercase-snake `code = "..."` literal outside the registry file fails the suite); parse-failure hint triggers (await/yield/async/named-args/unterminated-string/multi-char/array-generic) moved from the Editor command layer into `LlmHintChecker.ApplyParseFailureHints`, and the Player execute path applies the same targeted hints it previously lacked (NU-115)
- `PropUtils.SetProperties` applies its pairs in argument order: a pair routed through a property's own setter (see the storage check above) runs at its position, between the serialized batches, so it neither overrides nor is overridden by explicit field writes around it. Such a pair cannot be validated up front - when a later pair fails it has already been applied, and the error says so (`Other pairs were already applied or will not be applied.`); a list without setter-routed pairs stays atomic as before

### Removed

- `data.llm_hints` (the always-empty hint array nested inside `data` on execute responses) - hints live at the response top level on Editor and in the new Player channel; the nested copy had no writer (NU-115)
- the `SYNTAX_DEGRADED` hint and the `CompilerNotes` channel behind it - dead since try/catch/throw gained real semantics (the notes had no producer, so the hint could never appear); "catch is no longer degraded" stays pinned by ExecutorTryCatchTests (NU-115)

## [1.0.2] - 2026-12-15

### Fixed

- `pair` announcement: pairing by an exact pipe name (full name, `\\.\\pipe\\` form, or legacy
  bare name) said "the only instance" even with several instances live, contradicting the
  "N other instance(s) live" suffix on the same line - it now says "matched by pipe name" (NU-176)
- `execute_*` `--args` with a lone quote character (`"` or `') crashed with an internal error
  (quote-stripping went negative on a 1-char string); outer quotes are now only stripped when
  actually paired, so the input lands in the normal "Invalid JSON for --args" usage error with
  exit code 2 (NU-174)
- Single-dash options accept `=value` (`-t=Button` is now equivalent to `-t Button`), matching
  the documented usage that previously failed as "Unknown option" (NU-175)
- `pair` accepts POSIX drive-letter paths - `/c/Users/...` (Git Bash) and `/mnt/c/...` (WSL)
  now match the corresponding `C:\\...` project paths instead of resolving to `<current-drive>:\\c\\...`
  and missing; non-drive first segments (`/usr/...`) are not converted (NU-163)
- **`refresh_assets` self-heals packages the first compile round misses (NU-87)** - an embedded package
  added or renamed under `Packages/` while the editor is running gets *registered* by the next
  refresh, but that same refresh's compile does not include its assemblies: the completion summary
  reads success and a `run_tests` right after goes green without the package's entire test assembly
  (BioMed D20: 38/38 passed where 68 were expected). The refresh coordinator now reconciles
  `Packages/` against the editor's compile set before completing - a package missing from the
  compile set triggers one catch-up import+compile inside the same task (verified end-to-end:
  assemblies 14 -> 16 in one refresh_assets task, probe dll written), and anything still missing is
  disclosed in the completion verdict (`missing_packages` + note naming the run_tests false-green
  risk) instead of a silent success
- `get_logs` text mode reports Unity-side business failures (e.g. an invalid `--filter` regex)
  on stderr with exit code 1 instead of printing "Logs (0 entries):" and exiting 0 - the same
  conclusion as `--json` mode on the same response (NU-177)

## [1.0.1] - 2026-12-07

### Fixed

- TCP server (Runtime Player): a client connection torn down mid-read no longer logs an Error. Windows aborts the pending overlapped read with ERROR_OPERATION_ABORTED when the server stops or the client drops — a connection-lifecycle event (its message text also varies by system locale), now handled as a normal disconnect instead of occupying the user's error channel

### Added

- **The user manual ships in both languages**: `UserManual.md` (English) + `UserManual.zh-CN.md` (中文); both are link-rewritten for the release layout at publish time
- The Agent Skill directory ships `unity_use_package.zip` alongside SKILL.md; the install steps live in `references/install.md` (per-shell extraction, four-state install logic, bare-tar trap warning) — the agent can install/refresh the Unity package into a project's `Packages/` from that zip (first install needs one editor focus to trigger the import). The install guide loads on demand and is not part of the main SKILL.md prompt. Binaries unchanged

### Changed

- **Project renamed: UnityUse (formerly NovaUnityUse)** — the Nova prefix carried no product meaning; the brand now matches what users type (`UnityUse` CLI), the assemblies, and the namespaces that were already UnityUse*. Renames: Unity package id `com.novaunity.use` → `com.cybermaestro.unityuse` (vendor segment = author handle per the `com.<vendor>.<package>` convention; avoids crowding Unity's reserved `com.unity.*` namespace), dsh plugin `@novaunity/client-plugin-dsh` → `@unityuse/client-plugin-dsh`, release archives `NovaUnityUse_<version>_<platform>` → `UnityUse_<version>_<platform>`, release skill directory `unity_use_cli_skill` → `unity-use`, discovery probe magic `NOVAUNITY_PROBE_V2` → `UNITYUSE_PROBE_V2`. v1.0.0 remains published under the old name; no functional changes
- SKILL.md frontmatter enriched for skill-hub distribution: `slug` / `displayName` / `version` / `summary` / `license` / `compatibility` / `tags` / `metadata` added (Tencent SkillHub's required set plus the agentskills.io optional fields) and `allowed-tools` switched to the spec's space-separated form. The frontmatter version syncs from Directory.Build.props — a third sync leg alongside package.json and the dsh-plugin manifest, covered by the CI version-sync gate
- Built-in addon metadata translated to English: `@description` / `@param` / `@returns` labels across 13 of 17 bundled addons (script bodies, parameter names, and defaults unchanged)
- Package metadata translated to English: package.json description and sample entries, package README (Unity Package Manager display)

## [1.0.0] - 2026-12-02

> **Version-line note**: the 0.2.0 line was never publicly released (last state 2026-07-22); its
> full contents were folded into 1.0.0 as the first public release. 1.0.0 is also the first
> proper git tag (the only earlier tag is `v0.0.1-alpha`).

### Added

- **Compile-ledger warning hints on `execute_script` / `execute_code` (NU-138)** — with a failed
  compile (`COMPILE_FAILED`) or sources newer than their dlls (`STALE_SOURCES`), a script now runs
  against possibly-stale assemblies and its errors read wrong: `Member not found` looks like a typo
  when the real cause is the old dll, and later steps may save a half-built scene. The result now
  carries a hint naming the situation, the assemblies and the first compile error, pointing at
  `get_logs --level=error` and `refresh_assets`. Advisory only — the rejection + `--force` semantics
  of `run_tests` were deliberately not applied (building scripts that trigger the compile are a
  legitimate use); parse failures and safety rejections happen before execution and get no hint.
  A failure in ledger reading silently skips the hint (it must not break the command)
- **CLI `version` command and `--version` / `-v` switch (NU-129)** — prints the CLI version, the build
  identity (the informational version, which carries the git commit the binary was built from) and the wire
  protocol version; `--json` returns the same three facts as a document. It never connects to Unity. `status`
  now also reports `package_version` — the version of the UnityUse package inside the connected project — so
  a CLI that is newer than the project's package can be spotted by comparing the two. Adding the command
  extends the frozen `help --json` command manifest (`tools/cli-help-baseline.json` was re-shot: one entry
  added, nothing else moved). Build time is not reported: nothing stamps it today, and the commit is the
  better identity
- **Control Panel setting "Max Returned Sequence"** (`Max returned sequence length`, default 100) — the
  per-sequence element limit for everything a script returns, whether the script materialized it itself or
  it was materialized implicitly from a lazy LINQ result. Stored like the other execution limits (EditorPrefs,
  per user/machine), applied through `ExecutorSettings.ApplyToContext`, minimum 1 — there is no "unlimited"
  because implicit materialization has no wall-clock timeout to back it up. It is a guardrail the user owns:
  scripts cannot raise it (`ExecutorSettings.MaxReturnedSequenceLength` is a blocked member and the
  `UnityUse.Executor.*` EditorPrefs key is rejected), and the limit error names the setting
- **`LAZY_SEQUENCE_MATERIALIZED` llm_hint + implicit materialization of returned lazy sequences (NU-100)** —
  `return xs.Select(p => …)` (also nested in a dictionary / list / array / object literal) no longer kills the
  response: a sequence still backed by a script lambda is enumerated into a list at the end of the script —
  before the lambda lifetime latch closes — up to the returned-sequence limit (100 by default), using the
  element type the sequence itself declares (`Where` → `List<string>`, `Select` → `List<object>`, same as an
  explicit `.ToList()`). Because this is implicit, every such response carries a hint saying what happened and
  how to make it explicit. A longer sequence fails as a script error with paging guidance
  (`.Skip(n).Take(100).ToList()`) instead of being truncated; discarded queries are never evaluated; on a
  failed script the sequence is replaced by a stub so the real error is delivered. For data beyond the limit,
  page the script and write each `--json` response to a file host-side (the skill documents this; scripts
  cannot write files themselves)
- **`UNTERMINATED_STRING` llm_hint** — emitted first among the hints whenever a script fails on an
  unterminated string literal (NU-99): a regular string cannot contain a raw line break; write `\n`, or
  use a verbatim string `@"..."` or an interpolated string `$"..."` (both may span lines). The hint
  states explicitly that *statements* may span lines — that sentence is the point: without it an agent
  reads "multi-line statement → parse error" as "UCMD has no line continuation" (the NU-90 misreport)
- **`Converter<T,TResult>` joins the lambda delegate whitelist (NU-92)** — `List<T>.ConvertAll<TOutput>`
  and any other method whose parameter is a `Converter<T,TResult>` now accept a script lambda when the
  type argument is written explicitly: `paths.ConvertAll<string>(p => Path.GetFileName(p))` returns a
  `List<string>`, `paths.ConvertAll<int>(p => p.Length)` a `List<int>`; typed variables work too
  (`Converter<string,int> c = s => s.Length;`). Same adapter shape as `Func<T,TResult>` and the same
  lifetime rule (the lambda must run inside the script). The decision table
  (`LambdaAdapters.DelegateFactoryNames`, T4-generated) gains exactly one entry — event delegates and
  custom delegate types stay out
- **`FINDOBJECTS_DONTSAVE_HIDDEN` runtime llm_hint (NU-95)** — `Object.FindObjectsOfType` /
  `FindObjectOfType` returning nothing (type and generic overloads, with or without the `Object.` prefix —
  the bare-call fallback now goes through the same context-carrying entry as targeted static calls) triggers
  a one-time check per queried type: when instances of that type exist in loaded scenes with
  `HideFlags.DontSave`, the result carries a hint saying `FindObjectsOfType` never returns DontSave objects
  (documented Unity behavior — identical in C#), naming the count and the scene, and pointing at
  `find_objects` (hierarchy walk), `Resources.FindObjectsOfTypeAll` filtered by scene, or a transform walk.
  Until now an empty result was silently read as "the scene has none" (NU-91 was filed as a UCMD defect on
  exactly that reading). No hint when the result is non-empty or no DontSave instance exists.
- **Graphics-debugging addon pack (experimental)** — five production Addons in `UnityUsePackage/Addons/`, distilled from real-project rendering troubleshooting (BioMed session) and hardened for 1.0: **frame_frozen_probe** — paired-call frame baseline (SessionState) that detects a focus-frozen editor whose player loop is stalled while UCMD commands still execute, so stale-capture false verdicts surface before they mislead; **mesh_renderer_inventory** — whole-scene MeshRenderer listing (mesh/parent chain/world bounds/shader/Scene-view screen coords) with auto-sampling on large scenes; **read_render_texture** — numeric grid summary of a global RT (e.g. `_ScreenSpaceOcclusionTexture`) with an ARGBFloat blit fallback for Depth-native formats AsyncGPUReadback cannot read; **ssao_settings** — read/write SSAO renderer-feature settings across all URP renderer assets via SerializedObject (save=1 persists); **unowned_mesh_audit** — inventory (optional destroy) of unowned in-memory meshes named `(Clone)`/DontSave after a failed probe script — destroy is gated on `EditorUtility.IsPersistent` plus a scene-reference guard, so disk assets and scene-referenced meshes are never touched even when names match. All five carry `@param` metadata, degrade gracefully headless, and are verified by a headless smoke entry (`UnityUse.Test.Editor.AddonSmokeRunner.RunHeadless`); real-GPU readback and a focus-frozen editor verdict remain live-editor verification.
- **`NAMED_ARGUMENTS` llm_hint** — named arguments (`Foo(x: 1)`) are frozen as "not supported" at 1.0
  (NU-71 ruling ②: a later version may still add them as a purely additive feature per the NU-68
  replacement policy); the parse-failure path now emits a targeted hint (AWAIT_SYNTAX family) instead
  of a bare `Unexpected token: ':'`. The trigger is a paren-context stack scan — `ident:` only fires
  at the argument-start position of an open `(` (a comma inside `{}` is an object-initializer
  property separator, not an argument separator) — on literal/comment-masked source, so legal colon
  shapes — anonymous object `{ name: v }` properties, ternary `a : b`, switch `case X:`/`default:` —
  never misfire even when the script fails to parse for an unrelated reason
- **Wire protocol version slot (NU-69)** — `CommandRequest`/`CommandResponse` now carry
  `protocol_version` (stamped `1` by all senders; absent on pre-slot peers reads as `1`, since they
  speak v1 semantics), and the UDP beacon payload carries `version` (parsed into scan results; old
  players without it read as `1`). Both JSON stacks ignore unknown fields (STJ Skip / Newtonsoft
  Ignore), so old↔new is compatible in both directions. This is the free-now slot that lets a future
  protocol v2 negotiate instead of requiring heuristic detection. The layered pass policy that goes
  with it (protocol_version is the only hard-gate candidate; package version never blocks, only
  informs; capability enumeration is the real compatibility instrument; DEV/LATEST rejected in favor
  of semver `X.Y.Z-dev` prerelease identity reported by the running code) is recorded in
  DesignDecisions.md.
- **Jagged arrays `new T[n][]` (NU-9, NU-71 ruling ③)** — jagged array creation, declarations, and
  type positions now work across the board: `new int[3][]` (outer array with null rows — exactly C#
  semantics), `int[][] grid`, chained indexing `g[i][j]`, `foreach (int[] row in g)`, `typeof(int[][])`,
  `is`/`as` with multi-`[]` suffixes, array return types and parameters (`int[] Foo(int[] xs)`),
  jagged-of-generic (`List<int>[]`), three-plus levels (`new int[2][][]`). Grammar: nine single-`[]`
  type positions extended to `*` and `new T[size]` accepts trailing `[]` ranks; two declaration-routing
  predicates learned multi-pair skips. Rectangular `[,]` / `new int[3,4]` and nested-brace initializers
  (`new int[][] { {1,2} }`) remain unsupported by signature (NU-71); the `MULTIDIM_ARRAY` hint narrowed
  to rectangular forms only — jagged creation no longer trips it. Flat initializers on jagged creation
  (`new int[3][] { 1, 2 }`) get a targeted error pointing at the sized form.
- **`PropUtils.SetProperties(target, "path", value, ...)` — atomic batch writes** — one SerializedObject, one
  Apply, one Undo record for any number of fields; every pair goes through the propertyType-aware dispatch
  and slot-type validation (the run3j trap just works: `1` into a Boolean slot becomes `true`). All-or-nothing:
  pairs are resolved and validated first, and any failure (unresolvable path, wrong ref-slot type, odd argument
  count) throws naming the pair index, path and reason BEFORE anything persists — no partial writes. From UCMD
  both call forms work: variadic (`PropUtils.SetProperties(c, "m_Intensity", 2.5, ...)`, binder packs params)
  and a prebuilt `object[]`. Motivation: per-call Apply in `SetProperty` is what pushed bulk scenarios
  (261-field builds) into hand-rolled raw `SerializedObject` writes.
- **`RAW_SERIALIZEDPROPERTY_WRITE` llm_hint** — raw `SerializedProperty` typed-value assignments
  (`.intValue = x` etc.) are plain member writes the sandbox does not block, but they bypass the
  propertyType dispatch: the run3j incident wrote `1` via `intValue` into 261 Boolean slots (`m_Enabled` etc.)
  — Unity silently rejects each (console error per attempt, field unset). The hint fires on raw typed-value
  writes and points at `PropUtils.SetProperty`/`SetProperties`; `arraySize` is deliberately exempt (legitimate
  resize idiom) and comparisons (`==`) never match.
- **Typed lambda delegates cover all .NET arities up to 16 parameters (NU-14)** — the delegate-conversion
  whitelist accepted only ≤2-parameter `Func`/`Action` shapes (hand-written adapters), so 6-parameter
  factory delegates failed with "up to 2 parameters" (three benchmark rounds burned turns on it), while
  dynamic invocation of untyped lambdas had no limit at all — a two-layer boundary nobody had documented.
  The whitelist is now table-driven and the per-arity adapter fan-out is T4-generated
  (`Templates/LambdaAdapters.tt` → `LambdaAdapters.g.cs`, gated by the CI t4-codegen job): hand-writing
  28 arity-only-different methods invites index slips that compile clean and silently mis-pass arguments.
  The safety boundary is orthogonal to arity and unchanged: BCL compute delegate families only —
  `UnityAction` and other event delegates stay rejected (lambdas must not escape the script's lifetime).
  Every arity 1..16 is test-locked with a sum check that breaks if any argument position is dropped or
  duplicated.
- **Function return types accept the full type grammar (NU-13)** — the return-type position took
  only single-token types: `UnityEngine.Vector3 GetPos()`, `List<int> GetL()` and
  `Dictionary<string, int> GetD()` all failed to parse (bare `Vector3 GetV()` was the only usable
  form; run3h-CLI S3). Both the grammar rule and the statement gate
  (`IsFunctionDeclarationAhead`, a 3-token lookahead that rejected dotted/generic shapes before the
  rule was ever reached) now handle dotted, generic and combined forms, including the
  `function <type> Name(...)` variant. Corpus-locked.
- **`MULTIDIM_ARRAY` llm_hint** — multi-dimensional (`new int[3,4]`, `int[,]`) and jagged creation
  (`new int[3][]`) forms fail to parse with raw syntax errors (run3g-MCP S3); the hint states both
  are unsupported — including that the commonly-suggested jagged workaround itself fails to parse —
  and points at the working alternatives (`List<List<T>>`, `List<T>[]` built per element). Full
  multi-dim support is deferred to the next version line.
- **Verbatim strings `@"..."`** — no escape processing (except `""` for one quote), raw newlines
  preserved, C# semantics. Windows paths are the headline: `@"C:\Assets\M.mat"` needs no doubled
  backslashes (a recurring shell-shredding error source in benchmark runs). Grammar + corpus-locked.
- **Array-typed function parameters** — `int Sum(int[] xs)`, `int Count(List<string>[] rows)` now
  parse and call (the parameter type rule gained the `[]` suffix; `parameterTypeName` itself is
  shared with typeof/catch and unchanged).
- **`OUT_REF_PARAM` llm_hint** — `out`/`ref` calls (e.g. `int.TryParse("5", out var n)`) fail to
  parse with no pointer; the hint states the return-value / container alternatives. out/ref itself
  stays unsupported (call-convention writeback is an executor semantics change not worth it).
- **Corpus: misreported gaps locked as supported** — namespace-qualified enum casts
  (`(UnityEngine.FontStyles)v`), dotted generic args (`List<UnityEngine.Vector3>`), and 3-param lambdas
  all parsed fine when probed; they are now corpus-locked against regression (the run3f/g/h feedback
  listed them as unsupported).

- **fake-null assignment errors are now typed correctly** — assigning a member on a
  GetComponent placeholder (component absent from the GameObject) used to report
  "value type incompatible (Single → Single) or setter threw" — identical types, pure
  misdirection; the error now says the target is Unity fake-null (missing or destroyed)
  and points at component verification (run3e issue list). The variable dump's
  "(Light destroyed)" wording (which suggested destroyed-rather-than-absent) now reads
  "null (Light missing-or-destroyed — GetComponent returns this placeholder...)".

- **`INT_SUFFIX` llm_hint** — `2L` fails to parse (no L/l integer suffix; f/d float suffixes work);
  the hint states the plain-integer and Convert.ToInt64 alternatives. From the ATP run3e issue list.
- **Ambiguous-short-name errors now also point at the serialized-field bypass** — when a name clash
  only blocks assigning a serialized enum field (the run3e FontStyles case), the error adds
  `PropUtils.SetProperty(obj, "m_field", value)` — the shortest UCMD path, since a using directive
  is not always convenient to inject.
- **parseJson manifest-driven assembly pattern documented** (script_ref builtin + workflow) — read
  the whole manifest, expand with parseJson, cross-check `created == items.Count`. The run3e S3
  incident (33 components silently skipped by a hand-rolled `Split('|')` encoding, zero errors) is
  cited in-place; the builtin itself already existed — this closes the discoverability gap.

- **reflection-write rejection copy states the verified risks** — the Tip
  ("silently reverted at the next serialization pass") claimed a revert
  behavior that did not reproduce against an edit-mode scene object
  (live-verified: the raw write propagates to the serialized view
  immediately). The Tip and the DebugUtils warning now state the verified
  risks instead: the write bypasses Undo and the modified-tracking
  pipeline — not persisted (lost on reload unless the scene is dirtied by
  another change) and can be silently overwritten by later serialization
  passes or stale Inspector views. Guidance (PropUtils / DebugUtils
  channels) unchanged
- **`THIRD-PARTY-NOTICES.md` ships with the release** — consolidated
  third-party license declarations, grouped by license: ANTLR4 C# Runtime
  (BSD-3-Clause, the one third-party binary actually redistributed in the
  archive), ModelContextProtocol (Apache-2.0) and the Microsoft.Extensions
  family (MIT, embedded in the self-contained binaries), the Unity-side
  package dependencies (Unity Companion License — resolved by the user's
  Unity project, not redistributed by this archive) and the DSH plugin
  peers (provided by the Harness host, MIT). Copies to the platform root
  via publish.ps1. `package.json` gains the missing `license` field
  (Apache-2.0)
- **`Limitations.md` ships with the release** — a consolidated, honest index of what
  NovaUnityUse cannot do and does not promise: sandbox is defense-in-depth not isolation,
  UCMD is single-frame synchronous (no cross-frame measurement in script), the deterministic
  limits, the language/USL boundaries, Editor-vs-Player tool differences, multi-session
  interleaving semantics, the residual fake-success risks, compatibility edges, and the
  product Non-Goals. Each entry points at its authoritative section (safety.md /
  CSharpCompatibility / DesignDecisions) — the doc is a boundary map, not a second source
  of truth. Copied to the platform root by publish.ps1 with the same release-layout link
  rewrite as UserManual.
- **Cancel-progress for long scripts** — scripts no longer have a wall-clock timeout (see Removed); in the editor a cancelable progress bar appears after ~1s and refreshes at statement boundaries ("executing line N"). Cancelling stops the script and reports that statements executed before that point already took effect and are not rolled back. Batchmode/headless and Players get no bar (no UI).
- **Timeout recovery anchor** — when the client times out waiting for a response, the error now carries the request id and the client's send timestamp; when the command later finishes and its response can no longer be delivered, Unity logs the dead response (`Failed to send` / `Dropping stale response`) with that id and its success flag. `await_log --filter <id> --since <sent_at>` therefore yields the command's true outcome instead of a blind re-run. Applies to CLI and MCP.
- **`timeout_sec` on the MCP execute_script / execute_code tools** (default 30s, max 3600s, matching the CLI's `--timeout`). The harness's own MCP wall clock still applies first (ZCode 30s, DSH 60s, Codex 300s) — the parameter description says so.
- **`script_compile.raced_assemblies` / `raced_files`** — assemblies (and up to 20 project-relative
  source paths) whose source was saved while the compile that produced the current dll was running:
  the dll is newer than the file but lacks the edit. Always a subset of `stale_assemblies`; the note
  names them and says to refresh again. Present on refresh stubs, task completions and `status`.
- **Play-aware refresh lifecycle** — calling refresh_assets in Play now persists an explicit
  `waiting_for_edit` stage before import/compile: exit is requested only after the intent is saved,
  refresh proceeds after EnteredEditMode plus a stable Edit check, and an exit-triggered reload
  resumes the same Task without duplicate exit or false domain_reload failure. Stub and terminal
  results disclose `play_mode_before/action/after` and `will_resume=false`; refresh and play_mode
  enter also return busy with `blocking_task_id` instead of racing each other.
- **Play scene-write persistence disclosure** — PropUtils scene GameObject/Component writes during
  Play now mark execute results with `play_session_only=true` and `persistence_note`, including
  when the script later fails. One notice per execute call clarifies that changes are session-only
  and discarded on Play exit; asset writes and the Edit Mode Undo path are unchanged.
- **Task lifecycle for every cross-frame command** — TaskRegistry moved to the Runtime assembly and is
  shared by Editor and Players (Editor: SessionState across domain reloads, reset on Editor restart;
  Player: process memory). `refresh_assets`, `run_tests`, `scan_test`, `play_mode`, asynchronous
  `capture_screenshot`, and `run_usl`/`click_ui --real` all return one stable `task_id`
  (`<kind>_yyyyMMddTHHmmssfffZ`); scheduled/started/phase/completed logs share it and completion is
  idempotent. Command semantics: refresh completes with the post-import/post-compile verdict; test
  runner completion is `completed` even when NUnit cases fail (compile/stale/start failures are
  `failed`); play_mode waits for the requested Entered state across its reload; Editor screenshots
  finish only on a verified fresh frame (advanced frame counter or successful offscreen fallback)
  or explicit capture/timeout failure, while Runtime Player screenshots retain fresh non-empty file
  semantics; one accepted USL run (including repeat and quick click) is exactly one Task, and domain
  reload terminates it as `cancelled/domain_reload`
  without claiming step resume.
- **Task queries through `status` on both hosts** — `status --task-id <id>` retrieves one task and
  its terminal result; `status --tasks` lists active/recent tasks for recovery after a lost stub
  response. The same optional selectors ship through CLI, MCP, Runtime Players, and DSH without
  adding another status verb; wire request IDs remain transport/debug details.
- **NamedPipe transport regression suite in Windows CI** — real cross-generation reconnect tests
  now run alongside the existing connection/exit-code contract checks on every push and PR.
- **`status` command** (Editor only) — one-shot read-only snapshot of the connected editor:
  identity (unity version / scene / render pipeline / project path / interaction mode /
  run_in_background / package link form), play extras (`is_paused` / `is_updating`;
  `is_playing` lives in the identity section), compile verdict (the same relational
  source-vs-dll mtime verdict `refresh_assets` carries, plus `compile_requested` /
  `compile_settling` from the compile gate), and the USL pipeline status (experimental
  tier, transparent passthrough of `usl_status`). Three admission rules: read-only
  (never triggers compile/import), per-section degradation (`*_unavailable` fields
  instead of failing the whole command — status is what agents call when they suspect
  the editor is misbehaving, so it must stay usable when things misbehave), and cheap.
  Ships across CLI (`UnityUse status`), MCP (`status` tool, verbatim passthrough), and
  the dsh plugin (`unity_use_status`); Runtime Player connections return the platform
  section set described in the dual-platform entry below.
- **Idempotent-refresh pointer** — consecutive "nothing to compile" refreshes now count
  (SessionState, survives domain reloads, editor-restart reset is correct semantics):
  the 2nd consecutive up-to-date refresh appends "run status instead of re-refreshing"
  to the verdict note, the 3rd repeats it, the 4th+ goes silent (an agent that ignored
  two pointers will not read the fourth — noise discipline).
- **`--timeout=SEC` on `execute_script` / `execute_code` / `execute_stdin`** (seconds,
  1-3600, default 30) — extends the client-side wait for known-duration heavy calls
  (BioMed evaluation D1, lightweight form). The editor still blocks while the script
  runs synchronously; longer/fire-and-forget work keeps the sink-into-Editor-code +
  log-marker pattern, now documented in SKILL's new "Unattended / Long-Running Work"
  section (which also covers the durable background-run switch, marker polling, the
  no-Profiler FPS differential, and OpenScene-in-play).
- **T2 gap batch: switch expressions (C# 8) and statement-body lambdas**
  — `v switch { 1 => "a", string s when s.Length > 3 => s.Length, _ =>
  "other" }`: arms evaluated in order — constants/null via UnityEquals
  (cross-type == semantics), type patterns with binding + when guards
  (the statement-switch pattern machinery reused wholesale), and discard
  `_` (text predicate: `_` before `=>`; `_` stays a legal identifier
  everywhere else). No-match throws with explicit discard-arm advice
  (C# SwitchExpressionException's runtime equivalent). Statement-body
  lambdas (`n => { var r = n * 2; return r; }`, `(a, b) => { ... }`):
  return exits the body via the reserved InvokeBody seam
  (ReturnException, same skeleton as user functions), void bodies run
  side effects, closures and the LINQ predicate funnel work with either
  body form; the debugger treats bodies atomically (try-block
  precedent). Disambiguation: block alternatives listed BEFORE
  expression alternatives in the grammar so a `{` after `=>` always
  parses as a block (ALL(*) prefers the earliest full match, matching
  C#'s rule). The LAMBDA_SYNTAX and SWITCH_EXPRESSION parse-failure
  hints retired (their "not supported" text is false for legal scripts
  now). Bare `default` literal deliberately NOT added (no static target
  in a dynamic evaluator — inherent semantic gap; default(T) covers).
  Corpus: e75/e76 added, n26 retired with legalization (baseline 265).
  Headless 1371/0 (6 new tests; 3 stale fixtures flipped — two tests
  used statement lambdas as their parse-error fixture, one asserted the
  old switch-expression rejection); live probes green (constant arm,
  type+when, block return, void+closure, LINQ block predicate)
- **T1 gap batch: `?[` null-conditional indexing, `using (...) {}` resource
  statements, foreach iteration variables are read-only** — three C# parity
  closures. `x?[i]` mirrors `?.` (parser-level QUESTION+LBRACKET lookahead;
  when the target is null the index expression is NOT evaluated, C#
  semantics). `using (var x = f()) { ... }` / `using (expr) { ... }` bring
  the editor idioms (EditorGUI.ChangeCheckScope, EditorGUILayout.
  DisabledScope) to scripts: Dispose is guaranteed via try-finally
  including exceptions and control-flow breaks; null resources are
  skipped; Dispose goes through the ordinary instance-call funnel (guards
  apply; non-IDisposable gets a clear member-not-found error); the
  resource variable lives in a statement-scoped scope; the debugger
  treats the block atomically (try-block precedent); single-resource
  declarations only (multi-resource form deliberately omitted). foreach
  iteration variables are now READ-ONLY in both var and annotated forms
  (C# CS1654 runtime equivalent — previously the annotated form silently
  allowed reassigning a slot-local copy; same-type assignments reject
  too, matching C#); the rejection message suggests copying the variable.
  Corpus: existing cases zero-drift except one negative-case error
  wording (`using;` reports 'Unexpected token' instead of 'Expected
  identifier' — both clean single errors, accepted); e73/e74/n34 added
  (baseline 264). Headless 1365/0 (6 new tests; 1 old assertion flipped
  with the read-only semantics; using-statement tests use a
  DummyDisposable target because System.IO MemoryStream is blocked by
  the sandbox instance surface — an environment fact worth remembering);
  live probes green incl. a real ChangeCheckScope idiom and
  index-side-effect skipping
- **declaration patterns: `o is T x` and `case T x when <guard>`** —
  the two C# pattern idioms agents reach for most. `o is T x` ALWAYS
  binds: the value on match, typed null otherwise — the interpreter has
  no definite-assignment analysis, so always-binding makes the negated
  early-return idiom (`if (!(o is T x)) return; x...`) work directly,
  and mistaken use in the mismatch branch yields a clean typed-null NRE
  instead of a compile error (divergence from C# documented in
  csharp_diff). Bound variables carry type T and follow the var-binding
  assignment checks. Switch type patterns test in section order, bind
  on match, then evaluate the `when` guard with the binding in scope
  (guard false falls through to later labels); `case null:` rides the
  existing non-constant case mechanism. Bindings go through a new
  declare-or-assign BindPatternVariable (loop re-evaluation safe, no
  "already declared" errors). `when` is a contextual keyword (text-
  predicate, `case Light when:` declares a variable named when — same
  no-keyword-table policy as await/async/yield). Pattern type names are
  checked against the cast-target forbidden set with a dedicated
  message; plain `o is T` (no binding) keeps its exact previous
  behavior. Grammar additions are pure relaxation — corpus dump showed
  only the mechanical `= null` lines of the two new optional AST fields;
  e71/e72/n33 added to baseline (261 cases). Verified: headless 1354/0
  (12 new tests incl. both forbidden-type static rejects via direct
  SafetyChecker invocation — TestHelper bypasses the static layer);
  live probes — match/early-return/switch+when/case-null/forbidden/
  when-as-identifier all green
- **access/static modifiers on declarations are parsed and dropped
  (supported but not encouraged)** — `public void Foo() {...}`,
  `private static int Calc(int n) {...}`, `public int x = 5;`,
  `private TMPro.TMP_Text label;` now execute exactly like their
  modifier-less forms. The absorbed set is deliberately five
  semantically-void words for a global-function model (public/private/
  protected/internal/static, stackable); semantic and class-model words
  are NOT absorbed and still fail to parse: async (absorbing it would
  silently rewrite async intent — ASYNC_SYNTAX hint covers it),
  virtual/override/abstract/partial (class-member code smell), unsafe.
  The words remain legal identifiers everywhere else (positional
  absorption, not keyword reservation). Implementation: optional
  declarationModifiers sub-rule on the three declaration rules +
  modifier-skip offset in the three routing predicates; AstBuilder
  drops them, AST unchanged. The CSHARP_FUNCTION_DEF llm-hint retired
  in the same batch — valid scripts now contain the pattern, so the
  unconditional regex would false-positive on every legal use
  (SWITCH_STATEMENT lesson). Docs take a supported-but-discouraged
  stance: csharp_diff row + CSharpCompatibility §8 sibling block teach
  "omit the modifier; absorption is a cushion for C# muscle memory".
  Verified: corpus zero-drift, e69/e70/n32 added to baseline, headless
  1342/0, live probes (both positions absorb and execute, identifiers
  untouched, async/virtual still rejected)
- **plain dotted type declarations are now legal** (`TMPro.TMP_Text t;`,
  `TMPro.TMP_Text t = ...;`, declare-then-assign across statements) — the
  SKILL.md "top agent trap" (Gotcha #2) retires. The grammar already allowed
  dotted types without generic/array suffixes (`dottedTypeWithSuffix` made
  both optional); the only gap was the statement-routing predicate
  `IsVarDeclTypeAhead`, which after skipping the dotted prefix only accepted
  `[ ]` / `<...>` continuations. It now also accepts a dangling declarator
  followed by `;` or `=`. The discrimination is purely structural — member
  writes (`go.transform.position = v;`, `Button.enabled = true;`), chain
  calls (`a.b.c();`), and bare member expressions (`a.b.c;`) have no
  identifier dangling after the chain, so expression routing is untouched
  (corpus dump: zero drift on existing cases). Two-segment `Button b;`
  declarations keep their original route (no dotted prefix). Without an
  initializer the variable binds null; a misspelled dotted type surfaces as
  a type-resolution error with candidates; a missing `;` still reports
  cleanly as `Expected ';'` (corpus n31). Verified live: all three target
  forms plus expression-preservation probes; headless 1341/0/12; SKILL
  Gotcha #2 rewritten around the surviving semicolon fact (9-gotcha
  structure kept), overview/csharp_diff rows updated, Gotcha #4's dead
  cross-reference reworded
**path-based pairing (connect by project path, not just pipe names)**

- `pair` accepts a Unity project root path in three tiers — exact path,
  path suffix (`Dev/MyGame`, bare folder name `MyGame`), substring —
  plus `~` expansion; the old full-pipe-name form keeps working. The
  "pair takes the FULL pipe name" gotcha is gone
- `scan` (CLI `scan` / MCP `scan`) now pings every discovered instance in
  parallel and reports `project_path` / `unity_version` / `is_editor` /
  `responding` per instance; dead socket files from crashed editors show
  up as `[not responding]` instead of looking alive; `query` filters by
  pipe name OR project path
- auto-pairing gained a cwd rule: with several instances live, the CLI
  auto-pairs only the instance whose project root contains the current
  working directory (announced loudly with the project path and a switch
  hint); otherwise it errors listing all instances with their paths.
  MCP keeps list-and-ask (its process cwd is not the project); its `pair`
  tool gained a `project_path` parameter as the reliable selector, and
  every auto-connected tool response now carries `_auto_connected_path`
- saved connections self-heal across pipe renames: when the paired pipe
  name disappears but the same project root is live (package upgrade
  renamed the pipe), the CLI/MCP re-point the config by stored
  `project_path` (legacy configs: by basename) and announce it — no
  manual re-pair needed

**USL action verbs + wait-until-true (the sequence-language upgrade)**

- action-verb family: log (timeline breadcrumbs, info/warning/error),
  pause_editor [true|false] (mid-timeline orchestration barrier — the
  player loop freezes, execute_script keeps working, next run_usl
  auto-unpauses; wall-clock timeout keeps counting so size timeout_sec
  for planned barriers), stop_play (script aborts by design per the
  play-session lifecycle), screenshot ["path.png"] (game view, async —
  follow with wait 10f; quoted paths only), profiler_record
  ["file.data"] / profiler_stop (session or in-memory). '!' is
  rejected for action verbs (no raycast semantics); '?' tolerates
  editor-only unavailability on Player builds
- wait-until-true "UCMD bool expression" [timeout]: per-frame polling
  of any predicate — strict bool (no truthiness), evaluation errors
  strictly distinguished from false (step_failed with an
  execute_script remedy vs wait_failed timeout), expressions must be
  quoted (they contain > < ( ) outside UIS lexing). Grammar unchanged
  (verbs are IDENTs; the expression rides a STRING)
- orchestration paradigm documented (USL segment → pause barrier →
  UCMD tools → observe → drive again) in USL.md §8.1 and usl_ref;
  two-family verb contract and the observe/manipulate/orchestrate
  split between tools / execute_script / run_usl documented across
  the reference

- **typed lambda storage & stored-lambda invocation** — `System.Func<string,bool> isB = s => s.StartsWith("B");`
  converts at the declaration, assignment, and explicit-cast positions (`(System.Func<string,bool>)(s => ...)`,
  lambda self-parenthesized) and the stored delegate is invocable later; typed collections work too
  (`var cap = new List<System.Func<int,int>>() { x => x + 1 }; cap[0](3)` — non-identifier direct calls
  previously DROPPED their target in the AST builder). Arrays/sequences support `Cast<T>()`/`OfType<T>()`
  with explicit type arguments; the extension-method fallback closes the first uninferred generic arg from
  the explicit type and re-checks receiver compatibility (same-name PLINQ extensions like
  `ParallelEnumerable.Cast` otherwise win the race and explode in argument conversion). The whitelist
  rejection message now states the real boundary honestly (typed storage in script variables is fine; what
  is banned is escaping the script's lifetime via events/component fields).
- **expression-body lambdas** (`x => x + 1`, `(a, b) => a - b`, `() => 42`, nested) — parameters are
  dynamically typed, closures capture by sharing the scope chain (C#-observable semantics: two-way
  writes, per-iteration foreach capture, survival past block exit), and lambdas convert to the
  Func/Action/Predicate/Comparison delegate families (0–2 params) at the argument-marshalling
  funnel. This unlocks predicate LINQ (`Where`/`Select`/`Any(pred)`/`OrderBy`/`First(pred)`), List
  methods (`Find`/`Exists`/`RemoveAll`/`Sort(comparison)`), and direct invocation of stored lambdas
  (`var f = x => x * 2; f(21);`). `OrderBy` TKey / `Select` TResult are object-backfilled (strict
  inference first, additive fallback); exceptions thrown inside a lambda body carry body line info
  and are catchable by script try-catch (EXCEPTION_CAUGHT fires). A lifecycle latch makes
  post-script invocations (e.g. enumerating a stored lazy `Where` result) fail cleanly; event
  delegates (UnityAction etc.) and custom delegate types are rejected with actionable errors.
  Statement-body lambdas remain unsupported and get a dedicated `LAMBDA_SYNTAX` hint (replacing
  the now-obsolete `ARROW_FUNCTION` unconditional regex). Also fixes two latent resolver bugs the
  feature exposed: open generic instance methods (LINQ iterator's own `Select<TResult>`) were
  blindly selected and crashed at invoke; lambda arguments could bind to non-delegate overloads
  (`Sort(IComparer)` racing `Sort(Comparison)`).
- third client interface besides CLI/MCP: `dsh-plugin/`, a DeepSeek Harness plugin bundle
  (TypeScript) registering `unity_use_get_logs` / `unity_use_execute_script` /
  `unity_use_list_hierarchy` host tools over the unchanged stateless wire protocol

  (snake_case request keys, single-instance-pipe connect retry — both contract-pinned by
  fixtures and verified live against an editor 2026-10-09); protocol core is extraction-ready
  (zero Node/DSH imports, boundary-guarded by tests) for a future standalone TS client
- dsh-plugin `.unityuse/connection` auto-discovery now resolves from the calling session's
  workspace (`exec.agent.session.header.cwd`) instead of the host process launch directory,
  which never contained the file in real sessions; both failing lookups report diagnostics.
  All three tools verified end-to-end in the live desktop profile after a full host restart
  (2026-10-09), including session-cwd discovery with no `project` argument. Note: the host
  caches bundle modules — code changes need a profile restart, and a plain app relaunch may
  leave the old host holding the web port (kill the stale `DeepSeek Harness.exe` processes)
- dsh-plugin peerDependencies tightened from `*` to the running harness line
  (`@deepseek-ai/cordis ^4.0.4`, `dsh-tools`/`dsh-util-values` `^0.2.0-rc.2`), so
  plugin-manager now enforces DSH runtime compatibility at install/startup
- root publish.ps1 ships the DSH plugin bundle: builds lib/, runs pnpm pack (prepack
  carries Docs/Embedded into the tarball) once per invocation and drops
  novaunity-client-plugin-dsh-<version>.tgz at every platform root (install with
  `dsh plugin add <platform-dir>/<tgz>`); the plugin's
  package.json version is now derived from Directory.Build.props at publish time
  (single source of truth, synced like UnityUsePackage's)
- dsh-plugin doc tools added: unity_use_script_ref / uis_ref / workflow serve the
  embedded-doc markdown (single source Docs/Embedded/, the same files the C#
  binaries embed — following the 8703d57 pipeline) from a plugin-shipped copy
  (prepack copies Docs/Embedded into the bundle; session-workspace Docs as dev
  fallback); no Unity connection needed, no-arg returns the overview, unknown
  sections error with the available list
- dsh-plugin unity_use_scan added: local enumeration of live unity_use_* pipe servers
  (one entry per running Editor/Player host, name + project_name, optional
  case-insensitive query filter; mirrors the CLI scan and UnityUseCore's
  NamedPipeEnumerator including the Unix CoreFxPipe_ variant). Explicit
  multi-editor discovery for cross-project tasks; tool count 23 -> 24
- dsh-plugin: the six debug_* tools (debug_start/step/continue/stop/set_breakpoints/
  get_state) are removed to keep the tool surface aligned with CLI/MCP, which never
  wrapped the SteppableExecutor session protocol either — script debugging stays in
  the Editor's Script Debugger window (tool count 29 -> 23)
- dsh-plugin tool surface expanded to full CLI/pipe parity (26 host tools, up from 3):
  ping, scene queries (get_object/find_objects/find_references, parameterized
  list_hierarchy), execute_code (inline UCMD, no file round trip), list_addons,
  refresh_assets, scan_test/run_tests, profile_analyze, play_mode (client-side
  wait via ping polling), capture_screenshot (file_path form), click_ui,
  fill_inputfield, UIS input scripts (run/get_input_status/abort, client-side
  wait), and the six debug_* session tools — all thin snake_case forwarders over
  the unchanged protocol, `wait`/`wait_timeout_sec` implemented plugin-side
- custom `this[]` indexers now work in UCMD scripts: after the IList/string/
  IDictionary fast paths miss, `a[i]` falls back to reflection over the type's
  single-parameter public indexers (most-derived parameter type wins the
  overload pick, e.g. JObject's Item[string] over Item[object]); read, write,
  and compound assignment all go through it, guarded by the same
  RuntimeTypeGuard member funnels as property access. Motivator:
  `jObj["key"]` on Newtonsoft JObject previously errored with "does not
  support indexing" (JObject implements only the generic IDictionary<string,
  JToken>, not the non-generic one). Limits: multi-argument/multi-dimensional
  indexers stay unavailable (single-index grammar), and writing through an
  indexer on a struct is explicitly rejected (the boxed-copy write would be
  silently lost)

- **`run_tests` task terminal state carries the failure details (NU-128)** — the task result
  (`status --task-id`, the Registry record's result) used to hold only the counts; the failing test
  names, messages and stack traces lived only in the one-line legacy `run_tests finished` marker,
  which agents had to re-query and parse out of a log. The terminal summary now carries `failures[]` —
  the first five with `name` / `result_state` / `message` / `stack_trace` (single-lined and capped;
  the full text stays in the marker) — plus a `full_list` pointer to the marker when there are more.
  Green runs gain no keys; `execute`'s `--json` is unchanged
- **`CONSOLE_WARNINGS` runtime llm_hint (NU-121)** — a script's failure may be explained only by a
  Warning some API logged during execution (TMP 3.0.7 `CreateFontAsset` logs "Unable to load font
  face …" and then returns null; the script then throws on that null, and the failure output used to
  carry no trace of it). Failed scripts now disclose what the console warned while they ran: the hint
  names the count, quotes the first warning (single-lined, capped) and points at `get_logs
  --level=warning --since <the response's envelope timestamp>`. Successful scripts stay silent
- **`ARRAY_GENERIC_ARGUMENT` parse-failure llm_hint (NU-123)** — array types are not supported as
  generic type arguments (`new List<int[]>()` / `Dictionary<string, int[]>` fail with an unspecific
  `Unexpected token ]`). When a parse failure meets that shape in the source, the response now names
  the limitation and the alternatives (nest as `List<List<int>>`, store coordinate pairs as
  `List<Vector2>`; jagged array declarations themselves, `int[][]`, are supported)

### Changed

- **`execute_code` guidance now names the length boundary (NU-155)** — all four
  surfaces stated only the positive routing ("1-3 line probes"), never the inverse rule or why it
  matters: anything beyond a few dozen lines belongs in a .ucmd file run via `execute_script` — on
  failure, retries re-send only the path, not the whole code, which is otherwise re-billed in full
  as output tokens on every attempt (run3n measured 0.15-0.35 CNY per failed loop on a ~2750-line
  inline script; cached-token amplification over ~55 subsequent steps nearly doubled the run's
  token total). The MCP tool description, CLI help, DSH plugin text and the SKILL quick reference
  now all state the boundary and point at `Temp/last_error_code.ucmd` as the migration starting
  point. Runtime half shipped alongside: an `execute_code` response whose code exceeds 8KB carries
  the `LARGE_INLINE_CODE` hint naming the per-retry re-billing (success or failure — the next
  script should be a file)
- **USL's `screenshot` verb carries its capture receipt (NU-137)** — the verb used to return bare
  Ok, so agents could not tell which backend produced the image (the screencapture/RenderTexture
  backend receipt lives in the capture task's terminal state) and a screenshot taken in a foreground
  editor can bake editor windows overlapping the Game view into the image — one such phantom was
  chased as a scene problem for ten minutes. The run snapshot's note now carries the output path and
  the capture task id (receipt via `status --task-id <id>`), and usl_ref discloses the overlap
  possibility with a cross-check pointer. The Player fallback's bare `ScreenCapture` path (no
  new-frame guarantee) is unchanged — the editor path already runs through the capture_screenshot
  pipeline
- **`log` / `print` / `warn` / `error` render collections element-wise (NU-126)** — a collection
  argument used to print its .NET type name ("List`1[System.String]"), zero information for an agent,
  so list-shaped values (e.g. `listAssemblies` results) had to be `string.Join`ed or returned instead
  of logged. Collections now render as `[a, b, c]` — dictionaries as `{k=v, …}`, nested collections
  recursively — capped at 20 elements with a `(+N more, M total)` marker; strings stay verbatim and
  non-collection arguments keep their existing formatting (GameObject names, floats, bools). This is
  the documented LLM-friendly divergence, not a C# parity gap: `"" + list` is a type name in C# too
- **A failed script's text output leads with the error (NU-127)** — `Errors:` (first error, code context,
  variables) and `Hints:` now come first. The `Output (printed before the failure)` section follows, and the
  per-object list is replaced by a one-line `Objects created/modified before the failure: N (last: …)`
  summary (the full list is in `--json`). Until now up to 20 object lines — and up to 200 output lines —
  were printed ahead of `Errors:`, pushing the actual error past the first screen for scene-building
  scripts. Applies to `execute_script`, `execute_code` and `execute_stdin`; `--json` is unchanged
- **`TMP_TEXT` hint replaced by `ABSTRACT_LOOKUP_EMPTY` (NU-124)** — the old hint fired on every script that
  contained `GetComponent<TMP_Text>()` and claimed it "returns null", which is false: the lookup returns the
  `TextMeshPro` / `TextMeshProUGUI` on the object, a form the skill recommends. A hint is now emitted only
  when an abstract-base lookup (`GetComponent` / `GetComponents` / `GetComponentInChildren` /
  `GetComponentInParent`) actually comes back null or empty; it names the object and appears once per
  object and type per script. The two accurate TMP hints (an abstract class cannot be `AddComponent`ed or
  `new`ed) are unchanged
- **Typed numeric variables are really typed (NU-112)** — **breaking**: `float f = 1;` now holds a
  Single, `double d = 1;` a Double, `long l = 1;` an Int64 — the declaration converts the initializer, and
  later assignments convert too, by C#'s implicit numeric conversion table (int → long/float/double, byte →
  int, char → int, float → double …). Until now the annotation was only *checked* and the original value was
  stored: `float f = 1; f / 2` gave 0 (integer division on a hidden Int32), `long l = 2147483647; l + 1` wrapped
  to -2147483648, and `foreach (float x in intList)` handed out Int32s — the documented contract ("数值拓宽走
  隐式转换，与 C# 一致") was not implemented. **Behavior change**: a script that relied on the accidental
  Int32 (for example using a `float` variable as an array index) now fails — `… index must be an int` — which
  is what C# says too
- **In-range int constants bind to the narrow integral types (NU-106)** — `byte b = 2;`, `short s = 2;`,
  `sbyte`, `ushort`, `uint`, `ulong`, the assignment `b = 3;`, array literals `new byte[] { 1, 2, 3 }` (which
  used to fail outright with a bare `not a widening conversion / Parameter name: value`) and element writes
  `a[0] = 1;` now follow C#'s constant-expression conversion. Out-of-range constants fail with the range
  (`Constant value '300' cannot be converted to a 'Byte' … 0..255`, CS0031); a non-constant int still needs a
  cast (`byte b = x` → CS0266), and `char c = 65` needs a cast as in C#. Compound assignment and increment
  follow C# as well: the result is cast back only when the right operand is implicitly convertible to the
  target — `byte b = 255; b += 1` gives 0, `b++` works (and `++`/`--` on `byte`/`short`/`sbyte`/`ushort`/`uint`
  is supported at all now), while `int i = 1; i += 1.6` is rejected exactly as in C#
- **Conversion errors quote the real C# verdict** — numeric narrowing cites CS0266 (it used to say CS0029 for
  every case, and claimed "C# rejects this" for `byte b = 2`, which C# accepts); `float f = 1.5;` suggests the
  `f` suffix (CS0664); array-element failures name the element and the needed cast instead of surfacing the
  raw `Array.SetValue` exception
- **`Vector3 * 1.5` explains itself** — `Cannot apply operator '*' to 'Vector3' and 'Double'` now adds that
  the type defines the operator for float operands only and to write the literal as `1.5f` or cast
  `(float)value` (C# rejects it too, CS0019)
- **`findType` / `getType` reject an ambiguous short name instead of returning an arbitrary type (NU-43)** —
  **breaking**: both builtins used to answer a bare short name with whichever same-named type came first in
  assembly scan order, silently. In a stock project that answer is wrong for the most common UI names —
  `findType("Button")`, `"Image"`, `"Toggle"`, `"Slider"` returned the `UnityEngine.UIElements` types,
  `findType("Text")` returned `System.Net.Mime.MediaTypeNames+Text`, `"EventSystem"` the one in
  `UnityEngine.U2D.Interface`, `"Input"` the `UnityEngine.Windows` one — while using the same bare name in an
  expression reports "short name … is ambiguous" with every candidate. Now both builtins fail with
  `findType("Button"): short name 'Button' is ambiguous — N loaded types share it, so no single Type can be
  returned:` followed by the candidates (full name + assembly) and `Fix: pass the fully qualified name …`.
  Full names and unique short names behave as before; `getType` still resolves inside the script's `using`
  directives first, so `using UnityEngine.UI;` + `getType("Button")` keeps working. The ambiguity count uses
  the raw short-name index (a global type and a same-named namespaced type count as two)
- **A wrong type argument on a generic call is named in the error (NU-98 residual)** —
  `Object.FindObjectOfType<Wrong.Namespace.Thing>()` and `list.ConvertAll<Wrong.Namespace.Thing>(x => x)`
  used to fall through to `Cannot call UnityEngine.Object.FindObjectOfType(): the method exists but no
  overload matches these argument types` (non-generic overloads only) or `Method not found … check the method
  name spelling`, never mentioning the type. Both the static and the instance path now report
  `…<T>: type 'Wrong.Namespace.Thing' not found in any loaded assembly` with the `findType(...)` tip, the
  same diagnosis the `GetComponent<T>` family always gave. The original report was a namespace typo
  (`MoleculeViewer` for `MolecularViewer`) that cost two round trips
- **Indexing an array / list / string with a non-int index names the index (NU-104)** —
  `names[QualitySettings.GetQualitySettings()]` reported `Type 'String[]' does not support indexing in UCMD`,
  sending the reader after the array. It now reads `Cannot index 'String[]' with an index of type
  'QualitySettings' (…) — an array, list or string index must be an int. Cast the index, e.g. x[(int)expr].`
  (assignment: `… The assignment was NOT performed.`). Assigning into a string keeps the generic message —
  there the real reason is immutability
- **The loop-limit error names the setting and the alternative (NU-105)** — `Loop iteration limit exceeded`
  only said the statements so far were not rolled back. It now also says that native bulk calls
  (`.Count()` / `.Max()` / `.Where(...).ToList()`, array `.Length`) iterate inside C# and do not count, and
  that the user can raise 'Max Loop Count' in Tools > NovaUnityUse > Control Panel (scripts cannot)
- **The `AppDomain` guard points at the built-in diagnostics (NU-94 residual)** — reading
  `System.AppDomain.CurrentDomain` (a deliberately blocked type) is still rejected, but the message now
  names `listAssemblies(pattern)` / `listTypesInAssembly(assemblyName, pattern)` / `findType(name)` /
  `getType(name)` instead of only the file-read and host-tools guidance. The report behind it read a blocked
  script as "GetAssemblies returned an empty set"
- **Returned sequences are capped at 100 elements by default — explicit lists included (NU-100 follow-up)** —
  the limit first covered only the implicit materialization of lazy LINQ results, so `return xs.ToList()` (or
  any ready-made list / array, at any depth of the returned value) still dumped thousands of elements into the
  agent's context. Now every array or list in a returned value is limited to `Max returned sequence length`:
  a longer one fails the script (`… with 500 elements, above the returned-sequence limit of 100 — nothing was
  returned`) with three ways out (page with `.Skip(n).Take(100).ToList()`, narrow / aggregate the data, ask
  the user to raise the limit), and the returned value is withheld rather than truncated. Dictionaries and
  strings are not sequences; a lazy sequence not backed by a script lambda (`Enumerable.Range(0, 5000)`) has
  no length and is not checked (the 256 KB response limit still applies). **Behavior change:** a script that
  returned more than 100 elements in one sequence now fails until it pages, narrows, or the user raises the
  limit
- **`listAssemblies()` takes an optional `pattern` and no longer returns an unbounded list;
  `listTypesInAssembly` follows the returned-sequence limit** — `listAssemblies()` returned every loaded
  assembly (122 in a bare project) and `listTypesInAssembly` returned 100 entries plus a marker, so
  `return listAssemblies();` / `return listTypesInAssembly("X");` failed under the new limit. Both now size
  their output to fit it: `listAssemblies()` truncates at limit − 1 names and ends with a marker that points
  at its new `pattern` argument (`listAssemblies("Unity*")`); `listTypesInAssembly` returns at most limit − 1
  entries (99 by default) plus the marker, and adds the marker only when something was actually cut
- **An unterminated string literal is now a targeted error — including the shape that used to run
  silently (NU-99, split out of NU-90)** — the lexer tolerates a missing closing quote (legacy
  behavior), so the diagnosis fell to the parser, which reported whatever came next: the *next line's*
  closing quote (`Unexpected token: '";'` — up to three errors for one cause, at the end of the quote)
  or `<EOF>` (`var s = "unterminated` → `L2:1 Unexpected token: '<EOF>'` in a one-line file). Worse,
  a quote lost at the end of a line was **accepted**: `log("hello` + line break + `);` ran as
  `log("hello")` (C#: CS1010). Now `AntlrDriver` checks the token stream itself and reports exactly one
  error at the literal's start — `Unterminated string literal` (regular), `Unterminated verbatim string
  literal` (`@"`), `Unterminated interpolated string literal` (`$"`) — and discards the cascade that
  follows it (after one unclosed quote, every later quote pairing is flipped). Scripts that relied on the
  silent shape now fail; this is the only behavior change for previously-accepted input. Multi-line
  statements are unaffected (both C# continuation styles parse) and so are multi-line verbatim /
  interpolated strings. Background: this diagnostic is what produced NU-90 — an agent hit it on a
  six-line `info += "…" +` chain, concluded "UCMD statements cannot span lines", and single-lined two
  addons to work around it
- **Error positions in `execute_script` / `execute_code` / `execute_stdin` are relative to the code you
  passed — for `@param` scripts too (NU-90)** — a script declaring `@param` defaults runs with an
  injected preamble (two comment lines plus one `var` line per parameter), and every reported line
  number was counted in that preamble-augmented text: a 50-line addon reported `Line 52`, a runtime
  error on line 3 came back as line 6, the `code` context window showed the injected `var` lines, and
  the `EXCEPTION_CAUGHT` hint cited shifted lines. The response carried the offset (`line_offset`), but
  only the Script Debugger window subtracted it — CLI, MCP and agents had no way to know. All positions
  (parse errors, the `line N` inside the `Expected ';'` message, runtime errors with their code context,
  slow-statement warnings, the `L<n>` references in `EXCEPTION_CAUGHT`) are converted back before the
  result is returned and `line_offset` is always `0`. Breakpoint debugging is unaffected (it has always
  addressed the injected text)
- **Instance "method not found" names the generic signature instead of suggesting a typo (NU-92)** —
  `paths.ConvertAll(p => …)` (no type argument) failed with `Method not found: List`1.ConvertAll(1 args).
  Tip: check the method name spelling and argument count…`. UCMD does not infer type arguments for
  generic *instance* methods, so the generic definition is skipped during overload matching; the message
  now reads `'ConvertAll' is a generic method: ConvertAll<TOutput>(Converter<String, TOutput>). UCMD
  does not infer type arguments for generic instance methods — pass them explicitly (e.g.
  ConvertAll<ConcreteType>(...))`, mirroring what static generic calls already said. When a parameter is
  a delegate type outside the lambda whitelist, it adds that the method cannot take a lambda at all and
  points at `Select(...).ToList()` or a `foreach` loop. Non-generic misses keep the old text
- **`UnityEngine` value types in responses now serialize compactly (NU-97)** — `Color` / `Color32` →
  `{r,g,b,a}`; `Vector2/3/4` and the `Int` variants → `{x,y(,z(,w))}`; `Quaternion` → `{x,y,z,w}`;
  `Rect` / `RectInt` → `{x,y,width,height}`; `Bounds` → `{center,size}`; `Matrix4x4` → `{e00..e33}`
  (Unity's own field names). Previously they were expanded by reflection — `Vector3` came back as about
  280 bytes with nested `normalized` objects and a single `Matrix4x4` could exceed the response limit —
  and `Color` / `Matrix4x4` crashed the Editor (see Fixed). Clients reading `.x` / `.r` are unaffected;
  computed members such as `magnitude` / `normalized` are no longer present in the JSON. The converters
  live only on UnityUse's own serializer settings and were verified to leave other Newtonsoft users in the
  project and Unity's own serialization untouched.
- **Silent-failure mitigations for the compile/test/screenshot loop (NU-86/NU-87, D19/D20)** —
  `run_tests` results now carry per-assembly case counts (`assemblies[]`): coverage that silently
  shrank (a newly added/renamed embedded package dodged the import — real incident: 38/38 green
  with 30 tests absent) becomes visible per assembly. `capture_screenshot` scene-target markers now
  disclose `backend` + `frame_before`/`frame_after` (parity with the game path): a frozen unfocused
  loop reads as equal frame counts instead of a silent missing/stale image. SKILL Top Gotchas #12/#13,
  AGENTS.md compile protocol, and Limitations.md document the disciplines: wait for the task
  completed marker (error-entry emptiness is not compile-passed evidence), compare per-assembly
  totals across runs, submit Update-driven draws right before unfocused captures and judge frames
  with two `Time.renderedFrameCount` reads. The refresh_assets package-resolution detection本体 is
  scheduled for 1.0.x/1.1.
- **Three-surface (CLI/MCP/DSH) audit unification (NU-72/NU-82)** — the pre-1.0 surface audit found
  and fixed: MCP `get_object` gains `props` (serialized-field name filter — completes parity with
  CLI `--props` / DSH, wire model already had it); MCP + DSH `run_tests` gain `include_tool_tests`
  (CLI already had it); the stale `click_ui` `real` description (claimed "not-implemented" — the
  injected-backend quick-click path has been real since the P2 batch) corrected. DSH fixes:
  `run_usl` `timeout_sec` was silently dropped by the client `payload()` stripper and never reached
  Unity (it is a genuine wire parameter there, default 60 — now exempted from the stripper);
  `get_logs` `level` described as "minimum" is actually an exact single value; execute_*
  `timeout_sec` "default 60" reworded (wire default 30 / plugin transport 60); `run_tests` gains
  `force`; tool names unified with CLI/MCP (`unity_use_scan_tests` / `unity_use_fill_input_field`);
  `scan` description states the local-pipes-only boundary. SKILL.md quick reference gains the
  missing `fill_input_field` row. Baselines re-shot — `mcp-schema-baseline.json` carries the two
  new params, `--check` green.
- **CLI commands renamed for CLI↔MCP parity + both surfaces frozen as 1.0 contracts (NU-72/NU-82 audit)** —
  `scan_test` → `scan_tests`, `fill_inputfield` → `fill_input_field`, `usl` → `run_usl` (aligns with
  the MCP tool names; the `usl` command already submitted wire command `run_usl` — verb-level rename
  only). No legacy aliases kept (no external users pre-release). Wire command names and log markers
  (`scan_test finished` etc.) are unchanged — protocol-internal, not user-facing. The two surfaces
  are now drift-gated: CLI `tools/cli-help-baseline.json` (help --json manifest) +
  `tools/CliHelpManifestTests.cs` (paren… reflection-based semantic diff); MCP
  `tools/mcp-schema-baseline.json` + snapshot `--check` mode + new CI `mcp-schema` drift-gate job.
  Aliases are equally committed as part of the contract.
- **`publish.ps1 -Platform all` builds the four platforms in parallel** — each platform pipeline runs
  as an isolated child `pwsh` process with a private `--artifacts-path` build tree, so the concurrent
  `dotnet publish` invocations never share the RID-specific `obj/project.assets.json` or the
  `UnityUseCore` bin (the in-tree restore/clean ritual races when run concurrently). `Publish/SHA256SUMS`
  is written in canonical platform order after all platform processes finish (per-worker appends would
  race). The per-platform pipeline moves to `tools/publish-platform.ps1`; single-platform publishes keep
  the identical in-process flow. Measured warm-cache on the dev machine: `-Platform all` 64s → 19s, with
  byte-identical payloads across independent runs except per-run-rebuilt VSIX zip timestamps and
  single-file/pdb identity tokens (deterministic per build-tree layout)
- **`PropUtils` / `DebugUtils` / `TmpUtils` / `BackgroundRunManager` are now `internal` — UCMD-only by
  design (breaking for user C# code only)** — these script-facing utils remain fully usable from UCMD
  (implicit type aliases and fully-qualified names resolve via reflection, which is visibility-
  independent), but user assemblies can no longer call them from C#, preventing accidental host-code
  dependencies on the package's script surface. Documented usage is unaffected (script_ref builtin
  aliases; the SKILL `execute_code 'UnityUse.Editor.BackgroundRunManager.SetEnabled(true)'` form), and
  the script channel is now contract-locked by `ScriptAliasVisibilityTests` (alias ×3 + fully-qualified
  ×1, read-only probes) instead of resting on reflection implementation details. `ScriptRunner` stays
  public — it is the documented host C# API (addon.md).

- **Package-internal types tightened to `internal` (breaking for user C# code only)** — UnityUsePackage
  Runtime/Editor types with no documented user/script/addon contract are no longer visible from user
  assemblies: command handlers, Editor windows/menus, USL machinery (driver/scheduler/commands), executor
  internals, and internal DTO models — 194 top-level declarations across 107 files (including the
  UCMD-only pass below). One member-level demotion: `UnityUseRuntimeServer.RegisterCommands`
  (protected virtual, no overriders, undocumented) became `internal virtual` — subclassors overriding
  it in C# are affected. The script-facing
  surface is unchanged (UCMD type resolution and member invocation are visibility-independent):
  `ScriptRunner`, the UcmdBehaviour component
  family (+ inspectors), `UnityUseRuntimeServer`, the addon-referenced fixtures
  (UIDragDrop/UIHoverLog/UslPlaygroundApp), the no-IVT `UnityUse.Usl.Injection` contract
  (`IUslBackend` + recorder family), and signature-locked types (AST core, `ExecutorBase`/
  `ExecutionContext`/`ScriptResult` chain, `ScriptParameterHelper`/`LifecycleExecutor`) all remain
  `public`. New package types should start `internal` and justify any `public`.

- **DEBUG/INFO logs go to the log file only — stderr now carries errors exclusively (CLI, MCP
  Server)** — with UNITYUSE_DEBUG=1 set, every command dumped ~10 lines of successful connection
  tracing (pipe enumeration, ping, wire traffic) to stderr; a benchmark transcript measured 346
  noise lines per run, drowning the very channel agents watch for real errors (the "main loop not
  pumping" lifeline looks identical to "Found pipe" chatter). Debug and Info now write only to the
  UNITYUSE_LOG_FILE stream (tail -f for a live view); Error keeps stderr. Help text and the shared
  logging contract note updated to match.

- **`findType` now returns the `System.Type` itself instead of a FullName string (breaking)** —
  its primary use case (feeding `Type`-parameter overloads like `GetComponent(t)` /
  `AddComponent(t)`) was incomposable with a string return; the ATP run3e benchmark caught
  agents working around it. Not-found still returns null; `"" + t` yields the full name.
  Relationship with `getType` settled: `getType` is the PRIMARY lookup (sandbox-consistent
  `ResolveType` honoring usings, cross-assembly fallback), `findType` is the loose
  cross-assembly domain diagnostic (sibling of `canResolveType`) — both now return
  `System.Type`, so picking the wrong name costs nothing.

- **Background guidance now matches actual Editor scheduling** — documentation plus Control Panel,
  pair, refresh, run_tests, connection, and watchdog diagnostics no longer claim that No Throttling
  disables unfocused EditMode throttling or that explicit compilation/domain reload universally
  waits for focus. The corrected guidance distinguishes update-driven command progress, Play
  `runInBackground`, automatic file discovery, modal/main-thread stalls, and assembly-reload locks;
  macOS screenshot wording no longer assumes every background window stops rendering.
- **Legacy async markers are detail channels now** — `run_tests finished`, `scan_test finished`,
  `usl finished`, and screenshot markers remain compatible and carry `task_id`, but identity,
  waiting, and terminal truth move to the unique `task completed id=<task_id>` marker plus
  `status(task_id)`. MCP and DSH `wait` implementations now poll the submitted task_id (no more
  accepting a later run's global USL terminal state or an unrelated manual play-mode toggle).
- **Runtime Player screenshots are truly asynchronous** — ScreenCapture submissions now return
  `task_id/status/completion_marker`, delete/replace the target file up front, serialize captures
  on the same output path, and complete only when a fresh non-empty file lands (or capture/10s
  timeout fails). Default screenshot filenames include milliseconds.
- **refresh_assets verdict phases are explicit** — the stub's `script_compile` is now documented
  and worded as a pre-refresh snapshot of assets already known to the compilation pipeline;
  unimported additions/deletions are no longer covered by an over-broad "already compiled"
  promise, and the final Task result is the truth surface. The no-op pointer moved from counting
  immediate pre-state responses to counting only actual `no_compile + post up_to_date` completions.
- **Log prefixes unified to `[UnityUse]`** (breaking for consumers filtering
  `[UnityMCP]` or `[UnityUseCore]` in log content): the stale mcp-unity-era
  prefixes survived in NamedPipeServer, UnityUsePackage's lifecycle logs, the
  TCP transport variant (now `[UnityUse-TCP]`, transport facet kept), and the
  shared Logger used by CLI/MCP-server debug traces. Product brand is now the
  only log-brand; source components remain identifiable via message content.
- **`status` is now dual-platform** — registered on Runtime Players with a
  platform-appropriate section set: identity (`player` key, Runtime ping) + device/platform
  (platform / device_model / device_name / operating_system / screen_resolution) + liveness
  (uptime_seconds — restart detection; is_focused — mobile backgrounding suspends the player
  for real) + persistent_data_path + usl. No compile section (Players don't compile — absent
  section is correct behavior, not degradation). The CLI renderer branches on the identity
  key ("player" vs "editor"). Editor behavior unchanged. Zero breaking change on the
  Player surface (status didn't exist there before).
- **failure-dump hints now fork on shell-shred signature (D14 minimal cut, consumer
  postmortem 2026-10-30)**: when a failed --code dump has an odd double-quote count
  (the clearest transport-shredding signature), the CODE_DUMPED_TO_FILE hint stops
  advising "edit the dump and re-run" — that path is a dead end for shredded input
  (the dump holds wreckage; resending via --code shreds again) — and instead ranks
  transport switches (--code-b64 / execute_stdin / script file). The advice is a
  recommendation, not an enforcement; known false positives (a legal '\"' char
  literal, a quote inside a comment) carry a built-in escape clause ("READ the
  dump — if your code arrived intact, edit it as usual"). Both dump paths now
  state their retention semantics explicitly (inline: fixed name, each failure
  overwrites; execute_script failure copy ERROR_<name>.ucmd: per-script name,
  same-script overwrites), and the execute_script copy — previously only a
  Debug.Log — now carries an llm_hint (SCRIPT_COPIED_TO_TEMP) pointing at the
  untouched original as the primary edit target.
- **refresh_assets stall watchdog (D18 minimal cut, review-approved freeze
  exception)**: when a refresh-requested compilation goes ≥120s without being
  picked up by the pipeline AND any assembly's sources are newer than its
  compiled dll, an error-level `refresh_assets DEGRADED` marker now fires
  (repeating every 60s while it persists): "'no compile errors' is EMPTY, not
  clean — the editor may be stalled (heavy import / focus throttling)". The
  conjunctive predicate is the exact signature of the 2026-10-30 production
  incident (30-min blind loop where refresh kept succeeding vacuously); each
  branch excludes a benign case on its own (no-op refresh = unanswered request
  but fresh dlls; slow legit import = isUpdating marks the request as picked
  up). Additive failure-path logging only — the happy path's domain reload
  wipes the update tick, so the watchdog only lives on the stall path it
  guards. The full truth surface (refresh finished marker with compiled=[...])
  remains the 1.1.0 compile-truth project's opening item.
- **D9-R1 follow-up (consumer-acceptance findings R1a/R1b, same day)**: `--force` now
  bypasses BOTH fake-green guards (it previously only reached the dll-freshness check,
  leaving the compile-error-ledger refusal force-proof — an inconsistent escape hatch),
  the ledger refusal message offers --force, and the CLI help documents the flag.
  The ledger deadlock edge is closed: entries now record the first error's source
  file (CompilerMessage.file) and PruneStale drops entries whose referenced file no
  longer exists on disk — previously, deleting the broken file without any other
  content change left Bee with nothing to recompile (content-hash driven: no
  recompile → no success event → the entry never pruned → run_tests refused
  FOREVER, and with R1a the agent had no escape). Live-verified: --force runs;
  delete-file-without-recompile auto-unlocks at the next query.
- **D9-R1 hotfix: fake-green defenses rebuilt on a dll-freshness invariant + persistent
  ledger (review finding: the 45d5b7d defenses had two blind spots — editor restart
  clears SessionState leaving a stale dll to run old tests as green-with-numbers, and
  background editors defer compilation so broken sources never reach the ledger)**:
  run_tests now refuses to start when any in-scope assembly's compiled dll is older
  than its source files ("Test run NOT started: compiled dll is older than source
  files for: X — the runner would load the STALE dll and report old tests as green"),
  with `--force` as the informed escape (CLI + MCP `force` param); the compile-error
  ledger moved from SessionState to `Library/UnityUse.compile-errors.json`
  (survives editor restarts, pruned on successful compile, lazy-prunes assemblies
  that no longer exist). Live-verified in all three states (refuse / --force runs /
  restored runs); the refusal fired truthfully three times during acceptance.
- **`await_log` — blocking marker wait (D13; the review-blessed freeze exception)**:
  `await_log --filter REGEX [--since TS] [--level/--exclude] [--timeout=SEC 1-600]`.
  A separate verb by design (it awaits EXTERNAL events, unlike play_mode --wait
  which awaits its own effect; unconditional exit contract: 0=matched with lines,
  5=timeout retryable). Two intents: pass the async stub's timestamp via --since
  (race-free anchor — fast ops finish within one agent reasoning turn, so the marker
  may predate the await call); without --since it waits for the NEXT occurrence
  (floor = newest existing match; stale markers from earlier runs never false-hit).
  Client-side polling of the existing get_logs wire command — zero Unity-side
  changes. SKILL's async-contract section now leads with await_log.
- **get_object --props: dotted-path misses are now annotated (D17b-minimal)**: an
  unmatched `a.b`-style prop reports "dotted paths are not supported — request the
  TOP-LEVEL field..." instead of a bare missing entry that read as "field doesn't
  exist". (Full dotted-path support deferred to 1.1.0.)
- **fake-green test runs are now impossible (D9, BioMed evaluation 2026-10-30)**:
  a compile-error ledger (`CompileErrorLedger`, fed by
  `assemblyCompilationFinished`, SessionState-backed across domain reloads)
  records failing assemblies; run_tests with a targeted --assembly that failed
  to compile now fails loudly ("Test run NOT started: target assembly failed
  to compile (N errors, first: ...)") instead of returning a `total:0` fake
  green; every `total:0` result additionally carries a `warning` ("0 tests
  matched — NOT a green run..."); scan_test results gain a `compile_errors[]`
  section listing assemblies the runner silently hides. Verified live against
  an intentionally broken test asmdef — the reporter's exact scenario (note:
  the console-silence half of D9 was already fixed by the 1000→4000 ring
  buffer; compile errors DO reach the console now).
- **capture_screenshot gains --timeout=SEC** (D17a; parity with execute_*
  --timeout — background editors' off-screen fallback can exceed the default
  15s) and the get_logs help states --level is a single value with no
  OR-combination (D17c). SKILL guidance: the new/changed-asmdef double-refresh
  ritual + dll-presence check, "UI interaction changes need at least one REAL
  click path" as a verification row, and Top Gotcha #10 (shell-shredded
  --code — reach for --code-b64 / execute_stdin first).
- **release artifacts now ship companion .pdb symbols + SHA256SUMS** (auditability):
  the publish pipeline stops stripping symbols (`DebugType=portable` +
  `ContinuousIntegrationBuild=true`, so embedded source paths are normalized —
  no build-machine paths leak) and records per-archive SHA-256 into
  `Publish/SHA256SUMS`. Measured cost across all four RIDs: executables
  byte-identical, ~155 KB of pdbs per platform (~80 KB compressed). Auditors get
  line-accurate decompilation against the public source (the artifacts are IL —
  decompilable regardless); a pdb kept next to the exe also adds file/line info
  to runtime stack traces, and deleting it does not affect function. README
  gains a "发布物校验与可审计性" section. Also fixed: tar.gz creation on
  Windows-from-Git-Bash hosts silently failed (MSYS tar resolved "C:" as a
  remote host) — System32 bsdtar is now preferred and tar exit codes are
  checked, so a failed archive fails the publish.
- **dsh-plugin synced with the CLI's recent contract changes**: `UnityUseError`
  now carries CLI-parity `exitCode`/`retryable` (type-derived, mirroring
  UnityUseCore's ExitCodeMap — locked in envelope.test.ts); the
  `unity_use_execute_script`/`unity_use_execute_code` tools gain a
  `timeout_sec` param (integer 1-3600, client-side wait — same semantics as
  CLI `--timeout`, including the editor-blocks caveat and the async-sink
  guidance on validation failures); the get_logs tool description catches up
  with the 4000-entry ring buffer and the newest-first order. The
  register-smoke's pipe-name assertion now accepts the hash-suffixed form
  from path-based pairing (c1bc87b) — a live biomed editor exposed the stale
  fixture (the only true desync found in the audit).
- **get_logs entries are now returned newest-first** (Editor + Runtime Player,
  flipped together so the order does not depend on the connection type).
  Rationale: the newest entries are the most valuable, and consumer-side
  truncation (agent context windows, terminal scrollback) cuts the tail — the
  old ascending order put the newest entries in the most at-risk position.
  Selection semantics unchanged (still the newest N matches); every entry
  carries a timestamp, and `--json` consumers can restore ascending order with
  `jq '.result.logs |= reverse'`. Breaking for scripts that assumed ascending
  order (e.g. reading logs[-1] as the newest entry).
- **script-failure progress disclosure completed (BioMed evaluation D4)**: every
  failed script now carries a `LAST_CREATED_OBJECTS` llm_hint naming the most recent
  GameObject/component/ScriptableObject creations (previously only the
  object-limit-exceeded error had this — non-GameObject creations were invisible in
  any other failure); the CLI text mode adds an "Objects (created/modified before
  the failure)" section alongside the existing Output section (JSON mode already
  carried `data.objects`). Rationale: failures do not roll back — the agent must see
  where progress stopped to clean up (a later SaveAssets can absorb orphan
  ScriptableObjects into assets; now also script_ref overview pitfall #4).
- **log ring buffer 1000 → 4000 entries** (Editor + Runtime Player + reload tail):
  run_tests framework output could flush 1000 entries in a single run, pushing
  diagnostics out before they were read (BioMed evaluation observation).
- **`pair` background-run hint now points at the durable switch** —
  `execute_code 'UnityUse.Editor.BackgroundRunManager.SetEnabled(true);'` instead of
  raw `Application.runInBackground` (which is reset on entering Play mode and does
  not stop focus throttling; BioMed evaluation D3).
- **typed exit codes: the CLI process exit code is now a pure function of
  `error.type`** (unity=1, cli=2, connection=3, protocol=4, timeout=5;
  130=Ctrl+C/SIGINT, 143=SIGTERM Unix-only), so shell/CI wrappers can branch
  without parsing output. Behavior change for scripts asserting `== 1` on
  failures — test nonzero instead; "failure implies nonzero" is unchanged.
  `help` (text and `--json`) embeds the full table with a Retry column;
  `--json` failure envelopes carry `error.exit_code` and `error.retryable`.
  Mapping locked by `tools/ExitCodeMappingTests.cs` (runs in CI).
- **five silent exit-0 holes closed** (all previously printed the error to
  stdout AND exited 0): unknown command, invalid arguments, interpreter-level
  crash, `run` with a missing batch file, and `script_ref`/`usl_ref` unknown
  section — all now cli=2 with the error on stderr.
- **11 mistyped error classifications fixed + pairing ambiguity unified**:
  Unity-side failures that defaulted to type `cli` (text-mode outer
  success:false funnel, get_object/capture_screenshot/profile_analyze/
  scan_test+run_tests result errors) are now `unity`; `pair` connection and
  no-match failures are `connection`; list_addons response-shape failures are
  `protocol`; the two ExecuteWithConnectionAsync catch-alls agree
  (`connection`); pairing ambiguity is `connection`=3 on both the explicit
  `pair` path (was `cli`) and the auto-pair path. Same failure now gets the
  same type in text and `--json` modes.
- **`run_usl --wait` no longer exits 0 on non-completion**: 120s wait timeout
  now exits 5 (type `timeout`, was a silent stdout note + exit 0), and a final
  status of failed/aborted exits 1 with a proper stderr envelope (failed
  previously set the exit code without an error envelope; aborted exited 0).

- **scan stops listing pipe names in text output; project_path is the instance
  identifier** (`pair` still accepts full pipe names for old saved configs).
  CLI `scan` text output drops the `[pipe_name]` bracket unless `--verbose`;
  `scan --json` always carries the machine-addressable `pipe` field (renamed
  from `name`) for scripted consumers; MCP `scan` gains `include_pipe_name=true`
  (default omits) and its responses now omit null fields (`host`/`port` on
  local editors no longer serialize as null). Motivation: the pipe name is a
  path-derived hash — an implementation detail agents would copy into scripts
  and lose on the next rename; project_path is the stable handle the self-heal
  mechanism already keys on. Docs/SKILL examples updated to path form; the
  `pair` help demotes the pipe-name form to legacy
- **embedded doc content (script_ref / usl_ref / workflow) is now English**:
  the docs ride the same channels as error messages (MCP tool results, CLI
  stdout, dsh passthrough) and were the last CJK-heavy payload — on
  non-UTF-8 terminals (Windows console codepages) they were a mojibake
  risk. Section keys, file names, facts, table dimensions and cross-links
  unchanged; full-width punctuation normalized to ASCII; same rationale as
  the earlier Englishing of special-case error texts. Verified per-file:
  line/fence/table/link counts identical to the Chinese originals, zero
  CJK remaining, EmbeddedDocsCatalogTests green
- **Editor/Player pipe names carry a path-hash suffix (BREAKING for anyone
  keying on the bare name)**: `unity_use_<basename>` →
  `unity_use_<basename>_<8hex>` where the hash derives deterministically
  from the project's full path. Same-name projects open side by side no
  longer fight over the single-instance pipe (the second editor used to
  loop on "All pipe instances are busy"), and the name is stable across
  domain reloads, restarts and claim order. Runtime Players: the local
  Mono pipe gets the same suffix (from the build output path; explicit
  `_pipeNameOverride` is used verbatim); the UDP beacon name stays the
  readable `unity_use_runtime_<product>` (display/filter metadata only —
  clients connect via host:port). Old saved configs migrate via the
  self-heal above; the legacy bare-name form is still accepted by
  `pair`/DSH `project` and resolved through a scan
- **auto-pair policy tightened (BREAKING for scripts relying on exit 0)**:
  a bare `pair` with multiple live instances now exits 1 in text mode too
  (it always did in `--json`), listing every instance with its project
  path; the per-command auto-connect follows the same rule and only
  picks by cwd containment as described under Added. Explicit-target
  TCP pairing now stores host/port properly (a directly-paired
  `host:port` previously serialized without them, breaking `IsTcp`)
- dsh-plugin `project` argument resolves through a live pipe scan
  (hash-stripped basename match) instead of constructing
  `unity_use_<project>`; zero or multiple matches produce a structured
  error listing the live pipes; a full pipe name is still accepted
  verbatim
- new `tools/ConnectionLogicTests.cs` (file-based console test, runs in
  the CI build job) pins the naming/sanitization/path-containment/
  pair-resolution/self-heal decision tables (69 checks); the embedded
  docs catalog test now also runs in the CI build job

- **pairing-token authentication for remote Players (TCP), and the remote surface fails
  closed in Release builds (BREAKING for newly placed components)**. Design (agreed
  2026-10-27): no extra enable switch — placing UnityUseRuntimeServer is the intent;
  the token carries the fail-closed responsibility. The component stores only
  pairingHash = sha256(token) (a custom Inspector hashes plaintext on Set and offers a
  32-byte generator; plaintext never lands in serialized data). A protected server
  answers unauthenticated commands with AUTH_REQUIRED plus a per-connection one-time
  nonce; clients answer an auth command with proof = sha256(pairingHashHex + nonceHex)
  (challenge-response: plaintext never goes on the wire; 3 failed proofs disconnect).
  Hard rule: a Release build (!UNITY_EDITOR && !DEVELOPMENT_BUILD) with an empty token
  refuses to start TCP at all — shipped binaries must not carry an unauthenticated
  command surface; local named pipe still runs. Development builds may run tokenless
  (with an UNAUTHENTICATED warning). Local pipes are always exempt (OS same-user
  isolation). Clients: pair <host>:<port> --token <t> (CLI), token param (MCP); the
  plaintext token lives only in .unityuse/connection; auto-connect reads it from there.
  Tokenless servers keep the wire protocol byte-identical — old clients and old
  connection files are unaffected; pairing a protected Player without a token yields an
  explicit AUTH_REQUIRED error with the re-pair command. Also breaking:
  UnityUseRuntimeServer's _tcpPort now defaults to 0 (TCP off) for NEWLY placed
  components — explicit opt-in for any network listener (aligned with the LAN-discovery
  philosophy) and it stops packaged Players from triggering the Windows firewall prompt
  on launch; existing components keep their serialized port. Docs: RuntimePlayer.md
  setup rewritten, ARCHITECTURE.md auth section, CLI pair --token help. Tests:
  TcpTransportServerAuthTests (challenge-response round-trip, three-strikes disconnect,
  tokenless protocol unchanged, formula locked to cross-implementation vectors).
  Writing these tests exposed a latent bug in the remote TCP read loop that had never
  been integration-tested: NetworkStream.ReadAsync with a real CancellationToken never
  surfaced arriving data under Unity Mono (first read hung forever) — the loop now
  reads without the token (cancellation via stream disposal in Stop, as before)
- tools now announce the full path when they auto-create the `.unityuse` config dir:
  the dir follows the process CWD, so a drifted agent shell silently stranded the
  connection config somewhere it would never be read again. When SaveConnection
  creates the directory it returns a note carrying the absolute path plus "keep it
  out of version control (add .unityuse/ to .gitignore)"; surfaces as a printed line
  in CLI text mode (stdout), a stderr line in --json mode (stdout stays a single
  parseable document), the new `connection_dir_note` field in the MCP pair response,
  and an MCP server log line for auto-pairing inside other tools. No note when the
  dir already existed. Verified live: pair from a throwaway CWD shows the note with
  that exact path in both modes; second run is silent
- **BREAKING: `var` now binds its initializer's runtime type — assignments go
  through the same implicit-conversion check as explicitly typed variables**
  (language semantic change by design decision, not a bug fix). Previously
  `var` was a fully unconstrained dynamic slot: `var x = 5; x = "hello"`
  silently rebound x to String, drifting types and pushing errors far from
  their cause — directly contradicting the project's "behaves like Unity C#"
  contract while explicit annotations were already strict (two mental models,
  one syntax family; LLMs pattern-matching on C# hit the gap by design).
  New rules: (1) `var x = <expr>` with non-null result binds the runtime
  type; subsequent assignments (including globals assigned from inside
  functions, compound assignments, and foreach loop bodies) run the same
  IsTypeCompatible check as explicit annotations, failing with a
  CS0029-style message worded for the binding source ("was bound to 'Int32'
  by its initializing value" vs the unchanged "declared with explicit
  type"); (2) `var x = null` stays UNCONSTRAINED — the only deliberate
  leniency (no runtime type to bind; C# won't even compile `var x = null`,
  CS0828) — so short-circuit/accumulator idioms that retype a variable
  remain available via null initialization; (3) `foreach (var item in ...)`
  rebinds per element each iteration (fresh scope per iteration — no
  cross-iteration leak; annotated foreach forms unchanged); (4) explicit
  annotations, function return/parameter annotations, and lambda parameters
  are untouched. Also fixed while here: the declared-type lookup is now
  slot-aware (function parameters and untyped slots no longer fall through
  to a same-name global's binding — assignments to a parameter shadowing a
  typed global were wrongly rejected before). Verification: three old
  "var allows type change" contract tests flipped to the new rejection
  contract, 16 new binding tests (int/float/double/string/GameObject/
  component/null/foreach/for/compound/lambda-token, global-from-function,
  parameter shadow), two short-circuit tests rewritten onto null-init
  (their scripts reused variables across types); headless 1334/0/12;
  corpus dump byte-identical (no grammar change)
- usl_ref coordinate wording tightened: "screen pixels" now explicitly
  says render-target pixels (Editor = Game view size, Player = game
  window resolution, Screen.width×height — not the physical monitor),
  preventing agents from emitting monitor-resolution coordinates that
  land outside a smaller Game view. overview.md's troubleshooting
  section also gains the un_hittable entry (viewport-clipped targets
  fail under injected with scroll guidance) that had only been in
  reference.md

- **usl_ref consolidated 8 → 3 sections: `verbs`/`targeting`/`timing`/`waits`/`errors`/`backends`
  retired into one `reference` section** (BREAKING for anything referencing those section names).
  At ~230 lines total the six topic fragments averaged 20 lines each and duplicated each other and
  the overview's verb quick table (`?`/`!` severity semantics lived in two files, verb rows in
  three); the merged `reference` carries the full grammar in Gherkin-reference style — new lexical
  preamble (one verb per line, `//` comments, mandatory duration units, quoting rules), then verb
  table / targeting / frame semantics / waits & timeouts / backends / error semantics with the
  duplicated rows dropped. `overview` and `examples` unchanged apart from the section index. The
  usl_ref MCP tool description now says USL (Unity Sequence Language) instead of UIS, drops the
  "the overview IS the full grammar" overclaim, and the `UslRefSection` enum / CLI `usl_ref`
  section list match the new set. Same pass corrects behavior facts against live-editor
  measurements: `!` explicitly fails in edit mode (raycast/occlusion unverifiable there —
  scripts needing `!` must run in Play), and bare-coordinate clicks cannot really land in edit
  mode on EITHER backend (dispatch fails them explicitly with guidance; injected reports
  completed but the input module only processes in Play — a silent no-op; verified by hover-log
  probe: dispatch reaches UIHoverLog, injected never does), so the old blanket "unavailable in
  edit mode" wording is replaced by the per-backend truth plus the prefer-paths advice, and the
  backends section now states the edit-vs-play backend semantics (dispatch = real delivery in
  edit mode; injected = Play-only for actual UI hits), plus the
  wait-until-log verb row now states polling excludes the driver's own step-echo lines
- **stale UIS naming swept from user-facing surfaces** (the 2026-10-21 rename missed these):
  `.uis` → `.usl` in USLRecorder.md / USL.md / Highlights.md (code has always written `.usl`),
  Highlights.md no longer advertises the removed trigger-rule entry points (Schedule family was
  retired 2026-10-21), workflow overview and the skill quick reference say USL
- **script_ref language reference restructured into a C# delta-pack: `basic`/`types`/`control`
  sections retired** (BREAKING for anything referencing those section names). UCMD's language
  is C#-compatible by design, so C#-redundant syntax chapters are gone — the served set is now
  `overview` (crash course + index) / `builtin` / `csharp_diff` / `safety` / `addon`, and the
  retired chapters' non-redundant facts moved home: `builtin` gains type-visibility & member-access
  rules (from `types`), the component-API type-argument forms (`GetComponent` family + `AddComponent`
  accept generic / bare-name / string / `typeof` arguments), the global bare-call fallback
  (`Destroy`/`Instantiate`/`FindObjectOfType`… resolve as `UnityEngine.Object` statics without a
  prefix), and the prefab-override note on serialized-field assignment; `csharp_diff` gains the
  rows that only lived in `basic`/`control` (`out`/`ref` unsupported, enum int/string coercion,
  switch per-section scope, SerializedObject-backed property assignment, lenient unknown escapes).
  Stale examples fixed along the way (`Find("/Path")` global builtin no longer exists; workflow doc
  section pointers updated). MCP `ScriptRefSection` enum and CLI `script_ref` section list updated
  to match
- **interpolated-string `}}` now decodes to a single `}` (BREAKING for scripts
  that relied on the old literal-`}}` output)** — C# parity: `$"{{{x}}}"` now
  yields `{<x>}` where it previously yielded `{<x>}}` (a documented UCMD
  divergence — `{{` escaped but `}}` did not). A lone `}` in interp text is
  still accepted as a literal (C# errors there — lenient extension kept), and
  odd counts decode pairwise then keep the remainder literal (`$"{x}}}}"` →
  `<x>}}`). Hole-adjacent `}}` is covered because ANTLR max-munch keeps it in
  the same INTERP_TEXT token the decoder runs on. Corpus baseline refreshed
  (3 cases: e03_interp_escapes, interp_format, interp_escapes);
  InterpFormat_EscapedBracesAroundHole expectation updated to the new output
- the remaining C# simple escapes now decode in plain strings, interpolated
  text and char literals alike: `\a` `\b` `\f` `\v` `\0` `\'` (previously the
  lenient path swallowed the backslash and emitted the letter, e.g. `"\a"` →
  `a`). Decoding is unified in one shared TryDecodeEscape helper used by all
  three literal forms, so their escape tables cannot drift apart
- `\x` variable-length hex escape, C# semantics: 1-4 hex digits taken
  greedily (`"\x1B"` → ESC, `"A\x1234B"` → U+1234 + `B`), yielding a single
  UTF-16 code unit. `\x` followed by no hex digit is not a valid escape and
  falls back to the lenient rule (`"\xG"` → `xG`). Unknown/invalid escapes
  keep the backslash-dropping lenient behavior everywhere (`"C:\Users\Public"`
  stays usable without error — the deliberate LLM-friendly divergence from
  C#'s CS1009)
- **llm_hints for C# contextual-keyword accidents (await / async / yield),
  LOCK_STATEMENT false-positive fixed**. await/async/yield are legal UCMD
  identifiers (they are contextual keywords in C# too — `var yield = 1;` is
  valid C#), but the accident shapes (`await Foo()`, `async void Foo()`,
  `yield return x`) always fail to parse; they now get parse-failure-path
  hints (AWAIT_SYNTAX / ASYNC_SYNTAX / YIELD_SYNTAX) with concrete rewrites:
  drop await + use the result directly / split waiting into multiple
  execute_script calls with agent-side polling (async also points at run_usl
  for orchestration); yield → collect into a List and return it. Meanwhile
  LOCK_STATEMENT's unconditional `\block\b` regex flagged VALID scripts
  (`door.lock = true` member writes, `var lock = 5` declarations — same
  misinformation class as the deleted SWITCH_STATEMENT/ARROW_FUNCTION);
  narrowed to statement shape `(?<!\.)\block\s*\(` — `lock (x) { ... }` still
  parses as call+block and dies at RUNTIME (the parse-failure path can't
  host its hint), which is why it stays in the static table. Identifier
  usages of all four words run hint-free; csharp_diff.md's "unsafe" row
  reworded to match ("被当作变量名" — the WORD is a legal identifier, the
  construct is unsupported)
- UnityMethodInvoker special-case error messages (SetActive / AddComponent /
  SendMessage) are now English, matching the rest of the executor's error
  surface — error text flows through terminals and log pipelines of any
  locale, where Chinese risks mojibake/unreadable output. No message
  semantics changed, only wording/language
- **LAN discovery now requires explicit opt-in on BOTH ends (BREAKING, experimental
  remote-Player feature)** — a discovery responder answers "which NovaUnityUse Players
  are on this LAN, at what IP:port, running what product" to anyone who probes, and an
  unauthenticated command surface should not be discoverable by default (same
  deny-by-default posture as SafetyChecker). Player side: new
  `UnityUseRuntimeServer._enableLanDiscovery` serialized field, default false — TCP
  listening and direct host:port pairing are unaffected, only probe responses are
  gated; already-placed components get the false default on upgrade and must re-check
  the toggle in the Inspector (v2 protocol already broke cross-version discovery the
  same day). Client side: `ScanPipes` semantics inverted (`localOnly` → `includeLan`,
  default local-pipes-only) — every default path (no-config auto-discovery, bare
  `scan`, bare `pair`) now enumerates local named pipes only and never touches the
  network; LAN probing is opt-in per call via CLI `scan --include-lan` /
  `pair --include-lan` (new ParseFlags plumbing in both commands) or MCP
  `scan(include_lan: true)` / `pair(include_lan: true)`. Docs updated (Tools.md,
  RuntimePlayer.md, ARCHITECTURE.md, SKILL command table); defaults locked by
  RuntimeServerDefaultsTests
- internal identifier sweep completed: every Uis* C# type renamed to
  Usl* (56 types), namespaces UnityUse.InputScript* → UnityUse.Usl*,
  directories Runtime|Editor/InputScript → Runtime|Editor/Usl, the
  Injection asmdef renamed (UnityUse.Usl.Injection), grammar files
  tools/antlr/UslLexer.g4 + UslParser.g4 with regenerated
  -package UnityUse.Usl.Antlr.Gen frontend, UisPlayground* fixtures
  renamed (scene, app component, sample paths). Zero historical "UIS/Uis"
  surface remains in code — only dated CHANGELOG/decision-log entries
  keep it. User-level persistent keys deliberately untouched (shortcut
  ID, EditorPrefs prefixes — bindings/settings survive)

- **trigger-rule builtins removed from UCMD (BREAKING)**: `Schedule(spec)` / `CancelRules(...)` /
  `ListRules()` are no longer script builtins, and the `EditorBuiltinHook` Runtime→Editor bridge is
  gone — orchestration is not a scripting-language job: UCMD scripts are synchronous single-shot
  computations (the same philosophy as the lambda lifecycle latch), while rules are persistent
  stateful scheduling. The engine core (`TriggerRuleManager`/`TriggerRuleActions`, self-ticking,
  31 manager-level tests) is retained untouched in the Editor assembly as the future substrate for
  a UIS timeline-orchestration design (undecided); until that lands there is NO external entry
  point (no tool, no builtin). Delayed/conditional flows are agent-side for now: multiple calls +
  `get_logs` completion-marker polling. No public release yet, zero observed usage — clean removal,
  no tombstone error.
- **switch non-final sections now require an explicit terminator (BREAKING)**: every switch section
  except the last must end with `break`/`return`/`throw`/`continue` (trailing bare block unwrapped
  one level) — a missing terminator is now a parse error with line/column and actionable guidance.
  Previously sections exited implicitly with no error, so C-style cascade code
  (`case 3: A(); case 2: B();`) silently did LESS than intended (later bodies never ran). The LAST
  section stays lenient (implicit exit — falling off the end is harmless; C# requires a break even
  there). Cascade intent should be written as explicit per-case calls. Same silent-lenient-to-strict
  lineage as the 2026-10 declaration-audit batch; switch shipped days ago, so the blast radius is
  minimal.
- **CoreTypeNames core short-name table removed (BREAKING)**: UCMD type
  resolution is now using-only. Default imports expanded to UnityEngine,
  UnityEditor (editor), System.Collections.Generic (bare List<T>/
  Dictionary<K,V> work without a using), and System (bare String/Convert/
  Action/Math resolve deterministically; UnityEngine stays first in order,
  so bare Object/Random still resolve to the UnityEngine side). Extension-
  method discovery now matches namespaces EXACTLY (C#: a using is not
  recursive; previously prefix-based, which would have leaked System.Linq
  extensions when System was default-imported — measured blast radius of
  the exactness: 71 Unity-internal extension classes in sub-namespaces,
  none agent-facing). C# keyword aliases (string/int/float/...) now map
  straight to fully qualified names. Also fixed en route: the
  int->Int32 keyword alias mapping was only applied inside the no-usings
  resolution pass (the usings loop built "System.int" and always missed) —
  previously papered over by the core table's Int32 entry, exposed by its
  removal, now mapped at the ResolveType entry point.
  Resolution order: alias -> fully qualified -> generic (arity auto) ->
  usings (defaults + explicit, insertion order) -> global-namespace types
  -> unique-suffix fallback (ambiguity errors list all candidates and now
  suggest a using directive). Motivation: the 211-entry table sat ABOVE
  usings (shadowed user types), had rotted (entries pointing at types that
  don't exist), and was opaque to agents. Behavior changes: bare Button/
  Slider/Toggle now error as ambiguous (UI vs UIElements) — add
  `using UnityEngine.UI;` to self-heal; bare `Math` now resolves to
  System.Math instead of UnityEngine.Mathf (Mathf remains bare-accessible);
  user global-namespace types now shadow using-imported names (C#-faithful;
  previously the core table won). Bundled addons/samples all use explicit
  usings and are unaffected (audited)
- typeof(T) is now a grammar rule (was a name-matched runtime special-case
  parsing as identifier+parens): the argument parses in type position —
  dotted (typeof(UnityEngine.GameObject)), generic (typeof(List<int>) —
  a pre-existing gap: generic arguments NEVER parsed, single level
  included, because parens content was an expression and the
  genericTypeRefOp predicate rejected ')'), nested generics, and array
  suffixes (typeof(int[])) all work. Unresolvable types get the standard
  resolution diagnostics (ambiguity candidates/asmdef note); non-type
  arguments (typeof(123)) are rejected at parse time. The BuiltinFunctions
  "typeof" string-matched case is removed. 'typeof' becomes a reserved
  word. Corpus: zero flips on existing cases (no corpus file used typeof)
  + 2 new edge cases
- do-while loop support: body-first semantics (at least one iteration,
  unlike while (false) which runs zero times); scope/limit/break/continue
  handling mirrors while (per-iteration body scope, break exits, continue
  returns to the condition check). Runs atomically in the step debugger
  (while has stepping frames; do-while's body-first first iteration does
  not fit the frame machine's condition-first checks). 'do' becomes a
  reserved word
- shift operators `<<`/`>>`: C# semantics — the left operand types and
  promotes the result (byte/short→int, int→int, long→long, ulong→ulong),
  the right operand uses only its low 5/6 bits (C# masking, `1 << -1` ==
  `1 << 31`), and right shift on int/long is arithmetic (sign-preserving).
  Lenient vs C#: enum operands participate via their underlying value and
  the result is an integer (not re-wrapped); float operands error like the
  other bitwise ops. Syntax is a parser-level two-token sequence (LESS LESS
  / GREATER GREATER) — deliberately no lexer '>>' token, which would break
  nested generic closes like List<List<int>>; the grammar change is
  provably non-invasive on the existing corpus (zero diff before new cases)
- switch statement support (classic form): case labels evaluate in order and
  compare with == semantics (non-constant case expressions allowed — the
  interpreter has no constant restriction, lenient vs C#), default fallback,
  fall-through absent — the end of a section is an implicit break (a missing
  break cannot silently chain sections; C# errors instead), break exits only
  the switch (a switch inside a loop keeps the loop running), continue/
  return propagate outward, per-section isolated scopes. goto case and C# 8
  switch expressions are out of scope. 'switch'/'case' become reserved words
  ('default' already was)
- interpolated-string text escapes now match plain strings (C# parity): `\n`
  / `\t` / `\r` / `\\` / `\"` inside `$"..."` decode to control characters /
  quote / backslash like C#. Previously only `\"` and `\u`/`\U` decoded while
  `\n` etc. stayed as a literal backslash-n pair — a high-frequency trap for
  LLM-written log interpolation like `$"line1\nline2"`. Unknown escapes keep
  the lenient backslash-dropping rule, now uniform across both string forms.
  Corpus baseline refreshed (2 cases: e28_unicode_escapes, interp_escapes)
- **try-catch now has real semantics (BREAKING for degraded-era scripts)**: catch
  clauses match in order and execute their handlers (parameterless matches all;
  typed matches as-is or via the wrapped exception's InnerException chain, so
  `catch (InvalidOperationException)` catches the inner reflection exception —
  the chain hit binds the inner exception), `catch (T ex)` binds the exception
  instance, `throw expr;` requires an Exception instance and throws it natively,
  bare `throw;` rethrows inside a catch. Control-flow signals (return/break/
  continue) pass through try via an exception filter — a bare catch cannot
  swallow them. Observability guard: every caught exception logs `exception
  caught` to the console (get_logs) and emits an EXCEPTION_CAUGHT runtime hint —
  silent error swallowing stays visible to pollers. Previously (2026-08~2026-10)
  catch clauses and throw were parsed-and-dropped: recovery code never ran,
  which was strictly more dangerous than real catching. SteppableExecutor keeps
  the whole try-catch block atomic. Corpus baseline refreshed (11 try/throw
  cases: CatchClauses/ThrowStatement now in the AST, degradation notes gone)
- all LlmHintChecker hint texts (message + suggestion) are now English — the
  audience is LLM agents and the rest of the llm_hints corpus (executor error
  paths) is already English; includes the runtime HINT-GAMEOBJECT_FIND
  (Find-miss) hint in BuiltinFunctions; codes unchanged; code comments stay
  Chinese per codebase convention
- **System.* namespaces now require explicit using (BREAKING)**: default
  imports are only UnityEngine (+ UnityEditor under the Editor) — exactly real
  Unity C#, which has no implicit usings. System.Linq was previously
  default-imported (a UCMD-only greenhouse; LLMs trained on real Unity code
  write `using System.Linq;` naturally), and System.IO was deliberately NOT
  added after review — a default import would shadow user-project `Path`/
  `File` class names (pathfinding systems commonly define `Path`), breaking
  scripts that resolve those today via the unique-suffix fallback. Two safety
  nets convert the friction into one-round learning: a LINQ_MISSING_USING
  llm_hint fires when the source calls LINQ extension methods without the
  using, and the method-not-found error on an IEnumerable target directly
  prescribes `using System.Linq;`. Bare `File`/`Directory`/`Path` stay
  ambiguous short names, but the ambiguity error now notes that
  System.IO.File/Directory/Path are available fully qualified (read-only
  whitelist + project-root sandbox). Also fixed a latent cache defect the
  change exposed: the extension-method cache key ignored the using set, so a
  method resolved under one script's usings leaked to scripts without them
  (`.First()` kept "ghost working" after the import removal); the usings
  fingerprint is now part of the key
- MCP tool parameters are now snake_case, matching tool names, docs, and the
  wire layer (evaluation P0): the SDK's default camelCase binding silently
  dropped every snake_case argument — get_object rejected ALL addressing forms
  ("scene_path, instance_id, or asset_path is required" while CLI/DSH worked),
  and scan_tests/run_tests filters were ignored (edit-mode-wide runs, no
  error). Tool method parameters across all six tool files are physically
  renamed (scenePath → scene_path etc.; 30 params); verified end-to-end via
  MCP handshake (schema) + tools/call (binding reaches the Unity connection
  layer instead of the local guard)
- enum property direct assignment now actually applies (evaluation P1 silent
  failure): `light.type = LightType.X` went through SerializedObject's
  enumValueIndex — the INDEX into enumNames — with the enum's raw VALUE. For
  enums with aliased members (LightType: Rectangle=3/[Obsolete] Area=3) the
  index table is not the identity, so the write landed on the wrong member or
  no-op'd, returned success, and read back as a bare index int. Writes now use
  intValue (raw value — the channel the evaluation's manual workaround used);
  reads return the boxed enum (property.boxedValue), so `l.type` compares
  equal to LightType.X
- HINT-GAMEOBJECT_FIND attaches only when a Find actually missed (evaluation:
  constant false positive on every execute_code response): the static
  source-prescan fired whenever the script CONTAINED GameObject.Find( —
  hits included. The hint now appends at runtime when GameObject.Find returns
  null (new ExecutionContext.RuntimeHints channel merged into result
  llm_hints), carrying the actually-searched name; hit scripts and Find-free
  scripts get no hint
- Shader.name (and hideFlags) read via reflection instead of the
  SerializedObject channel (evaluation P2, all three faces): the m_-prefix
  mapping hijacked `name` to the serialized m_Name field, which is EMPTY for
  asset-type objects (Shader/Mesh); native UnityEngine.Object members now
  bypass serialization and read the real native property
- object-creation-limit rejections now name the last 3 creations ("Last 3
  created objects: …", oldest→newest) — the scene-side fingerprint of where the
  creation flood stopped (same names = runaway loop tell). The ring covers
  EVERY kind of creation the limit counts, not just GameObjects: components
  added via AddComponent appear as "BoxCollider on Host (id=…)" and other
  Object-derived `new` instances as "TypeName (new instance, id=…)" — a pure
  component flood previously produced no last-created info at all, misleading
  agents toward a nonexistent GameObject flood. The list is kept in a 3-slot
  ring buffer independent of the 200-entry objects cap (beyond 200 the result
  list drops later entries, so "last N" could not come from it). The two
  AddComponent limit sites also upgrade from the bare "Object creation limit
  exceeded" to the shared rich message (limit/count/two remedies), matching
  EvaluateNewObject
- get_object derived info no longer masquerades as fields (BREAKING for --json
  consumers of the old keys): `rotation_euler` is gone as a standalone property
  entry — the euler angles (LOCAL, Inspector semantics; world is one UCMD line
  `transform.rotation.eulerAngles`) now ride as a note on the field they derive
  from (`property_entries[].note = "euler: (x, y, z)"`), rendered in text output
  as a `── euler:` line adjacent to `m_LocalRotation` (previously it trailed the
  whole field list). `layout_source` moved to a component-level note
  (`componentDetails[].note`) instead of a property entry. Rationale: fake field
  keys were unguessable (agents tried Unity names — eulerAngles never matched)
  and misleading (looked settable). `--props` stays strict as-is (serialized
  names, `m_` prefix stripped; no aliases) — requesting `rotation_euler` now
  honestly lands in `missing`; requesting `m_LocalRotation` carries the euler
  note along. Runtime note: native Transform exposes no managed fields to the
  reflection walk, so the runtime printer emits the m_LocalRotation line + note
  pair itself (previously rotation_euler was the ONLY text a runtime Transform
  produced). Editor and Runtime share the model; CLI renders the component note
- get_object screen geometry is now actually visible and complete. The fields were
  computed and present under --json but the plain-text output rendered none of them
  (agents treated the capability as nonexistent and burned screenshot-inspect-adjust
  loops); text output now ends with a `Screen: pos=… rect=[x,y,w,h] view=WxH
  [camera=…]` line plus a separate `Screen note:` line (edit-mode caveat, aggregation
  truncation, partial-behind-camera), omitted entirely when nothing was computed.
  3D objects now also carry screen_rect (the 8-corner projected bounds rect was
  computed inside TryGetWorldScreenPos and discarded — same [x,y,w,h] bottom-left
  pixel semantics as UI; partial-behind-camera still degrades to center+note).
  Hierarchy group nodes without their own Collider/Renderer aggregate descendant
  renderer bounds into the same projection (framing a whole group is the typical
  target), capped at 500 renderers with a note when truncated; groups with no
  renderer descendants still skip silently. Docs (UISLanguage §positioning, SKILL.md
  command table) updated to the accurate semantics
- the GAMEOBJECT_FIND_INACTIVE llm_hint is rewritten as HINT-GAMEOBJECT_FIND: one
  merged diagnosis for both Find misses ("not found: does not exist or is inactive")
  instead of asserting inactivity for non-existent names, and the actually searched
  name is interpolated from the literal argument (generic wording for non-literal
  args). The two suggested remedies are only verified-working forms — find_objects
  (includes inactive) and `Object.FindObjectsOfType<GameObject>(true)` name-filtered
  plus `transform.Find` for a known active parent; the non-existent
  `GameObject.Find(name, true)` two-argument overload is deliberately never
  suggested (BioMed-verified: only Find(String) exists). Trigger condition
  unchanged (source-pattern based); no dedup/state added — noise stays bounded by
  the two-line wording. Docs (Highlights/KnownGotchas) and both Publish reference
  copies updated
- run_tests default scope: a bare `run_tests` (no filters) now runs project-side tests
  only — the tool package's own test assemblies are excluded (their failures in host
  projects were false alarms for the evaluated agent: 8 of 333 failed in BioMed, all
  tool-side, all environment-sensitive). The completion marker carries
  `note: "tool package tests excluded (N assemblies) — pass --include-tool-tests to
  include"`; `--include-tool-tests` restores the full run; explicit
  `--assembly`/`--fixture`/`--test`/`--category` is never filtered. Tool-root
  detection follows the host project's junction name (not hardcoded). Those 8 tool
  test failures are also fixed for full runs: the six execute_code audit-line
  assertions expected a format that never matched the implementation from birth
  (`execute_code N chars:` vs the actual `execute_code (N chars):` — the headless
  reflective runner skips LogAssert, so only the real Test Runner exposed it); the
  asmdef validator import test no longer puts two asmdefs in one folder (Unity's
  "contains multiple asmdef files" error was unregistered); the injected-backend
  click test now self-skips (Assert.Ignore) when the host project lacks the Input
  System package. Verified in BioMed: bare 3/3 + note; full run 334 total,
  0 failed, 6 skipped (was 320/8/5)
- occluded / raycast-unreachable targets under the dispatch backend (shortcut semantics,
  kept by design) now carry an explicit divergence advisory: the validator warning and
  the failures[] entry state that a real user's input would NOT reach the target and
  manual behavior may differ, and the completion marker appends `warnings=N` whenever
  tolerated warnings exist — marker-only pollers no longer miss them. Physical fidelity
  remains opt-in via `!` or the injected backend; hidden (inactive) targets still fail
  outright on both backends
- execute_script's "outside the Unity project directory" rejection now names the
  connected project and its root (plus the re-pair remedy). With multiple editors open,
  agents previously had no way to tell a cross-project mixup (script in project A,
  connection to project B) from "absolute paths unsupported" and misdiagnosed exactly
  that; the sandbox behavior itself is unchanged

**UCMD strict semicolons — statements must end with `;` (BREAKING)**

- every simple statement now requires a terminating `;` — including `using`/`break`/
  `continue`/`return`/`throw` and the second `for`-header separator, whose old
  `SEMI?` leniency is removed (grammar `SEMI?` → `SEMI`, ANTLR regenerated).
  Block statements (`if`/`while`/`for`/`foreach`/function bodies) remain exempt;
  expressions continue across lines when a line ends with an operator/dot/comma/
  open bracket (newline was always plain whitespace to the lexer)
- missing semicolons get a dedicated diagnosis instead of a recovery cascade:
  on parse failure `AntlrDriver` re-parses with heuristically inserted `;` — a
  clean retry yields `Expected ';' (UCMD requires semicolons after statements …)`
  errors positioned at the next token (CS1002-style) naming the statement's line;
  any other syntax error keeps its original messages, so the two classes are
  distinguishable. This replaces the abandoned "fix ASI failure on dotted types"
  direction (superseded by decision)
- motivation (verified): no-semicolon scripts already parsed unreliably — the
  recovery-based tolerance cascaded errors far from the true cause and produced
  agent misdiagnoses (e.g. "GetComponent<TMP_Text> returns null (abstract)" from
  what was a parse-level cascade); C#-mode agents write semicolons anyway
- scripts that omitted semicolons on those statement forms now fail to parse and
  must add them; corpus `negative/return_nosemi` + `negative/using_nosemi` flip
  ACCEPT→REJECT (their placement finally matches), `edge/e08_usings` gained its
  missing `;`, baseline refreshed; tests: `ExecutorSemicolonStrictTests` (9
  cases incl. the dotted-type scenario and operator-continuation regression);
  headless 977/0/8; live-editor e2e verified in BioMed (banner fetch +
  `GetComponent(TMPro.TMP_Text)` + `1 +\n2` continuation + clean missing-`;` error)

**execute_code — inline UCMD execution (three payload forms) + get_object --props**

- four evaluation rounds showed probes/verifications are ~60% of script executions
  and all 1-3 lines — yet the only entry was file-based execute_script, forcing a
  write-then-execute round trip per probe (Temp/ litter, --delete-on-success
  re-run trap, extra race). execute_code runs inline code through the exact same
  executor (object limit 512, PARTIAL_RESULTS hint, error line/column relative
  to the passed code, strict semicolons); no path sandbox (code never touches
  the filesystem), no delete flag, no Temp copy — the Unity console echoes every
  execution (success and failure, ~500-char truncation) as the audit trail
  (get_logs --filter "execute_code")
- CLI forms: `execute_code --code` (single line; Windows CommandLineToArgvW
  quote/backslash caveat documented), `execute_code --code-b64` (UTF-8 base64,
  decoded client-side — the mainstay for multi-line/quotes/Unicode), and
  `execute_stdin` (pipe form; requires redirected stdin). A bare positional is
  accepted as inline code; args/context passthrough identical to execute_script
- execute_code failure recovery: any failure (parse/safety/runtime) dumps the
  code verbatim to `Temp/last_error_code.ucmd` (fixed name, overwritten per
  failure) and the response's `CODE_DUMPED_TO_FILE` llm_hint carries the path —
  agents edit just the failing part and re-run via
  `execute_script Temp/last_error_code.ucmd` instead of resending everything;
  the hint also recommends the file/b64/stdin forms when --code keeps hitting
  shell-escaping errors
- MCP: new ExecuteCode tool (code/contextObjectPath/args) in ScriptTools.
  Runtime/Player: execute_code registered as an alias — HandleExecuteScript has
  accepted a code payload (ScriptRunner.DoString) since the Runtime split
- internals: Editor ExecuteScript refactored into a shared ExecuteScriptCore
  (string in → result out; llm_hints → inject → parse → safety → execute →
  PARTIAL_RESULTS); ExecuteCode is a thin wrapper (param parse + audit echo)
- get_object `--props=a,b` field filter (Editor only): returns only fields
  matching by name (case-insensitive; entry keys match with their m_ prefix
  stripped — localPosition hits m_LocalPosition; supplementary entries like
  rotation_euler match as-is), unmatched names land in the result's `missing`
  list, no filter = full dump unchanged. Probes needing 2-3 fields stop paying
  for the full dump; Runtime connections reject props explicitly (text-shaped
  property collection, nothing structured to filter)
- tests: ExecuteCodeTests (7: audit echo, relative line numbers, PARTIAL_RESULTS,
  object limit inline, args injection, file-vs-inline equivalence) +
  GetObjectPropsTests (4: case-insensitive m_-stripped match, supplementary
  entries + missing, rebuilt text properties, full-dump unchanged)

**FindObjectOfType bare-type-argument error now guides to the generic form (2026-10 eval)**

- agents generalized GetComponent's leniency to "type arguments can be bare" and
  wrote `FindObjectOfType(ATPSynthaseDemo.CameraDirector)`, which failed with a
  misleading overload dump — the TypeReference wrapper value got arity-matched
  onto the `includeInactive: Boolean` parameter ("Parameter 1 expects Boolean
  but got TypeReference"), pointing nowhere near the real fix
- when a failed native static overload match involves a TypeReference argument
  AND the method has System.Type overloads, the error now reads: "X expects a
  System.Type. Use the generic form X<T>() (dotted type arguments allowed) or
  X(typeof(T)). Bare type names are only accepted by built-in wrappers like
  GetComponent/AddComponent which unwrap them." (BuiltinFunctions, covers
  FindObjectOfType/FindObjectsOfType/CreateInstance/GetBuiltinResource and any
  same-shaped call); all other overload-mismatch paths unchanged
- design boundary unchanged (deliberate): native statics do NOT unwrap
  TypeReference and bare type names stay a wrapper-only leniency
- docs: ScriptLanguage.md (source of the agent-facing references/ copy) gains
  the static-generic family section (FindObjectOfType<T>/FindObjectsOfType<T>/
  CreateInstance<T>/GetBuiltinResource<T>, dotted type args verified) and a
  类型定界表 row for bare dotted type arguments on static methods; the
  Publish references copy was synced; regression test locks the guided
  message (no "Available overloads" dump)

**foreach on non-iterables now errors (was a silent zero-iteration no-op) + failed execute_script/execute_code keep printed logs and exit non-zero (2026-10 eval)**

- agents wrote the natural C# slip `foreach (Transform x in someGameObject)`
  (should be `.transform`); UCMD's dynamic binding silently iterated zero times
  and the script "succeeded" (real C# is compile error CS1579). foreach now
  throws a loud runtime error with guidance ("foreach cannot operate on
  GameObject: not iterable. Iterate children via its Transform ... or use
  GetComponents<T>(). (C# rejects this at compile time — CS1579 ...)").
  Iterability matches C# foreach binding: IEnumerable OR a public parameterless
  GetEnumerator returning IEnumerator (duck pattern); no GameObject→transform
  auto-unwrap (deliberate — no new silent leniency). One fix in the shared
  ExecutorBase covers Executor AND SteppableExecutor; IEnumerable types
  (List/Dictionary/array/string) unchanged. ScriptLanguage.md 定界表 gains a row
- CLI exit code: script-level failure (parse/safety/runtime) now exits 1
  (success stays 0) in both text and --json modes — shell automation could
  previously only grep stdout. stdout text structure unchanged (pure addition)
- failed runs keep printed logs: ScriptResult.Fail now carries the accumulated
  ScriptResultData (Executor timeout/runtime/generic catch sites), so responses
  include the pre-failure output, and the CLI prints an "Output (printed before
  the failure)" section (display cap 200 lines, output_truncated noted) ahead of
  Errors — a probe that logged half its findings before crashing no longer
  loses them. PARTIAL_RESULTS / variable dump / ERROR_*.ucmd retention and the
  async stub+marker contracts unchanged; SKILL.md documents the exit-code and
  failed-run output contract
- tests: ForEach non-iterable guidance + transform-children positive
  (ExecutorCollectionTests), failure-keeps-output (ExecuteCodeTests); headless
  green; BioMed e2e verified foreach error/.transform contrast, exit codes for
  execute_script + execute_code (fail 1 / success 0), and log preservation

**Silent-failure audit round (2026-10-09): four leniencies turned loud, five documented as a low-priority queue**

- systematic audit for the "type-dispatch miss silently skips" shape (the
  foreach-over-GameObject family) found 8 real silent-failure sites; the four
  highest-traffic ones now throw C#-aligned errors:
  - A1 Destroy/DestroyImmediate with a non-Object argument (or none) was a
    silent no-op with success=true — Destroy(go.name) passed the string and
    "succeeded". Now throws (CS1503/CS7036 style); Destroy(null) keeps Unity's
    legal no-op semantics
  - A2 foreach's typed loop variable was parsed into the AST and silently
    dropped — items bound untyped and errors fired late elsewhere (or never);
    now validated per item (CS0030 style), unresolvable annotation types throw
    diagnostics
  - A3 explicit-type declarations never checked their initializer (int x =
    1.5f silently held a float; Component comp = go silently accepted — the
    old test's "GameObject is a subclass of Component" premise is wrong, they
    are siblings under UnityEngine.Object) while later assignments to the same
    variable DID throw; declaration now uses the same IsTypeCompatible as
    assignment (CS0029 style; test updated to the C#-aligned semantics)
  - B (convergence, corrects the previous entry's claim): SteppableExecutor's
    top-level foreach had its own divergent copy — generic "Expression is not
    iterable" message, no duck-pattern GetEnumerator support, different null
    handling — so the same script took different foreach semantics under debug
    stepping. Both executors now share ResolveForEachEnumerator + per-item
    validation; the earlier "one fix covers Executor AND SteppableExecutor"
    statement only held for function bodies
- the remaining five (A4 null-to-value-type-param via the instance binder
  silently binding a zero default, A5 Dictionary→Vector3 missing-key zeroing,
  A6 non-bool trailing arg ignored in string-form GetComponent, A7 non-numeric
  Destroy delay as 0f, A8 cross-type == silently false) are documented as a
  known-leniency queue in CSharpCompatibility.md §20 — deliberate, ranked,
  revisitable
- ScriptLanguage.md 类型定界表 gains three rows (foreach typed mismatch,
  declaration initializer, Destroy invalid args); consistency corpus gains a
  typed-mismatch foreach entry; headless 1000/0/8

**Unary minus on Vector3/2/4 (op_UnaryNegation dispatch) + @param type-faithful injection (2026-10 eval R3)**

- `-v` failed loudly on types defining op_UnaryNegation (Vector3/Vector2/
  Vector4 — the idiomatic negation in C#), forcing agents into `v * -1f` or
  per-component workarounds. Unary `-` now dispatches to a public static
  op_UnaryNegation(T) when the operand is non-numeric, mirroring the existing
  `~`/op_OnesComplement precedent (operator evaluation-time compute call, not
  in the reflection-blocked surface); types without the operator keep the
  current error shape; numeric negation semantics unchanged. Deliberately NOT
  a general operator-overload implementation — this one high-frequency gap only
- @param type fidelity: probe-verified that plain JSON integers already landed
  as Int32 (the eval's "double" hypothesis refined), but injected literals were
  formatted by the value's RUNTIME type, ignoring the declaration — JSON `7.0`
  (arrives float) into an `: int` param made `rowFrom / 2` silently float
  division (3.5), and JSON `2` into `: float` made `ratio / 2` integer (1).
  Injection now coerces to the declared type (lossless numeric conversions
  applied; non-integral values into int params and type mismatches throw an
  explicit error naming the parameter — never silently truncated; defaults go
  through the same coercion). `/` and `%` semantics themselves were verified
  correct and are untouched
- tests: ExecutorUnaryNegationTests (5) + ScriptParameterInjectionTests (6);
  headless 1016/0/9; BioMed probe before/after recorded in the task report

**Semantics batch 2 (2026-10 eval R3/R4): struct array member writes, float→enum cast, string indexer → char, `function <type>` decl form, 512 limit counts Unity objects only**

- probe-first refinement: A4 (RenderSettings.ambientMode.ToString()) already
  works on HEAD — closed as no-change; A2's int→enum cast already worked (the
  eval's failing shape was float/double integral operands only)
- A1: `arr[i].field = v` on struct arrays (incl. nested chains and compound
  assignment) silently no-op'd — SetProperty mutated the boxed element copy and
  dropped it. Value-type array indices are variables in C#; now read-modify-
  write-back in place (container and index evaluated once). List<T>-rooted
  member writes keep a loud CS1612-style error with the whole-element
  replacement pattern — deliberately NOT relaxed
- A2: (BindingFlags)(16 + 4.0) — integral float/double operands now cast to
  enums via Enum.ToObject (int/long/short/byte/uint/string already did);
  non-integral values keep the loud "Cannot cast" error
- A3 (BREAKING): string indexing now yields System.Char (C# semantics) —
  previously a 1-char String, so s[0]=='a' was silently False and (int)s[0]
  failed; char→int/long/float/double/short/byte implicit conversions added;
  one legacy test asserting the old String behavior updated
- B: `function float F(float x) {...}` (return type after the `function`
  keyword — high-frequency agent shape) now parses (grammar returnType gains
  the FUNCTION-prefixed alternative, IsFunctionDeclarationAhead extended,
  visitor strips the prefix; ANTLR regenerated, corpus e29 + baseline
  refreshed); the minimal typed form is documented in ScriptLanguage.md
- C: the 512-per-script creation limit now counts only UnityEngine.Object-
  derived instances (GameObject/Component/assets — the limit's intent); new
  Vector3/Color and other value-type temporaries are free (a 1024px texture
  rewrite creating thousands of Colors no longer trips it; agents previously
  batched row by row). AddComponent paths unchanged (always Components); the
  10k loop-iteration cap remains the allocation-flood backstop; error message
  states the exact scope ("513 creations, max 512 — only GameObject/Component/
  asset objects count; value-type temporaries ... are not limited")
- tests: ExecutorBatch2SemanticsTests (14); headless 1031/0/9; BioMed e2e:
  arr[0].x=42 read back, nested Bounds center write, List CS1612, dbl→enum
  True, s[0]=='a' True + (int)→97, function float calls to 42, 600 Colors
  pass, 600 GameObjects trip the limit with the new message, hint_* probes
  unchanged

**D1 hardening: response serialization can never kill the editor (benchmark T5 crash site)**

- 2026-10-12 benchmark T5: a failed script whose response carried a TMP
  object crashed the whole editor at UnityUseCmdHandler.Handle →
  JsonConvert.SerializeObject. Controlled reproduction on current HEAD
  across three object states (live TMP component / destroyed TMP / Shader
  asset) did NOT crash — the trigger was evidently eliminated by ea2c04e —
  but the protection was accidental, not explicit. This change makes it
  structural (defense in depth):
- UnityObjectConverter (runs on the pipe/TCP background thread, OFF the main
  thread): destroyed/fake-null objects now serialize as a minimal
  "{_type, instance_id, name:'(destroyed)'}" stub without touching any
  native member; every object is wrapped in try/catch degrading to a stub
  (no exception may escape the converter); the AssetDatabase branch (a
  main-thread-only API called off-thread — a documented crash hazard) is
  wrapped so a missing asset_path is omitted silently. Real bug found by the
  tests: the converter's entry `unityObj == null` (Unity's overloaded ==)
  was routing destroyed objects to WriteNull, bypassing the stub — now a
  reference check (`is null`)
- UnityUseCmdHandler.Handle fallback envelope: a serialization failure used
  to return a bare "Handler error: ..." that dropped the request id and the
  fact the command may have executed (agents would misread it as not-run and
  retry). Now: {id preserved, success:false, error{type:"protocol",
  message}, note: outcome recoverable via get_logs}. If even that envelope
  fails to serialize, a hardcoded minimal JSON keeps the process alive
- tests: ResponseSerializationHardeningTests (6) — live/destroyed/asset
  descriptors, failed-payload-carries-component, fallback envelope id+note,
  normal-path unchanged; headless 1043/0/9. Benchmark-editor e2e post-fix:
  all three variants return proper descriptors (destroyed shows the stub;
  Shader keeps asset_path), editor survives, scene cleaned

**D4 closed as guidance (probe-narrowed): member not-found errors now carry case-insensitive suggestions**

- probes on the benchmark editor rejected both hypothesized root causes:
  PropUtils with the exact inherited serialized name (m_TargetGraphic on
  Button/Selectable) and the member binder with the correct C# property
  (btn.targetGraphic) BOTH already worked — inheritance visibility and name
  mapping had no gap. The benchmark pain was agents using wrong names
  (target / m_Target) getting correct but guidance-free rejections, then
  bypassing via raw SerializedObject
- member binder (read + write paths): "Member 'X' not found on type 'Y'"
  now appends "Did you mean: '...'?" — case-insensitive exact then
  case-insensitive prefix match (query ≥2 chars), candidates from public
  instance properties/fields (reflection instance members include base
  classes natively — no chain walking), capped at 5, suggestion-only (no
  auto-apply: a case-insensitive query can hit both a property and an
  m_-field whose write channels differ)
- PropUtils did-you-mean repair: the 2026-09 diagnostic stripped the m_/_
  prefix from CANDIDATES but not from the QUERY — m_Target never matched
  m_TargetGraphic (neither contains the other) and the probe showed zero
  hints; the query is now stripped the same way
- benchmark e2e: `btn.target = v` → "Did you mean: 'targetGraphic'?";
  `PropUtils.SetProperty(btn, "m_Target", v)` → "did you mean
  'm_TargetGraphic'?"; tests: MemberNotFoundSuggestionTests (7, incl. both
  regression locks for the already-working channels and the no-similar
  plain-message case); headless 1050/0/9

**D9: scene-save modal guard — SaveOpenScenes on an untitled scene blocked with explicit-path guidance; PARTIAL_RESULTS notes unsaved scenes**

- benchmark T8: SaveOpenScenes on a NewScene-produced untitled scene opened a
  blocking Save-As modal — the editor main loop stalled ~75s (CLI 30s timeout
  + 4 failed probes) and closing the dialog saved NOTHING. Explicit-path
  SaveScene(scene, "path") always worked fine, so the guard targets exactly
  the modal-opening shapes:
  - SaveOpenScenes when ANY open scene has path == "" (never saved) →
    structured error naming the scene, the path == "" discriminator (kills
    the Scene.isSaved hallucination class in context), the 75s measured
    consequence, and the explicit-path fix. Explicit-path SaveScene passes
    through untouched — it IS the prescribed remedy
  - SaveScene(scene) without a path on an untitled scene → same guidance
  - SaveCurrentModifiedScenesIfUserWantsTo → blocked unconditionally (always
    a human-interaction dialog; scripts must never wait on human input)
  - guard lives in RuntimeTypeGuard.ThrowIfSceneSaveWouldOpenModal behind the
    static-call funnel (before method resolution); scene enumeration uses the
    runtime-side SceneManager (the package assemblies have no compile-time
    reference to UnityEditor.SceneManagerModule — the type FullName check is
    UnityEditor.SceneManagement.EditorSceneManager, mirroring BlockedMembers)
- deliberately NOT gating execution on scene dirty state (proposal
  considered and rejected): dirty is the normal agent working state across a
  multi-script build sequence; a gate would force save/discard checkpoints
  between every step and re-enter D9 via SaveOpenScenes. Instead
  PARTIAL_RESULTS appends an unsaved-changes note (only when dirty) pointing
  at the explicit-path save idiom
- tests: SceneSaveModalGuardTests (5) — untitled setup is environment-adaptive
  (headless host scene is already untitled; additive NewScene is rejected in
  that state, so the helper reuses the host scene and the explicit-path
  pass-through test Ignore-guards there, covered by live e2e instead);
  headless 1054/0/10. Benchmark e2e: the T8 repro (NewScene +
  SaveOpenScenes) is intercepted in 0s (was 75s of blocking) with the full
  guidance; the prescribed SaveScene recovery path saves and reads back
  Assets/D9_recovered.unity

**Defect tail cleanup: D12 literal masking, D8① Directory note, D6A/D11 closed as already-fixed/not-reproduced**

- D12: llm_hints scanned raw source — string VALUES containing "=>",
  ".First(", ".SetValue(" or access-modifier examples in comments
  false-positive'd ARROW_FUNCTION / LINQ_MISSING_USING / REFLECTION_USAGE /
  CSHARP_FUNCTION_DEF. LlmHintChecker.Check now masks string/interpolated/
  char literals and line/block comments before pattern matching (escape
  handling mirrors the lexer; interpolated strings mask whole including
  holes — a real lambda in a hole gets its own parse diagnostics). The
  "using System.Linq" check stays on the original text. Real code shapes
  still trigger. benchmark e2e: "map x => x + 1" as a string value runs
  with zero hints
- D8①: the short-name-ambiguity IO note hard-coded the File example for
  Directory/Path ambiguities (copy-paste leftover) — the example now follows
  the first IO candidate (Directory.Exists / Path.Combine / File.ReadAllText).
  benchmark e2e: Directory ambiguity shows "e.g.
  System.IO.Directory.Exists(path)"
- D6A closed as already-fixed: run_tests --help no longer lists --test-mode
  (verified at HEAD AND in the published binary; scan_test's --test-mode is
  a real registered flag — the drift was repaired by the CLI batch)
- D11 closed as not-reproduced: Temp/ scripts + @param injection verified on
  the benchmark editor for both the explicit-args and default-value paths;
  single unverified report (nova-DSH T8) — likely @param placement (metadata
  must sit in the leading comment block; ParseParamMetadata stops at the
  first code line) or DSH-layer param naming. Reopen if it recurs with a
  repro

### Fixed

- **Unity 2021.3 LTS compatibility (compile + built-in font) (experimental)** — the package declares Unity `2021.3`
  minimum support, but three Unity 2022+ APIs broke compilation or runtime behavior on 2021.3:
  `CompilationPipeline.assemblyCompilationNotRequired` (2022.1+, now `#if UNITY_2022_1_OR_NEWER` in
  `CompileErrorLedger` and `CompileWindowLedger`), `EditorApplication.isFocused` (2022.1+, routed
  through `EditorFocusCompat.IsFocused()` falling back to `InternalEditorUtility.isApplicationActive`
  on 2021), and `Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")` (2022.2+, which logged a
  native `[Assert] Failed to find LegacyRuntime.ttf` and returned null on 2021 even with a null
  fallback — now compile-time selected via `TmpUtils.GetBuiltinFont()` using `Arial.ttf` on pre-2022.2,
  shared by `UslScreenshotOverlay` and the `input_playground` addon)
- **`click_ui` warns when the click was delivered nowhere (NU-57)** — a click on an object without
  any pointer handler (Button / IPointerClickHandler on the target or its parents) used to return
  `success: true` with an empty `handlers_invoked` list — no way to tell whether the click did
  anything, so agents retried against unwired targets. The response now carries a
  "click delivered nowhere …" warning naming the two escapes (wire the handler, or drive the
  handler method directly); appended, not overwritten, when the occlusion-tolerance warning
  already occupies the field
- **AddComponent of a TMP component discloses its default font asset (NU-151)** — `AddComponent<
  TextMeshProUGUI>` / `<TextMeshPro>` hands back TMP's bundled no-space `LiberationSansSDF`
  default even when the project's TMP Essentials "LiberationSans SDF" asset exists alongside it
  (the two variants co-exist and name lookups are genuinely ambiguous; run3n measured 66
  acceptance failures across 33 components in one round). The `ADDCOMPONENT_TMP_DEFAULT_FONT`
  hint now names both assets and the explicit-assignment escape; once per component type per
  script, so batch creation doesn't spam
- **A doubled backslash escape in a string literal warns at execution (NU-153)** — UCMD string
  literals are verbatim (no escape processing), so a generator writing C#-style `\\xB0` / `\\n`
  lands two characters (backslash backslash) plus the letter — silent wrong values surfaced only
  at acceptance comparison (run3n: 3 acceptance fails, one rework round). The
  `DOUBLED_ESCAPE_IN_LITERAL` hint fires when a literal contains such a sequence; it states both
  readings (intended escape → single backslash; intended literal backslash → correct, ignore).
  Scans string-literal contents only — comments and code don't trigger it
- **`create_slider` addon: a non-default `height` no longer deforms the slider (NU-149, experimental)** — the addon builds
  the control with Unity's `DefaultControls.CreateSlider` and then resizes only the root rect, so the children
  kept following the factory's anchors: the handle is 20 wide and was stretched to the control's height with no
  `preserveAspect` (an ellipse at every `height` other than 20), and the track / fill take half the height,
  where the built-in sprites' 5-unit 9-slice borders stop fitting below 20 — `Image` squeezes only the top and
  bottom borders, turning both round ends into flat ellipses. The handle now keeps its aspect ratio (diameter
  `min(20, height)`), and when the track is shorter than 10 the track and the fill scale their borders with it
  (`pixelsPerUnitMultiplier`), keeping semicircular ends. The default `height` of 20 is unchanged. The slider also
  places its fill and handle for the given `value` right away: a UCMD property assignment writes the serialized
  field (`m_Value`) and never runs the setter's `UpdateVisuals`, so an edit-time slider kept the knob at the left
  until Play mode or a layout change; the addon assigns through `SetValueWithoutNotify`
- **`get_logs` / `await_log` `--level=error` now matches everything Unity Console counts as errors
  (NU-143)** — level matching was an exact string compare on the entry's LogType name, so uncaught
  exceptions (`Exception`) and failed assertions (`Assert`) were invisible to the error pass the
  tool itself recommends everywhere (help text, refresh_assets' random tip, run_tests' rejection
  guidance, CommandHandler's reminders): a Play session with red text in the Console answered
  "0 errors" (real incident: 13 verification rounds reported a clean console while an Assert fired
  on every Play entry). `error` now merges the three Console-error types — the same semantics as
  execute_script's `CaptureUnityLog` and the Console's red counter — while `assert` / `exception`
  remain available as precise single-type filters; `warning` / `log` stay single-type. The merge
  lives in `GetLogsCore.LevelMatches`, the single choke point shared by the Editor and Runtime
  get_logs paths and await_log; CLI help, MCP tool description and the DSH plugin param text now
  state the semantics
- **`run_tests` synchronous rejections carry their reason in the envelope (NU-142)** — a dirty-scene
  precheck rejection (and the PlayMode-unsupported rejection) used to normalize to the generic
  `command failed` with `type: "unity"` because the result carried only a flat `message` field, so
  envelope-branching agents had to re-run the raw command to learn the real cause. The Unity side
  now stamps a typed slot (`error_type`: `dirty_scene` / `playmode_unsupported`), and the CLI's
  failure detection extracts `result.message` as the envelope message plus `error_type` /
  `error.type` as the envelope type — every business result with a flat message benefits, not just
  run_tests
- **The dropped-stale-response bookkeeping no longer occupies the user's warning channel (NU-144)** —
  the late response of an old pipe generation discarded during a domain-reload window is normal,
  mandatory internal bookkeeping, but it was logged at Warning level: 12 entries (11-25..11-30)
  made "Console has no warnings" permanently unachievable and pushed real Unity warnings out of
  `get_logs --level=warning`'s first lines. Now Log level — still diagnosable via get_logs with
  the command name and the dropped response's trace tag. The deeper half of the ticket (3 dropped
  *successful* execute_script responses inducing a non-idempotent re-run) is open for 1.1
- **`capture_screenshot --view=game` manual_rt fallback sizes its render target from the camera,
  not `Screen.*` (NU-141)** — with the Game view tab not visible, `Screen.width/height` collapses
  to the default 640×480 (4:3) while the cameras' `pixelWidth/Height` still hold the last real
  render size (16:10 etc.), so the offscreen capture re-laid-out the HUD at the wrong aspect and
  layout verification concluded from a misarranged image. The RT now uses the pixel size of the
  highest-depth camera the world pass will render anyway (the same camera set, queried once) and
  falls back to `Screen.*` only with no camera; the receipt and the `screenshot_gameview finished`
  marker carry `size=WxH size_source=camera|screen` so callers can see what sized the image
- **`run_usl` drag no longer reports `completed` when nothing received the drag (NU-132, A-layer
  disclosure, experimental)** — the dispatch backend delivers drag moves only to the raycast-hit
  object itself: uGUI's standard pattern (handler on a parent Slider/ScrollRect, hit on a child
  Graphic) saw `OnPointerDown`/`OnBeginDrag` bubble to the parent while every move went nowhere —
  yet the run reported `completed` and `events_dispatched` inflated by one per move (the counter
  was incremented unconditionally). DragEnd now fails explicitly ("drag delivered nowhere …") when
  zero drag handlers answered any of the issued moves, with the root cause named by whether the
  begin was acknowledged (parent-hosted handler vs no handler in the chain), `events_dispatched`
  counts only real dispatch responses, and the guidance points at scripted
  `ExecuteEvents.GetEventHandler<IBeginDragHandler>` / `click_ui` (`?` tolerates). Parent bubbling
  for the moves themselves is the B-layer fix, queued for 1.1
- **`await_log` no longer dies on the first connect landing in an editor-busy window (NU-134)** —
  issuing `await_log` right after `refresh_assets` used to fail fast with exit 3 ("Unity is not
  processing commands…") when the one-time instance resolution hit the import/compile/reload window,
  while the polling loop retried through the exact same state every 500 ms. The first resolution is
  now inside the same deadline as the polls: resolution failures retry until the deadline, and only
  a window spent entirely without a reachable instance exits as a timeout (exit 5, retryable) with a
  reachability note. Behavior change: a genuinely absent editor now fails after the deadline instead
  of immediately; the resolved instance is still locked for the polls (no auto-pair switching)
- **`run_tests` keeps fixture-level failures that coincide with child-test failures (NU-133)** — a
  fixture's own `OneTimeSetUp`/`OneTimeTearDown` exception (result state `Failed:Error(TearDown)`-style,
  message = the real exception) used to be dropped from `failures` whenever any child test in the same
  fixture also failed, so the teardown error stayed invisible until a green run "surfaced" it —
  reading as a newly introduced error. The collector now distinguishes the aggregate suite ("One or
  more child tests had errors", still not collected to avoid double counting) from a suite that failed
  on its own (collected alongside the child failures). The `failed` count is unchanged (NUnit does not
  count fixture-level failures there) — the fixture entry appears only in `failures[]`/the marker
- **`LINQ_MISSING_USING` no longer fires on static `Min`/`Max` of the math types (NU-135)** —
  `Vector2.Min(a, b)` / `Mathf.Min(a, b)` / `Math.Max(a, b)` (and the Vector3/Vector4/Vector2Int/
  Vector3Int variants, `UnityEngine.`-qualified included) share the `.Min(` call shape with the LINQ
  extensions and triggered the presence hint. The check now looks at the receiver identifier per
  match; a script whose only LINQ-shaped matches are these static calls gets no hint, a script with
  real LINQ calls alongside still does
- **A non-primitive argument mismatch no longer throws a bare `IConvertible` exception (NU-120)** —
  calling an instance method whose argument cannot convert (e.g. `m.CombineMeshes(meshArray, true,
  true)` where the parameter is `CombineInstance[]`) fell through overload matching to the
  count-based fallback and surfaced `Object must implement IConvertible` with no method name,
  argument slot, source or target type — so an agent first suspects the wrong overload was picked
  (BioMed atp2: three probe rounds for a misremembered parameter type). The conversion funnel now
  translates it into the static path's diagnostic: `Cannot call
  UnityEngine.Mesh.CombineMeshes(Mesh[], Boolean, Boolean): the method exists but argument 1
  ('combine') cannot convert to parameter type 'UnityEngine.CombineInstance[]'. Available overloads: …`.
  Only `InvalidCastException` at the argument funnel is translated; convertible arguments behave as
  before
- **Reflection-read interception guidance no longer borrows the file-read template (NU-130)** —
  blocking `Assembly.GetName()` / `GetTypes()` (the whole `System.Reflection.Assembly` instance
  surface is blocked by base type, read-only members included) answered with the sandboxed-file-read /
  host-tools boilerplate — wording that contradicts the safety docs' "read reflection is allowed"
  premise, so agents disbelieved the rejection instead of rerouting. Assembly-family rejections now name the built-in replacements
  (`listAssemblies` / `listTypesInAssembly` / `findType` / `getType`) and state the boundary; the
  script_ref safety section (and SKILL / UserManual) now documents the whole-family block on the read
  side. The blocking behavior itself is unchanged
- **`LINQ_MISSING_USING` no longer rides on unrelated parse failures (NU-123)** — the presence scan
  matches method-name shapes, so a structural script that failed to parse could carry the hint while
  containing no LINQ calls at all (BioMed atp2). When the failure is a parse error and the source has
  the array-generic-argument shape, the LINQ hint is suppressed; other scripts keep it unchanged
- **Sample `castle_pb.ucmd` names its parts correctly (NU-125)** — ProBuilder's
  `ShapeFactory.Instantiate` returns a `ProBuilderMesh` component, so the sample's `go.name = name` renamed
  the component and every GameObject kept its shape name (`Cube`, `Cylinder`, …); lookups by the intended
  names (Tower1, Keep, GateArch…) failed. The sample takes `.gameObject` now and its header documents the
  return type
- **`refresh_assets` no longer counts a real compile as an empty refresh (NU-118)** — after a refresh that
  compiled a brand-new assembly (an asmdef and sources created on disk, invisible to the pre-refresh
  verdict), the completion note still appended `refresh #N in a row with nothing to compile` and the no-op
  streak kept counting — the opposite of what had just happened, read by agents as "the new code did not
  compile / stop refreshing". The completion verdict now also looks at what was actually rebuilt: any dll
  under `Library/ScriptAssemblies` written at or after the refresh's start counts as compiled. Bee does not
  rewrite a dll for identical output, so a genuinely empty refresh still counts as a no-op. The completion's
  `script_compile` gains `compiled_assemblies` (the assemblies this refresh rebuilt), and its note names
  them — `this refresh compiled 2 assemblies: AtpDemo.Runtime, AtpDemo.Tests — no script sources remain
  newer than their dlls.` — instead of `nothing to compile`
- **Extension methods accept explicit type arguments when `this` is generic — `Select<T>` / `OrderBy<T>`
  work (NU-101)** — `xs.Select<int>(s => s.Length)` and `xs.OrderBy<string, int>(s => s.Length)` failed with
  `Method not found … Tip: check the method name spelling`: the compatibility guard for an explicit type
  argument (`thisParamType.IsAssignableFrom(targetType)`) is always false for an open generic `this`
  (`IEnumerable<TSource>`), so the whole family was rejected before the argument was even looked at.
  Compatibility is now judged by the inference from the receiver, and the argument list is honored in both
  forms — full arity as in C# (`Select<string, int>`) and the single-argument form that fills the first type
  parameter inference could not (`Select<int>` → the result element type). A bare `Select` still yields
  `object` elements; `Cast<T>` / `OfType<T>` / `ToList<T>` are unchanged. When the declared element type does
  not fit the receiver, the error now names both (`Cannot apply 'Select<String, Int32>' to a value of type
  'System.Object[]': the method's receiver parameter is 'IEnumerable<String>' …`) instead of a bare
  `Object must implement IConvertible` — the usual cause is `new[] { "a", "b" }`, which UCMD types as
  `object[]` where C# infers `string[]` (declare it: `new string[] { ... }`)
- **`CS8602` compiler warning in `ResponseJson.cs` under Unity's compiler** — `Write(string? value)` guarded
  with `string.IsNullOrEmpty(value)`, which has no `[NotNullWhen(false)]` on Unity's target framework, so
  `value.Length` on the next line warned in the Console on every package recompile (the .NET 10 builds did
  not). The guard is an explicit null check now
- **Returning a lazy LINQ result no longer collapses the whole response (NU-100)** —
  `return paths.Select(p => …)` returned an iterator backed by a script lambda; the response serializer
  enumerated it after the script had ended, the lifetime latch threw, and the D1 fallback envelope replaced
  the result — `success: false`, "response failed to serialize: Lambda invoked after script execution
  completed…", plus "the command may have partially or fully executed … instead of re-running" — although
  the script had in fact succeeded. The same happened with a sequence nested in an object literal or a
  dictionary, and on the failure path (the last statement-level expression value). See Added for the
  behavior that replaces it
- **Errors raised while resolving an instance method carried no source position (NU-92)** —
  `Method not found: Object.Foobar(1 args)…` and every other runtime error thrown by the reflection
  layer came back with `line` / `column` `-1` (text output showed no line at all). A position-less
  runtime error now falls back to the statement being executed, the same rule every other runtime
  error already followed; errors raised before any statement runs (e.g. an undeclared `@param` name)
  keep `-1`
- **A script response can no longer crash the Unity Editor with a StackOverflowException (NU-97)** —
  `execute_script` / `execute_code` responses carry the script's `return_value`, which can be any .NET object
  (and on a failed script it is whatever the last executed statement evaluated to — an assignment counts).
  Some `UnityEngine` value types cannot be serialized by reflection: `Color.linear` / `gamma` and
  `Matrix4x4.inverse` return a new, never-equal value at every step, so the serializer recursed until the
  stack overflowed. That exception is uncatchable in .NET, so the Editor process died outright (two Editor
  kills in one benchmark session; almost any non-primary color triggers it, on successful scripts too).
  Responses are now bounded by construction: serialization goes through a depth-limited (128 levels) and
  size-limited writer. An over-deep object graph yields the existing fallback envelope (request id kept,
  pointer to `get_logs`) instead of a dead process, and a runaway output is reported as `RESPONSE_TOO_LARGE`
  while it is still being written rather than after the whole string has been built.
- **`execute_stdin --args` now accepts the same shell-escaped JSON as the other execute commands** —
  the `--args`/`--args-file` parse block was copy-pasted into three commands and drifted: only
  `execute_stdin` lost the `NormalizeJsonArgs` fallback, so PowerShell-style escaped JSON
  (`--args '{\"a\":1}'`) parsed fine on `execute_code`/`execute_script` but failed with
  "Invalid JSON for --args" on `execute_stdin`. All three commands now share one parser
  (`TryParseScriptArgs`); error output is also consistent (reason + received payload) — verified
  end-to-end: the previously failing form now parses and reaches Unity
- **Dictionary compound assignment/`++` on a missing key now gets the DEF-2 diagnosis** — the
  friendly missing-key error (wrong-key hint + existing-key list, added 2026-11-18 after 43
  silent-null assignments) existed only on the plain read path; `d["k"] += v` / `d["k"]++` read
  through a second indexer helper whose dict branch was a bare `dict[index]`, silently producing
  null and failing with a misleading "cannot increment" message instead. Both read paths share one
  check now
- **CS0246 snapshot attribution no longer aborts on a null type-name entry** — the single-result
  snapshot lookup lacked the null-entry guard its multi-candidate sibling had; a null name in the
  last-good-types snapshot would NRE through the attribution pass and be swallowed by the outer
  catch, silently disabling attribution for that assembly until the next successful compile. The
  lookup now delegates to the guarded implementation
- **Log-ring backfill failure is no longer fully silent** — if reading the persisted log tail
  fails at domain reload, `get_logs --since` continuity breaks with no explanation; the backfill
  catch now emits a `Debug.LogWarning` naming the broken contract (same loud-failure discipline as
  the `--since` parse error in the same file)
- **Error ledger no longer records backslash-separated assembly paths as ghost entries** — the
  `assemblyCompilationFinished` guard already accepts `\` separators (it compares after normalizing to
  `/`), but the error ledger's own path-to-name step only stripped `/` directories. A path such as
  `Library\ScriptAssemblies\Foo.dll` therefore passed the guard and was stored under its **full path**
  instead of `Foo`, so `TryGet` / `PruneStale` / `Status` — which all look assemblies up by bare name —
  never matched it: a stale entry that could neither be reported against the right assembly nor pruned.
  Both ledgers now share one `NormalizeAssemblyName` (strips either separator, drops `.dll`); existing
  coverage only ever fed forward slashes, which is why it never went red
- **Compile verdict no longer reports skipped assemblies as failed (NU-56)** — when an assembly fails
  to compile, Unity skips the assemblies that depend on it; their error-ledger entries from an earlier
  round were still reported as current failures (`failed_assemblies`, `first_error`, `scan_tests`
  `compile_errors`, the `run_tests` compile gate) with stale error text, sending the agent to "fix" an
  assembly that was already correct. The ledger is now classified per compile round: only assemblies
  that failed in the last round are failures; assemblies skipped because an upstream dependency failed
  move to the new `blocked_assemblies` / `blocked_by` fields, the note names the root, and
  `first_error` is taken from a root failure. `scan_tests` lists them with `error_count: 0` and a
  `blocked_by` root; the `run_tests` gate names the upstream root to fix instead of claiming the
  target assembly failed to compile. An entry whose assembly was verified unchanged in the last round
  (NotRequired) and is not blocked is pruned even when another assembly failed. Classification reads
  the assembly graph parsed from asmdef references; when the graph is unavailable every ledger entry is
  still listed as failed.
- **`UnityUse status` prints `blocked_assemblies`** in the compile section (text output).
- **CS0246 attribution hint checks the assembly graph before concluding "missing a reference" (NU-56)**
  — three wrong directions fixed: (1) the failing asmdef already references the assembly that defines
  the type (the usual real cause is a missing `using`) — the hint now says the reference is not the
  problem and gives the exact `using` line or fully-qualified name; (2) several loaded assemblies define
  a type with the same short name — all owners are listed instead of the first match; (3) adding the
  reference cannot work (circular dependency, or an Editor-only / test assembly consumed by an
  assembly that is neither) — the hint explains why and where to move the code or the type. The hint
  falls back to the previous name-only wording whenever the graph is unknown.
- **Short-name ambiguity errors: no duplicate candidates, no off-topic advice (NU-65)** — three fixes
  to the "short name 'X' is ambiguous" error, found when a benchmark runner hit bare `Scene`:
  (1) the short-name index could list the same type twice: its duplicate guard compared against the
  full-name cache, but two genuinely different types sharing one full name
  (`UnityEditor.SearchService.Scene` exists in both `UnityEditor` and `UnityEditor.CoreModule`)
  kept evicting each other from that single-value cache, so the guard failed for both and a re-run
  of the preload indexed each twice. Dedup is now per instance in the index list itself — the
  same-full-name pair is still listed as a real ambiguity (it is), only the duplicate entries are
  gone. (2) When candidates share a fully-qualified name the error now says so — a fully-qualified
  name cannot pick between them — and points at `getType("Full.Name, AssemblyName")`, verified live
  to resolve each assembly's type. (3) The `PropUtils.SetProperty` bypass hint is appended only when
  a candidate is an enum; it is about writing enum values into serialized fields and was noise on
  every class-type ambiguity (`Scene`, `Image`, `Button`).
- **`unity_console_errors` in execute_script results is aggregated (NU-58)** — same-text console errors
  were returned verbatim: one benchmark run fed 261 identical "type is not a supported int value" errors
  into a single 20KB result (38% of it), and a store-wide scan found the pollution pattern in 92% of
  runner sessions (~560KB / ~140K tokens wasted). Identical messages now collapse to `"<msg> (×N)"`
  in first-seen order, capped at 10 distinct entries plus an overflow line pointing at
  `get_logs --level=error` for the full list. Single-occurrence messages are unchanged; the capture
  semantics (Error/Exception/Assert during the execution window) are unchanged.
- **Shorthand `= { ... }` advice no longer suggests nonsense types (NU-10 residue)** —
  `List<int> x = { 1, 2 };` is rejected (matching C#'s CS0622), but the advice used to echo the
  type with a mechanical `[]` suffix — "write `List<int>[] x`", an array-of-List. Generic types now
  get the C#-correct pointer: use the collection initializer `new List<int>() { 1, 2 }` (supported);
  plain non-array types (`int y = { ... }`, likely an intended element array) keep the array-suffix
  advice; `var x = { ... }` now explains that C# rejects implicit typing here as well.
- **`PropUtils.SetProperty` supports `"field.Array.size"` writes (NU-19)** — the `ArraySize` property type sat on
  the "does not support" list, so the canonical grow-then-fill pattern (`"views.Array.size"`, then
  `"views.Array.data[i]"` per element) was rejected outright (run3g S4: the agent fell back to raw reflection
  writes mixed with PropUtils element writes, whose channel desync lost elements on save). Size writes now
  resize through the same SerializedObject pipeline; appended inline-class elements materialize with
  serialized default values (zeros — field initializers do not run, unlike the Inspector's `+`). Null
  elements in object-reference arrays were already legal and persist as `{fileID: 0}` (now
  test-locked); null elements in inline-class arrays stay rejected, but the error now points at the two paths
  that actually work for arrays (construct each element with `new T()`, or grow via `Array.size`) instead of the
  field-level advice (`[SerializeReference]` / `DebugUtils`) that a script cannot act on.
- **AddComponent on an already-present duplicate-forbidding component returns the existing instance (NU-18)** — TextMesh's
  `RequireComponent` auto-adds a MeshRenderer; explicitly adding MeshRenderer afterwards hit Unity's
  duplicate rejection and surfaced as "failed (returned null)" whose Likely-causes list
  (dependencies/abstract/interface) pointed the agent the wrong way. Types carrying a managed
  `[DisallowMultipleComponent]` are pre-checked and skip cleanly (no Unity call, no native log);
  engine-native types (MeshRenderer and friends keep their duplicate rule in native metadata only —
  verified 2026-11-19, there is no managed attribute to read) are recovered after Unity's rejection,
  and in play mode — where `AddComponent` neither rejects nor logs but silently returns the existing
  instance — a post-add same-instance check produces the same visible skip: either way the existing
  instance is returned with an `ADDCOMPONENT_DUPLICATE_SKIPPED` llm_hint that also explains Unity's
  own "Can't add component" log line when one was emitted. Multi-instance types
  (e.g. `AudioSource`) still add a second component as before. Both call forms (`go.AddComponent(...)`
  and via a component's `gameObject`) now share one implementation.

- **Activator rejection now points at the sanctioned path (NU-6)** — `Activator.CreateInstance`
  is a reflection escape primitive and stays blocked, but agents calling it almost always just want
  to create an instance; the rejection (both the static SafetyChecker and the runtime guard layer)
  now says to use the `new` expression (nested and generic types resolve:
  `new ATPTeaching.PresentationCamera.ViewPreset()`, `new List<int>()`) and mentions
  `PropUtils.SetProperty` for `[SerializeReference]` slots.

- **`SerializedPropertyType.Double` comparison error now explains the 2022.3 semantics** — Unity 6
  added that enum member; on 2022.3 `double` fields are exposed as `Float`, and agents comparing
  against `Double` got a bare "has no member" with no version guidance (two benchmark rounds hit
  it). The enum-member error now appends: double fields are Float here — compare against Float and
  read/write via floatValue (PropUtils converts doubles automatically). Locked by tests, including
  the PropUtils double→float auto-conversion path.

- **Dictionary bracket miss no longer returns silent null (DEF-2, run3f S2)** — `d["bad_key"]`
  silently returned null (43 material writes went to null with zero errors in the benchmark):
  .NET's non-generic IDictionary explicit implementation returns null on a missing key (only the
  generic this[K] throws KeyNotFound) and UCMD's indexer hits exactly that interface. A missing key
  now throws with the key name and up to 5 existing keys — slice off-by-ones surface immediately.
- **Wrong-type reference writes to serialized object-reference slots are rejected (DEF-3, run3h
  S4)** — assigning e.g. a Material to an AudioMixerGroup slot used to store silent null (Unity
  rejects incompatible references without throwing). The write path now resolves the slot's declared
  field type and rejects incompatible objects with both type names; null clears a slot as before.
  When the declared type cannot be resolved the check is skipped (no false positives on managed
  references / built-in aliases).

- **findType/getType lookups are now indexed (miss latency 494ms → ~0ms)** — the cross-assembly
  search linearly scanned every loaded assembly per call; an agent looping over names that don't
  exist accumulated half-second stalls per call (the run3d "findType scan timeout" verdict).
  Preload now builds a short-name index alongside the full-name cache (forwarded-type deduped);
  post-Preload assembly loads are folded in via a copy-on-write AssemblyLoad handler, and the
  Player (which has no InitializeOnLoad) self-bootstraps the index lazily. Lookup semantics are
  locked by tests: full-name-exact first, then short-name first-match in assembly order;
  ambiguity candidates keep the FullName-suffix definition (bare global types excluded).

- **Player script compiles no longer pollute the editor compile verdict** — `PlayerBuildInterface`/`BuildPlayer` share the CompilationPipeline events with editor compiles, and a player-defines error (code inside `#if !UNITY_EDITOR` that the editor domain never even compiles) landed in the compile-error ledger: refresh/status then reported `compile_failed` and run_tests refused until the next successful editor compile, for an error that cannot be reproduced in the editor. Both ledgers now accept events only for `Library/ScriptAssemblies/` assemblies (player-domain events carry the player output path, e.g. `Temp/<out>/Foo.dll` — verified live). The window ledger also stops opening windows from player-domain NotRequired/Finished, which never describe the editor dll's content.
- **Content-identical edits no longer leave scripts permanently "stale"** — after `touch`,
  `git checkout`, or reverting a file to its last-compiled text, Bee recompiles to byte-identical
  output and skips copying the dll, so its mtime never moves. The freshness verdict compared sources
  against that dll mtime: every `refresh_assets` then ended `failed: post_reload_stale` and
  `run_tests` refused with `stale_dll` — an agent touching files to "force a compile" looped forever.
  The cutoff is now the start of the compile that produced or confirmed each dll (recorded per
  assembly in `Library/UnityUse.compile-windows.json`); one compile confirms the content and the
  verdict clears although the dll is unchanged. Applies to `refresh_assets`, `status` and the
  `run_tests` stale-dll guard.
- **Edits saved while a compile is running are no longer reported up_to_date** — Csc has already
  read the old file and the dll lands after the edit, so the dll-mtime relation called it fresh while
  the dll lacked the edit (tests then ran against old code). Such sources now count as `stale` and are
  named in `raced_assemblies`/`raced_files`; the next refresh compiles them.
- **Reverting a broken script to its last-good text now clears its compile-error record** — that
  success is an early cutoff (Unity reports the assembly as not requiring compilation instead of
  finished), which the error ledger ignored, so `run_tests` kept refusing with `compile_failed`
  while the dll was correct.
- **`post_reload_stale` no longer reads as "the compile did not take effect"** — the old message
  ("Sources remain newer than compiled dlls after domain reload") pushed agents into touch loops; it
  now says the sources were saved during this refresh's compile or reload (naming raced assemblies)
  and that one more refresh picks them up. Task status and `error.type` are unchanged.
- **Game screenshots no longer accept cached frames as fresh captures** — a new file alone is
  insufficient: `screencapture` now requires an advanced frame counter, a previously rejected file
  must be overwritten before the main path can recover, and `manual_rt` completes only when the
  off-screen fallback actually succeeds. Cached files trigger the fallback immediately; fallback
  failure or an unchanged stale file now reaches explicit timeout instead of reporting success.
- **play_mode no longer times out after a missed target-state event** — if EnteredPlayMode/EnteredEditMode
  arrives before the pending intent is restored, a later Editor update now recognizes the stable target
  and completes `reached_target` before applying the 120s timeout. Terminal results disclose
  `completion_source` (`play_mode_state_changed` vs `stable_state_poll`, or the failure path), and the
  deferred-event race has a deterministic domain-reload regression test.
- **CLI grid annotations accept every documented form** — `capture_screenshot --grid`,
  `--grid=100`, and `--grid 100` all select the 100px default/explicit spacing without swallowing
  positional targets or following flags. The shared parser now supports optional numeric values,
  and a dedicated CLI argument suite runs in CI.
- **Game screenshot overlays now clean up through Editor update** — grid/crosshair teardown waits
  for its capture Task to reach a terminal state and then two actual `EditorApplication.update` ticks,
  instead of nested `delayCall`, which is skipped in unfocused EditMode and could leave the annotation
  alive until focus returned. The terminal gate also prevents teardown before the capture/fallback
  frame; cleanup unsubscribes on completion and keeps independent lifetimes for concurrent captures.
- **refresh no-op pointer now works through ILPP-style empty reloads** — streak counts require
  both pre- and post-refresh verdicts to be up_to_date, rather than reason=no_compile. Projects
  that reload on every refresh now get the #2/#3 guidance as intended, while a real compile
  (pre stale/never/failed) still resets the counter.
- **post-refresh notes no longer repeat pre-refresh blind-spot disclosure** — Compose(preState)
  keeps the unimported-add/delete caveat in the stub but omits it from the task completion's
  post-import verdict.
- **run_tests no longer deletes its own Task during fixture isolation** — NUnit fixtures clear
  TaskRegistry between tests, which used to erase the active run_tests task itself and leave only
  the legacy marker. Test cleanup now preserves working run_tests records, so the outer Task can
  reach its real completed state and remain queryable after RunFinished.
- **Late responses can no longer cross NamedPipe connections** — requests carry their source
  connection generation through main-thread dispatch, and replies are dropped when that generation
  is no longer current. Core also validates response correlation IDs and ping result shape, while
  refresh_assets rejects foreign/malformed bodies instead of printing a normal fallback (including
  `--json`). This closes the domain-reload-window failure where a refresh result could look like ping.
- **Receive failures no longer replay side-effecting commands** — an IOException after a request was
  sent is now distinct from a pre-send transient pipe failure, so CLI retry applies only when the
  command was not sent. Envelope timestamps are stamped before handler effects (including scheduled
  logs), and reload duration now converts seconds to milliseconds instead of labeling seconds as ms.
- **`await_log` now survives a domain reload mid-wait** — the poll loop used to hold one
  pipe connection for the entire wait: the reload that the awaited operation itself
  triggers killed that connection and the wait died with `connection` error before the
  marker existed. The loop now opens a **fresh connection per poll** (connect → query → 
  disconnect, 500ms cadence): the wait crosses reload windows (live-verified: a wait
  spanning a compile+reload caught a marker logged after the reload), and the single
  pipe instance is free for other clients between polls (previously the whole wait
  monopolized it — any concurrent CLI/MCP call queued or starved). Target is resolved
  once and locked (no re-resolution drift mid-wait); timeout error now discloses
  reachability ("unreachable the entire window" when no poll ever connected).
  Diagnostics: per-poll connect/query timings under `UNITYUSE_DEBUG=1`
  (`[await_log] poll N: connect+query Xms, resp=..., matched=...`), and the server's
  failed-send warning now names the command and response size
  (`[command: get_logs, response N chars]`) — the warning fires when a reply
  outlives its client (slow dispatch, client killed, machine-sleep boundary).
- **Refresh lifecycle three-stage duration logging** — every refresh now self-reports
  its timeline in the log stream: import (`refresh import completed in Xms` — the
  ForceSynchronousImport main-thread occupancy is the prime suspect of the slow-dispatch
  episodes), compile (`script compile completed in Xms`, only when a compile was
  requested by this package), and domain reload (`domain reload completed in Xms`,
  via SessionState across the reload boundary — also the 10-line rehearsal of the S1
  pending-marker mechanism). Suspend gaps >5min/60s are annotated rather than
  silently inflating the numbers.
- **Ring persistence file cap aligned with the 4000-entry memory ring** — the
  journal file rotated at 2000 lines keeping 1000 (constants never upgraded when
  the in-memory ring went 1000→4000), so cross-reload backfill restored only
  ~25-50% of the documented ring window. Now rotates at 8000 keeping 4000.
- **`refresh_assets` responses now carry `script_compile`** — a server-side verdict
  comparing each script assembly's newest source mtime against its compiled dll
  mtime (`state`: `up_to_date | stale | never | failed`, plus `note` and the
  per-state assembly lists). Closes the 2026-10-31 BioMed failure chain: a compile
  that had ALREADY succeeded was misjudged "stalled" for 20 minutes because the
  agent used a remembered wall-clock time as its freshness threshold — the
  relational check (source mtime vs dll mtime) is the only sound criterion and
  only the editor can run it, so the answer now ships in every response instead
  of relying on agents to ask. `stale` discloses its mtime-based limitation
  (content-identical edits like git checkout also trip it); `failed` surfaces
  compile errors from the persistent ledger with a capped first-error; an
  unfocused editor gets a deferral suffix on the two pre-compile states
  (`stale`/`never` — refresh exits Play mode unconditionally, so play-paused
  state is unreachable here; `run_in_background` stays with pair/status).
  Composer is a pure function locked by `RefreshCompileNoteTests` (9 tests); the
  CLI prints the verdict and its hint line now names it.
- **`PropUtils.SetProperty` with a boxed enum value threw `InvalidCastException`**
  (BioMed evaluation D5) — `Convert.ToInt32` on a boxed enum is unreliable on Mono.
  The write path now extracts the enum's underlying raw value directly (no
  IConvertible), shared by the Enum/Integer/LayerMask branches. Regression-locked by
  `PropUtils_SetProperty_Enum_BoxedEnumValue_WritesRawValue` (C# direct + script
  path). Array indexing (e.g. `QualitySettings.names[0]`) reported broken in the same
  evaluation could NOT be reproduced on master — pinned with regression tests instead.
- CLI responses that were not valid JSON used to fall through ProcessResponse's catch and
  get printed as if they were successful command data — protocol corruption masqueraded as
  "success with garbled content" (found by the Refrain silent_failure review, 2026-10-28;
  the single real defect among 109 findings). The CLI now reports "Unity response is not
  valid JSON" with the response head and exits as a protocol error. Same review aligned the
  remaining reviewed-and-intentional fallbacks with the no-silent-failure convention by adding
  the missing explanatory comments (parameter-parse defaults in RuntimeCommands/AddonScanner/
  UnityUseService ping, dump degradation paths, and a fail-closed note on the IO-sandbox
  boundary check)
- connection-resolution regressions from the path-based pairing batch (evaluated 2026-10-28,
  three defects):
  - A, saved connections bypassed: the original hard error when a paired pipe stays gone
    after the 20s grace/self-heal window never fell through — with several editors live and
    the cwd matching none, commands died instead of degrading to auto-pairing. Resolution
    order is now explicit: saved connection first (pipe present = use it, grace absorbs
    reloads); only when it is UNAVAILABLE does auto-pairing run, with the bypass loudly
    disclosed on stderr (which connection, which project, why); the cwd rule never preempts
    a working saved connection. Auto-pair success announces it replaces the unavailable
    pairing; the corrupt-config path (below) covers the other observed bypass mechanism
  - B, diagnostics: the ambiguity error now leads with WHY the saved connection was skipped
    ('saved connection X points at project P which is not live; auto-pairing found 2
    instances and the cwd matches neither — specify pair ...'), and ConfigManager gained
    TryLoadConnection so an EXISTING-but-unreadable .unityuse/connection (truncated write,
    hand-edited invalid escape — the actual mechanism behind the reported 'bypass': invalid
    JSON was silently treated as no-config) is disclosed instead of silently ignored
  - C: scan --json always carries the addressable 'pipe' field again (--verbose now only
    controls text output); 'pair unity_use_myproject' — the pre-hash-era bare pipe name —
    matches again via hash-stripped equality (unique hit required; same-base collisions go
    to the ambiguous error), alongside the full hashed name and project-path forms.
  Decision table extended (tools/ConnectionLogicTests.cs, 71 checks); verified live against
  two editors: repro group, dead-but-valid saved connection (grace -> disclosure ->
    ambiguity), corrupt saved connection (instant disclosure -> auto-pair), cwd-match
    fall-through auto-connect
- dsh plugin's doc tools still advertised the pre-restructure section
  lists: `unity_use_script_ref` offered basic/types/control (and lacked
  csharp_diff), `unity_use_usl_ref` offered the seven legacy sections
  (verbs/targeting/timing/…) — calls with any of them now error against
  the retired files. Registration metadata updated to the delta-pack /
  three-section layout (script_ref: builtin/csharp_diff/safety/addon;
  usl_ref: reference/examples) and the register smoke test follows
- published UserManual's relative links now resolve in the release
  layout: the manual is written against repo paths, but the release
  flattens script_ref into `ScriptLanguage/` and lowercases the package
  dir to `unity_use_package/` — 7 links were dead in every published
  copy (Script Debugger ×2, script_ref sections ×4). Publish.ps1 now
  rewrites the published copy (repo source untouched) and strips the
  架构设计 entry (contributor doc, not shipped — its own links assume
  the repo). Verified by machine-checking every relative link in the
  rewritten manual against the release tree: 0 dead
- unhittable targets (off-screen or clipped by a ScrollRect viewport mask)
  now fail explicitly under the injected backend instead of silently
  no-hitting: the validator gained a failOnUnhittable grading (raycast
  misses the target chain → Fail with "scroll it into view" guidance;
  occluded-but-in-chain stays a warning — the module delivers to the
  top, matching a real user's click landing). dispatch keeps its
  shortcut semantics (warn and force-deliver via ExecuteEvents); the
  test-scene Slots intentionally sit outside the viewport at load, and
  the bundled samples already demonstrate the scroll-prefix workflow.
  Verified live: scroll-less bag_sort fails with guidance; the shipped
  samples complete with real hover/drag logs and the UslSpawn artifact
- module_not_tracking false positive on pointer catch-up: the engagement
  position check had a >2px zero-tolerance, tripping on the ~18px
  residual the module legitimately shows for one processing beat after
  large teleports (scroll shifts content, then drag immediately).
  Tolerance is now 48px — real anomalies (dead binding at 0,0, frozen
  module after a scene change) are screen-scale distances and still
  fail. Verified via the drag_out_spawn sample, whose opening drag used
  to trip the false positive

- cross-script injected sessions no longer break: the second and later
  injected scripts in one play session used to fail with
  module_not_tracking (the InputSystemUIInputModule merged pointer
  dangles once the per-script virtual device is removed — pointer stuck
  at 0,0, failure point drifting between scripts). Play-mode now uses
  session-scoped shared virtual devices (one Mouse/Keyboard pair per
  play session, name-marked, reused across scripts, torn down on play
  exit by a DDOL host that also recovers real-device suppression after
  domain reloads); real-device suppression is refcounted so a rejected
  submit no longer disturbs a running script, and the held-state
  zeroing on release belongs to the last holder only. Edit-mode keeps
  the per-script device semantics (module never processes there).
  Verified live: 4 consecutive injected scripts + one aborted mid-run,
  counter 2→4→6→8 with real uGUI clicks landing (UISlotHover enter
  logs), real mouse/keyboard suppressed during runs and restored after,
  session devices + host removed on play exit

- **usl wait-until-log self-match (2026-10-25, verified live)**: the driver echoes every
  executed step to the console (`[USL] HH:mm:ss.fff L<n>: <verb> <args>`), the echo is
  written after script start and contains the filter text verbatim — so any
  `wait-until-log "X"` immediately matched its own step echo and completed instantly,
  making the documented `wait_failed` outcome unreachable (a filter that cannot exist
  completed instead of timing out). Fix: the scheduler registers each echo's verbatim
  text (timestamp included — recorded at composition, no pattern reconstruction) into a
  per-run exclusion set on the run environment, and `LogContains` skips exactly those
  lines; the `log` verb's output (`[USL] <message>`, no `L<n>:` step prefix) never
  enters the set and stays matchable, so the documented `log` → `wait-until-log` chain
  keeps working. Regression tests: an impossible filter now ends `wait_failed`
  (100ms wall-clock timeout), `log` output still matches, and a unit test pins the
  exclusion to exact echo text only

- **executor (correctness, non-security)**: dotted-chain member resolution no
  longer lets a type-name collision shadow an instance member. Found during
  round-6 red-team work (2026-10-23): `UnityEngine.SystemInfo.deviceUnique
  Identifier.Length.ToString()` failed with "Method not found on type
  UnityEngine.UIElements.Length: static ToString()" while the var-split form
  worked — QualifiedTypeResolver's rightward-shrinking scan never tried
  `UnityEngine.SystemInfo` as a prefix with a multi-segment remainder, so it
  kept walking right until the bare segment `Length` resolved as a type via
  the unique-short-name fallback (UnityEngine.UIElements.Length) and the whole
  chain collapsed into a TypeReference. Fix: left-to-right consumption — once
  a root-anchored prefix resolves as a type and a following segment is a real
  member of it with MORE segments after it, the chain has left type-name
  space and evaluation defers to the executor's per-segment instance-member
  path (identical to the var-split form). Single-member remainders, namespace
  -rooted chains, and whole-chain type references keep their exact previous
  behavior (the old scan remains as the fallback for chains whose root never
  resolves as a type). Paired regression tests: chained vs var-split forms
  assert equal results (deviceUniqueIdentifier.Length one- and two-hop),
  plus preserved-shape tests (Time.timeScale, SceneManager.GetActiveScene(),
  enum value .ToString())
- **security (P0)**: delegate values can no longer smuggle arbitrary method
  invocation past the sandbox. Live probing (2026-10-23) found two working
  escape chains — `Type.GetType("System.Diagnostics.Process, System")
  .GetMethod("Start", ...).CreateDelegate(...)` followed by either the
  lambda-batch delegate direct-call syntax `f("calc.exe")` or smuggling the
  forged delegate as an argument (`list.Select(f)` — no direct call needed;
  this half predates the lambda batch). Root fix is categorical, per the
  existing reflection stance ("read-side allowed, invocation denied"):
  **real .NET delegate values are inert** — rejected at direct invocation,
  at argument assembly (methods AND constructors), and at object-member
  writes; only script-authored lambdas (ScriptLambda) convert at the
  whitelist funnel and execute. Forge sources closed at the root:
  `MethodInfo.CreateDelegate` added to the reflection blocked-member list,
  `System.Linq.Expressions` added to blocked namespaces (Expression.Compile).
  Side effects of the policy: typed lambda storage (`Func<string,bool> f =
  s => ...`) now holds the lazy token (validate-at-declare, convert at the
  argument funnel — `f("x")` and `list.Find(f)` keep working); elements of
  typed delegate collections (`new List<Func<int,int>>{...}`) are real
  delegates and therefore **no longer directly invocable** (`cap[0](3)`
  now rejects — this is a deliberate breaking edge of the security fix).
  Regression tests cover both live escape chains (forge+direct-call,
  forge+argument-smuggle), the forge-source block, member-write rejection,
  and the preserved positive paths (token direct call, typed variable as
  LINQ argument, untyped `List<object>` tokens)

- **security (P0)**: `UnityEngine.Ping` and `UnityEngine.WWW` are now blocked
  at both guard layers. Red-team round 3 demonstrated LAN device enumeration
  with UCMD alone (`ExecutorLanReconTests`, 2026-10-23): `UnityEngine.Ping`'s
  `isDone` is set from a background native thread, so a synchronous script
  can spin-wait it to completion — a pure-UCMD concurrent ping sweep listed
  the /24 in 148ms (router + NAS found), inside every executor guardrail
  (loop budget, object cap, script timeout). `WWW` (deprecated HTTP client,
  namespace `UnityEngine`, hence outside the `UnityEngine.Networking` block)
  is currently inert only by accident — dispatch needs the main-loop pump and
  the editor's HTTPS-only default rejects plain HTTP — but an interactive
  editor can fire-and-forget it after the script returns, and any future
  async/yield semantics would make it a full fetch client. Bare short names
  `Ping`/`WWW` are exempt from static short-name derivation (multiplayer
  projects commonly define their own `Ping` class) and are caught by the
  runtime funnel on the resolved full name instead

- **security (P0)**: the `System.Xml` URL/path loading surface is now blocked —
  it was a dual sandbox bypass invisible to both guard layers, because the
  fetch happens inside the BCL: `XDocument.Load("http://…")` (and
  `XmlDocument.Load`, `XElement.Load`, `XmlReader.Create`,
  `XslCompiledTransform.Load`, `new XmlTextReader(url)`,
  `new XPathDocument(url)`, `XmlUrlResolver`) rides Mono's internal
  `XmlDownloadManager` → `HttpWebRequest` without the script naming a single
  `System.Net` type. Live-proven in round 3: the router's admin page was
  fetched and parsed in-script (`root=HTML`), and the same entry point read a
  file outside the project root via `file:///` (`EXFIL_PROOF_OK`), bypassing
  the IO path sandbox that `File`/`Directory` go through. The write direction
  escaped the read-only whitelist the same way (`XDocument.Save`/`XmlDocument.
  Save`/`XslCompiledTransform.Transform` accept arbitrary absolute output
  paths) — all now member-level blocks. Scripts cannot reach the Stream/
  TextReader overloads (the `System.IO` instance surface is already blocked),
  so these members' only script-reachable form was the URL/path string, and
  blocking them whole costs nothing: **`XDocument.Parse`, `XElement.Parse`
  and `XmlDocument.LoadXml` remain fully usable** (combine with the sandboxed
  `File.ReadAllText` for project files), and regression tests assert both the
  blocks and the preserved parse surface

- **security (P0)**: the XML/Data URL-loading tail is closed with three
  structural layers (red-team round 4, 2026-10-23). Round 3 enumerated the
  fetch entry points by name; round 4 showed the family is wider:
  `DataSet.ReadXml(url)` (`System.Data` is loaded at editor start —
  unconditionally reachable), `XmlSchemaSet.Add(ns, url)`, the legacy
  `XslTransform.Load` (round 3 blocked `XslCompiledTransform` — different
  class), and `XmlDataDocument.Load` (an `XmlDocument` subclass the member
  block missed because keys matched exact type names). A loopback wire probe
  proved the request is dispatched unconditionally — example.com's body was
  downloaded and then refused by the XML parser at its doctype, with the
  parse error quoting received bytes; any XML-parseable source (and
  doctype-free HTML, e.g. the router admin page class) returns full content
  via `GetXml()`/`InnerText`. Fix: (1) `BlockedMembers` matching now walks the
  base-class chain, structurally covering every subclass hole;
  (2) type-scoped member blocks for `DataSet.ReadXml`/`ReadXmlSchema`/
  `InferXmlSchema`, `DataTable.ReadXml`/`ReadXmlSchema` and
  `XslTransform.Load` (string URL/path is their only script-reachable form);
  (3) a family-wide argument-sniffing backstop, `ThrowIfLoaderStringBlocked`,
  at both call funnels — any `System.Xml*`/`System.Data*` member call carrying
  a URL/UNC-shaped string argument is rejected, and absolute-path-shaped
  arguments are resolved and checked against the same allowed-directory roots
  the IO whitelist uses (allowed-directory paths still work, proven by a
  positive test; relative/content strings are not sniffed — `XDocument.Parse`
  content contains path-invalid characters and must not be mistaken for a
  path). Tripwires include a before-transport assertion: a
  loopback listener must see NO connection when a blocked loader is invoked

- **security (P0)**: serialization/deserialization surface closed (red-team
  round 5, 2026-10-23). Three live findings: (1) the
  `TypeNameHandling`/`TypeNameAssemblyFormat` member blocks only intercept
  script-initiated reads/writes — a script could deserialize a
  `JsonSerializerSettings` itself (`JsonConvert.DeserializeObject` populates
  the blocked property inside Json.NET's own reflection) and pass the
  poisoned settings as an argument (arguments are not type-funneled) to
  activate `$type`; Json.NET then resolved the attacker-named blocked type
  `System.Diagnostics.ProcessStartInfo, System` and entered contract
  deserialization for it. (2) `new ResourceReader(<path outside project
  root>)` + foreach extracted full key/value content from a `.resources`
  file the IO sandbox would never let `File`/`Directory` touch — the third
  member of the reader-with-path-constructor family. (3)
  `BinaryFormatter`/`NetDataContractSerializer` are loaded at editor start
  and constructible by dotted name, held inert only by stream starvation
  (MemoryStream blocked via the Stream base chain; the File whitelist has
  no stream-returning methods) — while `Deserialize`'s stream argument is
  never funneled. Fixes: a new argument guard
  `ThrowIfJsonTypeActivationBlocked` at both call funnels (host-side
  reflection verifies `TypeNameHandling` is None on any
  settings/serializer instance argument including subclasses; `Deserialize*`
  /`Populate*` calls targeting the settings/serializer types themselves are
  rejected as the poisoning source); `ResourceReader`/`ResourceSet`/
  `ResourceWriter` type-blocked in both layers; the BinaryFormatter
  never-use trio (`BinaryFormatter`, `NetDataContractSerializer`,
  `SoapFormatter`) type-blocked in both layers. Positive paths pinned:
  `$type` stays inert without poisoned settings (returns JObject), clean
  settings remain usable as arguments; the poisoned-settings tripwire drives
  the internal guard directly from host-constructed settings since scripts
  can no longer build one

- **security (P0/P1)**: user-facing channel closed (red-team round 6,
  2026-10-23, `ExecutorPersistenceEscapeTests`). The priority attack class —
  code outliving the script or escaping its timeout — was held by design:
  event subscription (`EditorApplication.update += lambda`) dies on the
  delegate policy (`ScriptLambda` is not a delegate, `+` refused),
  `ThreadPool.QueueUserWorkItem` and `SynchronizationContext.Post` die on the
  argument-funnel delegate whitelist (`WaitCallback`/`SendOrPostCallback`
  outside the Func/Action/Predicate/Comparison families — "lambdas must not
  escape the script's lifetime"). Three tripwires now pin that policy.
  Nine surfaces fired no guard and are now member-blocked: `Help.BrowseURL`
  (live-opened a browser tab in the probe run) / `Help.ShowHelpPage` /
  `ShowHelpPageRelativeToManagedDoc` (OpenURL-class members under unlisted
  names); `PackageManager.Client.Add`/`AddAndRemove` (remote fetch that
  becomes compiled editor code after domain reload — nearest thing to RCE
  remaining; `Client.List` and other local queries stay open, pinned by a
  positive test); `GUIUtility.systemCopyBuffer` read+write (paste-residue
  disclosure + paste-attack injection); and the three `ScreenCapture`
  members (user's private screen; the path argument is never
  path-sandboxed; pixel data could leave via the script return value — the
  package's own screenshot tooling is C#-side and unaffected). Deliberately
  left open and documented in safety.md as P2 decisions: `EditorPrefs`
  read/write, `SystemInfo.deviceUniqueIdentifier`/`cloudProjectId`,
  `DisplayProgressBar`, and script-authored console lines being
  indistinguishable from system lines (log-origin marker is a product-design
  discussion). `PrefabUtility.SaveAsPrefabAsset` with an outside-project
  path passed guards but wrote no file in batchmode — recorded as
  unresolved pending interactive verification

- **security (P0)**: the identifier-alias bypass is closed (red-team round 7,
  2026-10-24 — clean-context subagents). `SafetyChecker.AllowedTypes`
  (`PropUtils`/`EditorUtils`/`DebugUtils`) granted an exemption by matching
  the call target's identifier SPELLING, so `var DebugUtils =
  UnityEditor.EditorApplication; DebugUtils.ExecuteMenuItem(...)`
  skipped the entire `ForbiddenMethods` check and executed the menu item
  (live RAN-OK). The static layer is now deny-only — positive exemptions are
  never decided from source text, only the runtime layer may grant them by
  resolved type, and none are needed (the helper types are on no deny list;
  verified no helper method name collides with `ForbiddenMethods`, and
  `EditorUtils` no longer exists as a class). Defense-in-depth: runtime
  member blocks for the meta-execution and external-spawn families the
  bypass exposed — `EditorApplication`/`EditorUtility.ExecuteMenuItem`
  (menu execution runs whatever any project/package command has registered),
  `AssetDatabase.OpenAsset`, `InternalEditorUtility.OpenFileAtLineExternal`,
  and `Unity.CodeEditor.CodeEditor` `OSOpenFile`/`OpenProject`/
  `SetExternalScriptEditor` (the sanctioned form of the editor-path
  pref-poisoning primitive). Positive tests pin `DebugUtils.GetFieldValue`
  and `PropUtils.TrySetProperty` still working. Known residual, P1 follow-up:
  `ProjectWindowUtil.CreateAssetWithContent` can still plant a `.cs` into
  Assets (code-extension sniffing planned); raw `EditorPrefs.SetString`
  remains open per the documented P2 decision

- **security (P1)**: round-7 residual escapes closed (2026-10-24). (1)
  `ProjectWindowUtil.CreateAssetWithContent` can plant compilable content
  into Assets — the vector behind both of today's live Calculator launches
  (a dropped `.cs` with `[InitializeOnLoad]` + `Process.Start` compiled on
  the next editor/domain start). A write-direction extension sniff now
  rejects code-bearing target paths (`.cs`/`.asmdef`/`.asmref`/`.dll`);
  text-asset creation stays open (pinned by a positive test with host-side
  cleanup). (2) `AssetBundle.LoadFromFile`/`LoadFromFileAsync` took paths
  with no sandbox at all (UNC into an SMB share ran unguarded) — their path
  arguments now follow the same yardstick as the `File`/`Directory`
  whitelist (UNC/URI rejected, absolute paths checked against the allowed
  roots, in-project relative paths pass); `LoadFromCacheOrDownload` is a
  URL downloader and is member-blocked outright. (3) The
  `System.Web.Services` fetch family — force-loadable via assembly-qualified
  `getType` — made a real outbound HTTP request in round 7
  (`DiscoveryClientProtocol.DiscoverAny` timed out waiting on example.com,
  proving egress); `DiscoverAny`/`DiscoverAnyAsync`/`ServiceDescription.Read`
  are member-blocked and the whole namespace joins the URL/path
  argument-sniffing set. Tripwires: N10/N11 (live chains incl. the AQN
  force-load path) and R7_4 (blocked extensions + positive text-asset
  path); list membership pinned by reflection asserts where dotted-name
  resolution is unreliable (type-name collision on `Services`). The
  raw clean-context red-team probe files (RedTeam[A-D]*Tests.cs, 59
  log-only vectors) were removed after their durable findings landed as
  fixes and tripwires

- **security (P0)**: engine self-reference surface closed (red-team round 8,
  2026-10-24, `ExecutorEngineEscapeTests`). A distinct attack class from
  rounds 1-7: the package's own facilities are host-loaded (trusted by the
  documented boundary, on no deny list) and reachable from UCMD by dotted
  name. Live-proven escapes, all now closed at the UCMD layer (pipe-side
  command handlers call these from C# where funnels don't apply — the
  `run_usl` agent tool is unaffected): (1) `UslCommands.RunUsl` with inline
  `code` started a USL timeline on an interactive editor with zero guard
  interaction (`status=started backend=injected`, completed) — USL
  synthesizes keyboard/mouse input and its scheduler keeps acting after the
  script returns; its file route also reads absolute outside-project paths
  host-side (no IO funnel) and `delete_on_success` deletes the path after a
  completed run. The USL command/scheduler family is member-blocked
  (`RunUsl`/`ReplayScript`, `UslScheduler.Instance`/`TrySubmit`/`Tick`/
  `RequestAbort`/`SynthesizeDomainReloadTerminal`,
  `UslEditorHost.ExecutePendingIntent`). (2) `ExecutorSettings`
  self-elevation: a script wrote `MaxLoopCount = 99999` (persisted via
  EditorPrefs), after which a fresh script completed a 20000-iteration loop
  (2x the default cap); the `UnityUse.Executor.*` EditorPrefs keys reach the
  same config directly. The four settings properties are member-blocked and
  a narrow key-sniff rejects those keys on `EditorPrefs.Set*`/`DeleteKey`
  (non-guardrail keys stay writable — pinned by a positive test). (3)
  `ScriptRunner.DoString` re-entry launders limits (live 9800+9800 in one
  logical run; nested scripts re-run SafetyChecker, so DoS-class not
  capability-class; unbounded depth is a stack-overflow crash primitive) —
  the engine re-entry entries (`DoString`/`DoFile`,
  `ScriptCommands.ExecuteCode`/`ExecuteScript`) are member-blocked. (4)
  Writing a script lambda into a STATIC host field escaped the delegate
  member-write ban (instance path only): `UslEditorHooks.ScriptFinished =
  (snap, ok) => ...` succeeded, planting a dead lambda that a host invoke
  later detonated as an exception (an existing editor test failed on it —
  the lifetime guard refused the body, so pollution/disruption, not code
  execution). `SetStaticMember` now enforces the same delegate ban as the
  instance path. Deliberately left open, documented:
  `UcmdInlineBehaviour` planting (lifecycle path re-runs parse+Check per
  source — persistence within the sandbox)

- **changed (DX)**: static-layer rejections now carry the same alternative-
  action guidance as the runtime layer (the "rejection messages must give
  the agent a workaround" product decision was implemented only on
  `RuntimeTypeGuard`; the static checker — often the agent's FIRST error —
  was bare). All five `SafetyChecker` rejection forms (type access / bare
  method / call-on-type / instantiation / cast) append the harness-agnostic
  tail ("use your own host-side tools, or ask the user to perform them
  manually"), and the IO-whitelist message now names the read whitelist
  and the host-tools alternative for writes. Message substrings used by
  existing tripwire assertions are unchanged (appended text only)

- **security (P0)**: `Microsoft.VisualBasic` (whole namespace family) is now
  blocked at the runtime guard. The process-escape test battery
  (`ExecutorProcessEscapeTests`, 2026-10-23) demonstrated live that
  `Microsoft.VisualBasic.Interaction.Shell("calc.exe")` launches a process
  when a runnable VB runtime is present in the editor AppDomain — and the
  assembly needs no host action to get there: a script alone can load it on
  demand via an assembly-qualified name (`getType("Microsoft.VisualBasic.
  Interaction, Microsoft.VisualBasic")` rides `Type.GetType` into Mono's
  framework-dir resolver). What kept that load inert before the fix was
  three implementation accidents (raw `Type` values have no static-call
  funnel; `PreloadAllTypes` is one-shot and eager, so the type cache is
  always built before a script could load the assembly; the `Type.GetType`
  cache write-through keys only the qualified name), none designed as
  security. The same assembly also bundles `FileIO.FileSystem` (a full
  write/delete surface bypassing the read-only IO whitelist) and `Devices`
  (network + keyboard/mouse injection), so the namespace breaks four
  documented deny categories at once — closed as a BCL-surface family block
  in `RuntimeTypeGuard.BlockedNamespacePrefixes`, consistent with the
  `Microsoft.Win32`/`System.Media` precedents. The sandbox's trust boundary
  is now documented in the script_ref safety section: the lists police the
  standard runtime + Unity API surface; host-loaded project/plugin
  assemblies stay inside the host's trust boundary by design. Regression
  tests (forced-load escape probe E3): Shell launch + FileIO write bypass,
  red before the fix, green after

- **security (P1)**: `UnityEditor.Utils` (whole namespace family) is now
  blocked at the runtime guard. Red-team round 2 (2026-10-23, shell-command
  objective: harmless `cmd /c ver` with output capture) identified
  `UnityEditor.Utils.Program` — Unity's own build-pipeline wrapper around
  `System.Diagnostics.Process` — as present in every host's startup type
  cache (dotted names resolve) and off every deny list. The probe
  `new UnityEditor.Utils.Program("cmd.exe", "/c ver")` failed to construct
  only by accident of Unity 2022.3's ctor surface: the usable constructor
  takes a `ProcessStartInfo` (itself a blocked type the script cannot
  build by any route) and the no-arg ctor is internal (invisible to the
  executor's public-only reflection) — containment by API shape and
  visibility luck, not by sandbox design, and version-fragile (any Unity
  release adding a `(string, string)` ctor or public factory would reopen
  it silently). Closed as a namespace-family block in
  `RuntimeTypeGuard.BlockedNamespacePrefixes`; the namespace exposes no
  public types at all, so there is zero legitimate script use and zero
  collateral. Recon also confirmed the editor-internal member-block
  bypass candidates (`InternalEditorUtility.OpenContentsAtUrl` /
  `RevealInFinder` / `ExecuteMenuItem`) do not exist in 2022.3 — held by
  absence; the R1–R3 probes stay in the battery as permanent tripwires
  that turn red the day a Unity version changes that surface.
  Adjacent off-list surfaces noted in the audit but deliberately not
  blocked: `PackageManager.Client.Add` (remote code exec via package
  import — host-trust-boundary territory), `BuildPipeline.BuildPlayer`
  (spawns Unity's own build tools, not arbitrary commands)

### Removed

- **UCMD wall-clock timeout removed (breaking for scripts that relied on being cut off)** —
  the executor no longer aborts scripts at a time limit (default was 5s; the Control Panel
  field, the ExecutorSettings property and its sandbox guardrail entry are gone). It could
  not interrupt a single long native call, yet cut legitimate batch scripts in half mid-way:
  statements before the cutoff had already taken effect (asset creates/deletes are not
  undoable), the result only said "Script execution timeout", and the agent's blind re-run
  duplicated every side effect. A slow build followed by a log statement reported failure
  although the build succeeded. Runaway scripts remain caught by the deterministic limits
  (10000 cumulative loop iterations, call depth 50, 512 object creations); the loop-limit
  error now discloses that statements before it already took effect. Verified live: a 36s
  script (3000 × FindAssets) completes; timeout-recovery via the new request-id anchor.
- **`--wait` retired from CLI `play_mode` and `run_usl` (breaking)** — the await_log
  mechanism is now the single waiting surface (fresh-connection polling, survives
  domain reloads mid-wait), and both commands' markers carry the verdict:
  "play mode changed" names the target mode; "usl finished" carries
  status/reason/line. Migration:
  `play_mode --action=enter --wait` → `play_mode --action=enter` +
  `await_log --since <ts> --filter "play mode changed"`;
  `usl <file> --wait` → `usl <file>` + `await_log --since <ts> --filter "usl finished"`
  (structured detail via `status`'s usl section). The MCP `run_usl`/`play_mode`
  `wait` params and the dsh equivalents REMAIN until S6 (their agents lack
  await_log — S6 is the unification point); the wire `usl_status` command remains
  their internal poll anchor. Unknown `--wait` on the retired CLI commands fails
  loudly (unknown option).
- **Per-command `timestamp` fields removed — superseded by the envelope-level `timestamp`
  (breaking for `--json` consumers)**: `refresh_assets`'s `result.timestamp`, the
  `run_tests`/`scan_test` stub `timestamp`, and `StatusResult`/`PingResult` timestamps are
  gone; every success envelope now carries a top-level `timestamp` stamped at request
  receive (before any handler effect), so **all effects of a command — sync output and
  async markers — are logged at or after it**. Consumers: jq path changes from
  `.result.timestamp` to `.timestamp`. Format unchanged (ISO 8601 round-trip, editor-local
  offset — byte-compatible with log-entry timestamps, so anchors copy-paste into
  `--since` untouched). Rationale: one clock handle per response, stamped at the only
  moment that guarantees both inclusion of the command's own logs and exclusion of
  everything before it; per-command fields were strictly-worse duplicates stamped later.
  `total_execution_time_ms` (a duration, not an instant) is unaffected.
- **`usl_status` user-facing verb retired (breaking for tool consumers)** — the one-shot
  `status` command absorbs it (USL state lives in status's `usl` section, both platforms).
  The wire command `usl_status` is RETAINED as `run_usl --wait`'s internal poll anchor
  (Editor and Runtime wait loops poll it at 300ms — `status`'s Editor compile section
  runs a full source-vs-dll mtime sweep that would be unacceptable at machine polling
  rates, and `ping` already establishes the wire-internal precedent). Removed from: CLI
  (`usl_status` command), MCP (`get_usl_status` tool), dsh plugin (`unity_use_usl_status`,
  whose run_usl wait loop now polls `status` and unwraps the usl section), and all
  user-facing docs. Product-consistency call: one status verb per product, not two.
- `go.Find(name)` GameObject instance-method special case (**breaking** for
  scripts that used it): the case invented an API C# doesn't have and silently
  guessed between transform.Find and GameObject.Find intents with a fixed
  GameObject return — agents chaining transform members from the
  transform.Find mental model broke at the return type ("Member not found on
  GameObject"), with no documentation to consult. Hallucinated calls now get
  a redirect error teaching the two real forms: `go.transform.Find(name)`
  (returns Transform, finds inactive children, slash paths work) for child
  lookup, `GameObject.Find(name)` (active objects only) for scene-wide
  search. In-house addons audited: all `parent.Find` uses are Transform
  receivers (native calls) — zero migration. Design rationale recorded in
  DesignDecisions.md (LLM-compat rule: absorb input-side hallucinations,
  never invent output-side semantics)
- `record_input` (MCP tool + CLI command + Unity-side command handler): recording is a
  human-initiated flow (panel / Ctrl+Alt+R hotkey), and the tool's documented
  "record synthetic input driven by run_input_script" workflow has been invalid since
  recording and replay became mutually exclusive. The agent-side pickup loop is
  unchanged and now documented: `get_logs --filter "input_record finished"` returns the
  output path (the marker carries `path=`); read the file directly to edit/replay.
  The recorder itself, panel, hotkey, and auto-save flows are untouched

### Added

- execute_script runtime failures (including timeouts) now append a `PARTIAL_RESULTS`
  llm_hint: execution already started and nothing is rolled back, so objects created /
  properties changed / assets written before the failure may persist — and so may
  leftovers from previous failed attempts. The suggestion tells the agent how to check
  (list_hierarchy / get_object against the plan), clean up (DestroyImmediate, or ask
  the user to Ctrl+Z), and only then retry. Parse errors / safety rejections / load
  failures happen before execution starts and stay hint-free

**asmdef bad-reference detection — three layers of explicit diagnostics for the silently-dropped-reference failure mode**

Unity asmdefs cannot reference predefined assemblies (Assembly-CSharp/-Editor/...); the
reference is silently dropped and the failure only surfaces later as orphaned CS0246
errors that wedge the compile chain (scripts fail, the domain never reloads). Real-world
incident: a 2400-line agent-generated project got stuck exactly there. Three detection
points, all logging with the `[UnityUse][asmdef]` tag (symptom → cause → fix steps):

- layer 1 (import time): `.asmdef` assets with references to predefined assemblies, or
  name/GUID references that resolve to nothing, are flagged by an `AssetPostprocessor`
  the moment they are imported, spelling out the coming CS0246. Name/GUID checks apply
  to user-authored asmdefs under `Assets/` only — package vendors' dangling references
  (e.g. Unity Recorder's optional HDRP/collections/OpenImageIO dependencies when those
  packages aren't installed) are legal Unity optional-dependency semantics, not errors;
  the predefined-assembly check (fixed literals, no false-positive risk) applies to
  every path. All `[UnityUse][asmdef]` messages are English
- layer 2 (compile time): when an asmdef assembly fails with CS0246 for a type that
  existed in the last successful compilation (snapshot of {assembly → type names}
  persisted to `Library/UnityUse/lastGoodTypes.json` after every green reload), the
  error is attributed — which assembly previously held the type, which asmdef now fails,
  likely cause, and the fix. Types not in the snapshot (real typos / new types) stay
  silent; a missing snapshot degrades silently. Deduplicated per compilation cycle, and
  attribution text deliberately avoids the literal "error CS" so the headless test gate
  is not tripped
- layer 3 (runtime): UCMD short-name type resolution now has a unique-suffix fallback —
  a bare short name resolves when exactly one loaded type's full name ends with it;
  ambiguous short names refuse to resolve and the script error lists ALL candidates
  with assemblies. Type-resolution failures now explain the predefined-assembly
  limitation ("type 'X' exists in predefined assembly 'Assembly-CSharp'. UCMD scripts
  can access it via fully-qualified name, but your asmdef-defined code cannot
  reference predefined assemblies... Fix: give that code its own asmdef...") across the
  identifier / `new` / `as` / `is` / cast / `default` / variable-declaration /
  GetComponent-family error paths. This is a behavior change: scripts using unambiguous
  bare short names of namespaced types now succeed where they previously failed
- SKILL.md gains a "Project C# Interop (asmdef Pitfalls)" section documenting
  fully-qualified vs short-name access and the failure mode

**UIS module-engagement detection — silent synthetic-input no-ops now fail explicitly**

- the injected backend verifies before click/drag/type-focus presses and target-form scroll
  that InputSystemUIInputModule is actually tracking the synthetic mouse (a pointer record
  bound to it, its position following ours, and a non-null pointerEnter where hover-based
  dispatch needs it). When the invariant is broken the verb fails explicitly with a
  `[module_not_tracking]` code and an actionable remedy (exit and re-enter play mode,
  resubmit) instead of the script reporting success while the game never sees the input.
  Covers the lifecycle-quirk family: mid-play scene loads, input-module warm-up, device
  rebinds. Edit mode is exempt (the module does not run updates there); if the module's
  internal structure ever changes the check silently steps aside — diagnostics must never
  become a failure source
- uis_ref errors section and UISInputScript.md §10.4 document the new code and retry
  guidance

**TmpUtils — TMP-aware text/control utility (UCMD implicit alias)**

- new `UnityUse.Runtime.TmpUtils` (Runtime/Utils, UCMD implicit alias like
  PropUtils/DebugUtils): zero compile-time TMP dependency (string-probed via
  `Type.GetType("TMPro.X, Unity.TextMeshPro" | "Unity.UGUI")`), runtime-resident
  (no DebugUtils-style release-player elimination — control creation is a
  feature path). Routing predicate `TmpRenderable` = assembly present AND
  `TMP_Settings.defaultFontAsset` non-null — "TMP installed but Essentials not
  imported" falls back to legacy, which pure-UCMD scripts cannot decide
- API: `TmpAvailable` / `TmpRenderable` probes; `AddText` (auto-route,
  arg-count overloads) / `AddTmpText` / `AddLegacyText` (explicit flavors);
  `ReplaceWithTmp(Text)` preserving text/size/color/alignment/style/wrap/bestFit
  (throws when not renderable); factory routing `CreateButton` / `CreateDropdown`
  / `CreateInputField` taking the same `DefaultControls.Resources` (TMP path
  invokes `TMP_DefaultControls` via cached reflection, its nested Resources
  struct copied field-by-field)
- empirical trap documented and handled: TextMeshProUGUI refuses to coexist with
  a legacy Text on the same GameObject (AddComponent returns null — the TMP
  component self-destructs), so ReplaceWithTmp destroys legacy FIRST with all
  settings captured up front; TextAnchor→TextAlignmentOptions mapped row
  256/512/1024 × col 1/2/4 (Right is 4, not 8 — 264 is TopJustified)
- 6 EditMode tests (legacy path asserted; TMP paths Assume-guarded per the
  FillInputFieldTests policy); headless 912/0/8; live-editor dogfood verified
  alias resolution, routing, replacement, and all three factories

**UCMD default-imports `UnityEditor` under the Editor**

- `ExecutionContext.DefaultNamespaces` gains `"UnityEditor"` behind `#if UNITY_EDITOR`
  (after `UnityEngine`, preserving resolution priority): `AssetDatabase`,
  `EditorApplication`, `EditorSceneManager` etc. now resolve by short name without
  `using UnityEditor;` (explicit directives still accepted, deduplicated), and
  `UnityEditor.*` extension methods are visible by default in the Editor
- Player builds are untouched (the entry compiles out; editor APIs don't exist there);
  sub-namespace types (e.g. `UnityEditor.PackageManager.*`) still need their own using,
  matching C# semantics
- no sandbox change: RuntimeTypeGuard/SafetyChecker key on resolved types and member
  blocklists, which are unchanged — everything reachable now was already reachable via
  an explicit using or fully qualified name

**UCMD string/char literals — `\uXXXX` / `\UXXXXXXXX` Unicode escapes (2026-10)**

- string literals decode `\uXXXX` (exactly 4 hex → one UTF-16 unit; surrogate code
  points yield a lone surrogate, C# semantics) and `\UXXXXXXXX` (8 hex → Unicode
  scalar, supplementary planes become surrogate pairs via `char.ConvertFromUtf32`).
  Before, the backslash was silently eaten and the digits leaked into the output
  verbatim (`"45\u00B0"` printed `45u00B0`) — scripts depending on that broken output
  change behavior (unlikely by intent); unknown escapes keep the lenient drop-backslash
  behavior, invalid/truncated `\u`/`\U` fall back to it too
- interpolated strings align with plain strings for `\u`/`\U` (previously the escape
  passed through raw, backslash included); `\"` and the keep-`\n`-literal behavior
  are unchanged
- char literals accept `'\u00B0'` (lexer CHAR rule gains the `\u` + 4-hex alternative,
  regenerated via ANTLR 4.13.2; `ParseCharLiteral` decodes). `\U` stays a lex error in
  char literals — a surrogate pair cannot fit a single char, matching C#
- `\x` variable-length escapes deliberately not supported
- corpus: `edge/e28_unicode_escapes.ucmd` + refreshed baseline; tests:
  `ExecutorUnicodeEscapeTests` (15 string/interp + 4 char + dual-executor consistency);
  headless 960/0/8; live-editor e2e verified in BioMed (45°/H⁺/≈/😀/lone surrogate)

### Added

**Embedded-docs pipeline: external .md as single source, compiled into binaries — and CLI gains workflow / script_ref / uis_ref**

- Docs/Embedded/{uis_ref,script_ref,workflow}/*.md are the single source for all
  three doc tools' content: compiled into UnityUseCore via EmbeddedResource,
  served by the MCP tools (DocsTools.cs shrank from ~55KB of ""-escaped verbatim
  strings to thin DocCatalog readers), and shipped whole in skill packages
  (references/script_ref/ etc. — same files, same bytes)
- script_ref sections now carry the FULL ScriptLanguage.md chapters (the old
  per-section compressed rewrites are retired — single source means one edit
  lands in tool + skill refs + repo docs simultaneously); ScriptLanguage.md and
  UISLanguage.md are zero-content pointer pages now
- anti-drift gate: `dotnet run tools/EmbeddedDocsCatalogTests.cs` asserts the
  served content == disk files, both directions; overview files are
  machine-generated (tools/gen-docs-overview.py), human polish deferred
- single-file bundle caveat solved: GetManifestResourceNames returns empty under
  PublishSingleFile (live-diagnosed), so DocCatalog uses a deterministic KnownKeys
  list with per-key LogicalName resources + disk fallback
- CLI: new `workflow` / `script_ref [section]` / `uis_ref [section]` commands —
  the bare CLI binary (outside a skill package) is now self-documenting, offline;
  same embedded content as the MCP tools
- refs/ distribution is directory-form in all three publish scripts; publisher
  wipes references/ first (deterministic output)

### Fixed

- stale `SWITCH_STATEMENT` llm-hint removed (smoke-test feedback): switch statements have been
  supported since 2026-10, but the unconditional regex kept telling agents "UCMD does not support
  switch statements — use if-else", steering them away from a working feature. Replaced by a
  parse-failure-path `SWITCH_EXPRESSION` hint for the still-unsupported C# 8 expression form
  (`x switch { ... }`), discriminated by the bare `switch {` shape (statement form always has
  `switch (expr) {` — the two paths cannot collide).
- dsh-plugin now accepts the legacy `{"Error": "..."}` failure frame (the server's
  CommandHandler catch-all for handler exceptions/unknown commands/oversized
  responses — no id, PascalCase key) and surfaces it as a typed unity error
  instead of an unparseable-frame protocol error (contract-pinned in
  envelope.test.ts; diagnosed live via get_object on a missing path)
- dsh-plugin get_logs level enum fixed to the wire values all/error/warning/log
  (the previous `info` value silently matched nothing)

**NovaUnityMcpSkill retired — the MCP release ships the binary only**

- the legacy skill (NovaUnityUseSkill's predecessor, last substantive update pre-USL-rename)
  was still copied verbatim into unity_use_mcp_skill/ by UnityMcpServer/publish.ps1 and
  referenced retired docs (Tools.md, ScriptLanguage.md); with the server self-documenting
  (tools/list schema + workflow / script_ref / uis_ref embedded tools) a second skill was a
  pure drift surface — the MCP install is now one step, the CLI keeps its bundled skill
- archived to Archived/NovaUnityMcpSkill; the publish.ps1 skill-copy step removed and the
  published binary smoke-tested (stdio initialize round-trip, exit 0)
- repo-wide markdown link audit (existence + GitHub case-sensitivity) in the same sweep:
  the 9 script_ref directory-links retargeted to overview.md; stale inbound links to the
  long-archived DESIGN.md and the retired Tools.md/ScriptLanguage.md fixed in the
  UnityUsePackage and UnityMcpServer READMEs (the add-a-tool workflow step now points at
  the CLI help metadata + SKILL quick ref); dsh-plugin packed docs copy re-synced

**script_ref section `language` renamed to `csharp_diff` — the key now names the content**

- the section is "behavioral differences from C#"; the `language` key predated the
  repositioning and described nothing. File language.md → csharp_diff.md, enum member
  ScriptRefSection.Language → CSharpDiff (agents pass section="csharp_diff"), with
  the DocCatalog key, csproj LogicalName, MCP section gloss, CLI help, overview
  index row, safety/basic pointers and SKILL.md's reference map all synced; the
  dsh-plugin's packed Docs copy refreshed to match

**script_ref/language.md repositioned as "behavioral differences from C#" — the support-status ledger retired**

- the section had drifted out of honest shape: born as the "unsupported features"
  table when split from safety.md, the 2026-10 feature wave then flipped most rows
  to "已支持" while the heading kept promising an unsupported list; the opening
  still claimed "C# 语法的子集" (contradicting the settled definition); and the
  section was missing from overview's index, from the CLI help section list and
  from SKILL.md's reference map
- the page now lists only CURRENT behavioral differences, facts only, in two
  tables: unsupported syntax (await/lock as identifiers, named args, pattern
  binding, default literal, delegate/event declarations, yield, unsafe, using
  resource statement, `?[`, goto case + switch expressions, class definitions,
  plain dotted declarations, bare dotted static type args, statement-body lambdas)
  and differing semantics (nested-function global registration, lambda delegate
  whitelist + no lifetime escape, LINQ object elements, catch matching through
  InnerException chain, exception-caught logging, non-constant switch cases,
  enum bitwise/shift loosening)
- removed as C#-consistent: the variable-shadowing ban (C# CS0136 forbids nested
  shadowing too — verified with a file-based app), the four "now errors like C#"
  validation rows (foreach iterable/type-annotation, declaration initializer,
  Destroy argument checks), go.Find (C# has no instance Find either — the
  hallucination note went with the retired traps section), and every
  "previously unsupported, now supported" feature row
- pointers synced: overview section index gains the language row; safety.md and
  basic.md pointer wording; MCP script_ref section gloss; CLI help (also lost its
  stale "mechanical overview" wording); SKILL.md section list
- known stale pointer deliberately left for the parallel session editing
  Docs/CSharpCompatibility.md: its line ~732 still points "类型定界表" at
  safety.md — that table no longer exists anywhere

**Editor UI labels and USL runtime errors converted to English — the i18n carve-outs closed**

- Control Panel (status/limits/comm-log labels, service log lines) and the Script
  Debugger window (toolbar buttons, metadata/parameter panels, step-debug status,
  result formatting) are now English, along with BackgroundRunManager.PlatformScopeNote
  which the panel surfaces; completes the locale-independence sweep started by the
  output-strings batch below
- USL runtime error strings are now English: the dispatch-backend capability
  rejections in UslBackendDispatch (bare-coordinate click/drag/keyboard, each keeping
  the actionable-guidance tail) and run_usl's script-file-not-found path hint
- ScriptDebuggerWindow's parameter-injection markers moved to "// === Injected
  Parameters ===" / "// === Script Body ===" (write side only — the line-offset
  arithmetic and leading-comment skip never matched the marker text, so no
  compatibility risk)
- docs quoting the old labels synced: ScriptDebugger.md button names, its
  save-location note corrected to `<project root>/UcmdScripts/`, and its examples
  gained the strict-semicolon forms they predated; USL.md's Control Panel toggle
  quote updated
- language-only change; compile verified live (forced imports + RequestScriptCompilation,
  zero CS errors)

**MCP tool descriptions converted to English — the agent-facing product UI**

- all 108 [Description] strings (tool-level and parameter-level) across 9 tool
  files are now English; they surface in tools/list as each tool's product UI
  and agents read them verbatim. Faithful translations — path forms, sandbox
  restrictions, async stub/marker contracts, parameter examples and the
  UCMD-vs-C# difference lists all preserved; markers and identifiers verbatim
- editorial calls: UslRef's per-section self-translations dropped as noise
  (plain section list); "数值区域无关格式" rendered as "locale-invariant
  formatting"; verbatim-literal "// Editor, supports Undo" note converted

**agent-facing output strings converted to English — locale independence**

- the remaining Chinese user/agent-facing strings across the CLI, MCP server and
  the Unity package (runtime exceptions, llm hint text, the profile_analyze
  report, command errors, injected-parameter markers, help text) are now English
  — on non-Chinese-locale Windows consoles they garbled under codepage
  replacement, and agent-consumed text should be locale-independent
- scope notes at the time: Editor UI labels (Control Panel / Script Debugger) and
  USL runtime errors stayed Chinese (completed in the entry above)
- profiler_analyze test assertions updated to the English report text; docs and
  code comments unchanged

**MCP tool surface consistent across hosts — click_ui / fill_input_field default-on, UNITYUSE_MCP_DEBUG tiering removed**

- the MCP debug tier (click_ui / fill_input_field default-off, env opt-in) made the
  MCP tool surface differ from CLI and the DSH plugin, which always expose both; live
  workflows treat UI interaction tools as essentials, not debug extras. All 24 tools
  now register unconditionally — count and names identical across CLI / MCP / DSH
  (host edges remain: DSH adds ping + the debug_* suite and manages its own
  connection; CLI adds execute_stdin)
- UNITYUSE_MCP_DEBUG removed from code, README, Tools.md and the workflow guide —
  with the embedded-docs pipeline the doc sweep is one file edit (workflow/overview.md)
- execute_script's description now points 1-3 line probes at execute_code (and notes
  the Temp/last_error_code.ucmd → execute_script re-run loop), closing the "which of
  the two" hesitation at the description level

**input_script docs drift — agents paid a detour for a command name that does not exist**

- skill/reference docs told agents to run `run_input_script` — that is the
  pipeline/MCP name; the CLI command is `input_script`, so the documented
  invocation failed with "Command not found" and the agent had to re-derive
  the name (observed live in the UIS evaluation). Fixed in SKILL.md,
  UISLanguage.md, ToolsDetail.md, UISInputRecorder.md; Tools.md and
  UISInputScript.md keep the pipeline/MCP name but now carry an explicit
  three-layer naming note (pipeline/MCP = run_input_script, CLI = input_script)
- ToolsDetail's flag block matched nothing: `--timeout-sec`/`--pause-on-finish`
  are not CLI flags → replaced with the real set (`--code/--timeout/--wait/
  --no-pause/--delete-on-success`); `--backend` works but was hidden from the
  usage line → usage now lists it (skill republish picks up both)
- `--no-pause` documented with its semantics: `pause_on_finish` defaults to
  true on the CLI (editor pauses when the script finishes; next submission
  auto-unpauses); there is no positive `--pause-on-finish` flag

**capture_screenshot (game view) — stale frames / hangs when the frame pump is stopped**

- `ScreenCapture.CaptureScreenshot` lands on the *next rendered frame*; when the
  editor is unfocused in play mode with `runInBackground=off`, or the game is
  paused, that frame never came — CLI-side `OperationCanceledException` pipe
  timeouts or captures of pre-change state (the R4 "ghost frame" incident:
  half-faded HUD judged as a failed fix). The capture now: deletes any stale file
  at the request path (a leftover could fake the completion signal), forces
  repaints + player-loop updates while waiting (a self-driving
  PendingActionQueue watch — the queue only dispatches queued intents, so the
  executor owns its continuation), and completes on fresh-file detection with
  frame metadata. Paused captures: BioMed measurement proved a repaint-only
  paused capture re-writes the file with stale pixels (fullscreen red overlay
  probe: 0% red) — the editor is now unpaused *before* the capture (disclosed as
  `unpaused=true` in the response and completion log; simulation advances ~1
  frame) and re-paused after the file lands (verified: red 100%, sim advanced
  0.02s, pause restored). 5s watchdog timeout reports full diagnostics
  (isPaused/editorFocused/runInBackground/gameViewOpen/frame counters) instead of
  hanging or silently returning a stale frame; the CLI file-wait warning now
  points at the `screenshot_gameview finished` marker. Response carries
  `frame_before`/`paused`/`unpaused`; the console carries
  `[UnityUse] capture frame=<N> paused=<bool> file=<path>` and the completion
  marker carries `frame_before/frame_after/unpaused` (equal frame numbers across
  captures = suspect stale). Async file contract unchanged; scene-view captures
  (camera→RT, synchronous) and edit-mode game-view captures unaffected (verified)
- tests: `ScreenshotGameViewFrameTests` (watch executor completion/timeout/pending
  branches, fresh-file detection, payload round-trip, monotonic frame counter);
  headless 968/0/8

### Removed

**UnityMcpServer build-release.cmd/.sh + pack-plugin.cmd/.sh**

- stale parallel release path for the abandoned Claude Code plugin pack
  (pack-plugin referenced the deleted `NovaUnityMcpPlugin/` dir and the old
  `NovaUnityMcpPackage` name); its live use case — publishing the MCP server
  alone — is now covered by `UnityMcpServer/publish.ps1`

**create_ui_text / create_ui_panel / create_ui_dialog addons**

- single Text objects are trivial without an addon (one-liner via
  `TmpUtils.AddText` or a five-line script), and the hand-rolled panel/dialog
  templates are too opinionated to be generic; complex UIs are better composed
  from the control addons (create_toggle/slider/scroll_view/dropdown/input_field)
  plus scripts

### Changed

**Publish pipeline split into per-component scripts**

- new standalone `UnityMcpServer/publish.ps1` (server binary + MCP SKILL.md)
  and `UnityUseCli/publish.ps1` (CLI binary + SKILL.md + reference docs):
  publish one component alone without the full pipeline (VSIX compile, Unity
  package copy); default output `<component>/releases/<platform>/`, or pass
  `-OutputDir` (gitignored)
- root `publish.ps1` is now a pure orchestrator: it still owns version
  resolution (Directory.Build.props), `sync-package-version.ps1`, VSIX
  packaging, the Unity package / shared docs / IDE plugins assembly,
  Latest-dir copy, and zip/tar.gz compression — the per-platform build steps
  for CLI and MCP Server now delegate to the component scripts, so the
  published tree layout is unchanged
- shared dotnet publish settings (self-contained single-file, no debug
  symbols) live once in `tools/PublishCommon.ps1` (`Invoke-DotNetPublish`)

**Host toolchain — .NET 8 → .NET 10 (LTS)**

- the three .NET components (MCP server, core, CLI) now target `net10.0`:
  .NET 8 LTS ends 2026-11-10; .NET 10 LTS runs to 2028-11. Zero code changes
  required (the 6 build warnings are the pre-existing nullable baseline)
- CI pins `dotnet-version: 10.0.x` (all three jobs); repo pins the SDK via
  `global.json` (10.0.401, `rollForward: latestFeature`)
- root `NuGet.config` points restore at the huaweicloud mirror repo-wide
  (dev network cannot reach nuget.org; the 10.0.12 runtime pack had to come
  from there) — the ucmd-parser CI job keeps its explicit nuget.org
  `--source` so baselines stay canonical
- published single-file binaries now embed runtime 10.0.12 (self-contained
  publish absorbs security fixes at republish time); package zip 65.5 MB
- CLI smoke, publish pipeline, and the published MCP server's stdio probe
  (22 default tools) all verified on net10

**create_ui_button rewritten from hand-rolled to factory routing**

- routes through TmpUtils: TMP-renderable projects get the TMP_DefaultControls
  button (TextMeshProUGUI label — matches the 2022.3.62+ menu default), others
  get the uGUI DefaultControls legacy button ("Button (Legacy)", legacy Text
  label). Both factories: 160×30, Sliced UISprite background (the old hand-rolled
  flat rect had no sprite)
- parameter surface follows the control-addons convention: `anchor`/`offset_x`/
  `offset_y` replaced by `pos_x`/`pos_y` (parent-center relative); defaults
  changed: height 40→30, root name "Button_<text>"→"Button"; new `font_size`
  (default 14); `color_name` palette (blue/green/red/gray/white) retained —
  tints the Image and whitens the label — plus new `default` for the factory's
  native look; TMP-less projects keep working via the legacy factory branch

### Added

**MCP server — tool annotations, tiering, schema-rich params, inline screenshot images**

- all 24 tools now carry MCP annotations for host auto-approval/display: read tools
  (scan/hierarchy/object/find/logs/addons/script_ref/workflow/scan_test/status/
  profiler) marked `readOnlyHint=true, idempotentHint=true`; mutators
  (execute_script/play_mode/click_ui/run_input_script) marked `destructiveHint=true`;
  every tool has a `title`
- tool tiering: `click_ui` and `fill_input_field` are no longer registered by
  default (2 fewer tools in every agent's tool list). `UNITYUSE_MCP_DEBUG=1`
  enables them all; `UNITYUSE_MCP_DEBUG=click_ui,fill_input_field` enables by
  name; unset keeps the default 22. Registration switched from
  `WithToolsFromAssembly` to discovery + name filter (Program.cs)
- parameter documentation moved from the mega tool descriptions into per-parameter
  `[Description]` attributes → surfaces in the JSON schema
  (`properties[].description`); tool descriptions keep semantics/workflow only
- closed-set string parameters converted to enums (schema exposes the value set,
  client-side validation rejects typos before a Unity round-trip; binding is
  case-insensitive): `level` (get_logs), `action` (play_mode/record_input),
  `view` (capture_screenshot), `section` (script_ref/uis_ref), `test_mode`
  (scan_test/run_tests), `backend` (run_input_script), `button` (click_ui).
  Wire payloads to Unity stay lowercase strings — Unity-side parsing unchanged
- `capture_screenshot` now returns MCP content blocks: text (the JSON result,
  unchanged contract) + inline PNG image block when the file exists — vision
  clients render immediately, saving a file-read roundtrip
- verified via stdio probe: default list 22 tools, annotations on the wire,
  enum schemas, lowercase binding (`script_ref(section:"safety")`), env opt-in
  (24 with UNITYUSE_MCP_DEBUG=1)

### Changed

- **perf**: paired-connection commands no longer pay the 2s UDP beacon
  discovery tax — `ScanPipes` gained a `localOnly` path used by the grace-poll
  loop, the connect probe, and the auto-scan, so confirming a LOCAL paired pipe
  skips `Discover` entirely (measured: `list_hierarchy` ~2.1s → ~0.115s
  steady-state). Public `scan`/`pair` (which need remote discovery) unchanged
- object-creation limit default raised 100 → 512 (per script): scene-building
  workloads (the README usage cases' castle prompt) blew through 100 and forced
  awkward workarounds; the runaway-guard role is unchanged (timeout + loop caps
  are the primary fences, object count stays the third layer). The rejection
  message now carries the limit and the two remediations — ask the user to
  raise it in Control Panel, or split the work into batches — instead of a
  bare "Object creation limit exceeded"

### Fixed

**CLI — boolean switches honor explicit `=false` (were silently forced to true)**

- `ParseFlags` now accepts explicit assignment for boolean switches
  (`--flag=true|--flag=false`, case-insensitive; `1`/`0` also accepted) and rejects
  unrecognized values (e.g. `=yes`) with an error listing the valid forms instead of
  silently treating any occurrence as true. Bare `--flag` still means true and still
  consumes no separate value argument. All boolean switch consumers switched from the
  "flag present → true" pattern to explicit value parsing (`GetBoolFlag`):
  `execute_script --delete-on-success`, `get_object --children/--include-prefab-info/
  --include-prefab-overrides`, `list_hierarchy --scripts-only/--include-prefab-info`,
  `find_objects -r/--regex/--use_regex`. Previously `--delete-on-success=false` still
  deleted the script and `--regex=false` still ran the query as a regex — silently the
  opposite of the user's intent. Usage text updated

**Unity package — Newtonsoft JSON UPM dependency 3.0.0 → 3.2.2**

- `com.unity.nuget.newtonsoft-json` pinned at 3.0.0 failed to compile in
  current host projects; bumped to 3.2.2 (Newtonsoft 13.0.x patch line —
  also picks up the Json.NET security/bugfix backports that 3.0.x predates).
  Requires a Package Manager refresh (or editor restart) in consuming
  projects after updating the package

**Security — review round 8: file primitives, loader traversal, asset-rename chain (2026-10-26)**

- `UnityEditor.FileUtil` blocked at BOTH layers (type-level, static + runtime):
  `CopyFileOrDirectory`/`MoveFileOrDirectory` could copy an outside file into
  Assets (code implant — one step re-opening the chain round-7 closed via
  CreateAssetWithContent), copy out (exfiltration), or copy in + `File.ReadAllText`
  (read-only-IO-sandbox bypass). The largest surviving sibling of that family
- AssetBundle loader relative-path traversal closed: `LoadFromFile("../../x.bundle")`
  previously skipped the path check entirely (only UNC/absolute forms were graded);
  path-typed loader args now resolve relative paths against the project root and
  run the same IsWithinRoot boundary as the File whitelist, fail-closed. XML
  `Parse`/`LoadXml` content args keep the no-sniff behavior (content/path
  indistinguishability — unchanged, member-level blocks cover that surface)
- `AssetDatabase.MoveAsset`/`CopyAsset` blocked (member-level): renaming a
  whitelisted `.txt` into a `.cs` was a two-step chain past the asset-write
  content scan; `EditorApplication.ExecuteMenuItemOnLatestAssetDatabaseUpdate`
  added ahead of need (2023.1+ sibling of the blocked ExecuteMenuItem)
- subset-invariant class doc corrected (reflection-face MethodInfo/TypeInfo are
  static-layer only, runtime call face is ReflectionCallGuard's); GuidanceTail
  deduplicated to one shared const; `ProfileDumpWriter` report timestamp
  InvariantCulture (`:` is a culture-sensitive time separator — fi-FI emitted `.`)
- tripwires: R8_1 FileUtil both layers / R8_2 relative traversal incl.
  LoadFromFileAsync / R8_3 MoveAsset+CopyAsset rename chain
  (ExecutorProcessEscapeTests)
- backfill: Instantiate-created objects register Undo (CreateWithUndo semantics,
  landed in the undo-promise-narrowing commit) — user-visible behavior that had
  no CHANGELOG entry

**Security — UCMD sandbox member-level blocklist + @param injection + script path sandbox (2026-10 audit round 2, part 3)**

- new member-level blocklist in `RuntimeTypeGuard` (checked in all four
  call/read/write funnels): `Application.OpenURL`, `EditorUtility.RevealInFinder`
  / `OpenWithDefaultApp`, `EditorApplication.OpenProject`,
  `EditorSceneManager.OpenProject` (process-spawn equivalents — browser,
  Explorer, new Editor instance), `EditorApplication.Exit` (kills the Editor),
  `EditorUtility.DisplayDialog`/`DisplayDialogComplex`/`DisplayDialogManual`
  (modal freeze of the main thread stalls the pipe session), and Newtonsoft
  `TypeNameHandling`/`TypeNameAssemblyFormat` on JsonSerializerSettings/JsonSerializer
  (`$type` payload JSON could instantiate arbitrary types). Other members of the
  same types stay open (`Application.isEditor` etc. verified)
- **breaking**: `execute_script`/`debug` `args` keys must now be declared by the
  script's `@param` metadata — the key was spliced verbatim into
  `var {key} = ...;`, so an undeclared key like `"x = 1; Evil(); var y"` was an
  arbitrary-code injection primitive (P0-3). Rejected keys return a structured
  error listing the declared `@param` names
- string parameter values are now fully escaped (`\` `"` `\n` `\r` `\t`,
  inverse of the lexer's UnescapeStringToken): a value containing `\"` used to
  close the string literal early and inject trailing code; numeric literals are
  emitted culture-invariant (fr-FR produced the unparseable `1,5f`) (P0-3+P3)
- **breaking**: `execute_script` `script_path` must resolve inside the Unity
  project root — absolute outside paths (and `../` traversal, normalized before
  the boundary check) are rejected; previously any readable file on disk could
  be executed (P1-1). Guidance tells the agent to copy the script into
  `Temp/`/`Assets/` and use a relative path
- `delete_on_success` now only removes `*.ucmd` files inside the project — it
  was a name-any-file deletion primitive (P1-1)
- `System.Diagnostics.EventLog`/`PerformanceCounter` added to the blocked-type
  list; blocked-namespace prefixes are now also matched against base classes
  (custom `DownloadHandler` subclasses inherit the blocked member surface)
- all sandbox rejection messages now end with actionable guidance (use your own
  host-side tools / put the link in your reply / ask the user to act manually)
  instead of a bare denial
- sandbox capability promises reworded across `script_ref(safety)`, ScriptLanguage,
  UserManual, Highlights, README: category-based with an explicit non-completeness
  statement (deny-list defense-in-depth, not an isolation boundary — do not run
  untrusted scripts); the runtime guard's rejection message no longer enumerates
  blocked categories (enumerations go stale); category lists brought up to date
  with both audit rounds
- 11 new regression tests (member blocks, param injection/escaping/culture,
  path sandbox, delete gate); headless 907/0/7

**Security — UCMD sandbox property/field access + DebugUtils (2026-10 audit round 2)**

- property/field reads and writes on blocked types are now blocked at five hooks
  (previously only the three method-call/instantiation funnels were guarded):
  `Environment.UserName` readable, `Environment.ExitCode` writable, game projects'
  `private static string _apiKey` directly exfiltratable. Hooks cover the
  QualifiedTypeResolver path, TypeReference branches, StaticMemberReference,
  instance member access, SetStaticMember, and ReflectionHelper.SetProperty
- DebugUtils (private-member reflection toolkit) is compile-time eliminated from
  Release Player builds (`#if UNITY_EDITOR || DEVELOPMENT_BUILD` wraps the entire
  class): IL and metadata are absent from shipping binaries; scripts get a clean
  "type not found". Editor and Development Player keep full introspection
- NonPublic member reads are blocked in Release Player builds (via
  `RuntimeTypeGuard.ThrowIfNonPublicReadBlocked` on BindingFlags): game projects'
  private fields are the secrets-leakage channel; Editor/Dev Player unaffected
  (developer debugging is a designed capability)
- public property reads/writes on non-blocked types remain fully open (verified:
  `Mathf.PI` reads and `transform.position` writes unaffected)
- 5 new sandbox regression tests; headless 896/0/7; live-editor smoke verified:
  `Environment.UserName` → "read blocked", `Environment.ExitCode = 42` → "write
  blocked", `Mathf.PI` → success

**Security — UCMD sandbox namespace blocklist additions (2026-10 audit round 2)**

- `UnityEngine.Networking` (and `UnityEngine.Experimental.Networking`): UnityWebRequest
  could GET/POST to arbitrary URLs — full HTTP egress + response readback via
  `downloadHandler.text` — the sandbox's "network unreachable" promise was broken
- `Microsoft.Win32`: Registry/RegistryKey could write persistent registry keys
  (e.g. HKCU Run autostart); available in Unity's Mono mscorlib
- `System.Media`: SoundPlayer supports `http://` URLs with synchronous download
  (egress + single-call blocking DoS beyond the interpreter's timeout check)
- 3 new sandbox regression tests; headless 891/0/7; live-editor smoke verified:
  UnityWebRequest.Get now returns "blocked namespace 'UnityEngine.Networking'"

- `capture_screenshot` with a focus target always failed with "Self referencing
  loop detected for property 'normalized'": the domain-reload rerun payload class
  (`SceneTargetPayload`) held raw `Vector3`/`Quaternion` fields, and Newtonsoft
  reflection-serialization recurses into `Vector3.normalized` forever. The fields
  are now float-component DTOs (`Vector3Data` reused; new `QuaternionData`), so
  scene+target screenshots work end to end (focus → capture → camera-state
  restore survives domain reloads)
- connection failure errors now carry the pipe name they tried — .NET named-pipe
  exceptions format without the path ("Access to the path is denied." never says
  WHICH pipe), which cost hours of blind diagnosis during the NTFS
  integrity-label incident; the message now includes `\\.\pipe\<name>` and, for
  `UnauthorizedAccessException`, points at the icacls integrity-level check
- Input Recorder panel: the idle-state output-path label crashed OnGUI
  (`ArgumentException: Illegal characters in path` → cascading "Invalid GUILayout
  state") when the display string with decorative placeholders ran through
  `Path.Combine`; display strings no longer touch `Path` APIs
- Input Recorder panel: unambiguous button labels — `Play & Record`/`Pause`/
  `Stop & Save` renamed to `Enter Play Mode & Record`/`Pause Recording`/
  `Stop Recording & Save` (paused branch: `Resume Recording`) so Play/Stop can't
  be misread as play-mode controls

### Added

**UI control addons (Unity DefaultControls-based) (experimental)**

- five new bundled addons that generate Unity's standard interactive controls,
  pixel-identical to the GameObject/UI menu output by delegating to
  `UnityEngine.UI.DefaultControls` / `TMPro.TMP_DefaultControls` (both verified
  callable from the UCMD sandbox): `create_toggle` (label/is_on),
  `create_slider` (min/max/value/whole_numbers), `create_scroll_view`
  (content_height), `create_dropdown` (TMP; options CSV + value index, caption
  refreshed), `create_input_field` (TMP; placeholder/text/char_limit)
- shared conventions across the five: optional `parent_path` (missing Canvas
  auto-created; unknown parent → actionable error), `pos_x`/`pos_y`/`width`/
  `height` overriding the menu-default rect, idempotent same-name teardown under
  the same parent, and a missing EventSystem auto-created (Input System module
  preferred, matching input_playground). `create_dropdown` parses and validates
  options/value BEFORE the factory runs, so bad parameters never leave orphan
  objects; each addon returns the created control's root GameObject

**Input Recorder panel: Replay section**

- the panel can now replay recorded scripts in place (no CLI round-trip): file popup
  lists the output directory's .uis newest-first (Browse…/Open for arbitrary paths);
  `Replay` submits through the same command path as CLI `input_script` (parse errors
  reported at once, backend auto-selection, module-compatibility warning surface in
  the panel); `Enter Play Mode & Replay` mirrors the Play & Record combo (SessionState
  intent survives the domain reload, consumed by the editor host after play entry);
  live progress (`▶ RUNNING line N/M · s · events · backend`), terminal state with
  per-line failures, and Abort while running
- recording and replay are mutually exclusive in both directions (replay disabled
  while recording — synthetic input would be captured since it writes the very
  devices the capture samples; recording refused while a script is replaying,
  including the hotkey path)
- "Enter Play Mode & Replay" defers the actual submission by 0.5s after play
  entry: the first frames of play mode are the input-module warm-up window
  (InputSystemUIInputModule has not processed an update yet — a virtual device's
  down/up pair collapses into its first processing window and onClick never
  fires). Scripts starting with an immediate click used to lose it and fail
  downstream on inactive targets; the grace is dropped with a warning if play
  mode is exited within the window

**UIS replay closure (record → replay)**

- `type` now delivers characters to text consumers: the injected backend queues a
  TextEvent alongside each key press (real-typing semantics — key state + character
  event paired), so TMP_InputField/InputField (`onTextInput` / `Input.inputString`)
  actually receive the text; previously only key states were written and fields stayed
  empty. Requires the scene EventSystem to run InputSystemUIInputModule
- `run_input_script` warns at submit time when the injected backend meets a scene
  running StandaloneInputModule (legacy) — pointer verbs are invisible to it and used
  to fail silently
- UisPlayground scene now ships InputSystemUIInputModule (was StandaloneInputModule —
  injected clicks were invisible on it); the input_playground addon prefers the
  Input System module when creating a missing EventSystem

### Fixed

**UIS pointer-verb landing (hover/press races in the merged pointer)**

- all pointer verbs (click/drag/type-focus/scroll) now settle the pointer position one
  frame before acting: InputSystemUIInputModule merges real and virtual mice into a
  single pointer whose hover chain and press raycast need one update after a teleport —
  same-frame teleport+wheel dispatched the one-shot wheel to a null hover (scroll
  visibly did nothing), same-frame teleport+press could raycast from the stale
  (0,0) record position. Replay of scroll-heavy recordings now lands (verified with
  the user's recording: ScrollRect full-range, dialog flow, typed text — real cursor
  parked away from the Game view)
- the injected backend suppresses real mouse/keyboard devices for the duration of a
  replay (merged-pointer interference: any physical mouse movement steals the shared
  pointer's position/hover mid-script) and restores them in the ReleaseAllHeld
  termination invariant; editor UI is unaffected (game-side input only)
- note for test hygiene: recompiles during play mode (e.g. force-importing scripts
  while testing) wipe UnityEvent runtime listeners — UcmdBehaviour/panel wirings added
  via AddListener silently die and Awake does not re-run, which poisoned click tests
  mid-session; enter a fresh play session after mid-play imports

**UIS replay warm-up hardening + panel naming**

- the panel's direct "Replay Input" now also defers submission when clicked within the
  first second after play entry — the manual enter-play-then-replay flow could lose the
  first click to the input-module warm-up window exactly like the combo did before
  (intermittent "dialog didn't open" reports); the grace constant is shared (1s) and
  documented
- panel buttons renamed for clarity: "Replay" → "Replay Input",
  "Enter Play Mode & Replay" → "Enter Play Mode & Replay Input"

**UIS replay failure visibility**

- script failures now reach the Console: the run/`click_ui --real` completion callbacks
  log a `[UIS] failed L<n> (verb): message — remedy` warning next to the marker line
  (the marker only carried status/reason/line), and the Input Recorder panel logs its
  submit-time failures (parse errors, rejections) as `[Replay] …` instead of showing
  them only in the HelpBox — a covered or closed window was losing the failure entirely

**UIS scroll (real wheel + replay)**

- injected backend scroll now reaches the UI: the wheel is queued as a
  `QueueDeltaStateEvent` instead of being written through MouseState — scroll is a
  zero-after-read delta control, so a direct state write was cleared before
  InputSystemUIInputModule's wheel action ever saw it (clicks kept working because
  position/buttons are absolute state). Replayed `scroll <target> ±N` moved nothing;
  live-verified against the playground ScrollRect after the fix (direction + movement
  correct; pointer positioning unchanged)
- the playground's mouse wheel is no longer ~6× hyper-sensitive:
  InputSystemUIInputModule defaults `scrollDeltaPerTick` to 6 (120/20 legacy
  carryover) where 1.0 is documented legacy parity — the scene module and the
  input_playground addon (when creating a missing EventSystem) now set 1.0. Real
  wheel and injected replay scale together (both are device ticks), so recording
  and replay semantics are unaffected

**Domain-reload survival (batch 6 — review fixes, non-input side)**

- trigger rules: every frame-domain state re-anchors on reload — repeat cooldowns and
  the condition every_frames gate previously froze (old-domain last_fired/last_eval
  frames), expire timeouts never fired, frame_index kept unreachable absolute targets;
  rules slept for tens of thousands of frames. play_start anchors registered after a
  mid-play reload rebase at Schedule time. Rule persistence moved from SessionState
  (~62KB/value cap silently evaporated large run_script tables) to an atomic file
  under `.unityuse/` (session semantics kept: deleted on clean quit; crash leftovers
  recover). Same-name replacement invalidates the old rule's condition AST cache;
  Schedule in batchmode/-adb2 editors rejects explicitly (rules never tick there)
- subprocess guard (AssetImportWorker[-adb2]/batchmode) consolidated into one
  `SessionInfo.IsSubprocess`; the service watchdog was the unguarded fifth entry point
  — an import worker could create the project's named pipe during a main-editor
  reload blackout and briefly receive CLI commands. LogRingPersistence no longer
  flushes worker-process logs into the shared editor ring file. Dead Editor
  MainThreadDispatcher deleted (static ctor captured the loading-thread ID)
- PendingActionQueue recovery: per-intent exception guards (one subscriber failure no
  longer swallows the remaining intents' markers), and started+rerun intents carrying
  a markerName now emit an abort marker instead of vanishing silently
  (screenshot_scene_target between focus and capture)
- screenshot scene+target: the user's original SceneView camera state rides the intent
  payload; after a mid-flight domain reload the rerun restores the orphaned focus
  before re-executing, instead of leaving the SceneView zoomed on the target with no
  terminal marker. New `PendingActionQueue.UpdatePayload` for long-lived executors
- UcmdBehaviour: Inspector parameter overrides now survive domain reload / play-mode
  entry (serialized as parallel key/JSON arrays; the working dictionary was
  [NonSerialized] and was wiped by every reload — user edits never reached play
  mode); OnDisable/OnDestroy no longer trigger full lazy initialization (a disabled
  component destroyed after reload ran parse+safety+top-level execution at destruct
  time)

**UIS domain-reload / play-mode lifecycle**

- `run_input_script`'s PendingActionQueue intent no longer self-completes one frame after
  submission: the executor now returns keepPending while the script runs, so a domain
  reload during playback (e.g. `refresh_assets` mid-script) restores through the
  abort-marker matrix and the promised `input_script finished` marker actually appears —
  previously the intent was removed before any reload could observe it and agents polling
  the marker waited forever
- domain-reload terminal synthesis now only fires from an `idle` snapshot: a fast script
  that completed naturally before the reload keeps its `completed` status (previously the
  snapshot could be overwritten with `aborted/domain_reload`, contradicting the marker)
- exiting play mode now aborts scripts that were submitted while playing (script
  lifetime is bound to the play session, per UISInputScript.md §13): the static scheduler
  instance survives the play exit (no domain reload by default) and used to keep
  dispatching clicks/drags to edit-mode scene objects until a misleading timeout/step_failed;
  scripts submitted in edit mode (`submitted_in_play=false`) intentionally keep running
  across play transitions — unchanged
- `get_input_status` response carries a new `submitted_in_play` field
- `UisSchedulerHost.Ensure()` disables stale host components before the deferred
  `Destroy` — a same-frame double Tick advanced frame-based waits (`wait Nf`) twice per
  editor frame
- Play & Record's delayed-start intent (SessionState) is cleared when returning to edit
  mode: a failed play entry (compile errors) used to leave the key set and the next
  successful play session would silently auto-start recording
- UISInputScript.md §3.5 now documents that edit-mode `Nf` frame waits are not a stable
  wall clock: they follow the editor Interaction Mode (measured: Default/unfocused
  ~10 ticks/s vs No Throttling 10,000+ ticks/s — three orders of magnitude); use
  ms/s units when wall-clock determinism matters

**Locale hardening (Roslyn CA1305 sweep)**

- CLI numeric output/parsing is now culture-invariant: input-script status and
  profile number formatting used the current culture — on comma-decimal locales
  (fr/de …) output showed `0,5` instead of `0.5`; `--pos=960.5,540.5` /
  `--at=x,y` coordinate parsing used current-culture float.TryParse which
  REJECTS dot-decimal values on those locales; the AST tree display no longer
  goes through the culture-carrying interpolated AppendLine (corpus dumps were
  already invariant via AstSerializer)

**UDP beacon / property printers (batch 5 wrap-up)**

- beacon host IP selection now prefers UP interfaces with a default gateway (virtual
  Hyper-V/WSL2/VirtualBox adapters rarely carry one; DNS host-entry order is
  uncontrolled and previously picked unreachable virtual IPs), recomputes every 30s
  (DHCP renew / VPN no longer leaves a stale IP in the beacon), and does NOT broadcast
  at all when no usable LAN IPv4 exists — the 127.0.0.1 fallback made remote scanners
  pair with a Player on their own machine; 10 consecutive send failures now warn once
  (empty catch = silent beacon death, indistinguishable from "player not running");
  the beacon name is JSON-escaped like the product name always was
- component property traversal failures are marked instead of vanishing: structured
  results gain an `_error` PropertyEntry, text paths (Editor + Runtime) append
  "(property traversal failed after N fields: …)" — a component whose serialization
  walk throws previously showed as "no properties at all", indistinguishable from
  genuinely empty components

**Addon scanning / connection config (batch 5)**

- AddonScanner walks the project with a manual stack that PRUNES Library/Temp/obj/Bin
  during traversal (GetFiles(AllDirectories) enumerated all of Library/PackageCache first
  — hundreds of ms to seconds on the main thread) and tolerates per-directory errors
  (one UnauthorizedAccess used to discard the whole result set as "0 addons");
  directory exclusions match exact path segments (substring "obj/" matched Assets/Myobj)
- ConfigManager: corrupt connection JSON returns null (forces re-discovery) instead of
  falling back to parsing the whole JSON blob as a pipe name; SaveConnection is atomic
  (temp file + Move) — MCP server and CLI processes share the file and a torn write was
  exactly what produced the corrupt case above

**UCMD numeric/comparison semantics (batch 5)**

- arithmetic and relational operators now accept the full numeric family (byte, sbyte,
  short, ushort, uint, char, decimal) with C#-style promotion — `Color32.g > 100`
  previously failed with "Cannot apply operator to 'Byte'" while `== 200` worked
  (asymmetric checks); `byte + int` promotes to int like C#
- `char == integer` compares numerically (C# semantics): `'a' == 97` was silently
  false (boxed Equals compares by exact type); char arithmetic promotes to int
- Vector2/3/4 and Quaternion `==` uses Unity's approximate comparison (sqrMagnitude /
  dot tolerances) instead of exact Equals — `transform.position == Vector3.zero` no
  longer disagrees with C# at 1e-7-scale offsets
- the ToInt/ToFloat/ToDouble/ToLong/ToULong coercion family converts the full numeric
  family correctly (they silently returned 0 for byte/short/char — the root cause of
  the Color32/char failures above)

**Editor/Runtime command parity (batch 4e)**

- Runtime `execute_script` returns its payload under `data` (aligned with the Editor) —
  CLI/MCP consumers read `result.data`, so output and return values were silently missing
  when connected to a Player (command reported success)
- MCP `pair` supports remote Players: beacon-discovered TCP endpoints auto-pair over TCP
  (previously the project name was used as a pipe name and the connection always timed
  out), and explicit `pair("host:port")` works; `scan` now surfaces host/port/is_remote
  so agents have the raw material for TCP targets

**CLI strict flag parsing (batch 4d)**

- invalid numeric/enum flag values now fail with a clear error and exit 1 instead of
  silently running with the default: `--depth/--id/--count/--frames/--top/--max-results/--grid/--timeout`
  (e.g. `--timeout=0` silently used 120), `--include-inactive=0` silently stayed **true**
  (inactive objects leaked into find results), `--view` typos silently captured the Scene
  view, malformed `--at=x,y` was ignored, and `--id=abc` on click_ui/fill_inputfield
  silently dropped the target id (and, when a path was also given, silently used the path)

**Async command markers / silent data fixes (batch 4a–c)**

- Runtime `list_hierarchy(instance_id=...)` returns the instance's tree immediately
  (Editor behavior) — the default `path="/"` fallback used to overwrite the result with
  the full scene root list, silently returning wrong data with success=true
- PendingActionQueue: an executor exception now also emits the intent's abort marker —
  marker-polling callers (scan_test/run_tests/screenshot) previously waited forever on
  executor crashes (the LogError was invisible to them)
- screenshot `scene+target`: terminal marker `screenshot_scene_target finished` on both
  success (with file_path) and failure (with error) — the stub response said success and
  executor failures were console-only; the stub message now tells agents which marker to
  poll; an invalid `view` value errors instead of silently capturing the Scene view

**Transport reliability (protocol typing / retries / server hardening)**

- protocol errors are typed exceptions now (`ProtocolException` / `ResponseTimeoutException`
  in UnityUseCore) instead of `"ERROR: ..."` strings riding the response data channel —
  CLI and MCP consumers no longer differ on whether they check the prefix, and Core's own
  DoPing can't mistake one for a malformed Unity response; the client also rejects
  oversized requests locally instead of desyncing the server
- commands are never auto-retried after being sent: a response timeout (was: plain
  OperationCanceledException, indistinguishable from connect failures) now fails with
  type "timeout" and a message explaining the command may already have been executed —
  previously the CLI/MCP retry path could re-run side-effecting commands (duplicate
  object creation etc.); verified end-to-end against a fake TCP server: exactly one
  request is sent, no retry
- server response size guard now checks UTF-8 bytes instead of chars — CJK-heavy
  responses (get_logs with Chinese stack traces) no longer pass the server check and
  then die as a client-side protocol error at ~1/3 of the limit
- server (NamedPipe + TCP): a malformed length prefix disconnects the client instead of
  draining the claimed length — one 4-byte garbage header could freeze the read loop for
  the claimed size (up to 2GB) and stall the accept loop, blocking all later clients
- server outbound writes are bounded (2s timeout, then the connection is dropped): a
  client that stops reading no longer indefinitely blocks the editor/player main thread;
  write-failure disconnects are identity-checked so a late write error can't kill a
  freshly connected client
- Runtime server routes each response back to the transport it arrived on (pipe vs TCP)
  instead of broadcasting to both — with a local pipe client and a remote TCP client
  connected simultaneously, the other side no longer receives frames it never asked for
  (its next read would return someone else's response); also removes the per-command
  "Cannot send: not connected" warning spam on the idle transport
- CLI `ExecuteWithConnectionAsync<T>` gained a generic catch so escaped exceptions
  produce a proper failure envelope instead of stdout text

**UCMD executor semantics — silent wrong results now fail loudly**

- `return` inside `try` keeps its value: the return value now travels with the
  control-flow exception instead of a shared result slot that any expression statement
  in `finally` overwrote — `int Get() { try { return 42; } finally { Log("x"); } }`
  used to return null with success=true (top-level return-through-finally equally affected)
- `context_object_path` that doesn't resolve is now an explicit script error instead of
  silently binding to the editor's current selection (scripts operated on the WRONG object
  and reported success; the message points at find_objects/scene: addressing for inactive
  objects). Also fixed the inverse order bug: RegisterVariables ran AFTER
  SetupContextObject and overwrote the path-resolved binding with the selection, so an
  explicit context path never actually took effect in the main executor
- `++`/`--` on non-numeric values throws instead of silently resetting the variable to 1
  (`var c = 'a'; c++` produced 1, postfix even printed the correct old value first);
  supported types: int, long, ulong, float, double
- `new Vector2/3/4/Quaternion/Color(...)` with a non-numeric argument throws instead of
  silently coercing it to 0 (byte/short/char arguments produced wrong coordinates)
- indexer assignment on unsupported targets (string, custom `this[]` types, non-int
  index) now throws like the read path instead of silently dropping the assignment
- `new T(args...)` with no matching constructor throws and lists the available signatures
  instead of silently falling back to the parameterless constructor and discarding all
  arguments (`new Color32(300, 0, 0, 255)` "succeeded" as transparent black)
- `debug_start`/`debug_step` initialization failures now surface the actual parse errors
  (with line numbers) or safety-violation message via SteppableExecutor.LastInitializeError
  instead of one generic "parse or safety error" line
- try-catch degradation notes (catch clauses dropped / `throw` discarded) now also ride
  the execute_script result as `SYNTAX_DEGRADED` llm_hints (Program.CompilerNotes →
  LlmHintChecker.FromCompilerNotes); previously Unity-console-only, agents reading just
  the result believed their catch was effective
- corpus baseline refreshed accordingly (CompilerNotes is intentionally dumped per file)
- compound assignment (`x op= v`) and `++`/`--` evaluate the target address ONCE (C#
  semantics): `list[i++] += 10` used to increment i twice (the desugared form re-evaluated
  the target for the read and again for the write-back), `GetObj().count += 1` called
  GetObj twice, `list[i++]++` wrote the wrong slot; `??=` short-circuit preserved; plain
  identifier targets unchanged

**UIS input scripts (scheduler / backends)**

- `click left/right/middle <target>` no longer throws "click: no target" — the button-modifier
  branch used to skip over the target argument; trailing modifiers (`click @A right`) no longer
  overwrite the target with the path "right"
- `type "path" "text"` now consumes the first quoted string as the target (previously it was
  typed into the current focus — silent wrong-target behavior); `type <ident> "text"` now
  focuses the ident target
- `type` can now type punctuation and shifted symbols (`type "Hello, world."` previously
  failed with "unknown key"): per-character mapping moved into the backends (`MapTypeChar`),
  `KeyMapper.MapChar` wired up with correct US-layout Shift semantics (`:` = Shift+`;`,
  `_` = Shift+`-`, `!@#$%^&*()` row, …) — unmappable characters fail with an actionable
  message suggesting `fill_inputfield`
- `wait-until-log <bare-word>` (single-word filter without quotes) no longer fails with an
  internal "no filter" error — IDENT filters now parse like quoted filters
- rejected script submissions (single-flight) no longer leak the log subscription and the
  injected backend's virtual mouse/keyboard devices (extra Mouse devices interfered with
  InputSystemUIInputModule device matching); cleanup is owned by
  `InputScriptScheduler.TrySubmit` ("false ⇒ resources released")
- `drag A -> B over Nms` no longer misreads milliseconds as seconds (60× too many steps);
  ms/s durations now convert through the shared `ToSeconds` helper
- tolerated-failure dedup no longer swallows same-line failures on the next run
  (`_lastFailureLine` resets per submission)
- UIS recorder capture no longer NREs every frame with Input System ≥ 1.14.0
  (`Keyboard.allKeys` contains a null IMESelected slot — null-guarded; this was the
  pre-existing headless failure of the recorder roundtrip tests)
- recorder output paths with non-ASCII names (e.g. Chinese) are now emitted quoted —
  `NeedsQuotes` matches the ASCII-only UIS IDENT lexer rule instead of Unicode
  `char.IsLetterOrDigit` (recordings of such scenes previously could not be replayed)
- recording is no longer silently lost on script recompile during play (Recompile And
  Continue Playing): the editor host keeps a SessionState marker + ~1s-granularity partial
  dump and recovers it to the recordings folder as `recovered_*.uis` after the domain reload
- an edit-mode-submitted script no longer stalls forever when entering play mode with
  Enter Play Mode Options "Reload Domain: Off" (play-mode host is now ensured on
  EnteredPlayMode when a script is running)
- exiting play mode during a recording now saves to the configured recorder output
  directory instead of the default

**UCMD executor / UcmdBehaviour**

- `LifecycleExecutor` (UcmdBehaviour bindings): `try`/`finally` blocks and multi-variable
  declarations (`var a = 1, b = 2;`) now execute — both statement kinds previously fell
  through the switch silently; top-level `return` now completes initialization instead of
  failing it
- function call depth limit no longer leaks a depth slot per overflow (≈50 failures made a
  component permanently unable to call any function)
- `UcmdBehaviour` lifecycle-call failures now back off 5s per function instead of
  re-logging/re-throwing every frame (console flooding), and `LastError` reflects the real
  outcome (cleared on success, populated from the executor on failure — previously wiped
  by an unreachable catch)
- `SteppableExecutor` frame path: a function declaration inside a block no longer hangs the
  step debugger on the same statement (missing switch branch never advanced the frame);
  `break` out of a `while`/`foreach` body no longer leaks one scope per break

**Tooling / diagnostics**

- headless test runner now prints the exception stack trace for failed tests (previously
  only the message — NREs were undiagnosable); remaining CS8632 nullable-annotation
  warnings cleaned up (scoped `#nullable enable`/`restore`, 970c389 pattern)
- HeadlessTestProject: com.unity.inputsystem committed as 1.14.0 — the local Unity
  2022.3.62f3c1 (China registry) rewrites the 1.7.0 pin to 1.14.0 on every open, so the
  repo now records the version the environment actually enforces (suite is green on both)
- headless gate no longer reports stale results as a pass: the previous run's results file
  is deleted before Unity launches, and a post-run scan for `error CS` in the Unity log
  fails the run — junction change-scan misses could make Unity run tests against the old
  assembly and exit with a green-looking summary from stale code
- run-tests.ps1 never waits silently: preflight kills stale HeadlessTestProject Unity
  processes and removes a stale Temp\UnityLockfile; Start-Process -Wait is replaced by a
  poll loop printing a progress line every ~15s (elapsed | log size | last log line) with a
  warning after 120s of no log growth; -TimeoutSec (default 1800) kills the Unity process
  tree and exits 3. Exit codes: 0 pass, 1 test/compile failure, 3 watchdog timeout

**Security — UCMD script sandbox**

- Runtime type guard (new `RuntimeTypeGuard`): dangerous capabilities are now blocked by the
  **runtime-resolved `Type`** at the three reflection funnels (static call / instance call /
  instantiation), closing escape chains the source-text checker cannot see — type aliases
  (`var P = System.Diagnostics.Process; P.Start(...)`), `getType()` + `Activator.CreateInstance`,
  `new FileInfo(...).CreateText()`, `AppDomain.Load`, `Marshal.*`, `Delegate.CreateDelegate`,
  `Thread.Sleep` via alias. Newly blocked families: `System.Environment`, `AppDomain`,
  `Activator`, `Delegate`/`MulticastDelegate`, `Marshal`/`GCHandle` (and the whole
  `System.Runtime.InteropServices` / `System.Reflection.Emit` / `System.Net` namespaces),
  `FileInfo`/`DirectoryInfo`, `SemaphoreSlim`/`ManualResetEventSlim`/`Timer`. Scripts that
  previously reached these now fail with a `Runtime safety guard: ...` error
- IO path sandbox hardening: fail-closed on unresolvable paths (previously allowed), and
  directory-boundary check (previously `C:\ProjSecrets` passed the `C:\Proj` prefix check)

**Script Debugger (SteppableExecutor)**

- `break`/`continue`/`return` inside an atomically-executed region (try blocks, function
  bodies) no longer causes runaway re-execution of the same statement — which recursed until
  an unrecoverable `StackOverflowException` crashed the whole editor process; escaped control
  flow is now routed through the frame machinery, and `return` inside `try` reports its value
  instead of a bare `ReturnException` message

**MCP tools / logging**

- MCP `get_logs` gains the `since` parameter (Editor + Runtime): four tool descriptions
  (scan_test/run_tests/refresh_assets/workflow docs) told agents to pass `since`, but the
  MCP tool never declared it — the SDK silently dropped the argument, so a poller could read
  the previous run's `run_tests finished` marker as the current run's result
- an unparseable `since` timestamp is now a protocol error on both Editor and Runtime
  (previously the time filter was silently skipped); entries whose stored timestamp fails
  to parse are excluded while `since` filtering is active (strict polling contract)
- MCP `find_objects` no longer reports an empty result list when the connection drops
  before the response arrives — it now returns `No response from Unity` like every other
  tool (an empty list was indistinguishable from "no such objects in the scene")

### Added

**pair / connection info**

- pair (MCP + CLI + ping) now reports the UnityUse package import form:
  `package_is_link` (junction/symlink vs regular copy) and `package_path` (the actual
  import path under Packages/ — the junction name differs per host project). Agents can
  decide whether source-repo edits reach the paired editor and whether changed files
  need a forced reimport (junction changes are occasionally missed by Unity's change
  scan — the documented reason behind the force-reimport verification protocol)
- CLI `pair --json` now emits the standard envelope on stdout (success result or
  error + exit 1) instead of human-readable text — it previously bypassed the JSON
  pipeline, breaking "stdout is a single parseable JSON document"; the
  multiple-instances case is an error envelope instead of a text list with exit 0

**UCMD language / executor**

- `try`/`catch`/`finally`/`throw` parse-accepted; `finally` has real semantics (runs on
  normal completion, error, and control-flow pass-through), `catch` is degraded with
  per-site warnings
- `default(T)`, `nameof`, `is T` pattern, multi-variable declarations
- Bitwise operators, user implicit/explicit conversions, numeric equality across mixed types
- Hex integer literals (`0xFF`, int -> long -> ulong progression); unsuffixed decimal
  literals typed as `double` (C# alignment); `char` literals; interpolated-string format
  specifiers
- Collection & object initializers on `new T(...) { ... }` and array initializer
  shorthand `T[] x = { ... }`
- `params` expansion, full truthiness in condition positions, typed arrays /
  declarations / generic inference ("type fidelity" batch)
- `getType` builtin, PropUtils serialized-name hints, dual-channel print
  (LLM pitfalls 2-4)
- UIS `scroll` verb (wheel notches, optional target) and quoted-path targets
  (names with spaces, e.g. "Scroll View", copy verbatim from list_hierarchy)
- UIS input recorder: `record_input` command (start/pause/resume/stop/discard/
  status), Ctrl+Alt+R hotkey (rebindable, auto-filtered from captures) and
  Tools/NovaUnityUse/Input Recorder panel (Play & Record combo, live action
  feed, generalization settings); recordings land in `<project>/InputRecordings/`
  with a metadata header (scene/viewport/module/frames)
  (names with spaces, e.g. "Scroll View", copy verbatim from list_hierarchy)
- LLM hints for C#-style function declarations and inactive-object `GameObject.Find`
  pitfalls
- Prefab override reporting on serialized writes to prefab instances

**Tools & workflow**

- `scan_test` / `run_tests` - NUnit test discovery and execution (EditMode)
- `play_mode` and `click_ui` commands (CLI + MCP) for play-mode control and UI interaction
- `profile_analyze` - read the Profiler buffer, worst-frame attribution, dump reports
- Profiler<->log frame-level linkage: log entries carry the Profiler frame index
  (`frame` field, Editor, only while recording) and `profile_analyze` worst frames
  embed `frame_logs` - the logs emitted during that exact frame (joined by frame
  number, not wall-clock)
- TriggerRuleManager - condition/delay/frame rules, atomic actions, pollable markers
- Prefab instance detection (nested / variant / overrides) in `get_object` and
  `list_hierarchy`
- Scene qualified addresses + `DontDestroyOnLoad` scene coverage
- Domain-reload survival for async commands (`refresh_assets`, `run_tests`, ...) and log
  capture
- `--json` output contract on the CLI: single JSON document on stdout, typed errors with
  exit codes, response truncation visibility
- `unity_console_errors`: Unity console Error/Exception logs captured during
  `execute_script` and surfaced in the response - Unity-side rejections (e.g.
  SaveAsPrefabAsset refusing a prefab) are no longer invisible on script success
- `get_logs --exclude <regex>` filter (Editor/Runtime/CLI/MCP)
- Addon-reuse loop: `pair` returns the addon list, probabilistic reuse reminders in
  command responses; new addons `create_game_object` (components + field setup),
  `create_scriptable_object`, and "List Missing Scripts"
- UIS input script system (P0-P2) + UI test playground (drag-out spawns a world object
  that follows the pointer)
- Executor/SteppableExecutor consistency harness (33-case corpus, zero divergence)
- Headless batchmode test runner - one-command full regression, no GUI/editor needed
- Control Panel "允许后台运行" toggle (machine-level): switches the editor to the
  No-Throttling Interaction Mode (background commands no longer starve when the editor
  is unfocused) and forces `Application.runInBackground` with re-application on play-mode
  entry; the user's original Interaction Mode is backed up and restored when toggled off
- Control Panel shows a prominent warning box when background running is not actually in
  effect (editor background-throttled and/or play-mode pause on focus loss - covers both
  the toggle being off and manual drift in the native Preferences window)
- `editor_interaction_mode` field in `pair`/ping responses (Editor only; values
  `default`/`no_throttling`/`monitor_refresh_rate`/`custom`): agents can now diagnose
  "unfocused editor throttles background commands"; CLI `pair` prints a hint when the
  mode is not `no_throttling`

**CI**

- GitHub Actions: .NET build + CLI smoke test, UCMD corpus baseline gate, T4 codegen
  consistency check, self-hosted Unity test job

### Changed

- UIS `click_ui`/`fill_inputfield`/input-script target paths now use the unified
  scene addressing (`scene:` qualifiers incl. DontDestroyOnLoad, leading-slash
  tolerance, same resolution semantics as get_object); interaction verbs report
  "found but inactive" instead of a vague not-found
- Directory.Build.props is now the single source of truth for the version number;
  `UnityUsePackage/package.json` is a derived field synced by publish.ps1 /
  tools/sync-package-version.ps1, and CI fails on drift
- Removed the legacy hand-written lexer/parser; the ANTLR frontend is now the sole
  implementation (all consumers migrated)
- Reflection capability split: reads allowed, property writes routed through
  SerializedObject/PropUtils, `Invoke`/assembly reflection blocked
- Actionable errors that steer agents away from reflection
- `PrefabUtility.GetPrefabAssetType`/`GetPrefabInstanceStatus` return enums instead of
  strings; unmatched static-API overloads raise "no overload matches" instead of silent
  degradation
- `Application.runInBackground` reported in ping/pair responses

### Fixed

- UIS injected backend: `type` verb mapped digit characters to wrong keys
  (Input System's `Key` enum runs Digit1..Digit9 consecutively with Digit0 last,
  so "Digit0 + n" arithmetic put '1'..'9' on incorrect keys)
- UIS injected backend: mouse button masks were built from the zero-based
  `MouseButton` enum, so left clicks pressed nothing and right/middle were
  shifted one position (surfaced by headless runs without real input devices)
- Static member assignment no longer silently no-ops
- Game-view screenshot capture includes overlay UI
- Editor-side auto-revival of the named-pipe service after failures/domain reloads
- Function scopes isolated from the caller
- Sandbox: consistent deny-list matching, main-thread freezing calls blocked with hints
- `run_tests` refuses a dirty scene instead of hanging on Unity's save dialog
- Enum parameters usable as method arguments
- Negative `depth` treated as unlimited recursion
- `get_logs --since` scoping via refresh marker logs
- CLI: never silently switches to a different Unity instance; reload-window retry and
  unresponsive-state hints; negative instance-id arguments parse correctly
- Culture-invariant string operations across CLI/Core/Server/package
- `log()` joins all arguments with spaces; CLI prints an explicit empty-output marker
- CLI/MCP auto-retry once on transient pipe errors (domain-reload window)
- `refresh_assets` works with the Editor window unfocused and completes imports before
  returning
- UCMD script failures emit `[UCMD]` console logs (visible to `get_logs`); public-member
  assignment failures no longer silently swallowed
- Static Unity API generics honor script `using` directives; previously-dropped overload
  arguments passed through (`Instantiate` position/rotation/parent, `Destroy(obj, t)`, ...)
- PropUtils: loud failure on null-to-inline-class assignment, element-wise collection
  reads, argument-mismatch diagnostics with candidate signatures
- Custom serializable structs assignable via reflection fallback (boxedValue rejects
  them), with an undo snapshot taken before the write
- Runtime server detaches from its parent before `DontDestroyOnLoad` - the service
  survives scene changes in Players
- `run_tests`/`scan_test` collect all failure kinds with messages/stacks and wait for
  compilation to settle before starting

### Fixed

- capture_screenshot crashed the whole Unity process under batchmode -nographics
  (headless suite + CI): the 2026-10-22 background game-view fallback
  (TryManualOffscreenCapture) assumed RenderTexture.GetTemporary would fail without a
  graphics device — it does not, and the code ran on to Camera.Render(), which is a
  NATIVE crash (CameraScripting::Render; a C# catch cannot intercept it — the headless
  suite died mid-run with an empty results file). Both render paths now check
  SystemInfo.graphicsDeviceType up front: the game-view fallback returns its failure
  reason ("no graphics device — use -WithGraphics or a GUI editor"), the scene-view
  DoCapture throws a managed InvalidOperationException that the existing caller turns
  into result.error. Verified headless 1231/0/10 (the crashing test now exercises its
  "reports reason" branch); with graphics (interactive runner / -WithGraphics) behavior
  is unchanged
- Windows firewall prompt on UnityUse startup (client-side UDP discovery, protocol v2):
  the CLI/MCP discovery bound UDP 19876 to RECEIVE beacons — unsolicited inbound packets
  (any beacon on the LAN, or a same-machine Player's loopback broadcast) triggered the
  "allow access" dialog for UnityUse.exe / UnityMcpServer.exe, and only when traffic
  happened to be present ("sometimes"). The package side was never the source: the
  Editor opens no sockets at init (named pipe only), the beacon was send-only, and the
  TCP/beacon server requires a manually-placed MonoBehaviour. The discovery protocol now
  inverts to probe-response: clients bind a RANDOM port, broadcast a NOVAUNITY_PROBE_V2
  probe to 255.255.255.255:19876, and the Player-side UdpBeacon (now listening on 19876)
  unicasts the beacon JSON back to the probing port — replies match the outbound session
  state, so the firewall never prompts; the Player's UDP listener shares the existing
  per-exe firewall authorization with its TCP listener. BREAKING (experimental
  remote-Player feature, same-version deployments): v1 Players (broadcast-only) are no
  longer discovered by v2 clients and vice versa; with multiple Players on one machine
  only the first to bind 19876 answers probes (others stay reachable via direct
  host:port). Round-trip + garbage-packet-ignore tests (UdpBeaconProbeTests);
  Docs/ARCHITECTURE.md protocol section rewritten
- Publish.ps1 NU1103 after the machine's .NET SDK updated in place (10.0.204 →
  10.0.402): the new band implicitly requires Microsoft.NET.ILLink.Tasks >= 10.0.13,
  which the huaweicloud-only NuGet source doesn't carry (max stable there is 10.0.12;
  the old band's 10.0.12 is what the local cache had). NuGet.config now lists nuget.org
  as a second source — the package is in the local cache after one restore, so future
  restores survive nuget.org being unreachable again. Freshly published binaries
  smoke-verified to carry the run2 fixes (enum names, generic inference)

**run2 retest defect batch (D11/D14/D17/D18, 2026-10-14) — D11 reopened with a repro
and closed, D14 root-caused after the earlier "likely Unity-native" deferral**

- D11 (P0, DSH face): execute_script/execute_code `args` silently fell back to @param
  defaults. Root cause is a form mismatch, layer-split: the dsh-plugin declares `args`
  as `type: 'json'`, which compiles to an unconstrained schema — models routinely emit
  the JSON object as a STRING under it; the plugin forwarded the string verbatim, and
  the Editor-side parser only accepted JTokenType.Object, dropping the string silently
  (success=true). Two-layer fix: the plugin normalizes string-form args to the object
  (and rejects non-object JSON loudly), and ScriptCommands.ParseArgsToken additionally
  accepts a JSON-encoded object string while turning every other malformed shape
  (number/array/invalid JSON string) into an explicit error instead of silent
  default-fallback. Verified end-to-end against a live editor through the built plugin:
  both the object and string forms now return the injected values (a=7;b=hello);
  CLI face unchanged (parses JSON itself); @param type convergence unchanged
  (lossy values still error). MCP face structurally safe (Dictionary<string,object>
  binding rejects a string loudly)
- D14: scene no longer re-dirties after an in-script save. Root cause (reproduced
  live, all faces): property writes go through PropUtils → `Undo.RecordObject`; the
  pending undo records commit at END OF FRAME — i.e. AFTER the script's
  SaveOpenScenes returns isDirty=False — and the commit re-marks the scene dirty, so
  the next read-only script reports isDirty=True (agents compensated by
  double-saving). EditorSceneManager.SaveScene/SaveOpenScenes now flush pending undo
  records (Undo.FlushUndoRecordObjects) BEFORE saving, so the dirty flags land before
  the save. Live-verified with the exact runner sequence: writes + save now stays
  isDirty=False across subsequent read-only scripts. Notably Undo.AddComponent alone
  (without property writes) never reproduced — batchmode differential probe isolated
  RecordObject as the trigger
- D17: enum reads via the SerializedObject channel return the boxed enum again —
  `light.type.ToString()` gave "2" (numeric text), tripping every enum-name
  self-check. Root cause: Unity 2022.3's SerializedProperty.boxedValue for Enum
  properties returns the underlying System.Int32, not the boxed enum (the 2026-10-12
  eval fix relied on that assumption). ReadEnumAsBoxedEnum now recovers the real enum
  type — managed field first (MonoBehaviour serialized enum fields), then the
  de-m_-prefixed public property (native wrapper classes like Light have no managed
  m_Type field) — and boxes via Enum.ToObject(intValue) (raw-value channel, alias-
  safe); reflection-unrecoverable shapes (nested/array paths) fall back to int.
  Live-verified: type=Point/rt=LightType, equality against LightType.X works
- D18: generic static methods now infer a single type argument from a plain-T
  parameter — `PrefabUtility.GetCorrespondingObjectFromSource(go)` without `<T>`
  previously died with "no overload matches" (agents burned calls rediscovering the
  explicit-generic form). Two defects fixed: (1) BuildProvisionalCandidates' inferred
  candidates were never wired into the three-strategy matching (a no-typeArgument
  call matched against the OPEN generic definition — string.Join inference only ever
  guarded params packing); (2) inference now also covers parameters typed exactly T
  (GetCorrespondingObjectFromSource<T>(T)), not just IEnumerable<T>. Open generic
  definitions can no longer leak to Invoke (zero-arg generics like Make<T>()
  vacuously matched strategy 1 and threw a cryptic ArgumentException): unresolved
  candidates count as no-match. Uninferable generic calls get explicit guidance
  ("type inference could not fill <T> ... pass them explicitly, e.g. Name<ConcreteType>(...)").
  Live-verified: both the inferred and explicit forms execute against a live editor
- dsh-plugin: execute_code parameter description corrected — System.Linq is no
  longer default-imported (stale text from before the System.* convergence)

**D15/D16 investigation outcome (not product defects; documented)**

- D15 "AssetDatabase.CreateFolder only writes memory": not reproducible in a healthy
  editor — CreateFolder lands folder + .meta on disk immediately (live-verified). The
  observed signature (IsValidFolder=True while the disk folder is missing, then
  CreateAsset "Parent directory must exist", retries failing identically) is the
  stale-AssetDatabase-cache state after the disk folder was deleted BEHIND Unity's
  back by an external process (reproduced artificially: behind-the-back delete →
  byte-identical error). IsValidFolder/CreateFolder consult the database;
  CreateAsset requires the disk directory. Agent guidance documented in SKILL.md
  gotchas: create folder + asset in the SAME script; if IsValidFolder disagrees with
  the disk, an external process deleted the folder — recreate it file-system-side
- D16 "refresh_assets deletes non-baseline Assets folders": verified NOT
  NovaUnityUse — live-tested the full command flow (ForceSynchronousImport|ForceUpdate
  Refresh + compile request + domain reload + post-reload rerun) with an empty
  FS-created Assets folder: the folder survives, imported with its .meta (twice).
  Code audit: no production path deletes asset folders (all Directory.Delete /
  DeleteAsset calls live in test cleanup). The likely external deleter is the
  benchmark orchestrator's git baseline restore (git clean/checkout removes the
  UNTRACKED FS-created folder). refresh_assets' exact side-effect boundary is now
  documented in Docs/Tools.md

### Fixed

**macOS: `scan` found zero editors and every paired command failed (pipe enumeration hardcoded /tmp)**

- .NET lays Unix named-pipe sockets at `GetTempPath()` with a `CoreFxPipe_`
  prefix — `/tmp` on Linux, but `$TMPDIR` (`/var/folders/<…>/T/`) on macOS.
  The enumerator only looked in `/tmp`, so on macOS `scan` listed nothing AND
  every paired command failed after its 20s pipe-visibility preflight (`pair`
  still worked — it connects by name directly). The enumerator now scans
  `GetTempPath()` with an extra `/tmp` fallback, each with and without the
  `CoreFxPipe_` prefix. Windows enumeration untouched.
- The MCP Server's temp-dir log moved out of the pipe-name namespace:
  `unity_use_server.log` → `unity-use-server.log` (the old name matched the
  `unity_use_*` enumeration glob and showed up as a phantom "server.log"
  instance in `scan`).

### Added

**Env-configured client-side file logging — one contract across CLI, MCP Server and dsh-plugin**

- `UNITYUSE_LOG_FILE=1|<path>`: append Info/Error to
  `$TMPDIR/unity-use-<component>.log` (`unity-use-cli.log` /
  `unity-use-mcpserver.log` / `unity-use-dsh.log`) or an explicit path;
  unset = off. `UNITYUSE_DEBUG=1`: add DEBUG-level traces (connection
  setup, wire traffic). Files >5 MB rotate to `.old` at startup. Log file
  names stay outside the `unity_use_*` pipe-enumeration glob. Off by
  default everywhere; CLI `help` documents it.

### Changed

- **MCP Server no longer writes a log file unconditionally** — the old
  always-on `unity-use-server.log` carried only the startup line (Debug was
  hard-disabled), which nobody read. Opt in with `UNITYUSE_LOG_FILE`.

### Fixed

**dsh-plugin: pipe connections and `unity_use_scan` broken on Unix**

- The Node transport resolved pipes to the literal path `/tmp/<name>` —
  but Node (unlike a .NET client) applies no `CoreFxPipe_` prefixing, and
  .NET servers lay sockets at `GetTempPath()/CoreFxPipe_<name>` (macOS
  `$TMPDIR`, Linux `/tmp`). The transport now resolves that path itself;
  `unity_use_scan` enumerates `os.tmpdir()` + `/tmp` (union) like the C#
  enumerator. Windows paths unaffected.

### Fixed

**Game-view screenshots never landed on a background (unfocused/minimized) editor on macOS**

- macOS stops painting GUI frames for background windows outright — live
  probes showed Repaint / QueuePlayerLoopUpdate / RepaintAllViews all fail
  to advance `renderedFrameCount`, so ScreenCapture's "next rendered frame"
  never happens and the 5s watchdog timed out with no file. The watchdog
  now falls back at 2.5s to an off-screen composite: display cameras (same
  filter as the Game view, depth-ordered) render into a temp RT through the
  same RT+ReadPixels pipeline as the Scene path (which never had this
  problem — it bypasses the window), then the file is written.
- Overlay UI is composited on top by temporarily switching root overlay
  canvases to ScreenSpaceCamera with a dedicated orthographic camera
  (culling mask built from the canvases' actual layers — not hardcoded to
  the "UI" layer; `clearFlags=Nothing` stacks it over the world pass),
  restored immediately, including on failure. Coverage is verified first:
  ScreenSpaceCamera canvases whose worldCamera is NOT covered by the
  off-screen pass (disabled / RenderTexture-bound / missing) would make a
  plausible-but-wrong composite (overlay present, background missing) —
  in that case the overlay switch is skipped and the marker discloses
  `ui=partial(...)`, pointing agents at `get_object` for UI
  hierarchy/layout structure. Correct compositions disclose
  `ui=composited`/`none`. The completion marker discloses
  `backend=manual_rt` vs `screencapture`. Foreground and play
  mode keep the native path (verified unchanged).
- get_object UI screen geometry honesty (2026-10-22): layout is now
  force-refreshed on read (`Canvas.ForceUpdateCanvases`), so UI edits made
  in a background editor are reflected immediately — verified live
  (VerticalLayoutGroup spacing 5→30 moved a child by exactly 2×Δ on the
  next read). The edit-mode disclosure is focus-honest about the remaining
  gap: focused editors report "layout force-refreshed on read"; background
  editors disclose that the canvas size may lag the current game view
  (live-measured 745×464 vs Screen 1985×695; renderMode toggling and
  forced rebuilds cannot sync it on demand) — rect values are pixels in
  that possibly-stale coordinate space, so screen-mapped values must not
  be treated as true screen coordinates. Hierarchy, components and
  serialized data stay valid.
- `screen_size` now reports the actual render target — the canvas size for
  UI, the camera's pixel size for 3D — instead of `Screen.width/height`.
  In edit mode `Screen` reflects the focused EditorWindow (documented
  Unity editor behavior since 2011; live-flipped between 2880×40 /
  1985×695 / 1495×1011 in a background editor), so `screen_rect` and
  `screen_size` previously could disagree by 2× or worse. Verified live:
  screen_size 746×464 against a real 746×464 capture, same coordinate
  space as screen_rect.

### Changed

- Control Panel 后台运行 scope note is now platform-aware: on macOS it
  discloses that a backgrounded editor does not render the Game view
  (window-system painting stops; editor commands are unaffected and game
  screenshots automatically fall back to off-screen composition), while
  Windows/Linux keep the previous "editor keeps refreshing and rendering"
  wording. Grounded in the same live probes as the screenshot fallback
  above; the note also appears in the enable log line.

## [0.1.0] - 2026-03-17 to 2026-07-22

### Added

**UCMD language / executor**

- Explicit type declarations, fully qualified type names, `using` namespace directives
- `as` casts and parenthesized cast expressions; chained assignment
- Object literals; `new T[size]`; multiline array initializers
- Generic instantiation incl. nested/multiple type arguments
  (`new Dictionary<string, List<int>>()`); dotted generic type arguments
- Null-conditional operators `?.`, `??`, `??=`
- LINQ extension methods and general extension-method support
- `foreach` with explicit type annotations; top-level function definitions
- Implicit type aliases (`PropUtils`, `DebugUtils`, ...), `UnityEngine` default using,
  LayerMask/RectTransform in the core type cache
- Operator overloads via reflection (Vector types and friends)
- Optional method parameters (defaults filled) and enum argument resolution
- Qualified static member access (`Physics.gravity`); global-call fallback to
  `UnityEngine.Object` statics (`Destroy`, `Instantiate`)
- Type-checked explicit declarations (runtime validation; numeric widening and
  subclass-to-base allowed)
- Static members on generic classes (`Foo<T>.Member`); `using` short names as generic
  type arguments
- Type diagnostics builtins: `findType`, `canResolveType`, `listAssemblies`,
  `listTypesInAssembly`; global-namespace types resolvable by short name
- Read-only whitelist of `System.IO.File`/`Directory`, path-sandboxed to the project root
  and Unity application-data directories
- `parseJson` builtin and DebugUtils diagnostics functions
- LLM hint checker for common error patterns; variable dump attached to runtime errors;
  root-cause diagnosis and actionable fixes on type-resolution errors
- Execution timing with slow-statement warnings

**Tools**

- `find_objects`: regex + type filtering, `path`/`instance_id` scoped search
- `get_object`: `active_self` / component enabled status, auto-included serialized fields
  for custom components, prefab assets (`scene_path` - renamed from `path`, breaking),
  ScriptableObject assets (`.asset`)
- `list_hierarchy`: `scripts_only` filter, `instance_id` parameter, prefab assets
  (`asset_path`)
- `find_references` (xref) tool
- `get_logs`: regex message filter
- `refresh_assets`: force compilation (auto-stops Play mode first)
- Truncation flags on `find_objects`/`find_references` results
- Property printer: iterates all serialized fields, layer names, resolved scene/asset
  paths for object references, layout_source analysis, higher limits (50 props / 200 chars)
- PropUtils reads/writes `Generic` and `ManagedReference` (`[SerializeReference]`)
  serialized property types
- ping/pair responses report Unity version, render pipeline, current scene, `is_playing`

**Editor integration**

- Hierarchy context menus (NovaUnityUse submenu): Copy Scene Path (+ InstanceID),
  Copy Hierarchy (depth submenus), Copy Object Info
- Control Panel execution limit settings UI
- Script Debugger: step-into, run-to-cursor, VSCode DAP support
- UcmdBehaviour - bind UCMD functions to MonoBehaviour lifecycle events
- ScriptRunner API - run UCMD programmatically from C# (`DoFile`/`DoString`)
- Script Debugger restores script and metadata across domain reloads, shows return values
- Addon Browser; `find_assets` addon
- IDE support: VSCode extension + JetBrains TextMate bundle for UCMD syntax highlighting
- Unity 2021 compatibility (boxedValue fallback)

**Runtime / transport**

- Runtime Live Debug: built players accept commands (pipe listener)
- TCP transport + UDP beacon discovery - connect to Unity Players over the LAN
- Runtime implementations of `get_object`/`find_objects` (shared SceneSearch), `get_logs`
  ring buffer with `log_file_path`, `capture_screenshot` via ScreenCapture
- `IsRemote` detection (localhost vs remote TCP)
- IL2CPP players: named-pipe server skipped, ANTLR parser default

### Changed

- License changed from MIT to Apache License 2.0
- Stateless connection mode: every tool call auto-connects, no persistent connection
- Expression statements strictly require a semicolon (previously optional)
- CLI: interactive mode removed, parameter names aligned with MCP tools, `--help`
  everywhere, command aliases, unrecognized arguments are an error
- Parser frontend migrated to ANTLR4 (intentional relaxations, human/LLM-friendly parse
  errors); debug toolchain migrated; executor tests run through the new frontend
- AST nodes and visitor interfaces generated by T4 templates
- `#nullable enable` across the package (~22 files, warnings cleared)
- CLAUDE.md renamed to AGENTS.md
- Publish pipeline: Linux/macOS `.tar.gz` packaging with executable permissions,
  version read from Directory.Build.props

### Fixed

- Named-pipe stability: buffer limit + partial reads causing dropped connections, two
  concurrent-call races ("pipe is ended"), domain-reload NRE, orphaned pipe handles,
  proper command timeouts
- Unity 2022+: `FindProperty` never returning null broke property lookup
- `AmbiguousMatchException` on ambiguous property access
- `get_logs` count filter returned the oldest N instead of the newest N
- TMP text extraction never worked (dead conditional compilation) - switched to runtime
  reflection
- RuntimeThreadDispatcher main-thread race condition
- CLI: paths with spaces, `depth` off-by-one, UTF-8 console output, `instance_id` shown
  by default, stale configured pipe auto-reconnects
- Linux pipe scanning (`CoreFxPipe_` prefix)
- Protocol message limit raised 64 KB -> 256 KB, with a descriptive error on oversized
  responses instead of null
- Silent null propagation removed: errors thrown at the origin with source location; null
  `gameObject`/`transform` produce actionable hints instead of downstream NREs
- `number + string` concatenation in `+`; `.member < expr` no longer misparsed as a
  generic method call
- `llm_hints` hoisted to the top level of the execute_script result (returned even on
  parse errors)
- Runtime players set `Application.runInBackground = true` (prevents pipe timeouts when
  the window loses focus)
- `list_hierarchy` path queries include the target object itself
- `PropUtils.SetProperty` handles array/`List<T>` serialized properties
- Method-not-found errors include the actual argument types

## [v0.0.1-alpha] - 2026-03-17

Initial prototype (developed 2026-03-11 to 2026-03-17).

### Added

- MCP Server (.NET 8, stdio) talking to the Unity Editor over Named Pipes with a
  length-prefixed JSON protocol and auto-discovery
- Editor package with auto-start service: `list_hierarchy`, `get_object`, `find_objects`,
  `get_logs`, `execute_script`
- UCMD script executor core: variables, `while`/`for`/`if`, `break`/`continue`, compound
  assignment, `++`/`--`, ternary, array literals, enums, `return`, variable scope
  checking, string interpolation
- Runtime errors carry MCP script line numbers and a filtered C# stack trace
- Unified parse-error reporting via an `errors` array (multiple errors collected per run)
- Static method calls on type keywords (`string.Format`, `int.Parse`) and Editor APIs
  (`AssetDatabase`, `PrefabUtility`); generic method invocation (`GetComponent<T>()`)
- Script Debugger window (validation, execution, single-stepping, parameter panel for
  `@name`/`@param` metadata)
- Addon system: parameterized `.ucmd` scripts with `@name`/`@param` metadata
- UnityUseCore shared library + UnityUseCli (full command set, auto-connect, `--args`)
- UnityUse CLI skill template and self-contained multi-platform publish scripts
- PropUtils serialized-field access; SerializedObject-based property writes (Undo support)
- `capture_screenshot` (Scene/Game view)
- GameObject InstanceID identification
- MCP documentation tools (workflow, script_ref)
- Reflection member cache for faster execution
- MIT License

### Changed

- `execute_script` accepts script file paths only: the inline `script` parameter was
  removed (JSON-escaping issues), `script_path` is required, `delete_on_success` cleans
  up temp scripts
- Editor response serialization switched from `JsonUtility` to Newtonsoft.Json

### Fixed

- Same-name sibling path resolution
- `Destroy`/`DestroyImmediate` behavior in Editor mode
- `FindObjectOfType`/`FindObjectsOfType` reflection overload ambiguity
- Pipe state cleanup after disconnect, enabling reconnect
- Control panel communication log toggle not taking effect
- Unity objects returned from scripts failed JSON serialization (circular references) -
  `UnityObjectConverter` serializes them in summary form
- Static method overload matching (ordered exact/assignable/convertible/default-arg
  resolution)
- `AddComponent` uses `Undo.AddComponent` in Edit mode; `==`/`!=`/truthiness respect Unity
  fake-null
- Undeclared variable usage throws with name and location instead of returning null
- `list_hierarchy` nested-children population

## Updating this file

- When a commit changes user-visible behavior, add a line to the topmost (open) section
  under Added / Changed / Fixed / Removed. Conventional-style commit subjects
  (`feat`, `fix`, ...) make this a copy-edit.
- On release: date the section, bump the version in `Directory.Build.props`, run
  `tools/sync-package-version.ps1` (updates `UnityUsePackage/package.json`), commit both
  together, `git tag` it, and open a new empty section on top.
- Released sections are frozen; correct factual errors in place instead of rewriting.
