#nullable enable
using UnityEngine;

namespace UnityUse.InputScript
{
    /// <summary>
    /// 播放态宿主：MonoBehaviour.Update 驱动调度器（Player 与 Editor 播放态）。
    /// 编辑态由 Editor 侧的 UisEditorHost（EditorApplication.update）驱动——双宿主互斥：
    /// 编辑态宿主只在 !isPlaying 时 Tick，本宿主只在 isPlaying 时 Tick，避免双驱动。
    /// 懒创建 + DontDestroyOnLoad；场景里无残留（hideFlags 隐藏）。
    /// </summary>
    public sealed class UisSchedulerHost : MonoBehaviour
    {
        private static UisSchedulerHost? _instance;

        public static void Ensure()
        {
            if (_instance != null) return;

            // 清理历史泄漏实例（早期版本误用 HideAndDontSave，跨域重载存活）
            var stale = UnityEngine.Object.FindObjectsOfType<UisSchedulerHost>(true);
            foreach (var old in stale)
                if (old != null) UnityEngine.Object.Destroy(old);

            var go = new GameObject("UisSchedulerHost");
            _instance = go.AddComponent<UisSchedulerHost>();
            DontDestroyOnLoad(go);   // 不用 HideAndDontSave：DontSave 对象跨重载存活会干扰 Play 进入
        }

        private void Update() => InputScriptScheduler.Instance.Tick();

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }
    }
}
