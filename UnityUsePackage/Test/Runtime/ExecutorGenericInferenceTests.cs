using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// 泛型方法推断与报错指引测试（D18，2026-10-14）：
    /// 1) 无显式 &lt;T&gt; 的泛型调用经有限推断执行——形参恰为 T 本身（Echo&lt;T&gt;(T)）与
    ///    IEnumerable&lt;T&gt;（string.Join）两类形态；
    /// 2) 2026-10-14 前的接线缺陷：BuildProvisionalCandidates 的推断候选从未进入三层
    ///    匹配（无 typeArgument 时用的是 rawCandidates）——本文件同时锁住该接线；
    /// 3) 推断不出时（无参泛型 Make&lt;T&gt;()）报错必须指路"显式类型实参"。
    /// </summary>
    [TestFixture]
    public class ExecutorGenericInferenceTests {
        private readonly TestHelper _testHelper = new TestHelper();

        [Test]
        public void Executor_Generic_PlainTypeArg_InferredFromArgument()
        {
            var result = _testHelper.ExecuteScript(@"
return UnityUse.Test.UcmdGenericProbe.Echo(42);
");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void Executor_Generic_StringJoin_IntArray_NotPackedByParams()
        {
            // join(string, IEnumerable<T>) 需推断 T=int：不推断会被 params object[]
            // 抢先打包成单元素 ToString（静默错误），或因开放式泛形参匹配失败
            var result = _testHelper.ExecuteScript(@"
return string.Join("","", new[] { 1, 2, 3 });
");
            Assert.AreEqual("1,2,3", result);
        }

        [Test]
        public void Executor_Generic_NotInferable_ErrorMentionsExplicitTypeArguments()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
return UnityUse.Test.UcmdGenericProbe.Make();
"));
            Assert.IsNotNull(ex);
            StringAssert.Contains("generic method", ex!.Message);
            StringAssert.Contains("Make<", ex.Message); // 指出显式正字法
        }
    }

    /// <summary>泛型推断测试靶（测试程序集内、全名可解析）。</summary>
    public static class UcmdGenericProbe {
        public static T Echo<T>(T value) => value;
        public static System.Collections.Generic.List<T> Make<T>() => new System.Collections.Generic.List<T>();
    }
}
