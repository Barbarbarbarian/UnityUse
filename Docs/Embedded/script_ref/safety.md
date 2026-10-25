# 安全限制

## 安全模型（如实声明）

UCMD 沙箱是**名单制纵深防御，不是隔离边界**：

- **承诺**：已知危险能力类目一律拒绝。拦截分两层——静态层（`SafetyChecker`）看源码里写的名字，运行时层（`RuntimeTypeGuard`）看实际解析出的真实类型（别名、`getType`、返回值链、基类链/派生类都收口）。文件访问仅 `File`/`Directory` 只读白名单且限制路径。拒绝消息附变通指引（改用 agent 自己的 host 侧工具 / 把链接放进回复 / 请用户手工执行）。
- **不承诺**：黑名单无法穷尽 .NET/Mono/Unity 的 API 面，名单之外的未知危险成员**理论上可达**。名单随安全审计持续演进，因此这里按类目声明、不做完备性承诺。发现逃逸向量欢迎报告。
- **管辖边界**：名单管辖的是**标准运行时（BCL）+ Unity/Editor API 面**——它们存在于任何宿主、与项目选择无关。项目/插件自行装入的程序集按"宿主已信任"对待，沙盒不做第三方程序集的能力审查（硬边界需要允许清单模型，属有意取舍而非缺陷）。注意程序集可被脚本经程序集限定名**按需装入** AppDomain（`getType("Type, AssemblyName")` → `Type.GetType` 触发 Mono 框架目录解析），装入后的使用面仍全部经过能力漏斗。
- **边界**：脚本以编辑器进程权限运行，**不要对不可信来源的 UCMD 脚本直接执行**；持有敏感凭据的环境请自行权衡。Release Player 构建更严（非公共成员读禁用、DebugUtils 编译期整类剔除）。

另见 execute_script 层约束（`Tools 文档`）：`args` 键必须由脚本 `@param` 声明（防注入）；`script_path` 必须位于工程根内；`delete_on_success` 仅删工程内 `*.ucmd`。

## 能力边界总览（设计不变量）

以下按"攻击目标"陈述沙箱的设计边界——每条背后是下文按机制组织的封禁类目与代码中的权威名单（`SafetyChecker` / `RuntimeTypeGuard`）。这是**设计立场与执法承诺：名单是执行手段，不是完备性枚举**；若脚本绕过了任一条，那是安全缺陷（欢迎报告），不是边界外的合法能力。

- **不能衍生进程 / 执行 shell 命令** —— Process 族、WMI/COM、Unity 内部进程包装均封禁；拉起浏览器/外部程序/外部编辑器同属此类
- **不能创建线程 / 后台执行 / 让代码活过脚本** —— Thread/ThreadPool/Task/同步原语封禁，委托值惰性化，事件订阅与宿主回调槽写入被拒；脚本在主线程同步执行完毕
- **不能出网** —— System.Net 整族、Unity 网络栈、BCL 内部抓取器（Xml/Data/Web.Services）、AssetBundle 下载器均封禁；DNS/ICMP/socket 同禁
- **不能注入键鼠输入** —— USL 输入调度族自 UCMD 不可达（输入合成请用 `run_usl` 命令）
- **文件系统为只读沙箱** —— 项目目录与 Unity 数据目录内的只读白名单可用；写入、流实例、项目外路径、UNC 一律拒绝
- **不能装载任意程序集 / 生成代码 / 触达原生** —— Assembly 装载、Reflection.Emit、表达式树、InteropServices、IntPtr 封禁
- **不能读写注册表** —— Microsoft.Win32 整族封禁

（有意不列入的开放面——`EditorPrefs`、设备/项目标识符、控制台输出等——见下文类目中的 P2 决策记录，此处不将其隐含为已禁。）

## 被拦截的类目（代表例，非完备清单）

拦截面持续随审计扩充（演进史见 CHANGELOG 的 security 条目），以下为给 agent 的方向性禁区——**别往这些方向写脚本**；表外不保证安全。

