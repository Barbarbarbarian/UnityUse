using UnityUse.ScriptExecutor;

namespace UnityUse.Editor
{
    /// <summary>
    /// ReflectionHelper 初始化器
    /// 在 Unity Editor 启动时预加载所有类型
    /// </summary>
    [UnityEditor.InitializeOnLoad]
    public static class ReflectionHelperInitializer
    {
        static ReflectionHelperInitializer()
        {
            ReflectionHelper.PreloadAllTypes();
        }
    }
}
