using UnityEngine;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// Vector3 包装器（提供静态属性）
    /// </summary>
    public class Vector3Wrapper
    {
        public Vector3 zero => Vector3.zero;
        public Vector3 one => Vector3.one;
        public Vector3 up => Vector3.up;
        public Vector3 down => Vector3.down;
        public Vector3 left => Vector3.left;
        public Vector3 right => Vector3.right;
        public Vector3 forward => Vector3.forward;
        public Vector3 back => Vector3.back;

        public float Distance(Vector3 a, Vector3 b) => Vector3.Distance(a, b);
        public Vector3 Lerp(Vector3 a, Vector3 b, float t) => Vector3.Lerp(a, b, t);
        public Vector3 Normalize(Vector3 v) => Vector3.Normalize(v);
    }
}