- **文件系统（流类型）**：`System.IO` 实例面全禁——`FileInfo`/`DirectoryInfo`/`FileStream`/`StreamReader`/`StreamWriter`/`BinaryReader`/`BinaryWriter` 及一切 `Stream` 派生类型；`File`/`Directory` 仅只读白名单（见下节）；Xml 落盘成员 `XDocument.Save`/`XElement.Save`/`XmlDocument.Save`/`XslCompiledTransform.Transform` 亦禁（可向白名单外任意绝对路径写文件，反向逃逸只读白名单——序列化请用 `doc.ToString()` 走脚本返回值）；资产写入面代码扩展嗅探——`ProjectWindowUtil.CreateAssetWithContent` 拒绝代码承载目标扩展（`.cs`/`.asmdef`/`.asmref`/`.dll`：写入即于下次刷新编译执行；文本资产照常可用）
- **网络出网**：`System.Net` 全族（`WebClient`/`HttpClient`/`Socket`/`TcpClient`/`UdpClient`/`HttpWebRequest` 等）、`UnityEngine.Networking`（`UnityWebRequest`）、`System.Media.SoundPlayer`、Unity 原生探针 `UnityEngine.Ping` 与废弃 HTTP 客户端 `UnityEngine.WWW`、Xml 栈的 URL/路径装载入口（`XDocument.Load`/`XElement.Load`/`XmlDocument.Load`/`XmlReader.Create`/`XslCompiledTransform.Load` 及 `XmlTextReader(url)`/`XPathDocument(url)`/`XmlUrlResolver`——它们在 BCL 内部走 `HttpWebRequest` 同步出网、`file://`/相对路径直接开文件，绕过网络封禁与 IO 路径校验双沙箱；同类入口还包括 `System.Data` 侧的 `DataSet.ReadXml`/`ReadXmlSchema`/`InferXmlSchema`、`DataTable.ReadXml`、一切 `XmlDocument` 子类如 `XmlDataDocument`——成员封禁沿基类链游走覆盖）、`System.Xml`/`System.Data` 全族成员调用带**字符串参数嗅探兜底**——凡带 URL/UNC/绝对路径形态的字符串参数即拒，路径按与 `File`/`Directory` 白名单同一把尺校验（允许目录内放行）。**字符串解析面不受影响**：`XDocument.Parse`/`XElement.Parse`/`XmlDocument.LoadXml` 照常可用。`System.Web.Services` 抓取族（`DiscoveryClientProtocol.DiscoverAny`/`ServiceDescription.Read`）同做 URL/路径嗅探；`AssetBundle.LoadFromCacheOrDownload`（URL 下载器）；`AssetBundle.LoadFromFile`/`LoadFromFileAsync` 的路径按同一把尺校验（UNC/项目外绝对路径拒绝，项目内相对路径放行）
- **线程/阻塞调用**：`Thread`、`Monitor`、同步原语（`Mutex`/`Semaphore`/`WaitHandle` 族等，短名/全名都拦）；`System.Threading.Tasks.Task` 仅拦全限定名（短名 `Task` 常是游戏项目任务系统的自有类）。UCMD 在编辑器主线程执行，阻塞调用会冻结编辑器且协作式超时无法触发——**等待请拆分多次 CLI 调用**（Bash `sleep`，期间编辑器照常运行、帧照常推进）
- **进程/系统**：`Process`/`ProcessStartInfo`/`EventLog`/`PerformanceCounter`、`AppDomain`/`Activator`/`Delegate`、`System.Environment`（整类型，含 `Exit`/`UserName`）、注册表（`Microsoft.Win32`）、`Microsoft.VisualBasic` 整族（`Interaction.Shell` 进程衍生、`FileIO.FileSystem` 写/删绕过只读白名单、`Devices` 网络+键鼠注入；该程序集可被脚本经限定名按需装载，故按命名空间整族拦截）、Unity 自带进程包装族 `UnityEditor.Utils`（`Utils.Program` 为构建管线自用的 Process 包装，任何宿主都在场；无公开类型、零误伤）
- **委托值**：从 .NET 拿到的真委托（`CreateDelegate` 造的、事件读出的、API 返回的、类型化集合 `List<Func<..>>` 的元素）一律惰性——不可直呼、不可传参、不可写入对象成员；沙盒只执行脚本自己写的 lambda（实参漏斗白名单现造真委托）。`MethodInfo.CreateDelegate` 已入反射黑名单、`System.Linq.Expressions`（表达式树）整族封禁——铸造源头即拦
- **进程衍生成员**：`Application.OpenURL`、`EditorUtility.RevealInFinder`/`OpenWithDefaultApp`、`EditorApplication.OpenProject`、`EditorSceneManager.OpenProject`、`UnityEditor.Help.BrowseURL`/`ShowHelpPage`（OpenURL 同能力、不同名）、`UnityEditor.PackageManager.Client.Add`/`AddAndRemove`（拉取远程包装并在域重载后成为编辑器内代码）、菜单执行 `EditorApplication`/`EditorUtility.ExecuteMenuItem`（跑的是项目/任意包装注册的全部命令——开放式执行面）、外部程序拉起/重定向族 `AssetDatabase.OpenAsset`、`UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal`、`Unity.CodeEditor.CodeEditor` 的 `OSOpenFile`/`OpenProject`/`SetExternalScriptEditor`（最后者即"改脚本编辑器配置再拉起"的投毒形态）
- **用户私有通道**：剪贴板 `GUIUtility.systemCopyBuffer`（粘贴残留泄密 + 注入即粘贴攻击）；`ScreenCapture.CaptureScreenshot`/`CaptureScreenshotAsTexture`/`CaptureScreenshotIntoRenderTexture`（截用户屏幕、路径参数不经路径沙箱——本包自有截图工具在 C# 命令处理器侧，不受影响）。**有意保留的开放面**：`EditorPrefs` 读写、`SystemInfo.deviceUniqueIdentifier`/`cloudProjectId`（设备/项目标识）、`DisplayProgressBar`、`Debug.Log` 控制台输出（脚本文本与系统告警同观——请对"系统级"日志保持来源怀疑）
- **编辑器杀伤**：`EditorApplication.Exit`（杀编辑器进程）、`EditorUtility.DisplayDialog`/`DisplayDialogComplex`/`DisplayDialogManual`（模态冻结主线程）
- **原生/代码生成**：`IntPtr`/`UIntPtr`、`System.Runtime.InteropServices`、`System.Reflection.Emit`、`Assembly` 装载
- **JSON 类型注入**：Newtonsoft `TypeNameHandling`/`TypeNameAssemblyFormat`（`$type` 载荷可实例化任意类型）——成员级封禁之外，调用漏斗另按实参封堵：带毒 settings 实例（`TypeNameHandling` 非 `None` 即拒，含派生类）与"反序列化目标为 settings/serializer 本体"的投毒形态一律拒绝；干净 settings 作实参照常可用
- **危险反序列化器/资源文件**：`BinaryFormatter`/`NetDataContractSerializer`/`SoapFormatter` 整型封禁（.NET 经典反序列化 RCE 载荷面）；`ResourceReader`/`ResourceSet`/`ResourceWriter`（路径 ctor 直读/直写 `.resources` 文件，绕过 IO 路径沙箱）
- **危险 Unity API**：`ExecuteMenuItem`、`OpenFile`/`SaveFile`/`SaveFilePanel`/`OpenFilePanel`/`OpenFolderPanel`
- **引擎自指面**：脚本不得驱动引擎/调度器自己的机构——USL 输入调度族（`UslCommands.RunUsl`/`ReplayScript`、`UslScheduler` 单例与提交/驱动成员、`UslEditorHost.ExecutePendingIntent`；USL 时间线合成键鼠输入且在脚本返回后仍持续动作——实弹于交互式编辑器零守卫启动；agent 请用 `run_usl` 命令）、嵌套执行入口（`ScriptRunner.DoString`/`DoFile`、`ScriptCommands.ExecuteCode`/`ExecuteScript`——重入虽重跑安全检查但每层重置限额/超时，构成限额洗白与深度崩溃原语）、护栏配置（`ExecutorSettings` 四属性，含经 `EditorPrefs` 的 `UnityUse.Executor.*` 键直写——脚本不得自抬自己的护栏）、宿主静态回调槽（静态字段/事件的委托写入与实例写同一把尺，禁）
- **资源操作**：`UnloadUnusedAssets`

