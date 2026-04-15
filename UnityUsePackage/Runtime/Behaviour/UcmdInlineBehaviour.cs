using UnityEngine;

namespace UnityUse
{
    /// <summary>
    /// 内联脚本文本的 UcmdBehaviour 子类。
    /// 脚本存储在序列化的文本字段中，可直接在 Inspector 中编辑。
    /// </summary>
    public class UcmdInlineBehaviour : UcmdBehaviour
    {
        [TextArea(10, 30)]
        [SerializeField] private string _scriptText;

        protected override string LoadScript() => _scriptText;

        /// <summary>
        /// 获取/设置内联脚本文本
        /// </summary>
        public string ScriptText
        {
            get => _scriptText;
            set => _scriptText = value;
        }
    }
}
