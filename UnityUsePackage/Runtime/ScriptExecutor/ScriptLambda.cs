#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 脚本 lambda 的运行期载体（惰性令牌，2026-10 表达式体最小版）。
    ///
    /// 求值 LambdaExpression 节点不做任何转换，只打包三样东西：AST 节点、执行器引用、
    /// 创建时刻的作用域链快照（ScopeStack.ToArray()，[顶..底]，含全局作用域）。
    /// 真正的强类型委托在参数装配漏斗（ReflectionHelper.ConvertValue）按目标委托类型现造
    /// ——每个调用点现造现用，任何静态缓存不得持有本类实例或造出的委托。
    ///
    /// 闭包语义（共享作用域字典模型，观察行为对齐 C#）：VariableScope 是无父指针的堆对象，
    /// 快照持有的是字典引用本身——lambda 内外写同一个条目，双向可见；同作用域多个 lambda
    /// 共享同一字典；块退出（Pop）后字典仍存活，闭包照常读写。与 C# 的两处可观察差异：
    /// ① 整链捕获而非按引用捕获（GC 寿命差异，脚本不可见）；② 同块后声明的变量对晚调用的
    /// lambda 可见（查找发生在调用时，C# 编译期即拒绝——宽松一档、方向无害）。
    ///
    /// 生命周期闩锁：脚本执行结束后再被调用的 lambda（如惰性 IEnumerable 存进组件字段后被
    /// 晚枚举）在 InvokeBody 入口即报错——委托不外逃出脚本对象图（Executor→context→scopes→
    /// 本类），脚本世界随 Executor 一起整岛回收。
    ///
    /// 求值体收敛在 InvokeBody 单一接缝：将来加语句块 lambda 时只动这一个方法
    /// （加 BodyBlock 分支走 ReturnException 取值，CallUserFunction 骨架现成）。
    /// </summary>
    internal sealed class ScriptLambda
    {
        // 工厂方法与 ToDelegate 之间传递的解释回调（同一委托类型，反射 Invoke 才能直通）
        private delegate object? BodyFn(object?[] args);

        private readonly ExecutorBase _executor;
        private readonly LambdaExpression _node;
        // 捕获链 [顶..底]；最底元素是全局作用域（从未被 Pop，重装时排除以免重复）
        private readonly VariableScope[] _captured;

        internal ScriptLambda(ExecutorBase executor, LambdaExpression node)
        {
            _executor = executor;
            _node = node;
            _captured = executor.Context.ScopeStack.ToArray();
        }

        public override string ToString() =>
            _node.BodyBlock != null
                ? $"({string.Join(", ", _node.Parameters)}) => <block @L{_node.BodyBlock.Line}>"
                : $"({string.Join(", ", _node.Parameters)}) => <expression @L{_node.Body.Line}>";

        /// <summary>
        /// 按白名单委托形状造真委托。只认 System.Func/Action/Predicate/Comparison（形参 ≤2）——
        /// 显式名单而非任意 Invoke 签名匹配：UnityAction 等事件委托不在名单即清晰报错，
        /// 这同时是"不做回调存储/事件订阅"边界的执行机制。
        /// 经 LambdaAdapters 的泛型工厂 + MakeGenericMethod 实例化（代码库既有反射路径，
        /// 零 System.Linq.Expressions 依赖），回调进 InvokeBody 解释执行。
        /// </summary>
        internal Delegate ToDelegate(Type delegateType)
        {
            var def = delegateType.IsGenericType ? delegateType.GetGenericTypeDefinition() : null;
            var args = delegateType.IsGenericType ? delegateType.GetGenericArguments() : Type.EmptyTypes;

            MethodInfo factory;
            if (delegateType == typeof(Action))
                factory = Adapt(nameof(LambdaAdapters.Action0), Type.EmptyTypes);
            else if (def == typeof(Action<>))
                factory = Adapt(nameof(LambdaAdapters.Action1), args);
            else if (def == typeof(Action<,>))
                factory = Adapt(nameof(LambdaAdapters.Action2), args);
            else if (def == typeof(Func<>))
                factory = Adapt(nameof(LambdaAdapters.Func0), args);
            else if (def == typeof(Func<,>))
                factory = Adapt(nameof(LambdaAdapters.Func1), args);
            else if (def == typeof(Func<,,>))
                factory = Adapt(nameof(LambdaAdapters.Func2), args);
            else if (def == typeof(Predicate<>))
                factory = Adapt(nameof(LambdaAdapters.PredicateOf), args);
            else if (def == typeof(Comparison<>))
                factory = Adapt(nameof(LambdaAdapters.ComparisonOf), args);
            else
                throw new ScriptRuntimeException(_node.Line, _node.Column,
                    $"Cannot convert script lambda to delegate type '{delegateType.Name}' — only the " +
                    "Func/Action/Predicate/Comparison families (up to 2 parameters) are supported. " +
                    "Lambdas may be stored in typed script variables (System.Func<string,bool> f = s => ...) " +
                    "and invoked later within the script, but Unity event delegates (UnityAction etc.) and " +
                    "other custom delegate types are outside the whitelist: lambdas must not escape the " +
                    "script's lifetime (no event subscriptions, no storing into component fields).");

            var invokeParams = delegateType.GetMethod("Invoke")!.GetParameters();
            if (invokeParams.Length != _node.Parameters.Count)
                throw new ScriptRuntimeException(_node.Line, _node.Column,
                    $"Lambda has {_node.Parameters.Count} parameter(s) but the target delegate " +
                    $"'{delegateType.Name}' expects {invokeParams.Length}.");

            // bodyFn：每次调用都走一遍 InvokeBody（栈手术在内部完成）
            BodyFn bodyFn = InvokeBody;
            return (Delegate)factory.Invoke(null, new object[] { bodyFn, this })!;
        }

        private static MethodInfo Adapt(string name, Type[] genericArgs) =>
            typeof(LambdaAdapters).GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(genericArgs);

        /// <summary>
        /// 唯一的求值体接缝（语句块 lambda 的未来演化点）。栈手术照 CallUserFunction 的
        /// save/restore 模式，但方向相反：lambda 是闭包——压回的是创建时捕获的作用域链，
        /// 而不是像用户函数那样挂在全局作用域上。体内异常不包装原生类型：保留真实类型才能
        /// 被脚本的 try-catch 按类型命中；SRE 自带体内行列号。
        /// </summary>
        private object? InvokeBody(object?[] args)
        {
            var ctx = _executor.Context;
            if (ctx.IsExecutionComplete)
                throw new ScriptRuntimeException(_node.Line, _node.Column,
                    "Lambda invoked after script execution completed — script lambdas do not outlive " +
                    "their script. Do not store them (or a lazy IEnumerable built on one) into component " +
                    "fields or defer enumeration past the end of the script.");

            if (ctx.CallDepth + 1 > ctx.MaxCallDepth)
                throw new ScriptRuntimeException(_node.Line, _node.Column, "Lambda invocation depth limit exceeded");
            ctx.CallDepth++;

            var saved = new List<VariableScope>();
            while (ctx.ScopeStack.Count > 1)
                saved.Add(ctx.ScopeStack.Pop());
            try
            {
                // 压回捕获链（排除最底层的全局作用域——它从未被摘除）
                for (int i = _captured.Length - 2; i >= 0; i--)
                    ctx.ScopeStack.Push(_captured[i]);

                ctx.EnterScope();
                for (int i = 0; i < _node.Parameters.Count; i++)
                    ctx.DeclareVariable(_node.Parameters[i], args[i]);

                // 语句体（2026-10 T2）：块内 return 经 ReturnException 取值；无 return 得 null
                //（void/Action 形态）；CallDepth 限额与生命周期闩锁在方法入口已过
                if (_node.BodyBlock != null)
                {
                    try
                    {
                        _executor.ExecuteLambdaBlock(_node.BodyBlock);
                        return null;
                    }
                    catch (ReturnException rex)
                    {
                        return rex.Value;
                    }
                }
                return _executor.EvaluateLambdaBody(_node.Body);
            }
            finally
            {
                // 弹净捕获链+参数作用域（异常穿透时也可能残留），再原序压回调用时的栈
                while (ctx.ScopeStack.Count > 1)
                    ctx.ExitScope();
                for (int i = saved.Count - 1; i >= 0; i--)
                    ctx.ScopeStack.Push(saved[i]);
                ctx.CallDepth--;
            }
        }

        /// <summary>
        /// 动态直呼（f(21)，f 是持有本令牌的变量）：无目标委托类型可推断，参数/返回全动态——
        /// 直接走 InvokeBody，返回原始求值值。真正的强类型转换仍只在 ConvertValue 漏斗发生。
        /// </summary>
        internal object? InvokeDynamic(object?[] args) => InvokeBody(args);

        /// <summary>
        /// Func&lt;T,TResult&gt; 的结果转换：TResult=object 直通（嵌套 lambda 原样传递）。
        /// bool 走严格校验（ConvertToBool）——LINQ 谓词形参是 Func&lt;T,bool&gt; 而非 Predicate&lt;T&gt;，
        /// 若放任 ConvertValue 的 ChangeType 会把 int 隐式转成 truthy（Count(x =&gt; x+1) 悄悄数全部元素）
        /// </summary>
        private object? ConvertResult(Type resultType, object? result)
        {
            if (resultType == typeof(object)) return result;
            if (resultType == typeof(bool)) return ConvertToBool(result);
            if (result == null) return ReflectionHelper.ConvertValue(null, resultType);
            return ReflectionHelper.ConvertValue(result, resultType);
        }

        private bool ConvertToBool(object? result)
        {
            if (result is bool b) return b;
            throw new ScriptRuntimeException(_node.Body.Line, _node.Body.Column,
                result == null
                    ? "Lambda predicate body evaluated to null — expected a bool expression."
                    : $"Lambda predicate body returned {result.GetType().Name}, expected bool.");
        }

        private int ConvertToInt(object? result)
        {
            if (result is int i) return i;
            if (result != null)
            {
                try { return Convert.ToInt32(result); }
                catch { /* fall through to the error below */ }
            }
            throw new ScriptRuntimeException(_node.Body.Line, _node.Body.Column,
                result == null
                    ? "Lambda comparison body evaluated to null — expected an int expression."
                    : $"Lambda comparison body returned {result.GetType().Name}, expected int.");
        }

        /// <summary>
        /// 泛型适配工厂：签名与目标委托一一对应，body 回调进解释器。工厂方法经
        /// MakeGenericMethod 用委托自身的泛型实参实例化——MakeGenericMethod 是代码库
        /// 既有反射路径（扩展方法解析已在用），IL2CPP 同风险类，无新依赖。
        /// </summary>
        private static class LambdaAdapters
        {
            internal static Func<TResult> Func0<TResult>(BodyFn body, ScriptLambda owner)
                => () => (TResult)owner.ConvertResult(typeof(TResult), body(Array.Empty<object?>()))!;

            internal static Func<T, TResult> Func1<T, TResult>(BodyFn body, ScriptLambda owner)
                => x => (TResult)owner.ConvertResult(typeof(TResult), body(new object?[] { x }))!;

            internal static Func<T1, T2, TResult> Func2<T1, T2, TResult>(BodyFn body, ScriptLambda owner)
                => (x, y) => (TResult)owner.ConvertResult(typeof(TResult), body(new object?[] { x, y }))!;

            internal static Action Action0(BodyFn body, ScriptLambda owner)
                => () => body(Array.Empty<object?>());

            internal static Action<T> Action1<T>(BodyFn body, ScriptLambda owner)
                => x => body(new object?[] { x });

            internal static Action<T1, T2> Action2<T1, T2>(BodyFn body, ScriptLambda owner)
                => (x, y) => body(new object?[] { x, y });

            internal static Predicate<T> PredicateOf<T>(BodyFn body, ScriptLambda owner)
                => x => owner.ConvertToBool(body(new object?[] { x }));

            internal static Comparison<T> ComparisonOf<T>(BodyFn body, ScriptLambda owner)
                => (x, y) => owner.ConvertToInt(body(new object?[] { x, y }));
        }
    }
}