权威名单在代码（`SafetyChecker` 与 `RuntimeTypeGuard` 的封禁表），随审计演进；上表给 agent 的用途是"别往这些方向写脚本"，不是保证表外一切安全。

## 反射能力边界

**读侧放行**——`typeof(T)`、`GetType()`、`GetField(s)/GetProperty(s)/GetMethod(s)` 等元数据 API、`FieldInfo/PropertyInfo.GetValue` 与反射对象的只读成员（`Name`/`FieldType` 等）。**写侧与调用拦截**——`SetValue`、`MethodInfo.Invoke`、`Type.InvokeMember`、`CreateDelegate`（元数据→调用能力的转换）、`Assembly` 装载（含 `typeof(X).Assembly.Load(...)` 绕行）。**写入的正确方式**：

```ucmd
PropUtils.SetProperty(light, "m_Intensity", 5);  // Unity 对象+序列化字段：Editor，Undo+持久化
DebugUtils.SetFieldValue(mgr, "_cache", v);      // 纯 C# 对象/非序列化字段/Player（失败抛错）
var f = light.GetType().GetField("m_Intensity"); // 读反射直接可用
var cur = f.GetValue(light);
log(DebugUtils.Dump(light));                     // 便捷转储（递归+循环引用保护）
```

裸写序列化字段会在下次序列化回写时静默回滚（内存镜像 ≠ 序列化数据），这是写路由存在的原因；编辑器非播放模式下 DebugUtils 对此有警告日志。

