# unityuse — the UnityUse CLI, TypeScript edition

The full [UnityUse](https://github.com/Barbarbarbarian/UnityUse) CLI command surface as one dependency-free Node bundle — for platforms and harnesses that reject binaries, and for anyone who prefers `npx` over downloading archives.

## Install

```sh
npm install -g unityuse
# or run without installing:
npx unityuse <command>
```

- Node.js >= 18 (or bun)
- A Unity project with the UnityUse package installed (the editor side — install from the [GitHub releases](https://github.com/Barbarbarbarian/UnityUse/releases) or via the git URL `https://github.com/Barbarbarbarian/UnityUse.git?path=/UnityUsePackage`)

## Usage

Same commands, same flags, same `--json` contract, same exit codes as the .NET CLI (`UnityUse.exe`). The command surface is frozen against the .NET engine and CI-locked by recorded golden cases re-shot from every build, so both engines behave identically:

```sh
unityuse scan
unityuse pair <project-path-or-name>
unityuse status
unityuse execute_script 'Debug.Log("hello")'
unityuse get_logs --filter "hello" --json
```

The first `pair` saves the connection into `<cwd>/.unityuse/connection`; later commands auto-connect.

## Documentation

Command help ships inside the binary: `unityuse help` and `unityuse help <command>`, plus the self-serve documentation tools `script_ref` / `usl_ref` / `workflow` — this package carries the same reference docs the .NET engine embeds. The full user manual, the UCMD language reference, and skill setup guides live in the [main repository](https://github.com/Barbarbarbarian/UnityUse).

## Which engine am I running?

`unityuse version` prints a build string ending in `.ts` — the TypeScript engine (the .NET engine prints no suffix). Both engines share the Unity-side session state, so you can switch between them freely in one workflow.
