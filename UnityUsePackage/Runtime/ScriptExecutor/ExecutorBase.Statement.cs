#nullable enable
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

            object? value = null;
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

                // 声明位类型绑定（2026-10 静默审计）：与后续赋值同一套规则——
                // 此前声明静默收下不兼容值（int x = 1.5f 持 float、Transform t = 5 晚爆在
                // 别处的 "Member not found on Int32"），而后续 x = x; 反而报错，行为撕裂。
                // lambda 例外（2026-10 存储支持→惰性令牌）：声明为委托类型时只校验形状
                //（白名单外委托类型仍由 ToDelegate 清晰报错），令牌原样落槽——f("x") 走
                // ScriptLambda 直呼，真委托只在实参漏斗现造现用（2026-10 委托封禁：
                // 真委托值在脚本手里是惰性数据，不可直呼/传参/写入对象成员）
                if (value is ScriptLambda declLambda && typeof(Delegate).IsAssignableFrom(type))
                    declLambda.ToDelegate(type); // 校验后弃置结果
                else if (value != null)
                {
                    // 兼容即转换（NU-112 / NU-106）：float f = 1 之后 f 必须真的是 Single，
                    // byte b = 2 按常量表达式隐式转换成立——此前只校验，原值落槽
                    var isConstant = IsConstantExpression(stmt.Initializer);
                    var binding = TryBindToDeclaredType(value, type, isConstant, out var bound);
                    if (binding != TypeBinding.Compatible)
                    {
                        var head = binding == TypeBinding.ConstantOutOfRange
                            ? $"Constant value '{value}' cannot be converted to a '{type.Name}' in declaration of '{stmt.Name}'. "
                            : $"Cannot implicitly convert '{value.GetType().Name}' to '{type.Name}' in declaration of '{stmt.Name}'. ";
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                            head + ConversionGuidance(binding, value, type, isConstant, $"({stmt.TypeName})initializer"));
                    }
                    value = bound;
                }

                _context.DeclareVariable(stmt.Name, value, type, VariableBindingKind.Explicit);
            }
            else
            {
                // var 形态（2026-10 语义收紧）：按初始化值运行时类型绑定，后续赋值走与
                // 显式标注同一套类型绑定检查（TryBindToDeclaredType）（C# 的 var 在编译期静态绑定类型，
                // UCMD 在声明语句执行时绑定——可观察语义对齐）。null 初始化是唯一刻意
                // 宽松：运行时无类型可绑，保持无约束（C# 连 var x = null 都编译不过）
                if (value != null)
                    _context.DeclareVariable(stmt.Name, value, value.GetType(), VariableBindingKind.Initializer);
                else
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

            AssignValue(stmt.Target, EvaluateExpression(stmt.Value), stmt.Value);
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
                        LoopLimitMessage(_context));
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
        /// 类型标注（foreach (Transform c in ...)）逐项绑定（见 BindForeachItem）。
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
                        LoopLimitMessage(_context));
                }

                if (!enumerator.MoveNext()) break;

                var item = enumerator.Current;
                // 元素按标注类型绑定（foreach (float x in intList) 里 x 必须真的是 Single）
                item = BindForeachItem(stmt, item, itemType);

                // 进入新作用域
                // 注意：不在 finally 中退出作用域，以便运行时错误时保留变量用于诊断
                _context.EnterScope();
                try
                {
                    // 在当前作用域声明迭代变量：只读槽位（2026-10 收紧，C# CS1654 的
                    // 运行时等价——循环体内对迭代变量赋值一律拒绝，var/标注两形态同判）。
                    // var 形态带元素运行时类型（逐轮重绑定，null 元素绑 object），标注形态
                    // 带标注类型；类型条目同时是 LoopVariable 标记的载体
                    var loopType = itemType ?? (item != null ? item.GetType() : typeof(object));
                    _context.DeclareVariable(stmt.VariableName, item, loopType,
                        VariableBindingKind.LoopVariable);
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
        /// foreach 元素按标注类型绑定（2026-10 静默审计起标注不再被静默丢弃，错型 item 带着错误类型
        /// 进循环体、晚爆在别处或静默"成功"）：不兼容报 CS0030 等价错误；兼容则给出绑定后的值——
        /// 与变量声明同一规则（NU-112），foreach (float x in intList) 里 x 必须真的是 Single。
        /// 无标注（var）返回原值。
        /// </summary>
        protected static object? BindForeachItem(ForEachStatement stmt, object? item, Type? declaredItemType)
        {
            if (declaredItemType == null) return item;

            var binding = TryBindToDeclaredType(item, declaredItemType, valueIsConstant: false, out var bound);
            if (binding == TypeBinding.Compatible) return bound;

            throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                $"foreach type mismatch: cannot convert '{(item?.GetType().Name ?? "null")}' to " +
                $"'{declaredItemType.Name}' for loop variable '{stmt.VariableName}'. " +
                "(C# rejects this at compile time — CS0030.)");
        }

        /// <summary>
        /// 执行 while 语句
        /// </summary>
        /// <summary>
        /// 执行 switch 语句（2026-10）：按节顺序求值 case 标签（解释器天然支持非常量 case，
        /// 比 C# 的常量限制宽松），UnityEquals 对比（字符串/枚举/数值跨类型与 == 同语义）；
        /// 无匹配走 default；都没有则穿透出 switch（C# 语义）。节尾隐式 break——无 fallthrough
        /// （C# 要求节尾显式 break/goto，UCMD 宽松化：LLM 偶尔漏写 break，静默 fallthrough
        /// 比隐式退出危险得多）。break 被本语句消化（循环内的 switch，break 只退 switch）；
        /// continue/return 照常外抛。每节独立作用域（C# 的 switch 全节共享一个作用域，
        /// UCMD 分节隔离更安全）。
        /// </summary>
        protected void ExecuteSwitchStatement(SwitchStatement stmt, Action<Statement> executeStatement)
        {
            var value = EvaluateExpression(stmt.Value);

            SwitchSection? matched = null;
            SwitchSection? defaultSection = null;
            foreach (var section in stmt.Sections)
            {
                foreach (var label in section.Labels)
                {
                    // 类型模式标签（2026-10）：case Light l: / case int i when i > 0:
                    // ——解析 T + 类型测试；命中先绑变量（switch 语句所在作用域）再求值
                    // when 守卫（守卫内可用绑定变量，C# 语义）；守卫为假继续扫后续标签
                    if (label.PatternTypeName != null)
                    {
                        var patternType = ReflectionHelper.ResolveType(label.PatternTypeName, _context.Usings);
                        if (patternType == null)
                        {
                            throw new ScriptRuntimeException(label.Line, label.Column,
                                UnityMethodInvoker.BuildTypeNotFoundErrorMessage("case", label.PatternTypeName));
                        }
                        if (value == null || !patternType.IsInstanceOfType(value)) continue;
                        if (label.PatternBindingName != null)
                            _context.BindPatternVariable(label.PatternBindingName, value, patternType);
                        if (label.WhenCondition != null)
                        {
                            var guard = EvaluateExpression(label.WhenCondition);
                            if (!(guard is bool guardBool))
                            {
                                throw new ScriptRuntimeException(label.WhenCondition.Line, label.WhenCondition.Column,
                                    $"case pattern 'when' guard must be bool, got {(guard?.GetType().Name ?? "null")}");
                            }
                            if (!guardBool) continue;
                        }
                        matched = section;
                        break;
                    }

                    if (label.CaseValue == null)
                    {
                        defaultSection ??= section;
                        continue;
                    }
                    var caseValue = EvaluateExpression(label.CaseValue);
                    if (UnityEquals(value, caseValue))
                    {
                        matched = section;
                        break;
                    }
                }
                if (matched != null) break;
            }

            var target = matched ?? defaultSection;
            if (target == null) return;

            try
            {
                ExecuteBlock(target.Block, executeStatement);
            }
            catch (BreakException)
            {
                // break 退出 switch（不外抛——循环里的 switch 内 break 只退 switch，C# 语义）
            }
        }

        protected void ExecuteWhileStatement(WhileStatement stmt, Action<Statement> executeStatement)
        {
            while (true)
            {
                if (_context.CheckLoopLimit())
                {
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        LoopLimitMessage(_context));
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
        /// 执行 do-while 语句（2026-10）：先体后条件——体至少执行一次。作用域/限流/信号
        /// 处理与 while 同款（体级作用域、Break 退出、Continue 回到条件判断）。
        /// </summary>
        protected void ExecuteDoWhileStatement(DoWhileStatement stmt, Action<Statement> executeStatement)
        {
            while (true)
            {
                if (_context.CheckLoopLimit())
                {
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        LoopLimitMessage(_context));
                }

                _context.EnterScope();
                try
                {
                    executeStatement(stmt.Body);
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
                }

                // 先体后条件（与 while 的唯一差别）
                var condition = EvaluateExpression(stmt.Condition);
                if (!RequireBool(condition, stmt.Line, stmt.Column, "do-while condition")) break;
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
        /// 执行 try-catch-finally 语句（2026-10 起真语义；2026-08~2026-10 为 catch 丢弃的降级）。
        /// C# 的 try/catch/finally 块结构给出全部语义：
        ///  - try 块出错 → 按子句顺序匹配 catch（<see cref="TryHandleCatch"/>）；命中执行处理器，
        ///    全不命中则异常继续上抛（外层 try 仍可捕）
        ///  - 控制流（BreakException/ContinueException/ReturnException）→ catch 臂的异常过滤器
        ///    排空信号（return/break/continue 穿透 try 不被吞），finally 执行后继续传播
        ///  - finally 在正常完成、出错（含被捕获/未捕获）、控制流穿透时均执行
        /// 作用域说明：try 块异常路径 ExecuteBlock 不退作用域（诊断保留）；catch 变量在
        /// 处理器外再叠一层作用域声明（EnterScope/ExitScope 有下界保护，叠加安全）。
        /// </summary>
        /// <summary>
        /// using 资源语句（2026-10）：using (var x = f()) { ... } / using (expr) { ... }
        /// ——块内异常也保证 Dispose（try-finally，C# 语义；break/continue 控制流信号
        /// 穿透时同样先 Dispose 再外抛）。资源求值为 null 时跳过 Dispose（C# 允许
        /// null 资源）。资源变量声明在语句专属作用域。步进执行器沿 try 块原子先例。
        /// </summary>
        protected void ExecuteUsingResourceStatement(UsingResourceStatement stmt)
        {
            _context.EnterScope();
            try
            {
                object? resource;
                if (stmt.VariableDeclaration != null)
                {
                    ExecuteVarDeclaration(stmt.VariableDeclaration);
                    resource = _context.TryGetVariable(stmt.VariableDeclaration.Name, out var resVal) ? resVal : null;
                }
                else
                {
                    resource = EvaluateExpression(stmt.Resource!);
                }

                try
                {
                    ExecuteBlock(stmt.Block, ExecuteStatementForCall);
                }
                finally
                {
                    if (resource != null)
                    {
                        // Dispose 经普通实例调用漏斗（守卫链照常生效）；未实现 IDisposable
                        // 会得到成员未找到的清晰报错（C# 编译期检查，解释器在释放时）
                        ReflectionHelper.InvokeMethod(resource, "Dispose",
                            System.Array.Empty<object>(), null, _context.Usings);
                    }
                }
            }
            finally
            {
                _context.ExitScope();
            }
        }

        protected void ExecuteTryStatement(TryStatement stmt)
        {
            try
            {
                ExecuteBlock(stmt.TryBlock, ExecuteStatementForCall);
            }
            // 过滤器排空控制流信号：它们是执行器的控制流载体，不是脚本可见的异常——
            // 裸 catch (Exception) 若吞掉 ReturnException，try { return; } catch {} 会丢返回值
            catch (Exception ex) when (ex is not BreakException and not ContinueException and not ReturnException)
            {
                if (!TryHandleCatch(stmt, ex))
                {
                    throw;
                }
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
        /// 当前 catch 处理器正在处理的异常（裸 throw; 的重抛源）。栈式保存/恢复，支持嵌套 try-catch。
        /// </summary>
        private Exception? _currentException;

        /// <summary>
        /// 按子句顺序匹配 catch。命中：记录观测、绑变量、执行处理器，返回 true；全不匹配返回 false
        /// （调用方 throw; 上抛）。匹配规则：catchType.IsInstanceOfType(ex)；ex 为
        /// ScriptRuntimeException 时额外匹配其 InnerException 链——agent 写
        /// catch (InvalidOperationException) 期望匹配的是被包裹的内层真实异常。
        /// 绑定策略：as-is 命中绑 ex 本身；Inner 链命中绑内层那个异常。
        /// </summary>
        private bool TryHandleCatch(TryStatement stmt, Exception ex)
        {
            foreach (var clause in stmt.CatchClauses)
            {
                Exception? bound = null;
                if (clause.TypeName == null)
                {
                    bound = ex; // 无参 catch { } 全匹配
                }
                else
                {
                    var catchType = ReflectionHelper.ResolveType(clause.TypeName, _context.Usings);
                    if (catchType == null)
                    {
                        throw new ScriptRuntimeException(clause.Line, clause.Column,
                            $"Cannot resolve catch type '{clause.TypeName}'. " +
                            "Tip: use a fully qualified name (e.g. System.Exception) or add a using directive.");
                    }
                    if (!typeof(Exception).IsAssignableFrom(catchType))
                    {
                        throw new ScriptRuntimeException(clause.Line, clause.Column,
                            $"catch type '{clause.TypeName}' does not derive from System.Exception (C# rule).");
                    }
                    if (catchType.IsInstanceOfType(ex))
                    {
                        bound = ex;
                    }
                    else
                    {
                        for (var inner = ex.InnerException; inner != null && bound == null; inner = inner.InnerException)
                        {
                            if (catchType.IsInstanceOfType(inner))
                            {
                                bound = inner;
                            }
                        }
                    }
                }

                if (bound == null) continue;

                // 观测性：静默吞错违背响亮失败哲学——每个被捕获的异常写控制台（get_logs 可见）
                UnityEngine.Debug.Log($"[ScriptExecutor] exception caught at L{stmt.Line}: {ex.Message} " +
                                      $"→ handled by catch({clause.TypeName ?? ""}) at L{clause.Line}");
                // NU-115：位置走结构化字段（line=throw 行，line2=catch 行）——@param 前导的
                // 行号换算按字段进行，不再从文案正则拆数
                _context.RuntimeHints.Add(new LlmHint
                {
                    code = "EXCEPTION_CAUGHT",
                    line = stmt.Line,
                    line2 = clause.Line,
                    message = $"exception caught at L{stmt.Line} handled by catch at L{clause.Line}: {ex.Message}",
                    suggestion = "The script recovered via a catch handler; check get_logs ('exception caught') for the full trail if this surprised you."
                });

                _context.EnterScope();
                try
                {
                    if (clause.VarName != null)
                    {
                        // 异常值按运行时类型绑定（Initializer 语义：绑定来自值而非标注）
                        _context.DeclareVariable(clause.VarName, bound, bound.GetType(),
                            VariableBindingKind.Initializer);
                    }
                    var prevException = _currentException;
                    _currentException = bound;
                    try
                    {
                        ExecuteBlock(clause.Block, ExecuteStatementForCall);
                    }
                    finally
                    {
                        _currentException = prevException;
                    }
                }
                finally
                {
                    _context.ExitScope();
                }
                return true;
            }
            return false;
        }

        /// <summary>
        /// throw 语句（2026-10 真语义；此前 parsed-and-dropped）：
        /// 'throw expr;' 求值后要求 Exception 实例，以原生异常抛出（保住外层 catch 的
        /// 类型匹配与顶层 catch(Exception) 报告路径）；裸 'throw;' 重抛当前 catch 处理器的
        /// 异常（仅 catch 内合法）。
        /// </summary>
        protected void ExecuteThrowStatement(ThrowStatement stmt)
        {
            if (stmt.Value == null)
            {
                if (_currentException == null)
                {
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        "'throw;' is only valid inside a catch block (no active exception to rethrow).");
                }
                throw _currentException;
            }

            var value = EvaluateExpression(stmt.Value);
            if (value is not Exception exception)
            {
                throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                    $"throw requires an exception instance; got {value?.GetType().Name ?? "null"}. " +
                    "C# rule: the thrown expression must derive from System.Exception.");
            }
            throw exception;
        }

        /// <summary>
        /// 执行 return 语句
        /// </summary>
        protected object? ExecuteReturnStatement(ReturnStatement stmt)
        {
            object? returnValue = null;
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
        protected object? CallUserFunction(FunctionDeclaration func, object[] args, int line, int column, Action<Statement> executeStatement)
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

                // 进入函数体作用域（此时栈为 [全局, 函数]）。IsFunctionScope 置位界定
                // 独立声明空间（NU-122）：函数局部可与顶层变量同名（声明冲突检查止步
                // 于函数边界），读取仍内层优先、可及全局
                _context.EnterFunctionScope();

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