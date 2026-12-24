using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Ast.Visitors;
using UnityUse.ScriptExecutor.Models;
#if UNITY_EDITOR
using UnityUse.Editor;
#endif

namespace UnityUse.ScriptExecutor
{
    public abstract partial class ExecutorBase
    {
        #region Expression Evaluation

        /// <summary>
        /// 评估表达式（使用 Visitor 模式）
        /// </summary>
        protected object EvaluateExpression(Expression expr)
        {
            return expr?.Accept(this);
        }

        #region IExpressionVisitor Implementation

        public object VisitLiteral(LiteralExpression expr) => expr.Value;
        public object VisitIdentifier(IdentifierExpression expr) => ResolveIdentifier(expr);
        public object VisitBinary(BinaryExpression expr) => EvaluateBinaryExpression(expr);
        public object VisitUnary(UnaryExpression expr) => EvaluateUnaryExpression(expr);
        public object VisitIncrement(IncrementExpression expr) => EvaluateIncrementExpression(expr);
        public object VisitMemberAccess(MemberAccessExpression expr) => EvaluateMemberAccess(expr);
        public object VisitMethodCall(MethodCallExpression expr) => EvaluateMethodCall(expr);
        public object VisitNewObject(NewObjectExpression expr) => EvaluateNewObject(expr);
        public object VisitIndexer(IndexerExpression expr) => EvaluateIndexer(expr);

        public object VisitSwitch(SwitchExpression expr) => EvaluateSwitchExpression(expr);

        /// <summary>
        /// switch 表达式（C# 8，2026-10 T2）：臂序首个命中求值其值表达式。模式三形态：
        /// 弃元恒命中；类型模式做 InstanceOf 测试 + 绑定（BindPatternVariable）+ when 守卫
        //（守卫可用绑定变量，守卫假继续扫）；常量/null 模式走 UnityEquals（跨类型 == 同语义）。
        /// 无命中报干净错误并建议弃元兜底臂（C# 的 SwitchExpressionException 运行时等价）。
        /// </summary>
        private object EvaluateSwitchExpression(SwitchExpression expr)
        {
            var value = EvaluateExpression(expr.Scrutinee);
            foreach (var arm in expr.Arms)
            {
                if (arm.IsDiscard)
                {
                    // 恒命中
                }
                else if (arm.PatternTypeName != null)
                {
                    var patternType = ReflectionHelper.ResolveType(arm.PatternTypeName, _context.Usings);
                    if (patternType == null)
                    {
                        throw new ScriptRuntimeException(arm.Line, arm.Column,
                            UnityMethodInvoker.BuildTypeNotFoundErrorMessage("switch arm", arm.PatternTypeName));
                    }
                    if (value == null || !patternType.IsInstanceOfType(value)) continue;
                    if (arm.PatternBindingName != null)
                        _context.BindPatternVariable(arm.PatternBindingName, value, patternType);
                    if (arm.WhenCondition != null)
                    {
                        var guard = EvaluateExpression(arm.WhenCondition);
                        if (!(guard is bool guardBool))
                        {
                            throw new ScriptRuntimeException(arm.WhenCondition.Line, arm.WhenCondition.Column,
                                $"switch-expression arm 'when' guard must be bool, got {(guard?.GetType().Name ?? "null")}");
                        }
                        if (!guardBool) continue;
                    }
                }
                else
                {
                    var constant = EvaluateExpression(arm.ConstantPattern!);
                    if (!UnityEquals(value, constant)) continue;
                }
                return EvaluateExpression(arm.Value);
            }

            throw new ScriptRuntimeException(expr.Line, expr.Column,
                $"No switch-expression arm matched the value '{value ?? "null"}' ({value?.GetType().Name ?? "null"}). " +
                "Add a discard fallback arm `_ => ...` to cover remaining cases. " +
                "(C# throws SwitchExpressionException for non-exhaustive switch expressions.)");
        }
        public object VisitParenthesized(ParenthesizedExpression expr) => EvaluateExpression(expr.Expression);
        public object VisitConditional(ConditionalExpression expr) => EvaluateConditionalExpression(expr);
        public object VisitAs(AsExpression expr) => EvaluateAsExpression(expr);
        public object VisitIs(IsExpression expr) => EvaluateIsExpression(expr);
        public object VisitDefault(DefaultExpression expr) => EvaluateDefaultExpression(expr);
        public object VisitNameof(NameofExpression expr) => expr.Name;
        public object VisitTypeof(TypeofExpression expr) => EvaluateTypeofExpression(expr);
        public object VisitCast(CastExpression expr) => EvaluateCastExpression(expr);
        public object VisitArrayLiteral(ArrayLiteralExpression expr) => EvaluateArrayLiteral(expr);
        public object VisitNewArray(NewArrayExpression expr) => EvaluateNewArray(expr);
        public object VisitInterpolatedString(InterpolatedStringExpression expr) => EvaluateInterpolatedString(expr);
        public object VisitObjectLiteral(ObjectLiteralExpression expr) => EvaluateObjectLiteral(expr);

        // 惰性令牌：此处不转委托——目标委托类型只有参数装配漏斗（ConvertValue）知道。
        // 闭包快照（作用域链）在 ScriptLambda 构造时定格
        public object VisitLambda(LambdaExpression expr) => new ScriptLambda(this, expr);

        /// <summary>ScriptLambda 的体内求值入口（桥接 protected EvaluateExpression）。</summary>
        internal object EvaluateLambdaBody(Expression body) => EvaluateExpression(body);

        /// <summary>语句体 lambda 的块执行桥（2026-10 T2）：走主语句执行器（守卫/作用域/控制流全同）。</summary>
        internal void ExecuteLambdaBlock(BlockStatement block) => ExecuteBlock(block, ExecuteStatementForCall);

        public object VisitAssignment(AssignmentExpression expr)
        {
            // 数值变量的脱糖复合赋值作表达式使用（var y = (x += 1);）：与语句形态同一套 C# 规则
            if (expr.Value is BinaryExpression compound && ReferenceEquals(compound.Left, expr.Target) &&
                expr.Target is IdentifierExpression compoundIdent && _context.ContainsVariable(compoundIdent.Name))
            {
                var compoundType = _context.GetVariableDeclaredType(compoundIdent.Name);
                if (compoundType != null && IsNumericPrimitive(compoundType) &&
                    _context.GetVariableBindingKind(compoundIdent.Name) != VariableBindingKind.LoopVariable)
                    return ExecuteNumericCompoundToVariable(compoundIdent, compound, compoundType);
            }
            return AssignValue(expr.Target, EvaluateExpression(expr.Value), expr.Value);
        }

        #endregion

        protected object ResolveIdentifier(IdentifierExpression ident)
        {
            var name = ident.Name;

            // 0. 泛型类型引用（如 DBTableBase<NumericData>），直接解析为 TypeReference
            // 不查变量表/内置变量——泛型类型引用一定是类型，不是变量
            // ResolveGenericType 在解析失败时会抛 ScriptRuntimeException（不静默返回 null）
            if (!string.IsNullOrEmpty(ident.TypeArgument))
            {
                var genericType = ReflectionHelper.ResolveGenericType(name, ident.TypeArgument, _context.Usings);
                return new TypeReference(genericType);
            }

            // 1. 用户变量（从当前作用域向上查找）
            if (_context.TryGetVariable(name, out var value))
            {
                return value;
            }

            // 2. 预定义变量
            if (_context.BuiltinVariables.TryGetValue(name, out var builtinValue))
            {
                if (builtinValue == null && (name == "gameObject" || name == "transform"))
                {
                    throw new ScriptRuntimeException(
                        ident.Line,
                        ident.Column,
                        $"No object is currently selected, so '{name}' is unavailable. Select a GameObject in the Hierarchy before running the script, or specify a target via context_object_path."
                    );
                }
                return builtinValue;
            }

            // 3. 尝试解析为类型（支持 using 命名空间）
            var type = ReflectionHelper.ResolveType(name, _context.Usings);
            if (type != null)
            {
                return new TypeReference(type);
            }

            // 4. 无法解析，抛出异常；若标识符其实是某个已加载类型的裸短名（歧义/预定义程序集/
            // 命名空间内），给出针对性的类型解析诊断而不是笼统的未声明变量（2026-10 asmdef 互操作批次）
            var typeHint = ReflectionHelper.BuildShortNameResolutionHint(name);
            throw new ScriptRuntimeException(
                ident.Line,
                ident.Column,
                typeHint ?? $"Use of undeclared variable: '{name}'"
            );
        }

        /// <summary>
        /// 评估三元条件表达式
        /// </summary>
        private object EvaluateConditionalExpression(ConditionalExpression conditional)
        {
            var conditionValue = EvaluateExpression(conditional.Condition);

            // 短路求值：只评估符合条件的分支
            if (RequireBool(conditionValue, conditional.Line, conditional.Column, "ternary condition"))
            {
                return EvaluateExpression(conditional.TrueExpression);
            }
            else
            {
                return EvaluateExpression(conditional.FalseExpression);
            }
        }

        /// <summary>
        /// 评估 as 类型转换表达式
        /// </summary>
        private object EvaluateAsExpression(AsExpression asExpr)
        {
            var value = EvaluateExpression(asExpr.Expression);

            if (value == null)
            {
                return null;
            }

            var targetType = ReflectionHelper.ResolveType(asExpr.TypeName, _context.Usings);
            if (targetType == null)
            {
                    throw new ScriptRuntimeException(asExpr.Line, asExpr.Column,
                        UnityMethodInvoker.BuildTypeNotFoundErrorMessage("as", asExpr.TypeName));
            }

            // 如果类型兼容则返回值，否则返回 null
            if (targetType.IsAssignableFrom(value.GetType()))
            {
                return value;
            }

            return null;
        }

        /// <summary>
        /// 评估 is 类型判断表达式（expr is T → bool）。与 as 共享类型解析。
        /// </summary>
        private object EvaluateIsExpression(IsExpression isExpr)
        {
            var value = EvaluateExpression(isExpr.Expression);
            // 类型解析前置（2026-10 声明模式批次）：绑定需要 T；顺带修复旧边缘——
            // null is 未知类型 此前静默 false，现在与 C# 一致报类型不存在
            var targetType = ReflectionHelper.ResolveType(isExpr.TypeName, _context.Usings);
            if (targetType == null)
            {
                throw new ScriptRuntimeException(isExpr.Line, isExpr.Column,
                    UnityMethodInvoker.BuildTypeNotFoundErrorMessage("is", isExpr.TypeName));
            }

            // 声明模式（2026-10）：总是绑定——命中绑值、未命中绑 null（类型 T）。
            // 解释器没有 C# 的确定赋值分析，"总是绑定"让取反早返回惯用法
            //（if (!(o is T x)) return; x...）直接工作；未命中分支误用得到
            // 类型化 null 的干净 NRE 而非声明错
            if (isExpr.BindingName != null)
            {
                var matched = value != null && targetType.IsInstanceOfType(value);
                _context.BindPatternVariable(isExpr.BindingName, matched ? value : null, targetType);
                return matched;
            }

