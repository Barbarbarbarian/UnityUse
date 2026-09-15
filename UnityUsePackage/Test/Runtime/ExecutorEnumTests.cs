using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityEngine;

namespace UnityUse.Test
{
    /// <summary>
    /// 枚举参数传递测试。
    ///
    /// 背景 bug（agent 实战反馈）：UCMD 脚本里任何「以枚举作为方法参数」的 Unity API 调用都失败：
    ///   1. PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Complete, InteractionMode.AutomatedAction)
    ///      → "Object of type 'StaticMemberReference' cannot be converted to type 'PrefabUnpackMode'"
    ///      （静态成员 EnumType.Member 求值为 StaticMemberReference，参数绑定阶段未解析为枚举值）
    ///   2. (PrefabUnpackMode)0
    ///      → "Cannot cast 'Int32' to 'PrefabUnpackMode'"
    ///      （cast 路径 TryBuiltinConversion 不支持 int→enum）
    /// </summary>
    [TestFixture]
    public class ExecutorEnumTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        // 完整限定名，避免依赖 using（与 ExecutorCastTests 中 DummyMonoBehaviour 用法一致）
        private const string EnumName = "UnityUse.Test.Dummies.EnumDummy.DummyEnum";
        private const string ClassName = "UnityUse.Test.Dummies.EnumDummy";

        #region int -> enum 强转（case 2：确定性回归）

        [Test]
        public void Executor_Cast_IntToEnum_Zero()
        {
            var result = _testHelper.ExecuteScript($"({EnumName})0;");
            Assert.IsInstanceOf<Dummies.EnumDummy.DummyEnum>(result);
            Assert.AreEqual(Dummies.EnumDummy.DummyEnum.A, result);
        }

        [Test]
        public void Executor_Cast_IntToEnum_One()
        {
            var result = _testHelper.ExecuteScript($"({EnumName})1;");
            Assert.AreEqual(Dummies.EnumDummy.DummyEnum.B, result);
        }

        [Test]
        public void Executor_Cast_IntToEnum_Two()
        {
            var result = _testHelper.ExecuteScript($"({EnumName})2;");
            Assert.AreEqual(Dummies.EnumDummy.DummyEnum.C, result);
        }

        [Test]
        public void Executor_Cast_IntToEnum_FromVariable()
        {
            // (Enum)i 形式：枚举值由变量计算得来
            var result = _testHelper.ExecuteScript($"var i = 2; ({EnumName})i;");
            Assert.AreEqual(Dummies.EnumDummy.DummyEnum.C, result);
        }

        #endregion

        #region 枚举静态成员求值

        [Test]
        public void Executor_Enum_StaticMember_ResolvesToValue()
        {
            // EnumType.Member 应直接解析为枚举值（而非 StaticMemberReference 占位）
            var result = _testHelper.ExecuteScript($"{EnumName}.B;");
            Assert.AreEqual(Dummies.EnumDummy.DummyEnum.B, result);
        }

