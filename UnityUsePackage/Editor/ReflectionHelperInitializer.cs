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

            // 注册执行上下文初始化回调，应用编辑器设置
            ExecutorBase.OnContextInitialized = context =>
            {
                ExecutorSettings.ApplyToContext(context);
            };
        }
    }
}
