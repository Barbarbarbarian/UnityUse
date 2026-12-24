#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 会话信息：把当前实例的身份与模式写入 &lt;项目根&gt;/.unityuse/session.json，
    /// 供 CLI 等外部工具在连接失败时给出更准确的诊断（如"实例可能在域重载中"）。
    /// 同时把 Play 模式切换打成日志行，方便 agent 在 get_logs 里关联时间线。
    /// </summary>
    [InitializeOnLoad]
    internal static class SessionInfo
    {
        private const string LogPrefix = "[UnityUse]";
        private const string FileSubPath = ".unityuse/session.json";

        [Serializable]
        public class SessionInfoData
        {
            public string pipe_name = "";
            public string project = "";
            public string unity_version = "";
            public string mode = "";
            public int pid;
            public string updated_at = "";
        }

        static SessionInfo()
        {
            // 与 UnityMcpPackage 相同：AssetImportWorker 等子进程跳过，
            // 避免触发 UnityUseService 懒加载而在子进程里误起管道服务器
            if (IsSubprocess()) return;

            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += () => Write("reloading");
            EditorApplication.quitting += () => Write("quitting");

            Write(EditorApplication.isPlaying ? "play" : "edit");
        }

        /// <summary>
        /// 子进程守卫(AssetImportWorker[-adb2]/batchmode 等):这些进程加载同一 Editor 程序集,
        /// 但不该起管道服务器/订阅日志/驱动规则循环。2026-10 收敛为公共唯一实现——
        /// 此前四份拷贝各改各的,看门狗就是漏拷的那份(在子进程里拉起了服务抢管道名)。
        /// </summary>
        internal static bool IsSubprocess()
        {
            var args = Environment.GetCommandLineArgs();
            foreach (var arg in args)
            {
                if (arg == "-batchMode" || arg == "-adb2") return true;
            }
            return false;
        }

        /// <summary>当前会话信息（pipe/project 等不变字段实时取，mode/时间为写入时快照）。</summary>
        public static SessionInfoData Current(string mode)
        {
            return new SessionInfoData
            {
                pipe_name = UnityUseService.Instance.PipeName,
                project = Application.productName,
                unity_version = Application.unityVersion,
                mode = mode,
                pid = Process.GetCurrentProcess().Id,
                updated_at = DateTime.Now.ToString("o"),
            };
        }

        /// <summary>写入 session.json（IO 失败静默）。</summary>
        public static void Write(string mode)
        {
            try
            {
                var root = Directory.GetParent(Application.dataPath)!.FullName;
                var path = Path.Combine(root, FileSubPath);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonConvert.SerializeObject(Current(mode), Formatting.Indented));
            }
            catch (Exception)
            {
                // 会话信息是增值诊断，失败不影响主链路
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            var mode = EditorApplication.isPlaying ? "play" : "edit";
            Write(mode);
            // EnteredEditMode 这一行是 play_mode 的确认路径之一（get_logs --filter "play mode changed"），
            // 而它正落在退出 Play 的日志黑障窗口里——走送达校验的发射路径
            UnityUse.Editor.Commands.LogCommands.LogCaptured(
                $"{LogPrefix} play mode changed: {state} (mode={mode})");
        }
    }
}
