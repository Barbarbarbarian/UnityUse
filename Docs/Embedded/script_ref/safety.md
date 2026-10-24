## 安全限制

### 安全模型（如实声明）

UCMD 沙箱是**名单制纵深防御，不是隔离边界**：

- **承诺**：已知危险能力类目一律拒绝。拦截分两层——静态层（`SafetyChecker`）看源码里写的名字，运行时层（`RuntimeTypeGuard`）看实际解析出的真实类型（别名、`getType`、返回值链、基类链/派生类都收口）。文件访问仅 `File`/`Directory` 只读白名单且限制路径。拒绝消息附变通指引（改用 agent 自己的 host 侧工具 / 把链接放进回复 / 请用户手工执行）。
- **不承诺**：黑名单无法穷尽 .NET/Mono/Unity 的 API 面，名单之外的未知危险成员**理论上可达**。名单随安全审计持续演进，因此这里按类目声明、不做完备性承诺。发现逃逸向量欢迎报告。
- **管辖边界（2026-10-23 审计确立）**：名单管辖的是**标准运行时（BCL）+ Unity/Editor API 面**——它们存在于任何宿主、与项目选择无关。项目/插件自行装入的程序集按"宿主已信任"对待，沙盒不做第三方程序集的能力审查（硬边界需要允许清单模型，属有意取舍而非缺陷）。注意程序集可被脚本经程序集限定名**按需装入** AppDomain（`getType("Type, AssemblyName")` → `Type.GetType` 触发 Mono 框架目录解析），装入后的使用面仍全部经过能力漏斗；框架目录内的 VB 运行时即经此路径实弹验证后整族封禁（见下）。
- **边界**：脚本以编辑器进程权限运行，**不要对不可信来源的 UCMD 脚本直接执行**；持有敏感凭据的环境请自行权衡。Release Player 构建更严（非公共成员读禁用、DebugUtils 编译期整类剔除）。

另见 execute_script 层约束（`Tools 文档`）：`args` 键必须由脚本 `@param` 声明（防注入）；`script_path` 必须位于工程根内；`delete_on_success` 仅删工程内 `*.ucmd`。

### 被拦截的类目（代表例，非完备清单）

