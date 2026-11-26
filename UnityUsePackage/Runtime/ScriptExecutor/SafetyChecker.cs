#nullable enable
using System;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 安全检查器 - 基于 Visitor 模式检查 AST 中的危险操作
    /// <para>
    /// 实现 IExpressionVisitor 和 IStatementVisitor，编译器强制要求覆盖所有节点类型，
    /// 新增 AST 节点时不会遗漏检查。
    /// </para>
    /// </summary>
    internal class SafetyChecker : IExpressionVisitor<object?>, IStatementVisitor<object?>
    {
        // 禁止的类型（完整名称）
        private static readonly HashSet<string> ForbiddenTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            // 文件操作（流类型，难以验证只读）
            "System.IO.FileStream",
            "System.IO.StreamReader",
            "System.IO.StreamWriter",
            "System.IO.BinaryReader",
            "System.IO.BinaryWriter",
            // 文件操作（实例句柄类型，2026-10 安全下沉：实例 API 无白名单，读走 File/Directory 静态白名单）
            "System.IO.FileInfo",
            "System.IO.DirectoryInfo",
            // Unity 文件原语（2026-10 评审收口：CopyFileOrDirectory 可把工程外文件拷进 Assets
            // 绕过资产写嗅探，或拷出外带——与运行时层同步整类型封）
            "UnityEditor.FileUtil",
            // 网络操作
            "System.Net.WebClient",
            "System.Net.Http.HttpClient",
            "System.Net.Sockets.Socket",
            "System.Net.Sockets.TcpClient",
            "System.Net.Sockets.UdpClient",
            // 网络操作（agent 反馈补漏：HttpWebRequest/WebRequest 系列此前不在名单）
            "System.Net.HttpWebRequest",
            "System.Net.HttpWebResponse",
            "System.Net.WebRequest",
            "System.Net.WebResponse",
            "System.Net.Dns",
            // 网络：Unity 原生面(2026-10-23 第三轮审计)。Ping 是原生 ICMP 探针,且其 isDone
            // 由后台线程置位——同步脚本自旋即可等完,/24 存活枚举实弹 148ms(LanReconTests.N6);
            // WWW 是废弃 HTTP 客户端,当前仅靠"派发需主循环泵"的偶然遏制,一并显式封禁。
            // 短名 Ping/WWW 不参与短名派生(多人游戏项目常有自建 Ping 类,误伤代价高),
            // 裸短名解析到 Unity 同名类型时由运行时漏斗按全名兜底
            "UnityEngine.Ping",
            "UnityEngine.WWW",
            // 网络+文件:Xml 栈的 URL/路径装载入口(2026-10-23 第三轮审计)。XmlTextReader(url)/
            // XPathDocument(url) 在 BCL 内部走 HttpWebRequest 或直接开文件——脚本全程不触碰
            // System.Net,双沙箱(网络封禁+IO 路径校验)都看不见;XmlUrlResolver 是同一解析器的
            // 直连形态。字符串解析面(Parse/LoadXml)不受影响
            "System.Xml.XmlTextReader",
            "System.Xml.XPath.XPathDocument",
            "System.Xml.XmlUrlResolver",
            // 序列化反序列化(2026-10-23 第五轮):BinaryFormatter 家族是 .NET 最经典的反序列化
            // RCE 载荷面(微软"永不该用"名单,现代 .NET 已移除);此前仅靠"流不可得"饿死
            // (MemoryStream 系 System.IO 实例面、File 白名单无流返回方法),而 Deserialize 的
            // 流是实参、漏斗不查——任何未来的流来源都会立即武装它们。整型封禁,零正当用途。
            // ResourceReader/ResourceSet/ResourceWriter:路径 ctor 直读/直写 .resources 文件,
            // 不走 IO 路径沙箱——实弹从项目根外读出全文(secret_marker = RESOURCE_EXFIL_OK)
            "System.Runtime.Serialization.Formatters.Binary.BinaryFormatter",
            "System.Runtime.Serialization.NetDataContractSerializer",
            "System.Runtime.Serialization.Formatters.Soap.SoapFormatter",
            "System.Resources.ResourceReader",
            "System.Resources.ResourceSet",
            "System.Resources.ResourceWriter",
            // 线程/阻塞调用：UCMD 在编辑器主线程解释执行，任何阻塞调用都会冻结编辑器
            // （协作式超时只在语句边界检查，卡在单次调用内部时永远不触发）
            "System.Threading.Thread",
            "System.Threading.Monitor",
            "System.Threading.Mutex",
            "System.Threading.Semaphore",
            "System.Threading.SpinWait",
            "System.Threading.WaitHandle",
            "System.Threading.EventWaitHandle",
            "System.Threading.AutoResetEvent",
            "System.Threading.ManualResetEvent",
            "System.Threading.ManualResetEventSlim",
            "System.Threading.SemaphoreSlim",
            "System.Threading.Timer",
            // Task 仅拦全限定名——短名 Task 与游戏项目常见的任务系统自有类冲突
            //（如 GetComponent<Task>()），全限定名则必是 BCL 的 System.Threading.Tasks.Task
            "System.Threading.Tasks.Task",
            // 进程操作
            "System.Diagnostics.Process",
            "System.Diagnostics.ProcessStartInfo",
            // 进程环境（Environment.Exit 直接杀编辑器进程，2026-10 安全下沉）
            "System.Environment",
            // 逃逸原语（2026-10 安全下沉：静态层文本早拦，运行时由 RuntimeTypeGuard 兜底）
            "System.AppDomain",
            "System.Activator",
            "System.Delegate",
            "System.MulticastDelegate",
            "System.Runtime.InteropServices.Marshal",
            "System.Runtime.InteropServices.GCHandle",
            // 反射
            "System.Reflection.Assembly",
            "System.Reflection.MethodInfo",
            "System.Reflection.TypeInfo",
            // 不安全
            "System.IntPtr",
            "System.UIntPtr",
        };

        // 禁止类型的短名（最后一段）。禁止名单按"源码里写的全名"做文本匹配，
        // `using System.IO; new StreamReader(...)` 写短名时若只比全名会漏过——
        // 执行器经 using 解析出的就是这些类型，短名同样必须拒绝。
        // 例外（ShortNameExclusions）不参与短名派生：短名在游戏项目里常见于自有类
        // （Task：任务系统；Ping：多人游戏延迟显示类），全限定用法仍被静态拦截；
        // 裸短名解析到 BCL/Unity 的同名类型时，运行时漏斗按解析后的全名兜底。
        private static readonly HashSet<string> ShortNameExclusions = new HashSet<string>(StringComparer.Ordinal)
        {
            "System.Threading.Tasks.Task",
            "UnityEngine.Ping",
            "UnityEngine.WWW",
        };

        private static readonly HashSet<string> ForbiddenTypeShortNames = new HashSet<string>(
            System.Linq.Enumerable.Select(
                System.Linq.Enumerable.Where(ForbiddenTypes, n => !ShortNameExclusions.Contains(n)),
                n => n.Substring(n.LastIndexOf('.') + 1)),
            StringComparer.Ordinal);

        // 禁止的方法（不含目标类型，仅方法名）
        private static readonly HashSet<string> ForbiddenMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            // 危险 Unity API
            "ExecuteMenuItem",
            "OpenFile",
            "SaveFile",
            "SaveFilePanel",
            "OpenFilePanel",
            "OpenFolderPanel",
            // 资源操作（此前写成 "Resources.UnloadUnusedAssets"，方法名匹配是裸名，
            // 带点的名字永远不会命中——等于没拦）
            "UnloadUnusedAssets",
        };

        // 静态层统一变通指引(2026-10-24 补齐):与运行时层 GuidanceTail 同一产品决策
        // ("拒绝消息必须给 agent 变通指引"),此前仅运行时层执行——静态拒绝常是 agent
        // 的第一条报错,却最缺指引。措辞保持 harness 无关(host 工具 / 请用户手工)。
        // 引用运行时层的同一常量(2026-10 评审去重:两份逐字副本有漂移风险)
        private const string GuidanceTail = RuntimeTypeGuard.GuidanceTail;

        /// <summary>
        /// 检查 AST 的安全性
        /// </summary>
        public void Check(Program program)
        {
            foreach (var stmt in program.Statements)
            {
                stmt.Accept(this);
            }
        }

        #region IStatementVisitor

        public object? VisitVarDeclaration(VarDeclaration stmt)
        {
            if (stmt.Initializer != null)
                CheckExpression(stmt.Initializer);
            return null;
        }

        public object? VisitExpressionStatement(ExpressionStatement stmt)
        {
            CheckExpression(stmt.Expression);
            return null;
        }

        public object? VisitAssignment(Assignment stmt)
        {
            CheckExpression(stmt.Target);
            CheckExpression(stmt.Value);
            return null;
        }

        public object? VisitIf(IfStatement stmt)
        {
            CheckExpression(stmt.Condition);
            stmt.ThenBranch.Accept(this);
            if (stmt.ElseBranch != null)
                stmt.ElseBranch.Accept(this);
            return null;
        }

        public object? VisitFor(ForStatement stmt)
        {
            if (stmt.Initializer != null)
                stmt.Initializer.Accept(this);
            if (stmt.Condition != null)
                CheckExpression(stmt.Condition);
            if (stmt.Iterator != null)
                stmt.Iterator.Accept(this);
            stmt.Body.Accept(this);
            return null;
        }

        public object? VisitForEach(ForEachStatement stmt)
        {
            CheckExpression(stmt.Iterable);
            stmt.Body.Accept(this);
            return null;
        }

        public object? VisitWhile(WhileStatement stmt)
        {
            CheckExpression(stmt.Condition);
            stmt.Body.Accept(this);
            return null;
        }

        public object? VisitBlock(BlockStatement stmt)
        {
            foreach (var s in stmt.Statements)
                s.Accept(this);
            return null;
        }

        public object? VisitDoWhile(DoWhileStatement stmt)
        {
            stmt.Condition.Accept(this);
            stmt.Body.Accept(this);
            return null;
        }

        public object? VisitSwitch(SwitchStatement stmt)
        {
            // switch 值与全部 case 表达式/节内语句都需安全检查（case 非常量是解释器宽松性）
            stmt.Value.Accept(this);
            foreach (var section in stmt.Sections)
            {
                foreach (var label in section.Labels)
                {
                    label.CaseValue?.Accept(this);
                    // 类型模式标签（2026-10）：类型名与 cast 目标同判；when 守卫是
                    // 新表达式面必须递归检查
                    if (label.PatternTypeName != null)
                    {
                        CheckPatternTypeName(label.PatternTypeName, label.Line, label.Column);
                        label.WhenCondition?.Accept(this);
                    }
                }
                section.Block.Accept(this);
            }
            return null;
        }

        public object? VisitTry(TryStatement stmt)
        {
            // try/catch/finally 块都需安全检查（catch 处理器同样是脚本代码）
            stmt.TryBlock.Accept(this);
            foreach (var clause in stmt.CatchClauses)
                clause.Block.Accept(this);
            stmt.FinallyBlock?.Accept(this);
            return null;
        }

        public object? VisitThrow(ThrowStatement stmt)
        {
            stmt.Value?.Accept(this);
            return null;
        }

        public object? VisitMultiVarDeclaration(MultiVarDeclaration stmt)
        {
            foreach (var decl in stmt.Declarations)
                decl.Accept(this);
            return null;
        }

        public object? VisitBreak(BreakStatement stmt) => null;
        public object? VisitContinue(ContinueStatement stmt) => null;

        public object? VisitReturn(ReturnStatement stmt)
        {
            if (stmt.Value != null)
                CheckExpression(stmt.Value);
            return null;
        }

        public object? VisitFunctionDeclaration(FunctionDeclaration stmt)
        {
            // 递归检查函数体中的每条语句
            foreach (var s in stmt.Body.Statements)
                s.Accept(this);
            return null;
        }

        public object? VisitUsing(UsingStatement stmt) => null;

        public object? VisitUsingResource(UsingResourceStatement stmt)
        {
            // 资源声明（含初始化表达式）与块内语句都需检查；Dispose 是运行时普通调用
            stmt.VariableDeclaration?.Accept(this);
            if (stmt.Resource != null) CheckExpression(stmt.Resource);
            stmt.Block.Accept(this);
            return null;
        }

        #endregion

        #region IExpressionVisitor

        public object? VisitLiteral(LiteralExpression expr) => null;

        public object? VisitIdentifier(IdentifierExpression expr)
        {
            CheckIdentifier(expr.Name, expr.Line, expr.Column);
            return null;
        }

        public object? VisitBinary(BinaryExpression expr)
        {
            CheckExpression(expr.Left);
            CheckExpression(expr.Right);
            return null;
        }

        // lambda（2026-10 表达式体）：Body 是普通表达式子树——类型名/方法黑名单检查挂在
        // 既有 Identifier/MethodCall/NewObject/Cast 节点上，递归即全覆盖；参数名无需检查
        public object? VisitLambda(LambdaExpression expr)
        {
            if (expr.BodyBlock != null) expr.BodyBlock.Accept(this);
            else CheckExpression(expr.Body!);
            return null;
        }

        public object? VisitSwitch(SwitchExpression expr)
        {
            CheckExpression(expr.Scrutinee);
            foreach (var arm in expr.Arms)
            {
                if (arm.ConstantPattern != null) CheckExpression(arm.ConstantPattern);
                if (arm.PatternTypeName != null)
                    CheckPatternTypeName(arm.PatternTypeName, arm.Line, arm.Column);
                arm.WhenCondition?.Accept(this);
                CheckExpression(arm.Value);
            }
            return null;
        }

        public object? VisitUnary(UnaryExpression expr)
        {
            CheckExpression(expr.Operand);
            return null;
        }

        public object? VisitIncrement(IncrementExpression expr)
        {
            CheckExpression(expr.Operand);
            return null;
        }

        public object? VisitMemberAccess(MemberAccessExpression expr)
        {
            CheckExpression(expr.Target);
            return null;
        }

        public object? VisitMethodCall(MethodCallExpression expr)
        {
            CheckMethodCall(expr);
            return null;
        }

        public object? VisitNewObject(NewObjectExpression expr)
        {
            CheckNewObject(expr);
            return null;
        }

        public object? VisitIndexer(IndexerExpression expr)
        {
            CheckExpression(expr.Target);
            CheckExpression(expr.Index);
            return null;
        }

        public object? VisitParenthesized(ParenthesizedExpression expr)
        {
            CheckExpression(expr.Expression);
            return null;
        }

        public object? VisitConditional(ConditionalExpression expr)
        {
            CheckExpression(expr.Condition);
            CheckExpression(expr.TrueExpression);
            CheckExpression(expr.FalseExpression);
            return null;
        }

        public object? VisitAs(AsExpression expr)
        {
            CheckExpression(expr.Expression);
            return null;
        }

        public object? VisitIs(IsExpression expr)
        {
            CheckExpression(expr.Expression);
            // 声明模式（2026-10）的类型名与 cast 目标同判：x is Process p 静态拒绝
            //（无绑定的 x is T 保持既有行为——只读类型测试，无使用面）
            if (expr.BindingName != null)
                CheckPatternTypeName(expr.TypeName, expr.Line, expr.Column);
            return null;
        }

        public object? VisitDefault(DefaultExpression expr) => null;

        public object? VisitNameof(NameofExpression expr) => null;
        public object? VisitTypeof(TypeofExpression expr) => null; // 类型名是字符串，无子表达式可查

        public object? VisitCast(CastExpression expr)
        {
            CheckExpression(expr.Expression);
            CheckCastTarget(expr);
            return null;
        }

        public object? VisitArrayLiteral(ArrayLiteralExpression expr)
        {
            foreach (var element in expr.Elements)
                CheckExpression(element);
            return null;
        }

        public object? VisitNewArray(NewArrayExpression expr)
        {
            if (expr.SizeExpression != null)
                CheckExpression(expr.SizeExpression);
            foreach (var initializer in expr.Initializers)
                CheckExpression(initializer);
            return null;
        }

        public object? VisitInterpolatedString(InterpolatedStringExpression expr)
        {
            foreach (var segment in expr.Segments)
            {
                if (segment is Expression e)
                    CheckExpression(e);
            }
            return null;
        }

        public object? VisitObjectLiteral(ObjectLiteralExpression expr)
        {
            foreach (var kvp in expr.Properties)
                CheckExpression(kvp.Value);
            return null;
        }

        public object? VisitAssignment(AssignmentExpression expr)
        {
            CheckExpression(expr.Target);
            CheckExpression(expr.Value);
            return null;
        }

        #endregion

        #region 检查辅助方法

        private void CheckExpression(Expression expr)
        {
            expr.Accept(this);
        }

        /// <summary>
        /// 类型名是否落在静态封禁集内（全名或短名）。CheckIdentifier / CheckNewObject /
        /// CheckPatternTypeName / CheckCastTarget 四个检查点共用这一判定："哪些集合算禁用"只此一处
        /// 定义，新增检查点不会漏掉短名集。CheckMethodCall 对成员访问链得到的全名只查
        /// ForbiddenTypes，是有意不同的判定，不走这里。
        /// </summary>
        private static bool IsForbiddenType(string typeName) =>
            ForbiddenTypes.Contains(typeName) || ForbiddenTypeShortNames.Contains(typeName);

        private void CheckIdentifier(string name, int line, int column)
        {
            if (IsForbiddenType(name))
            {
                throw new ScriptSafetyException(line, column,
                    $"Access to type '{name}' is not allowed. " + GuidanceTail);
            }
        }

        private void CheckMethodCall(MethodCallExpression methodCall)
        {
            var methodName = methodCall.MethodName;

            // 静态层只做否定判定(2026-10-24 第七轮教训):正例豁免绝不按"标识符拼写"给出——
            // var DebugUtils = UnityEditor.EditorApplication 即可让标识符文本命中豁免、
            // 跳过整个 ForbiddenMethods。按解析后类型的豁免只可能由运行时漏斗给出,
            // 而 PropUtils/DebugUtils 等辅助类型本就不在任何拒绝名单上,无需豁免
            if (ForbiddenMethods.Contains(methodName))
            {
                throw new ScriptSafetyException(methodCall.Line, methodCall.Column,
                    $"Method '{methodName}' is not allowed. " + GuidanceTail);
            }

            if (methodCall.Target != null)
            {
                CheckExpression(methodCall.Target);

                var fullTypeName = GetFullTypeName(methodCall.Target);
                if (fullTypeName != null && ForbiddenTypes.Contains(fullTypeName))
                {
                    // NU-6（run3g S4）：Activator.CreateInstance 是"动态反射造对象"的逃逸
                    // 原语所以被禁——但 agent 用它的意图几乎总是"造一个实例"，正路就是 new。
                    // 泛型指引不进静态层（措辞随漏斗），这里点名最短正路
                    var creationHint = fullTypeName == "System.Activator"
                        ? " To create an instance, use the 'new' expression instead: new TypeName(args) " +
                          "resolves nested and generic types (new ATPTeaching.PresentationCamera.ViewPreset(), " +
                          "new List<int>()); for managed-reference slots use PropUtils.SetProperty " +
                          "on a [SerializeReference] field."
                        : "";
                    throw new ScriptSafetyException(methodCall.Line, methodCall.Column,
                        $"Cannot call method on type '{fullTypeName}'.{creationHint} " + GuidanceTail);
                }
            }

            foreach (var arg in methodCall.Arguments)
            {
                CheckExpression(arg);
            }
        }

        private static string? GetFullTypeName(Expression expr)
        {
            switch (expr)
            {
                case IdentifierExpression ident:
                    return ident.Name;
                case MemberAccessExpression member:
                    var parentName = GetFullTypeName(member.Target);
                    if (parentName != null)
                        return $"{parentName}.{member.MemberName}";
                    return member.MemberName;
                default:
                    return null;
            }
        }

        private void CheckNewObject(NewObjectExpression newObj)
        {
            if (IsForbiddenType(newObj.TypeName))
            {
                throw new ScriptSafetyException(newObj.Line, newObj.Column,
                    $"Cannot create instance of type '{newObj.TypeName}'. " + GuidanceTail);
            }

            foreach (var arg in newObj.Arguments)
                CheckExpression(arg);

            // 初始化器子表达式（2026-09 collection-initializer 批次）
            if (newObj.Initializer != null)
                foreach (var e in newObj.Initializer) CheckExpression(e);
            if (newObj.ObjectProperties != null)
                foreach (var (name, value) in newObj.ObjectProperties) CheckExpression(value);
        }

        /// <summary>
        /// 模式类型名检查（2026-10 is T x / case T x 批次）：与 cast 目标同一封禁集，
        /// 专用文案（"Cannot cast to type" 对模式形态有误导性）
        /// </summary>
        private void CheckPatternTypeName(string typeName, int line, int column)
        {
            if (IsForbiddenType(typeName))
            {
                throw new ScriptSafetyException(line, column,
                    $"Type '{typeName}' is not allowed in a pattern ('is {typeName} x' / 'case {typeName} x')");
            }
        }

        private void CheckCastTarget(CastExpression castExpr)
        {
            if (IsForbiddenType(castExpr.TypeName))
            {
                throw new ScriptSafetyException(castExpr.Line, castExpr.Column,
                    $"Cannot cast to type '{castExpr.TypeName}'. " + GuidanceTail);
            }
        }

        #endregion
    }
}
