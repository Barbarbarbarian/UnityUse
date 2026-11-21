using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
    /// <summary>
    /// 2026-08 解释器修复的行为测试：拼接静默字面量 bug 改响亮失败 + 纯转发 wrapper 退场。
    /// 这几项都曾是 agent 踩过的坑（"x=" + Type.StaticProp 输出 "StaticMemberReference"、
    /// Time.realtimeSinceStartup 报 not found on TimeWrapper、Debug.LogFormat 不可达）。
    /// </summary>
    [TestFixture]
    public class ExecutorWrapperRetirementTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region 拼接求值：从静默字面量到响亮失败

        [Test]
        public void Concat_TypeReferenceInPlus_ThrowsWithGuidance()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "\"compiling=\" + UnityEditor.EditorUtility.isCompiling;"));
            Assert.That(ex!.Message, Does.Contain("as a value"), "应给'不能当值使用'的指引，不再静默拼接");
        }

        [Test]
        public void Concat_ValidStaticMember_StillWorks()
        {
            // 合法静态成员访问 + 拼接不受影响
            var result = _testHelper.ExecuteScript("var p = \"v=\" + Time.deltaTime; p;");
            Assert.That(result, Does.StartWith("v="));
        }

        #endregion

        #region 纯转发 wrapper 退场：全成员恢复

        [Test]
        public void TimeWrapperGone_RealtimeSinceStartup_Accessible()
        {
            var result = _testHelper.ExecuteScript("Time.realtimeSinceStartup;");
            Assert.That(result, Is.TypeOf<float>(), "wrapper 删除后此前不可达的成员应恢复");
        }

        [Test]
        public void TimeWrapperGone_CoreMembers_StillWork()
        {
            Assert.That(_testHelper.ExecuteScript("Time.deltaTime;"), Is.TypeOf<float>());
            Assert.That(_testHelper.ExecuteScript("Time.frameCount >= 0;"), Is.True);
            Assert.That(_testHelper.ExecuteScript("Time.timeScale;"), Is.TypeOf<float>());
        }

        [Test]
        public void VectorWrapperGone_Statics_StillWork()
        {
            Assert.That(_testHelper.ExecuteScript("Vector3.zero;"), Is.EqualTo(UnityEngine.Vector3.zero));
            Assert.That(_testHelper.ExecuteScript("Vector2.up;"), Is.EqualTo(UnityEngine.Vector2.up));
            Assert.That(_testHelper.ExecuteScript("Quaternion.identity;"), Is.EqualTo(UnityEngine.Quaternion.identity));
        }

        [Test]
        public void InputWrapperGone_Members_StillWork()
        {
            // 活体环境差异（2026-11-21 Runtime.Tests 首次活体执行暴露）：activeInputHandler=
            // Input System only 的宿主（UHB 实测）里 UnityEngine.Input 成员解析成功但调用
            // 抛 Player Settings 语义异常——成员可达性由异常本身证明（解析层通过、抛点在
            // 输入系统判定，wrapper 退场语义不变）；Input Manager/Both 宿主维持原断言
            try
            {
                Assert.That(_testHelper.ExecuteScript("Input.GetKeyDown(\"x\");"), Is.False);
                Assert.That(_testHelper.ExecuteScript("Input.GetMouseButton(0);"), Is.False);
            }
            catch (ScriptRuntimeException ex) when (ex.Message.Contains("Input System package"))
            {
                // IS-only 宿主：两条调用里第一条抛出即达成证明，后者不再可达
            }
        }

        [Test]
        public void PhysicsWrapperGone_VectorGravity_Accessible()
        {
            // 旧 wrapper 的 gravity 是 float（畸形）；退场后恢复 Unity 的 Vector3 语义
            var result = _testHelper.ExecuteScript("Physics.gravity.y;");
            Assert.That(result, Is.TypeOf<float>());
        }

        [Test]
        public void PrimitiveTypeRegistered_EnumParse_Works()
        {
            var result = _testHelper.ExecuteScript("GameObject.CreatePrimitive(PrimitiveType.Cube).name;");
            Assert.That(result, Is.EqualTo("Cube"));
        }

        #endregion

        #region Debug 双写迁移：wrapper 退场、output 不变

        [Test]
        public void DebugLog_StillWritesToOutput_AfterWrapperRemoval()
        {
            // 正式 Unity Test Runner 下 LogAssert 生效：脚本产生的 Unity 日志必须被 Expect，
            // 否则 Error 级别判测试失败（"Unhandled log message"）。自定义 AntlrTestRunner
            // 无 log scope，Expect 会抛 "No log scope is available"——防御性包裹，两边兼容。
            // Console 侧消息为原始参数（output 才带前缀）。
            try
            {
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Log, "zz_dual");
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, "zz_warn");
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, "zz_err");
            }
            catch (System.InvalidOperationException) { /* 无 log scope（自定义 runner）——不需要日志断言 */ }

            var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(
                "Debug.Log(\"zz_dual\"); Debug.LogWarning(\"zz_warn\"); Debug.LogError(\"zz_err\");");
            Assert.That(errors, Is.Empty);
            var result = new Executor().Execute(program!);
            Assert.That(result.success, Is.True, "script should succeed: " + result.error?.message);

            var output = result.result.output;
            Assert.That(output, Does.Contain("zz_dual"), "Log 双写进 output");
            Assert.That(output, Has.Some.Contains("[Warning] zz_warn"), "LogWarning 带前缀");
            Assert.That(output, Has.Some.Contains("[Error] zz_err"), "LogError 带前缀");
        }

        [Test]
        public void DebugLogFormat_AccessibleAfterWrapperRemoval()
        {
            // 最小重载 LogFormat(String, params Object[])：单散参经 params 打包可调用
            var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(
                "Debug.LogFormat(\"a{0}b\", 42);");
            Assert.That(errors, Is.Empty, "wrapper 退场后此前报 'not found on DebugWrapper' 的成员应可解析");
            var result = new Executor().Execute(program!);
            Assert.That(result.success, Is.True, "LogFormat 应执行成功: " + result.error?.message);
        }

        #endregion

        #region params 展开支持（[ParamArray]）

        [Test]
        public void Params_SingleArg_PacksIntoArray()
        {
            var result = _testHelper.ExecuteScript("string.Format(\"{0}\", 42);");
            Assert.That(result, Is.EqualTo("42"), "单散参应打包成 Object[]{42}");
        }

        [Test]
        public void Params_MultipleArgs_PackIntoArray()
        {
            var result = _testHelper.ExecuteScript("string.Format(\"{0}-{1}-{2}\", 1, \"x\", true);");
            Assert.That(result, Is.EqualTo("1-x-True"), "多散参应打包成 Object[]{1,\"x\",true}");
        }

        [Test]
        public void Params_ArrayPassthrough_NoDoublePacking()
        {
            // 直接传 object[] 应透传（不包成 object[][]）——规则 1 的防双重打包
            var result = _testHelper.ExecuteScript(
                "var arr = new object[] { 42 }; string.Format(\"{0}\", arr);");
            Assert.That(result, Is.EqualTo("42"), "数组实参应透传，不双重打包");
        }

        [Test]
        public void Params_NonParamsOverload_TakesPrecedence()
        {
            // Foo(string, object) 与 Foo(string, params object[]) 并存时，单散参选非 params 重载
            // （策略 2 可赋值命中先于打包尝试）——用 string.Concat 验证：其 (string, string) 精确匹配
            // 应优先于 params 打包，结果拼接两个字符串而非格式化
            var result = _testHelper.ExecuteScript("string.Concat(\"a\", \"b\");");
            Assert.That(result, Is.EqualTo("ab"), "非 params 精确重载应优先于 params 打包");
        }

        #endregion
    }
}
