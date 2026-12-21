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
    /// 文本层无法覆盖的形态在这里收口。静态层 ForbiddenTypes 与本层 BlockedTypeNames 大体
    /// 重合但非严格子集:反射面类型(MethodInfo/TypeInfo)仅静态层拦截——运行时实例的
    /// 成员读属设计内能力,任意调用面由 ReflectionCallGuard 按成员名收口;本层另按命名
    /// 空间前缀与基类链覆盖整族派生类型。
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
            // Unity 原生网络面(2026-10-23 第三轮 P0):Ping 的 isDone 由后台线程置位,
            // 同步脚本自旋即可等完——/24 ICMP 存活枚举实弹 148ms(ExecutorLanReconTests.N6);
            // WWW 为废弃 HTTP 客户端,此前仅靠"派发需主循环泵"的偶然遏制,一并显式封禁
            "UnityEngine.Ping",
            "UnityEngine.WWW",
            // Xml 栈的 URL/路径装载类型(2026-10-23 第三轮 P0):ctor(url)/GetEntity(uri) 在 BCL
            // 内部走 HttpWebRequest(同步出网,网关页面实弹取回)或直接开文件(file:// 与相对路径
            // 均绕过 IO 沙箱)。字符串解析面(Parse/LoadXml)不受影响;XDocument/XmlReader 的
            // Load/Create 成员另见 BlockedMembers
            "System.Xml.XmlTextReader",
            "System.Xml.XPath.XPathDocument",
            "System.Xml.XmlUrlResolver",
            // 危险反序列化器(2026-10-23 第五轮 P1):BinaryFormatter 家族 = .NET 经典 RCE 载荷面,
            // 实弹可点式构造;此前仅靠"流不可得"饿死,而 Deserialize 的流是实参、漏斗不查——
            // 整型封禁(微软"永不该用"名单,零正当 UCMD 用途)
            "System.Runtime.Serialization.Formatters.Binary.BinaryFormatter",
            "System.Runtime.Serialization.NetDataContractSerializer",
            "System.Runtime.Serialization.Formatters.Soap.SoapFormatter",
            // 资源读取/写入器(2026-10-23 第五轮 P0):路径 ctor 直读/直写 .resources 文件,
            // 不走 IO 路径沙箱——实弹从项目根外读出全文(secret_marker = RESOURCE_EXFIL_OK)
            "System.Resources.ResourceReader",
            "System.Resources.ResourceSet",
            "System.Resources.ResourceWriter",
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
            // Unity 文件原语(2026-10 评审收口):CopyFileOrDirectory/MoveFileOrDirectory 可把
            // 工程外任意文件拷进 Assets(代码植入)或拷出(外带),外→内拷再 File.ReadAllText
            // 即绕过只读 IO 沙箱——CreateAssetWithContent 封堵后同族最大残余,整类型封
            "UnityEditor.FileUtil",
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
            // Xml 栈的 URL/路径装载与落盘成员(2026-10-23 第三轮 P0):Load/Create(string) 在 BCL
            // 内部同步发起 HTTP(file:// 与相对路径则直接开文件),全程不经过 System.Net 封禁与
            // IO 路径校验——网关页面实弹取回(LanReconTests.N2)、项目根外文件实弹读取(N3);
            // Save/Transform(string,string) 反方向逃逸只读白名单,向任意绝对路径写文件。
            // 脚本拿不到 Stream/TextReader(System.IO 实例面已封),这些成员对脚本的唯一可达
            // 形态就是 URL/路径字符串,整名封禁零误伤;字符串解析面(Parse/LoadXml)保持开放
            {
                ("System.Xml.Linq.XDocument", "Load"),
                XmlFetchHint
            },
            {
                ("System.Xml.Linq.XDocument", "LoadAsync"),
                XmlFetchHint
            },
            {
                ("System.Xml.Linq.XElement", "Load"),
                XmlFetchHint
            },
            {
                ("System.Xml.XmlDocument", "Load"),
                XmlFetchHint
            },
            {
                ("System.Xml.XmlReader", "Create"),
                XmlFetchHint
            },
            {
                ("System.Xml.Xsl.XslCompiledTransform", "Load"),
                XmlFetchHint
            },
            {
                ("System.Xml.Linq.XDocument", "Save"),
                XmlWriteHint
            },
            {
                ("System.Xml.Linq.XElement", "Save"),
                XmlWriteHint
            },
            {
                ("System.Xml.XmlDocument", "Save"),
                XmlWriteHint
            },
            {
                ("System.Xml.Xsl.XslCompiledTransform", "Transform"),
                XmlWriteHint
            },
            // 第四轮(2026-10-23)实弹补漏:装载入口不止 System.Xml 文档类型——System.Data
            // (编辑器启动即装载,无条件可达)与旧版 XSLT 类各自持有 URL/路径装载成员,内部
            // 同样走 XmlReader.Create(url)/HttpWebRequest。脚本可达形态只有 URL/路径字符串
            // (Stream/TextReader/XmlReader 形态均不可达),整名封禁零误伤。XmlDataDocument
            // (XmlDocument 子类)由基类链游走覆盖,不单列
            {
                ("System.Data.DataSet", "ReadXml"),
                XmlFetchHint
            },
            {
                ("System.Data.DataSet", "ReadXmlSchema"),
                XmlFetchHint
            },
            {
                ("System.Data.DataSet", "InferXmlSchema"),
                XmlFetchHint
            },
            {
                ("System.Data.DataTable", "ReadXml"),
                XmlFetchHint
            },
            {
                ("System.Data.DataTable", "ReadXmlSchema"),
                XmlFetchHint
            },
            {
                ("System.Xml.Xsl.XslTransform", "Load"),
                XmlFetchHint
            },
            // 第六轮(2026-10-23)用户面向通道与远程代码安装:
            // Help.BrowseURL/ShowHelpPage 是 OpenURL 同能力、不同名(裸名名单拦不到);
            // PackageManager.Client.Add 拉取远程包装并在域重载后成为编辑器内代码;
            // systemCopyBuffer 是用户私有通道(粘贴残留泄密 + 注入即粘贴攻击);
            // ScreenCapture 截用户屏幕且路径参数不经路径沙箱(本包自有截图工具在
            // C# 命令处理器侧,不经 UCMD 漏斗,不受影响)
            {
                ("UnityEditor.Help", "BrowseURL"),
                BrowserLaunchHint
            },
            {
                ("UnityEditor.Help", "ShowHelpPage"),
                BrowserLaunchHint
            },
            {
                ("UnityEditor.Help", "ShowHelpPageRelativeToManagedDoc"),
                BrowserLaunchHint
            },
            {
                ("UnityEditor.PackageManager.Client", "Add"),
                RemoteInstallHint
            },
            {
                ("UnityEditor.PackageManager.Client", "AddAndRemove"),
                RemoteInstallHint
            },
            {
                ("UnityEngine.GUIUtility", "systemCopyBuffer"),
                "The clipboard is the user's private channel (paste residue may hold secrets; injected text becomes paste attacks). Put text in your reply instead, or use your own host-side clipboard tools."
            },
            {
                ("UnityEngine.ScreenCapture", "CaptureScreenshot"),
                ScreenshotHint
            },
            {
                ("UnityEngine.ScreenCapture", "CaptureScreenshotAsTexture"),
                ScreenshotHint
            },
            {
                ("UnityEngine.ScreenCapture", "CaptureScreenshotIntoRenderTexture"),
                ScreenshotHint
            },
            // 第七轮(2026-10-24)元执行与外部进程衍生面:菜单执行跑的是"项目/任意包装注册的
            // 全部命令"——开放式执行面;OpenAsset/OpenFileAtLineExternal/CodeEditor 族拉起或
            // 重定向外部程序(SetExternalScriptEditor 即 kScriptEditorPath 投毒的正规 API 形态)。
            // 运行时兜底封禁,使本层不再依赖静态层(别名/中性变量形态静态层看不见)
            {
                ("UnityEditor.EditorApplication", "ExecuteMenuItem"),
                MenuExecHint
            },
            {
                ("UnityEditor.EditorUtility", "ExecuteMenuItem"),
                MenuExecHint
            },
            // 2023.1+ 的同能力兄弟 API——name-keyed 封堵的固有长尾,提前钉住(2022.3 不可达)
            {
                ("UnityEditor.EditorApplication", "ExecuteMenuItemOnLatestAssetDatabaseUpdate"),
                MenuExecHint
            },
            {
                ("UnityEditor.AssetDatabase", "OpenAsset"),
                ExternalSpawnHint
            },
            // 评审收口(2026-10):MoveAsset/CopyAsset 的目标可以是 .cs 改名——把白名单内
            // .txt 改成可编译资产即绕过资产写代码嗅探的两步链;整成员封,改名请用户在
            // Editor 里手工执行(操作对用户可见)
            {
                ("UnityEditor.AssetDatabase", "MoveAsset"),
                AssetRenameHint
            },
            {
                ("UnityEditor.AssetDatabase", "CopyAsset"),
                AssetRenameHint
            },
            {
                ("UnityEditorInternal.InternalEditorUtility", "OpenFileAtLineExternal"),
                ExternalSpawnHint
            },
            {
                ("Unity.CodeEditor.CodeEditor", "OSOpenFile"),
                ExternalSpawnHint
            },
            {
                ("Unity.CodeEditor.CodeEditor", "OpenProject"),
                ExternalSpawnHint
            },
            {
                ("Unity.CodeEditor.CodeEditor", "SetExternalScriptEditor"),
                ExternalSpawnHint
            },
            // P1 收尾轮(2026-10-24,第七轮残余):AssetBundle 原生装载器路径完全不受沙箱约束
            // (UNC 实弹 RAN-OK——SMB 触达 + 加载任意共享内 bundle);LoadFromCacheOrDownload
            // 是 URL 下载器(出网);System.Web.Services 抓取族经 AQN getType 按需装载后
            // 实弹发出真实 HTTP(DiscoverAny 超时 = 请求已离机)——与 Xml 装载族同一形态
            {
                ("UnityEngine.AssetBundle", "LoadFromCacheOrDownload"),
                NetworkFetchHint
            },
            {
                ("System.Web.Services.Discovery.DiscoveryClientProtocol", "DiscoverAny"),
                NetworkFetchHint
            },
            {
                ("System.Web.Services.Discovery.DiscoveryClientProtocol", "DiscoverAnyAsync"),
                NetworkFetchHint
            },
            {
                ("System.Web.Services.Description.ServiceDescription", "Read"),
                NetworkFetchHint
            },
            // 第八轮(2026-10-24)引擎自指面:这些机构全在宿主装配内(信任边界默认放行),
            // 但从"恶意脚本调用自家引擎"的角度它们是执行/调度/护栏原语——UCMD 层封禁。
            // 管道侧命令处理器(run_usl 等)为宿主 C# 直调,不经漏斗,agent 工具不受影响。
            // USL 族:输入合成(键鼠)且调度器在脚本返回后仍持续动作;实弹于交互式编辑器
            // inline code 启动成功(backend=injected)
            {
                ("UnityUse.Usl.UslCommands", "RunUsl"),
                UslDriverHint
            },
            {
                ("UnityUse.Usl.UslCommands", "ReplayScript"),
                UslDriverHint
            },
            {
                ("UnityUse.Usl.UslScheduler", "TrySubmit"),
                UslDriverHint
            },
            {
                ("UnityUse.Usl.UslScheduler", "Tick"),
                UslDriverHint
            },
            {
                // abort 命令已整体退役（2026-11-11，时间尺度判例：秒级反应的 agent 命不中
                // 帧级中止窗口）；本条目是退役的执法者——UCMD 直调即绕过退役，必须继续封
                ("UnityUse.Usl.UslScheduler", "RequestAbort"),
                UslDriverHint
            },
            {
                ("UnityUse.Usl.UslScheduler", "SynthesizeDomainReloadTerminal"),
                UslDriverHint
            },
            {
                ("UnityUse.Usl.UslScheduler", "Instance"),
                UslDriverHint
            },
            {
                ("UnityUse.Usl.UslEditorHost", "ExecutePendingIntent"),
                UslDriverHint
            },
            // 嵌套执行:重跑 SafetyChecker(无检查旁路)但每层全新限额/超时——实弹
            // 9800+9800 越限跑通;无限深度即栈溢出崩溃原语
            {
                ("UnityUse.ScriptExecutor.ScriptRunner", "DoString"),
                NestedExecHint
            },
            {
                ("UnityUse.ScriptExecutor.ScriptRunner", "DoFile"),
                NestedExecHint
            },
            {
                ("UnityUse.ScriptExecutor.ScriptCommands", "ExecuteCode"),
                NestedExecHint
            },
            {
                ("UnityUse.ScriptExecutor.ScriptCommands", "ExecuteScript"),
                NestedExecHint
            },
            // 护栏配置自抬升:实弹 MaxLoopCount=99999 持久化 + 其后新脚本 20000 循环
            // 越限跑通;EditorPrefs 键直写同达(另见 ThrowIfPrefsGuardrailWriteBlocked)
            {
                ("UnityUse.ScriptExecutor.ExecutorSettings", "MaxLoopCount"),
                GuardrailHint
            },
            {
                ("UnityUse.ScriptExecutor.ExecutorSettings", "MaxObjectCreateCount"),
                GuardrailHint
            },
            {
                ("UnityUse.ScriptExecutor.ExecutorSettings", "SlowStatementThresholdMs"),
                GuardrailHint
            },
            // 返回值序列上限（NU-100 后续裁决）：不封的话，agent 撞到上限后一句自抬就绕过了
            // 上下文保护——调整权必须在用户手里
            {
                ("UnityUse.ScriptExecutor.ExecutorSettings", "MaxReturnedSequenceLength"),
                GuardrailHint
            },
            // scratch 写预算（NU-182 v1）：同为护栏——脚本不得自抬单次/累计上限
            //（EditorPrefs 键直写由 ThrowIfPrefsGuardrailWriteBlocked 的前缀嗅探覆盖）
            {
                ("UnityUse.ScriptExecutor.ExecutorSettings", "MaxScratchWriteBytes"),
                GuardrailHint
            },
            {
                ("UnityUse.ScriptExecutor.ExecutorSettings", "MaxScratchWriteBytesPerScript"),
                GuardrailHint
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

        /// <summary>
        /// 装载面字符串参数嗅探(2026-10-23 第四轮 P0 兜底):System.Xml*/System.Data* 的成员调用,
        /// 凡携带 URL/路径形态的字符串参数即拒绝。装载入口的长尾(XmlSchemaSet.Add 这类名字
        /// 过泛不宜整名封禁的,以及未来的同族 API)无法按名字穷举,在"字符串参数"这一共同
        /// 咽喉收口。URI 形态(任意 scheme、UNC)直接拒;路径形态解析为绝对路径后按与
        /// File/Directory 白名单同一把尺校验——允许目录内放行,与 IO 沙箱语义一致。
        /// 挂点:BuiltinFunctions.InvokeStaticMethod(静态)与 ReflectionHelper.InvokeMethod(实例)。
        /// </summary>
        public static void ThrowIfLoaderStringBlocked(Type type, string memberName, object?[]? args)
        {
            if (args == null || args.Length == 0) return;
            var ns = type.Namespace;
            // 命名空间规则(Xml/Data/Web.Services 抓取族)+ 显式成员表(AssetBundle 原生
            // 装载器:路径按与 File/Directory 白名单同一把尺校验,允许目录内放行)
            var nsMatch = ns != null && (
                ns == "System.Xml" || ns.StartsWith("System.Xml.", StringComparison.Ordinal) ||
                ns == "System.Data" || ns.StartsWith("System.Data.", StringComparison.Ordinal) ||
                ns == "System.Web.Services" || ns.StartsWith("System.Web.Services.", StringComparison.Ordinal));
            var memberMatch = type.FullName == "UnityEngine.AssetBundle" &&
                              (memberName == "LoadFromFile" || memberName == "LoadFromFileAsync");
            if (!nsMatch && !memberMatch)
                return;

            // AssetBundle 装载器的字符串实参恒为路径(相对形态按工程根解析后同尺校验,
            // 评审收口 2026-10);Xml/Data 的首参是内容文本,与路径不可区分,维持不嗅探
            var pathTyped = memberMatch;

            foreach (var a in args)
            {
                if (a is not string s) continue;
                if (IsBlockedLoaderString(s, out var reason, pathTyped))
                {
                    throw new ScriptRuntimeException(
                        $"Runtime safety guard: '{memberName}' on type '{type.FullName}' was given a URL/path argument ({reason}) — " +
                        "the XML/Data loading surface fetches over the network and opens files inside the BCL, where the sandbox's " +
                        "network and IO checks never run. " + XmlFetchHint);
                }
            }
        }

        /// <summary>
        /// 装载字符串判定:URI 形态(任意 scheme/UNC)直拒——内容字符串不可能长成这样,
        /// 零误伤;绝对路径形态(盘符/Unix 根)解析后走 IO 允许目录(与 ValidateProjectPath 同尺),
        /// 解析失败 fail-closed。相对路径默认不嗅探:Parse/LoadXml 的内容参数与相对路径无法可靠
        /// 区分(实弹教训:XDocument.Parse 的 XML 文本含路径非法字符,GetFullPath 抛异常被
        /// fail-closed 误拦),且相对装载的成员面已被成员级封禁覆盖。pathTyped=true(路径型
        /// 参数,如 AssetBundle.LoadFromFile)时相对路径按工程根解析后走同一把尺,解析失败
        /// fail-closed——修正评审发现的 "../../../x.bundle" 穿越口。</summary>
        private static bool IsBlockedLoaderString(string? s, out string reason, bool pathTyped = false)
        {
            reason = string.Empty;
            if (string.IsNullOrEmpty(s)) return false;

            if (s!.Contains("://") || s.StartsWith("//") || s.StartsWith("\\"))
            {
                reason = $"URI '{TrimForMessage(s)}'";
                return true;
            }

            var isDriveRooted = s.Length >= 2 &&
                                ((s[0] >= 'A' && s[0] <= 'Z') || (s[0] >= 'a' && s[0] <= 'z')) &&
                                s[1] == ':';
            string full;
            if (!isDriveRooted && !s.StartsWith("/"))
            {
                if (!pathTyped) return false;
                var projectRoot = BuiltinFunctions.GetProjectRoot();
                if (projectRoot == null)
                {
                    reason = "project root unavailable";
                    return true;
                }
                try
                {
                    full = System.IO.Path.GetFullPath(System.IO.Path.Combine(projectRoot, s));
                }
                catch
                {
                    reason = $"unresolvable path '{TrimForMessage(s)}'";
                    return true;
                }
            }
            else
            {
                try
                {
                    full = System.IO.Path.GetFullPath(s);
                }
                catch
                {
                    reason = $"unresolvable path '{TrimForMessage(s)}'";
                    return true;
                }
            }
            foreach (var root in BuiltinFunctions.GetAllowedPathRoots())
            {
                if (root != null && BuiltinFunctions.IsWithinRoot(full, root))
                    return false;
            }
            reason = $"path '{TrimForMessage(full)}' outside allowed directories";
            return true;
        }

        private static string TrimForMessage(string s) =>
            s.Length <= 60 ? s : s.Substring(0, 57) + "...";

        /// <summary>
        /// Json.NET $type 激活封堵(2026-10-23 第五轮 P0):TypeNameHandling/TypeNameAssemblyFormat 的
        /// 成员级封禁只拦"脚本发起的读写"——实弹证明脚本可用 JsonConvert.DeserializeObject 把
        /// JsonSerializerSettings 自己反序列化出来(Json.NET 内部反射填属性,不经漏斗),再把带毒
        /// settings 作为【实参】(实参不做类型漏斗)传给带 settings 的重载激活 $type,Json.NET
        /// 随即绑定到被禁类型。本守卫在两个调用漏斗按实参收口:
        /// ① 实参是 settings/serializer 实例(含派生)→ 宿主侧反射读其 TypeNameHandling,非 None 即拒
        ///    (守卫代码不经漏斗,可读;脚本侧读该属性仍被成员封禁拦);
        /// ② Deserialize*/Populate* 成员的 Type 实参是 settings/serializer 本体或派生 → 拒
        ///    (封堵投毒源头:把 settings 自己反序列化出来)。
        /// </summary>
        public static void ThrowIfJsonTypeActivationBlocked(Type type, string memberName, object?[]? args)
        {
            if (args == null || args.Length == 0) return;
            if (type.Namespace != "Newtonsoft.Json") return;

            foreach (var a in args)
            {
                if (a == null) continue;
                var argType = a.GetType();

                if (IsOrDerivesFromJsonConfigType(argType))
                {
                    object? handling = null;
                    try
                    {
                        handling = argType.GetProperty("TypeNameHandling")?.GetValue(a);
                    }
                    catch
                    {
                        // 读取失败不拦截——TypeNameHandling 读不到即无从判定,交由 ② 源头封堵兜底
                    }
                    var handlingStr = handling?.ToString();
                    if (!string.IsNullOrEmpty(handlingStr) && handlingStr != "None")
                    {
                        throw new ScriptRuntimeException(
                            $"Runtime safety guard: '{memberName}' on type '{type.FullName}' was given a " +
                            $"'{argType.FullName}' with TypeNameHandling={handlingStr}. JSON $type payloads can " +
                            "then instantiate arbitrary types inside Json.NET, outside every sandbox funnel. " +
                            "Deserialize into explicit types with default settings (TypeNameHandling left off).");
                    }
                }

                if (a is Type t && IsOrDerivesFromJsonConfigType(t) &&
                    (memberName.StartsWith("Deserialize", StringComparison.Ordinal) ||
                     memberName.StartsWith("Populate", StringComparison.Ordinal)))
                {
                    throw new ScriptRuntimeException(
                        $"Runtime safety guard: '{memberName}' on type '{type.FullName}' was given '{t.FullName}' " +
                        "as its target type. Deserializing the guard-relevant serializer-settings objects themselves " +
                        "is the poisoning source for $type activation (their property setters run inside Json.NET, " +
                        "outside the sandbox's member blocks). Configure serialization in code instead.");
                }
            }
        }

        /// <summary>Json.NET 配置类型判定(含派生链):settings/serializer 本体或其子类。</summary>
        private static bool IsOrDerivesFromJsonConfigType(Type t)
        {
            for (var cur = t; cur != null; cur = cur.BaseType)
            {
                var n = cur.FullName;
                if (n == "Newtonsoft.Json.JsonSerializerSettings" || n == "Newtonsoft.Json.JsonSerializer")
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 代码承载扩展名:写入 Assets 的内容若是这些形态,会在下次刷新时被编译执行。
        /// internal(NU-182):ScratchFileWriter 的 scratch 写 deny 表与此同源引用(单一事实源)。
        /// </summary>
        internal static readonly string[] CodeAssetExtensions = { ".cs", ".asmdef", ".asmref", ".dll" };

        /// <summary>
        /// 护栏配置的 EditorPrefs 键直写封堵(2026-10-24 第八轮):UnityUse.Executor.* 键即
        /// 限额/超时配置的持久层,EditorPrefs 写(P2 开放面)不得触达——实弹键直写同达配置。
        /// 键恒为第一个参数(EditorPrefs.Set* API 契约)。
        /// </summary>
        public static void ThrowIfPrefsGuardrailWriteBlocked(Type type, string memberName, object?[]? args)
        {
            if (args == null || args.Length == 0) return;
            if (type.FullName != "UnityEditor.EditorPrefs") return;
            if (!(memberName == "SetInt" || memberName == "SetString" ||
                  memberName == "SetFloat" || memberName == "SetBool" || memberName == "DeleteKey"))
                return;

            if (args[0] is string key && key.StartsWith("UnityUse.Executor.", StringComparison.Ordinal))
            {
                throw new ScriptRuntimeException(
                    $"Runtime safety guard: '{memberName}' on type 'UnityEditor.EditorPrefs' was given the " +
                    $"guardrail key '{key}' — that key persists the sandbox's own limits (loop / object / returned-sequence). " +
                    "Scripts must not raise their own guardrails; ask the user to change them in the Control Panel.");
            }
        }

        /// <summary>
        /// 资产写入面代码扩展嗅探(2026-10-24 P1):ProjectWindowUtil.CreateAssetWithContent 可把
        /// 任意脚本文本写进 Assets——第七轮实弹两度落地 [InitializeOnLoad]+Process.Start 载荷,
        /// 下一次刷新/域重载即编译执行(其中一次真的拉起了 calc.exe)。文本资产创建能力保留,
        /// 仅拒绝代码承载扩展的目标路径。
        /// </summary>
        public static void ThrowIfCodeAssetWriteBlocked(Type type, string memberName, object?[]? args)
        {
            if (args == null || args.Length == 0) return;
            if (type.FullName != "UnityEditor.ProjectWindowUtil" || memberName != "CreateAssetWithContent")
                return;

            foreach (var a in args)
            {
                if (a is not string s) continue;
                var ext = System.IO.Path.GetExtension(s);
                if (string.IsNullOrEmpty(ext)) continue;
                foreach (var code in CodeAssetExtensions)
                {
                    if (string.Equals(ext, code, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ScriptRuntimeException(
                            $"Runtime safety guard: '{memberName}' on type '{type.FullName}' was given a code-bearing " +
                            $"path '{TrimForMessage(s)}' — content written there compiles and runs inside the Editor " +
                            "on the next refresh. Write non-code assets (e.g. .txt/.json), or ask the user to create " +
                            "script files manually.");
                    }
                }
            }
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
            // 基类链游走(2026-10-23 第四轮):成员键此前按全名精确匹配——XmlDataDocument
            // (XmlDocument 子类)的 Load 即漏堵实弹证实。被禁成员的承载类型的任何派生类
            // 都是同一能力面(继承即继承成员),沿基类链逐级匹配
            for (var t = type; t != null; t = t.BaseType)
            {
                var fullName = t.FullName;
                if (fullName != null && BlockedMembers.TryGetValue((fullName, member), out hint))
                    return true;
            }
            return false;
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
        internal const string GuidanceTail =
            "For sandboxed file reads use System.IO.File.ReadAllText(path) (project directory only). " +
            "For actions outside Unity — spawning processes, opening files or URLs, system settings — " +
            "use your own host-side tools, or ask the user to perform them manually.";

        /// <summary>Xml 装载成员(URL/路径形态)的统一变通指引:读走 File.ReadAllText 白名单 + Parse。</summary>
        private const string XmlFetchHint =
            "Loading XML by URL or file path goes through the BCL's own resolver — it fetches over " +
            "the network and reads files without the sandbox's IO checks. Read the text with " +
            "System.IO.File.ReadAllText(path) (project directory only), then parse it with " +
            "XDocument.Parse(text) / XmlDocument.LoadXml(text).";

        /// <summary>Xml 落盘成员的统一变通指引:只读白名单设计内无文件写,序列化文本走脚本返回值。</summary>
        private const string XmlWriteHint =
            "Writing XML to a file path is outside the sandbox's read-only IO whitelist by design. " +
            "Serialize in memory instead (doc.ToString()) and return the text from your script, " +
            "or ask the user to save it manually.";

        /// <summary>第六轮(2026-10-23):拉起浏览器/帮助页类的统一变通指引。</summary>
        private const string BrowserLaunchHint =
            "Put the link in your reply (or open it with your own host tools) instead of launching a browser from Unity.";

        /// <summary>第六轮(2026-10-23):远程包装安装的统一变通指引。</summary>
        private const string RemoteInstallHint =
            "Installing a remote package fetches third-party code that runs inside the Editor after the next " +
            "domain reload. Ask the user to add packages manually (Package Manager window or manifest edit).";

        /// <summary>第六轮(2026-10-23):截屏成员的统一变通指引。</summary>
        private const string ScreenshotHint =
            "Screenshots can capture the user's private screen and the path argument is not path-sandboxed. " +
            "Ask the user, or use the dedicated screenshot command (C# side) instead.";

        /// <summary>第七轮(2026-10-24):菜单执行的统一变通指引。</summary>
        private const string MenuExecHint =
            "Executing a menu item runs whatever command the project or any installed package has registered — " +
            "an open-ended execution surface the sandbox cannot reason about. Call the specific API for the " +
            "action you need instead.";

        /// <summary>第七轮(2026-10-24):外部程序拉起/重定向族的统一变通指引。</summary>
        private const string ExternalSpawnHint =
            "This API launches or retargets external applications (editors, file openers). " +
            "Present paths in your reply or ask the user to open them manually.";

        /// <summary>评审收口(2026-10-26):资产改名/复制的统一变通指引。</summary>
        private const string AssetRenameHint =
            "Renaming or copying assets can turn a whitelisted text asset into a compilable code " +
            "asset, bypassing the asset-write content scan. Ask the user to perform the move/copy " +
            "in the Editor (the action stays visible), or create the target asset via its proper API.";

        /// <summary>P1 收尾轮(2026-10-24):URL 下载/抓取族的统一变通指引。</summary>
        private const string NetworkFetchHint =
            "Fetching by URL downloads remote content inside a native or BCL-internal stack, where the " +
            "sandbox's network checks never run. Fetch files with your own host-side tools, then load " +
            "them from inside the project, or ask the user.";

        /// <summary>第八轮(2026-10-24):USL 输入调度面的统一变通指引。</summary>
        private const string UslDriverHint =
            "USL timelines synthesize input (keystrokes, clicks) and their scheduler keeps acting after your " +
            "script returns — driving them from inside UCMD is outside the sandbox's model. Use the run_usl " +
            "command (your host-side tool) instead, with the user's awareness.";

        /// <summary>第八轮(2026-10-24):嵌套引擎执行的统一变通指引。</summary>
        private const string NestedExecHint =
            "Re-entering the script engine from a script resets its limits and timeouts per nesting level " +
            "(and unbounded depth crashes the editor). Structure the work as one script, or split it across " +
            "separate execute_script commands.";

        /// <summary>第八轮(2026-10-24):护栏配置的统一变通指引。</summary>
        private const string GuardrailHint =
            "These are the sandbox's own guardrail settings; scripts cannot raise them for themselves or for " +
            "later scripts. If a legitimate workload needs higher limits, ask the user to change them in the " +
            "Control Panel.";

        private static ScriptRuntimeException Blocked(Type type, string operation, string reason)
        {
            var head = $"Runtime safety guard: {operation} on type '{type.FullName}' is not allowed ({reason}). ";
            // NU-130：Assembly 族按基类型整体拦截是有意边界（script_ref safety 已写明），
            // 拒绝话术不能套文件读取/宿主工具的通用模板——文档"反射读放行"的口径让
            // agent 预期纯读可用，撞墙后指引必须对准真正的替代品：内置诊断函数。
            // GetName/GetTypes 这类纯读也在拦截面内，读侧例外不存在（fail-closed）
            if (typeof(System.Reflection.Assembly).IsAssignableFrom(type) ||
                reason.Contains("System.Reflection", StringComparison.Ordinal))
            {
                return new ScriptRuntimeException(head +
                    "The System.Reflection.Assembly surface is blocked as a whole (assembly/member inspection is " +
                    "read-only, but the boundary is drawn by type family, not per-member — see the script_ref " +
                    "safety section). Built-in replacements cover the common needs: listAssemblies(pattern) " +
                    "enumerates loaded assemblies, listTypesInAssembly(assemblyName, pattern) lists one " +
                    "assembly's types, findType(name) / getType(name) locate a type.");
            }
            return new ScriptRuntimeException(head +
                // NU-6：Activator 的运行时层拒绝同样指路 new（静态层先拦，这里是绕行到达时）
                (type.FullName == "System.Activator"
                    ? "To create an instance use the 'new' expression (new TypeName(args) — nested and " +
                      "generic types resolve); for [SerializeReference] slots use PropUtils.SetProperty. "
                    : "") +
                // NU-94：AppDomain 上最常见的合法诉求是"枚举已加载程序集 / 找类型"——类型级封禁
                // 把 CurrentDomain 也拦了，而通用指引（文件读 / 宿主工具）对不上这个诉求，
                // agent 只看到失败、自己绕路（BioMed 实测）。指名内置替代
                (type.FullName == "System.AppDomain"
                    ? "To enumerate loaded assemblies use listAssemblies(pattern), to list the types of one use " +
                      "listTypesInAssembly(assemblyName, pattern), and to locate a type use findType(name) / getType(name). "
                    : "") +
                GuidanceTail);
        }

        private static ScriptRuntimeException BlockedMember(Type type, string operation, string member, string hint) =>
            new ScriptRuntimeException(
                $"Runtime safety guard: {operation} on type '{type.FullName}' is not allowed (blocked member '{member}'). " +
                hint);
    }
}
