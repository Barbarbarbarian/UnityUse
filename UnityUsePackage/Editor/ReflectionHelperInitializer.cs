using UnityUse.ScriptExecutor;

namespace UnityUse.Editor
{
    /// <summary>
    /// ReflectionHelper 初始化器
    /// 在 Unity Editor 启动时预加载所有类型
    /// </summary>
    [UnityEditor.InitializeOnLoad]
    internal static class ReflectionHelperInitializer
    {
        static ReflectionHelperInitializer()
        {
            ReflectionHelper.PreloadAllTypes();

            // 注册执行上下文初始化回调，应用编辑器设置
            ExecutorBase.OnContextInitialized = context =>
            {
                ExecutorSettings.ApplyToContext(context);

                // 可取消进度条：脚本无墙钟超时（2026-11-10 移除），长脚本的人工出路。
                // batchmode（headless 测试）无 UI，不注入——回调保持 null 零开销。
                if (!UnityEngine.Application.isBatchMode)
                {
                    ScriptProgressCancellation.Reset();
                    context.OnStatementBoundary = () => ScriptProgressCancellation.Check(context);
                }
                else
                {
                    context.OnStatementBoundary = null;
                }
            };
        }
    }
}
