using UnityEngine;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// Quaternion 包装器
    /// </summary>
    public class QuaternionWrapper
    {
        public Quaternion identity => Quaternion.identity;

        public Quaternion Euler(float x, float y, float z) => Quaternion.Euler(x, y, z);
        public Quaternion Euler(Vector3 euler) => Quaternion.Euler(euler);
        public Quaternion LookRotation(Vector3 forward) => Quaternion.LookRotation(forward);
        public Quaternion LookRotation(Vector3 forward, Vector3 up) => Quaternion.LookRotation(forward, up);
        public Quaternion Slerp(Quaternion a, Quaternion b, float t) => Quaternion.Slerp(a, b, t);
    }
}
