using UnityEngine;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// Physics 包装器
    /// </summary>
    public class PhysicsWrapper
    {
        public float gravity
        {
            get => UnityEngine.Physics.gravity.y;
            set => UnityEngine.Physics.gravity = new Vector3(0, value, 0);
        }

        // 常用方法可以在这里添加
    }
}