            if (value == null) return false; // null is T → false（C# 语义）
            return targetType.IsInstanceOfType(value);
        }

        /// <summary>
        /// 评估 default(T)：值类型返回零值，引用类型返回 null。
        /// </summary>
        /// <summary>
        /// Vector/Color 构造快速路径的实参折算:非数值类型直接报错。
        /// 此处若沿用 ToFloat 的静默 0,byte/short/char 实参会造出坐标错误的对象
        /// (new Vector3(x, bytes[i], 0) 的 y 静默变 0),脚本成功但数据错。
        /// </summary>
        private static float StrictFloatArg(object v, string typeName, NewObjectExpression newObj)
        {
            switch (v)
            {
                case int i: return i;
                case float f: return f;
                case double d: return (float)d;
                case long l: return l;
                case ulong ul: return ul;
                case byte b: return b;
                case sbyte sb: return sb;
                case short s: return s;
                case ushort us: return us;
                case uint ui: return ui;
                case char c: return c;
                default:
                    throw new ScriptRuntimeException(newObj.Line, newObj.Column,
                        $"Cannot convert argument of type '{v?.GetType().Name ?? "null"}' to float for the " +
                        $"{typeName} constructor (numeric types only)");
            }
        }

#nullable enable
        /// <summary>
        /// typeof(T) 求值（2026-10 语法规则化，接替 BuiltinFunctions 的按名特判）：
        /// 类型位实参经 usings 解析为原生 System.Type；失败走统一解析诊断
        /// （歧义候选/asmdef 说明）。读反射放行、写/Invoke 拦截的分界不变（RuntimeTypeGuard）。
        /// </summary>
        private object EvaluateTypeofExpression(TypeofExpression expr)
        {
            var type = ReflectionHelper.ResolveType(expr.TypeName, _context.Usings);
            if (type == null)
            {
                var hint = ReflectionHelper.BuildShortNameResolutionHint(
                    expr.TypeName.Contains("<") ? expr.TypeName.Substring(0, expr.TypeName.IndexOf('<')) : expr.TypeName);
                throw new ScriptRuntimeException(expr.Line, expr.Column,
                    hint ?? $"Cannot resolve type '{expr.TypeName}' in typeof. " +
                    "For a runtime object's type use obj.GetType().");
            }
            return type;
        }

        private object? EvaluateDefaultExpression(DefaultExpression defaultExpr)
        {
            var targetType = ReflectionHelper.ResolveType(defaultExpr.TypeName, _context.Usings);
            if (targetType == null)
            {
                throw new ScriptRuntimeException(defaultExpr.Line, defaultExpr.Column,
                    UnityMethodInvoker.BuildTypeNotFoundErrorMessage("default", defaultExpr.TypeName));
            }

            return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;
        }
#nullable restore

        /// <summary>
        /// 评估 C 风格强制类型转换表达式 (Type)expr
        /// <para>
        /// 与 as 的区别：转换失败时抛出异常而不是返回 null
        /// </para>
        /// </summary>
        private object EvaluateCastExpression(CastExpression castExpr)
        {
            var value = EvaluateExpression(castExpr.Expression);
            var targetType = ReflectionHelper.ResolveType(castExpr.TypeName, _context.Usings);

            if (targetType == null)
            {
                throw new ScriptRuntimeException(castExpr.Line, castExpr.Column,
                    UnityMethodInvoker.BuildTypeNotFoundErrorMessage("cast", castExpr.TypeName));
            }

            // null 值处理
            if (value == null)
            {
                // null 可以转换为引用类型
                if (!targetType.IsValueType)
                {
                    return null;
                }

                // null 不能转换为值类型
                throw new ScriptRuntimeException(castExpr.Line, castExpr.Column,
                    $"Cannot cast null to value type '{castExpr.TypeName}'");
            }

            // lambda → 委托类型的 cast（2026-10 存储支持→惰性令牌）：只校验形状（白名单外
            // 类型由 ToDelegate 清晰报错，与隐式路径一致），令牌原样返回——cast 结果仍可
            // 直呼与传参；真委托只在实参漏斗现造（2026-10 委托封禁：真委托值是惰性数据）
            if (value is ScriptLambda castLambda && typeof(Delegate).IsAssignableFrom(targetType))
            {
                castLambda.ToDelegate(targetType); // 校验后弃置结果
                return castLambda;
            }

            var sourceType = value.GetType();

            // 尝试直接转换（类型兼容）
            if (targetType.IsAssignableFrom(sourceType))
            {
                return value;
            }

            // 尝试内置转换（int <-> float 等）
            var converted = TryBuiltinConversion(value, targetType);
            if (converted != null)
            {
                return converted;
            }

            // 转换失败，抛出异常
            throw new ScriptRuntimeException(castExpr.Line, castExpr.Column,
                $"Cannot cast '{sourceType.Name}' to '{castExpr.TypeName}'");
        }

        /// <summary>
        /// 尝试内置类型转换（int <-> float 等）
        /// </summary>
        /// <returns>转换后的值，如果转换失败返回 null</returns>
        private object TryBuiltinConversion(object value, Type targetType)
        {
            // 枚举转换：int/数值 → Enum.ToObject，string → Enum.Parse
            // 与 ReflectionHelper.ConvertValue 的枚举分支对齐，修 (PrefabUnpackMode)0 这类强制转换。
            // 变量名带 enum 前缀，避免与下方数值互转块的 pattern 变量（intValue/longValue/...）冲突 CS0136。
            if (targetType.IsEnum)
            {
                if (value is int enumInt) return Enum.ToObject(targetType, enumInt);
                if (value is long enumLong) return Enum.ToObject(targetType, enumLong);
                if (value is short enumShort) return Enum.ToObject(targetType, enumShort);
                if (value is byte enumByte) return Enum.ToObject(targetType, enumByte);
                if (value is uint enumUint) return Enum.ToObject(targetType, enumUint);
                // 浮点整值 → 枚举（2026-10 批次二）：(BindingFlags)(3 + 2.0) 这类实参以 double 到达；
                // 非整值落空 → 通用"Cannot cast"响亮报错（C# 编译期拒绝，不静默截断）
                if (value is double enumDouble && enumDouble == Math.Truncate(enumDouble))
                    return Enum.ToObject(targetType, (long)enumDouble);
                if (value is float enumFloat && enumFloat == Math.Truncate(enumFloat))
                    return Enum.ToObject(targetType, (long)enumFloat);
                if (value is string enumStr)
                {
                    try { return Enum.Parse(targetType, enumStr, ignoreCase: true); }
                    catch { /* 名称不匹配，转换失败 */ }
                }
            }

            // char → 数值（C# 隐式转换，2026-10 批次二）：字符串索引 s[0] 现产出 System.Char，
            // (int)s[0] / char 参与数值运算按 C# char→int/long/float/double 隐式规则放行
            if (value is char charValue)
            {
                if (targetType == typeof(int)) return (int)charValue;
                if (targetType == typeof(long)) return (long)charValue;
                if (targetType == typeof(float)) return (float)charValue;
                if (targetType == typeof(double)) return (double)charValue;
                if (targetType == typeof(short)) return (short)charValue;
                if (targetType == typeof(byte)) return (byte)charValue;
            }

            // 枚举源 → 数值目标（2026-09 转换批次）：(int)someEnum，经 IConvertible 走底层值
            if (value.GetType().IsEnum && ReflectionHelper.IsNumericTypeCode(targetType))
            {
                try { return Convert.ChangeType(value, targetType); }
                catch { /* 底层不兼容，继续走后面的路径 */ }
            }

            // 用户定义转换运算符（2026-09 转换批次）：(int)someLayerMask 等。
            // cast 语法按 C# 规则同时接受 op_Implicit 与 op_Explicit（op_Implicit 优先）。
            var conversionOp = ReflectionHelper.FindConversionOperator(value.GetType(), targetType, explicitOnly: true);
            if (conversionOp != null)
            {
                return conversionOp.Invoke(null, new[] { value });
            }

            // 数值类型之间的转换
            if (value is int intValue)
            {
                if (targetType == typeof(float)) return (float)intValue;
                if (targetType == typeof(double)) return (double)intValue;
                if (targetType == typeof(long)) return (long)intValue;
                if (targetType == typeof(short)) return (short)intValue;
                if (targetType == typeof(byte)) return (byte)intValue;
            }
            else if (value is float floatValue)
            {
                if (targetType == typeof(int)) return (int)floatValue;
                if (targetType == typeof(double)) return (double)floatValue;
                if (targetType == typeof(long)) return (long)floatValue;
                if (targetType == typeof(short)) return (short)floatValue;
                if (targetType == typeof(byte)) return (byte)floatValue;
            }
            else if (value is double doubleValue)
            {
                if (targetType == typeof(int)) return (int)doubleValue;
                if (targetType == typeof(float)) return (float)doubleValue;
                if (targetType == typeof(long)) return (long)doubleValue;
                if (targetType == typeof(short)) return (short)doubleValue;
                if (targetType == typeof(byte)) return (byte)doubleValue;
            }
            else if (value is long longValue)
            {
                if (targetType == typeof(int)) return (int)longValue;
                if (targetType == typeof(float)) return (float)longValue;
                if (targetType == typeof(double)) return (double)longValue;
                if (targetType == typeof(short)) return (short)longValue;
                if (targetType == typeof(byte)) return (byte)longValue;
            }

            // Unity Vector 类型转换
            if (value is Vector3 v3)
            {
                if (targetType == typeof(Vector2))
                {
                    return new Vector2(v3.x, v3.y);
                }
            }
            else if (value is Vector2 v2)
            {
                if (targetType == typeof(Vector3))
                {
                    return new Vector3(v2.x, v2.y, 0);
                }
            }

            // 尝试 Convert.ChangeType（支持 IConvertible 类型）
            if (value is IConvertible)
            {
                try
                {
                    return Convert.ChangeType(value, targetType);
                }
                catch
                {
                    // 转换失败，继续尝试其他方式
                }
            }

            return null;
        }

        /// <summary>
        /// 评估数组字面量
        /// </summary>
        private object EvaluateArrayLiteral(ArrayLiteralExpression arrayLiteral)
        {
            var values = new object[arrayLiteral.Elements.Count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = EvaluateExpression(arrayLiteral.Elements[i]);
            }

            return MaterializeImplicitlyTypedArray(values);
        }

