using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
    /// <summary>
    /// LifecycleExecutor 回归测试（2026-10）：try/finally（修复前 switch 缺 TryStatement
    /// 分支，try 块与 finally 都静默落空）、多变量声明（同款缺分支）、顶层 return
    /// （修复前被当初始化失败）、CallDepth 超限泄漏（修复前每次超限 +1，约 50 次后
    /// 组件永久失效）、LastError 成功清除。
    /// </summary>
    [TestFixture]
    public class LifecycleExecutorTests
    {
        private static LifecycleExecutor InitOk(string script)
        {
            var exec = new LifecycleExecutor();
            var error = exec.Initialize(script);
            Assert.IsNull(error, error);
            Assert.IsTrue(exec.IsInitialized);
            return exec;
        }

        [Test]
        public void TryFinally_BodyRuns_AndFinallyRuns()
        {
            var exec = InitOk(
                "var log = \"\";\n" +
                "function F() {\n" +
                "    try { log = log + \"T\"; } finally { log = log + \"F\"; }\n" +
                "    return log;\n" +
                "}\n");
            Assert.AreEqual("TF", exec.CallFunction("F"));
        }

        [Test]
        public void MultiVarDeclaration_DeclaresAll()
        {
            var exec = InitOk(
                "var a = 1, b = 2;\n" +
                "function S() { return a + b; }\n");
            Assert.AreEqual(3, exec.CallFunction("S"), "修复前:MultiVarDeclaration 分支缺失，a/b 均未声明");
        }

        [Test]
        public void TopLevelReturn_InitializesSuccessfully()
        {
            var exec = new LifecycleExecutor();
            var error = exec.Initialize("var x = 1;\nreturn;\nfunction F() { return x; }\n");
            Assert.IsNull(error, "顶层 return = 初始化提前完成，不是失败（修复前:Initialization error）");
            Assert.IsTrue(exec.IsInitialized);
            Assert.AreEqual(1, exec.CallFunction("F"));
        }

        [Test]
        public void CallDepthOverflow_DoesNotLeak_AcrossCalls()
        {
            var exec = InitOk(
                "var depth = 0;\n" +
                "function Runaway(n) { depth = n; return Runaway(n + 1); }\n" +
                "function Shallow() { return 7; }\n");

            // 反复触发深度上限（CallFunction 内部捕获，LastError 置位）——泄漏是按次数累积的：
            // 修复前每次超限 +1（++ 在检查前、finally 覆盖不到），超过 MaxCallDepth=50 次后
            // 连 Shallow 都会被深度检查当场拒绝（组件永久失效）
            // 每次超限 CallFunction 都会 Debug.LogError（组件运行时错误对用户可见是设计行为）：
            // 正式 Test Runner 下需逐条 Expect，AntlrTestRunner 无 log scope——防御性跳过
            for (var i = 0; i < 55; i++)
            {
                try
                {
                    UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                        new System.Text.RegularExpressions.Regex(
                            @"Runtime error in 'Runaway' at line \d+: Function call depth limit exceeded"));
                }
                catch (System.InvalidOperationException) { }
                Assert.IsNull(exec.CallFunction("Runaway", new object[] { 0 }), $"overflow #{i} 应以错误收场");
                StringAssert.Contains("depth", exec.LastError);
            }

            for (var i = 0; i < 5; i++)
                Assert.AreEqual(7, exec.CallFunction("Shallow"), $"第 {i + 1} 次浅调用失败（深度泄漏）");
        }

        [Test]
        public void LastError_ClearsOnSuccessfulCall()
        {
            var exec = InitOk("function Boom() { return nosuchvar; }\nfunction Fine() { return 1; }\n");

            // Boom 的失败调用会 Debug.LogError（同上：正式 Test Runner 需 Expect，自定义 runner 跳过）
            try
            {
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                    new System.Text.RegularExpressions.Regex(@"Runtime error in 'Boom'.*nosuchvar"));
            }
            catch (System.InvalidOperationException) { }
            Assert.IsNull(exec.CallFunction("Boom"));
            Assert.IsNotNull(exec.LastError, "失败调用的错误应可观测");

            Assert.AreEqual(1, exec.CallFunction("Fine"));
            Assert.IsNull(exec.LastError, "成功调用应清除上次错误（修复前:错误跨调用驻留/被抹掉）");
        }
    }
}
