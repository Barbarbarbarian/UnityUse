# Package Install (per project, one-time setup)

The package ships inside this skill as `<skill_dir>/assets/unity_use_package.zip` (its version lives in the bundled package.json — read it when comparing versions; nothing here is version-pinned).

Check first: does `<project>/Packages/com.cybermaestro.unityuse/package.json` exist?

- **Missing** → create `<project>/Packages/com.cybermaestro.unityuse/` and extract the zip into it. Verify `package.json` landed at the root of that directory. Extraction by shell:
  - Windows (cmd / PowerShell / Git Bash): `powershell.exe -NoProfile -Command "Expand-Archive -LiteralPath '<skill_dir>/assets/unity_use_package.zip' -DestinationPath '<dir>'"`
  - macOS / Linux: `unzip <skill_dir>/assets/unity_use_package.zip -d <dir>` (no unzip → `python3 -m zipfile -e <zip> <dir>`)
  - bare `tar` is a trap here: Git Bash's GNU tar treats `C:` as an rsh host and cannot read zip containers; Linux GNU tar cannot either
- **Present, same version as `UnityUse version`** → nothing to do.
- **Present, different version** → delete `<project>/Packages/com.cybermaestro.unityuse/` entirely, then extract fresh into the empty directory. Never unzip over the old tree — files removed in the new version would linger as stale duplicates.
- **Existing directory is a junction/symlink** (development setups) → STOP and ask the user. Deleting or writing through it hits the linked source repo.

After a **first install** the Unity side is not alive yet: no pipe exists, so scan/pair/status cannot reach the project until Unity imports the package. Tell the user to focus (or open) the editor and wait for the import, then `UnityUse scan` / `pair` as usual. After an **in-place update** the old assemblies are still loaded — run `UnityUse refresh_assets`, wait for its terminal marker, then re-check `status` package_version against `UnityUse version`.
