#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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

    /// <summary>返回值里有序列超过上限（脚本本已成功）。类型用来区分"超限"与实体化期间的其它异常。</summary>
    internal sealed class ReturnedSequenceTooLongException : ScriptRuntimeException
    {
        public ReturnedSequenceTooLongException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// 返回边界上的两道处理（NU-100 及其后续裁决），都在脚本收尾、闩锁关闭之前、从 return_value 出发
    /// 走数组 / 有长度的集合 / 字典（UCMD 的匿名对象就是字典）：
    /// <para>
    /// ① 惰性序列实体化。`return xs.Select(f)` 的值是一个建在脚本 lambda 上的惰性迭代器。此前它原样
    /// 进入响应，序列化时才枚举——此时闩锁已关，lambda 调用报错，整个响应塌成兜底信封，而脚本其实
    /// 成功了。JSON 序列化器的自然语义是"读到结果时才枚举"，所以把可达的登记序列枚举成列表并原地替换。
    /// 只动登记过的对象（ExecutionContext.RegisterLazySequence），不带 lambda 的惰性序列（Skip/Take）不动；
    /// 元素类型取序列自己声明的（IEnumerable&lt;T&gt;），取不到用 object，不推断；不可达的（被丢弃的）
    /// 查询不枚举，与 C# 一致。
    /// </para>
    /// <para>
    /// ② 序列长度上限。返回值里每个会被序列化成 JSON 数组的东西——数组、List、HashSet 等有长度的集合，
    /// 任意嵌套深度——元素数不超过 context.MaxReturnedSequenceLength（控制面板可调，默认 100）。大结果
    /// 直接读进上下文会把它撑爆；上限对隐式实体化和显式列表一视同仁——只拦隐式那条路，一个 .ToList()
    /// 就绕过去了。超限：脚本报错、整个返回值不回传，指路分页 / 收窄 / 请用户调高，不截断（截断等于
    /// 返回一份不完整的结果，是静默的错误结果）。
    /// </para>
    /// <para>
    /// 不计：字典（JSON 对象）、字符串、不带脚本 lambda 的惰性序列（没有长度，不枚举查不了——枚举会让
    /// C# 迭代器的副作用跑两遍；这类仍受响应大小上限约束）。不进 POCO——遍历不到的形态保持现状。
    /// </para>
    /// </summary>
    internal static class LazyResultMaterializer
    {
        /// <summary>返回值图的遍历深度上限（防深嵌套/自引用容器）。</summary>
        private const int MaxDepth = 32;

        internal const string HintCode = HintCodes.LazySequenceMaterialized;

        private const string SequenceStub = "<lazy IEnumerable backed by a script lambda — not evaluated: the script failed>";

        /// <summary>
        /// 把 return_value 处理成可以安全返回的形态：成功时实体化可达的登记序列并检查每个序列的长度，
        /// 失败时只把登记序列换成占位说明（脚本失败后不再执行任何脚本代码）。
        /// 成功路径上抛出的异常（超限 / lambda 体内抛错）由调用方转成脚本级错误，并把返回值整个换成
        /// <see cref="WithheldStub"/>。脚本已失败时不再抛：返回值里有超限序列就整个不回传。
        /// </summary>
        internal static void Process(ScriptResultData result, ExecutionContext context, bool succeeded)
        {
            if (result.return_value == null) return;

            var visited = new Dictionary<object, object?>(RefEqualityComparer.Instance);
            var materialized = new List<string>();
            try
            {
                result.return_value = Visit(result.return_value, 0, context, succeeded, visited, materialized);
            }
            catch (ReturnedSequenceTooLongException) when (!succeeded)
            {
                result.return_value = WithheldStub(true, context);
                return;
            }

            if (materialized.Count == 0) return;
            var limit = context.MaxReturnedSequenceLength;
            context.RuntimeHints.Add(new LlmHint
            {
                code = HintCode,
                message = "The script returned " + materialized.Count + " lazy sequence(s) backed by script lambdas " +
                          "(e.g. a LINQ Select/Where without .ToList()); they were materialized at the end of the " +
                          "script so they could be returned: " + string.Join(", ", materialized) + ".",
                suggestion = "This is implicit — LINQ results are lazy in UCMD as in C#, and a sequence backed by a " +
                             "script lambda cannot be evaluated after the script ends. Append .ToList() to make it " +
                             "explicit. Every array or list in a returned value is limited to " + limit + " elements " +
                             "(implicit or explicit); a longer one fails with guidance — page with .Skip(n).Take(" +
                             limit + ").ToList(), or narrow/aggregate the query."
            });
        }

        /// <summary>
        /// 返回值整个不回传时的占位说明。成功路径上处理失败后必须换掉——它还含着没处理完的惰性序列
        /// （会在序列化时撞上已关闭的闩锁），或者正是那个超限的序列（留在响应里等于把要拦的放出去）。
        /// </summary>
        internal static string WithheldStub(bool limitExceeded, ExecutionContext context) =>
            limitExceeded
                ? "<return value withheld: it contains a sequence longer than the returned-sequence limit of " +
                  context.MaxReturnedSequenceLength + " elements — see errors[]>"
                : "<return value withheld: the script failed while its value was being prepared — see errors[]>";

        private static object? Visit(object? value, int depth, ExecutionContext context, bool succeeded,
            Dictionary<object, object?> visited, List<string> materialized)
        {
            // 字符串是 IEnumerable<char>，先于一切排除
            if (value == null || depth > MaxDepth || value is string) return value;
            if (visited.TryGetValue(value, out var replaced)) return replaced;

            if (context.IsLambdaBackedSequence(value))
            {
                var materializedList = succeeded ? Materialize((IEnumerable)value, context, materialized) : (object)SequenceStub;
                visited[value] = materializedList;
                return materializedList;
            }

            if (value is Array array && array.Rank == 1 && array.GetLowerBound(0) == 0)
            {
                EnsureWithinLimit(array.Length, array.GetType().Name, context);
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

            // 字典是 JSON 对象而不是序列：不计长度，只走下去看值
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

            // 只实现了 IDictionary<K,V>（没有非泛型 IDictionary）的字典：同样是 JSON 对象，不计，也走不进去
            if (ImplementsGenericDefinition(value.GetType(), typeof(IDictionary<,>)))
                return value;

            // 有长度的序列：数组走上面，这里是 List / HashSet / Stack / Queue 等。HashSet<T> 在 Unity 的
            // BCL 里不实现非泛型 ICollection，长度要从 ICollection<T> / IReadOnlyCollection<T> 的 Count 取
            if (value is IEnumerable && TryGetSequenceCount(value, out var count))
            {
                EnsureWithinLimit(count, value.GetType().Name, context);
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
                }
                return value;
            }

            // POCO / 未登记的惰性序列 / Unity 对象 / 值类型：不动
            return value;
        }

        private static bool TryGetSequenceCount(object value, out int count)
        {
            if (value is ICollection collection)
            {
                count = collection.Count;
                return true;
            }

            count = 0;
            var type = value.GetType();
            if (!ImplementsGenericDefinition(type, typeof(ICollection<>)) &&
                !ImplementsGenericDefinition(type, typeof(IReadOnlyCollection<>)))
                return false;

            var countProperty = type.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance,
                null, typeof(int), Type.EmptyTypes, null);
            if (countProperty == null) return false;
            count = (int)countProperty.GetValue(value)!;
            return true;
        }

        private static bool ImplementsGenericDefinition(Type type, Type definition)
        {
            foreach (var iface in type.GetInterfaces())
            {
                if (iface == definition || (iface.IsGenericType && iface.GetGenericTypeDefinition() == definition))
                    return true;
            }
            return false;
        }

        /// <summary>枚举成 List&lt;T&gt;；T 取序列声明的元素类型（Select 的 TResult 回填后是 object）。</summary>
        private static IList Materialize(IEnumerable sequence, ExecutionContext context, List<string> materialized)
        {
            var limit = context.MaxReturnedSequenceLength;
            var elementType = DeclaredElementType(sequence.GetType());
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType));
            foreach (var item in sequence)
            {
                if (list.Count >= limit)
                    throw new ReturnedSequenceTooLongException(LazyOverflowMessage(list, context));
                list.Add(item);
            }
            materialized.Add("List<" + elementType.Name + "> × " + list.Count);
            return list;
        }

        private static void EnsureWithinLimit(int count, string typeName, ExecutionContext context)
        {
            if (count <= context.MaxReturnedSequenceLength) return;
            throw new ReturnedSequenceTooLongException(TooLongMessage(count, typeName, context));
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

        private static string TooLongMessage(int count, string typeName, ExecutionContext context)
        {
            var limit = context.MaxReturnedSequenceLength;
            return "The script's returned value contains a " + typeName + " with " + count + " elements, above the " +
                   "returned-sequence limit of " + limit + " — nothing was returned. Every array or list in a returned " +
                   "value is limited to " + limit + " elements (at any depth, whether materialized by the script or " +
                   "implicitly) so that a large result cannot flood the agent's context. " + LimitGuidance(limit);
        }

        private static string LazyOverflowMessage(IList head, ExecutionContext context)
        {
            var limit = context.MaxReturnedSequenceLength;
            return "The script's returned value is a lazy sequence with more than " + limit + " elements (stopped at " +
                   (limit + 1) + "; first: " + string.Join(", ", head.Cast<object?>().Take(3).Select(Describe)) + "). " +
                   "Returned lazy sequences are materialized implicitly only up to " + limit + " elements, so this one " +
                   "was NOT returned. " + LimitGuidance(limit);
        }

        private static string LimitGuidance(int limit) =>
            "Page through it with .Skip(n).Take(" + limit + ").ToList(), narrow / aggregate the data, or ask the user " +
            "to raise 'Max Returned Sequence' in Tools > UnityUse > Control Panel (Execution Limits).";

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
