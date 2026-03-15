using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// break 控制流异常
    /// </summary>
    internal class BreakException : Exception { }

    /// <summary>
    /// continue 控制流异常
    /// </summary>
    internal class ContinueException : Exception { }

    /// <summary>
    /// return 控制流异常
    /// </summary>
    internal class ReturnException : Exception { }

    /// <summary>
    /// 执行引擎
    /// </summary>
    public class Executor
    {
        private ExecutionContext _context;
        private string[] _sourceLines;

        /// <summary>
        /// 执行 AST 程序
        /// </summary>
        public ScriptResult Execute(Program program, string sourceCode = null, string contextObjectPath = null)
        {
            _context = new ExecutionContext
            {
                StartTime = DateTime.Now,
                ContextObjectPath = contextObjectPath
            };

            // 保存源代码行用于错误上下文显示
            _sourceLines = sourceCode?.Split('\n') ?? Array.Empty<string>();

            // 设置上下文物体
            if (!string.IsNullOrEmpty(contextObjectPath))
            {
                var contextObj = GameObject.Find(contextObjectPath);
                if (contextObj != null)
                {
                    _context.BuiltinVariables["gameObject"] = contextObj;
                    _context.BuiltinVariables["transform"] = contextObj.transform;
                }
            }

            // 注册预定义变量
            BuiltinFunctions.RegisterVariables(_context);

            try
            {
                foreach (var stmt in program.Statements)
                {
                    if (_context.CheckTimeout())
                    {
                        return ScriptResult.Fail(stmt?.Line ?? 0, stmt?.Column ?? 0,
                            "Script execution timeout");
                    }

                    ExecuteStatement(stmt);
                }

                return ScriptResult.Success(_context.Result);
            }
            catch (ReturnException)
            {
                // return 语句正常结束
                return ScriptResult.Success(_context.Result);
            }
            catch (ScriptRuntimeException ex)
            {
                var (message, stackTrace) = UnwrapException(ex);
                var codeContext = GetCodeContext(ex.Line);
                return ScriptResult.Fail(ex.Line, ex.Column, message, code: codeContext, stackTrace: stackTrace);
            }
            catch (Exception ex)
            {
                var (message, stackTrace) = UnwrapException(ex);
                var codeContext = GetCodeContext(_context.CurrentLine);
                return ScriptResult.Fail(_context.CurrentLine, _context.CurrentColumn, $"Runtime error: {message}", code: codeContext, stackTrace: stackTrace);
            }
        }

        /// <summary>
        /// 获取错误位置的代码上下文
        /// </summary>
        private string GetCodeContext(int errorLine)
        {
            if (_sourceLines.Length == 0 || errorLine <= 0 || errorLine > _sourceLines.Length)
                return null;

            var sb = new System.Text.StringBuilder();
            int startLine = Math.Max(1, errorLine - 2);
            int endLine = Math.Min(_sourceLines.Length, errorLine + 2);

            for (int i = startLine; i <= endLine; i++)
            {
                var lineContent = _sourceLines[i - 1];
                // 移除可能的 \r
                lineContent = lineContent.TrimEnd('\r');

                if (i == errorLine)
                {
                    sb.AppendLine($"> {i,3} | {lineContent}  // ← 这里");
                }
                else
                {
                    sb.AppendLine($"  {i,3} | {lineContent}");
                }
            }

            return sb.ToString().TrimEnd();
        }

        #region Statement Execution

        private void ExecuteStatement(Statement stmt)
        {
            if (stmt == null) return;

            // 更新当前执行位置（用于错误报告）
            _context.CurrentLine = stmt.Line;
            _context.CurrentColumn = stmt.Column;

            if (_context.CheckTimeout())
            {
                throw new ScriptRuntimeException(0, 0, "Script execution timeout");
            }

            switch (stmt)
            {
                case VarDeclaration varDecl:
                    ExecuteVarDeclaration(varDecl);
                    break;

                case Assignment assignment:
                    ExecuteAssignment(assignment);
                    break;

                case ExpressionStatement exprStmt:
                    var value = EvaluateExpression(exprStmt.Expression);
                    _context.Result.return_value = value;
                    break;

                case IfStatement ifStmt:
                    ExecuteIfStatement(ifStmt);
                    break;

                case ForStatement forStmt:
                    ExecuteForStatement(forStmt);
                    break;

                case ForEachStatement forEachStmt:
                    ExecuteForEachStatement(forEachStmt);
                    break;

                case WhileStatement whileStmt:
                    ExecuteWhileStatement(whileStmt);
                    break;

                case BlockStatement block:
                    ExecuteBlock(block);
                    break;

                case BreakStatement:
                    throw new BreakException();

                case ContinueStatement:
                    throw new ContinueException();

                case ReturnStatement returnStmt:
                    object returnValue = null;
                    if (returnStmt.Value != null)
                    {
                        returnValue = EvaluateExpression(returnStmt.Value);
                    }
                    _context.Result.return_value = returnValue;
                    throw new ReturnException();
            }
        }

        private void ExecuteVarDeclaration(VarDeclaration stmt)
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

        private void ExecuteAssignment(Assignment stmt)
        {
            var value = EvaluateExpression(stmt.Value);
            AssignValue(stmt.Target, value);
        }

        private void AssignValue(Expression target, object value)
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
                    }
                    break;

                default:
                    throw new ScriptRuntimeException(target.Line, target.Column,
                        "Invalid assignment target");
            }
        }

        private void ExecuteIfStatement(IfStatement stmt)
        {
            var condition = EvaluateExpression(stmt.Condition);
            var isTrue = IsTruthy(condition);

            if (isTrue)
            {
                ExecuteStatement(stmt.ThenBranch);
            }
            else if (stmt.ElseBranch != null)
            {
                ExecuteStatement(stmt.ElseBranch);
            }
        }

        private void ExecuteForStatement(ForStatement stmt)
        {
            // 进入新作用域（用于初始化、条件和迭代器）
            _context.EnterScope();
            try
            {
                // 初始化
                if (stmt.Initializer != null)
                {
                    ExecuteStatement(stmt.Initializer);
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
                        if (!IsTruthy(condition)) break;
                    }

                    // 循环体（在新作用域中执行）
                    _context.EnterScope();
                    try
                    {
                        ExecuteStatement(stmt.Body);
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
                        ExecuteStatement(stmt.Iterator);
                    }
                }
            }
            finally
            {
                _context.ExitScope();
            }
        }

        private void ExecuteForEachStatement(ForEachStatement stmt)
        {
            var iterable = EvaluateExpression(stmt.Iterable);

            if (iterable is IEnumerable enumerable)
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

                        ExecuteStatement(stmt.Body);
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

        private void ExecuteWhileStatement(WhileStatement stmt)
        {
            while (true)
            {
                if (_context.CheckLoopLimit())
                {
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        "Loop iteration limit exceeded");
                }

                var condition = EvaluateExpression(stmt.Condition);
                if (!IsTruthy(condition)) break;

                // 循环体在新作用域中执行
                _context.EnterScope();
                try
                {
                    ExecuteStatement(stmt.Body);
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

        private void ExecuteBlock(BlockStatement block)
        {
            // 进入新作用域
            _context.EnterScope();
            try
            {
                foreach (var stmt in block.Statements)
                {
                    ExecuteStatement(stmt);
                }
            }
            finally
            {
                _context.ExitScope();
            }
        }

        private void ExecuteBlockInLoop(BlockStatement block)
        {
            // 循环体已经在循环语句中进入新作用域，这里不需要再进入
            foreach (var stmt in block.Statements)
            {
                ExecuteStatement(stmt);
            }
        }

        #endregion

        #region Expression Evaluation

        private object EvaluateExpression(Expression expr)
        {
            if (expr == null) return null;

            switch (expr)
            {
                case LiteralExpression literal:
                    return literal.Value;

                case IdentifierExpression ident:
                    return ResolveIdentifier(ident.Name);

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

                case ArrayLiteralExpression arrayLiteral:
                    return EvaluateArrayLiteral(arrayLiteral);

                default:
                    return null;
            }
        }

        private object ResolveIdentifier(string name)
        {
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

            // 3. 尝试解析为类型
            var type = ReflectionHelper.ResolveType(name);
            if (type != null)
            {
                return new TypeReference(type);
            }

            return null;
        }

        /// <summary>
        /// 评估三元条件表达式
        /// </summary>
        private object EvaluateConditionalExpression(ConditionalExpression conditional)
        {
            var conditionValue = EvaluateExpression(conditional.Condition);

            // 短路求值：只评估符合条件的分支
            if (IsTruthy(conditionValue))
            {
                return EvaluateExpression(conditional.TrueExpression);
            }
            else
            {
                return EvaluateExpression(conditional.FalseExpression);
            }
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

        private object EvaluateBinaryExpression(BinaryExpression binary)
        {
            var left = EvaluateExpression(binary.Left);

            // 短路求值
            switch (binary.Operator)
            {
                case TokenType.AmpersandAmpersand:
                    if (!IsTruthy(left)) return false;
                    return IsTruthy(EvaluateExpression(binary.Right));

                case TokenType.PipePipe:
                    if (IsTruthy(left)) return true;
                    return IsTruthy(EvaluateExpression(binary.Right));
            }

            var right = EvaluateExpression(binary.Right);

            switch (binary.Operator)
            {
                case TokenType.Plus:
                    if (left is string str1) return str1 + right?.ToString();
                    if (left is float f1 || right is float) return ToFloat(left) + ToFloat(right);
                    return ToInt(left) + ToInt(right);

                case TokenType.Minus:
                    if (left is float || right is float) return ToFloat(left) - ToFloat(right);
                    return ToInt(left) - ToInt(right);

                case TokenType.Asterisk:
                    if (left is float || right is float) return ToFloat(left) * ToFloat(right);
                    return ToInt(left) * ToInt(right);

                case TokenType.Slash:
                    return ToFloat(left) / ToFloat(right);

                case TokenType.Percent:
                    return ToInt(left) % ToInt(right);

                case TokenType.EqualEqual:
                    return Equals(left, right);

                case TokenType.BangEqual:
                    return !Equals(left, right);

                case TokenType.Less:
                    return ToFloat(left) < ToFloat(right);

                case TokenType.LessEqual:
                    return ToFloat(left) <= ToFloat(right);

                case TokenType.Greater:
                    return ToFloat(left) > ToFloat(right);

                case TokenType.GreaterEqual:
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
                    if (operand is float f) return -f;
                    if (operand is int i) return -i;
                    return -ToFloat(operand);

                case TokenType.Bang:
                    return !IsTruthy(operand);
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
            var target = EvaluateExpression(memberAccess.Target);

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
            return ReflectionHelper.GetProperty(target, memberAccess.MemberName);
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

        private object InvokeGameObjectMethod(GameObject go, string methodName, object[] args, string typeArgument)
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
                            return go.GetComponentInChildren(type);
                        }
                    }
                    return null;

                case "GetComponentInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return go.GetComponentInParent(type);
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

        private object InvokeComponentMethod(Component comp, string methodName, object[] args, string typeArgument)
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
                            return comp.gameObject.AddComponent(type);
                        }
                    }
                    return null;
            }

            return ReflectionHelper.InvokeMethod(comp, methodName, args, typeArgument);
        }

        private object EvaluateNewObject(NewObjectExpression newObj)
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
            var obj = ReflectionHelper.CreateInstance(typeName, args);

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
                return idx >= 0 && idx < list.Count ? list[idx] : null;
            }

            // 字典索引
            if (target is IDictionary dict)
            {
                return dict.Contains(index) ? dict[index] : null;
            }

            // 字符串索引
            if (target is string str && index is int strIdx)
            {
                return strIdx >= 0 && strIdx < str.Length ? str[strIdx].ToString() : null;
            }

            return null;
        }

        #endregion

        #region Helpers

        /// <summary>
        /// 解包异常，获取真实的错误信息和调用栈
        /// </summary>
        private (string message, string stackTrace) UnwrapException(Exception ex)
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
        private string FilterStackTrace(string stackTrace)
        {
            if (string.IsNullOrEmpty(stackTrace)) return stackTrace;

            var lines = stackTrace.Split('\n');
            var filtered = new System.Collections.Generic.List<string>();

            foreach (var line in lines)
            {
                // 只过滤掉解释器内部的调用栈帧
                if (line.Contains("UnityMcp.ScriptExecutor"))
                    continue;
                filtered.Add(line);
            }

            return string.Join("\n", filtered);
        }

        private bool IsTruthy(object value)
        {
            if (value == null) return false;
            if (value is bool b) return b;
            if (value is int i) return i != 0;
            if (value is float f) return f != 0;
            if (value is string s) return !string.IsNullOrEmpty(s);
            return true;
        }

        private int ToInt(object value)
        {
            if (value is int i) return i;
            if (value is float f) return (int)f;
            if (value is bool b) return b ? 1 : 0;
            return 0;
        }

        private float ToFloat(object value)
        {
            if (value is float f) return f;
            if (value is int i) return i;
            if (value is bool b) return b ? 1f : 0f;
            return 0f;
        }

        private string GetGameObjectPath(GameObject go)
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
    }

    #region Helper Types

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

    #endregion
}
