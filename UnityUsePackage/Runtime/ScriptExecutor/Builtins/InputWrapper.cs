using UnityEngine;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// Input 包装器（只读）
    /// </summary>
    public class InputWrapper
    {
        public Vector3 mousePosition => UnityEngine.Input.mousePosition;
        public bool anyKey => UnityEngine.Input.anyKey;
        public bool anyKeyDown => UnityEngine.Input.anyKeyDown;

        public bool GetKey(string name) => UnityEngine.Input.GetKey(name);
        public bool GetKeyDown(string name) => UnityEngine.Input.GetKeyDown(name);
        public bool GetKeyUp(string name) => UnityEngine.Input.GetKeyUp(name);
        public bool GetMouseButton(int button) => UnityEngine.Input.GetMouseButton(button);
    }
}