        /// <summary>
        /// 隐式类型数组（new[] { ... }）的元素类型推断（NU-108，1.1.0 行为变更）：产物从
        /// 恒 object[] 改为 C# 对齐的强类型数组。规则（C# 编译器实测边界，非记忆）：
        /// 候选只来自元素的运行时类型集合，按标准隐式数值表折叠收敛（int+double→double[]、
        /// int+long→long[]、uint+long→long[]、char+int→int[]）；null 归附胜出的引用类型
        ///（string+null→string[]）。候选不扩基类——D1+D2 在 C# 就是 CS0826（实测），UCMD
        /// 对 C# 报错的两处（CS0826 无共同候选：int+"a" / 两个不相关引用类型；CS0037
        /// null 进值类型槽）一律宽松回退 object[]：异构数组是 agent 的常用形态（params
        /// 打包 / 混排汇报），错误化无对齐收益。差异记录于 CSharpCompatibility。
        /// </summary>
        private object MaterializeImplicitlyTypedArray(object[] values)
        {
            // 折叠求唯一候选：新类型能落入当前候选则保持，反之当前能落入新类型则放宽
            Type best = null;
            foreach (var v in values)
            {
                if (v == null) continue;   // null 不贡献类型——归附胜出的引用类型
                var t = v.GetType();
                if (best == null || t == best) { best = t; continue; }
                if (ImplicitlyConvertsNumeric(t, best)) continue;
                if (ImplicitlyConvertsNumeric(best, t)) { best = t; continue; }
                best = typeof(object);   // 不可收敛（C# CS0826 形态）——回退
                break;
            }

            // 回退形态：无候选（空 / 全 null / 不可收敛），或 null 撞值类型槽（CS0037 形态）
            if (best == null || best == typeof(object) ||
                (best.IsValueType && Array.IndexOf(values, null) >= 0))
                return values;

            var typed = Array.CreateInstance(best, values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                var v = values[i];
                if (v == null || best.IsInstanceOfType(v))
                {
                    typed.SetValue(v, i);
                }
                else if (TryBindToDeclaredType(v, best, valueIsConstant: false, out var bound)
                         == TypeBinding.Compatible)
                {
                    typed.SetValue(bound, i);
                }
                else
                {
                    return values;   // 防御：个别元素按隐式表转不动（理论不可达——best 由同表选出）
                }
            }
            return typed;
        }

