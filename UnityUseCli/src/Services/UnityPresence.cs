using System;
using System.Diagnostics;

namespace UnityUse.Cli.Services;

/// <summary>
/// NU-190：「没有实例」的三档分诊。此前 scan / pair / 自动配对失败共用一句
/// "Make sure Unity Editor is running"——编辑器开着但工程没装 UnityUse 包的 agent
/// 读到的唯一信息是"编辑器没开"，标准反应是去反复启动/检查编辑器的无效循环；
/// 指了出口，指错了（NU-94 家族原则的反面实例）。探测 Unity 进程后分诊：
/// 进程不在 → 旧文案（正确保留）；进程在、管道零个 → 换词指路装包。
/// "probably" 兜住不可区分形态：装了包但服务被禁用、编辑器还在加载、
/// 开的是非 UnityUse 工程。Hub 多开与 -batchmode 同名进程不做命令行深查。
/// </summary>
internal static class UnityPresence
{
    /// <summary>
    /// 测试缝（golden rig 专用）：UNITYUSE_TEST_UNITY_RUNNING=0|1 固定探测结果，
    /// 使失败文案在有无编辑器的机器上都可黄金化（rig 清洗后恒显式注入）。
    /// 生产环境不设此变量。
    /// </summary>
    public static bool IsUnityRunning()
    {
        var forced = Environment.GetEnvironmentVariable("UNITYUSE_TEST_UNITY_RUNNING");
        if (forced == "0") return false;
        if (forced == "1") return true;
        try { return Process.GetProcessesByName("Unity").Length > 0; }
        catch { return false; } // 探测失败按进程不在处置：宁可少一句指路，不误报"没开编辑器"
    }

    /// <summary>「没有实例」的分诊文案。文案与 TS 引擎逐字一致（golden 双侧拦）。</summary>
    public static string NoInstancesMessage(bool unityRunning) => unityRunning
        ? "Unity Editor is running, but no UnityUse pipe was found — the UnityUse package is probably " +
          "not installed in the open project(s). Install the package (docs: " +
          "https://github.com/Barbarbarbarian/UnityUse#getting-started) and reopen/reload the project."
        : "No Unity instances found. Make sure Unity Editor is running.";
}
