using UnityEngine;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// Vector2 包装器
    /// </summary>
    public class Vector2Wrapper
    {
        public Vector2 zero => Vector2.zero;
        public Vector2 one => Vector2.one;
        public Vector2 up => Vector2.up;
        public Vector2 down => Vector2.down;
        public Vector2 left => Vector2.left;
        public Vector2 right => Vector2.right;

        public float Distance(Vector2 a, Vector2 b) => Vector2.Distance(a, b);
    }
}