        /// <summary>C# 标准隐式数值转换表（源 → 可达目标集合，含自身）。枚举/字符串/
        /// 委托等不在表内——除同型外互不可达，折叠时自然落入 object[] 回退。</summary>
        private static readonly Dictionary<Type, Type[]> ImplicitNumericTargets = new Dictionary<Type, Type[]>
        {
            [typeof(sbyte)] = new[] { typeof(sbyte), typeof(short), typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal) },
            [typeof(byte)] = new[] { typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) },
            [typeof(short)] = new[] { typeof(short), typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal) },
            [typeof(ushort)] = new[] { typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) },
            [typeof(int)] = new[] { typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal) },
            [typeof(uint)] = new[] { typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) },
            [typeof(long)] = new[] { typeof(long), typeof(float), typeof(double), typeof(decimal) },
            [typeof(ulong)] = new[] { typeof(ulong), typeof(float), typeof(double), typeof(decimal) },
            [typeof(char)] = new[] { typeof(char), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) },
            [typeof(float)] = new[] { typeof(float), typeof(double) },
            [typeof(double)] = new[] { typeof(double) },
            [typeof(decimal)] = new[] { typeof(decimal) },
            [typeof(bool)] = new[] { typeof(bool) },
        };

        /// <summary>from 类型是否按标准隐式数值表可达 to（含同型）。</summary>
        private static bool ImplicitlyConvertsNumeric(Type from, Type to) =>
            ImplicitNumericTargets.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;

        /// <summary>
        /// 评估数组创建表达式 (new Type[size] 或 new Type[size] { ... })
        /// </summary>
        private object EvaluateNewArray(NewArrayExpression newArray)
        {
            // 1. 解析元素类型
            var elementType = ReflectionHelper.ResolveType(newArray.ElementTypeName, _context.Usings);
            if (elementType == null)
            {
                throw new ScriptRuntimeException(newArray.Line, newArray.Column,
                    UnityMethodInvoker.BuildTypeNotFoundErrorMessage("new[]", newArray.ElementTypeName));
            }

            // 2. 计算数组大小：无 size 表达式（new T[]{...} 字面量形态）时由初始化器数量决定
            int size;
            if (newArray.SizeExpression == null)
            {
                size = newArray.Initializers.Count;
            }
            else
            {
                var sizeValue = EvaluateExpression(newArray.SizeExpression);
                if (sizeValue == null)
                {
                    throw new ScriptRuntimeException(newArray.Line, newArray.Column,
                        "Array size expression evaluated to null");
                }

                try
                {
                    size = Convert.ToInt32(sizeValue);
                }
                catch (Exception)
                {
                    throw new ScriptRuntimeException(newArray.Line, newArray.Column,
                        $"Array size must be convertible to int, got '{sizeValue.GetType().Name}'");
                }
            }

            if (size < 0)
            {
                throw new ScriptRuntimeException(newArray.Line, newArray.Column,
                    $"Array size cannot be negative: {size}");
            }

            // 3. 创建强类型数组
            var array = Array.CreateInstance(elementType, size);

            // 4. 如果有初始化器，填充数组
            if (newArray.Initializers.Count > 0)
            {
                if (newArray.Initializers.Count > size)
                {
                    throw new ScriptRuntimeException(newArray.Line, newArray.Column,
                        $"Too many array initializers: expected {size}, got {newArray.Initializers.Count}");
                }

                for (int i = 0; i < newArray.Initializers.Count; i++)
                {
                    var elementExpr = newArray.Initializers[i];
                    var initValue = EvaluateExpression(elementExpr);
                    // 元素绑定与变量声明同一规则（NU-106）：new byte[] { 1, 2, 3 } 里的整型常量按
                    // 常量表达式隐式转换落槽——此前直接 Array.SetValue，它只认宽化，报的是
                    // 裸异常 "not a widening conversion / Parameter name: value"
                    if (initValue != null && elementType != typeof(decimal) && initValue.GetType() != elementType)
                    {
                        initValue = BindElement(initValue, elementType, IsConstantExpression(elementExpr),
                            $"for element {i} of the array", newArray.Line, newArray.Column);
                    }
                    try
                    {
                        array.SetValue(initValue, i);
                    }
                    catch (Exception ex)
                    {
                        throw new ScriptRuntimeException(newArray.Line, newArray.Column,
                            $"Cannot assign value to array index {i}: {ex.Message}");
                    }
                }
            }

            return array;
        }

        /// <summary>
        /// 评估插值字符串
        /// </summary>
        private object EvaluateInterpolatedString(InterpolatedStringExpression interpolated)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var segment in interpolated.Segments)
            {
                if (segment is string text)
                {
                    sb.Append(text);
                }
                else if (segment is Expression expr)
                {
                    var value = EvaluateExpression(expr);
                    sb.Append(value?.ToString() ?? "null");
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// 评估对象字面量
        /// </summary>
        private object EvaluateObjectLiteral(ObjectLiteralExpression objectLiteral)
        {
            var dict = new Dictionary<string, object>();
            foreach (var (key, valueExpr) in objectLiteral.Properties)
            {
                var value = EvaluateExpression(valueExpr);
                dict[key] = value;
            }

            return dict;
        }

        private object EvaluateBinaryExpression(BinaryExpression binary)
        {
            var left = EvaluateExpression(binary.Left);

            // 短路求值
            switch (binary.Operator)
            {
                case TokenType.AmpersandAmpersand:
                    if (!RequireBool(left, binary.Line, binary.Column, "&& operator")) return false;
                    return RequireBool(EvaluateExpression(binary.Right), binary.Line, binary.Column, "&& operator");

                case TokenType.PipePipe:
                    if (RequireBool(left, binary.Line, binary.Column, "|| operator")) return true;
                    return RequireBool(EvaluateExpression(binary.Right), binary.Line, binary.Column, "|| operator");

                case TokenType.QuestionQuestion:
                    if (left != null) return left;
                    return EvaluateExpression(binary.Right);
            }

            var right = EvaluateExpression(binary.Right);
            return ApplyBinaryOperator(left, binary.Operator, right, binary);
        }

        /// <summary>
        /// 双目运算的(左值, 算子, 右值)核心。复合赋值/自增路径与普通二元表达式共用,
        /// 保证 x op= v 与 x = x op v 语义一致(且目标只求值一次)
        /// </summary>
        private object ApplyBinaryOperator(object left, TokenType op, object right, BinaryExpression binary)
        {
            switch (op)
            {
                case TokenType.Plus:
                    // 内部引用对象流入拼接 = 成员解析/访问失败的下游表现（如被 SafetyChecker 拦的类型
                    // 会退化为引用对象）。此前静默 ToString 出字面量——按"绝不静默失败"给出精确指引。
                    if (left is TypeReference || left is StaticMemberReference || right is TypeReference || right is StaticMemberReference)
                    {
                        var which = (left is TypeReference || left is StaticMemberReference) ? left : right;
                        throw new ScriptRuntimeException(binary.Line, binary.Column,
                            $"Cannot use '{which}' as a value in string concatenation. " +
                            "The type/member reference was not resolved to a value — check the member name spelling and that the type is resolvable in the sandbox (not blocked by the safety checker; use findType(\"Name\") to locate it). " +
                            "Static member access like 'Type.StaticMember' must resolve at parse time.");
                    }
                    if (left is string str1) return str1 + right?.ToString();
                    if (right is string str2) return left?.ToString() + str2;
                    if (IsNumber(left) && IsNumber(right))
                    {
                        if (left is double || right is double) return ToDouble(left) + ToDouble(right);
                        if (left is float || right is float) return ToFloat(left) + ToFloat(right);
                        if (left is ulong || right is ulong) return ToULong(left) + ToULong(right);
                        if (left is long || right is long) return ToLong(left) + ToLong(right);
                        return ToInt(left) + ToInt(right);
                    }
                    return TryOperatorOverloadOrThrow(binary, TokenType.Plus, left, right);

                case TokenType.Minus:
                    if (IsNumber(left) && IsNumber(right))
                    {
                        if (left is double || right is double) return ToDouble(left) - ToDouble(right);
                        if (left is float || right is float) return ToFloat(left) - ToFloat(right);
                        if (left is ulong || right is ulong) return ToULong(left) - ToULong(right);
                        if (left is long || right is long) return ToLong(left) - ToLong(right);
                        return ToInt(left) - ToInt(right);
                    }
                    return TryOperatorOverloadOrThrow(binary, TokenType.Minus, left, right);

                case TokenType.Asterisk:
                    if (IsNumber(left) && IsNumber(right))
                    {
                        if (left is double || right is double) return ToDouble(left) * ToDouble(right);
                        if (left is float || right is float) return ToFloat(left) * ToFloat(right);
                        if (left is ulong || right is ulong) return ToULong(left) * ToULong(right);
                        if (left is long || right is long) return ToLong(left) * ToLong(right);
                        return ToInt(left) * ToInt(right);
                    }
                    return TryOperatorOverloadOrThrow(binary, TokenType.Asterisk, left, right);

                case TokenType.Slash:
                    if (IsNumber(left) && IsNumber(right))
                    {
                        if (left is double || right is double) return ToDouble(left) / ToDouble(right);
                        if (left is float || right is float) return ToFloat(left) / ToFloat(right);
                        if (left is ulong || right is ulong) return ToULong(left) / ToULong(right);
                        if (left is long || right is long) return ToLong(left) / ToLong(right);
                        return ToInt(left) / ToInt(right);
                    }
                    return TryOperatorOverloadOrThrow(binary, TokenType.Slash, left, right);

                case TokenType.Percent:
                    RequireNumber(left, binary.Line, binary.Column, "% operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "% operator (right operand)");
                    if (left is double || right is double) return ToDouble(left) % ToDouble(right);
                    if (left is float || right is float) return ToFloat(left) % ToFloat(right);
                    if (left is ulong || right is ulong) return ToULong(left) % ToULong(right);
                    if (left is long || right is long) return ToLong(left) % ToLong(right);
                    return ToInt(left) % ToInt(right);

                case TokenType.Ampersand:
                case TokenType.Caret:
                case TokenType.Pipe:
                    return EvaluateBitwiseBinary(binary, left, right);

                case TokenType.ShiftLeft:
                case TokenType.ShiftRight:
                    return EvaluateShiftBinary(binary, left, right);

                case TokenType.EqualEqual:
                    return UnityEquals(left, right);

                case TokenType.BangEqual:
                    return !UnityEquals(left, right);

                case TokenType.Less:
                    RequireNumber(left, binary.Line, binary.Column, "< operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "< operator (right operand)");
                    return ToFloat(left) < ToFloat(right);

                case TokenType.LessEqual:
                    RequireNumber(left, binary.Line, binary.Column, "<= operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "<= operator (right operand)");
                    return ToFloat(left) <= ToFloat(right);

                case TokenType.Greater:
                    RequireNumber(left, binary.Line, binary.Column, "> operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "> operator (right operand)");
                    return ToFloat(left) > ToFloat(right);

                case TokenType.GreaterEqual:
                    RequireNumber(left, binary.Line, binary.Column, ">= operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, ">= operator (right operand)");
                    return ToFloat(left) >= ToFloat(right);
            }

            return null;
        }

        /// <summary>
        /// 尝试通过反射调用运算符重载，失败则抛出异常
        /// </summary>
        private object TryOperatorOverloadOrThrow(BinaryExpression binary, TokenType op, object left, object right)
        {
            var result = TryInvokeOperatorOverload(op, left, right);
            if (result != null) return result;

            var opChar = op switch
            {
                TokenType.Plus => "+",
                TokenType.Minus => "-",
                TokenType.Asterisk => "*",
                TokenType.Slash => "/",
                TokenType.Pipe => "|",
                TokenType.Caret => "^",
                TokenType.Ampersand => "&",
                TokenType.ShiftLeft => "<<",
                TokenType.ShiftRight => ">>",
                _ => op.ToString()
            };
            var leftName = left?.GetType().Name ?? "null";
            var rightName = right?.GetType().Name ?? "null";
            throw new ScriptRuntimeException(binary.Line, binary.Column,
                $"Cannot apply operator '{opChar}' to '{leftName}' and '{rightName}'" +
                FloatOnlyOperatorHint(op, left, right));
        }

        /// <summary>
        /// Unity 数学类型只给 float 定义运算符（NU-106）：Vector3 * 1.5 在 C# 里同样不合法（CS0019），
        /// 但报错没点破"字面量要加 f 后缀"——BioMed 实测 agent 连撞两次（toOld * (bestR * 2.2)）。
        /// 判据：一侧是 double，另一侧的类型为这个运算符声明了 float 形参的重载、且没有 double 形参的。
        /// </summary>
        // 形参沿用调用方的非可空标注（本段不在 nullable 上下文里，不加 ? 注解）
        private static string FloatOnlyOperatorHint(TokenType op, object left, object right)
        {
            object other;
            if (left is double && right is not double) other = right;
            else if (right is double && left is not double) other = left;
            else return "";

            if (other == null || !OperatorMethodNames.TryGetValue(op, out var methodName)) return "";
            var takesFloat = false;
            var takesDouble = false;
            foreach (var method in other.GetType().GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (method.Name != methodName) continue;
                foreach (var parameter in method.GetParameters())
                {
                    if (parameter.ParameterType == typeof(float)) takesFloat = true;
                    if (parameter.ParameterType == typeof(double)) takesDouble = true;
                }
            }

            return takesFloat && !takesDouble
                ? " — this type defines the operator for float operands only (UnityEngine's Vector2/3/4, Color, " +
                  "Quaternion and similar math types): write numeric literals with the f suffix (1.5 → 1.5f) or " +
                  "cast the operand: (float)value. (C# rejects this too — CS0019.)"
                : "";
        }

        /// <summary>
        /// 位运算求值（2026-09 枚举支持批次）：| ^ &。
        /// - bool × bool：C# 非短路逻辑语义
        /// - 枚举：按底层类型计算后 Enum.ToObject 回填（E | E → E，C# 语义）；
        ///   枚举 × 整数按宽松规则同样处理（C# 要求显式转换，UCMD 放宽——LLM 写 layer/mask 组合的常见形态）
        /// - 整数：byte/short 提升为 int，任一 long 则 long（近似 C# 数值提升）
        /// - 浮点操作数与其他类型：落到 op_BitwiseOr/op_BitwiseAnd/op_ExclusiveOr 运算符重载，无则报错
        /// </summary>
        private object EvaluateBitwiseBinary(BinaryExpression binary, object left, object right)
        {
            var op = binary.Operator;

            // bool 非短路逻辑（C# 语义：& | ^ 对 bool 求两边）
            if (left is bool lb && right is bool rb)
            {
                return op == TokenType.Pipe ? (object)(lb | rb)
                    : op == TokenType.Caret ? (object)(lb ^ rb)
                    : (object)(lb & rb);
            }

            if (left != null && right != null)
            {
                var leftType = left.GetType();
                var rightType = right.GetType();

                // 枚举位运算（另一侧须为同/其他枚举或整数——浮点操作数不进此分支，按错误处理）
                var enumType = leftType.IsEnum ? leftType : rightType.IsEnum ? rightType : null;
                var otherSide = leftType.IsEnum ? right : left;
                if (enumType != null && (otherSide.GetType().IsEnum || IsIntegerLike(otherSide)))
                {
                    var l = Convert.ToInt64(left);
                    var r = Convert.ToInt64(right);
                    return Enum.ToObject(enumType, ApplyBitwiseOp(op, l, r));
                }

                // 整数位运算
                if (IsIntegerLike(left) && IsIntegerLike(right))
                {
                    var useLong = left is long || right is long;
                    var result = ApplyBitwiseOp(op, Convert.ToInt64(left), Convert.ToInt64(right));
                    return useLong ? (object)result : (object)(int)result;
                }
            }

            return TryOperatorOverloadOrThrow(binary, op, left, right);
        }

        private static long ApplyBitwiseOp(TokenType op, long l, long r) => op switch
        {
            TokenType.Pipe => l | r,
            TokenType.Caret => l ^ r,
            _ => l & r,
        };

        /// <summary>
        /// 移位求值（2026-10）：C# 语义——左操作数决定结果类型与提升（byte/short → int，
        /// int → int，long → long，ulong → ulong），右操作数只用低 5/6 位（C# 掩码，
        /// 1 &lt;&lt; -1 == 1 &lt;&lt; 31）；int/long 右移为算术移位（保符号）。
        /// 宽松点：枚举操作数按底层值参与、结果为整数不回填枚举（C# 需显式转换——
        /// 与位运算的枚举回填不同，移位无可靠的枚举类型可回）。浮点操作数报错（与位运算一致）。
        /// </summary>
        private object EvaluateShiftBinary(BinaryExpression binary, object left, object right)
        {
            var op = binary.Operator;

            object Unwrap(object v) =>
                v is System.Enum e ? System.Convert.ChangeType(e, System.Enum.GetUnderlyingType(e.GetType())) : v;

            var l = Unwrap(left);
            var r = Unwrap(right);

            var isFloat = l is double || l is float || r is double || r is float;
            var lInteger = !isFloat && IsIntegerLike(l);
            var rInteger = !isFloat && IsIntegerLike(r);
            if (isFloat || !lInteger || !rInteger)
            {
                throw new ScriptRuntimeException(binary.Line, binary.Column,
                    $"Shift operands must be integers (C# rule); got {left?.GetType().Name ?? "null"} << / >> {right?.GetType().Name ?? "null"}.");
            }

            if (l is ulong ul)
            {
                var n = (int)(System.Convert.ToInt64(r) & 63);
                return op == TokenType.ShiftLeft ? (object)(ul << n) : (object)(ul >> n);
            }
            if (l is long ll)
            {
                var n = (int)(System.Convert.ToInt64(r) & 63);
                return op == TokenType.ShiftLeft ? (object)(ll << n) : (object)(ll >> n);
            }
            // byte/short/uint 等提升为 int（C# 语义）
            var il = System.Convert.ToInt32(l);
            var in_ = System.Convert.ToInt32(r) & 31;
            return op == TokenType.ShiftLeft ? (object)(il << in_) : (object)(il >> in_);
        }

        private object EvaluateUnaryExpression(UnaryExpression unary)
        {
            var operand = EvaluateExpression(unary.Operand);

            switch (unary.Operator)
            {
                case TokenType.Minus:
                    if (IsNumber(operand))
                    {
                        if (operand is double d) return -d;
                        if (operand is float f) return -f;
                        if (operand is long l) return -l;
                        return -ToInt(operand);
                    }

                    // op_UnaryNegation 分发（2026-10 R3 评测）：-v 是 Vector3/2/4 的惯用取反写法，
                    // 此前对定义了该运算符的结构体响亮失败（agent 只能绕行 v * -1f 或分量取反）。
                    // 与 ~ 的 op_OnesComplement 分发同一先例——运算符求值期的计算调用，
                    // 不属于被拦截的成员写/Invoke 面；未定义者保持原报错形态
                    if (operand != null)
                    {
                        var negMethod = operand.GetType().GetMethod("op_UnaryNegation",
                            BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy,
                            null, new[] { operand.GetType() }, null);
                        if (negMethod != null)
                        {
                            return negMethod.Invoke(null, new[] { operand });
                        }
                    }
                    throw new ScriptRuntimeException(unary.Line, unary.Column,
                        $"Cannot apply operator to '{operand?.GetType().Name ?? "null"}' in - operator");

                case TokenType.Bang:
                    return !RequireBool(operand, unary.Line, unary.Column, "! operator");

                case TokenType.Tilde:
                    return EvaluateBitwiseNot(unary, operand);
            }

            return operand;
        }

        /// <summary>
        /// 一元 ~ 求值（2026-09 枚举支持批次）：枚举按底层取反后 Enum.ToObject 回填（~E → E，C# 语义）；
        /// 整数按 int/long 提升；其余走 op_OnesComplement 运算符重载，无则报错。
        /// </summary>
        private object EvaluateBitwiseNot(UnaryExpression unary, object operand)
        {
            if (operand != null)
            {
                var type = operand.GetType();
                if (type.IsEnum)
                {
                    return Enum.ToObject(type, ~Convert.ToInt64(operand));
                }
                if (IsIntegerLike(operand))
                {
                    var result = ~Convert.ToInt64(operand);
                    return operand is long ? (object)result : (object)(int)result;
                }

                var method = type.GetMethod("op_OnesComplement",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy,
                    null, new[] { type }, null);
                if (method != null)
                {
                    return method.Invoke(null, new[] { operand });
                }
            }

            throw new ScriptRuntimeException(unary.Line, unary.Column,
                $"Cannot apply operator '~' to '{operand?.GetType().Name ?? "null"}'");
        }

        private object EvaluateIncrementExpression(IncrementExpression increment)
        {
            // 复杂目标(list[i++]++、GetObj().count++):地址(容器/下标/宿主)只求值一次,
            // 否则读与写各求值一次,索引/宿主副作用翻倍(与复合赋值同款修复)
            switch (increment.Operand)
            {
                case IndexerExpression indexer:
                {
                    object owner = null;
                    object listObj;
                    if (indexer.Target is MemberAccessExpression ownerMa)
                    {
                        owner = EvaluateExpression(ownerMa.Target);
                        listObj = ReadMemberWithOwner(owner, ownerMa);
                    }
                    else
                    {
                        listObj = EvaluateExpression(indexer.Target);
                    }
                    var indexObj = EvaluateExpression(indexer.Index);
                    var current = ReadIndexerValue(listObj, indexObj, indexer);
                    ThrowIfNotIncrementable(current, increment);
                    var newValue = ComputeIncrementValue(current, increment.Operator);
                    WriteIndexerValue(listObj, indexObj, newValue, indexer, owner);
                    return increment.IsPrefix ? newValue : current;
                }
                case MemberAccessExpression member:
                {
                    // 与赋值链同一条路（链根只求值一次）：值类型的中间成员（d.vec.z++）字段根读-改-写回、
                    // 属性根按 CS1612 报错——此前对副本自增后静默丢弃。compute 恰好调用一次，借它带回
                    // 叶子的旧值与新值
                    object current = null!, newValue = null!;
                    AssignMemberChain(member, null, leafCurrent =>
                    {
                        current = leafCurrent;
                        ThrowIfNotIncrementable(current, increment);
                        newValue = ComputeIncrementValue(current, increment.Operator);
                        return newValue;
                    });
                    return increment.IsPrefix ? newValue : current;
                }
                default:
                {
                    // 标识符等无副作用目标:原路径(读一次 + 标识符写入,无双求值问题)
                    var currentValue = EvaluateExpression(increment.Operand);
                    ThrowIfNotIncrementable(currentValue, increment);
                    var newValue = ComputeIncrementValue(currentValue, increment.Operator);
                    // 前缀形态返回变量实际持有的值
                    var stored = AssignValue(increment.Operand, newValue);
                    return increment.IsPrefix ? stored : currentValue;
                }
            }
        }

        /// <summary>
        /// 数值守卫:此前非核心类型落到 ToInt 的静默 0——'a'++ 得 1、byte 200++ 得 1(C# 应为 'b'/201),
        /// 后缀形态更隐蔽:print(b++) 显示正确的旧值,变量随后已被清零重置
        /// </summary>
        private static void ThrowIfNotIncrementable(object currentValue, IncrementExpression increment)
        {
            // char 不在其列（char++ 走 C# 的"下一个字符"，UCMD 不支持）；窄整型 2026-11 起支持
            //（NU-106 让 byte b = 0 这样的声明成立之后，b++ 是紧随其后的写法）
            if (currentValue == null || currentValue is char || !IsNumericPrimitive(currentValue.GetType()))
            {
                throw new ScriptRuntimeException(increment.Line, increment.Column,
                    $"Cannot apply '{(increment.Operator == TokenType.PlusPlus ? "++" : "--")}' to a value of type " +
                    $"'{currentValue?.GetType().Name ?? "null"}' (supported: the numeric types except char and decimal). " +
                    "The variable was NOT modified.");
            }
        }

        /// <summary>类型保持的自增/自减(int/float/double/long/ulong 各自往返,2026-09 hex 批次:long/ulong 不截断回 int)。
        /// 窄整型（sbyte/byte/short/ushort/uint）按 C# 的 ++ 语义：在 int 里加一后转回原类型、unchecked
        /// （byte b = 255; b++ 得 0）。</summary>
        private object ComputeIncrementValue(object currentValue, TokenType op)
        {
            if (currentValue is sbyte || currentValue is byte || currentValue is short ||
                currentValue is ushort || currentValue is uint)
            {
                unchecked
                {
                    var narrow = Convert.ToInt64(currentValue, System.Globalization.CultureInfo.InvariantCulture) +
                                 (op == TokenType.PlusPlus ? 1 : -1);
                    return ConvertNumericUnchecked(narrow, currentValue.GetType());
                }
            }

            var isDouble = currentValue is double;
            var isFloat = currentValue is float;
            var isULong = currentValue is ulong;
            var isLong = currentValue is long;
            var currentNum = isFloat ? (float)currentValue : ToInt(currentValue);
            var currentDbl = ToDouble(currentValue);
            var currentLong = ToLong(currentValue);
            var currentULong = ToULong(currentValue);

            if (op == TokenType.PlusPlus)
            {
                return isDouble ? currentDbl + 1d
                    : isFloat ? currentNum + 1f
                    : isULong ? currentULong + 1UL
                    : isLong ? currentLong + 1L
                    : (object)(ToInt(currentValue) + 1);
            }

            return isDouble ? currentDbl - 1d
                : isFloat ? currentNum - 1f
                : isULong ? currentULong - 1UL
                : isLong ? currentLong - 1L
                : (object)(ToInt(currentValue) - 1);
        }

        /// <summary>
        /// 复合赋值/自增的读侧:以已求值的 owner 构造合成成员访问,完整复用
        /// EvaluateMemberAccess 的读语义(类型解析/静态成员/枚举/实例成员),
        /// 避免为"地址只求值一次"复制整套解析逻辑
        /// </summary>
        private object ReadMemberWithOwner(object owner, MemberAccessExpression member)
        {
            var synthetic = new MemberAccessExpression
            {
                Target = new LiteralExpression { Value = owner },
                MemberName = member.MemberName,
                IsConditional = member.IsConditional
            };
            synthetic.Line = member.Line;
            synthetic.Column = member.Column;
            return EvaluateMemberAccess(synthetic);
        }

        /// <summary>
        /// 尝试将成员访问链解析为泛型类型 + 静态成员访问。
        /// 递归遍历 MemberAccessExpression 链，找出 TypeArgument 所在的位置，
        /// 将它之前的部分拼成点分类型名，它之后的拼成成员路径。
        ///
        /// 例如：
        ///   System.Collections.Generic.Comparer&lt;string&gt;.Default
        ///   → 类型 = System.Collections.Generic.Comparer, TypeArg = string, 成员 = Default
        ///
        ///   GenericDummy.Container&lt;int&gt;.Items
        ///   → 类型 = GenericDummy.Container, TypeArg = int, 成员 = Items
        /// </summary>
        /// <returns>true 表示是泛型类型引用且成功求值；false 表示不是（或成员不存在）需回退到常规路径</returns>
        private bool TryResolveGenericTypeMemberAccess(MemberAccessExpression memberAccess, out object result)
        {
            result = null;

            // 收集成员链的所有部分（从最外层到最内层）
            var chain = new List<(string name, string typeArg)>();
            int typeArgIdx = -1;

            // 外层是 memberAccess.MemberName（最终要访问的成员）
            chain.Add((memberAccess.MemberName, memberAccess.TypeArgument));

            // 从 Target 向内遍历（不再从 memberAccess 本身开始，避免重复收集）
            Expression current = memberAccess.Target;
            while (current is MemberAccessExpression ma)
            {
                chain.Add((ma.MemberName, ma.TypeArgument));
                current = ma.Target;
            }
            if (current is IdentifierExpression ident)
            {
                chain.Add((ident.Name, ident.TypeArgument));
            }

            // chain 现在是 [最外层成员名, ...中间成员名..., 最内层类型名]
            // 找 TypeArgument 所在的索引
            for (int i = 1; i < chain.Count; i++)
            {
                if (!string.IsNullOrEmpty(chain[i].typeArg))
                {
                    typeArgIdx = i;
                    break;
                }
            }

            if (typeArgIdx < 0) return false;  // 没有 TypeArgument，不是泛型类型引用

            // typeArgIdx 及以上构成类型名（反转后按顺序拼接）
            // chain[typeArgIdx].name 是泛型类型名，chain[typeArgIdx].typeArg 是泛型参数
            var typeParts = new List<string>();
            for (int i = chain.Count - 1; i >= typeArgIdx; i--)
            {
                typeParts.Add(chain[i].name);
            }
            var fullTypeName = string.Join(".", typeParts);
            var typeArg = chain[typeArgIdx].typeArg;

            // typeArgIdx 以下（chain[0]..chain[typeArgIdx-1]）是要访问的成员路径
            var memberPath = new List<string>();
            for (int i = typeArgIdx - 1; i >= 0; i--)
            {
                memberPath.Add(chain[i].name);
            }

            // 解析泛型类型
            Type genericType;
            try
            {
                genericType = ReflectionHelper.ResolveGenericType(fullTypeName, typeArg, _context.Usings);
            }
            catch (ScriptRuntimeException)
            {
                return false;  // 类型解析失败，回退到常规路径
            }

            if (genericType == null) return false;

            // 访问成员路径（可能多层：Type<T>.Member.SubMember）
            // 大多数情况只有一层（Type<T>.Member）
            object currentObj = genericType;
            for (int i = 0; i < memberPath.Count; i++)
            {
                var memberName = memberPath[i];

                // 尝试静态属性
                var prop = ReflectionHelper.GetPropertyUnambiguousPublic(currentObj as Type ?? currentObj.GetType(), memberName);
                if (prop == null)
                {
                    // 兜底：FlattenHierarchy
                    var t = currentObj as Type ?? currentObj.GetType();
                    foreach (var p in t.GetProperties(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy))
                    {
                        if (p.Name == memberName) { prop = p; break; }
                    }
                }
                if (prop != null)
                {
                    currentObj = prop.GetValue(currentObj is Type ? null : currentObj);
                    continue;
                }

                // 尝试静态字段
                var field = (currentObj as Type ?? currentObj.GetType()).GetField(memberName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (field != null)
                {
                    currentObj = field.GetValue(currentObj is Type ? null : currentObj);
                    continue;
                }

                // 成员不存在——可能是静态方法名，返回 TypeReference 供方法调用路径处理
                if (i == memberPath.Count - 1 && currentObj is Type t2)
                {
                    result = new TypeReference(t2);
                    return true;
                }

                return false;  // 中间成员不存在，回退
            }

            // 如果最终结果还是 Type（没被求值），说明是 Type<T> 作为表达式（无成员路径）
            // 但这种情况不会到这里（memberPath 至少有一个元素 = memberAccess.MemberName）
            result = currentObj;
            return true;
        }

        /// <summary>
        /// 从 MemberAccessExpression 链提取完整的点分名称（如 System.Collections.Generic.Comparer）。
        /// 递归拼接 Target.MemberName，直到 Target 不是 MemberAccessExpression/IdentifierExpression。
        /// </summary>
        private static string ExtractDottedName(MemberAccessExpression memberAccess)
        {
            var names = new List<string> { memberAccess.MemberName };
            var current = memberAccess.Target;
            while (current is MemberAccessExpression ma)
            {
                names.Add(ma.MemberName);
                current = ma.Target;
            }
            if (current is IdentifierExpression ident)
            {
                names.Add(ident.Name);
            }
            names.Reverse();
            return string.Join(".", names);
        }

        private object EvaluateMemberAccess(MemberAccessExpression memberAccess)
        {
            object target;

            // 泛型类型引用的静态成员访问（如 Type<T>.Member 或 NS.Type<T>.Member）
            // 递归检查成员链中是否有 TypeArgument，统一处理
            if (TryResolveGenericTypeMemberAccess(memberAccess, out var genericMemberResult))
            {
                return genericMemberResult;
            }

            // 尝试将成员访问链解析为完全限定类型名
            // 例如: UnityEngine.SceneManagement.SceneManager 或 UnityEngine.SceneManagement.SceneManager.GetActiveScene
            var (resolvedType, remainingMember) = QualifiedTypeResolver.TryResolveQualifiedType(
                memberAccess,
                _context.Usings,
                name => _context.TryGetVariable(name, out _) || _context.BuiltinVariables.ContainsKey(name));
            if (resolvedType != null)
            {
                // 找到了类型
                if (remainingMember != null)
                {
                    // 挂点 0(QualifiedTypeResolver 路径):System.Environment.UserName 这类
                    // 全限定链在此被解析,不走下方 TypeReference 分支——必须在此也挂守卫
                    RuntimeTypeGuard.ThrowIfMemberReadBlocked(resolvedType, remainingMember);

                    // 先尝试获取静态属性值（使用消歧义版本，覆盖 abstract 泛型类场景）
                    var prop = ReflectionHelper.GetPropertyUnambiguousPublic(resolvedType, remainingMember);
                    if (prop == null)
                    {
                        // 兜底：FlattenHierarchy 遍历（abstract 泛型类可能需要）
                        foreach (var p in resolvedType.GetProperties(
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy))
                        {
                            if (p.Name == remainingMember)
                            {
                                prop = p;
                                break;
                            }
                        }
                    }
                    if (prop != null)
                    {
                        return prop.GetValue(null);
                    }

                    // 枚举成员：Enum.Parse 直接取值（大小写不敏感）。
                    // 成员名不存在时立即报清晰错误（列出可用成员）——枚举不可能有方法/属性成员，
                    // 拼错成员名（如实战中的 PrefabUnpackMode.Complete，实为 Completely）若静默产出
                    // StaticMemberReference，会在方法绑定时报出误导性的类型转换错误。
                    if (resolvedType.IsEnum)
                    {
                        if (ReflectionHelper.TryParseEnumValue(resolvedType, remainingMember, out var enumValue))
                        {
                            return enumValue;
                        }
                        var availableMembers = string.Join(", ", System.Enum.GetNames(resolvedType));
                        throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                            $"Enum '{resolvedType.Name}' has no member '{remainingMember}'. " +
                            $"Available: {availableMembers}. Check the exact member name." +
                            CrossVersionEnumHint(resolvedType, remainingMember));
                    }

                    // 再尝试获取静态字段值
                    var field = resolvedType.GetField(remainingMember,
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (field != null)
                    {
                        return field.GetValue(null);
                    }

                    // 不是属性或字段，返回 StaticMemberReference 供方法调用使用
                    return new StaticMemberReference(resolvedType, remainingMember);
                }

                // 整个路径就是类型
                return new TypeReference(resolvedType);
            }

            // 正常求值
            ScriptRuntimeException caughtException = null;
            bool isPotentialNamespacePrefix = false;
            target = null; // 初始化，确保在 catch 块后也有值

            try
            {
                target = EvaluateExpression(memberAccess.Target);
            }
            catch (ScriptRuntimeException ex)
            {
                caughtException = ex;
                // 只有当目标可能是命名空间前缀时才返回 null
                // 命名空间通常以大写字母开头（如 UnityEngine, UnityEditor）
                if (memberAccess.Target is IdentifierExpression ident &&
                    ReflectionHelper.IsPotentialNamespace(ident.Name))
                {
                    isPotentialNamespacePrefix = true;
                    // 可能是命名空间前缀，target 保持 null 让后续处理
                }
                else
                {
                    // 否则重新抛出异常（真正的未定义变量错误）
                    throw;
                }
            }

            if (target == null)
            {
                if (memberAccess.IsConditional) return null;

                // 如果是因为"可能的命名空间"判断导致的 null，提供原始异常信息
                if (isPotentialNamespacePrefix && caughtException != null)
                {
                    // 检查是否能解析为类型（静态成员访问）
                    var fullTypeName = GetMemberAccessFullPath(memberAccess);
                    var typeFromFullPath = ReflectionHelper.ResolveType(fullTypeName, _context.Usings);
                    if (typeFromFullPath != null)
                    {
                        // 是有效的类型路径，返回 TypeReference
                        return new TypeReference(typeFromFullPath);
                    }

                    // 无法解析为类型，抛出更准确的错误；裸短名对应已加载类型时
                    // 给出针对性诊断（歧义候选/预定义程序集，2026-10 asmdef 互操作批次）
                    var firstIdentifier = GetMemberAccessFirstIdentifier(memberAccess);
                    throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                        ReflectionHelper.BuildShortNameResolutionHint(firstIdentifier)
                        ?? $"Cannot resolve '{firstIdentifier}' - it is neither a variable, type, nor known namespace. " +
                           $"Try using the fully qualified name (e.g. 'Namespace.ClassName') or add a 'using' directive.");
                }

                throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                    $"Null reference: Cannot access member '{memberAccess.MemberName}' on a null object");
            }

            // 类型引用（静态成员访问）
            if (target is TypeReference typeRef)
            {
                // 挂点 1:静态属性/字段读——此前无守卫,被拦类型的属性可读(UserName/ExitCode)、
                // 游戏 private static 可读(密钥泄露)(2026-10 P0-2)
                RuntimeTypeGuard.ThrowIfMemberReadBlocked(typeRef.Type, memberAccess.MemberName);

                // 尝试获取静态属性（使用消歧义版本，避免泛型类继承链中的 AmbiguousMatchException）
                var prop = ReflectionHelper.GetPropertyUnambiguousPublic(typeRef.Type, memberAccess.MemberName);
                if (prop == null)
                {
                    // 兜底：abstract 泛型类的静态属性可能需要 FlattenHierarchy 或遍历查找
                    // （Type.GetProperty 对 abstract 封闭泛型有时找不到直接声明的静态属性）
                    // Release Player 下 NonPublic 读被封(ThrowIfNonPublicReadBlocked 在循环前拦)
                    var fallbackFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy;
                    RuntimeTypeGuard.ThrowIfNonPublicReadBlocked(fallbackFlags);
                    foreach (var p in typeRef.Type.GetProperties(fallbackFlags))
                    {
                        if (p.Name == memberAccess.MemberName)
                        {
                            prop = p;
                            break;
                        }
                    }
                }
                if (prop != null)
                {
                    return prop.GetValue(null);
                }

                // 枚举成员：Enum.Parse 直接取值；拼错成员名立即报清晰错误（同 qualified 分支）。
                if (typeRef.Type.IsEnum)
                {
                    if (ReflectionHelper.TryParseEnumValue(typeRef.Type, memberAccess.MemberName, out var enumValue))
                    {
                        return enumValue;
                    }
                    var availableMembers = string.Join(", ", System.Enum.GetNames(typeRef.Type));
                    throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                        $"Enum '{typeRef.Type.Name}' has no member '{memberAccess.MemberName}'. " +
                        $"Available: {availableMembers}. Check the exact member name." +
                        CrossVersionEnumHint(typeRef.Type, memberAccess.MemberName));
                }

                // 尝试获取静态字段（包括枚举值）——同前,NonPublic 在 Release Player 被封
                var fieldFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                RuntimeTypeGuard.ThrowIfNonPublicReadBlocked(fieldFlags);
                var field = typeRef.Type.GetField(memberAccess.MemberName, fieldFlags);
                if (field != null)
                {
                    return field.GetValue(null);
                }

                // 返回类型+成员的组合，用于静态方法调用
                return new StaticMemberReference(typeRef.Type, memberAccess.MemberName);
            }

            // 静态成员引用
            if (target is StaticMemberReference staticRef)
            {
                // 嵌套访问，如 Type.SubType.Member
                var nestedType = ReflectionHelper.ResolveType($"{staticRef.Type.Name}.{memberAccess.MemberName}");
                if (nestedType != null)
                {
                    return new TypeReference(nestedType);
                }

                // 尝试静态属性
                RuntimeTypeGuard.ThrowIfMemberReadBlocked(staticRef.Type, memberAccess.MemberName);
                var prop = staticRef.Type.GetProperty(memberAccess.MemberName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (prop != null)
                {
                    return prop.GetValue(null);
                }

                // 尝试静态字段
                var field = staticRef.Type.GetField(memberAccess.MemberName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (field != null)
                {
                    return field.GetValue(null);
                }

                // 返回新的 StaticMemberReference 供方法调用使用
                return new StaticMemberReference(staticRef.Type, memberAccess.MemberName);
            }

            // 普通成员访问——挂点 3:实例属性/字段读(被拦类型实例,如 Thread/Process)
            RuntimeTypeGuard.ThrowIfMemberReadBlocked(target.GetType(), memberAccess.MemberName);

            // 仅编辑器非 Play 模式：使用 SerializedObject 方式（支持私有序列化字段）
#if UNITY_EDITOR
            if (!Application.isPlaying && target is UnityEngine.Object unityObj)
            {
                // Object 本体原生成员（name/hideFlags）跳过序列化通道：m_ 前缀映射会把 name
                // 劫持到序列化 m_Name——资产类对象（Shader/Mesh 等）该字段是空串，真值在
                // native 属性里，反射才读得到（2026-10-12 修复 Shader.name 空串，三面复现）
                var isNativeObjectMember =
                    memberAccess.MemberName == "name" || memberAccess.MemberName == "hideFlags";
                if (!isNativeObjectMember &&
                    PropUtils.TryGetProperty(unityObj, memberAccess.MemberName, out var editorValue))
                {
                    return editorValue;
                }
            }
#endif
            var memberValue = ReflectionHelper.GetProperty(target, memberAccess.MemberName);
            if (!object.ReferenceEquals(memberValue, ReflectionHelper.MemberNotFound))
                return memberValue;

            // 反射未找到成员，检查是否为不可访问的成员（私有字段/属性）
            if (target != null && ReflectionHelper.HasNonPublicMember(target.GetType(), memberAccess.MemberName))
            {
                throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                    $"Cannot access member '{memberAccess.MemberName}' on {target.GetType().Name}. " +
                    $"Use PropUtils.GetProperty/SetProperty for serialized private fields.");
            }

            throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                $"Member '{memberAccess.MemberName}' not found on type '{target.GetType().Name}'. " +
                $"Tip: check the member name spelling; the member must be public. For private serialized fields use PropUtils.GetProperty." +
                BuildMemberSuggestionSuffix(target.GetType(), memberAccess.MemberName));
        }

        /// <summary>
        /// 成员 not-found 的候选提示（2026-10 D4 基准：agent 的 target/m_Target 错名此前只能
        /// 盲试三轮再绕道裸 SerializedObject）。三档匹配（Round-3 P1 起加模糊档，置信分层——
        /// inform, never act）：大小写不敏感精确 → 大小写不敏感前缀（查询 ≥2 字符才启用前缀，
        /// 防止单字母噪声）→ Levenshtein 模糊（查询 ≥4 字符；距离 ≤1 且唯一最优才用肯定口吻，
        /// 距离 2 或并列改列候选 + 指路，推 agent 去读真实成员面）。
        /// 候选取公共实例属性+字段（反射实例成员天然含基类，无需沿链）。
        /// 只提示不代写——同名属性与 m_ 字段可能双命中且写通道不同。
        /// </summary>
        private static string BuildMemberSuggestionSuffix(Type type, string requested)
        {
            try
            {
                var candidates = new List<string>();
                foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    if (p.Name != "Item") candidates.Add(p.Name);   // 排除索引器噪声
                foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                    candidates.Add(f.Name);

                var exact = candidates
                    .Where(c => string.Equals(c, requested, StringComparison.OrdinalIgnoreCase))
                    .Distinct().Take(5).ToList();
                var list = exact.Count > 0 ? exact
                    : candidates
                        .Where(c => requested.Length >= 2 &&
                                    c.StartsWith(requested, StringComparison.OrdinalIgnoreCase))
                        .Distinct().OrderBy(c => c.Length).Take(5).ToList();
                if (list.Count > 0)
                {
                    return $" Did you mean: {string.Join(", ", list.Select(c => $"'{c}'"))}? " +
                           "(case-insensitive match — the member name must be exact)";
                }

                // 第三档：模糊（possition→position / farClipPlne→farClipPlane——前两档都不中）
                if (requested.Length >= 4)
                {
                    var near = UnityUse.Runtime.Utils.FuzzyHint.NearestBy(requested, candidates.Distinct(), 2)
                        .OrderBy(n => n.Dist).ThenBy(n => n.Name, StringComparer.Ordinal).ToList();
                    if (near.Count > 0)
                    {
                        var top = near.Take(3).ToList();
                        // 高置信：距离 ≤1 且唯一最优 → 肯定口吻；否则列候选 + 指路（低置信不猜）
                        if (top[0].Dist <= 1 && (top.Count == 1 || top[1].Dist > top[0].Dist))
                        {
                            return $" Did you mean: '{top[0].Name}'? " +
                                   "(fuzzy match — the member name must be exact)";
                        }
                        return $" Closest existing members: {string.Join(", ", top.Select(n => $"'{n.Name}'"))}. " +
                               "If none is what you meant, list the actual surface: get_object(props:) or typeof(T).GetProperties()";
                    }
                }

                return "";
            }
            catch
            {
                return "";   // 提示是附加信息，构造失败不影响原报错
            }
        }

        // 惰性序列登记的污点标记（NU-100）：本次调用是否沾上了脚本 lambda——实参是 lambda 令牌，
        // 或接收者/实参已是登记过的序列。按调用层级保存/恢复（嵌套求值各算各的）
        private bool _lazySequenceTainted;

        /// <summary>
        /// 方法调用的唯一出口包装：结果若是"沾了 lambda 的惰性 IEnumerable"，登记到上下文，
        /// 供脚本收尾时实体化（LazyResultMaterializer）。`return xs.Select(f)` 的值此刻只是一个
        /// 迭代器，lambda 要到枚举时才跑——不登记就分不清它和 Skip/Take 这类不依赖脚本的惰性序列
        /// </summary>
        private object EvaluateMethodCall(MethodCallExpression methodCall)
        {
            var outerTainted = _lazySequenceTainted;
            _lazySequenceTainted = false;
            try
            {
                var result = EvaluateMethodCallCore(methodCall);
                if (_lazySequenceTainted) _context.RegisterLazySequence(result);
                return result;
            }
            finally
            {
                _lazySequenceTainted = outerTainted;
            }
        }

        private object EvaluateMethodCallCore(MethodCallExpression methodCall)
        {
            object[] args = new object[methodCall.Arguments.Count];
            string[] argNames = new string[methodCall.Arguments.Count];
            for (int i = 0; i < methodCall.Arguments.Count; i++)
            {
                args[i] = EvaluateExpression(methodCall.Arguments[i]);
                if (args[i] is ScriptLambda || _context.IsLambdaBackedSequence(args[i]))
                    _lazySequenceTainted = true;
                // 提取简单变量名（用于 dump 等调试函数显示）
                if (methodCall.Arguments[i] is IdentifierExpression ident)
                    argNames[i] = ident.Name;

                // 委托封禁（2026-10）：真委托值不得作为实参——收委托的 API（Select/Sort/
                // AddListener/Parallel.Invoke…）会在沙盒外调用它，等价于任意方法调用走私。
                // ScriptLambda 令牌不受限（实参漏斗照常白名单转真委托，那边调的是脚本自己
                // 写的代码）。此处是唯一权威闸口：静态/实例/扩展/Unity 分发全部由此供参
                if (args[i] is Delegate)
                    throw new ScriptRuntimeException(methodCall.Line, methodCall.Column,
                        RuntimeTypeGuard.DelegateValueBlockedMessage("Passing as an argument",
                            "Write the predicate/selector inline as a script lambda, or store one in a variable " +
                            "(typed Func/Action/Predicate/Comparison/Converter) and pass that."));
            }

            // AST 无目标 → 全局函数路径（print/log/Destroy/Instantiate 等）
            if (methodCall.Target == null)
            {
                // 优先查找用户定义函数
                if (_context.UserFunctions.TryGetValue(methodCall.MethodName, out var userFunc))
                {
                    return CallUserFunction(userFunc, args, methodCall.Line, methodCall.Column, ExecuteStatementForCall);
                }

                var globalResult =
                    BuiltinFunctions.InvokeGlobalMethod(_context, methodCall.MethodName, args, methodCall.TypeArgument, argNames);
                if (!object.ReferenceEquals(globalResult, BuiltinFunctions.MethodNotHandled))
                {
                    return globalResult;
                }

                // 委托值直呼（2026-10 lambda 批次→委托封禁收紧）：f(21) 仅对 ScriptLambda
                // 令牌成立（动态直呼，实参原样进 body）；真委托值一律拒绝——它可能包装
                // 反射/事件读出的任意未检查方法（2026-10-23 实弹逃脱链 B1）。必须在
                // UnityEngine.Object 静态兜底之前：后者对未知方法名直接抛
                // "Method not found on type UnityEngine.Object"，排前面会永远轮不到这里
                if (_context.TryGetVariable(methodCall.MethodName, out var varValue))
                {
                    if (varValue is ScriptLambda scriptLambda)
                        return scriptLambda.InvokeDynamic(args);

                    if (varValue is Delegate)
                        throw new ScriptRuntimeException(methodCall.Line, methodCall.Column,
                            RuntimeTypeGuard.DelegateValueBlockedMessage("Invoking",
                                "Call the underlying method by name instead, or implement the behavior as a " +
                                "script lambda (x => ...)."));
                }

                // 回退到 UnityEngine.Object 的静态方法（FindObjectOfType、Instantiate、Destroy 等）。
                // 带 context：与带目标的静态调用同一入口，运行期 hint（NU-95 的 DontSave 核实）才能挂上
                var objResult = BuiltinFunctions.InvokeStaticMethod(
                    _context, typeof(UnityEngine.Object), methodCall.MethodName, args, methodCall.TypeArgument, _context.Usings);
                if (!object.ReferenceEquals(objResult, BuiltinFunctions.MethodNotHandled))
                {
                    return objResult;
                }

                throw new ScriptRuntimeException(methodCall.Line, methodCall.Column,
                    $"Cannot find global method '{methodCall.MethodName}'");
            }

            // AST 有目标 → 求值
            var target = EvaluateExpression(methodCall.Target);
            if (_context.IsLambdaBackedSequence(target))
                _lazySequenceTainted = true;

            // 目标求值为 null → NullReferenceException（?. 短路则返回 null）
            if (target == null)
            {
                if (methodCall.IsConditional) return null;
                throw new ScriptRuntimeException(methodCall.Line, methodCall.Column,
                    $"NullReferenceException: Cannot call method '{methodCall.MethodName}' on a null reference");
            }

            // 静态方法调用（带 context：Debug.Log 等拦截需要写脚本结果 output）
            if (target is TypeReference typeRef)
            {
                return BuiltinFunctions.InvokeStaticMethod(_context, typeRef.Type, methodCall.MethodName, args,
                    methodCall.TypeArgument, _context.Usings);
            }

            if (target is StaticMemberReference staticRef)
            {
                return BuiltinFunctions.InvokeStaticMethod(_context, staticRef.Type, methodCall.MethodName, args,
                    methodCall.TypeArgument, _context.Usings);
            }

            // 委托目标直呼（2026-10 lambda 存储支持→委托封禁收紧）：cap[0](3) / (f)(21)——
            // DirectCallOp 对非标识符目标给出空方法名。仅 ScriptLambda 令牌可直呼；真委托
            // （含从委托集合里索引读出的）一律拒绝（与变量持有形态同一封禁）
            if (string.IsNullOrEmpty(methodCall.MethodName))
            {
                if (target is ScriptLambda targetLambda)
                    return targetLambda.InvokeDynamic(args);
                if (target is Delegate)
                    throw new ScriptRuntimeException(methodCall.Line, methodCall.Column,
                        RuntimeTypeGuard.DelegateValueBlockedMessage("Invoking",
                            "Call the underlying method by name instead, or implement the behavior as a " +
                            "script lambda (x => ...)."));
            }

            // 反射调用守卫（2026-09 能力分面）：读侧（Get*/GetValue/元数据）已放行，
            // 仅拦截写（SetValue → 决策树文案）与任意调用（Invoke/InvokeMember）
            ReflectionCallGuard.ThrowIfBlockedReflectionCall(target, methodCall.MethodName,
                methodCall.Line, methodCall.Column);

            // 特殊处理 Unity 组件方法
            if (target is GameObject go)
            {
                return UnityMethodInvoker.InvokeGameObjectMethod(go, methodCall.MethodName, args,
                    methodCall.TypeArgument, _context, methodCall.Line, methodCall.Column);
            }

            if (target is Component comp)
            {
                return UnityMethodInvoker.InvokeComponentMethod(comp, methodCall.MethodName, args,
                    methodCall.TypeArgument, _context, methodCall.Line, methodCall.Column);
            }

            // 通用反射调用
            return ReflectionHelper.InvokeMethod(target, methodCall.MethodName, args, methodCall.TypeArgument,
                _context.Usings);
        }

        protected object EvaluateNewObject(NewObjectExpression newObj)
        {
            // 512 上限只计 UnityEngine.Object 派生实例（2026-10 批次二口径修正）：限制的本意是防
            // 场景被 GameObject/Component/资产对象洪水塞爆——new Vector3/Color 等值类型临时量
            // 不再计数（1024px 纹理逐像素重写要建数千个 Color，曾直接触线迫使 agent 逐行分批）。
            // 分配洪水另有每脚本循环迭代上限兜底。AddComponent 路径（UnityMethodInvoker）创建的
            // 恒为 Component，无需门控。
            var limitedType = ReflectionHelper.ResolveType(newObj.TypeName, _context.Usings);
            if (limitedType != null && typeof(UnityEngine.Object).IsAssignableFrom(limitedType) &&
                _context.CheckObjectCreateLimit())
            {
                // 本工具的用户是"人类派活的 agent"：共享文案带上限值/当前计数/两条出路/最近创建对象
                //（BuildObjectCreateLimitExceededMessage，与 AddComponent 限流点同款）
                throw new ScriptRuntimeException(newObj.Line, newObj.Column,
                    _context.BuildObjectCreateLimitExceededMessage());
            }

            var args = new object[newObj.Arguments.Count];
            for (int i = 0; i < newObj.Arguments.Count; i++)
            {
                args[i] = EvaluateExpression(newObj.Arguments[i]);

                // 委托封禁（2026-10）：构造实参与方法实参同一闸口（见 EvaluateMethodCall
                // 的同名检查）——收委托的构造器同样会把未检查代码带出沙盒执行
                if (args[i] is Delegate)
                    throw new ScriptRuntimeException(newObj.Line, newObj.Column,
                        RuntimeTypeGuard.DelegateValueBlockedMessage("Passing as a constructor argument",
                            "Write the predicate/selector inline as a script lambda, or store one in a variable " +
                            "(typed Func/Action/Predicate/Comparison/Converter) and pass that."));
            }

            var typeName = newObj.TypeName;

            // 特殊处理 Unity 类型
            object instance;
            switch (typeName)
            {
                case "GameObject":
                    // new GameObject(name, params Type[] components)：类型参数经 typeof 求值为 Type 实例。
                    // 此前只转发 name、静默丢弃组件列表——GetComponent 返回 null 且无任何报错（2026-09-16 狗食发现）。
                    GameObject go;
                    if (args.Length > 0 && args[0] is string name)
                    {
                        var components = new List<Type>();
                        for (int i = 1; i < args.Length; i++)
                        {
                            if (args[i] is Type componentType)
                                components.Add(componentType);
                            else
                                throw new ScriptRuntimeException(newObj.Line, newObj.Column,
                                    $"new GameObject: argument {i + 1} must be a Type (typeof(Component)); " +
                                    $"got {(args[i] == null ? "null" : args[i].GetType().Name)}");
                        }
                        go = components.Count > 0 ? new GameObject(name, components.ToArray()) : new GameObject(name);
                    }
                    else if (args.Length == 0)
                    {
                        go = new GameObject();
                    }
                    else
                    {
                        throw new ScriptRuntimeException(newObj.Line, newObj.Column,
                            "new GameObject: first argument must be a string name " +
                            "(C# has no parameterless-types constructor; components require a name)");
                    }
                    _context.AddObject(new ScriptObjectInfo
                    {
                        name = go.name,
                        path = GetGameObjectPath(go),
                        instance_id = go.GetInstanceID()
                    });
                    instance = go;
                    break;

                case "Vector3":
                    instance = new Vector3(
                        args.Length > 0 ? StrictFloatArg(args[0], "Vector3", newObj) : 0,
                        args.Length > 1 ? StrictFloatArg(args[1], "Vector3", newObj) : 0,
                        args.Length > 2 ? StrictFloatArg(args[2], "Vector3", newObj) : 0);
                    break;

                case "Vector2":
                    instance = new Vector2(
                        args.Length > 0 ? StrictFloatArg(args[0], "Vector2", newObj) : 0,
                        args.Length > 1 ? StrictFloatArg(args[1], "Vector2", newObj) : 0);
                    break;

                case "Quaternion":
                    instance = new Quaternion(
                        args.Length > 0 ? StrictFloatArg(args[0], "Quaternion", newObj) : 0,
                        args.Length > 1 ? StrictFloatArg(args[1], "Quaternion", newObj) : 0,
                        args.Length > 2 ? StrictFloatArg(args[2], "Quaternion", newObj) : 0,
                        args.Length > 3 ? StrictFloatArg(args[3], "Quaternion", newObj) : 1);
                    break;

                case "Color":
                    instance = new Color(
                        args.Length > 0 ? StrictFloatArg(args[0], "Color", newObj) : 1,
                        args.Length > 1 ? StrictFloatArg(args[1], "Color", newObj) : 1,
                        args.Length > 2 ? StrictFloatArg(args[2], "Color", newObj) : 1,
                        args.Length > 3 ? StrictFloatArg(args[3], "Color", newObj) : 1);
                    break;

                default:
                    // 通用对象创建
                    var obj = ReflectionHelper.CreateInstance(typeName, args, _context.Usings);
                    if (obj == null)
                    {
                        throw new ScriptRuntimeException(newObj.Line, newObj.Column,
                            $"Failed to create instance of type '{typeName}'");
                    }

                    if (obj is GameObject createdGo)
                    {
                        _context.AddObject(new ScriptObjectInfo
                        {
                            name = createdGo.name,
                            path = GetGameObjectPath(createdGo),
                            instance_id = createdGo.GetInstanceID()
                        });
                    }
                    else if (obj is UnityEngine.Object createdObj)
                    {
                        // 计入 512 上限的其它 Object 派生（SO/资产类等）——同样进"最近创建"缓冲，
                        // 保持限流报错指纹与计数口径一致（2026-10-12）
                        _context.RecordCreatedOther(createdObj.GetType().Name, createdObj.GetInstanceID());
                    }

                    instance = obj;
                    break;
            }

            ApplyNewObjectInitializer(newObj, instance);
            return instance;
        }

        /// <summary>
        /// 'new T(...) { ... }' 的初始化器（2026-09 collection-initializer 批次，C# 语义）：
        /// - ObjectProperties 非空：对象初始化器，逐属性赋值（ReflectionHelper.SetProperty，
        ///   Unity 对象走 SerializedObject 通道）
        /// - Initializer 非空：集合初始化器——要求实例实现 IEnumerable 且有 Add 重载
        ///   （C# 规范判定法）；元素是二元 ArrayLiteral 时调用 Add(k, v)（字典形态），
        ///   否则 Add(item)。混用两种元素在 AstBuilder 已静态报错。
        /// </summary>
        private void ApplyNewObjectInitializer(NewObjectExpression newObj, object instance)
        {
            if (newObj.ObjectProperties != null)
            {
                foreach (var (key, valueExpr) in newObj.ObjectProperties)
                {
                    var value = EvaluateExpression(valueExpr);
                    if (!ReflectionHelper.SetProperty(instance, key, value))
                    {
                        throw new ScriptRuntimeException(valueExpr.Line, valueExpr.Column,
                            $"Object initializer failed: no writable property or field '{key}' on '{instance.GetType().Name}'");
                    }
                }
                return;
            }

            if (newObj.Initializer == null || newObj.Initializer.Count == 0) return;

            var type = instance.GetType();
            if (!(instance is System.Collections.IEnumerable) ||
                type.GetMethod("Add") == null)
            {
                throw new ScriptRuntimeException(newObj.Line, newObj.Column,
                    $"Cannot use a collection initializer on '{type.Name}': the type must implement IEnumerable and expose an Add method (C# collection-initializer rule)");
            }

            foreach (var element in newObj.Initializer)
            {
                if (element is ArrayLiteralExpression pair && pair.Elements.Count == 2)
                {
                    var key = EvaluateExpression(pair.Elements[0]);
                    var val = EvaluateExpression(pair.Elements[1]);
                    ReflectionHelper.InvokeMethod(instance, "Add", new[] { key, val }, null, _context.Usings);
                }
                else
                {
                    var item = EvaluateExpression(element);
                    ReflectionHelper.InvokeMethod(instance, "Add", new[] { item }, null, _context.Usings);
                }
            }
        }

        private object EvaluateIndexer(IndexerExpression indexer)
        {
            var target = EvaluateExpression(indexer.Target);

            // ?[ 条件索引（2026-10）：target 为 null 时短路返回 null，索引表达式不求值
            //（C# 语义：x?[i++] 在 x 为 null 时 i++ 不执行）
            if (target == null && indexer.IsConditional) return null;

            var index = EvaluateExpression(indexer.Index);

            if (target == null)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    "NullReferenceException: Cannot index into a null reference");
            }

            if (index == null)
            {
                throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                    "NullReferenceException: Index expression evaluated to null");
            }

            // 数组/列表索引
            if (target is IList list && index is int idx)
            {
                if (idx < 0 || idx >= list.Count)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                        $"Index was outside the bounds of the array: {idx}");
                return list[idx];
            }

            // 字符串索引：产出 System.Char（2026-10 批次二）——此前单字符 String 使
            // s[0]=='a' 静默 False、(int)s[0] 失败；char→数值隐式转换见 TryBuiltinConversion
            if (target is string str && index is int strIdx)
            {
                if (strIdx < 0 || strIdx >= str.Length)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                        $"Index was outside the bounds of the string: {strIdx}");
                return str[strIdx];
            }

            // 字典索引
            if (target is IDictionary dict)
            {
                ThrowIfDictionaryKeyMissing(dict, index, indexer);
                return dict[index];
            }

            // 自定义 this[] 反射兜底（jObj["key"] 等自定义索引器类型；不支持时由其抛出终结错误）
            return ReadCustomIndexerValue(target, index, indexer);
        }


        // NU-5（run3g/h 两轮复踩）：'Double' 不在 2022.3 的 SerializedPropertyType 成员表
        //（Unity 6 才加入；本引擎 double 字段以 Float 暴露、写值走 floatValue/Convert.ToSingle）
        //——点名跨版本陷阱，省 agent 一轮试错。两个枚举报错站点共用
        private static string CrossVersionEnumHint(Type enumType, string member) =>
            enumType.Name == "SerializedPropertyType" && member == "Double"
                ? " Unity 2022.3 exposes double fields as Float — compare against Float " +
                  "and read/write via floatValue (PropUtils converts doubles automatically)."
                : "";
        #endregion
    }
}