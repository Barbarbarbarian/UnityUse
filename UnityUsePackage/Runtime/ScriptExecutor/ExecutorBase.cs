using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityUse.Editor;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Ast.Visitors;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 类型引用（用于静态成员访问）
    /// </summary>
    public class TypeReference
    {
        public Type Type { get; }

        public TypeReference(Type type)
        {
            Type = type;
        }
    }

    /// <summary>
    /// 静态成员引用
    /// </summary>
    public class StaticMemberReference
    {
        public Type Type { get; }
        public string MemberName { get; }

        public StaticMemberReference(Type type, string memberName)
        {
            Type = type;
            MemberName = memberName;
        }
    }

    /// <summary>
    /// 执行器基类 - 包含共享的表达式求值和辅助方法
    /// </summary>
    public abstract class ExecutorBase : IExpressionVisitor<object>
    {
        /// <summary>
        /// 受保护的执行上下文
        /// </summary>
        protected ExecutionContext _context;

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

        public object VisitParenthesized(ParenthesizedExpression expr) => EvaluateExpression(expr.Expression);

        public object VisitConditional(ConditionalExpression expr) => EvaluateConditionalExpression(expr);

        public object VisitAs(AsExpression expr) => EvaluateAsExpression(expr);

        public object VisitCast(CastExpression expr) => EvaluateCastExpression(expr);

        public object VisitArrayLiteral(ArrayLiteralExpression expr) => EvaluateArrayLiteral(expr);

        public object VisitNewArray(NewArrayExpression expr) => EvaluateNewArray(expr);

        public object VisitInterpolatedString(InterpolatedStringExpression expr) => EvaluateInterpolatedString(expr);

        public object VisitObjectLiteral(ObjectLiteralExpression expr) => EvaluateObjectLiteral(expr);

        public object VisitAssignment(AssignmentExpression expr)
        {
            var value = EvaluateExpression(expr.Value);
            AssignValue(expr.Target, value);
            return value;
        }

        #endregion

        protected object ResolveIdentifier(IdentifierExpression ident)
        {
            var name = ident.Name;

            // 1. 用户变量（从当前作用域向上查找）
            if (_context.TryGetVariable(name, out var value))
            {
                return value;
            }

            // 2. 预定义变量
            if (_context.BuiltinVariables.TryGetValue(name, out var builtinValue))
            {
                return builtinValue;
            }

            // 3. 尝试解析为类型（支持 using 命名空间）
            var type = ReflectionHelper.ResolveType(name, _context.Usings);
            if (type != null)
            {
                return new TypeReference(type);
            }

            // 4. 无法解析，抛出异常
            throw new ScriptRuntimeException(
                ident.Line,
                ident.Column,
                $"Use of undeclared variable: '{name}'"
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
                return null;
            }

            // 如果类型兼容则返回值，否则返回 null
            if (targetType.IsAssignableFrom(value.GetType()))
            {
                return value;
            }

            return null;
        }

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
                    $"Cannot resolve type '{castExpr.TypeName}'");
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
            var list = new List<object>();
            foreach (var element in arrayLiteral.Elements)
            {
                var value = EvaluateExpression(element);
                list.Add(value);
            }
            return list;
        }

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
                    $"Cannot resolve type '{newArray.ElementTypeName}'");
            }

            // 2. 计算数组大小
            var sizeValue = EvaluateExpression(newArray.SizeExpression);
            if (sizeValue == null)
            {
                throw new ScriptRuntimeException(newArray.Line, newArray.Column,
                    "Array size expression evaluated to null");
            }

            int size;
            try
            {
                size = Convert.ToInt32(sizeValue);
            }
            catch (Exception)
            {
                throw new ScriptRuntimeException(newArray.Line, newArray.Column,
                    $"Array size must be convertible to int, got '{sizeValue.GetType().Name}'");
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
                    var initValue = EvaluateExpression(newArray.Initializers[i]);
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
            }

            var right = EvaluateExpression(binary.Right);
            switch (binary.Operator)
            {
                case TokenType.Plus:
                    if (left is string str1) return str1 + right?.ToString();
                    RequireNumber(left, binary.Line, binary.Column, "+ operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "+ operator (right operand)");
                    if (left is float || right is float) return ToFloat(left) + ToFloat(right);
                    return ToInt(left) + ToInt(right);

                case TokenType.Minus:
                    RequireNumber(left, binary.Line, binary.Column, "- operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "- operator (right operand)");
                    if (left is float || right is float) return ToFloat(left) - ToFloat(right);
                    return ToInt(left) - ToInt(right);

                case TokenType.Asterisk:
                    RequireNumber(left, binary.Line, binary.Column, "* operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "* operator (right operand)");
                    if (left is float || right is float) return ToFloat(left) * ToFloat(right);
                    return ToInt(left) * ToInt(right);

                case TokenType.Slash:
                    RequireNumber(left, binary.Line, binary.Column, "/ operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "/ operator (right operand)");
                    if (left is float || right is float) return ToFloat(left) / ToFloat(right);
                    return ToInt(left) / ToInt(right);

                case TokenType.Percent:
                    RequireNumber(left, binary.Line, binary.Column, "% operator (left operand)");
                    RequireNumber(right, binary.Line, binary.Column, "% operator (right operand)");
                    if (left is float || right is float) return ToFloat(left) % ToFloat(right);
                    return ToInt(left) % ToInt(right);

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

        private object EvaluateUnaryExpression(UnaryExpression unary)
        {
            var operand = EvaluateExpression(unary.Operand);

            switch (unary.Operator)
            {
                case TokenType.Minus:
                    RequireNumber(operand, unary.Line, unary.Column, "- operator");
                    if (operand is float f) return -f;
                    return -ToInt(operand);

                case TokenType.Bang:
                    return !RequireBool(operand, unary.Line, unary.Column, "! operator");
            }

            return operand;
        }

        private object EvaluateIncrementExpression(IncrementExpression increment)
        {
            // 获取当前值
            var currentValue = EvaluateExpression(increment.Operand);
            var isFloat = currentValue is float;
            var currentNum = isFloat ? (float)currentValue : ToInt(currentValue);

            // 计算新值
            object newValue;
            if (increment.Operator == TokenType.PlusPlus)
            {
                newValue = isFloat ? currentNum + 1f : (object)(ToInt(currentValue) + 1);
            }
            else // MinusMinus
            {
                newValue = isFloat ? currentNum - 1f : (object)(ToInt(currentValue) - 1);
            }

            // 赋值
            AssignValue(increment.Operand, newValue);

            // 前缀返回新值，后缀返回旧值
            return increment.IsPrefix ? newValue : currentValue;
        }

        private object EvaluateMemberAccess(MemberAccessExpression memberAccess)
        {
            object target;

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
                    // 先尝试获取静态属性值
                    var prop = resolvedType.GetProperty(remainingMember,
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (prop != null)
                    {
                        return prop.GetValue(null);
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
            ScriptRuntimeException? caughtException = null;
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
                if (memberAccess.Target is IdentifierExpression ident && ReflectionHelper.IsPotentialNamespace(ident.Name))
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

                    // 无法解析为类型，抛出更准确的错误
                    throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                        $"Cannot resolve '{GetMemberAccessFirstIdentifier(memberAccess)}' - it is neither a variable, type, nor known namespace. " +
                        $"Try using the fully qualified name (e.g. 'Namespace.ClassName') or add a 'using' directive.");
                }

                throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                    $"Null reference: Cannot access member '{memberAccess.MemberName}' on a null object");
            }

            // 类型引用（静态成员访问）
            if (target is TypeReference typeRef)
            {
                // 尝试获取静态属性
                var prop = typeRef.Type.GetProperty(memberAccess.MemberName,
                    BindingFlags.Public | BindingFlags.Static);
                if (prop != null)
                {
                    return prop.GetValue(null);
                }

                // 尝试获取静态字段（包括枚举值）
                var field = typeRef.Type.GetField(memberAccess.MemberName,
                    BindingFlags.Public | BindingFlags.Static);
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
            }

            // 普通成员访问
            // 仅编辑器非 Play 模式：使用 SerializedObject 方式（支持私有序列化字段）
#if UNITY_EDITOR
            if (!Application.isPlaying && target is UnityEngine.Object unityObj)
            {
                if (PropUtils.TryGetProperty(unityObj, memberAccess.MemberName, out var editorValue))
                {
                    return editorValue;
                }
            }
#endif
            var memberValue = ReflectionHelper.GetProperty(target, memberAccess.MemberName);
            if (memberValue != null)
                return memberValue;

            // 反射未找到成员，检查是否为不可访问的成员（私有字段/属性）
            if (target != null && ReflectionHelper.HasNonPublicMember(target.GetType(), memberAccess.MemberName))
            {
                throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                    $"Cannot access member '{memberAccess.MemberName}' on {target.GetType().Name}. " +
                    $"Use PropUtils.GetProperty/SetProperty for serialized private fields.");
            }
            return null;
        }

        private object EvaluateMethodCall(MethodCallExpression methodCall)
        {
            object[] args = new object[methodCall.Arguments.Count];
            for (int i = 0; i < methodCall.Arguments.Count; i++)
            {
                args[i] = EvaluateExpression(methodCall.Arguments[i]);
            }

            object target = null;

            if (methodCall.Target != null)
            {
                target = EvaluateExpression(methodCall.Target);
            }

            // 全局方法
            if (target == null)
            {
                var globalResult = BuiltinFunctions.InvokeGlobalMethod(_context, methodCall.MethodName, args, methodCall.TypeArgument);
                if (!object.ReferenceEquals(globalResult, BuiltinFunctions.MethodNotHandled))
                {
                    return globalResult;
                }

                // 回退到 UnityEngine.Object 的静态方法（FindObjectOfType、Instantiate、Destroy 等）
                var objResult = BuiltinFunctions.InvokeStaticMethod(
                    typeof(UnityEngine.Object), methodCall.MethodName, args, methodCall.TypeArgument);
                if (!object.ReferenceEquals(objResult, BuiltinFunctions.MethodNotHandled))
                {
                    return objResult;
                }
            }

            // 静态方法调用
            if (target is TypeReference typeRef)
            {
                return BuiltinFunctions.InvokeStaticMethod(typeRef.Type, methodCall.MethodName, args, methodCall.TypeArgument);
            }

            if (target is StaticMemberReference staticRef)
            {
                return BuiltinFunctions.InvokeStaticMethod(staticRef.Type, methodCall.MethodName, args, methodCall.TypeArgument);
            }

            // 实例方法调用
            if (target != null)
            {
                // 特殊处理 Unity 组件方法
                if (target is GameObject go)
                {
                    return UnityMethodInvoker.InvokeGameObjectMethod(go, methodCall.MethodName, args, methodCall.TypeArgument, _context);
                }

                if (target is Component comp)
                {
                    return UnityMethodInvoker.InvokeComponentMethod(comp, methodCall.MethodName, args, methodCall.TypeArgument, _context);
                }

                // 通用反射调用
                return ReflectionHelper.InvokeMethod(target, methodCall.MethodName, args, methodCall.TypeArgument, _context.Usings);
            }

            // 找不到方法时抛出异常
            throw new ScriptRuntimeException(methodCall.Line, methodCall.Column,
                $"Cannot find method '{methodCall.MethodName}'");
        }

        protected object EvaluateNewObject(NewObjectExpression newObj)
        {
            if (_context.CheckObjectCreateLimit())
            {
                throw new ScriptRuntimeException(newObj.Line, newObj.Column,
                    "Object creation limit exceeded");
            }

            var args = new object[newObj.Arguments.Count];
            for (int i = 0; i < newObj.Arguments.Count; i++)
            {
                args[i] = EvaluateExpression(newObj.Arguments[i]);
            }

            var typeName = newObj.TypeName;

            // 特殊处理 Unity 类型
            switch (typeName)
            {
                case "GameObject":
                    var go = args.Length > 0 && args[0] is string name
                        ? new GameObject(name)
                        : new GameObject();
                    _context.Result.objects.Add(new ScriptObjectInfo
                    {
                        name = go.name,
                        path = GetGameObjectPath(go),
                        instance_id = go.GetInstanceID()
                    });
                    return go;

                case "Vector3":
                    return new Vector3(
                        args.Length > 0 ? ToFloat(args[0]) : 0,
                        args.Length > 1 ? ToFloat(args[1]) : 0,
                        args.Length > 2 ? ToFloat(args[2]) : 0);

                case "Vector2":
                    return new Vector2(
                        args.Length > 0 ? ToFloat(args[0]) : 0,
                        args.Length > 1 ? ToFloat(args[1]) : 0);

                case "Quaternion":
                    return new Quaternion(
                        args.Length > 0 ? ToFloat(args[0]) : 0,
                        args.Length > 1 ? ToFloat(args[1]) : 0,
                        args.Length > 2 ? ToFloat(args[2]) : 0,
                        args.Length > 3 ? ToFloat(args[3]) : 1);

                case "Color":
                    return new Color(
                        args.Length > 0 ? ToFloat(args[0]) : 1,
                        args.Length > 1 ? ToFloat(args[1]) : 1,
                        args.Length > 2 ? ToFloat(args[2]) : 1,
                        args.Length > 3 ? ToFloat(args[3]) : 1);
            }

            // 通用对象创建
            var obj = ReflectionHelper.CreateInstance(typeName, args, _context.Usings);

            if (obj is GameObject createdGo)
            {
                _context.Result.objects.Add(new ScriptObjectInfo
                {
                    name = createdGo.name,
                    path = GetGameObjectPath(createdGo),
                    instance_id = createdGo.GetInstanceID()
                });
            }

            return obj;
        }

        private object EvaluateIndexer(IndexerExpression indexer)
        {
            var target = EvaluateExpression(indexer.Target);
            var index = EvaluateExpression(indexer.Index);

            if (target == null || index == null) return null;

            // 数组/列表索引
            if (target is IList list && index is int idx)
            {
                if (idx < 0 || idx >= list.Count)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                        $"Index was outside the bounds of the array: {idx}");
                return list[idx];
            }

            // 字符串索引
            if (target is string str && index is int strIdx)
            {
                if (strIdx < 0 || strIdx >= str.Length)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                        $"Index was outside the bounds of the string: {strIdx}");
                return str[strIdx].ToString();
            }

            // 字典索引
            if (target is IDictionary dict)
            {
                return dict[index];
            }

            return null;
        }

        #endregion

        #region Assignment

        /// <summary>
        /// 赋值操作
        /// </summary>
        protected void AssignValue(Expression target, object value)
        {
            switch (target)
            {
                case IdentifierExpression ident:
                    // 变量赋值 - 变量必须已声明
                    if (_context.SetVariable(ident.Name, value))
                    {
                        // 赋值成功
                    }
                    else if (_context.BuiltinVariables.ContainsKey(ident.Name))
                    {
                        _context.BuiltinVariables[ident.Name] = value;
                    }
                    else
                    {
                        // 变量未声明，报错
                        throw new ScriptRuntimeException(ident.Line, ident.Column,
                            $"Variable '{ident.Name}' is not declared. Use 'var {ident.Name} = ...' to declare it first.");
                    }
                    break;

                case MemberAccessExpression memberAccess:
                    // 成员赋值
                    var targetObj = EvaluateExpression(memberAccess.Target);
                    if (targetObj != null)
                    {
                        bool memberSet = false;
#if UNITY_EDITOR
                        // 仅编辑器非 Play 模式：使用 SerializedObject（支持 Undo 和持久化）
                        if (!Application.isPlaying && targetObj is UnityEngine.Object unityObj)
                        {
                            memberSet = PropUtils.SetProperty(unityObj, memberAccess.MemberName, value);
                        }
#endif
                        if (!memberSet)
                            memberSet = ReflectionHelper.SetProperty(targetObj, memberAccess.MemberName, value);

                        if (!memberSet && ReflectionHelper.HasNonPublicMember(targetObj.GetType(), memberAccess.MemberName))
                        {
                            throw new ScriptRuntimeException(memberAccess.Line, memberAccess.Column,
                                $"Cannot access member '{memberAccess.MemberName}' on {targetObj.GetType().Name}. " +
                                $"Use PropUtils.GetProperty/SetProperty for serialized private fields.");
                        }
                    }
                    break;

                case IndexerExpression indexer:
                    // 索引器赋值
                    var listObj = EvaluateExpression(indexer.Target);
                    var indexObj = EvaluateExpression(indexer.Index);
                    if (listObj != null && indexObj != null)
                    {
                        if (listObj is IList list && indexObj is int idx)
                        {
                            bool assigned = false;
#if UNITY_EDITOR
                            // 编辑器非 Play 模式下，obj.Field[index] 形式走 SerializedObject（支持 Undo 和持久化）
                            if (!Application.isPlaying && indexer.Target is MemberAccessExpression ma)
                            {
                                var owner = EvaluateExpression(ma.Target);
                                if (owner is UnityEngine.Object uObj)
                                {
                                    assigned = PropUtils.TrySetArrayElement(uObj, ma.MemberName, idx, value);
                                }
                            }
#endif
                            if (!assigned)
                                list[idx] = value;
                        }
                        else if (listObj is IDictionary dict)
                        {
                            dict[indexObj] = value;
                        }
                    }
                    break;

                default:
                    throw new ScriptRuntimeException(target.Line, target.Column,
                        "Invalid assignment target");
            }
        }

        #endregion

        #region Helpers

        protected bool IsTruthy(object value)
        {
            if (value is bool b) return b;
            return false;  // null 或非 bool 类型视为 false（向后兼容，实际条件判断会先调用 RequireBool）
        }

        /// <summary>
        /// 要求值为 bool 类型，否则抛出异常
        /// 支持 Unity 对象的隐式 bool 转换（与 C# 行为一致）
        /// </summary>
        protected bool RequireBool(object value, int line, int column, string context = "condition")
        {
            if (value is bool b) return b;

            // null 值视为 false（与 C# 中 Unity 对象的隐式 bool 转换行为一致）
            if (value == null)
            {
                return false;
            }

            // 支持 Unity 对象的隐式 bool 转换
            // UnityEngine.Object 有 implicit operator bool，会检查对象是否存在
            if (value is UnityEngine.Object unityObj)
            {
                return unityObj != null;  // 使用 Unity 的 == 运算符处理"假 null"
            }

            var typeName = value?.GetType().Name ?? "null";
            throw new ScriptRuntimeException(line, column,
                $"Cannot implicitly convert '{typeName}' to 'bool' in {context}");
        }

        /// <summary>
        /// Unity 对象的相等性比较，处理 Unity 的特殊 null 检查逻辑
        /// </summary>
        private bool UnityEquals(object left, object right)
        {
            // 两者都是 null（包括 Unity 的"假 null"）
            if (left is UnityEngine.Object leftUnity && right is UnityEngine.Object rightUnity)
            {
                // 使用 Unity 的 == 运算符
                return leftUnity == rightUnity;
            }

            // 左边是 Unity 对象，右边是 null
            if (left is UnityEngine.Object leftObj)
            {
                // 使用 Unity 的 == 运算符处理 null 比较
                if (right == null)
                {
                    return leftObj == null;
                }
                return leftObj == right as UnityEngine.Object;
            }

            // 右边是 Unity 对象，左边是 null
            if (right is UnityEngine.Object rightObj)
            {
                if (left == null)
                {
                    return rightObj == null;
                }
                return rightObj == left as UnityEngine.Object;
            }

            // 非 Unity 对象使用标准比较
            return Equals(left, right);
        }

        protected int ToInt(object value)
        {
            if (value is int i) return i;
            if (value is float f) return (int)f;
            return 0;
        }

        protected float ToFloat(object value)
        {
            if (value is float f) return f;
            if (value is int i) return i;
            return 0f;
        }

        /// <summary>
        /// 要求值为数值类型，否则抛出异常
        /// </summary>
        protected void RequireNumber(object value, int line, int column, string context)
        {
            if (value is int || value is float) return;
            var typeName = value?.GetType().Name ?? "null";
            throw new ScriptRuntimeException(line, column,
                $"Cannot apply operator to '{typeName}' in {context}");
        }

        protected string GetGameObjectPath(GameObject go)
        {
            if (go == null) return string.Empty;

            var path = go.name;
            var current = go.transform.parent;

            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }

            return path;
        }

        #endregion

        #region Statement Execution (Shared)

        /// <summary>
        /// 执行 using 语句
        /// </summary>
        protected void ExecuteUsingStatement(UsingStatement stmt)
        {
            if (!_context.Usings.Contains(stmt.Namespace))
            {
                _context.Usings.Add(stmt.Namespace);
            }
        }

        /// <summary>
        /// 执行变量声明语句
        /// </summary>
        protected void ExecuteVarDeclaration(VarDeclaration stmt)
        {
            // 检查是否在当前作用域重复声明（同级作用域）
            if (_context.IsVariableDeclaredInCurrentScope(stmt.Name))
            {
                throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                    $"Variable '{stmt.Name}' is already declared in the current scope.");
            }

            // 检查是否在父作用域已声明（子作用域不能隐藏父作用域变量）
            if (_context.IsVariableDeclaredInParentScopes(stmt.Name))
            {
                throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                    $"Variable '{stmt.Name}' is already declared in an outer scope and cannot be redeclared.");
            }

            object value = null;
            if (stmt.Initializer != null)
            {
                value = EvaluateExpression(stmt.Initializer);
            }

            _context.DeclareVariable(stmt.Name, value);
        }

        /// <summary>
        /// 执行赋值语句
        /// </summary>
        protected void ExecuteAssignment(Assignment stmt)
        {
            var value = EvaluateExpression(stmt.Value);
            AssignValue(stmt.Target, value);
        }

        /// <summary>
        /// 执行表达式语句
        /// </summary>
        protected object ExecuteExpressionStatement(ExpressionStatement stmt)
        {
            var value = EvaluateExpression(stmt.Expression);
            _context.Result.return_value = value;
            return value;
        }

        /// <summary>
        /// 执行 if 语句
        /// </summary>
        protected void ExecuteIfStatement(IfStatement stmt, Action<Statement> executeStatement)
        {
            var condition = EvaluateExpression(stmt.Condition);
            var isTrue = RequireBool(condition, stmt.Line, stmt.Column, "if condition");

            if (isTrue)
            {
                executeStatement(stmt.ThenBranch);
            }
            else if (stmt.ElseBranch != null)
            {
                executeStatement(stmt.ElseBranch);
            }
        }

        /// <summary>
        /// 执行 for 语句
        /// </summary>
        protected void ExecuteForStatement(ForStatement stmt, Action<Statement> executeStatement)
        {
            // 进入新作用域（用于初始化、条件和迭代器）
            _context.EnterScope();
            try
            {
                // 初始化
                if (stmt.Initializer != null)
                {
                    executeStatement(stmt.Initializer);
                }

                // 循环
                while (true)
                {
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 条件
                    if (stmt.Condition != null)
                    {
                        var condition = EvaluateExpression(stmt.Condition);
                        if (!RequireBool(condition, stmt.Line, stmt.Column, "for condition")) break;
                    }

                    // 循环体（在新作用域中执行）
                    _context.EnterScope();
                    try
                    {
                        executeStatement(stmt.Body);
                    }
                    catch (BreakException)
                    {
                        break;
                    }
                    catch (ContinueException)
                    {
                        // 继续执行迭代器
                    }
                    finally
                    {
                        _context.ExitScope();
                    }

                    // 迭代器
                    if (stmt.Iterator != null)
                    {
                        executeStatement(stmt.Iterator);
                    }
                }
            }
            finally
            {
                _context.ExitScope();
            }
        }

        /// <summary>
        /// 执行 foreach 语句
        /// </summary>
        protected void ExecuteForEachStatement(ForEachStatement stmt, Action<Statement> executeStatement)
        {
            var iterable = EvaluateExpression(stmt.Iterable);

            if (iterable is System.Collections.IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                {
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 进入新作用域
                    _context.EnterScope();
                    try
                    {
                        // 在当前作用域声明迭代变量
                        _context.DeclareVariable(stmt.VariableName, item);
                        executeStatement(stmt.Body);
                    }
                    catch (BreakException)
                    {
                        break;
                    }
                    catch (ContinueException)
                    {
                        // 继续下一次迭代
                    }
                    finally
                    {
                        _context.ExitScope();
                    }
                }
            }
        }

        /// <summary>
        /// 执行 while 语句
        /// </summary>
        protected void ExecuteWhileStatement(WhileStatement stmt, Action<Statement> executeStatement)
        {
            while (true)
            {
                if (_context.CheckLoopLimit())
                {
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        "Loop iteration limit exceeded");
                }

                var condition = EvaluateExpression(stmt.Condition);
                if (!RequireBool(condition, stmt.Line, stmt.Column, "while condition")) break;

                // 循环体在新作用域中执行
                _context.EnterScope();
                try
                {
                    executeStatement(stmt.Body);
                }
                catch (BreakException)
                {
                    break;
                }
                catch (ContinueException)
                {
                    // 继续下一次循环
                }
                finally
                {
                    _context.ExitScope();
                }
            }
        }

        /// <summary>
        /// 执行 block 语句
        /// </summary>
        protected void ExecuteBlock(BlockStatement block, Action<Statement> executeStatement)
        {
            // 进入新作用域
            _context.EnterScope();
            try
            {
                foreach (var stmt in block.Statements)
                {
                    executeStatement(stmt);
                }
            }
            finally
            {
                _context.ExitScope();
            }
        }

        /// <summary>
        /// 执行 return 语句
        /// </summary>
        protected object ExecuteReturnStatement(ReturnStatement stmt)
        {
            object returnValue = null;
            if (stmt.Value != null)
            {
                returnValue = EvaluateExpression(stmt.Value);
            }
            _context.Result.return_value = returnValue;
            return returnValue;
        }

        #endregion

        #region Helper Methods for MemberAccess

        /// <summary>
        /// 获取成员访问表达式的完整路径（如 "UnityEditor.EditorApplication"）
        /// </summary>
        private static string GetMemberAccessFullPath(MemberAccessExpression memberAccess)
        {
            var parts = new List<string>();
            CollectMemberAccessPath(memberAccess, parts);
            return string.Join(".", parts);
        }

        /// <summary>
        /// 递归收集成员访问路径的各个部分
        /// </summary>
        private static void CollectMemberAccessPath(Expression expr, List<string> parts)
        {
            switch (expr)
            {
                case MemberAccessExpression member:
                    CollectMemberAccessPath(member.Target, parts);
                    parts.Add(member.MemberName);
                    break;
                case IdentifierExpression ident:
                    parts.Add(ident.Name);
                    break;
            }
        }

        /// <summary>
        /// 获取成员访问表达式的第一个标识符名称
        /// </summary>
        private static string GetMemberAccessFirstIdentifier(MemberAccessExpression memberAccess)
        {
            var current = memberAccess.Target;
            while (current is MemberAccessExpression nested)
            {
                current = nested.Target;
            }
            return current is IdentifierExpression ident ? ident.Name : memberAccess.MemberName;
        }

        #endregion

        #region Context Setup (Shared)

        /// <summary>
        /// 设置上下文物体（gameObject 和 transform）
        /// </summary>
        protected void SetupContextObject(string contextObjectPath)
        {
            if (string.IsNullOrEmpty(contextObjectPath)) return;

            var contextObj = GameObject.Find(contextObjectPath);
            if (contextObj != null)
            {
                _context.BuiltinVariables["gameObject"] = contextObj;
                _context.BuiltinVariables["transform"] = contextObj.transform;
            }
        }

        /// <summary>
        /// 初始化执行上下文
        /// </summary>
        protected void InitializeContext(string contextObjectPath)
        {
            _context = new ExecutionContext
            {
                StartTime = DateTime.Now,
                ContextObjectPath = contextObjectPath
            };

            // 应用配置回调（用于 Editor 层注入设置）
            OnContextInitialized?.Invoke(_context);

            SetupContextObject(contextObjectPath);
            BuiltinFunctions.RegisterVariables(_context);
        }

        /// <summary>
        /// 上下文初始化回调（用于外部注入配置）
        /// </summary>
        public static Action<ExecutionContext> OnContextInitialized;

        #endregion

        #region Exception Handling (Shared)

        /// <summary>
        /// 解包异常，获取真实的错误信息和调用栈
        /// </summary>
        protected (string message, string stackTrace) UnwrapException(Exception ex)
        {
            var message = ex.Message;
            var stackTrace = ex.StackTrace;

            // 解包 TargetInvocationException 等包装异常
            var current = ex;
            while (current.InnerException != null)
            {
                current = current.InnerException;
                // 使用内部异常的消息（更具体）
                message = current.Message;
                // 只使用内部异常的调用栈（不合并解释器内部的栈）
                if (!string.IsNullOrEmpty(current.StackTrace))
                {
                    stackTrace = current.StackTrace;
                }
            }

            // 过滤掉解释器内部的调用栈帧
            stackTrace = FilterStackTrace(stackTrace);

            return (message, stackTrace);
        }

        /// <summary>
        /// 过滤掉脚本解释器内部的调用栈帧
        /// </summary>
        protected string FilterStackTrace(string stackTrace)
        {
            if (string.IsNullOrEmpty(stackTrace)) return stackTrace;

            var lines = stackTrace.Split('\n');
            var filtered = new List<string>();

            foreach (var line in lines)
            {
                // 只过滤掉解释器内部的调用栈帧
                if (line.Contains("UnityUse.ScriptExecutor"))
                    continue;
                filtered.Add(line);
            }

            return string.Join("\n", filtered);
        }

        #endregion
    }
}
