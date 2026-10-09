using System;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    public abstract partial class ExecutorBase
    {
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

            if (stmt.TypeName != null)
            {
                // 显式类型声明：解析类型并记录
                var type = ReflectionHelper.ResolveType(stmt.TypeName, _context.Usings);
                if (type == null)
                {
                    // 裸短名对应已加载类型却解析失败时给出诊断（歧义候选/预定义程序集说明），
                    // 与标识符路径一致（2026-10 asmdef 互操作批次）
                    var typeHint = ReflectionHelper.BuildShortNameResolutionHint(stmt.TypeName);
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        typeHint ?? $"Type not found: {stmt.TypeName}");
                }

                // 声明位类型校验（2026-10 静默审计）：与后续赋值同一 IsTypeCompatible——
                // 此前声明静默收下不兼容值（int x = 1.5f 持 float、Transform t = 5 晚爆在
                // 别处的 "Member not found on Int32"），而后续 x = x; 反而报错，行为撕裂
                if (value != null && !IsTypeCompatible(value, type))
                {
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        $"Cannot implicitly convert '{value.GetType().Name}' to '{type.Name}' in declaration of '{stmt.Name}'. " +
                        $"Cast explicitly if intended: ({stmt.TypeName})initializer. (C# rejects this at compile time — CS0029.)");
                }

                _context.DeclareVariable(stmt.Name, value, type);
            }
            else
            {
                _context.DeclareVariable(stmt.Name, value);
            }
        }

        /// <summary>
        /// 执行赋值语句
        /// </summary>
        protected void ExecuteAssignment(Assignment stmt)
        {
            // 复合赋值(脱糖形态):目标地址只求值一次,否则读旧值与写回各求值一次
            if (TryExecuteCompoundAssignment(stmt)) return;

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
                // Break/Continue 正常退出作用域；非预期异常保留用于诊断
                _context.EnterScope();
                try
                {
                    executeStatement(stmt.Body);
                    // 正常完成时退出循环体作用域
                    _context.ExitScope();
                }
                catch (BreakException)
                {
                    _context.ExitScope();
                    break;
                }
                catch (ContinueException)
                {
                    _context.ExitScope();
                    // 继续执行迭代器
                }

                // 迭代器
                if (stmt.Iterator != null)
                {
                    executeStatement(stmt.Iterator);
                }
            }
            // 正常完成时退出 for 循环作用域；非预期异常不退出，保留变量用于诊断
            _context.ExitScope();
        }

        /// <summary>
        /// 执行 foreach 语句。可迭代判定与 C# foreach 绑定一致（见 ResolveForEachEnumerator）；
        /// 类型标注（foreach (Transform c in ...)）逐项校验（见 ValidateForEachItem）。
        /// </summary>
        protected void ExecuteForEachStatement(ForEachStatement stmt, Action<Statement> executeStatement)
        {
            var iterable = EvaluateExpression(stmt.Iterable);
            var enumerator = ResolveForEachEnumerator(stmt, iterable);
            var itemType = ResolveForEachItemType(stmt);

            while (true)
            {
                if (_context.CheckLoopLimit())
                {
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        "Loop iteration limit exceeded");
                }

                if (!enumerator.MoveNext()) break;

                var item = enumerator.Current;
                ValidateForEachItem(stmt, item, itemType);

                // 进入新作用域
                // 注意：不在 finally 中退出作用域，以便运行时错误时保留变量用于诊断
                _context.EnterScope();
                try
                {
                    // 在当前作用域声明迭代变量
                    _context.DeclareVariable(stmt.VariableName, item);
                    executeStatement(stmt.Body);
                    // 正常完成时退出作用域
                    _context.ExitScope();
                }
                catch (BreakException)
                {
                    _context.ExitScope();
                    break;
                }
                catch (ContinueException)
                {
                    _context.ExitScope();
                    // 继续下一次迭代
                }
            }
        }

        /// <summary>
        /// foreach 的可枚举解析（Executor 与 SteppableExecutor 共用——2026-10 审计：步进器
        /// 曾有自己的副本，消息泛化且不支持鸭子 GetEnumerator，同一脚本在普通执行与调试
        /// 步进下走不同 foreach 语义）。null → NRE；IEnumerable 或公开无参 GetEnumerator
        /// （返回 IEnumerator 的鸭子模式）；否则报错并指路（C# 编译错 CS1579 的运行时等价）。
        /// </summary>
        protected static System.Collections.IEnumerator ResolveForEachEnumerator(ForEachStatement stmt, object? iterable)
        {
            if (iterable == null)
            {
                throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                    "NullReferenceException: Cannot iterate over a null reference");
            }

            if (iterable is System.Collections.IEnumerable enumerable)
                return enumerable.GetEnumerator();

            var getEnumerator = iterable.GetType().GetMethod("GetEnumerator", Type.EmptyTypes);
            if (getEnumerator != null &&
                typeof(System.Collections.IEnumerator).IsAssignableFrom(getEnumerator.ReturnType))
            {
                return (System.Collections.IEnumerator)getEnumerator.Invoke(iterable, null);
            }

            throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                $"foreach cannot operate on {iterable.GetType().Name}: not iterable. " +
                "Iterate children via its Transform: foreach (Transform x in <gameObject>.transform), " +
                "or use GetComponents<T>(). (C# rejects this at compile time — CS1579: no public " +
                $"{iterable.GetType().Name}.GetEnumerator pattern.)");
        }

        /// <summary>
        /// 解析 foreach 的循环变量类型标注；var 形态返回 null；类型不可解析则报诊断。
        /// </summary>
        protected Type? ResolveForEachItemType(ForEachStatement stmt)
        {
            if (string.IsNullOrEmpty(stmt.TypeName)) return null;

            var type = ReflectionHelper.ResolveType(stmt.TypeName, _context.Usings);
            if (type == null)
            {
                var typeHint = ReflectionHelper.BuildShortNameResolutionHint(stmt.TypeName);
                throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                    typeHint ?? $"foreach variable type not found: {stmt.TypeName}");
            }
            return type;
        }

        /// <summary>
        /// foreach 迭代项与类型标注的逐项校验（2026-10 静默审计：标注此前解析进 AST 后被
        /// 静默丢弃，错型 item 带着错误类型进循环体、晚爆在别处或静默"成功"）。
        /// </summary>
        protected static void ValidateForEachItem(ForEachStatement stmt, object? item, Type? declaredItemType)
        {
            if (declaredItemType == null || IsTypeCompatible(item, declaredItemType)) return;

            throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                $"foreach type mismatch: cannot convert '{(item?.GetType().Name ?? "null")}' to " +
                $"'{declaredItemType.Name}' for loop variable '{stmt.VariableName}'. " +
                "(C# rejects this at compile time — CS0030.)");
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
                // 注意：不在 finally 中退出作用域，以便运行时错误时保留变量用于诊断
                _context.EnterScope();
                try
                {
                    executeStatement(stmt.Body);
                    // 正常完成时退出作用域
                    _context.ExitScope();
                }
                catch (BreakException)
                {
                    _context.ExitScope();
                    break;
                }
                catch (ContinueException)
                {
                    _context.ExitScope();
                    // 继续下一次循环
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
            catch (BreakException)
            {
                _context.ExitScope();
                throw;
            }
            catch (ContinueException)
            {
                _context.ExitScope();
                throw;
            }
            // 正常完成时退出作用域；非预期异常不退出，保留变量用于诊断
            _context.ExitScope();
        }

        /// <summary>
        /// 执行 try-finally 语句（降级 try-catch 的 finally 部分）。
        /// C# 的 try/finally 块结构天然给出正确语义：
        ///  - try 块正常完成 → finally 执行
        ///  - try 块出错（ScriptRuntimeException/CLR 异常）→ finally 执行后异常继续上抛
        ///    （脚本照常终止——catch 已被 AstBuilder 丢弃，不捕捉）
        ///  - 控制流（BreakException/ContinueException/ReturnException）→ finally 执行后继续传播
        /// 作用域说明：try 块异常路径 ExecuteBlock 不退作用域（诊断保留），finally 在其内执行；
        /// finally 块自身的作用域由 ExecuteBlock 管理。try 块若异常，其未退作用域由
        /// finally 的 ExecuteBlock 的 ExitScope 叠调吸收（EnterScope/ExitScope 均有下界保护）。
        /// </summary>
        protected void ExecuteTryStatement(TryStatement stmt)
        {
            try
            {
                ExecuteBlock(stmt.TryBlock, ExecuteStatementForCall);
            }
            finally
            {
                if (stmt.FinallyBlock != null)
                {
                    ExecuteBlock(stmt.FinallyBlock, ExecuteStatementForCall);
                }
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

        /// <summary>
        /// 调用用户定义函数
        /// </summary>
        protected object CallUserFunction(FunctionDeclaration func, object[] args, int line, int column, Action<Statement> executeStatement)
        {
            // 检查调用深度：超限抛出前不得占深度槽——下方 finally 覆盖不到这里的 ++，
            // 泄漏会累积到"任何调用都超限"（组件约 MaxCallDepth 次失败后永久失效）
            if (_context.CallDepth + 1 > _context.MaxCallDepth)
            {
                throw new ScriptRuntimeException(line, column, "Function call depth limit exceeded");
            }
            _context.CallDepth++;

            // C# 语义：函数作用域挂在全局作用域之上，而不是调用者作用域之上——
            // 调用链上的父子函数可以各自声明同名局部变量（agent 反馈：Main 调 Helper、
            // 双方都有 for(var i...) 报 "already declared in an outer scope"）。
            // 函数仍可读取全局（顶层）变量（与 ExecutorFunctionTests 的既有语义一致），
            // 但看不到调用者的局部变量（本就无闭包）。
            var savedCallerScopes = new List<VariableScope>();
            while (_context.ScopeStack.Count > 1)
                savedCallerScopes.Add(_context.ScopeStack.Pop());

            try
            {
                // 检查参数数量
                if (args.Length != func.Parameters.Count)
                {
                    throw new ScriptRuntimeException(line, column,
                        $"Function '{func.Name}' expects {func.Parameters.Count} arguments, got {args.Length}");
                }

                // 进入新作用域（此时栈为 [全局, 函数]）
                _context.EnterScope();

                // 绑定参数到局部变量
                for (int i = 0; i < func.Parameters.Count; i++)
                {
                    _context.DeclareVariable(func.Parameters[i].Name, args[i]);
                }

                // 执行函数体，捕获 ReturnException
                try
                {
                    ExecuteBlock(func.Body, executeStatement);
                    return null; // 无 return 语句，返回 null
                }
                catch (ReturnException rex)
                {
                    return rex.Value; // 值随异常携带,finally 内的表达式语句不再能覆写它
                }
            }
            finally
            {
                // 弹出函数作用域及执行期间泄漏的 block scope（return 穿透 ExecuteBlock 时会泄漏），
                // 再把调用者的作用域链按原顺序压回
                while (_context.ScopeStack.Count > 1)
                    _context.ExitScope();
                for (int i = savedCallerScopes.Count - 1; i >= 0; i--)
                    _context.ScopeStack.Push(savedCallerScopes[i]);
                _context.CallDepth--;
            }
        }

        #endregion
    }
}