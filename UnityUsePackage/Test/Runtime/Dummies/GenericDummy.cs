using System.Collections.Generic;

namespace UnityUse.Test.Dummies
{
    /// <summary>
    /// 供泛型语法测试使用的自定义类型。
    /// 关键：这些类型不在 UCMD 的 CoreTypeNames 白名单内，
    /// 必须通过 using 或完全限定名才能解析——与项目内真实类型（如 NumericData）同构，
    /// 用于复现 Bug 1（泛型类&lt;T&gt;.静态成员）和 Bug 2（using 短名作泛型实参）。
    /// </summary>
    public class GenericDummy
    {
        /// <summary>
        /// 泛型类，带静态属性——模拟 DBTableBase&lt;T&gt;.Table。
        /// 静态属性（非字段），是 Bug 1 求值层的关键测试点。
        /// </summary>
        public class Container<T>
        {
            private static readonly List<T> _items = new List<T>();

            /// <summary>静态属性（非字段）：Bug 1 求值层若只试字段不试属性会失败。</summary>
            public static int ItemCount => _items.Count;

            /// <summary>
            /// 静态属性，返回类型依赖类类型参数 T——精确复刻 DBTableBase&lt;T&gt;.Table 的结构。
            /// 这是 bug 1 的真实触发条件：内置类型(Comparer.Default)碰巧能过，
            /// 但这种"成员类型依赖 T 的自定义泛型静态属性"才会逼出反射求值的缺陷。
            /// </summary>
            public static List<T> Items => _items;

            /// <summary>静态字段：回归保护用。</summary>
            public const int FixedNumber = 42;

            /// <summary>实例属性：用于验证实例成员访问不受影响。</summary>
            public string Label { get; set; } = "default";
        }

        /// <summary>
        /// 带"自引用递归约束"的泛型类——精确复刻 DBTableBase&lt;T&gt; where T : DBTableBase&lt;T&gt; 的结构。
        /// 实测确认：普通泛型类 Container&lt;T&gt; 的静态属性能正常求值，
        /// 但 DBTableBase&lt;T&gt;(带自引用约束)的静态属性 Table 求值失败(返回 StaticMemberReference)。
        /// 两者唯一结构差异就是这个约束。此类用于精确复现该 bug。
        /// </summary>
        public class RecursiveBound<T> where T : RecursiveBound<T>, new()
        {
            private static readonly List<T> _entries = new List<T>();

            /// <summary>
            /// 静态属性，返回类型依赖 T——与 DBTableBase&lt;T&gt;.Table 完全同构。
            /// 在自引用约束的泛型类上，这是 bug 的真正触发条件。
            /// </summary>
            public static List<T> Entries => _entries;

            /// <summary>非依赖 T 的静态属性，对照用。</summary>
            public static int EntryCount => _entries.Count;
        }

        /// <summary>
        /// 满足 RecursiveBound&lt;T&gt; 约束的具体类型（where T : RecursiveBound&lt;T&gt;）。
        /// 模拟 NumericData : DBTableBase&lt;NumericData&gt; 的继承关系。
        /// </summary>
        public class ConcreteBound : RecursiveBound<ConcreteBound>
        {
        }

        /// <summary>
        /// abstract 泛型类——精确复刻 DBTableBase&lt;T&gt; 的结构（同时含 abstract + 自引用约束）。
        /// 这是 Bug 1 求值层最终根因的触发条件：abstract 类的静态属性反射与普通类不同。
        /// </summary>
        public abstract class AbstractBound<T> where T : AbstractBound<T>, new()
        {
            private static readonly List<T> _items = new List<T>();

            /// <summary>
            /// 静态属性，返回类型依赖 T——与 DBTableBase&lt;T&gt;.Table 完全同构。
            /// </summary>
            public static List<T> Items => _items;

            /// <summary>非依赖 T 的静态属性，对照用。</summary>
            public static int ItemCount => _items.Count;
        }

        /// <summary>
        /// 满足 AbstractBound&lt;T&gt; 约束的具体类型。
        /// </summary>
        public class ConcreteAbstract : AbstractBound<ConcreteAbstract>
        {
        }

        /// <summary>
        /// 非泛型基类（与泛型类同名，精确复刻 DBTableBase + DBTableBase&lt;T&gt; 的结构）。
        /// 这是真实场景的关键点：Sqlite.Base.DBTableBase 有同名非泛型基类，
        /// 当 QualifiedTypeResolver 解析 "DBTableBase&lt;NumericData&gt;" 时，
        /// 若只按名字匹配会优先命中非泛型基类，导致找不到 Table 静态属性。
        /// </summary>
        public abstract class ShadowedBound
        {
            /// <summary>非泛型基类的静态属性（命名空间冲突测试用）。</summary>
            public static string BaseMarker => "base";
        }

        /// <summary>
        /// 泛型类，与非泛型基类同名——精确复刻 DBTableBase&lt;T&gt; : DBTableBase。
        /// 关键：ResolveType("ShadowedBound") 会命中非泛型基类，
        /// 只有正确处理泛型参数时才能构造 ShadowedBound&lt;T&gt; 并访问其静态属性。
        /// </summary>
        public abstract class ShadowedBound<T> : ShadowedBound where T : ShadowedBound<T>, new()
        {
            private static readonly List<T> _items = new List<T>();

            /// <summary>静态属性，返回类型依赖 T——与 DBTableBase&lt;T&gt;.Table 同构。</summary>
            public static List<T> Items => _items;

            public static int ItemCount => _items.Count;
        }

        /// <summary>满足 ShadowedBound&lt;T&gt; 约束的具体类型。</summary>
        public class ConcreteShadowed : ShadowedBound<ConcreteShadowed>
        {
        }

        /// <summary>
        /// 泛型静态方法——模拟 DBTableBase.TryGetTable&lt;T&gt;()。
        /// Bug 2：using 短名作泛型实参时，若 ResolveType 不带 usings 会失败。
        /// </summary>
        public static List<T> MakeList<T>()
        {
            return new List<T>();
        }

        /// <summary>
        /// 泛型静态方法 + 参数：进一步验证泛型实参解析。
        /// </summary>
        public static T[] SingletonArray<T>(T value)
        {
            return new T[] { value };
        }
    }
}
