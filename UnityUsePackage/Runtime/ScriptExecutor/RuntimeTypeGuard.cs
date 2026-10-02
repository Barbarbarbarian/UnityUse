#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 运行时类型守卫(2026-10 安全下沉):按"运行时解析出的真实 Type"拦截危险能力。
    /// SafetyChecker 静态层看"源码里写了什么名字",本层看"实际调用/实例化到哪个 Type"——
    /// 类型别名(var P = System.Diagnostics.Process)、getType() 字符串解析、API 返回值链等
    /// 文本层无法覆盖的形态在这里收口。两层名单语义一致:静态层 ForbiddenTypes 是本层
    /// BlockedTypeNames 的子集,本层另按命名空间前缀与基类链覆盖整族派生类型。
    /// <para>
    /// 挂点(能力漏斗):BuiltinFunctions.InvokeStaticMethod(静态调用)、
    /// ReflectionHelper.InvokeMethod(实例调用)、CreateInstanceInternal(实例化)。
    /// 类型解析(getType/ResolveType)不挂——解析出但用不到的类型无能力,四个漏斗已封使用面。
    /// </para>
    /// </summary>
    internal static class RuntimeTypeGuard
    {
        // 完全禁止的类型全名(三个漏斗共用)
        private static readonly HashSet<string> BlockedTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            // 进程 / 程序域 / 激活器 / 委托 —— 逃逸原语
            "System.Diagnostics.Process",
            "System.Diagnostics.ProcessStartInfo",
            "System.AppDomain",
            "System.Activator",
            "System.Delegate",
            "System.MulticastDelegate",
            // 网络家族
            "System.Net.WebClient",
            "System.Net.Http.HttpClient",
            "System.Net.Sockets.Socket",
            "System.Net.Sockets.TcpClient",
            "System.Net.Sockets.UdpClient",
            "System.Net.HttpWebRequest",
            "System.Net.HttpWebResponse",
            "System.Net.WebRequest",
            "System.Net.WebResponse",
            "System.Net.Dns",
            // 线程/阻塞(协作式超时只在语句边界检查,卡在单次调用内部无法中断)
            "System.Threading.Thread",
            "System.Threading.Monitor",
            "System.Threading.Mutex",
            "System.Threading.Semaphore",
            "System.Threading.SemaphoreSlim",
            "System.Threading.SpinWait",
            "System.Threading.WaitHandle",
            "System.Threading.EventWaitHandle",
            "System.Threading.AutoResetEvent",
            "System.Threading.ManualResetEvent",
            "System.Threading.ManualResetEventSlim",
            "System.Threading.Timer",
            "System.Threading.Tasks.Task",
            "System.Threading.Tasks.TaskFactory",
            "System.Threading.Tasks.TaskScheduler",
            // 反射装载面(静态调用;反射实例的读/写分面由 ReflectionCallGuard 处理)
            "System.Reflection.Assembly",
            // 进程环境(Environment.Exit 直接杀编辑器进程)
            "System.Environment",
            // 指针
            "System.IntPtr",
            "System.UIntPtr",
            // System.IO 实例面(FileInfo/DirectoryInfo/流)——读文件走 File/Directory 静态白名单
            "System.IO.FileInfo",
            "System.IO.DirectoryInfo",
            "System.IO.FileStream",
            "System.IO.StreamReader",
            "System.IO.StreamWriter",
            "System.IO.BinaryReader",
            "System.IO.BinaryWriter",
        };

        // 完全禁止的命名空间前缀(该前缀下任何类型在任何漏斗都拒绝)
        private static readonly string[] BlockedNamespacePrefixes =
        {
            "System.Net",                              // 网络整族
            "System.Reflection.Emit",                  // 动态代码生成整族
            "System.Runtime.InteropServices",          // 非托管面:Marshal/GCHandle/Unsafe
            "UnityEngine.Networking",                  // Unity 网络栈:UnityWebRequest 出网+数据外带(2026-10 P0)
            "UnityEngine.Experimental.Networking",     // 旧版 Networking(同上)
            "Microsoft.Win32",                         // 注册表:Registry/RegistryKey 持久化(2026-10 P0)
            "System.Media",                            // SoundPlayer 同步 HTTP(2026-10 P1)
        };

        // System.IO 命名空间里放行的静态类型:File/Directory 随后由 ValidateIoOperation
        // 收窄到只读方法白名单并做项目根沙箱校验;Path 是纯字符串操作,无 I/O 能力
        private static readonly HashSet<string> AllowedIoStaticTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "File", "Directory", "Path",
        };

        /// <summary>静态调用漏斗:BuiltinFunctions.InvokeStaticMethod 解析出 Type 后调用。</summary>
        public static void ThrowIfStaticCallBlocked(Type type, string methodName)
        {
            if (IsBlockedType(type, out var reason))
                throw Blocked(type, $"static '{methodName}'", reason);
        }

        /// <summary>
        /// 成员访问漏斗(2026-10 批次六 P0-2):属性/字段读写此前完全不经过本守卫——
        /// Environment.UserName 可读、Environment.ExitCode 可写、游戏项目的
        /// private static string _apiKey 可直接读出。在四个读写入口统一挂本检查。
        /// </summary>
        public static void ThrowIfMemberReadBlocked(Type type, string memberName)
        {
            if (IsBlockedType(type, out var reason))
                throw Blocked(type, $"read '{memberName}'", reason);
        }

        /// <summary>同 <see cref="ThrowIfMemberReadBlocked"/>,用于写入路径(含 DebugUtils/PropUtils 的目标对象)。</summary>
        public static void ThrowIfMemberWriteBlocked(Type targetType, string memberName)
        {
            if (IsBlockedType(targetType, out var reason))
                throw Blocked(targetType, $"write '{memberName}'", reason);
        }

        /// <summary>
        /// Release Player 构建(!UNITY_EDITOR &amp;&amp; !DEVELOPMENT_BUILD)下禁止读非公共成员:
        /// 游戏项目的 private static 字段是密钥/令牌存放地,不应被终端环境中的脚本反射读出。
        /// Editor 与 Development Player 保留(开发者调试是设计内能力,DebugUtils 走方法调用不受影响)。
        /// </summary>
        public static void ThrowIfNonPublicReadBlocked(BindingFlags flags)
        {
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
            if ((flags & BindingFlags.NonPublic) != 0)
                throw new ScriptRuntimeException(
                    "Reading non-public members is disabled in Release builds. " +
                    "Use a Development build or the Editor for introspection (DebugUtils.GetFieldValue etc.).");
#endif
        }

        /// <summary>实例调用漏斗:ReflectionHelper.InvokeMethod 入口调用。</summary>
        public static void ThrowIfInstanceCallBlocked(Type targetType, string methodName)
        {
            if (IsBlockedType(targetType, out var reason))
                throw Blocked(targetType, $"'{methodName}'", reason);
        }

        /// <summary>实例化漏斗:CreateInstanceInternal 入口调用(new 表达式与构造调用都汇于此)。</summary>
        public static void ThrowIfInstantiationBlocked(Type type)
        {
            if (IsBlockedType(type, out var reason))
                throw Blocked(type, "instantiation", reason);
        }

        private static bool IsBlockedType(Type type, out string reason)
        {
            reason = string.Empty;
            var fullName = type.FullName;
            if (fullName == null) return false;

            if (BlockedTypeNames.Contains(fullName))
            {
                reason = "blocked type";
                return true;
            }

            var ns = type.Namespace;
            if (ns != null)
            {
                foreach (var prefix in BlockedNamespacePrefixes)
                {
                    if (ns == prefix || ns.StartsWith(prefix + ".", StringComparison.Ordinal))
                    {
                        reason = $"blocked namespace '{prefix}'";
                        return true;
                    }
                }

                // System.IO:除 File/Directory/Path 三个静态类型外全部拒绝
                // (File/Directory 是静态类不会走实例漏斗;Path 在静态漏斗放行)
                if (ns == "System.IO" && !AllowedIoStaticTypes.Contains(type.Name))
                {
                    reason = "System.IO instance surface";
                    return true;
                }
            }

            // 基类链:Task<TResult>、编译器生成的委托类型、Stream 派生自定义类型等
            // 不以全名出现在名单上,按继承族拦截
            for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                var baseName = baseType.FullName;
                if (baseName == null) continue;

                if (BlockedTypeNames.Contains(baseName))
                {
                    reason = $"blocked base type '{baseName}'";
                    return true;
                }

                if (baseType.Namespace == "System.IO")
                {
                    reason = "System.IO instance surface";
                    return true;
                }
            }

            return false;
        }

        private static ScriptRuntimeException Blocked(Type type, string operation, string reason) =>
            new ScriptRuntimeException(
                $"Runtime safety guard: {operation} on type '{type.FullName}' is not allowed ({reason}). " +
                "UCMD scripts cannot reach process/appdomain/network/native/threading/IO-handle capabilities. " +
                "For file reads use System.IO.File.ReadAllText(path) etc., which are sandboxed to the project directory.");
    }
}