        [Test]
        public void Executor_Enum_WrongMemberName_ThrowsWithAvailableMembers()
        {
            // 拼错/不存在的枚举成员：立即报清晰错误并列出可用成员（A, B, C），
            // 而不是静默产出 StaticMemberReference 在方法绑定时报误导性转换错误。
            // 实战复盘：PrefabUnpackMode.Complete（实为 Completely）曾因此报出
            // "cannot be converted to type 'PrefabUnpackMode'" 的糊涂账。
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript($"{EnumName}.D;"));
            StringAssert.Contains("A, B, C", ex.Message);
        }

        #endregion

        #region 枚举作为方法参数（case 1：端到端）

        [Test]
        public void Executor_Enum_AsStaticMethodArg_StaticMember()
        {
            // 静态方法 + 枚举静态成员实参（复现 PrefabUtility.UnpackPrefabInstance 形态）
            var result = _testHelper.ExecuteScript($"{ClassName}.TakeStaticEnum({EnumName}.B);");
            Assert.AreEqual("static:B", result);
        }

        [Test]
        public void Executor_Enum_AsStaticMethodArg_CastInt()
        {
            // 静态方法 + int→enum 强转实参
            var result = _testHelper.ExecuteScript($"{ClassName}.TakeStaticEnum(({EnumName})1);");
            Assert.AreEqual("static:B", result);
        }

        [Test]
        public void Executor_Enum_AsStaticMethodArg_ObjectAndEnum()
        {
            // 多参数：普通参数 + 枚举参数（贴近 UnpackPrefabInstance(go, enum, enum)）
            var result = _testHelper.ExecuteScript($"{ClassName}.TakeObjectAndEnum(\"prefab\", {EnumName}.C);");
            Assert.AreEqual("obj:prefab,enum:C", result);
        }

        [Test]
        public void Executor_Enum_AsInstanceMethodArg()
        {
            // 实例方法 + 枚举静态成员实参——验证 InvokeMethod→ConvertValue 路径的 SMR 解析
            var result = _testHelper.ExecuteScript($"var inst = new {ClassName}(); inst.TakeEnum({EnumName}.C);");
            Assert.AreEqual("instance:C", result);
        }

        #region 十六进制字面量与枚举互转（2026-09 hex 批次）

        [Test]
        public void Executor_Cast_HexLiteral_ToEnum()
        {
            // int 档 hex → 枚举强转：与 (Enum)1 等价，仅字面量形式不同
            var result = _testHelper.ExecuteScript($"({EnumName})0x1;");
            Assert.AreEqual(Dummies.EnumDummy.DummyEnum.B, result);
        }

        [Test]
        public void Executor_Cast_LongHexLiteral_ToEnum()
        {
            // long 档 hex（超 int）→ int 底层枚举：Enum.ToObject(long) 保位，不做范围校验（C# 同样允许越界枚举值）
            var result = _testHelper.ExecuteScript(
                $"var big = 0xdeadBEEF; return ({EnumName})big;");
            var e = (Dummies.EnumDummy.DummyEnum)result;
            Assert.AreEqual(unchecked((int)0xdeadBEEF), (int)e);
        }

        [Test]
        public void Executor_Cast_HexLiteral_ToLongBackedEnum()
        {
            // long 底层枚举 + 超出 int 的 hex 字面量（0x100000001 是 long 档）
            var result = _testHelper.ExecuteScript("return (UnityUse.Test.Dummies.EnumDummy.DummyLongEnum)0x100000001;");
            Assert.AreEqual(Dummies.EnumDummy.DummyLongEnum.L, result);
        }

        [Test]
        public void Executor_Cast_Enum_ToInt_CompareWithHex()
        {
            // 枚举 → 数值强转后与 hex 字面量比较
            var result = _testHelper.ExecuteScript($"var v = (int){EnumName}.B; return v == 0x1;");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Executor_Enum_Equals_HexLiteral()
        {
            // 枚举与 hex 字面量直接 ==：走数值提升路径（§16.4）
            var result = _testHelper.ExecuteScript($"return {EnumName}.B == 0x1;");
            Assert.AreEqual(true, result);
            var resultFalse = _testHelper.ExecuteScript($"return {EnumName}.B == 0x2;");
            Assert.AreEqual(false, resultFalse);
        }

        [Test]
        public void Executor_HexLiteral_AsEnumMethodArg()
        {
            // hex → 枚举形参（binder 的 ConvertValue 枚举分支：int → Enum.ToObject）
            var result = _testHelper.ExecuteScript($"{ClassName}.TakeStaticEnum(({EnumName})0x2);");
            Assert.AreEqual("static:C", result);
        }

        [Test]
        public void Executor_LongHexLiteral_AsLongBackedEnumArg()
        {
            // long 档 hex 直达 long 底层枚举形参（ConvertValue → Convert.ChangeType(underlying=Int64)）
            var result = _testHelper.ExecuteScript(
                $"{ClassName}.TakeLongEnum((UnityUse.Test.Dummies.EnumDummy.DummyLongEnum)0x100000001);");
            Assert.AreEqual("longenum:L", result);
        }

        #endregion

        #endregion

        #region Unity 内建枚举（复现 PrefabUnpackMode.Complete 失败的根因）

        [Test]
        public void Executor_Enum_UnityBuiltinEnum_MemberResolvesToValue()
        {
            // 验证 Unity 内建枚举（UnityEngine.Space）短名成员求值为枚举值，而非 StaticMemberReference 占位。
            // 这是 PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Complete, ...) 失败的同类根因：
            // UnityEditor 程序集枚举的 GetField 在 Unity 反射下不命中 → 求值产出 SMR。
            // 修法：枚举类型统一走 Enum.Parse（member access 与 TryResolveStaticMemberValue 两处）。
            //
            // 注意：不能用 PrimitiveType.Cube 做「纯枚举成员」用例——PrimitiveType 是注册的内置变量
            // PrimitiveTypeWrapper，其 .Cube 故意返回 (int)PrimitiveType.Cube 给 CreatePrimitive 用。
            // PrefabUnpackMode（UnityEditor）无法在本 Runtime 测试程序集里引用，故用 UnityEngine.Space 代表。
            var result = _testHelper.ExecuteScript("Space.World;");
            Assert.AreEqual(Space.World, result);
        }

        [Test]
        public void Executor_Enum_UnityBuiltinEnum_AsStaticMethodArg()
        {
            // Unity 内建枚举 + 静态方法参数，端到端复现用户场景。
            // 注意 PrimitiveType 此处是内置包装器 PrimitiveTypeWrapper.Cube（返回 int），
            // CreatePrimitive 的特殊处理器接收 int 并 ConvertToPrimitiveType——仍验证了「枚举风格成员作为
            // 静态方法实参」的端到端链路。PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Complete,
            // InteractionMode.AutomatedAction) 由 Enum.Parse 修复，需在 Editor 手动验收。
            var result = _testHelper.ExecuteScript("GameObject.CreatePrimitive(PrimitiveType.Cube);");
            Assert.IsInstanceOf<GameObject>(result);
        }

        #endregion

        #region P2 旁证：泛型短名实参

        [Test]
        public void Executor_GenericWithTypeArg_ShortNameResolvesViaUsing()
        {
            // 泛型实参用短名（List<MethodOverloadDummy>）+ using，应解析成功
            // （TypeResolution.cs 已把 usings 传给泛型类型实参）。MethodOverloadDummy 是顶层类型，
            // 与用户场景 List<EditorBuildSettingsScene> + using UnityEditor 同构。
            var result = _testHelper.ExecuteScript(
                "using System.Collections.Generic;\n" +
                "using UnityUse.Test.Dummies;\n" +
                "var l = new List<MethodOverloadDummy>();\n" +
                "l.Add(new MethodOverloadDummy());\n" +
                "l.Count;");
            Assert.AreEqual(1, result);
        }

        // 注：字符字面量（含 '\\\\'）只在 ANTLR 前端支持，legacy Lexer.cs 无 char 扫描分支——
        // 这是有意保留的 legacy/ANTLR 发散，应记录到 corpus/relaxed/ + RELAXATIONS.md（另开任务），
        // 不在此用 TestHelper 的 legacy/ANTLR 差分断言强制。

        #endregion
    }
}
