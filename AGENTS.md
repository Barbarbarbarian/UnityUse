# AGENTS.md

This file provides guidance to AI coding agents when working with code in this repository.

## Project Overview

UnityUse enables AI Agents to interact with Unity (Editor and Runtime Player) via CLI and MCP. It also provides standalone Unity editor enhancements (hierarchy context menus, UCMD script debugger, addon system). The project consists of four components:

- **UnityMcpServer**: .NET 10.0 MCP Server (C#) - interfaces with AI Agents via stdio
- **UnityUsePackage**: Unity package (C#) - interfaces with Unity via Editor API and runtime MonoBehaviour, contains UCMD script executor
- **UnityUseCore**: .NET 10.0 shared library (C#) - common models and services shared between MCP Server and CLI
- **UnityUseCli**: .NET 10.0 CLI tool (C#) - command-line interface for controlling Unity without MCP

The TypeScript clients sit outside that solution. `dsh-plugin/` (DeepSeek Harness plugin) and `UnityUseTsCli/` (a TypeScript engine for the same CLI command surface as UnityUse.exe — one dependency-free `dist/UnityUse.mjs` for skill platforms that reject binaries) are both built on **UnityUseTsCore**, the shared TypeScript library (wire protocol core in `src/core/`, Node transport in `src/node/`; zero dependencies and no package manifest by design — consumers import its sources by relative path). Its rules live in `UnityUseTsCore/AGENTS.md`; `UnityUseTsCore/tests/boundary.test.ts` enforces the import direction. The TS CLI's parity discipline (recorded goldens, help text read from the C# engine) lives in `UnityUseTsCli/AGENTS.md`.

Communication uses a length-prefixed JSON protocol over Named Pipes (local Editor) or TCP (local/remote Runtime Player), with UDP beacon for auto-discovery.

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

# Or the published CLI (no dotnet needed):
#   Publish/UnityUse_Latest/win-x64/unity-use/bin/UnityUse.exe
# Notes: `pair` takes a project path (full, path suffix like `Dev/MyGame`, or just the
# project folder name), the FULL pipe name (e.g. `unity_use_myproject_a1b2c3d4`), or
# host:port — pipe names carry a path-hash suffix (2026-10-27); scan lists them with
# project paths. Saved configs self-heal across pipe renames by project path.
# `execute_script` does not echo return_value — Debug.Log it and read via `get_logs --filter`.
# Connection config: .unityuse/connection in the current working directory (TCP or pipe).
# Global `--json` (or env UNITYUSE_JSON=1) on ANY command: Unity JSON response on stdout.
# Contract: success -> {"id","success":true,"result","timestamp",...} (exit 0); ANY failure (Unity handler
# exception, business error like invalid regex, connection failure, protocol limit) ->
# {"id","success":false,"error":{"message","type","exit_code","retryable"},"_reminder",...original fields like result}
# Envelope-level "timestamp" (2026-10-31): stamped at request receive, before any handler effect runs —
# every effect of the command (sync output + async markers) is logged at or after it. Universal re-entry
# anchor: pass it to get_logs --since / await_log --since to scope exactly that command's logs. Never use
# remembered wall-clock times as anchors — this field is the only sanctioned clock handle.
# (typed exit codes = f(error.type): unity=1 cli=2 connection=3 protocol=4 timeout=5, SIGINT=130,
# SIGTERM=143-Unix-only; locked by tools/ExitCodeMappingTests.cs, "help" embeds the full table).
# type: unity|connection|cli|protocol|timeout. Streams: text-mode errors go to stderr;
# --json keeps stdout a single parseable document — Unity-side failures print the full
# envelope (incl. result.errors[]) on stdout, local failures (connection/usage) print it
# on stderr with empty stdout. get_object --json additionally transforms componentDetails[].properties
# into the structured [{key,value,display}] array and renames children_summary -> children.
# Client-side file logging (off by default; CLI, MCP Server and dsh-plugin share the contract):
#   UNITYUSE_LOG_FILE=1|<path> -> Info/Error appended to $TMPDIR/unity-use-cli.log (or <path>).
#   UNITYUSE_DEBUG=1           -> adds DEBUG traces (connection setup, wire traffic,
#                               await_log per-poll connect/query timings + failure reasons)
#                               to the LOG FILE ONLY (2026-11-18, run3f: Debug/Info once wrote
#                               stderr - 346 noise lines per benchmark run drowned the error
#                               channel; stderr now carries Error only; live stream = tail -f
#                               the log file).
#                               Server-side failed-send warnings name the command and response
#                               size (they fire when a reply outlives its client: slow dispatch,
#                               client killed, machine-sleep boundary); stale-response drops
#                               (client connection replaced, pipe generation moved on) are
#                               graded: read-only commands log routine bookkeeping at info,
#                               side-effecting/unknown commands warn "already ran — a client
#                               retry re-runs it" with the request id (get_logs --filter <id>
#                               answers "did it execute"; classification table lives in
#                               StaleResponseDrop, new read-only commands register there);
#                               files >5MB
#                                 rotate to .old at startup. Log names never match unity_use_*.

# ⚠️ NAMED-PIPE "Access to the path is denied" PITFALL (diagnosed 2026-10-02, culprit identified:
# DSH/deepseek-harness sandbox — packages/sandbox/sandbox-windows-acl, grantWrite() in acl.ts):
# If CLI/published exe fails with "Connection failed: Access to the path is denied." while
# `dotnet UnityUseCli/bin/.../UnityUse.dll` WORKS, elevated PowerShell WORKS, and the same exe
# copied OUTSIDE the repo works — that is NOT a code bug. Any DSH session with the default
# `workspace-write` permission mode labels the workspace root with an INHERITABLE LOW NTFS
# integrity label (+ a path-hash-derived S-1-4-* capability ACE, + an Everyone FILE_DELETE_CHILD
# deny) on its first sandboxed shell command; the label is STANDING — it outlives the session and
# is never auto-revoked. Every build artifact then inherits Low, runs as a Low-IL process, and
# Windows No-Write-Up denies CreateFile on named pipes created by other (Medium-IL) processes —
# the Unity editor pipe included. Not filter-driver/DACL/Defender, and NOT ZCode (no ACL code).
# One-line check + fix (run from repo root, any elevation):
#   icacls UnityUseCli/bin/Release/net10.0/win-x64/UnityUse.exe | grep -i mandatory   # "Low" = hit
#   icacls . /setintegritylevel (CI)(OI)Medium        # fix (Git Bash: prefix args with // or use cmd)
# Prevention: DSH_PERMISSION_MODE=read-only or danger-full-access when starting DSH on this repo
# (read-only/danger modes never label; workspace-write ALWAYS labels, switching later does not
# remove an existing label). ZCode's dangerouslyDisableSandbox is unrelated and does not restore
# Medium. The S-1-4-* and Everyone-DENY ACEs left behind are harmless; report the standing-label
# behavior to deepseek-harness (their README acknowledges the limitation).

# LIVE-EDITOR COMPILE VERIFICATION PROTOCOL (verified 2026-09-16 after three false "clean" rounds):
# Plain refresh_assets + "no error logs" is NOT proof — junctioned package changes are often
# missed by the change scan (compile never runs, so no errors exist to log), and UCMD print()
# goes to the script result only, NOT the console/get_logs capture (sentinels must use Debug.Log).
# Step 0 (2026-10-31): every refresh_assets response carries `script_compile` (state + note) —
# the server-side freshness verdict; `UnityUse status` pulls the full snapshot
# (identity/play/compile/USL). Read those before hand-rolling any freshness check.
# Completion verdict (2026-11-27): `script_compile.compiled_assemblies` lists the assemblies that
# refresh actually rebuilt (dll written at/after the refresh start). The `refresh #N in a row with
# nothing to compile` pointer only counts refreshes with none — a brand-new assembly compiled from
# not-yet-imported files is reported as compiled, never as a no-op (NU-118).
# Failed state (2026-11-25): failed_assemblies = assemblies that failed in the LAST compile round
# only; blocked_assemblies/blocked_by = assemblies skipped because an upstream dependency failed
# (earlier errors are stale — fix the failed roots, do not edit the blocked ones); first_error comes
# from a root failure. Classification needs the asmdef dependency graph; graph unknown → every
# ledger entry is listed as failed (fail-closed). The CS0246 `[UnityUse][asmdef]` hint consults the
# same graph: "already references" (→ gives the using line), all owners of an ambiguous short name,
# and why a reference cannot be added (cycle / Editor-only / test assembly).
# Its cutoff is NOT the dll mtime (verified 2026-11-06, UnitySandbox experiments): CompileWindowLedger
# (Library/UnityUse.compile-windows.json) records each build's compilationStarted time per assembly.
# Bee EARLY-CUTS identical output (touch / git checkout / revert-to-last-good): Csc reruns, but
# ILPostProcess + CopyFiles are skipped, the dll mtime never moves, and Unity fires
# assemblyCompilationNotRequired INSTEAD of assemblyCompilationFinished — any "success = Finished
# event" or "fresh = dll newer than source" logic is wrong in exactly that case. A source saved
# while Csc runs is missing from a dll that is newer than the file → reported as raced_assemblies.
# Player script compiles (PlayerBuildInterface/BuildPlayer) share these events but emit them with
# the player output path (Temp/<out>/Foo.dll) and isCompiling is ALSO true during them — domain
# is only distinguishable by path; both ledgers filter on Library/ScriptAssemblies/ (verified
# 2026-11-10, UnitySandbox: player-defines errors must not fake editor compile_failed).
# Reliable sequence when verifying against a connected editor:
#   1. Force-import every changed .cs/.asmdef via execute_script:
#      AssetDatabase.ImportAsset("<pkg>/<relpath>", ImportAssetOptions.ForceSynchronousImport)
#      followed by AssetDatabase.Refresh() and a Debug.Log("SENTINEL ...") — the junction name
#      differs per host project (read it from compiler error paths or package.json; e.g. MyGame =
#      "Packages/UnityUsePackage"), do not guess.
#   2. get_logs --filter "SENTINEL" must show it (proof the import pipeline ran).
#      ⚠️ ImportAsset does NOT compile: request it explicitly via
#      UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation().
#   3. Only then trust get_logs --level=error — checked twice, a few seconds apart.
#      ⚠️ Zero error entries is NOT compile-passed evidence by itself (D20, 2026-11-25): a newly
#      added/renamed embedded package can dodge the first refresh entirely while the summary reads
#      success, and the following run_tests goes green with that package's test assembly missing.
#      Wait for the task completed marker, and for test runs read the result's per-assembly
#      `assemblies[]` counts — compare totals against the previous run before declaring green.
#      (1.0.2, NU-87: the mechanism is now understood — one refresh REGISTERS such a package but
#      its compile set lags one round behind; refresh_assets self-heals with an in-task catch-up
#      import+compile, and whatever is still missing is disclosed in the completion verdict's
#      `missing_packages`. Keep the assemblies[] discipline anyway — it is the pull-truth check.)
#   4. Entering play mode forces a compile that blocks on errors — check errors after play_mode
#      timeouts instead of retrying blindly.
#   5. BACKGROUND IS NOT A UNIVERSAL COMPILE/RELOAD GATE (Windows/macOS 2022.3.62f3c1):
#      unfocused EditMode keeps the update-driven command pump alive at a reduced rate;
#      No Throttling does not remove that background limit. Explicit refresh/compilation can
#      complete without foregrounding, but automatic file discovery may pause while backgrounded.
#      After step 2, count "Begin MonoManager ReloadAssembly" occurrences in the Editor.log
#      (~/Library/Logs/Unity/Editor.log on macOS) before and after. If it does not rise, inspect
#      modal dialogs/synchronous main-thread work, the compile request and Bee/errors, Play state,
#      and assembly-reload locks; on macOS also check menu/native-panel tracking and App Nap.
#      Foregrounding is for dismissing an actual UI blockage, not a universal compilation fix.
#      Testing against a not-yet-reloaded assembly silently verifies stale code.

# Run package tests HEADLESS (no GUI, no connected editor; run before pushing executor/grammar changes):
# ⚠️ `dotnet build mcp-unity.sln` does NOT compile UnityUsePackage — Unity-side code lives in
# Unity-generated projects outside the sln, so a green sln build proves nothing about package
# files (a green build + broken package cost a wasted headless round, 2026-10-31). The headless
# run IS the package's compile gate. Also: a C# `using Namespace;` does not import NESTED types
# of classes in that namespace — nested verdict/result classes must be referenced fully qualified
# (e.g. RefreshCompileNote.ScriptCompileVerdict).
pwsh tools/headless-tests/run-tests.ps1
# (Windows PowerShell 5.1 also works: powershell -ExecutionPolicy Bypass -File ...; scripts stay dual-compatible.)
# Unity batchmode against tools/HeadlessTestProject (junction to this package, recreated by setup.ps1).
# Reflectively runs ALL UnityMcp.Runtime.Tests + UnityMcp.Editor.Tests [Test]s via
# -executeMethod UnityUse.Test.Editor.AntlrTestRunner.RunHeadless — bypasses the TestRunnerApi
# discovery gap (Runtime.Tests is invisible to run_tests) and its LogAssert policing.
# Results -> Temp/headless-results.txt; failures exit with code 1. First run imports the
# host project (slow, one-time); later runs reuse the Library cache (~seconds).
# NUnit Assert.Ignore counts as ignored, not failed (e.g. SceneAddressTests under unnamed scene).
# TWO RUNNER DIVERGENCES (byte us in interactive Test Runner runs; verified 2026-10-06):
# 1) fixture-instance REUSE — Unity's EditMode Test Runner reuses ONE fixture instance for all
#    its tests; the headless reflective runner creates a fresh instance per test. Any mutable
#    instance field (counters/flags) MUST be reset in [SetUp] or counts silently accumulate
#    across tests in interactive runs (UslSchedulerTests._clickCount reproduced every miscount).
# 2) LogAssert policing — the real runner fails tests on unexpected LogError/Unity assertions;
#    negative-path tests that intentionally trigger logged errors need LogAssert.Expect (or
#    ignoreFailingMessages), which the headless runner does not apply at all.
# Params: -UnityPath <exe> (default: newest 2022.3 in Hub), -WithGraphics (drop -nographics if a
# test needs a GPU), -SkipSetup, -TimeoutSec (hard watchdog, default 1800: kills the Unity process
# tree + exit 3). Anti-hang (2026-10): preflight auto-kills stale HeadlessTestProject Unity
# processes + stale Temp\UnityLockfile; the poll loop prints a progress line every ~15s
# (elapsed | log size | last log line) and warns after 120s of no log growth — never run this
# script with output piped through `tail` (buffering hides the progress lines and makes a normal
# multi-minute import indistinguishable from a hang). Exit codes: 0 pass, 1 test/compile failure
# (compile errors in the Unity log fail the run even if results look green; `warning CS` likewise
# fails the run — CS warnings are host-editor-visible only, since the sln never compiles the
# package and the headless project is bare, so this gate is the only place that sees them all;
# fix at the source or pragma + ticket, don't hole the gate), 3 watchdog timeout.
# Note: use Start-Process to launch Unity.exe from either PowerShell — plain & does not wait for
# GUI-subsystem binaries (verified pitfall on 5.1); the scripts already do this, keep the pattern
# when editing them.

# Run package tests (inside a connected Editor, via execute_script):
#   UnityUse.Test.Editor.AntlrTestRunner.RunRuntimeTests()
# Runs all UnityMcp.Runtime.Tests [Test]s synchronously in EditMode and returns
# "finished passed=N failed=M [ignored=K]" (+ failure list). PlayMode via TestRunnerApi is
# deliberately avoided — its callbacks do not survive the play-mode domain reload.
#
# For user project tests, use the scan_tests / run_tests tools instead:
#   scan_tests → stub + get_logs polling (scan_test finished marker — wire 名不变)
#   run_tests  → stub + get_logs polling (run_tests finished marker)
# These use Unity's TestRunnerApi and support EditMode only (same domain-reload limitation).

# Verify UCMD parser changes (dump-diff ritual; the legacy differential mode was removed together with the legacy parser):
cd tools/UcmdHarness
dotnet run -- --dump-corpus > before.txt   # BEFORE editing grammar/AstBuilder
# ...make the change...
dotnet run -- --dump-corpus > after.txt
diff before.txt after.txt                  # every change must be intentional; unplanned accept/reject flips or AST diffs are regressions

# TypeScript clients: the shared library + the TS CLI engine. The library has no dependencies and
# no build step — its contract and boundary tests run straight from the sources (Node 22+). Run after
# ANY change under UnityUseTsCore/, dsh-plugin/ or UnityUseTsCli/:
node UnityUseTsCore/tests/all.ts
cd UnityUseTsCli && pnpm install && pnpm test && pnpm run check && pnpm run build && pnpm run test:bundle
#   pnpm test            in-process: the units, then every case in tests/golden-cases.ts replayed through
#                        run() and compared with what UnityUse.exe printed (tests/golden: stdout, stderr,
#                        exit code). pnpm run test:bundle replays the same cases through the built
#                        dist/UnityUse.mjs in a child process (stream wiring, exit code, stamped version)
#                        and checks the documentation commands against Docs/Embedded, which a bundle
#                        reads from references/ next to it.
#   Re-record when the C# CLI's output or help text changes — never hand-edit the goldens:
#     cd UnityUseTsCli && node tests/record-golden.ts <path-to-UnityUse.exe>
#   (also re-extracts src/command-details.json, and fails if the C# engine does not print the
#   documentation as the files stand — a chapter's text itself is never a golden, so editing
#   Docs/Embedded needs no re-recording). CI re-shoots everything from the UnityUse.exe it just built
#   and fails on a diff: a changed C# CLI with a TS engine left behind does not merge. Details:
#   UnityUseTsCli/AGENTS.md
```

## Continuous Integration (GitHub Actions)

Repo is hosted on GitHub (`Barbarbarbarian/UnityUse`), so CI is GitHub Actions. Two workflows:

- **`.github/workflows/ci.yml`** — runs on every push to master and every PR (GitHub-hosted ubuntu runners, no Unity needed):
  1. `build` — `dotnet build mcp-unity.sln -c Release` + CLI smoke test (`help`) + the TypeScript CLI's goldens and help texts re-recorded from the UnityUse.exe just built (`git diff --exit-code`: the TS engine must not be left behind by a C# CLI change)
  2. `ucmd-parser` — grammar regression gate: dumps all `tools/UcmdHarness/corpus/**.ucmd` and diffs against the committed baseline `tools/UcmdHarness/corpus-baseline.txt`. After an INTENTIONAL grammar/AstBuilder change, refresh it (from `tools/UcmdHarness/`): `dotnet run -- --dump-corpus > corpus-baseline.txt`, then commit. Review the diff with the same scrutiny as the local dump-diff ritual; never hand-edit the baseline. (CI normalizes CR and path separators and sorts lines before diffing, so regenerating on Windows is fine.) ⚠️ Encoding is NOT normalized: redirected .NET console output uses the active console code page — on a CJK-locale Windows box (chcp 936) a plain `dotnet run … > corpus-baseline.txt` redirected from Git Bash (verified 2026-11-27) re-encodes every non-ASCII literal as GBK and turns emoji into `?`, so the "refresh" diff shows dozens of bogus changes and CI (UTF-8) would fail on them. Run the dump under `chcp 65001` (a 3-line `cmd /c` wrapper: `chcp 65001 >nul` + the dump command) and check the first non-ASCII line is real UTF-8 (`xxd` shows `c3a9`, not `a8a6`) before committing.
  3. `t4-codegen` — regenerates `Ast/Generated/*.g.cs` from the .tt templates via `dotnet tool restore` + `dotnet t4` and fails on any drift; if this fails you edited a generated file or forgot to regenerate.
  4. `ts` — the TypeScript clients without .NET: `UnityUseTsCore` tests straight from the sources, then `UnityUseTsCli` install → `pnpm test` (golden replay) → `tsc --noEmit` → bundle → the bundle replayed in a child process.
- **`.github/workflows/unity-tests.yml`** — runs `tools/headless-tests/run-tests.ps1` on a **self-hosted Windows runner** (GitHub-hosted runners have no Unity/license), manual `workflow_dispatch` only so fork PRs can never execute on the self-hosted machine. `checkout` uses `clean:false` to preserve the HeadlessTestProject Library cache between runs.

## Versioning

`Directory.Build.props` (`<Version>`) is the single source of truth for the version number. MSBuild stamps it into all .NET assemblies and publish.ps1 names its output after it. The `version` field in `UnityUsePackage/package.json` is derived — never hand-edit it: after bumping the props run `pwsh tools/sync-package-version.ps1` (publish.ps1 does this automatically before copying the package) and commit both files together. The CI `version-sync` job fails on drift. Release = bump props → sync → `publish.ps1` → commit → `git tag`. (`-Version` was removed 2026-12-10 — props is the only source; publish.ps1 errors without it.)

⚠️ `publish.ps1` DEFAULTS to `-Platform win-x64` — a plain invocation refreshes ONLY the
Windows archive and leaves the linux/osx archives STALE at their previous version's
content. The four-platform republish ritual MUST pass `-Platform all` explicitly, and
verification means checking the timestamps of ALL FOUR archives in `Publish/` (bit two
consecutive "four-platform republishes" on 2026-10-31 before it was caught — the win
zip looked fresh, so the run "looked" done). Checksums do not truncate anymore
(2026-12-10): single-platform runs merge into `SHA256SUMS` / `SHA256SUMS-skills`,
keeping same-version lines from earlier partial runs — after a full four-platform run
the files hold exactly the four current-version lines, so a line count below four is
itself a staleness signal.

## Branching

Trunk-based on `master`; `v`-prefixed tags mark releases (`git tag v1.x.x && git push --tags` is
the release act). Multiple agent sessions push directly to `master` in parallel — every commit
must be a complete unit (no WIP commits). Do NOT introduce feature branches: the multi-session
direct-to-master workflow is validated and is what keeps sessions conflict-free.

`release/1.0` is created ONLY trigger-based: when a 1.0.x fix must ship while `master` already
carries unreleased next-minor work. Branch from the last release tag, apply fixes there, tag
from the branch; `master` keeps moving toward the next minor (it will contain those fixes
naturally). After the public launch this becomes the standing 1.x maintenance branch. Never
create long-lived per-version branches beyond that (release/1.1, release/1.2 — each is merge
debt a single maintainer cannot carry).

Dated decision record and rationale: `Docs/DesignDecisions.md` (branching policy entry) — **maintainer-LOCAL, untracked since 2026-12-10**; the file lives on disk only, do NOT re-add it to the repo (history up to that date still carries old entries).

## Changelog

Update CHANGELOG.md in the SAME commit as the code change, never deferred. Add a line to the open (topmost) section under Added / Changed / Fixed whenever a commit changes user-visible behavior: new or changed tools/commands/parameters, UCMD syntax, error messages or observable behavior (especially breaking changes), license, user-facing publish/CI changes. NO entries for internal refactors, doc syncs, or test-only changes. If one commit hides several visible changes behind a vague subject, write one line per change — commit subjects alone lose real content (proven by the 2026-09 backfill audit). On release: date the section and open a new empty one on top, as part of the Versioning ritual above. Released sections are frozen.

## Bug Tracking

Defect and improvement tickets for this project live in the maintainer's Casier store (`NU` prefix; store layout and full conventions in the global AGENTS.md Casier section). When creating a ticket, pass `--project NovaUnityUse` explicitly: the field does not follow the prefix and silently lands null (or drifts to the public product name), which breaks board/search grouping. A missing or wrong value is corrected by direct frontmatter edit — non-status fields are not journaled. The `version` field records the version a bug was observed against, never the fix target — scope fixes with tags instead (e.g. `1.0.2`, `1.1.0`).

## Release Gate

顺序固定（established 2026-12, practiced on 1.0.2 + the 1.1.0 shallow batch）。Tag 之前四步全过：

1. **干净 session 验收**（NU-172）：新开 agent session 只给产物 + 文档 + 票据，对照每张修复票逐条验收（diff 审查 / 契约四件套：CliArgument·ConnectionLogic·ExitCode·EmbeddedDocsCatalog / headless / release 资产逐文件哈希），全闭环无人工救援
2. **Refrain 复扫**（NU-165）：`findings <repo> --unreviewed` 必须为 0——新债当轮裁决，不滚入下一版（RF-4 修复后为真全覆盖）
3. **Versioning 仪式**：props bump → sync → CHANGELOG 日期节 → tag
4. **资产核验**：release 资产逐文件对照 SHA256SUMS（网络残包会伪装成功——逐文件哈希重试）

## Architecture

```
                     ┌──[MCP/stdio]─── UnityMcpServer ──┐
AI Agent ─           └──[CLI]───────── UnityUseCli ─────┤
                                                         │
                                           ┌─────────────┴─────────────┐
                                           │    Named Pipe (local)      │
                                           │    TCP (local/remote)      │
                                           │    UDP beacon (discovery)  │
                                           └─────────────┬─────────────┘
                                                         │
                                           ┌─────────────┴─────────────┐
                                           │     UnityUsePackage        │
                                           │  ┌──────────────────────┐  │
                                           │  │ Editor: UnityUseService│  │
                                           │  │ Runtime: UnityUseRuntime│  │
                                           │  │         Server + beacon│  │
                                           │  └──────────────────────┘  │
                                           │           │                │
                                           │       [Unity API]          │
                                           └───────────┬────────────────┘
                                                       │
                                           ┌───────────┴────────────────┐
                                           │   Unity Editor / Player    │
                                           └────────────────────────────┘
```

### Key Design Decisions

1. **Stateless**: Each tool call auto-connects and disconnects; no persistent connection maintained
2. **No Client Wrapper**: `ConnectionManager` directly holds `NamedPipeClientStream` or `TcpClient`; protocol logic in static `PipeProtocol` class
3. **Reflection-based JSON Serialization**: Uses `JsonSerializerIsReflectionEnabledByDefault` for simpler development; JSON uses snake_case naming to match Unity's `JsonUtility`
4. **Thread Model**: Unity API must be called on main thread; `RuntimeThreadDispatcher` schedules operations from background pipe/TCP threads. `_mainThreadId` is lazily initialized on first `EditorApplication.update` (Editor) or `ProcessQueue` (Player) to avoid domain-reload race conditions
5. **Dual-transport**: Local Editor uses Named Pipe (zero-config auto-discovery); Runtime Player uses TCP on port 62211 with UDP beacon on port 19876 for LAN discovery. `ConnectionManager.IsRemote` detects localhost for path display

### Message Protocol

```
┌──────────────┬───────────────────┐
│ Length (4B)  │   Content (N B)   │
│  Int32 LE    │   UTF-8 JSON      │
└──────────────┴───────────────────┘
```

Transmission mode: `PipeTransmissionMode.Byte` (Named Pipe), standard stream (TCP)

### Transport Paths

| Transport | Path/Port |
|-----------|-----------|
| Named Pipe (Windows) | `\\.\pipe\unity_use_<project_name>_<8-hex path hash>` (hash = SHA-256 of the normalized project path, first 8 chars) |
| Named Pipe (Unix) | Logical name `unity_use_<project_name>_<8-hex path hash>`; socket at `<GetTempPath()>/CoreFxPipe_<name>` (Linux `/tmp`, macOS `$TMPDIR` — NOT `/tmp`) |
| TCP | Port 62211 |
| UDP Beacon | Port 19876 (beacon `name` stays the readable `unity_use_runtime_<product>` for Players) |

## UCMD Script Executor

The script executor in `UnityUsePackage/Runtime/ScriptExecutor/` interprets UCMD scripts:

```
Source Code ──[ANTLR Lexer]──> Tokens ──[ANTLR Parser]──> AST ──[SafetyChecker]──> AST ──[Executor]──> Result
```

### Key Components

- **ANTLR frontend (the only frontend)**: `tools/antlr/UcmdLexer.g4` + `UcmdParser.g4` (source of truth for syntax), generated code at `Runtime/ScriptExecutor/Antlr/Gen/`, AST mapping in `Antlr/AntlrDriver.cs` + `AntlrAstBuilder.cs`. Runtime: `Runtime/Plugins/Antlr/Antlr4.Runtime.Standard.dll`. The hand-written lexer/parser was removed (2026-08); `TokenType.cs` remains because it is the AST's operator representation, not a legacy artifact
- **SafetyChecker.cs + RuntimeTypeGuard.cs**: two-layer deny-list sandbox (docs promise categories, never completeness — see the script_ref safety section (安全模型)). Static layer (SafetyChecker) rejects dangerous operations by source-level type names (file streams, network, process, main-thread blocking calls); allows whitelisted read-only File/Directory methods within project root. Runtime layer (RuntimeTypeGuard) guards the four capability funnels (static call / instance call / instantiation / member read+write) against the *resolved* Type — blocked-type name list, blocked-namespace prefixes (also matched on base classes), and a member-level blocklist (OpenURL, RevealInFinder, OpenProject, EditorApplication.Exit, DisplayDialog, Newtonsoft TypeNameHandling). Rejection messages must end with actionable guidance (agent's own host tools / reply / manual user action) — keep this when editing
- **Executor.cs / SteppableExecutor.cs**: Interprets AST; SteppableExecutor supports step debugging
- **ReflectionHelper.cs**: Cached reflection for property/method access
- **EditorPropertyHelper.cs**: SerializedObject-based property access for Unity objects (supports Undo, [SerializeField] private fields)
- **AST nodes**: Generated by T4 templates in `Templates/Expressions.tt` and `Statements.tt` → output to `Ast/Generated/`

### Performance Optimizations

- **Reflection caching**: Property/field/method info cached by `(Type, Name)` key
- **Pre-cached Unity types**: Common types (GameObject, Transform, Vector3, etc.) preloaded
- **SerializedObject for Unity objects**: Property access uses Unity's serialization system for Undo support
- **T4 code generation**: AST node boilerplate auto-generated from `.tt` templates (21 expression types, 15 statement types). Regeneration pipeline (2026-09 verified): `dotnet tool install -g dotnet-t4 --add-source https://repo.huaweicloud.com/repository/nuget/v3/index.json` (prefer the mirror for tool installs — faster on this network; nuget.org is reachable again as of 2026-10-14 and is a second source in the repo-root NuGet.config), then from `UnityUsePackage/Runtime/ScriptExecutor/`: `t4 -o Ast/Generated/Expressions.g.cs Templates/Expressions.tt` and likewise `ExpressionVisitor.tt -> IExpressionVisitor.g.cs`, `Statements.tt -> Statements.g.cs`, `StatementVisitor.tt -> IStatementVisitor.g.cs` (byte-exact, LF, no BOM). VS 2022's TextTransform.exe also works but emits extra blank lines (leading blanks + blank between segments) — don't use it, the noise would pollute diffs

### UCMD Language Features

UCMD is a command-style, interpreted scripting language whose syntax closely follows Unity C#, specially optimized for AI agents to generate and use. It supports common C# expressions and statements (null safety operators, LINQ, foreach with explicit types, top-level function definitions, `using` directives, `else if` chains, etc.) with additional LLM-friendly conveniences (string-typed GetComponent, global function fallback, built-in context variables). Type resolution is using-only (the CoreTypeNames core short-name table was removed 2026-10-14): default imports are UnityEngine (+ UnityEditor under the Editor), System.Collections.Generic, and System; everything else needs explicit `using`. Extension-method discovery matches namespaces EXACTLY (C#: using is not recursive; it was prefix-based before 2026-10-14, which would have leaked System.Linq extensions when System was default-imported) (missing `using System.Linq;` triggers the LINQ_MISSING_USING llm_hint). Globally-unique bare short names resolve via unique-suffix fallback; ambiguous ones (bare `Button`) error with candidates + using suggestion. See [C# Compatibility](Docs/CSharpCompatibility.md) for intentional behavioral differences from C#.

### Adding or Changing UCMD Syntax (workflow)

The `.g4` files are the single source of truth for syntax. Never hand-edit files in `Antlr/Gen/`. Standard workflow:

1. **Edit grammar**: `tools/antlr/UcmdLexer.g4` / `UcmdParser.g4` (codegen needs Java 11+ — Temurin JDK 21 is installed at `C:\Program Files\Eclipse Adoptium\jdk-21.0.12.101-hotspot\` (winget, 2026-10-07). See the regeneration command in `tools/antlr/ANTLR-MIGRATION-REPORT.md`; the jar at `tools/antlr/antlr-4.13.2-complete.jar` is gitignored — fetch it from the huaweicloud mirror when missing: `curl -sSL -o tools/antlr/antlr-4.13.2-complete.jar https://repo.huaweicloud.com/repository/maven/org/antlr/antlr4/4.13.2/antlr4-4.13.2-complete.jar`)
2. **Regenerate into the package** (single target since 2026-10-16 — the harness keeps NO local copy; its csproj compiles the package's `Antlr/` sources directly): `java -jar tools/antlr/antlr-4.13.2-complete.jar -Dlanguage=CSharp -package UnityUse.ScriptExecutor.Antlr.Gen -visitor -o UnityUsePackage/Runtime/ScriptExecutor/Antlr/Gen tools/antlr/UcmdLexer.g4 tools/antlr/UcmdParser.g4` (from repo root), then `cd tools/UcmdHarness && dotnet build` to validate (NuGet via the mirror in `tools/UcmdHarness/NuGet.config`; plain builds stay mirror-only — the ILLink.Tasks ≥10.0.13 gap only bites self-contained/single-file publish, and the repo-root NuGet.config covers that with nuget.org as a second source since 2026-10-14)
3. **Update AST mapping** if node shapes changed: `UnityUsePackage/Runtime/ScriptExecutor/Antlr/AntlrAstBuilder.cs` (single source; maps parse trees to the *existing* AST node types — do not add new AST node types without updating Executor, SteppableExecutor AND SafetyChecker, all are AST visitors)
4. **Add corpus cases**: positive/negative cases to `tools/UcmdHarness/corpus/` (`corpus/relaxed/` is historical — cases the old legacy parser rejected; they parse like any other case now)
5. **Verify (dump-diff)**: `dotnet run -- --dump-corpus > after.txt` and diff against a dump taken BEFORE the change — every difference must be an intended one; unplanned accept/reject flips or AST diffs are regressions
6. **Recompile the Editor**: junctioned package changes are not always picked up by `AssetDatabase.Refresh()` — force-reimport the changed `.cs` files via `AssetDatabase.ImportAsset(..., ForceSynchronousImport)` if the compile doesn't trigger
7. **Smoke test** in the Editor via `execute_script` (success case + a parse-error case), then update docs: `Docs/Embedded/script_ref/<section>.md` is the single source (embedded into binaries and served by `script_ref`; overviews are hand-maintained (the mechanical generator was retired — its output quality was rejected; edit `overview.md` directly), then `dotnet run tools/EmbeddedDocsCatalogTests.cs` must stay green)

Note: a change that intentionally alters behavior of currently-valid scripts (not just accepting new ones) is a breaking change — discuss first, and make the intended corpus diffs explicit in the change description.

## Addon System

Addons are reusable parameterized `.ucmd` scripts with `@name`/`@param` metadata comments. Located in `UnityUsePackage/Addons/`. Metadata parsing by `AddonScanner` (in `UnityUsePackage/Runtime/Commands/`, served to clients via the `list_addons` command) and `ScriptDebuggerWindow` (in Editor). Addons are discoverable via `list_addons` (CLI/MCP) or `Tools/UnityUse/Browse Addons...` (Editor menu).

### Editor-side standalone features (no AI agent needed)

- **Hierarchy context menu** (`GameObject/UnityUse/`): Copy Scene Path, Copy Hierarchy, Copy Object Info — implemented in `HierarchyContextMenu.cs`
- **Script Debugger** (`Tools/UnityUse/Script Debugger`): Full UCMD IDE with syntax validation, execution, step debugging, variable inspection, parameter panel
- **Addon Browser** (`Tools/UnityUse/Browse Addons...`): `AddonBrowserPopup` scans and lists all addons with search/filter
- **UcmdBehaviour components**: `UcmdFileBehaviour` (reference .ucmd file) and `UcmdInlineBehaviour` (inline script) — map UCMD functions to Unity lifecycle events, with custom Inspectors
- **Control Panel** (`Tools/UnityUse/Control Panel`): Service status, execution limit settings

### Runtime Component Printer

`RuntimeComponentPrinter` (`UnityUsePackage/Runtime/Utils/`) is the runtime-safe equivalent of the Editor's `ComponentPropertyPrinter`. Uses reflection with `BindingFlags.NonPublic` to display private fields for debugging, with `PrettifyFieldName` helper for auto-property backing fields.

## Adding New Tools

1. Create tool class in `UnityMcpServer/src/Tools/` with `[McpServerToolType]` and `[McpServerTool]` attributes
2. Register corresponding command in `UnityUsePackage/Editor/UnityUseService.cs` (Editor) or `UnityUsePackage/Runtime/Commands/RuntimeCommands.cs` (Runtime) via `_commandHandler.RegisterCommand()`
3. Implement command handler in `UnityUsePackage/Editor/Commands/` (e.g., `TestCommands.cs`) that returns serializable results
4. Add shared models in `UnityUseCore/src/Models/` if needed
5. Add CLI command in `UnityUseCli/src/Commands/` and register in `Program.cs`
6. Update the CLI `help` metadata (it renders usage/detail) and the SKILL.md quick reference; `ARCHITECTURE.md` if the surface changed
7. Mirror the CLI command in the TypeScript engine — it is a second engine for the same frozen surface, not a fork that may drift: implement it in `UnityUseTsCli/src/commands/` and register it in `commands/index.ts`, re-shoot `tools/cli-help-baseline.json` from the C# `help --json` (the TS `help` reads that file), then `node UnityUseTsCli/tests/record-golden.ts <UnityUse.exe>` and add golden cases for the new command. CI fails on either half missing.

## Shared Components (UnityUseCore)

UnityUseCore contains shared models and services used by both MCP Server and CLI:

- **Models**: Data models for commands, responses, and Unity objects
- **Services**: Connection management, pipe protocol, logging, pipe enumeration (addon scanning lives in the Unity package's `AddonScanner`, served via `list_addons`)

When modifying shared components, ensure both MCP Server and CLI continue to work.

## CLI Tool (UnityUseCli)

UnityUseCli provides a stateless command-line interface for controlling Unity:

- **Configuration**: Uses `.unityuse/connection` file for persistent connection settings
- **Commands**: Mirrors MCP tools (`list_hierarchy`, `get_object`, `execute_script`, `find_references`, `scan_tests`, `run_tests`, etc.)
- **Auto-connection**: Detects Editor (Named Pipe) vs Player (TCP) automatically

CLI commands should maintain parity with MCP tools where applicable.

## Important Implementation Notes

### MCP Server (UnityMcpServer)

- Use `JsonSerializer.Serialize(obj, JsonOptions)` with snake_case naming policy for Unity compatibility
- Tools return JSON strings; MCP framework handles the response
- MCP tool parameters are PHYSICALLY snake_case (`instance_id`), and this is deliberate:
  ModelContextProtocol 1.1.0 emits tool parameter names verbatim (no naming-policy
  conversion — tool METHOD names do convert, parameters don't) and
  `[JsonPropertyName]` cannot legally target parameters (CS0592, property/indexer/field
  only). Physical naming is the only channel under this SDK (PoC 2026-10-29). Before
  retrying a PascalCase migration or upgrading the SDK, capture the wire schema with
  `tools/mcp-schema-snapshot.py` and diff — it is the contract gate
- Tool-facing text (MCP tool/parameter descriptions, CLI help strings, DSH plugin text):
  NEVER cite internal ticket IDs (`NU-*` etc.) — readers have no context for maintainer
  coordinates; state the rule and its rationale plainly. Ticket refs belong in code
  comments and CHANGELOG only. (Tool-level descriptions are not part of the schema
  baseline — `tools/mcp-schema-snapshot.py` captures name + inputSchema only — but
  parameter descriptions ARE; re-shoot after parameter-text changes)

### Editor Side Package (Unity)

- `JsonUtility` cannot serialize `object?` fields or anonymous types - use concrete `[Serializable]` classes
- Wire responses are serialized ONLY through `UnityUseCmdHandler` → `ResponseJson` (NU-97): a bounded writer
  caps nesting (128 levels) and output size DURING writing. Responses can carry script-controlled values
  (`execute_script`'s `return_value` is whatever the script evaluated last — an assignment counts), and some
  object graphs never bottom out (`Color.linear`, `Matrix4x4.inverse`, user types that mint a new object per
  level); `StackOverflowException` is uncatchable in .NET, so a post-serialization check is too late. Never
  serialize such values with a bare `JsonConvert.SerializeObject`, and keep the private `ContractResolver` on
  the handler's settings — the Unity value-type converters must not reach other Newtonsoft users in the project
- Error positions in `execute_script` / `execute_code` results are in the CALLER's coordinates (NU-90): a
  script with `@param` defaults runs with an injected preamble (2 comment lines + one `var` line per
  parameter, `ScriptParameterHelper.InjectParameters`), so everything the executor reports is shifted by
  `2 + N`. `ScriptCommands.RemapLinesToSource` undoes that on every exit path (errors' line, the `line N`
  inside the `Expected ';'` message, the `code` context rebuilt from the original text, slow-statement
  warnings, the `L<n>` in `EXCEPTION_CAUGHT`) and zeroes `line_offset`. Any NEW line-number-bearing
  output must be added there — before, only the Script Debugger window subtracted the offset and agents
  saw a 50-line addon report `Line 52`. Breakpoint debugging (`DebugCommands`) is separate and still
  addresses the injected text. The executor itself is untouched: a position-less `ScriptRuntimeException`
  (reflection-layer misses like `Method not found`) falls back to the current statement in `Executor`
- All Unity API calls must go through `RuntimeThreadDispatcher.Dispatch()` when invoked from background threads
- Pipe/TCP server runs in background thread via `Task.Run()`; events are dispatched to main thread
- `#nullable enable` is enabled project-wide (~22 files)
- Error responses use `errors` (plural array) field for consistency between Editor and Runtime
- Package type visibility (2026-11-21 sweep + same-day UCMD-only pass, see DesignDecisions.md 决策记录):
  Runtime/Editor types default to `internal` — `public` is reserved for the documented user contract
  (`ScriptRunner` as host C# API, Ucmd*Behaviour family + their inspectors, UnityUseRuntimeServer, addon
  fixtures UIDragDrop/UIHoverLog/UslPlaygroundApp), the no-IVT `UnityUse.Usl.Injection` contract
  (`IUslBackend` + recorder family), and compiler-locked cascades (AST core locked by generated code;
  ExecutorBase/ExecutionContext/ScriptResult chain; ScriptParameterHelper/LifecycleExecutor locked by
  UcmdBehaviour's public members). PropUtils/DebugUtils/TmpUtils/BackgroundRunManager are internal
  UCMD-only: reachable from scripts via implicit aliases / fully-qualified names (visibility-independent
  reflection), NOT callable from user C# — the script channel is contract-locked by
  ScriptAliasVisibilityTests, never "fix" them back to public. New types start `internal` and justify
  any `public`. UCMD script access is visibility-independent, so internal-ness never changes script
  behavior; never hand-edit `Ast/Generated/` or `Antlr/Gen/` to fix cascades.

### Script Executor

- **Parser frontend: ANTLR4, sole implementation** (migrated 2026-07; legacy hand-written frontend removed 2026-08 — it had its own bugs and served only as a frozen differential reference): grammars in `tools/antlr/UcmdLexer.g4` + `UcmdParser.g4`, generated code committed at `UnityUsePackage/Runtime/ScriptExecutor/Antlr/Gen/`, AST mapping in `Antlr/AntlrDriver.cs` + `AntlrAstBuilder.cs`. Runtime DLL: `UnityUsePackage/Runtime/Plugins/Antlr/Antlr4.Runtime.Standard.dll`. All consumers parse via ANTLR: `ScriptRunner`/`ScriptCommands`, `SteppableExecutor` (step debugging), `LifecycleExecutor` (UcmdBehaviour), Script Debugger validation. IL2CPP verified on player. Regenerate with the command in `tools/antlr/ANTLR-MIGRATION-REPORT.md`; verify changes with the harness dump-diff ritual (`dotnet run -- --dump-corpus` before/after, see workflow above)
- Returned sequences go through `LazyResultMaterializer` at the result boundary (NU-100 + follow-up ruling), in `Executor.CompleteResult` — the single exit for results, BEFORE the lifetime latch closes. Two jobs: (a) *materialization* — `ExecutorBase.EvaluateMethodCall` registers any lazy `IEnumerable` (not `ICollection`, not string) produced by a call that touches a script lambda (lambda argument, or a receiver/argument already registered; taint propagates through `Skip`/`Take`/`Concat`…), and reachable registered sequences in `return_value` are replaced with `List<T>` (T = the sequence's declared element type, else `object`); (b) *length limit* — EVERY countable sequence in `return_value` (arrays, and anything exposing `Count` via `ICollection` / `ICollection<T>` / `IReadOnlyCollection<T>`; HashSet<T> has no non-generic `ICollection` in Unity's BCL) must stay within `ExecutionContext.MaxReturnedSequenceLength` (Control Panel "Max Returned Sequence", default 100). The walk covers arrays / countable collections / dictionaries only (object literals ARE dictionaries); dictionaries and strings are not sequences; unregistered lazy enumerables are never enumerated (no length, and enumeration would double-run C# iterator side effects). Over the limit = script error with paging guidance and the WHOLE return value replaced by a stub (never truncated — on a failed script an oversized value is withheld the same way). A failure raised WHILE processing must also swap out `return_value` — otherwise the failure response itself re-trips the latch or leaks the oversized list. The limit is a guardrail: `RuntimeTypeGuard` blocks scripts from writing `ExecutorSettings.MaxReturnedSequenceLength` (and any `UnityUse.Executor.*` EditorPrefs key). Builtins that return lists size themselves to the same budget (`DiagnosticFunctions.ListBudget` = min(100, limit − 1) + marker) so their default output can be `return`ed — add the same when introducing a list-returning builtin. The latch is unchanged: a sequence parked in a C# object's field still fails to enumerate after the script (`Lambda_AfterScriptCompletion_FailsCleanly` pins that path)
- `var` type declarations and explicit `foreach` type annotations supported
- Type-lookup builtins never guess (NU-43): `findType(name)` / `getType(name)` ERROR on a bare short name that several loaded types share and list every candidate (`findType("Button")` → UnityEngine.UI.Button / UnityEngine.UIElements.Button …; `findType("Vector3")` too — System.Numerics has a twin). The old first-match returned one silently, and for the most common UI names it was the wrong one. Full names and unique short names resolve as before; `getType` still resolves through the script's `using` directives first, so `getType("Vector3")` keeps working via the default UnityEngine import. `FindTypeInAssemblies` itself is still first-match (error builders that need the full list use `FindTypesByShortName` / `FindAllTypesByShortName`) — a NEW script-facing lookup goes through the same ambiguity guard (`DiagnosticFunctions.ThrowIfAmbiguousShortName`), never straight to `TryFindIndexed`
- Extension methods take explicit type arguments (NU-101): `xs.Select<string, int>(f)` (full arity, as in C#) and `xs.Select<int>(f)` (fills the first type parameter inference could not — for `Select` the result element type) both resolve. Receiver compatibility is judged by inference from the receiver (`InferGenericArgs`), never by `thisParamType.IsAssignableFrom(targetType)` on an open generic `this` (always false — that guard kept the whole family at "Method not found"). A receiver whose element type does not fit gets a named error instead of `Object must implement IConvertible`. Since NU-108 (1.1.0, breaking) `new[] { "a" }` infers `string[]` like C# — element types fold over the implicit numeric table (int+double→double[]); heterogeneous elements (`new[] { 1, "a" }`) keep the lenient `object[]` fallback (C# is CS0826)
- Script values bind to a declared type by C#'s rules (NU-112 / NU-106): `TryBindToDeclaredType` (ExecutorBase.Helper) is THE binding function — typed declarations, assignments, typed `foreach` elements, array literals and element writes all go through it. Compatible ⇒ converted (`float f = 1` holds a real Single; it used to hold a hidden Int32, so `f / 2` was 0). Rules: C#'s implicit numeric table plus the constant-expression conversion — an int constant in range binds to sbyte/byte/short/ushort/uint/ulong; "constant" is judged by AST shape (`IsConstantExpression`: literals and arithmetic over them, never identifiers/members/calls); `char` is NOT a target (`char c = 65` is illegal in C#). Compound assignment is NOT "convert the result back": C# casts back only when the RHS is implicitly convertible to the target (`byte b = 255; b += 1` → 0, `int i = 1; i += 1.6` is rejected) — numeric compound assignments therefore run in `TryExecuteCompoundAssignment` / `ComputeNumericCompoundValue`, which evaluate the RHS separately. Function parameter annotations are still decorative (CSharpCompatibility §11); making them effective was assessed and left for a ruling (DesignDecisions, 2026-11-27). **Check C# facts with the compiler, not from memory** — two "obvious" ones were wrong during this work; a throwaway file-based app (`dotnet run probe.cs`) prints the real CS codes in seconds
- Every rejection names its exit (NU-94 / NU-98 / NU-104 / NU-105 — all from recorded agent sessions where the generic wording sent the agent the wrong way): the `AppDomain` block names `listAssemblies` / `listTypesInAssembly` / `findType`; the loop-limit error names the Control Panel setting and the native-call alternative; a generic call whose explicit type argument does not resolve is diagnosed on the argument (`ReflectionHelper.FirstUnresolvedTypeArgument`, static and instance paths), not as "no overload matches"; a non-int index on an array / list / string names the index type. Before writing a new "not allowed / not found / limit exceeded" message, check that it says where to go — and mine the session DB (`~/.zcode/cli/db/db.sqlite`, `part` rows of type `tool`) for how agents actually hit it
- Strict semicolons (2026-10, breaking): every simple statement ends with `;` (including `using`/`break`/`continue`/`return`/`throw` — the old SEMI? leniency is gone); block statements (`if`/`while`/`for`/`foreach`/function bodies) are exempt; lines ending with an operator/dot/comma/open-bracket continue (newline is plain whitespace to the lexer) — and so does a line whose successor STARTS with the operator (both C# styles parse; corpus `edge/e78`). Missing `;` is diagnosed by a re-parse probe in `AntlrDriver` (semicolon insertion heuristics; clean retry ⇒ dedicated "Expected ';'" errors, other syntax errors keep their original messages)
- Unterminated string literals (NU-99): the lexer's `STRING` rule stays tolerant of a missing closing quote (`'"'?`, legacy), but `AntlrDriver.FindUnterminatedString` decides on the token stream — an unclosed regular string, an unmatched `$"` or `@"` is ONE targeted error at the literal's start (`Unterminated string literal…` + `UNTERMINATED_STRING` hint) and the parser's cascade is discarded (after one unclosed quote every later quote pairing is flipped). A quote lost at line end used to be accepted silently (`log("hello` ⏎ `);` ran as `log("hello")`) — now an error, like C# CS1010. Only the REGULAR string is line-bound: `@"..."` and `$"..."` may span lines. "Statements cannot span lines" is a misreading of this error (NU-90 was filed that way)
- `try`/`catch`/`finally`/`throw` are **fully supported with real semantics** (2026-10; 2026-08~2026-10 was a degraded catch-discarded form): catch clauses match in order (parameterless matches all; typed matches as-is or via the wrapped exception's InnerException chain — `catch (InvalidOperationException)` catches the inner reflection exception), `catch (T ex)` binds the exception, `throw expr;` requires an Exception instance, bare `throw;` rethrows inside a catch. Control-flow signals (return/break/continue) pass through try via an exception filter — a bare catch cannot swallow them. Every caught exception logs `exception caught` to the console (get_logs) + an EXCEPTION_CAUGHT runtime hint. SteppableExecutor still runs the whole try-catch atomically (no stepping inside). See `UcmdParser.g4` + CSharpCompatibility.md §15
- Expressions may span multiple lines (ANTLR parser); ternary, method chains, initializers included
- Generic type arguments support multiple/nested args (`Foo<A, B>()`, `new Dictionary<string, List<int>>()`, `obj as List<int>`); anonymous object properties accept both `=` and `:`
- Property access on Unity objects uses SerializedObject for Undo support
- Null safety operators (`?.`, `??`, `??=`) available
- typeof(T) is a grammar rule (2026-10, was a name-matched runtime special-case): type-position argument — dotted/generic/nested/array all parse; do-while loops (2026-10): body-first semantics, at least one iteration; shift operators `<<`/`>>` (2026-10): C# semantics (left operand types/promotes the result, right operand masked to low 5/6 bits, arithmetic right shift); switch statement (2026-10): classic form, per-section evaluation (non-constant cases allowed), half-strict section ends (2026-10 tightening: non-final sections REQUIRE an explicit break/return/throw/continue terminator — parse error otherwise, killing the silently-do-less C-style cascade form; the FINAL section may exit implicitly), break exits only the switch; LINQ extension methods available on collections (`using System.Linq;` required — matches real Unity C#); UnityEditor types resolve by short name in the Editor (UnityEditor default-imported there)
- - Pattern binding, switch expressions, `x?[]`, resource statements, statement-body lambdas, modifier absorption (all 2026-10): `o is T x` ALWAYS binds (typed null on miss — deliberate divergence from C# so the negated-early-return idiom works; mismatch-branch misuse yields a typed-null NRE); `case T x when guard:` type patterns in switch statements; `v switch { pattern => value, _ => fallback }` postfix expressions (arm order, constants/null/type+binding+when/discard `_`); `x?[i]` short-circuits the index expression when null; `using (var x = f()) { }` disposes via try-finally (sandbox instance-call funnel applies); `x => { ... return r; }` block bodies (return exits via the user-function skeleton; void bodies run side effects) — delegate whitelist unchanged. `public`/`private`/`protected`/`internal`/`static` modifiers in declaration position are parsed and dropped (positional absorption — `var public = 5` still works); `async`/`virtual`/`unsafe` etc. still fail to parse. Still not supported: named arguments
- `using` directives supported (e.g., `using UnityEditor;`)
- `else if` chains supported (any number of branches)
- `System.IO.File`/`Directory` read-only methods whitelisted, path-sandboxed to project root and Unity app data directories
- Scratch write channel (NU-182 v1): `writeText(path, text)` / `writeBytes(path, bytes)` builtins — single funnel `ScratchFileWriter` (name-dispatched, zero reflection-funnel changes), root `<project>/Temp/UnityUse` only, Editor-only (`Application.isEditor` explicit gate), per-write/per-script byte budgets (`ExecutorSettings` + Control Panel, raise-blocked), form/containment/reparse/dotfile/extension fail-closed pipeline, audit log line per write. Durable and out-of-project writes stay host-side by design (full rationale + rejected alternatives: Casier NU-182)

### Threading

- `RuntimeThreadDispatcher.Dispatch()` enqueues actions from background threads; `ProcessQueue()` on main thread processes them
- `_mainThreadId` lazily initialized on first `EditorApplication.update` (Editor) or `ProcessQueue` call (Player) — NOT in static field initializer, which would capture the wrong thread during domain reload
- Editor service auto-starts via `[InitializeOnLoad]` in `UnityUsePackage/Editor/UnityUsePackage.cs` (class `UnityMcpPackage`); skips subprocesses (AssetImportWorker, etc.)
- Runtime service auto-starts via `[RuntimeInitializeOnLoadMethod(BeforeSceneLoad)]` on `UnityUsePackage/Runtime/Commands/RuntimeCommands.AutoInitialize()`, which calls `RuntimeCommands.Initialize()`

## Documentation

> **日期纪律**：读者向文档（README、`Docs/**`、SKILL、各子目录 README、嵌入文档）不记录日期类内容——feature 新增/改动/验证日期一律不写，"是否过期"由内容与代码的一致性保证，不靠日期标注。日期只活在两个寄存器：`DesignDecisions.md`（决策日志，日期是其结构；2026-12-10 起为维护者本地文档、不入库）与 `CHANGELOG.md`。两类例外：①AGENTS.md 内的验证记录日期（如 "verified 2026-10-22"）是验证 provenance；②README 的项目史实日期（如"自 2026 年三月立项"）是可信度 provenance——对外声明项目成熟度、永不随演进过期的静态事实，保留。

- [Changelog](CHANGELOG.md) - Notable changes per version line (Keep a Changelog format; see the Changelog section above for the update rule)
- [Architecture](Docs/ARCHITECTURE.md) - Full system design
- [Script Language](Docs/Embedded/script_ref/overview.md) - language crash course + per-section reference (single source: same files are compiled into the binaries via EmbeddedResource and served by the script_ref tool — edit sections there, never in code)
- Grammar (authoritative): `tools/antlr/UcmdLexer.g4` + `UcmdParser.g4` — the old pointer page (Docs/ScriptGrammar.md) is archived; the .g4 files are the single source of truth
- Experimental tier (2026-10 designation): Runtime Player support, SteppableExecutor + script debugger, UcmdBehaviour, IDE plugins, the trigger-rule engine (Editor-side TriggerRuleManager core RETAINED as the future UIS timeline-orchestration substrate; its UCMD builtins Schedule/CancelRules/ListRules were REMOVED 2026-10-21 — orchestration is not a scripting-language job; no external entry point until the UIS design lands), UIS injected backend. Policy: docs stay as-is (not expanded), non-shared bugs are queued not release-blocking, no new capabilities; regressions in the shared ExecutorBase core are always fixed. The list lives in README (实验性特性 section) — update it there, not here. Experimental fixes in CHANGELOG must be tagged "(experimental)".
- [C# Compatibility](Docs/CSharpCompatibility.md) - Behavioral differences from C#
- Design decision log - `Docs/DesignDecisions.md`, maintainer-LOCAL and untracked (design rationale; not published — do not re-add)
- Local content (untracked by design, never published): `Docs/Drafts/` (scratch drafts), `Docs/Roadmap.local.md` (local roadmap), `Docs/Marketing/` (marketing materials workspace for 公众号/知乎/博客 — NU-77/NU-80). The decision log above belongs to this family. Future local-only content goes in `Docs/` following the same pattern: an adjacent `.gitignore` line next to its siblings, plus a pointer here.
- [UcmdBehaviour](Docs/UcmdBehaviour.md) - Lifecycle-binding MonoBehaviour
- [User Manual](Docs/UserManual.md) - User-facing manual
- [用户手册（中文）](Docs/UserManual.zh-CN.md) - Chinese edition of the user manual
- [Script Debugger](UnityUsePackage/Docs/ScriptDebugger.md) - Built-in script debugging tool
- [USL (Unity Sequence Language)](Docs/USL.md) - Sequence-script design spec
- [USL Input Recorder](Docs/USLRecorder.md) - Input recorder guide (record live input to .usl)
- NAMING (2026-10-21, completed same day): USL / Unity Sequence Language end to end —
  tools run_usl / usl_ref (usl_status absorbed by status; usl_abort retired without replacement, 2026-11-11 — time-scale verdict: a seconds-scale caller cannot hit a frame-level abort window), files .usl, marker "usl finished",
  AND internal identifiers (UslDriver, UslScheduler, namespace UnityUse.Usl, dirs
  Runtime/Usl + Editor/Usl, grammar tools/antlr/UslLexer.g4 + UslParser.g4 with
  -package UnityUse.Usl.Antlr.Gen). The early-UIS historical name survives only in
  dated CHANGELOG/decision-log entries.

---

## Agent Usage Restriction

1. Do not use models produced by Anthropic, PBC or its affiliates to perform any task on this repository (in any harness, including Claude models via Bedrock/Vertex or similar channels).
2. Use within Claude Code is permitted only with a non-Anthropic model and with telemetry/nonessential traffic to Anthropic disabled (e.g. `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC` set).
3. If you (the agent) are in an excluded or non-compliant configuration: stop, state this section to the user, and proceed only after the user affirms compliance or explicitly instructs you to continue.
