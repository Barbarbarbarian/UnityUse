using UnityEngine;

namespace UnityUse.ScriptExecutor.Builtins
{
    /// <summary>
    /// Time 包装器
    /// </summary>
    public class TimeWrapper
    {
        public float time => UnityEngine.Time.time;
        public float deltaTime => UnityEngine.Time.deltaTime;
        public float fixedDeltaTime => UnityEngine.Time.fixedDeltaTime;
        public int frameCount => UnityEngine.Time.frameCount;
        public float timeScale
        {
            get => UnityEngine.Time.timeScale;
            set => UnityEngine.Time.timeScale = value;
        }
    }
}
