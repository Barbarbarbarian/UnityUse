#nullable enable
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 域重载时长测量（refresh 生命周期三段之三，2026-11-01）：
    /// beforeAssemblyReload 打点（SessionState——跨重载的合法存储）→
    /// InitializeOnLoad 读取做差 → "domain reload completed in Xms"。
    ///
    /// 战略价值：S1 pending-marker 机制的 10 行彩排——同样的写入路径
    /// （beforeAssemblyReload）与补发路径（InitializeOnLoad），载荷换成
    /// 编译裁决即 S1 本体；先用 trivial 载荷把这条通路在生产里跑通。
    ///
    /// Worker 子进程 reload 常态化（每次资产导入都整域重载），不记。
    /// 机器睡眠落在重载中间会膨胀读数（墙钟）——&gt;300s 附注。
    /// </summary>
    [InitializeOnLoad]
    internal static class ReloadDurationProbe
    {
        private const string StartKey = "UnityUse.ReloadDuration.StartRealtime";

        static ReloadDurationProbe()
        {
            if (SessionInfo.IsSubprocess()) return;

            var start = SessionState.GetFloat(StartKey, -1f);
            if (start >= 0f)
            {
                var durSeconds = Time.realtimeSinceStartup - start;
                var sanity = durSeconds > 300f ? " (measurement may span a suspend gap)" : "";
                Debug.Log($"[UnityUse] domain reload completed in {durSeconds * 1000f:F0}ms{sanity}");
            }
            SessionState.SetFloat(StartKey, -1f);

            AssemblyReloadEvents.beforeAssemblyReload += () =>
                SessionState.SetFloat(StartKey, Time.realtimeSinceStartup);
        }
    }
}
