using System.IO;
using UnityEngine;

namespace UnityUse
{
    /// <summary>
    /// 从 StreamingAssets 加载脚本文件的 UcmdBehaviour 子类。
    /// </summary>
    public class UcmdFileBehaviour : UcmdBehaviour
    {
        [SerializeField] private string _scriptPath;

        protected override string LoadScript()
        {
            if (string.IsNullOrWhiteSpace(_scriptPath))
            {
                Debug.LogError($"[UcmdFileBehaviour] Script path is empty on '{gameObject.name}'");
                return null;
            }

            var fullPath = Path.Combine(Application.streamingAssetsPath, _scriptPath);

            if (!File.Exists(fullPath))
            {
                Debug.LogError($"[UcmdFileBehaviour] Script file not found: {fullPath}");
                return null;
            }

            return File.ReadAllText(fullPath);
        }

        /// <summary>
        /// 获取/设置脚本文件路径（StreamingAssets 下的相对路径）
        /// </summary>
        public string ScriptPath
        {
            get => _scriptPath;
            set => _scriptPath = value;
        }
    }
}
