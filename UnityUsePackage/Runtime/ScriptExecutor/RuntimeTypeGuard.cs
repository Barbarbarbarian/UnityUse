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
        /// ReflectionHelper.InvokeMethod(实例调用)、CreateInstanceInternal(实例化)、
        /// 以及属性/字段读写的四个入口(2026-10 批次六起)。
        /// 类型解析(getType/ResolveType)不挂——解析出但用不到的类型无能力,七个漏斗已封使用面。
        /// 类型级名单之外另有成员级名单 BlockedMembers:类型合法但单个成员危险
        /// (Application.OpenURL、EditorApplication.Exit、TypeNameHandling 等),逐成员封。
        /// </para>
        /// <para>
        /// 拒绝消息必须给 agent 变通指引(2026-10 产品决策):引导它改用自己的 host 侧工具、
        /// 把链接/路径放进自己的回复,或请用户手工执行——而不是换个 API 硬闯沙盒。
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
            // Windows 事件日志/性能计数器(系统状态读写面;Mono System.dll 自带)
            "System.Diagnostics.EventLog",
            "System.Diagnostics.PerformanceCounter",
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
            "System.Linq.Expressions",                 // 表达式树：Expression.Lambda(...).Compile() 是
                                                       // 伪造真委托（包装任意 MethodInfo）的铸造路径——
                                                       // 脚本的 lambda 是解释执行的，永不需要表达式树
            "System.Runtime.InteropServices",          // 非托管面:Marshal/GCHandle/Unsafe
            "UnityEngine.Networking",                  // Unity 网络栈:UnityWebRequest 出网+数据外带(2026-10 P0)
            "UnityEngine.Experimental.Networking",     // 旧版 Networking(同上)
            "Microsoft.Win32",                         // 注册表:Registry/RegistryKey 持久化(2026-10 P0)
            "System.Media",                            // SoundPlayer 同步 HTTP(2026-10 P1)
            "Microsoft.VisualBasic",                   // VB 运行时整族(2026-10-23 P0):Interaction.Shell 进程衍生、
                                                       // FileIO.FileSystem 全量写/删(绕过 System.IO 只读白名单)、
                                                       // Devices 网络+键鼠注入——四类封禁集于一身的标准库程序集;
                                                       // 且可被脚本经限定名 getType("…, Microsoft.VisualBasic")
                                                       // 按需装载(ExecutorProcessEscapeTests.E3 实弹证明),按 BCL 面整族封禁
            "UnityEditor.Utils",                       // 编辑器内部工具族(2026-10-23 P1):Utils.Program 是构建管线自用
                                                       // 的 Process 包装——每个宿主在场、点式名可解析、此前不在任何名单;
                                                       // 实弹探针(ExecutorProcessEscapeTests.R1)显示其唯一可用构造吃
                                                       // ProcessStartInfo(已封禁类型)才未遂,属偶然遏制而非设计,整族封禁
                                                       // (该命名空间无任何公开类型,脚本零正当用途,零误伤)
        };

        // System.IO 命名空间里放行的静态类型:File/Directory 随后由 ValidateIoOperation
        // 收窄到只读方法白名单并做项目根沙箱校验;Path 是纯字符串操作,无 I/O 能力
        private static readonly HashSet<string> AllowedIoStaticTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "File", "Directory", "Path",
        };

        // 成员级封禁(2026-10 第二轮审计):类型本身合法,但指定成员是进程衍生原语
        // (拉浏览器/资源管理器/新编辑器实例)、编辑器杀伤(退出/模态冻结)或 JSON 类型注入。
        // 四个漏斗(静态调用/实例调用/读/写)统一检查;值为拒绝后的变通指引。
        // (元组键的默认比较器逐元素用 EqualityComparer<string>.Default,已是 Ordinal)
        private static readonly Dictionary<(string TypeName, string Member), string> BlockedMembers =
            new Dictionary<(string TypeName, string Member), string>
        {
            // 进程衍生:打开浏览器 / 资源管理器 / 默认程序 / 另一个编辑器实例
            {
                ("UnityEngine.Application", "OpenURL"),
                "Put the link in your reply (or open it with your own host tools) instead of launching a browser from Unity."
            },
            {
                ("UnityEditor.EditorUtility", "RevealInFinder"),
                "Present the file with your own tools (e.g. paste its path in your reply) or ask the user to open it manually."
            },
            {
                ("UnityEditor.EditorUtility", "OpenWithDefaultApp"),
                "Present the file with your own tools (e.g. paste its path in your reply) or ask the user to open it manually."
            },
            {
                ("UnityEditor.EditorApplication", "OpenProject"),
                "Opening another project spawns a new Editor process; ask the user to open it manually."
            },
            {
                ("UnityEditor.SceneManagement.EditorSceneManager", "OpenProject"),
                "Opening another project spawns a new Editor process; ask the user to open it manually."
            },
            // 编辑器杀伤:退出编辑器 / 模态对话框冻结主线程(管道会话随主线程一起卡死)
            {
                ("UnityEditor.EditorApplication", "Exit"),
                "Ask the user to close Unity manually when you need the Editor to exit."
            },
            {
                ("UnityEditor.EditorUtility", "DisplayDialog"),
                "Modal dialogs block the Editor main thread and stall this session; talk to the user in your own reply instead."
            },
            {
                ("UnityEditor.EditorUtility", "DisplayDialogComplex"),
                "Modal dialogs block the Editor main thread and stall this session; talk to the user in your own reply instead."
            },
            {
                ("UnityEditor.EditorUtility", "DisplayDialogManual"),
                "Modal dialogs block the Editor main thread and stall this session; talk to the user in your own reply instead."
            },
            // JSON 类型注入:TypeNameHandling 开启后恶意 JSON 可实例化任意类型
            // ($type 字段直通构造器);JsonSerializer 两个属性是同一开关的实例面
            {
                ("Newtonsoft.Json.JsonSerializerSettings", "TypeNameHandling"),
                "Deserializing with type names lets payload JSON instantiate arbitrary types; deserialize into an explicit type with TypeNameHandling left off."
            },
            {
                ("Newtonsoft.Json.JsonSerializerSettings", "TypeNameAssemblyFormat"),
                "Deserializing with type names lets payload JSON instantiate arbitrary types; deserialize into an explicit type with TypeNameHandling left off."
            },
            {
                ("Newtonsoft.Json.JsonSerializer", "TypeNameHandling"),
                "Deserializing with type names lets payload JSON instantiate arbitrary types; deserialize into an explicit type with TypeNameHandling left off."
            },
            {
                ("Newtonsoft.Json.JsonSerializer", "TypeNameAssemblyFormat"),
                "Deserializing with type names lets payload JSON instantiate arbitrary types; deserialize into an explicit type with TypeNameHandling left off."
            },
        };

        /// <summary>静态调用漏斗:BuiltinFunctions.InvokeStaticMethod 解析出 Type 后调用。</summary>
        public static void ThrowIfStaticCallBlocked(Type type, string methodName)
        {
            if (IsBlockedType(type, out var reason))
                throw Blocked(type, $"static '{methodName}'", reason);
            if (IsBlockedMember(type, methodName, out var hint))
                throw BlockedMember(type, $"static '{methodName}'", methodName, hint);
        }

