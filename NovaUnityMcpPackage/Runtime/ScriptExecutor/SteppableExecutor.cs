using System;
using System.Collections.Generic;
using System.Linq;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 单步执行结果
    /// </summary>
    public class StepResult
    {
        /// <summary>
        /// 是否执行完成
        /// </summary>
        public bool IsComplete { get; set; }

        /// <summary>
        /// 当前执行的行号（1-based）
        /// </summary>
        public int CurrentLine { get; set; }

        /// <summary>
        /// 当前执行的列号（1-based）
        /// </summary>
        public int CurrentColumn { get; set; }

        /// <summary>
        /// 当前执行的语句描述
        /// </summary>
        public string StatementDescription { get; set; }

        /// <summary>
        /// 执行后的返回值（如果有）
        /// </summary>
        public object ReturnValue { get; set; }

        /// <summary>
        /// 变量快照（执行后）
        /// </summary>
        public VariableSnapshot Variables { get; set; }

        /// <summary>
        /// 是否有错误
        /// </summary>
        public bool HasError { get; set; }

        /// <summary>
        /// 错误信息
        /// </summary>
        public string ErrorMessage { get; set; }
    }

    /// <summary>
    /// 变量快照
    /// </summary>
    public class VariableSnapshot
    {
        /// <summary>
        /// 用户变量
        /// </summary>
        public Dictionary<string, object> UserVariables { get; } = new();

        /// <summary>
        /// 内置变量
        /// </summary>
        public Dictionary<string, object> BuiltinVariables { get; } = new();

        /// <summary>
        /// 创建快照
        /// </summary>
        public static VariableSnapshot Create(ExecutionContext context)
        {
            var snapshot = new VariableSnapshot();

            // 复制所有作用域中的用户变量（从内到外，后面的覆盖前面的）
            foreach (var scope in context.ScopeStack.Reverse())
            {
                foreach (var kvp in scope.Variables)
                {
                    snapshot.UserVariables[kvp.Key] = kvp.Value;
                }
            }

            // 复制内置变量
            foreach (var kvp in context.BuiltinVariables)
            {
                snapshot.BuiltinVariables[kvp.Key] = kvp.Value;
            }

            return snapshot;
        }
    }

    /// <summary>
    /// 可单步执行的执行器
    /// </summary>
    public class SteppableExecutor
    {
        private Program _program;
        private ExecutionContext _context;
        private int _currentIndex;
        private string[] _sourceLines;
        private Executor _executor;

        /// <summary>
        /// 当前执行的语句索引
        /// </summary>
        public int CurrentStatementIndex => _currentIndex;

        /// <summary>
        /// 总语句数
        /// </summary>
        public int TotalStatements => _program?.Statements.Count ?? 0;

        /// <summary>
        /// 当前行号（1-based，用于高亮）
        /// </summary>
        public int CurrentLine => _currentIndex < _program?.Statements.Count
            ? _program.Statements[_currentIndex].Line
            : 0;

        /// <summary>
        /// 当前列号（1-based）
        /// </summary>
        public int CurrentColumn => _currentIndex < _program?.Statements.Count
            ? _program.Statements[_currentIndex].Column
            : 0;

        /// <summary>
        /// 是否执行完成
        /// </summary>
        public bool IsComplete => _currentIndex >= (_program?.Statements.Count ?? 0);

        /// <summary>
        /// 执行上下文（用于获取变量）
        /// </summary>
        public ExecutionContext Context => _context;

        /// <summary>
        /// 初始化单步执行器
        /// </summary>
        public bool Initialize(string scriptContent, string contextObjectPath = null)
        {
            try
            {
                // 1. 词法分析
                var lexer = new Lexer(scriptContent);
                var tokens = lexer.Tokenize();

                // 2. 语法分析
                var parser = new Parser(tokens);
                _program = parser.Parse();

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(_program);

                // 4. 初始化执行上下文
                _context = new ExecutionContext
                {
                    StartTime = DateTime.Now,
                    ContextObjectPath = contextObjectPath
                };

                // 保存源代码行用于显示
                _sourceLines = scriptContent?.Split('\n') ?? Array.Empty<string>();

                // 设置上下文物体
                if (!string.IsNullOrEmpty(contextObjectPath))
                {
                    var contextObj = UnityEngine.GameObject.Find(contextObjectPath);
                    if (contextObj != null)
                    {
                        _context.BuiltinVariables["gameObject"] = contextObj;
                        _context.BuiltinVariables["transform"] = contextObj.transform;
                    }
                }

                // 注册预定义变量
                BuiltinFunctions.RegisterVariables(_context);

                // 创建内部执行器
                _executor = new Executor();

                // 重置索引
                _currentIndex = 0;

                return true;
            }
            catch (Exception ex)
            {
                return false;
            }
        }

        /// <summary>
        /// 执行下一条语句
        /// </summary>
        public StepResult Step()
        {
            if (IsComplete)
            {
                return new StepResult
                {
                    IsComplete = true,
                    Variables = VariableSnapshot.Create(_context)
                };
            }

            var stmt = _program.Statements[_currentIndex];
            var line = stmt.Line;
            var column = stmt.Column;

            try
            {
                // 检查超时
                if (_context.CheckTimeout())
                {
                    return new StepResult
                    {
                        IsComplete = true,
                        HasError = true,
                        ErrorMessage = "Script execution timeout",
                        CurrentLine = line,
                        CurrentColumn = column
                    };
                }

                // 执行单条语句
                ExecuteSingleStatement(stmt);

                _currentIndex++;

                return new StepResult
                {
                    IsComplete = IsComplete,
                    CurrentLine = IsComplete ? line : CurrentLine,
                    CurrentColumn = IsComplete ? column : CurrentColumn,
                    StatementDescription = GetStatementDescription(stmt),
                    ReturnValue = _context.Result.return_value,
                    Variables = VariableSnapshot.Create(_context)
                };
            }
            catch (ScriptRuntimeException ex)
            {
                return new StepResult
                {
                    IsComplete = true,
                    HasError = true,
                    ErrorMessage = ex.Message,
                    CurrentLine = ex.Line,
                    CurrentColumn = ex.Column,
                    Variables = VariableSnapshot.Create(_context)
                };
            }
            catch (Exception ex)
            {
                return new StepResult
                {
                    IsComplete = true,
                    HasError = true,
                    ErrorMessage = $"Runtime error: {ex.Message}",
                    CurrentLine = line,
                    CurrentColumn = column,
                    Variables = VariableSnapshot.Create(_context)
                };
            }
        }

        /// <summary>
        /// 执行到结束
        /// </summary>
        public StepResult RunToCompletion()
        {
            StepResult result = null;

            while (!IsComplete)
            {
                result = Step();
                if (result.HasError) break;
            }

            return result ?? new StepResult
            {
                IsComplete = true,
                Variables = VariableSnapshot.Create(_context)
            };
        }

        /// <summary>
        /// 执行单条语句
        /// </summary>
        private void ExecuteSingleStatement(Statement stmt)
        {
            // 更新当前执行位置
            _context.CurrentLine = stmt.Line;
            _context.CurrentColumn = stmt.Column;

            // 使用反射调用 Executor 的私有方法
            // 这里我们直接实现语句执行逻辑（简化版）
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
                    // 进入新作用域
                    _context.EnterScope();
                    try
                    {
                        foreach (var s in block.Statements)
                        {
                            ExecuteSingleStatement(s);
                        }
                    }
                    finally
                    {
                        _context.ExitScope();
                    }
                    break;

                case ReturnStatement returnStmt:
                    object returnValue = null;
                    if (returnStmt.Value != null)
                    {
                        returnValue = EvaluateExpression(returnStmt.Value);
                    }
                    _context.Result.return_value = returnValue;
                    _currentIndex = _program.Statements.Count; // 跳转到结束
                    break;
            }
        }

        #region Statement Execution

        private void ExecuteVarDeclaration(VarDeclaration stmt)
        {
            object value = null;
            if (stmt.Initializer != null)
            {
                value = EvaluateExpression(stmt.Initializer);
            }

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
                    var targetObj = EvaluateExpression(memberAccess.Target);
                    if (targetObj != null)
                    {
                        ReflectionHelper.SetProperty(targetObj, memberAccess.MemberName, value);
                    }
                    break;

                case IndexerExpression indexer:
                    var listObj = EvaluateExpression(indexer.Target);
                    var indexObj = EvaluateExpression(indexer.Index);
                    if (listObj is System.Collections.IList list && indexObj is int idx)
                    {
                        list[idx] = value;
                    }
                    break;
            }
        }

        private void ExecuteIfStatement(IfStatement stmt)
        {
            var condition = EvaluateExpression(stmt.Condition);
            var isTrue = IsTruthy(condition);

            if (isTrue)
            {
                ExecuteSingleStatement(stmt.ThenBranch);
            }
            else if (stmt.ElseBranch != null)
            {
                ExecuteSingleStatement(stmt.ElseBranch);
            }
        }

        private void ExecuteForStatement(ForStatement stmt)
        {
            // 进入新作用域（用于初始化、条件和迭代器）
            _context.EnterScope();
            try
            {
                // for 循环在单步模式下作为一个整体执行
                // 初始化
                if (stmt.Initializer != null)
                {
                    ExecuteSingleStatement(stmt.Initializer);
                }

                // 循环
                while (true)
                {
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column, "Loop iteration limit exceeded");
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
                        ExecuteSingleStatement(stmt.Body);
                    }
                    finally
                    {
                        _context.ExitScope();
                    }

                    // 迭代器
                    if (stmt.Iterator != null)
                    {
                        ExecuteSingleStatement(stmt.Iterator);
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

            if (iterable is System.Collections.IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                {
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column, "Loop iteration limit exceeded");
                    }

                    // 进入新作用域
                    _context.EnterScope();
                    try
                    {
                        // 在当前作用域声明迭代变量
                        _context.DeclareVariable(stmt.VariableName, item);
                        ExecuteSingleStatement(stmt.Body);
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
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column, "Loop iteration limit exceeded");
                }

                var condition = EvaluateExpression(stmt.Condition);
                if (!IsTruthy(condition)) break;

                // 循环体在新作用域中执行
                _context.EnterScope();
                try
                {
                    ExecuteSingleStatement(stmt.Body);
                }
                finally
                {
                    _context.ExitScope();
                }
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
                    var condition = EvaluateExpression(conditional.Condition);
                    return IsTruthy(condition)
                        ? EvaluateExpression(conditional.TrueExpression)
                        : EvaluateExpression(conditional.FalseExpression);

                case ArrayLiteralExpression arrayLiteral:
                    var list = new List<object>();
                    foreach (var element in arrayLiteral.Elements)
                    {
                        list.Add(EvaluateExpression(element));
                    }
                    return list;
            }

            return null;
        }

        private object ResolveIdentifier(string name)
        {
            // 1. 用户变量（从当前作用域向上查找）
            if (_context.TryGetVariable(name, out var value))
                return value;

            // 2. 预定义变量
            if (_context.BuiltinVariables.TryGetValue(name, out var builtinValue))
                return builtinValue;

            // 3. 类型引用
            var type = ReflectionHelper.ResolveType(name);
            if (type != null)
                return new TypeReference(type);

            return null;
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
                    if (left is float || right is float) return ToFloat(left) + ToFloat(right);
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
            var currentValue = EvaluateExpression(increment.Operand);
            var isFloat = currentValue is float;
            var currentNum = isFloat ? (float)currentValue : ToInt(currentValue);

            object newValue;
            if (increment.Operator == TokenType.PlusPlus)
            {
                newValue = isFloat ? currentNum + 1f : (object)(ToInt(currentValue) + 1);
            }
            else
            {
                newValue = isFloat ? currentNum - 1f : (object)(ToInt(currentValue) - 1);
            }

            AssignValue(increment.Operand, newValue);
            return increment.IsPrefix ? newValue : currentValue;
        }

        private object EvaluateMemberAccess(MemberAccessExpression memberAccess)
        {
            var target = EvaluateExpression(memberAccess.Target);

            if (target == null) return null;

            if (target is TypeReference typeRef)
            {
                var prop = typeRef.Type.GetProperty(memberAccess.MemberName,
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (prop != null) return prop.GetValue(null);

                var field = typeRef.Type.GetField(memberAccess.MemberName,
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (field != null) return field.GetValue(null);

                return new StaticMemberReference(typeRef.Type, memberAccess.MemberName);
            }

            if (target is StaticMemberReference staticRef)
            {
                var nestedType = ReflectionHelper.ResolveType($"{staticRef.Type.Name}.{memberAccess.MemberName}");
                if (nestedType != null) return new TypeReference(nestedType);
            }

            return ReflectionHelper.GetProperty(target, memberAccess.MemberName);
        }

        private object EvaluateMethodCall(MethodCallExpression methodCall)
        {
            var args = new object[methodCall.Arguments.Count];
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
                if (globalResult != null) return globalResult;
            }

            // 静态方法
            if (target is TypeReference typeRef)
            {
                return BuiltinFunctions.InvokeStaticMethod(typeRef.Type.Name, methodCall.MethodName, args, methodCall.TypeArgument);
            }

            if (target is StaticMemberReference staticRef)
            {
                return BuiltinFunctions.InvokeStaticMethod(staticRef.Type.Name, methodCall.MethodName, args, methodCall.TypeArgument);
            }

            // 实例方法
            if (target != null)
            {
                if (target is UnityEngine.GameObject go)
                {
                    return InvokeGameObjectMethod(go, methodCall.MethodName, args, methodCall.TypeArgument);
                }

                if (target is UnityEngine.Component comp)
                {
                    return InvokeComponentMethod(comp, methodCall.MethodName, args, methodCall.TypeArgument);
                }

                return ReflectionHelper.InvokeMethod(target, methodCall.MethodName, args, methodCall.TypeArgument);
            }

            return null;
        }

        private object InvokeGameObjectMethod(UnityEngine.GameObject go, string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "SetActive":
                    if (args.Length > 0 && args[0] is bool active)
                        go.SetActive(active);
                    return null;

                case "AddComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null && typeof(UnityEngine.Component).IsAssignableFrom(type))
                        {
                            if (_context.CheckObjectCreateLimit())
                                throw new ScriptRuntimeException(0, 0, "Object creation limit exceeded");
                            return go.AddComponent(type);
                        }
                    }
                    return null;

                case "GetComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null) return go.GetComponent(type);
                    }
                    return null;

                case "Find":
                    if (args.Length > 0 && args[0] is string name)
                        return go.transform.Find(name)?.gameObject;
                    return null;
            }

            return ReflectionHelper.InvokeMethod(go, methodName, args, typeArgument);
        }

        private object InvokeComponentMethod(UnityEngine.Component comp, string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "GetComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null) return comp.GetComponent(type);
                    }
                    return null;

                case "AddComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null && typeof(UnityEngine.Component).IsAssignableFrom(type))
                        {
                            if (_context.CheckObjectCreateLimit())
                                throw new ScriptRuntimeException(0, 0, "Object creation limit exceeded");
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
                throw new ScriptRuntimeException(newObj.Line, newObj.Column, "Object creation limit exceeded");

            var args = new object[newObj.Arguments.Count];
            for (int i = 0; i < newObj.Arguments.Count; i++)
            {
                args[i] = EvaluateExpression(newObj.Arguments[i]);
            }

            switch (newObj.TypeName)
            {
                case "GameObject":
                    var go = args.Length > 0 && args[0] is string name
                        ? new UnityEngine.GameObject(name)
                        : new UnityEngine.GameObject();
                    _context.Result.objects.Add(new ScriptObjectInfo
                    {
                        name = go.name,
                        path = GetGameObjectPath(go),
                        instance_id = go.GetInstanceID()
                    });
                    return go;

                case "Vector3":
                    return new UnityEngine.Vector3(
                        args.Length > 0 ? ToFloat(args[0]) : 0,
                        args.Length > 1 ? ToFloat(args[1]) : 0,
                        args.Length > 2 ? ToFloat(args[2]) : 0);

                case "Vector2":
                    return new UnityEngine.Vector2(
                        args.Length > 0 ? ToFloat(args[0]) : 0,
                        args.Length > 1 ? ToFloat(args[1]) : 0);

                case "Quaternion":
                    return new UnityEngine.Quaternion(
                        args.Length > 0 ? ToFloat(args[0]) : 0,
                        args.Length > 1 ? ToFloat(args[1]) : 0,
                        args.Length > 2 ? ToFloat(args[2]) : 0,
                        args.Length > 3 ? ToFloat(args[3]) : 1);

                case "Color":
                    return new UnityEngine.Color(
                        args.Length > 0 ? ToFloat(args[0]) : 1,
                        args.Length > 1 ? ToFloat(args[1]) : 1,
                        args.Length > 2 ? ToFloat(args[2]) : 1,
                        args.Length > 3 ? ToFloat(args[3]) : 1);
            }

            var obj = ReflectionHelper.CreateInstance(newObj.TypeName, args);

            if (obj is UnityEngine.GameObject createdGo)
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

            if (target is System.Collections.IList list && index is int idx)
            {
                return idx >= 0 && idx < list.Count ? list[idx] : null;
            }

            if (target is System.Collections.IDictionary dict)
            {
                return dict.Contains(index) ? dict[index] : null;
            }

            if (target is string str && index is int strIdx)
            {
                return strIdx >= 0 && strIdx < str.Length ? str[strIdx].ToString() : null;
            }

            return null;
        }

        #endregion

        #region Helpers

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

        private string GetGameObjectPath(UnityEngine.GameObject go)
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

        private string GetStatementDescription(Statement stmt)
        {
            return stmt switch
            {
                VarDeclaration v => $"var {v.Name} = ...",
                Assignment a => $"assignment",
                ExpressionStatement e => $"expression",
                IfStatement i => $"if ({i.Condition})",
                ForStatement f => $"for loop",
                ForEachStatement fe => $"foreach ({fe.VariableName})",
                WhileStatement w => $"while ({w.Condition})",
                BlockStatement b => $"block ({b.Statements.Count} statements)",
                _ => stmt.GetType().Name
            };
        }

        #endregion

        #region Helper Types

        private class TypeReference
        {
            public Type Type { get; }
            public TypeReference(Type type) { Type = type; }
        }

        private class StaticMemberReference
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
}