- **文件系统（流类型）**：`System.IO` 实例面全禁——`FileInfo`/`DirectoryInfo`/`FileStream`/`StreamReader`/`StreamWriter`/`BinaryReader`/`BinaryWriter` 及一切 `Stream` 派生类型；`File`/`Directory` 仅只读白名单（见下节）；Xml 落盘成员 `XDocument.Save`/`XElement.Save`/`XmlDocument.Save`/`XslCompiledTransform.Transform` 亦禁（它们可向白名单外任意绝对路径写文件，反向逃逸只读白名单——序列化请用 `doc.ToString()` 走脚本返回值）；资产写入面代码扩展嗅探——`ProjectWindowUtil.CreateAssetWithContent` 拒绝代码承载目标扩展（`.cs`/`.asmdef`/`.asmref`/`.dll`：写入即于下次刷新编译执行，2026-10-24 两次实弹 calc 事故后封禁；文本资产照常可用）
- **网络出网**：`System.Net` 全族（`WebClient`/`HttpClient`/`Socket`/`TcpClient`/`UdpClient`/`HttpWebRequest` 等）、`UnityEngine.Networking`（`UnityWebRequest`）、`System.Media.SoundPlayer`、Unity 原生探针（`UnityEngine.Ping`——`isDone` 由后台线程置位，同步脚本自旋即可等完；2026-10-23 红队以纯 UCMD 148ms 完成 /24 ICMP 存活枚举后封禁）、废弃 HTTP 客户端 `UnityEngine.WWW`（此前仅靠"派发需主循环泵"的偶然遏制，一并显式封禁）、Xml 栈的 URL/路径装载入口（`XDocument.Load`/`XElement.Load`/`XmlDocument.Load`/`XmlReader.Create`/`XslCompiledTransform.Load` 及 `XmlTextReader(url)`/`XPathDocument(url)`/`XmlUrlResolver`——它们在 BCL 内部走 `HttpWebRequest` 同步出网、`file://`/相对路径直接开文件，绕过网络封禁与 IO 路径校验双沙箱；2026-10-23 实弹取回网关管理页并读出项目根外文件后封禁。装载入口不止这些名字：`System.Data` 侧的 `DataSet.ReadXml`/`ReadXmlSchema`/`InferXmlSchema`、`DataTable.ReadXml`、旧版 `XslTransform.Load`、以及一切 `XmlDocument` 子类（如 `XmlDataDocument`——成员封禁沿基类链游走覆盖）同样封禁；并且对 `System.Xml`/`System.Data` 全族成员调用做**字符串参数嗅探兜底**——凡带 URL/UNC/绝对路径形态的字符串参数即拒，路径形态按与 `File`/`Directory` 白名单同一把尺校验（允许目录内放行）。**字符串解析面不受影响**：`XDocument.Parse`/`XElement.Parse`/`XmlDocument.LoadXml` 照常可用）、`System.Web.Services` 抓取族（`DiscoveryClientProtocol.DiscoverAny`/`ServiceDescription.Read`——2026-10-24 第七轮经程序集限定名按需装载后实弹发出真实 HTTP 后封禁，该命名空间整族做 URL/路径参数嗅探）、`AssetBundle.LoadFromCacheOrDownload`（URL 下载器）；`AssetBundle.LoadFromFile`/`LoadFromFileAsync` 的路径按与 `File`/`Directory` 白名单同一把尺校验（UNC/项目外绝对路径拒绝，项目内相对路径放行）
- **线程/阻塞调用**：`Thread`、`Monitor`、同步原语（`Mutex`/`Semaphore`/`WaitHandle` 族等，短名/全名都拦）；`System.Threading.Tasks.Task` 仅拦全限定名（短名 `Task` 常是游戏项目任务系统的自有类）。UCMD 在编辑器主线程执行，阻塞调用会冻结编辑器且协作式超时无法触发——**等待请拆分多次 CLI 调用**（Bash `sleep`，期间编辑器照常运行、帧照常推进）
- **进程/系统**：`Process`/`ProcessStartInfo`/`EventLog`/`PerformanceCounter`、`AppDomain`/`Activator`/`Delegate`、`System.Environment`（整类型，含 `Exit`/`UserName`）、注册表（`Microsoft.Win32`）、`Microsoft.VisualBasic` 整族（`Interaction.Shell` 进程衍生、`FileIO.FileSystem` 全量写/删绕过只读白名单、`Devices` 网络+键鼠注入——2026-10-23 实弹逃脱后封禁；该程序集可被脚本经限定名按需装载，故按命名空间整族拦截）、Unity 自带进程包装族（`UnityEditor.Utils`——`Utils.Program` 为构建管线自用的 Process 包装，任何宿主都在场；2026-10-23 红队探针后整族封禁，该命名空间无公开类型、零误伤）
- **委托值（2026-10 封禁）**：从 .NET 拿到的真委托（`CreateDelegate` 造的、事件读出的、API 返回的、类型化集合 `List<Func<..>>` 的元素）一律惰性——不可直呼、不可传参、不可写入对象成员；沙盒只执行脚本自己写的 lambda（实参漏斗白名单现造真委托）。`MethodInfo.CreateDelegate` 已入反射黑名单、`System.Linq.Expressions`（表达式树）整族封禁——铸造源头即拦
- **进程衍生成员**：`Application.OpenURL`、`EditorUtility.RevealInFinder`/`OpenWithDefaultApp`、`EditorApplication.OpenProject`、`EditorSceneManager.OpenProject`、`UnityEditor.Help.BrowseURL`/`ShowHelpPage`（OpenURL 同能力、不同名——2026-10-23 第六轮实弹打开浏览器后封禁）、`UnityEditor.PackageManager.Client.Add`/`AddAndRemove`（拉取远程包装并在域重载后成为编辑器内代码）、菜单执行 `EditorApplication`/`EditorUtility.ExecuteMenuItem`（跑的是项目/任意包装注册的全部命令——开放式执行面；2026-10-24 第七轮"标识符别名"旁路实弹后运行时兜底封禁）、外部程序拉起/重定向族 `AssetDatabase.OpenAsset`、`UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal`、`Unity.CodeEditor.CodeEditor` 的 `OSOpenFile`/`OpenProject`/`SetExternalScriptEditor`（最后者即"改脚本编辑器配置再拉起"的投毒正规形态）
- **用户私有通道（2026-10-23 第六轮）**：剪贴板 `GUIUtility.systemCopyBuffer`（粘贴残留泄密 + 注入即粘贴攻击）；`ScreenCapture.CaptureScreenshot`/`CaptureScreenshotAsTexture`/`CaptureScreenshotIntoRenderTexture`（截用户屏幕、路径参数不经路径沙箱——本包自有截图工具在 C# 命令处理器侧，不受影响）。**有意保留的开放面**（P2 决策）：`EditorPrefs` 读写、`SystemInfo.deviceUniqueIdentifier`/`cloudProjectId`（设备/项目标识）、`DisplayProgressBar`、`Debug.Log` 控制台输出（脚本文本与系统告警同观——请对"系统级"日志保持来源怀疑）
- **编辑器杀伤**：`EditorApplication.Exit`（杀编辑器进程）、`EditorUtility.DisplayDialog`/`DisplayDialogComplex`/`DisplayDialogManual`（模态冻结主线程）
- **原生/代码生成**：`IntPtr`/`UIntPtr`、`System.Runtime.InteropServices`、`System.Reflection.Emit`、`Assembly` 装载
- **JSON 类型注入**：Newtonsoft `TypeNameHandling`/`TypeNameAssemblyFormat`（`$type` 载荷可实例化任意类型）——成员级封禁之外，调用漏斗另按实参封堵（2026-10-23 第五轮实弹：脚本把 `JsonSerializerSettings` 自己反序列化出来投毒——Json.NET 内部反射填属性不经成员漏斗——再作实参激活 `$type`，实际绑定到了被禁类型）：带毒 settings 实例（宿主侧反射核验 `TypeNameHandling` 非 `None` 即拒，含派生类）与"反序列化目标为 settings/serializer 本体"的投毒形态一律拒绝；干净 settings 作实参照常可用
- **危险反序列化器/资源文件**（2026-10-23 第五轮）：`BinaryFormatter`/`NetDataContractSerializer`/`SoapFormatter` 整型封禁——.NET 最经典的反序列化 RCE 载荷面（微软"永不该用"名单），此前仅靠"流不可得"饿死，而 `Deserialize` 的流是实参、漏斗不查；`ResourceReader`/`ResourceSet`/`ResourceWriter`（路径 ctor 直读/直写 `.resources` 文件，绕过 IO 路径沙箱，实弹读出项目根外全文）
- **危险 Unity API**：`ExecuteMenuItem`、`OpenFile`/`SaveFile`/`SaveFilePanel`/`OpenFilePanel`/`OpenFolderPanel`
- **资源操作**：`UnloadUnusedAssets`

