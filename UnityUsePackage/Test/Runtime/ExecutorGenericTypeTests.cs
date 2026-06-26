using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Runtime
{
    /// <summary>
    /// 泛型语法测试（Bug 1 + Bug 2 回归保护）。
    ///
    /// Bug 1: 泛型类&lt;T&gt;.静态成员 解析与求值（如 Comparer&lt;string&gt;.Default）
    /// Bug 2: using 短名作泛型实参（如 using System.Collections.Generic; 后用 EqualityComparer&lt;string&gt;）
    /// </summary>
    [TestFixture]
    public class ExecutorGenericTypeTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Bug 1: 泛型类<T>.静态成员

        [Test]
        public void GenericType_StaticMember_FullyQualified()
        {
            // 全限定名 + 泛型 + 静态属性访问
            var result = _testHelper.ExecuteScript(
                "System.Collections.Generic.Comparer<string>.Default;"
            );
            Assert.IsNotNull(result, "Should return the static property value, not null");
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "Should return the actual value, not an unresolved StaticMemberReference");
            Assert.IsInstanceOf<System.Collections.Generic.Comparer<string>>(result);
        }

        [Test]
        public void GenericType_StaticMember_DottedBaseName()
        {
            // 带命名空间的泛型类型 + 静态成员（核心场景：NS.NS.Type<T>.Member）
            var result = _testHelper.ExecuteScript(
                "System.Collections.Generic.EqualityComparer<int>.Default;"
            );
            Assert.IsNotNull(result);
            Assert.IsNotInstanceOf<StaticMemberReference>(result);
            Assert.IsInstanceOf<System.Collections.Generic.EqualityComparer<int>>(result);
        }

        [Test]
        public void GenericType_StaticMember_WithUsing()
        {
            // using 短名 + 泛型类型 + 静态成员
            var result = _testHelper.ExecuteScript(
                "using System.Collections.Generic;\n" +
                "EqualityComparer<string>.Default;"
            );
            Assert.IsNotNull(result);
            Assert.IsNotInstanceOf<StaticMemberReference>(result);
            Assert.IsInstanceOf<System.Collections.Generic.EqualityComparer<string>>(result);
        }

        [Test]
        public void GenericType_StaticMember_ShortName()
        {
            // 裸短名 + 泛型 + 静态成员（TypeArgument 在 IdentifierExpression 上）
            // 使用默认导入的 System 命名空间下的类型
            var result = _testHelper.ExecuteScript(
                "System.Collections.Generic.Comparer<string>.Default;"
            );
            Assert.IsNotNull(result);
            Assert.IsNotInstanceOf<StaticMemberReference>(result);
        }

        #endregion

        #region Bug 2: using 短名作泛型实参（泛型方法调用）

        [Test]
        public void GenericMethod_ShortNameArg_WithUsing()
        {
            // using 导入后，泛型方法实参用短名。
            // Array.Empty<T>() 是泛型静态方法，T 用 using 短名
            var result = _testHelper.ExecuteScript(
                "using System;\n" +
                "System.Array.Empty<string>();"
            );
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<string[]>(result);
        }

        [Test]
        public void GenericMethod_FullyQualifiedArg_NoUsing()
        {
            // 不加 using，用全限定名作泛型实参（回归保护，原本就能工作）
            var result = _testHelper.ExecuteScript(
                "System.Array.Empty<UnityEngine.Vector3>();"
            );
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Vector3[]>(result);
        }

        #endregion

        #region 回归保护：现有泛型语法不受影响

        [Test]
        public void GenericType_NewListInt_StillWorks()
        {
            var result = _testHelper.ExecuteScript("new System.Collections.Generic.List<int>();");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<System.Collections.Generic.List<int>>(result);
        }

        [Test]
        public void GenericType_NewDictionary_StillWorks()
        {
            var result = _testHelper.ExecuteScript(
                "new System.Collections.Generic.Dictionary<string, int>();"
            );
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<System.Collections.Generic.Dictionary<string, int>>(result);
        }

        [Test]
        public void GenericMethod_GetComponent_StillWorks()
        {
            // GetComponent<Rigidbody>() 是最常用的泛型方法调用
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"Test\");\n" +
                "var rb = go.AddComponent<Rigidbody>();\n" +
                "rb;"
            );
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void GenericType_InstanceMemberAccess_StillWorks()
        {
            // 实例成员访问（非静态）：new List<int>().Count
            var result = _testHelper.ExecuteScript(
                "new System.Collections.Generic.List<int>().Count;"
            );
            Assert.AreEqual(0, result);
        }

        #endregion

        #region 真实复现：Bug 1/2 的精确触发条件（自定义类型，非核心白名单）

        // 上面的测试用 Comparer/EqualityComparer/Array.Empty 等 .NET 内置类型，
        // 它们在 CoreTypeNames 白名单内，本来就能解析——可能“碰巧全绿”而 bug 仍在。
        // 这一组改用 GenericDummy（项目内自定义类型，必须靠 using 解析），
        // 与实测失败场景（NumericData）同构，是 bug 是否真正修复的试金石。

        [Test]
        public void Bug1_CustomGenericType_StaticProperty_FullyQualified()
        {
            // 泛型类<T>.静态属性（非字段）——Bug 1 求值层核心：静态属性必须被求值
            var result = _testHelper.ExecuteScript(
                "UnityUse.Test.Dummies.GenericDummy.Container<string>.ItemCount;"
            );
            Assert.IsNotNull(result, "静态属性应返回值，不是 null");
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "静态属性 ItemCount 应被求值为真实值，不应返回未解析的 StaticMemberReference");
            Assert.AreEqual(0, result);
        }

        [Test]
        public void Bug1_CustomGenericType_StaticField_FullyQualified()
        {
            // 泛型类<T>.静态字段（const）——回归保护
            var result = _testHelper.ExecuteScript(
                "UnityUse.Test.Dummies.GenericDummy.Container<string>.FixedNumber;"
            );
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "静态字段 FixedNumber 应被求值为真实值");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void Bug1_CustomGenericType_StaticProperty_WithUsing()
        {
            // using 短名 + 泛型类型 + 静态属性
            // 此场景：TypeArgument 是 using 引入的短名 Container<string>，
            // 求值时泛型类型必须正确构造为封闭泛型
            var result = _testHelper.ExecuteScript(
                "using UnityUse.Test.Dummies;\n" +
                "GenericDummy.Container<string>.ItemCount;"
            );
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "using 短名的泛型类型静态属性应被求值");
            Assert.AreEqual(0, result);
        }

        [Test]
        public void Bug1_CustomGenericType_InstanceMember()
        {
            // 泛型类<T> 的实例成员访问（new + 实例属性）
            var result = _testHelper.ExecuteScript(
                "using UnityUse.Test.Dummies;\n" +
                "var c = new GenericDummy.Container<string>();\n" +
                "c.Label;"
            );
            Assert.AreEqual("default", result);
        }

        [Test]
        public void Bug2_CustomGenericMethod_ShortNameArg_WithUsing()
        {
            // using 导入后，自定义泛型方法用短名作泛型实参——Bug 2 核心场景
            // 与 NumericData 完全同构：CustomType 不在白名单，必须靠 using 解析
            var result = _testHelper.ExecuteScript(
                "using UnityUse.Test.Dummies;\n" +
                "GenericDummy.MakeList<string>();"
            );
            Assert.IsNotNull(result, "泛型方法应返回结果，不是抛 ContainsGenericParameters");
            Assert.IsInstanceOf<System.Collections.Generic.List<string>>(result);
        }

        [Test]
        public void Bug2_CustomGenericMethod_ShortNameArg_WithUsing_NonCoreType()
        {
            // 更严格：泛型实参本身也是 using 引入的自定义类型（非 string/int 核心类型）
            // 这是 NumericData 场景的精确复现：TryGetTable<NumericData>()
            var result = _testHelper.ExecuteScript(
                "using UnityUse.Test.Dummies;\n" +
                "GenericDummy.SingletonArray<GenericDummy>(new GenericDummy());"
            );
            Assert.IsNotNull(result, "实参为自定义短名时，泛型方法应正常调用");
            Assert.IsInstanceOf<UnityUse.Test.Dummies.GenericDummy[]>(result);
        }

        [Test]
        public void Bug2_CustomGenericMethod_FullyQualifiedArg_NoUsing()
        {
            // 回归保护：全限定名作泛型实参（原本就该工作）
            var result = _testHelper.ExecuteScript(
                "UnityUse.Test.Dummies.GenericDummy.MakeList<UnityEngine.Vector3>();"
            );
            Assert.IsInstanceOf<System.Collections.Generic.List<UnityEngine.Vector3>>(result);
        }

        [Test]
        public void Bug1_CustomGenericType_StaticProperty_ReturningGenericTypeDependentOnT_FullyQualified()
        {
            // ★ 精确复现 bug 1 的核心场景 ★
            // 泛型类<T>.静态属性，且属性返回类型依赖 T（List<T>）——与 DBTableBase<NumericData>.Table 同构。
            // 注意：Comparer<string>.Default 虽结构相似但属 mscorlib 内置类型，反射路径有特例，
            // 可能"碰巧能过"。只有这种"成员类型依赖 T 的自定义泛型静态属性"才能真正逼出 bug。
            // 此测试在 bug 修复前会失败（返回 StaticMemberReference 而非真实 List）。
            var result = _testHelper.ExecuteScript(
                "UnityUse.Test.Dummies.GenericDummy.Container<string>.Items;"
            );
            Assert.IsNotNull(result, "返回类型依赖 T 的静态属性应被求值为真实值");
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "Container<string>.Items 应返回 List<string> 实例，而非未求值的 StaticMemberReference。" +
                "这正是 DBTableBase<NumericData>.Table 失败的同构场景。");
            Assert.IsInstanceOf<System.Collections.Generic.List<string>>(result);
        }

        [Test]
        public void Bug1_CustomGenericType_StaticProperty_ReturningGenericTypeDependentOnT_WithUsing()
        {
            // 同上，但用 using 短名（与运行时实际用法一致）
            var result = _testHelper.ExecuteScript(
                "using UnityUse.Test.Dummies;\n" +
                "GenericDummy.Container<int>.Items;"
            );
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "using 短名 + 返回类型依赖 T 的静态属性应被求值");
            Assert.IsInstanceOf<System.Collections.Generic.List<int>>(result);
        }

        [Test]
        public void Bug1_RecursiveBoundGenericType_StaticProperty_FullyQualified()
        {
            // 带"自引用递归约束"(where T : Self<T>)的泛型类的静态属性——
            // 与 DBTableBase<T> where T : DBTableBase<T> 完全同构。
            // 注意：T 必须满足约束，用 ConcreteBound（继承自 RecursiveBound<ConcreteBound>）
            var result = _testHelper.ExecuteScript(
                "UnityUse.Test.Dummies.GenericDummy.RecursiveBound<UnityUse.Test.Dummies.GenericDummy.ConcreteBound>.Entries;"
            );
            Assert.IsNotNull(result, "自引用约束泛型类的静态属性应被求值");
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "RecursiveBound<ConcreteBound>.Entries 应返回 List<ConcreteBound>，而非 StaticMemberReference");
        }

        [Test]
        public void Bug1_RecursiveBoundGenericType_StaticProperty_WithUsing()
        {
            // 同上，用 using 短名
            var result = _testHelper.ExecuteScript(
                "using UnityUse.Test.Dummies;\n" +
                "GenericDummy.RecursiveBound<GenericDummy.ConcreteBound>.Entries;"
            );
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "using 短名 + 自引用约束泛型类的静态属性应被求值");
        }

        [Test]
        public void Bug1_AbstractGenericType_StaticProperty_FullyQualified()
        {
            // abstract 泛型类（如 DBTableBase<T>）的静态属性
            // 这是 Bug 1 求值层的最终形态：abstract + 自引用约束 + 属性返回类型依赖 T
            var result = _testHelper.ExecuteScript(
                "UnityUse.Test.Dummies.GenericDummy.AbstractBound<UnityUse.Test.Dummies.GenericDummy.ConcreteAbstract>.Items;"
            );
            Assert.IsNotNull(result, "abstract 泛型类的静态属性应被求值");
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "AbstractBound<ConcreteAbstract>.Items 应返回 List<ConcreteAbstract>，而非 StaticMemberReference。" +
                "这是 DBTableBase<NumericData>.Table 的精确同构场景。");
        }

        [Test]
        public void Bug1_AbstractGenericType_StaticProperty_WithUsing()
        {
            // 同上，用 using 短名
            var result = _testHelper.ExecuteScript(
                "using UnityUse.Test.Dummies;\n" +
                "GenericDummy.AbstractBound<GenericDummy.ConcreteAbstract>.Items;"
            );
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "using 短名 + abstract 泛型类的静态属性应被求值");
        }

        [Test]
        public void Bug1_AbstractGenericType_NonTypeDependentStaticProperty_FullyQualified()
        {
            // 回归：abstract 泛型类的非依赖 T 的静态属性（ItemCount）
            var result = _testHelper.ExecuteScript(
                "UnityUse.Test.Dummies.GenericDummy.AbstractBound<UnityUse.Test.Dummies.GenericDummy.ConcreteAbstract>.ItemCount;"
            );
            Assert.IsNotInstanceOf<StaticMemberReference>(result);
            Assert.AreEqual(0, result);
        }

        [Test]
        public void Bug1_ShadowedGenericType_StaticProperty_FullyQualified_MultiDot()
        {
            // ★★★ 真实场景的终极同构 ★★★
            // 泛型类与非泛型基类同名 + 多段限定名 + abstract 自引用约束 + 静态属性返回 List<T>
            // 与 Sqlite.Base.DBTableBase<NumericData>.Table 完全同构。
            // 关键差异：DBTableBase 有同名非泛型基类，ResolveType("DBTableBase") 优先命中基类。
            // AbstractBound 测试可能假绿（无同名基类冲突），此测试才能逼出根因。
            var result = _testHelper.ExecuteScript(
                "UnityUse.Test.Dummies.GenericDummy.ShadowedBound<UnityUse.Test.Dummies.GenericDummy.ConcreteShadowed>.Items;"
            );
            Assert.IsNotNull(result, "同名非泛型基类存在的泛型类，其静态属性应被求值");
            Assert.IsNotInstanceOf<StaticMemberReference>(result,
                "ShadowedBound<ConcreteShadowed>.Items 应返回 List<ConcreteShadowed>，而非 StaticMemberReference。" +
                "这是 Sqlite.Base.DBTableBase<NumericData>.Table 的终极同构场景：" +
                "DBTableBase 存在同名非泛型基类，ResolveType 若只按名字匹配会命中基类。");
            Assert.IsInstanceOf<System.Collections.Generic.List<UnityUse.Test.Dummies.GenericDummy.ConcreteShadowed>>(result);
        }

        [Test]
        public void Bug1_ShadowedGenericType_StaticProperty_WithUsing()
        {
            // 同上，用 using 短名
            var result = _testHelper.ExecuteScript(
                "using UnityUse.Test.Dummies;\n" +
                "GenericDummy.ShadowedBound<GenericDummy.ConcreteShadowed>.Items;"
            );
            Assert.IsNotNull(result);
            Assert.IsNotInstanceOf<StaticMemberReference>(result);
            Assert.IsInstanceOf<System.Collections.Generic.List<UnityUse.Test.Dummies.GenericDummy.ConcreteShadowed>>(result);
        }

        #endregion
    }
}
