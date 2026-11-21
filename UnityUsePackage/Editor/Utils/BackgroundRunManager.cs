#nullable enable
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// "允许后台运行"开关（控制面板）背后的两件事：
    /// 1. 前台 Editor 更新率——把 Interaction Mode 切到 No Throttling，取消前台空闲等待。
    ///    失焦 EditMode 在所有 Interaction Mode 下仍会降频；update 命令泵继续运行，但不能承诺
    ///    与前台相同的 tick 速率；
    /// 2. Play Mode 失焦继续（未手动 Pause）——Application.runInBackground = true（进 Play Mode 时 Unity 会用
    ///    PlayerSettings.runInBackground 重新初始化该值，因此在 EnteredPlayMode 重应用）。
    /// Interaction Mode 是机器级偏好（影响本机所有 Unity 项目），开启前备份用户原值，关闭时恢复。
    /// UCMD-only（internal by design）：SKILL.md 教的是 execute_code 全限定名调用（UCMD 反射通道，
    /// 不受可见性影响），用户程序集不可 C# 直调（防意外依赖）；脚本可达性由
    /// ScriptAliasVisibilityTests 锁定，改回 public 前先读 DesignDecisions.md 决策记录 2026-11-21。
    /// </summary>
    [InitializeOnLoad]
    internal static class BackgroundRunManager
    {
        // Unity 原生偏好键（Preferences > General > Interaction Mode）。键名与枚举值以 UnityCsReference
        // Editor/Mono/PreferencesWindow/PreferencesSettingsProviders.cs 的 DrawInteractionModeOptions 为准：
        // 0=Default(空闲 4ms) 1=NoThrottling(0ms，永不空闲) 2=MonitorRefreshRate(~16ms) 3=Custom(1~33ms)；
        // Unity 的约定是 Default 模式 = 两个键都不存在（删除而非写 0）
        private const string UnityKeyMode = "InteractionMode";
        private const string UnityKeyIdle = "ApplicationIdleTime";
        private const int ModeNoThrottling = 1;

        // 本工具自己的键（机器级 EditorPrefs，与 ExecutorSettings 同风格）
        private const string KeyEnabled = "UnityUse.Service.BackgroundRun";
        private const string KeySavedMode = "UnityUse.Service.BackgroundRun.SavedMode";
        private const string KeySavedIdle = "UnityUse.Service.BackgroundRun.SavedIdle";
        // 备份哨兵：-1 表示原键不存在（Default 模式），恢复时按 Unity 约定删键
        private const int SavedNone = -1;

        /// <summary>开关是否开启（意图值；实际状态以 <see cref="CurrentModeLabel"/> 和 Application.runInBackground 为准）</summary>
        public static bool Enabled => EditorPrefs.GetBool(KeyEnabled, false);

        static BackgroundRunManager()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        /// <summary>
        /// 开启/关闭后台运行。返回 false 表示即时应用失败（偏好已写入，重启编辑器后生效）。
        /// 已处于目标状态时为幂等 no-op。
        /// </summary>
        public static bool SetEnabled(bool enable)
        {
            if (enable == Enabled) return true;

            var applied = true;
            if (enable)
            {
                SaveBackup();
                EditorPrefs.SetInt(UnityKeyMode, ModeNoThrottling);
                EditorPrefs.SetInt(UnityKeyIdle, 0);
                applied = UpdateInteractionModeSettings();
                Application.runInBackground = true;
                EditorPrefs.SetBool(KeyEnabled, true);
            }
            else
            {
                EditorPrefs.SetBool(KeyEnabled, false);
                RestoreBackup();
                applied = UpdateInteractionModeSettings();
                // 回到项目设置的自然值；下一次进 Play Mode Unity 也会从 PlayerSettings 重新初始化
                Application.runInBackground = PlayerSettings.runInBackground;
            }
            return applied;
        }

        /// <summary>当前 Interaction Mode 的机器可读值（ping/pair 协议用；Runtime Player 无此概念）</summary>
        public static string CurrentModeId => EditorPrefs.GetInt(UnityKeyMode, 0) switch
        {
            1 => "no_throttling",
            2 => "monitor_refresh_rate",
            3 => "custom",
            _ => "default"
        };

        /// <summary>当前 Interaction Mode 的显示名（控制面板用，实时读 Unity 实际偏好，用户手动改过也能反映漂移）</summary>
        public static string CurrentModeLabel => EditorPrefs.GetInt(UnityKeyMode, 0) switch
        {
            1 => "No Throttling",
            2 => "Monitor Refresh Rate",
            3 => "Custom",
            _ => "Default"
        };

        /// <summary>
        /// 后台能力按状态区分：EditMode 命令由 update 驱动，失焦后可能降频；PlayMode
        /// 由 runInBackground 与 Pause 决定。Game 窗口帧还受平台和窗口可见状态影响，
        /// 截图保留离屏兜底，不把"失焦/最小化必然停绘"当成跨平台规则。
        /// </summary>
        public static string PlatformScopeNote =>
            Application.platform == RuntimePlatform.OSXEditor
                ? "macOS: unfocused EditMode commands continue at a reduced rate; Game rendering varies with Play/window state, and screenshots retain an offscreen fallback"
                : "Windows/Linux: editor commands are update-driven and unfocused EditMode may be throttled; Game rendering depends on Play/window state, with an offscreen screenshot fallback";

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            // 进 Play Mode 时 Unity 用 PlayerSettings.runInBackground 重新初始化该值，开关开启时重应用；
            // Interaction Mode 是持久偏好，不需要（也不应该）在这里重打——用户手动改回偏好不该被域重载覆盖
            if (state == PlayModeStateChange.EnteredPlayMode && Enabled)
                Application.runInBackground = true;
        }

        private static void SaveBackup()
        {
            EditorPrefs.SetInt(KeySavedMode,
                EditorPrefs.HasKey(UnityKeyMode) ? EditorPrefs.GetInt(UnityKeyMode) : SavedNone);
            EditorPrefs.SetInt(KeySavedIdle,
                EditorPrefs.HasKey(UnityKeyIdle) ? EditorPrefs.GetInt(UnityKeyIdle) : SavedNone);
        }

        private static void RestoreBackup()
        {
            RestoreKey(UnityKeyMode, KeySavedMode);
            RestoreKey(UnityKeyIdle, KeySavedIdle);
            EditorPrefs.DeleteKey(KeySavedMode);
            EditorPrefs.DeleteKey(KeySavedIdle);
        }

        private static void RestoreKey(string unityKey, string savedKey)
        {
            if (EditorPrefs.GetInt(savedKey, SavedNone) == SavedNone)
                EditorPrefs.DeleteKey(unityKey);
            else
                EditorPrefs.SetInt(unityKey, EditorPrefs.GetInt(savedKey));
        }

        /// <summary>
        /// EditorApplication.UpdateInteractionModeSettings 是 internal（EditorApplication.bindings.cs），
        /// 与 Unity 偏好窗口改 Interaction Mode 走的同一条应用路径，可立即生效无需重启。
        /// 反射失败（Unity 版本变动）则只写偏好，重启编辑器后生效。
        /// </summary>
        private static bool UpdateInteractionModeSettings()
        {
            try
            {
                var method = typeof(EditorApplication).GetMethod("UpdateInteractionModeSettings",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (method == null) return false;
                method.Invoke(null, Array.Empty<object>());
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
