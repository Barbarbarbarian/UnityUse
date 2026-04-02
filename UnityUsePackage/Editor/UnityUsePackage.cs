using System;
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
            // AssetImportWorker 等子进程加载相同程序集时跳过 MCP 初始化，
            // 避免子进程创建同名管道服务器与主进程冲突
            if (IsSubprocess())
            {
                return;
            }

            Debug.Log($"{LogPrefix} Package initializing...");

            // 初始化服务
            var service = UnityUseService.Instance;

            // 注册 Unity 关闭事件
            EditorApplication.quitting += OnQuitting;

            Debug.Log($"{LogPrefix} Package initialized. Pipe: {service.PipeName}");
        }

        private static bool IsSubprocess()
        {
            var args = Environment.GetCommandLineArgs();
            foreach (var arg in args)
            {
                if (arg == "-batchMode" || arg == "-adb2")
                {
                    return true;
                }
            }
            return false;
        }

        private static void OnQuitting()
        {
            Debug.Log($"{LogPrefix} Unity is quitting, stopping service...");
            UnityUseService.Instance.Stop();
        }
    }
}