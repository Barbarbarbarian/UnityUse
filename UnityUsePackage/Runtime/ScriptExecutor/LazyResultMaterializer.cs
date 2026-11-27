#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>引用相等比较：登记表与遍历的已访问集都按对象身份。</summary>
    internal sealed class RefEqualityComparer : IEqualityComparer<object>
    {
        public static readonly RefEqualityComparer Instance = new RefEqualityComparer();

        bool IEqualityComparer<object>.Equals(object? x, object? y) => ReferenceEquals(x, y);
        int IEqualityComparer<object>.GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }

    /// <summary>
    /// 返回边界上的惰性序列实体化（NU-100）。
    /// <para>
    /// `return xs.Select(f)` 的值是一个建在脚本 lambda 上的惰性迭代器。此前它原样进入响应，
    /// 序列化时枚举它 → 闩锁（脚本已结束）抛错 → 整个响应塌成兜底信封，而脚本其实成功了。
    /// JSON 序列化器的自然语义是"读到结果时才枚举"，所以这里在脚本收尾、闩锁关闭之前，把从
    /// return_value 可达的、登记过的惰性序列枚举成列表并原地替换。
    /// </para>
    /// <para>
    /// 风险最小化的边界：
    /// - 只动登记过的对象（见 ExecutionContext.RegisterLazySequence）；不带 lambda 的惰性序列
    ///   （Skip/Take）行为不变；
    /// - 只走数组 / IList / IDictionary（UCMD 的匿名对象就是字典），不进 POCO、不枚举未登记的
    ///   惰性序列——遍历不到的形态保持现状，不构成回归；
    /// - 元素类型取序列自己声明的（IEnumerable&lt;T&gt;），取不到用 object，不做推断；
    /// - 隐式实体化有上限（MaxElements）：超过即脚本级失败并指路分页，不截断——截断等于
    ///   返回一份不完整的结果，是静默的错误结果；
    /// - 成功才枚举；失败路径只换成占位说明——脚本失败后不再执行任何脚本代码；
    /// - 不可达的序列（被丢弃的查询）不枚举，与 C# 一致。
    /// </para>
    /// </summary>
    internal static class LazyResultMaterializer
    {
        /// <summary>隐式实体化的元素上限。超过它的序列大概率不是 agent 想直接读进上下文的东西。</summary>
        internal const int MaxElements = 100;

        /// <summary>返回值图的遍历深度上限（防深嵌套/自引用容器）。</summary>
        private const int MaxDepth = 32;

        internal const string HintCode = "LAZY_SEQUENCE_MATERIALIZED";

        private const string Stub = "<lazy IEnumerable backed by a script lambda — not evaluated: the script failed>";

        /// <summary>
        /// 把 result.return_value 里可达的登记序列换成列表（成功）或占位说明（失败）。
        /// 成功路径上枚举可能失败（超过上限 / lambda 体内抛错），由调用方转成脚本级错误。
        /// </summary>
        internal static void Process(ScriptResultData result, ExecutionContext context, bool succeeded)
        {
            if (result.return_value == null || context.LambdaBackedSequences.Count == 0) return;

            var visited = new Dictionary<object, object?>(RefEqualityComparer.Instance);
            var materialized = new List<string>();
            result.return_value = Visit(result.return_value, 0, context, succeeded, visited, materialized);

            if (materialized.Count == 0) return;
            context.RuntimeHints.Add(new LlmHint
            {
                code = HintCode,
                message = "The script returned " + materialized.Count + " lazy sequence(s) backed by script lambdas " +
                          "(e.g. a LINQ Select/Where without .ToList()); they were materialized at the end of the " +
                          "script so they could be returned: " + string.Join(", ", materialized) + ".",
                suggestion = "This is implicit — LINQ results are lazy in UCMD as in C#, and a sequence backed by a " +
                             "script lambda cannot be evaluated after the script ends. Append .ToList() to make it " +
                             "explicit. Only sequences of up to " + MaxElements + " elements are materialized this way; " +
                             "a longer one fails with guidance — page with .Skip(n).Take(" + MaxElements + ").ToList(), " +
                             "or narrow/aggregate the query."
            });
        }

        private static object? Visit(object? value, int depth, ExecutionContext context, bool succeeded,
            Dictionary<object, object?> visited, List<string> materialized)
        {
            // 字符串是 IEnumerable<char>，先于一切排除
            if (value == null || depth > MaxDepth || value is string) return value;
            if (visited.TryGetValue(value, out var replaced)) return replaced;

            if (context.IsLambdaBackedSequence(value))
            {
                var materializedList = succeeded ? Materialize((IEnumerable)value, materialized) : (object)Stub;
                visited[value] = materializedList;
                return materializedList;
            }

            if (value is Array array && array.Rank == 1 && array.GetLowerBound(0) == 0)
            {
                visited[value] = value;
                for (var i = 0; i < array.Length; i++)
                {
                    var item = array.GetValue(i);
                    var replacement = Visit(item, depth + 1, context, succeeded, visited, materialized);
                    if (ReferenceEquals(item, replacement)) continue;
                    try { array.SetValue(replacement, i); }
                    catch (Exception) { /* 元素类型装不下替换后的值：保持原样 */ }
                }
                return value;
            }

            if (value is IList list && !list.IsReadOnly && !list.IsFixedSize)
            {
                visited[value] = value;
                for (var i = 0; i < list.Count; i++)
                {
                    var item = list[i];
                    var replacement = Visit(item, depth + 1, context, succeeded, visited, materialized);
                    if (ReferenceEquals(item, replacement)) continue;
                    try { list[i] = replacement; }
                    catch (Exception) { /* 元素类型装不下替换后的值：保持原样 */ }
                }
                return value;
            }

            if (value is IDictionary dictionary)
            {
                visited[value] = value;
                var keys = new object?[dictionary.Count];
                dictionary.Keys.CopyTo(keys, 0);
                foreach (var key in keys)
                {
                    var item = dictionary[key!];
                    var replacement = Visit(item, depth + 1, context, succeeded, visited, materialized);
                    if (ReferenceEquals(item, replacement)) continue;
                    try { dictionary[key!] = replacement!; }
                    catch (Exception) { /* 值类型装不下替换后的值：保持原样 */ }
                }
                return value;
            }

            // POCO / 未登记的惰性序列 / Unity 对象 / 值类型：不动
            return value;
        }

        /// <summary>枚举成 List&lt;T&gt;；T 取序列声明的元素类型（Select 的 TResult 回填后是 object）。</summary>
        private static IList Materialize(IEnumerable sequence, List<string> materialized)
        {
            var elementType = DeclaredElementType(sequence.GetType());
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType));
            foreach (var item in sequence)
            {
                if (list.Count >= MaxElements)
                    throw new ScriptRuntimeException(OverflowMessage(list));
                list.Add(item);
            }
            materialized.Add("List<" + elementType.Name + "> × " + list.Count);
            return list;
        }

        private static Type DeclaredElementType(Type sequenceType)
        {
            foreach (var iface in sequenceType.GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                    return iface.GetGenericArguments()[0];
            }
            return typeof(object);
        }

        private static string OverflowMessage(IList head) =>
            "The script's returned value is a lazy sequence with more than " + MaxElements + " elements (stopped at " +
            (MaxElements + 1) + "; first: " + string.Join(", ", head.Cast<object?>().Take(3).Select(Describe)) + "). " +
            "Returned lazy sequences are materialized implicitly only up to " + MaxElements + " elements, so this one " +
            "was NOT returned. Page through it with .Skip(n).Take(" + MaxElements + ").ToList(), or narrow / aggregate " +
            "the query.";

        private static string Describe(object? item)
        {
            if (item == null) return "null";
            try
            {
                var text = item.ToString() ?? item.GetType().Name;
                var quoted = item is string ? "\"" : "";
                return quoted + (text.Length > 40 ? text.Substring(0, 40) + "…" : text) + quoted;
            }
            catch
            {
                return item.GetType().Name;
            }
        }
    }
}
