#nullable enable
using System;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// 管道服务看门狗：周期性检查 UnityUseService 是否在监听，死了就重启。
    ///
    /// 背景（agent 反馈的 P0）：连续多次域重载后编辑器侧 NamedPipeServer 停止且
    /// 不再复活，CLI 持续连接失败，需人工聚焦编辑器窗口才恢复。此前的唯一重启路径
    /// 是域重载完成时 [InitializeOnLoad] 静态构造链——任何环节失败（启动时管道名被
    /// 前一个域泄漏的实例占住、监听任务意外死亡后 IsRunning 卡在 true、服务构造抛
    /// 异常）都会导致"停了且永不重启"。看门狗把所有这类死亡模式变成 ≤5 秒的自愈。
    ///
    /// 局限（诚实声明）：普通失焦 EditMode 只是降频，看门狗仍会 tick；但模态窗口、
    /// 同步长任务或进程挂起会阻断主循环，使看门狗与 [InitializeOnLoad] 一样冻结。
    /// 这种情况需要先解除实际的 UI/主线程阻塞或恢复进程，不能靠包内 update 续办绕过。
    /// </summary>
    [InitializeOnLoad]
    internal static class UnityUseServiceWatchdog
    {
        private const string LogPrefix = "[UnityUse]";
        private const double CheckIntervalSeconds = 5.0;

        /// <summary>主循环阻塞审计阈值：update 间隔超过它就在恢复时补一条日志，
        /// 事后解释"编辑器那段时间为什么不应答"（模态弹窗/同步主线程工作/进程挂起）。</summary>
        private const double BlockedGapWarnSeconds = 10.0;

        private static double _nextCheck;
        private static double _lastTickTime;

        static UnityUseServiceWatchdog()
        {
            // 子进程守卫(2026-10):AssetImportWorker 也会加载本程序集,看门狗在此 tick 会
            // 懒加载 UnityUseService → 在子进程里创建同名管道(maxNumberOfServerInstances=1),
            // 黑障窗口里可能抢走主编辑器的管道名,CLI 短暂连到 import worker
            if (Utils.SessionInfo.IsSubprocess()) return;

            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            // 主循环阻塞审计：模态弹窗/重度导入期间 update 停转，恢复后第一帧
            // 用间隔还原阻塞时长（timeSinceStartup 走墙钟，阻塞期间照常走秒）
            var now = EditorApplication.timeSinceStartup;
            if (_lastTickTime > 0 && now - _lastTickTime > BlockedGapWarnSeconds)
            {
                Debug.LogWarning(
                    $"{LogPrefix} watchdog: editor main loop was blocked for {now - _lastTickTime:F1}s " +
                    "(modal dialog / synchronous main-thread work / process suspended?) — commands sent during that window timed out");
            }
            _lastTickTime = now;

            if (now < _nextCheck) return;
            _nextCheck = now + CheckIntervalSeconds;

            // 编译/重载进行中服务理应未起，等沉降后再查，避免误报
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            try
            {
                // 触碰 Instance 也是自愈点：服务静态构造链曾在重载中抛异常导致
                // _instance 为 null 时，这里会重新走一遍构造+启动
                var service = UnityUseService.Instance;
                if (!service.IsRunning)
                {
                    Debug.LogWarning($"{LogPrefix} watchdog: pipe server not running, restarting...");
                    service.Start();
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LogPrefix} watchdog check failed: {ex.Message}");
            }
        }
    }
}
