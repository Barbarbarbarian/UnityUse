using System;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// Unity MCP 包入口点，在 Unity 启动时自动初始化
    /// </summary>
    [InitializeOnLoad]
    internal static class UnityMcpPackage
    {
        private const string LogPrefix = "[UnityUse]";

        static UnityMcpPackage()
        {
            // AssetImportWorker 等子进程加载相同程序集时跳过 MCP 初始化，
            // 避免子进程创建同名管道服务器与主进程冲突（公共守卫实现见 SessionInfo.IsSubprocess）
            if (Utils.SessionInfo.IsSubprocess())
            {
                return;
            }

            Debug.Log($"{LogPrefix} Package initializing...");

            // 初始化服务
            var service = UnityUseService.Instance;

            // 注册 Unity 关闭事件
            EditorApplication.quitting += OnQuitting;

            // 注册域重载事件，确保域重载前停止管道服务器，
            // 防止后台线程的异步管道回调在域卸载后访问已失效的托管对象
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;

            // NU-191：指路并入现有行尾，不加新行——init 日志每次域重载都打，独立一行会反复刷。
            // 编辑器本地增强独立可用，Console 里这里是唯一告诉人类"此包可被 AI agent 驱动"的入口
            Debug.Log($"{LogPrefix} Package initialized. Pipe: {service.PipeName} — install the CLI or MCP server " +
                      $"to let AI agents drive this editor (docs: https://github.com/Barbarbarbarian/UnityUse#getting-started)");
        }

        private static void OnBeforeAssemblyReload()
        {
            Debug.Log($"{LogPrefix} Domain reloading, stopping service...");
            UnityUseService.Instance.Stop();
        }

        private static void OnQuitting()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            Debug.Log($"{LogPrefix} Unity is quitting, stopping service...");
            UnityUseService.Instance.Stop();
        }
    }
}