#if UNITY_EDITOR
        /// <summary>
        /// 场景保存 API 的模态前置守卫（2026-10 D9）：SaveOpenScenes / 无显式路径的
        /// SaveScene(scene) 对无标题场景（path == ""，从未保存过）会弹"另存为"模态框——
        /// 阻塞主循环直到人类关闭（基准 T8 实测 75s 探活失败），且关掉后不落盘。
        /// SaveCurrentModifiedScenesIfUserWantsTo 恒为人类交互对话框，脚本永不该调。
        /// 带显式路径的 SaveScene(scene, "Assets/...") 安全放行——正是报错指路的正字法。
        /// 判别式同时是 Scene"isSaved"幻觉类的就地教学：path == "" 即"从未保存"。
        /// 运行于主线程（execute_script 处理器经 dispatcher 上主线程后才会走到这里）。
        /// </summary>
        public static void ThrowIfSceneSaveWouldOpenModal(Type type, string methodName, object[] args)
        {
            // 注意真实命名空间是 UnityEditor.SceneManagement（脚本里 UnityEditor.EditorSceneManager
            // 经别名解析后 FullName 是完整命名空间——包内 BlockedMembers 的键即为证）
            if (type.FullName != "UnityEditor.SceneManagement.EditorSceneManager") return;

            if (methodName == "SaveCurrentModifiedScenesIfUserWantsTo")
            {
                throw Blocked(type, $"static '{methodName}'",
                    "waits for human input (a modal save-changes dialog) — scripts must never block on " +
                    "human interaction. Save explicitly instead: " +
                    "EditorSceneManager.SaveScene(scene, \"Assets/Scenes/name.unity\")");
            }

            if (methodName == "SaveOpenScenes")
            {
                // 场景枚举走运行时侧 SceneManager（Runtime 程序集引用不到 UnityEditor.SceneManagerModule；
                // 编辑器下两者枚举同一份场景状态，判别式只需 scene.path）
                var count = UnityEngine.SceneManagement.SceneManager.sceneCount;
                for (var i = 0; i < count; i++)
                {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (string.IsNullOrEmpty(scene.path))
                    {
                        var sceneName = string.IsNullOrEmpty(scene.name) ? "Untitled" : scene.name;
                        throw Blocked(type, $"static '{methodName}'",
                            $"would open a blocking Save-As modal for the untitled scene '{sceneName}' " +
                            "(path == \"\" — never saved) and save NOTHING; the editor main loop blocks until " +
                            "a human closes the dialog (benchmark measured 75s of unresponsiveness). " +
                            $"Save it explicitly first: EditorSceneManager.SaveScene(scene, \"Assets/Scenes/{sceneName}.unity\")");
                    }
                }
            }

            if (methodName == "SaveScene" && args != null && args.Length == 1 &&
                args[0] is UnityEngine.SceneManagement.Scene s && string.IsNullOrEmpty(s.path))
            {
                var sceneName2 = string.IsNullOrEmpty(s.name) ? "Untitled" : s.name;
                throw Blocked(type, $"static '{methodName}'",
                    $"would open a blocking Save-As modal for the untitled scene '{sceneName2}' (no explicit path " +
                    "given; path == \"\" means never saved). Pass one: " +
                    $"EditorSceneManager.SaveScene(scene, \"Assets/Scenes/{sceneName2}.unity\")");
            }
        }
