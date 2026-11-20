#if UNITY_EDITOR
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;
using UnityEngine.TestTools;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-18（run3g S2）：TextMesh 的 RequireComponent 自动带上 MeshRenderer 后，
    /// 显式 AddComponent("MeshRenderer") 曾被 Unity 拒绝（返 null），走进
    /// "returned null" 报错且 Likely causes 指向依赖/抽象——误导排查方向。
    /// 现在该场景可见跳过：返回已有实例 + ADDCOMPONENT_DUPLICATE_SKIPPED llm_hint
    /// （不报错也不静默）。判据分两层（2026-11-19 实测：MeshRenderer 等原生组件
    /// 的禁重复规则只在 native 元数据，托管层无 DisallowMultipleComponent——所以
    /// 有托管 attribute 走预检干净跳过，原生类型靠 Unity 拒绝后的恢复路径）。
    /// 反向锁定：允许多实例的类型（AudioSource）不受跳过影响——过度跳过会把合法
    /// 的第二个实例变成僵尸引用，比原缺陷更糟。
    /// </summary>
    [TestFixture]
    public class AddComponentDuplicateSkipTests
    {
        private readonly TestHelper _testHelper = new();

        // 托管 DisallowMultipleComponent 测试件：走预检干净跳过路径，不触发 Unity 原生日志
        [DisallowMultipleComponent]
        public class Nu18SingleTestComponent : MonoBehaviour { }

        // NU-41（2026-11-20，UHB 真实 TestRunner 事故）：Unity 的 "Can't add component"
        // 原生错误是否落地依模式而变——edit-mode 拒绝并记错误日志，play-mode 静默返回
        // 既有实例（产品侧已用 attempt 后同 id 判定统一两种形态）。LogAssert.Expect
        // 依赖该日志 = 模式耦合，期望落空即失败。改为行为断言 + 短路日志管制：
        // edit-mode 下触发的原生错误不再是"意外错误"，play-mode 下没有日志也无期望悬空。
        // AntlrTestRunner（反射直跑）没有日志作用域时属性不可写，吞掉
        private static void TolerateNativeDuplicateLog()
        {
            try
            {
                LogAssert.ignoreFailingMessages = true;
            }
            catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope"))
            {
            }
        }

        [TearDown]
        public void RestoreLogPolicing()
        {
            try
            {
                LogAssert.ignoreFailingMessages = false;
            }
            catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope"))
            {
            }
        }

        [Test]
        public void RequireComponent_AutoAddedComponent_ExplicitReAdd_ReturnsExistingInstance()
        {
            TolerateNativeDuplicateLog();
            var sameInstance = _testHelper.ExecuteScript(
                "var go = new GameObject(\"nu18a\");\n" +
                "var tm = go.AddComponent(\"TextMesh\");\n" +
                "var mrExisting = go.GetComponent(\"MeshRenderer\");\n" +
                "var mrAgain = go.AddComponent(\"MeshRenderer\");\n" +
                "var same = mrExisting != null && mrAgain != null && mrAgain.GetInstanceID() == mrExisting.GetInstanceID();\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return same;");
            Assert.AreEqual(true, sameInstance, "重复 AddComponent 必须返回已有实例（同一 instance id）");
        }

        [Test]
        public void NativeType_SameTypeTwice_SecondCallRecoversWithHint()
        {
            // 不经 RequireComponent 的直白重复：跳过依据是"类型禁重复且已存在"，
            // 不是"谁自动加的"——两种来源行为必须一致。MeshRenderer 无托管
            // attribute：edit-mode 走 Unity 拒绝（返 null）后的恢复路径，
            // play-mode 走同 id 判定路径——两形态都必须返回既有实例 + hint
            TolerateNativeDuplicateLog();
            var (program, parseErrors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(
                "var go = new GameObject(\"nu18b\");\n" +
                "var r1 = go.AddComponent(\"MeshRenderer\");\n" +
                "var r2 = go.AddComponent(\"MeshRenderer\");\n" +
                // 比较必须在 DestroyImmediate 之前求值——销毁后 r1/r2 都是 fake-null
                "var same = r2 != null && r2.GetInstanceID() == r1.GetInstanceID();\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return same;");
            Assert.AreEqual(0, parseErrors.Count,
                parseErrors.Count > 0 ? $"parse error: {parseErrors[0]}" : "parse failed");
            var executor = new Executor();
            var result = executor.Execute(program!);
            Assert.IsTrue(result.success, result.error?.message);
            var returned = result.result?.return_value;
            Assert.IsTrue(returned is bool b && b, "恢复路径必须返回已有实例而非 null");
            var codes = executor.LastContext?.RuntimeHints.Select(h => h.code).ToList()
                         ?? new System.Collections.Generic.List<string>();
            CollectionAssert.Contains(codes, "ADDCOMPONENT_DUPLICATE_SKIPPED",
                "可见跳过必须留痕——静默跳过会把'已配置过的组件被复用'藏起来");
        }

        [Test]
        public void MultiInstanceType_SecondAdd_StillAddsSecondInstance()
        {
            var count = _testHelper.ExecuteScript(
                "var go = new GameObject(\"nu18c\");\n" +
                "var a1 = go.AddComponent(\"AudioSource\");\n" +
                "var a2 = go.AddComponent(\"AudioSource\");\n" +
                "var n = go.GetComponents(\"AudioSource\").Length;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return n;");
            Assert.AreEqual(2, count, "无 DisallowMultipleComponent 的类型必须照常添加第二个实例");
        }

        [Test]
        public void ManagedAttribute_SameTypeTwice_CleanSkipWithoutNativeLog()
        {
            // 托管 attribute 在场：预检干净跳过，不调 Unity、不落原生 Can't add 日志
            // （interactive runner 对意外 LogError 直接判负，本测试即无原生日志的活证）
            var sameInstance = _testHelper.ExecuteScript(
                "var go = new GameObject(\"nu18d\");\n" +
                "var c1 = go.AddComponent(\"Nu18SingleTestComponent\");\n" +
                "var c2 = go.AddComponent(\"Nu18SingleTestComponent\");\n" +
                "var same = c1 != null && c2 != null && c2.GetInstanceID() == c1.GetInstanceID();\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return same;");
            Assert.AreEqual(true, sameInstance, "托管 attribute 路径必须干净跳过并返回已有实例");
        }
    }
}
#endif
