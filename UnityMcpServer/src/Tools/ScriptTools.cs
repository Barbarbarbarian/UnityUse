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
     Description("列出工程内所有可用的 UCMD 插件（递归扫描工程根目录，覆盖 Assets/、Packages/ 及自定义目录；自动排除 Temp/、Library/ 等非 addon 目录和测试脚本）。返回 JSON：{ count, addons: [{ path, name, description, category, parameters }] }。")]
    public async Task<string> ListAddons([Description("按名称/描述/分类模糊过滤的关键字（可选，不区分大小写）")] string? query = null)
    {
        Logger.Debug($"ListAddons called, query={query}");

        return await ExecuteAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("list_addons", new { query });
            return response ?? "{\"error\": \"No response from Unity\"}";
        });
    }

    [McpServerTool(Title = "Execute UCMD Script", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true),
     Description(@"执行高度兼容 C# 语法的脚本操作 Unity 场景。

脚本路径支持:
- 相对于项目根目录: Scripts/test.ucmd（推荐）
- 相对于 Assets 目录: Scripts/test.cs
- 工程根内的绝对路径: C:/Projects/MyProject/Temp/test.ucmd
- 自动添加后缀: test → test.ucmd
- 沙箱限制: 解析结果必须位于工程根内，工程外路径与 ../ 越界会被拒绝——需要执行工程外脚本时先复制进 Temp/ 再用相对路径

临时脚本工作流:
1. 创建临时脚本文件（如 Temp/xxx.ucmd）
2. 调用 ExecuteScript(script_path: 'Temp/xxx.ucmd', delete_on_success: true)
3. 执行成功后自动删除脚本文件，失败则保留脚本以供更正
(建议先使用 `workflow` 工具查看工作流程)

参数注入示例:
- args: { ""position"": { ""x"": 0, ""y"": 5, ""z"": 0 }, ""name"": ""Cube"" }
- 会在脚本开头生成: var position = Vector3(0, 5, 0); var name = ""Cube"";

	UCMD 是 C# 子集，有以下关键差异（首次编写前建议调用 script_ref 获取速览）:
	- 变量声明用 var，禁止 'string[] x = null;' 等不带初始化器的显式类型声明
	- Lambda 表达式 (=>) 不支持，请用 foreach/for 循环替代 LINQ 链
	- 反射不可用（GetField/GetProperty/SetValue/BindingFlags 会被拦截并报错）——访问私有/序列化字段的正确写法：
	    ✗ go.GetComponent<Light>().GetType().GetField(""m_Intensity"").SetValue(light, 5)
	    ✓ PropUtils.SetProperty(light, ""m_Intensity"", 5)   // Editor，支持 Undo
	    ✓ PropUtils.GetProperty(light, ""m_Intensity"")
	    ✓ DebugUtils.GetFields/GetProperties/Dump          // 只读检查任意对象
	- 默认仅自动导入 UnityEngine 和 System.Linq。其他命名空间（UnityEditor、TMPro、UnityEngine.UI、项目自定义命名空间等）需在脚本首行加 using 声明，或用完全限定名称（如 UnityEditor.AssetDatabase.FindAssets(...)）

示例:
- 从文件执行: ExecuteScript(script_path: 'UcmdAddons/create_cube.ucmd')
- 临时脚本: ExecuteScript(script_path: 'Temp/temp.ucmd', delete_on_success: true)
- 带参数执行: ExecuteScript(script_path: 'UcmdAddons/create_cube.ucmd', args: { position: { x: 0, y: 5, z: 0 } })

返回值:
- success: 是否成功（注意：Unity 内部 API 拒绝操作时不抛异常，success 仍为 true——见 result.unity_console_errors）
- result.total_execution_time_ms: 执行耗时（毫秒）
- result.slow_statement_warnings: 慢语句警告列表
- result.return_value: 脚本返回值
- result.output: 脚本内 log()/print() 的输出行（数组）
- result.unity_console_errors: 脚本执行期间 Unity Console 产生的 Error/Exception（数组）。典型场景：PrefabUtility.SaveAsPrefabAsset 保存含 missing script 的 prefab 时 Unity 打 LogError 但不抛异常——success=true 但此字段非空，表示 Unity 拒绝了操作。务必检查此字段以确认操作真正落盘
- error: 错误信息（失败时）")]
    public async Task<string> ExecuteScript(
        [Description("脚本文件路径（必需；支持项目根相对/Assets 相对/工程内绝对路径，自动补 .ucmd 后缀，必须在工程根内）")] string scriptPath,
        [Description("上下文物体路径（可选，如 'Main Camera' 或 'Parent/Child'，不带前导斜杠）")] string? contextObjectPath = null,
        [Description("参数字典（可选），在脚本开头注入为 var 声明；键必须由脚本顶部 @param 元数据声明（如 '// @param name : string'），未声明键会被拒绝（防注入）；字符串值自动全量转义，数值区域无关格式")] Dictionary<string, object>? args = null,
        [Description("执行成功后删除脚本文件（默认 false，用于临时脚本；仅限工程内 *.ucmd）")] bool deleteOnSuccess = false)
    {
        Logger.Debug($"ExecuteScript: scriptPath={scriptPath}, deleteOnSuccess={deleteOnSuccess}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ExecuteScriptParameters
            {
                ScriptPath = scriptPath,
                ContextObjectPath = contextObjectPath,
                Args = args,
                DeleteOnSuccess = deleteOnSuccess
            };

            var response = await connection.SendCommandAsync("execute_script", parameters, ConnectionManager.ScriptExecutionTimeoutMs);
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
     Description("强制刷新 Unity 资产数据库，触发脚本编译。异步触发，立即返回。响应中的 timestamp（ISO 8601）早于实际刷新时刻，agent 在等待编译完成后可将其作为 get_logs 的 since 参数，精确切分本次刷新后的编译报错日志。")]
    public async Task<string> RefreshAssets()
    {
        Logger.Debug("RefreshAssets called");

        return await ExecuteAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("refresh_assets", null);
            return response ?? JsonSerializer.Serialize(new { success = false, error = "No response from Unity" }, JsonOptions);
        });
    }
}