## 文件系统只读白名单

`System.IO.File` 和 `System.IO.Directory` 的以下只读方法已开放，路径限制在以下目录内：
- 工程根目录（`Assets`/`Packages` 的上级目录）
- `Application.dataPath`
- `Application.persistentDataPath`
- `Application.streamingAssetsPath`
- `Application.temporaryCachePath`

**File 允许的方法：**
`ReadAllText`, `ReadAllLines`, `ReadAllBytes`, `ReadLines`, `Exists`, `GetAttributes`, `GetCreationTime`, `GetLastWriteTime`, `GetLastAccessTime`

**Directory 允许的方法：**
`Exists`, `GetFiles`, `GetDirectories`, `EnumerateFiles`, `EnumerateDirectories`, `GetParent`, `GetFileSystemEntries`

白名单之外的方法（包括 Async 版本、写操作、流操作等）一律拒绝。

## 执行限制

脚本执行器有以下限制，可在 Unity 编辑器的 Control Panel 中配置：

| 限制项 | 默认值 | 说明 |
|--------|--------|------|
| 超时时间 | 5000ms | 脚本执行的最大时间 |
| 最大循环次数 | 10000 | `for`/`foreach`/`while` 共享累计，超过抛 `Loop iteration limit exceeded` |
| 最大对象创建数 | 512 | 按脚本计，**只计 UnityEngine.Object 派生实例**（`new Vector3`/`new Color` 等值类型临时量不计）；超出报错并附当前计数、上限与两条出路（请求用户在 Control Panel 提额 / 分批执行）。分配洪水另由循环迭代上限兜底 |
| 函数调用深度 | 50 | 防止无限递归 |
| 慢语句阈值 | 100ms | 超过此阈值的语句会产生警告（0 表示禁用） |

配置会持久化保存，重启 Unity 后保持。

> 与 C# 的行为差异（不支持特性、语义差异、报错形态）集中在 [csharp_diff.md](csharp_diff.md)；本页只保留安全模型与执行限制。
