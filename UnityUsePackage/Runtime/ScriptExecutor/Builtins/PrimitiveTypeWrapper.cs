using UnityEngine;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// PrimitiveType 包装器
    /// </summary>
    public class PrimitiveTypeWrapper
    {
        public int Sphere => (int)PrimitiveType.Sphere;
        public int Cube => (int)PrimitiveType.Cube;
        public int Plane => (int)PrimitiveType.Plane;
        public int Cylinder => (int)PrimitiveType.Cylinder;
        public int Capsule => (int)PrimitiveType.Capsule;
    }
}
