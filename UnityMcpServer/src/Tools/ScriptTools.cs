using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityMcp.Server.Models;
using UnityMcp.Server.Services;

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

    [McpServerTool, Description(@"执行 C# 风格脚本操作 Unity 场景。
参数:
- script: 脚本内容（必需）
- context_object_path: 上下文物体路径（可选，如 'Main Camera' 或 'Parent/Child'，不带前导斜杠）

支持的语法:
- 变量声明: var cube = new GameObject(""Cube"");
- 属性访问: transform.position, cube.transform.position.x
- 属性赋值: cube.transform.position = new Vector3(0, 5, 0);
- 方法调用: cube.SetActive(true), cube.AddComponent<Rigidbody>();
- 控制流: if, for, foreach

示例: ExecuteScript(script: 'var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); cube.transform.position = new Vector3(0, 5, 0);')")]
    public async Task<string> ExecuteScript(string script, string? contextObjectPath = null)
    {
        Logger.Debug($"ExecuteScript called, script length={script?.Length ?? 0}, contextObjectPath={contextObjectPath}");

        if (string.IsNullOrWhiteSpace(script))
        {
            var errorResponse = new ExecuteScriptResponse { Error = "script is required" };
            return JsonSerializer.Serialize(errorResponse);
        }

        if (!_connection.IsConnected)
        {
            var errorResponse = new ExecuteScriptResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new ExecuteScriptParameters
            {
                Script = script,
                ContextObjectPath = contextObjectPath
            };

            var response = await _connection.SendCommandAsync("execute_script", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ExecuteScriptResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("ExecuteScript failed", ex);
            var errorResponse = new ExecuteScriptResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }
}