权威名单在代码（`SafetyChecker` 与 `RuntimeTypeGuard` 的封禁表），随审计演进；上表给 agent 的用途是"别往这些方向写脚本"，不是保证表外一切安全。

### 反射能力边界

**读侧放行**——`typeof(T)`、`GetType()`、`GetField(s)/GetProperty(s)/GetMethod(s)` 等元数据 API、`FieldInfo/PropertyInfo.GetValue` 与反射对象的只读成员（`Name`/`FieldType` 等）。**写侧与调用拦截**——`SetValue`、`MethodInfo.Invoke`、`Type.InvokeMember`、`CreateDelegate`（元数据→调用能力的转换）、`Assembly` 装载（含 `typeof(X).Assembly.Load(...)` 绕行）。**写入的正确方式**：

```ucmd
PropUtils.SetProperty(light, "m_Intensity", 5);  // Unity 对象+序列化字段：Editor，Undo+持久化
DebugUtils.SetFieldValue(mgr, "_cache", v);      // 纯 C# 对象/非序列化字段/Player（失败抛错）
var f = light.GetType().GetField("m_Intensity"); // 读反射直接可用
var cur = f.GetValue(light);
log(DebugUtils.Dump(light));                     // 便捷转储（递归+循环引用保护）
```

裸写序列化字段会在下次序列化回写时静默回滚（内存镜像 ≠ 序列化数据），这是写路由存在的原因；编辑器非播放模式下 DebugUtils 对此有警告日志。

### 文件系统只读白名单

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
| 最大对象创建数 | 512 | 按脚本计，**只计 UnityEngine.Object 派生实例**（GameObject/Component/资产对象——2026-10 批次二口径修正：`new Vector3`/`new Color` 等值类型临时量不计，逐像素纹理重写不再触线）；超出报错并附当前计数、上限与两条出路（请求用户在 Control Panel 提额 / 分批执行）。分配洪水另由循环迭代上限兜底 |
| 函数调用深度 | 50 | 防止无限递归 |
| 慢语句阈值 | 100ms | 超过此阈值的语句会产生警告（0 表示禁用） |

配置会持久化保存，重启 Unity 后保持。

> 语言能力边界（支持/不支持特性、已知 LLM 陷阱）集中在 [language.md](language.md)；本页只保留安全模型与执行限制。
