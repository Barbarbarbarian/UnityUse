using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityMcp.Server.Models;
using UnityMcp.Server.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace UnityMcp.Server.Tools;

[McpServerToolType]
public class ScriptTools
{
    private readonly IConnectionManager _connection;

    public ScriptTools(IConnectionManager connection)
    {
        _connection = connection;
        Logger.Debug("ScriptTools constructed");
    }

    [McpServerTool, Description("列出所有可用的 MCP 插件。参数 dir 为扫描目录（可选，默认为当前工作目录），递归扫描子目录。返回 Markdown 表格格式。")]
    public Task<string> ListAddons(string? dir = null)
    {
        Logger.Debug($"ListAddons called, dir={dir}");

        try
        {
            var result = AddonLoader.ScanAddonsAsMarkdown(dir);
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            Logger.Error("ListAddons failed", ex);
            return Task.FromResult($"Error: {ex.Message}");
        }
    }

    [McpServerTool, Description(@"执行 C# 风格脚本操作 Unity 场景。

参数:
- script_path: 脚本文件路径（必需，支持相对路径）
- context_object_path: 上下文物体路径（可选，如 'Main Camera' 或 'Parent/Child'，不带前导斜杠）
- args: 参数字典（可选，在脚本开头注入变量）
- delete_on_success: 执行成功后是否删除脚本文件（可选，默认 false，用于临时脚本）

脚本路径支持:
- 绝对路径: C:/Projects/MyProject/Scripts/test.ucmd
- 相对于项目根目录: Scripts/test.ucmd
- 相对于 Assets 目录: Scripts/test.cs
- 自动添加后缀: test → test.ucmd

临时脚本工作流:
1. 创建临时脚本文件（如 Temp/xxx.ucmd）
2. 调用 ExecuteScript(script_path: 'Temp/xxx.ucmd', delete_on_success: true)
3. 执行成功后自动删除脚本文件

参数注入示例:
- args: { ""position"": { ""x"": 0, ""y"": 5, ""z"": 0 }, ""name"": ""Cube"" }
- 会在脚本开头生成: var position = Vector3(0, 5, 0); var name = ""Cube"";

支持的语法:
- 变量声明: var cube = new GameObject(""Cube"");
- 属性访问: transform.position, cube.transform.position.x
- 属性赋值: cube.transform.position = new Vector3(0, 5, 0);
- 方法调用: cube.SetActive(true), cube.AddComponent<Rigidbody>();
- 控制流: if, for, foreach

示例:
- 从文件执行: ExecuteScript(script_path: 'Scripts/create_cube.ucmd')
- 临时脚本: ExecuteScript(script_path: 'Temp/temp.ucmd', delete_on_success: true)
- 带参数执行: ExecuteScript(script_path: 'create_cube.ucmd', args: { position: { x: 0, y: 5, z: 0 } })")]
    public async Task<string> ExecuteScript(string scriptPath, string? contextObjectPath = null, Dictionary<string, object>? args = null, bool deleteOnSuccess = false)
    {
        Logger.Debug($"ExecuteScript: scriptPath={scriptPath}, deleteOnSuccess={deleteOnSuccess}");

        if (!_connection.IsConnected)
        {
            var errorResponse = new ExecuteScriptResponse
            {
                Success = false,
                Errors = new List<ScriptError> { new ScriptError { Message = "Not connected to Unity. Use 'connect' first." } }
            };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new ExecuteScriptParameters
            {
                ScriptPath = scriptPath,
                ContextObjectPath = contextObjectPath,
                Args = args,
                DeleteOnSuccess = deleteOnSuccess
            };

            var response = await _connection.SendCommandAsync("execute_script", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ExecuteScriptResponse
                {
                    Success = false,
                    Errors = new List<ScriptError> { new ScriptError { Message = "No response from Unity" } }
                });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("ExecuteScript failed", ex);
            var errorResponse = new ExecuteScriptResponse
            {
                Success = false,
                Errors = new List<ScriptError> { new ScriptError { Message = ex.Message } }
            };
            return JsonSerializer.Serialize(errorResponse);
        }
    }
}
