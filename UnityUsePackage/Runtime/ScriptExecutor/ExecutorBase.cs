using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;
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
    public abstract class ExecutorBase
    {
        /// <summary>
        /// 受保护的执行上下文
        /// </summary>
        protected ExecutionContext _context;

        #region Expression Evaluation

        /// <summary>
        /// 评估表达式
        /// </summary>
        protected object EvaluateExpression(Expression expr)
        {
            if (expr == null) return null;

            switch (expr)
            {
                case LiteralExpression literal:
                    return literal.Value;

                case IdentifierExpression ident:
                    return ResolveIdentifier(ident);

                case BinaryExpression binary:
                    return EvaluateBinaryExpression(binary);

                case UnaryExpression unary:
                    return EvaluateUnaryExpression(unary);

                case IncrementExpression increment:
                    return EvaluateIncrementExpression(increment);

                case MemberAccessExpression memberAccess:
                    return EvaluateMemberAccess(memberAccess);

                case MethodCallExpression methodCall:
                    return EvaluateMethodCall(methodCall);

                case NewObjectExpression newObj:
                    return EvaluateNewObject(newObj);

                case IndexerExpression indexer:
                    return EvaluateIndexer(indexer);

                case ParenthesizedExpression paren:
                    return EvaluateExpression(paren.Expression);

                case ConditionalExpression conditional:
                    return EvaluateConditionalExpression(conditional);

                case AsExpression asExpr:
                    return EvaluateAsExpression(asExpr);

                case ArrayLiteralExpression arrayLiteral:
                    return EvaluateArrayLiteral(arrayLiteral);

                case InterpolatedStringExpression interpolated:
                    return EvaluateInterpolatedString(interpolated);

                case ObjectLiteralExpression objectLiteral:
                    return EvaluateObjectLiteral(objectLiteral);

                default:
                    return null;
            }
        }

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
            var (resolvedType, remainingMember) = TryResolveQualifiedType(memberAccess);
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
            try
            {
                target = EvaluateExpression(memberAccess.Target);
            }
            catch (ScriptRuntimeException ex)
            {
                // 只有当目标可能是命名空间前缀时才返回 null
                // 命名空间通常以大写字母开头（如 UnityEngine, UnityEditor）
                if (memberAccess.Target is IdentifierExpression ident && IsPotentialNamespace(ident.Name))
                {
                    // 可能是命名空间前缀，返回 null 让后续处理
                    return null;
                }
                // 否则重新抛出异常（真正的未定义变量错误）
                throw;
            }

            if (target == null)
            {
                return null;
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
            // 对于 Unity 对象，优先使用 SerializedObject 方式（支持私有序列化字段）
            if (target is UnityEngine.Object unityObj)
            {
                if (EditorPropertyHelper.TryGetProperty(unityObj, memberAccess.MemberName, out var editorValue))
                {
                    return editorValue;
                }
                // 失败则回退到反射
            }
            return ReflectionHelper.GetProperty(target, memberAccess.MemberName);
        }

        /// <summary>
        /// 检查标识符是否可能是命名空间前缀
        /// 命名空间通常以大写字母开头（如 UnityEngine, UnityEditor, System）
        /// 或者是已知的常见命名空间前缀
        /// </summary>
        private bool IsPotentialNamespace(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;

            // 检查是否以大写字母开头（PascalCase，常见于命名空间）
            if (char.IsUpper(name[0]))
            {
                // 排除常见的变量命名模式
                // 小写开头的驼峰命名通常是变量（如 gameObject, transform）
                return true;
            }

            // 常见的命名空间前缀（可以扩展）
            var knownNamespacePrefixes = new HashSet<string>(StringComparer.Ordinal)
            {
                "UnityEngine", "UnityEditor", "UnityUse", "System", "Microsoft",
                "UnityEngine.ProBuilder", "UnityEngine.SceneManagement", "UnityEngine.UI"
            };

            return knownNamespacePrefixes.Contains(name);
        }

        /// <summary>
        /// 尝试将成员访问链解析为完全限定类型名
        /// 返回 (解析到的类型, 剩余的成员名)
        /// 例如: UnityEngine.SceneManagement.SceneManager.GetActiveScene -> (SceneManager, "GetActiveScene")
        /// </summary>
        private (Type type, string remainingMember) TryResolveQualifiedType(MemberAccessExpression memberAccess)
        {
            var parts = new List<string>();
            CollectMemberAccessParts(memberAccess, parts);

            if (parts.Count < 2)
            {
                return (null, null);
            }

            // 如果第一个部分是已知的变量或内置变量，这不是类型限定名
            var firstName = parts[0];
            if (_context.TryGetVariable(firstName, out _) || _context.BuiltinVariables.ContainsKey(firstName))
            {
                return (null, null);
            }

            // 尝试从最长路径开始匹配（包括最后一个成员）
            // 然后逐步缩短，直到找到类型
            for (int i = 0; i < parts.Count; i++)
            {
                var typeNameParts = parts.Skip(i).ToList();

                // 尝试完整路径作为类型（用于嵌套类型）
                var fullTypeName = string.Join(".", typeNameParts);
                var resolvedType = ReflectionHelper.ResolveType(fullTypeName, _context.Usings);
                if (resolvedType != null)
                {
                    return (resolvedType, null);
                }

                // 尝试去掉最后一个部分作为类型，最后一个部分作为成员
                if (typeNameParts.Count > 1)
                {
                    var typeName = string.Join(".", typeNameParts.Take(typeNameParts.Count - 1));
                    var memberName = typeNameParts[typeNameParts.Count - 1];
                    resolvedType = ReflectionHelper.ResolveType(typeName, _context.Usings);
                    if (resolvedType != null)
                    {
                        return (resolvedType, memberName);
                    }
                }
            }

            return (null, null);
        }

        /// <summary>
        /// 递归收集成员访问链的所有部分
        /// </summary>
        private void CollectMemberAccessParts(MemberAccessExpression memberAccess, List<string> parts)
        {
            // 先处理目标
            if (memberAccess.Target is IdentifierExpression ident)
            {
                parts.Add(ident.Name);
            }
            else if (memberAccess.Target is MemberAccessExpression nestedAccess)
            {
                CollectMemberAccessParts(nestedAccess, parts);
            }
            else
            {
                // 无法解析的目标类型
                parts.Clear();
                return;
            }

            // 添加当前成员名
            parts.Add(memberAccess.MemberName);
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
                if (globalResult != null)
                {
                    return globalResult;
                }
            }

            // 静态方法调用
            if (target is TypeReference typeRef)
            {
                return BuiltinFunctions.InvokeStaticMethod(typeRef.Type.Name, methodCall.MethodName, args, methodCall.TypeArgument);
            }

            if (target is StaticMemberReference staticRef)
            {
                return BuiltinFunctions.InvokeStaticMethod(staticRef.Type.Name, methodCall.MethodName, args, methodCall.TypeArgument);
            }

            // 实例方法调用
            if (target != null)
            {
                // 特殊处理 Unity 组件方法
                if (target is GameObject go)
                {
                    return InvokeGameObjectMethod(go, methodCall.MethodName, args, methodCall.TypeArgument);
                }

                if (target is Component comp)
                {
                    return InvokeComponentMethod(comp, methodCall.MethodName, args, methodCall.TypeArgument);
                }

                // 通用反射调用
                return ReflectionHelper.InvokeMethod(target, methodCall.MethodName, args, methodCall.TypeArgument);
            }

            return null;
        }

        protected object InvokeGameObjectMethod(GameObject go, string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "SetActive":
                    if (args.Length > 0 && args[0] is bool active)
                    {
                        go.SetActive(active);
                    }
                    return null;

                case "AddComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null && typeof(Component).IsAssignableFrom(type))
                        {
                            if (_context.CheckObjectCreateLimit())
                            {
                                throw new ScriptRuntimeException(0, 0, "Object creation limit exceeded");
                            }
#if UNITY_EDITOR
                            // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                            if (!Application.isPlaying)
                            {
                                return UnityEditor.Undo.AddComponent(go, type);
                            }
#endif
                            return go.AddComponent(type);
                        }
                    }
                    return null;

                case "GetComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return go.GetComponent(type);
                        }
                    }
                    return null;

                case "GetComponents":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return go.GetComponents(type);
                        }
                    }
                    return null;

                case "GetComponentInChildren":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return go.GetComponentInChildren(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentsInChildren":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return go.GetComponentsInChildren(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return go.GetComponentInParent(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentsInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return go.GetComponentsInParent(type, includeInactive);
                        }
                    }
                    return null;

                case "Find":
                    if (args.Length > 0 && args[0] is string name)
                    {
                        return go.transform.Find(name)?.gameObject;
                    }
                    return null;

                case "SendMessage":
                    if (args.Length > 0)
                    {
                        go.SendMessage(args[0]?.ToString(), args.Length > 1 ? args[1] : null);
                    }
                    return null;
            }

            // 通用反射
            return ReflectionHelper.InvokeMethod(go, methodName, args, typeArgument);
        }

        protected object InvokeComponentMethod(Component comp, string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "GetComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return comp.GetComponent(type);
                        }
                    }
                    return null;

                case "AddComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null && typeof(Component).IsAssignableFrom(type))
                        {
                            if (_context.CheckObjectCreateLimit())
                            {
                                throw new ScriptRuntimeException(0, 0, "Object creation limit exceeded");
                            }
#if UNITY_EDITOR
                            // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                            if (!Application.isPlaying)
                            {
                                return UnityEditor.Undo.AddComponent(comp.gameObject, type);
                            }
#endif
                            return comp.gameObject.AddComponent(type);
                        }
                    }
                    return null;

                case "GetComponents":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return comp.GetComponents(type);
                        }
                    }
                    return null;

                case "GetComponentInChildren":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return comp.GetComponentInChildren(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentsInChildren":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return comp.GetComponentsInChildren(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return comp.GetComponentInParent(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentsInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return comp.GetComponentsInParent(type, includeInactive);
                        }
                    }
                    return null;
            }

            return ReflectionHelper.InvokeMethod(comp, methodName, args, typeArgument);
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

            // 字典索引
            if (target is IDictionary dict)
            {
                if (!dict.Contains(index))
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                        $"The given key '{index}' was not present in the dictionary");
                return dict[index];
            }

            // 字符串索引
            if (target is string str && index is int strIdx)
            {
                if (strIdx < 0 || strIdx >= str.Length)
                    throw new ScriptRuntimeException(indexer.Line, indexer.Column,
                        $"Index was outside the bounds of the string: {strIdx}");
                return str[strIdx].ToString();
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
                        // 对于 Unity 对象，优先使用 SerializedObject 方式（支持 Undo 和私有字段）
                        if (targetObj is UnityEngine.Object unityObj)
                        {
                            if (EditorPropertyHelper.TrySetProperty(unityObj, memberAccess.MemberName, value))
                            {
                                break; // 成功，跳过反射
                            }
                            // 失败则回退到反射（可能属性不在序列化中）
                        }
                        ReflectionHelper.SetProperty(targetObj, memberAccess.MemberName, value);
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
                            list[idx] = value;
                        }
                        else if (listObj is IDictionary dict && indexObj is string key)
                        {
                            dict[key] = value;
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
