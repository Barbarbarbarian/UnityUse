using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// Unity MCP 包入口点，在 Unity 启动时自动初始化
    /// </summary>
    [InitializeOnLoad]
    public static class UnityMcpPackage
    {
        private const string LogPrefix = "[UnityMCP]";

        static UnityMcpPackage()
        {
            Debug.Log($"{LogPrefix} Package initializing...");

            // 初始化服务
            var service = UnityUseService.Instance;

            // 注册 Unity 关闭事件
            EditorApplication.quitting += OnQuitting;

            Debug.Log($"{LogPrefix} Package initialized. Pipe: {service.PipeName}");
        }

        private static void OnQuitting()
        {
            Debug.Log($"{LogPrefix} Unity is quitting, stopping service...");
            UnityUseService.Instance.Stop();
        }
    }
}