# Embedded Docs Directory (Docs/Embedded/)

The content here is embedded into the assemblies at compile time via the `<EmbeddedResource>` entries in `UnityUseCore.csproj`,
and read at runtime by `DocCatalog` — **the external text files are the single source**; the content inside the binaries is a build artifact.

- `usl_ref/<section>.md` → the sections of the MCP tool `usl_ref(section)`; `overview.md` = the no-argument overview
- `script_ref/<section>.md` → the sections of the MCP tool `script_ref(section)`; `overview.md` = the no-argument overview (hand-maintained, edit directly)
- `workflow/overview.md` → the entire content of the MCP tool `workflow()`

Rules:
- The file name is the tool's section parameter (all lowercase); adding/removing files must be synced with the explicit
  embedding list in `UnityUseCore.csproj` (the anti-drift test `EmbeddedDocsCatalogTests` catches drift)
- Only content that "gets embedded into binaries" belongs here; human-facing large documents (UserManual, DesignDecisions, etc.) do not go in this directory
