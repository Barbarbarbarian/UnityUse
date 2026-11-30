using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Mcp.Server.Models;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class ScriptTools : StatelessToolBase
{
    [McpServerTool(Title = "List UCMD Addons", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("List all available UCMD addons in the project (recursively scans the project root, covering Assets/, Packages/ and custom directories; automatically excludes non-addon directories such as Temp/, Library/ and test scripts). Returns JSON: { count, addons: [{ path, name, description, category, parameters }] }.")]
    public async Task<string> ListAddons([Description("Keyword for fuzzy filtering by name/description/category (optional, case-insensitive)")] string? query = null)
    {
        Logger.Debug($"ListAddons called, query={query}");

        return await ExecuteAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("list_addons", new { query });
            return response ?? "{\"error\": \"No response from Unity\"}";
        });
    }

    [McpServerTool(Title = "Execute UCMD Script", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true),
     Description(@"Execute scripts with highly C#-compatible syntax to operate the Unity scene. For one-off probes/verifications of 1-3 lines prefer execute_code (inline, no file round-trip); failed inline code is dumped to Temp/last_error_code.ucmd, and after fixing it you can rerun it by path with this tool.

Supported script paths:
- Relative to the project root: Scripts/test.ucmd (recommended)
- Relative to the Assets directory: Scripts/test.cs
- Absolute path inside the project root: C:/Projects/MyProject/Temp/test.ucmd
- Suffix auto-appended: test → test.ucmd
- Sandbox restriction: the resolved path must stay inside the project root; paths outside the project and ../ escapes are rejected — to run a script located outside the project, copy it into Temp/ first and use the relative path

Temporary script workflow:
1. Create a temporary script file (e.g. Temp/xxx.ucmd)
2. Call ExecuteScript(script_path: 'Temp/xxx.ucmd', delete_on_success: true)
3. On success the script file is deleted automatically; on failure it is kept for correction
(Consider calling the `workflow` tool first to see the recommended workflow)

Parameter injection example:
- args: { ""position"": { ""x"": 0, ""y"": 5, ""z"": 0 }, ""name"": ""Cube"" }
- Generated at the top of the script: var position = Vector3(0, 5, 0); var name = ""Cube"";

	UCMD is a C# subset with the following key differences (calling script_ref for the overview before writing your first script is recommended):
	- Variable declarations use var; explicit type declarations without an initializer such as 'string[] x = null;' are not allowed
	- Lambdas: expression bodies are supported (x => x + 1, (a,b) => a - b, parameters untyped) — LINQ predicates (Where/Any/Select/OrderBy) and List.Find/RemoveAll/Sort(comparer) work; statement bodies x => {{ ... }} and event callbacks (AddListener) are not supported
	- Reflection is unavailable (GetField/GetProperty/SetValue/BindingFlags are intercepted and error out) — the correct way to access private/serialized fields:
	    ✗ go.GetComponent<Light>().GetType().GetField(""m_Intensity"").SetValue(light, 5)
	    ✓ PropUtils.SetProperty(light, ""m_Intensity"", 5)   // Editor, supports Undo
	    ✓ PropUtils.GetProperty(light, ""m_Intensity"")
	    ✓ DebugUtils.GetFields/GetProperties/Dump          // read-only inspection of any object
	- Only UnityEngine and System.Linq are auto-imported by default. Other namespaces (UnityEditor, TMPro, UnityEngine.UI, project custom namespaces, etc.) require a using directive at the top of the script, or fully qualified names (e.g. UnityEditor.AssetDatabase.FindAssets(...))

Examples:
- Run from a file: ExecuteScript(script_path: 'UcmdAddons/create_cube.ucmd')
- Temporary script: ExecuteScript(script_path: 'Temp/temp.ucmd', delete_on_success: true)
- With parameters: ExecuteScript(script_path: 'UcmdAddons/create_cube.ucmd', args: { position: { x: 0, y: 5, z: 0 } })

Return value:
- success: whether execution succeeded (note: when a Unity internal API rejects the operation it does not throw, so success stays true — see result.unity_console_errors)
- result.total_execution_time_ms: execution time (milliseconds)
- result.slow_statement_warnings: list of slow-statement warnings
- result.return_value: the script's return value
- result.output: output lines from log()/print() inside the script (array)
- result.unity_console_errors: Errors/Exceptions the script produced in the Unity Console during execution (array). Typical case: PrefabUtility.SaveAsPrefabAsset on a prefab containing a missing script makes Unity log a LogError without throwing — success=true but this field is non-empty, meaning Unity rejected the operation. Always check this field to confirm the operation actually took effect
- error: error message (on failure)")]
    public async Task<string> ExecuteScript(
        [Description("Script file path (required; project-root-relative / Assets-relative / absolute-inside-project paths supported, .ucmd suffix auto-appended, must stay inside the project root)")] string script_path,
        [Description("Context object path (optional, e.g. 'Main Camera' or 'Parent/Child', no leading slash)")] string? context_object_path = null,
        [Description("Parameter dictionary (optional), injected at the top of the script as var declarations; keys must be declared by the script's top-of-file @param metadata (e.g. '// @param name : string'), undeclared keys are rejected (injection guard); string values are fully escaped automatically, numeric values use locale-invariant formatting")] Dictionary<string, object>? args = null,
        [Description("Delete the script file after successful execution (default false, for temporary scripts; only for *.ucmd inside the project)")] bool delete_on_success = false,
        [Description("Client-side wait for the response, in seconds (default 30, max 3600). Raise for long batch scripts. NOTE the harness's own MCP tool wall clock applies first (e.g. ZCode 30s fixed, DSH 60s, Codex 300s) — a timeout_sec larger than that is moot unless the server's timeoutMs is raised too. On timeout the command WAS delivered and keeps running in Unity; recover with get_logs --since <sent_at> (the error carries both)")] int timeout_sec = 30)
    {
        Logger.Debug($"ExecuteScript: script_path={script_path}, delete_on_success={delete_on_success}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ExecuteScriptParameters
            {
                ScriptPath = script_path,
                ContextObjectPath = context_object_path,
                Args = args,
                DeleteOnSuccess = delete_on_success
            };

            var response = await connection.SendCommandAsync("execute_script", parameters, SecondsToMs(timeout_sec));
            if (response == null)
            {
                return JsonSerializer.Serialize(new ExecuteScriptResponse
                {
                    Success = false,
                    Errors = new List<ScriptError> { new ScriptError { Message = "No response from Unity" } }
                }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool(Title = "Execute Inline UCMD Code", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true),
     Description(@"Execute an inline UCMD code string directly — same executor and semantics as ExecuteScript (object creation cap, PARTIAL_RESULTS hints, error line/column computed relative to the passed code), but with no file step: no need to write a Temp script first, and no path sandbox/delete_on_success/Temp copy.

Intended for: probe/verification calls of 1-3 lines (read state, assert conditions, quick dump). Reusable build scripts should still be persisted as .ucmd files or addons.

Length boundary (NU-155): for anything beyond a few dozen lines, write a .ucmd file and call ExecuteScript instead — on failure, retries then re-send only the path, not the whole code, and the script survives for editing/reuse. A failed inline call dumps the code to Temp/last_error_code.ucmd for exactly this migration; re-sending a large inline blob on every retry re-bills the full text as output tokens each attempt.

Notes:
- The code travels as a JSON string, so there are no command-line escaping issues (only the CLI's --code form hits Windows quote-escaping pitfalls)
- Inline code leaves no on-disk audit trail; the Unity console echoes the code on every execution (success or failure, truncated at ~500 characters when too long) — check via get_logs --filter ""execute_code""
- Strict semicolon mode: multi-line inline code must likewise end every statement with ';'

The return value structure is identical to ExecuteScript (script_path is always empty).")]
    public async Task<string> ExecuteCode(
        [Description("Inline UCMD source (required; error line numbers are computed relative to this string; every statement ends with ';')")] string code,
        [Description("Context object path (optional, e.g. 'Main Camera', bound to the script variable self)")] string? context_object_path = null,
        [Description("Parameter dictionary (optional), injected at the top of the code as var declarations; keys must be declared by the code's top-of-file @param metadata")] Dictionary<string, object>? args = null,
        [Description("Client-side wait for the response, in seconds (default 30, max 3600) — same semantics as ExecuteScript's timeout_sec")] int timeout_sec = 30)
    {
        Logger.Debug($"ExecuteCode: {code.Length} chars");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ExecuteCodeParameters
            {
                Code = code,
                ContextObjectPath = context_object_path,
                Args = args
            };

            var response = await connection.SendCommandAsync("execute_code", parameters, SecondsToMs(timeout_sec));
            if (response == null)
            {
                return JsonSerializer.Serialize(new ExecuteScriptResponse
                {
                    Success = false,
                    Errors = new List<ScriptError> { new ScriptError { Message = "No response from Unity" } }
                }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool(Title = "Refresh Assets", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Force-refresh assets and trigger compilation. Returns task_id; in Play, refresh first waits for EnteredEditMode and does not resume Play. Stub carries PRE-REFRESH script_compile plus play_mode_before/action/after; completion carries the final post-state. Wait for 'task completed id=<task_id>' since the envelope timestamp or query status(task_id=...).")]
    public async Task<string> RefreshAssets()
    {
        Logger.Debug("RefreshAssets called");

        return await ExecuteAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("refresh_assets", null);
            return response ?? JsonSerializer.Serialize(new { success = false, error = "No response from Unity" }, JsonOptions);
        });
    }

    /// <summary>timeout_sec → ms，钳 [1, 3600]s（与 CLI --timeout 同界）。</summary>
    private static int SecondsToMs(int timeoutSec) =>
        Math.Clamp(timeoutSec, 1, 3600) * 1000;
}