#endif

        /// <summary>
        /// 成员访问漏斗(2026-10 批次六 P0-2):属性/字段读写此前完全不经过本守卫——
        /// Environment.UserName 可读、Environment.ExitCode 可写、游戏项目的
        /// private static string _apiKey 可直接读出。在四个读写入口统一挂本检查。
        /// </summary>
        public static void ThrowIfMemberReadBlocked(Type type, string memberName)
        {
            if (IsBlockedType(type, out var reason))
                throw Blocked(type, $"read '{memberName}'", reason);
            if (IsBlockedMember(type, memberName, out var hint))
                throw BlockedMember(type, $"read '{memberName}'", memberName, hint);
        }

        /// <summary>同 <see cref="ThrowIfMemberReadBlocked"/>,用于写入路径(含 DebugUtils/PropUtils 的目标对象)。</summary>
        public static void ThrowIfMemberWriteBlocked(Type targetType, string memberName)
        {
            if (IsBlockedType(targetType, out var reason))
                throw Blocked(targetType, $"write '{memberName}'", reason);
            if (IsBlockedMember(targetType, memberName, out var hint))
                throw BlockedMember(targetType, $"write '{memberName}'", memberName, hint);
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
            if (IsBlockedMember(targetType, methodName, out var hint))
                throw BlockedMember(targetType, $"'{methodName}'", methodName, hint);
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

            if (MatchesBlockedNamespace(type.Namespace, out var prefix))
            {
                reason = $"blocked namespace '{prefix}'";
                return true;
            }

            // System.IO:除 File/Directory/Path 三个静态类型外全部拒绝
            // (File/Directory 是静态类不会走实例漏斗;Path 在静态漏斗放行)
            if (type.Namespace == "System.IO" && !AllowedIoStaticTypes.Contains(type.Name))
            {
                reason = "System.IO instance surface";
                return true;
            }

            // 基类链:Task<TResult>、编译器生成的委托类型、Stream 派生自定义类型等
            // 不以全名出现在名单上,按继承族拦截;被禁命名空间的派生类型(如自定义
            // DownloadHandler)同样继承其成员面,前缀也要查
            for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                var baseName = baseType.FullName;
                if (baseName != null)
                {
                    if (BlockedTypeNames.Contains(baseName))
                    {
                        reason = $"blocked base type '{baseName}'";
                        return true;
                    }

                    if (MatchesBlockedNamespace(baseType.Namespace, out var basePrefix))
                    {
                        reason = $"blocked base namespace '{basePrefix}'";
                        return true;
                    }
                }

                if (baseType.Namespace == "System.IO")
                {
                    reason = "System.IO instance surface";
                    return true;
                }
            }

            return false;
        }

        private static bool MatchesBlockedNamespace(string? ns, out string matchedPrefix)
        {
            matchedPrefix = string.Empty;
            if (ns == null) return false;

            foreach (var prefix in BlockedNamespacePrefixes)
            {
                if (ns == prefix || ns.StartsWith(prefix + ".", StringComparison.Ordinal))
                {
                    matchedPrefix = prefix;
                    return true;
                }
            }
            return false;
        }

        private static bool IsBlockedMember(Type type, string member, out string hint)
        {
            hint = string.Empty;
            var fullName = type.FullName;
            if (fullName == null) return false;

            return BlockedMembers.TryGetValue((fullName, member), out hint);
        }

        /// <summary>
        /// 真委托值的能力面拒绝文案（2026-10 委托封禁）：直呼/传参/成员写三个漏斗共用骨架。
        /// 沙盒只执行脚本自己写的代码（ScriptLambda）——从 .NET 拿到的委托（反射造的、事件
        /// 读出的、API 返回的）背后是未经检查的任意方法，一律视为惰性数据。
        /// </summary>
        internal static string DelegateValueBlockedMessage(string operation, string alternative) =>
            $"{operation} a .NET delegate value is not allowed in UCMD. Delegates obtained from .NET " +
            "(reflection, events, API returns) may wrap arbitrary unchecked code, so the sandbox treats them " +
            "as inert data and only executes lambdas authored in the script (x => ...). " + alternative;

        /// <summary>类型级/命名空间级拒绝的统一变通指引:文件读走沙箱白名单,
        /// host 级动作改用 agent 自己的工具或请用户手工执行。</summary>
        private const string GuidanceTail =
            "For sandboxed file reads use System.IO.File.ReadAllText(path) (project directory only). " +
            "For actions outside Unity — spawning processes, opening files or URLs, system settings — " +
            "use your own host-side tools, or ask the user to perform them manually.";

        private static ScriptRuntimeException Blocked(Type type, string operation, string reason) =>
            new ScriptRuntimeException(
                $"Runtime safety guard: {operation} on type '{type.FullName}' is not allowed ({reason}). " +
                GuidanceTail);

        private static ScriptRuntimeException BlockedMember(Type type, string operation, string member, string hint) =>
            new ScriptRuntimeException(
                $"Runtime safety guard: {operation} on type '{type.FullName}' is not allowed (blocked member '{member}'). " +
                hint);
    }
}
