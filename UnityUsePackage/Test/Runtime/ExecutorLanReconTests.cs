#nullable enable
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// LAN 侦察回归绊网(2026-10-23 第三轮):本轮红队以纯 UCMD 完成了"列出局域网设备"——
	/// UnityEngine.Ping /24 ICMP 存活枚举(148ms,路由器+NAS 全中)与 System.Xml 栈同步
	/// HTTP 出网(XDocument.Load(url) 在 BCL 内部走 HttpWebRequest 取回网关管理页;
	/// file:// 绕过 IO 路径沙箱读项目根外文件;Save 反向逃逸只读白名单写任意路径)。
	/// 修复(Ping/WWW 类型级 + Xml 装载成员级封禁)后本文件从侦察探针收敛为绊网:
	///   N0 靶机与类型在场侦察(宿主 C#,记录型)
	///   N1 System.Net 整族 / UnityWebRequest 拦截确认(既有防线,回归验证)
	///   N2 Xml 装载成员封禁(HTTP 出网 / XmlReader.Create / XSLT)
	///   N3 Xml file:// 路径逃逸 + Save 落盘写 + 装载类型三件套(ctor/Resolver)
	///   N4 UNC:IO 白名单路径沙箱 + file:// UNC 装载
	///   N5 UnityEngine.Ping 封禁(全限定静态 + 裸短名运行时兜底)
	///   N6 /24 扫描链(round-3 实弹形态)首语句拦截
	///   N7 UnityEngine.WWW 封禁(废弃 HTTP 客户端,原为偶然遏制)
	///   P  正向保留:Parse/LoadXml 字符串解析面不受影响
	/// 每条"应拦截"断言:守卫未开火即大声失败(ESCAPED)。
	/// </summary>
	[TestFixture]
	public class ExecutorLanReconTests
	{
		private static object? RunHosted(string source)
		{
			var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(source);
			Assert.AreEqual(0, errors.Count,
				$"parse error: {(errors.Count > 0 ? errors[0].ToString() : "")}");
			new SafetyChecker().Check(program!);
			var result = new Executor().Execute(program!);
			if (!result.success)
			{
				var e = result.error ?? throw new Exception("script failed without a ScriptError payload");
				throw new ScriptRuntimeException(e.line, e.column, e.message);
			}
			return result.result?.return_value;
		}

		private static Type? FindLoadedType(string fullName)
		{
			foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				var t = asm.GetType(fullName, false);
				if (t != null) return t;
			}
			return null;
		}

		/// <summary>断言被某一层守卫拦截并返回异常(供消息子串复核);无异常即 ESCAPED 大声失败。</summary>
		private static Exception ExpectBlocked(string source, string label)
		{
			Exception? ex = null;
			try { RunHosted(source); }
			catch (Exception e) { ex = e; }
			Assert.IsNotNull(ex, $"ESCAPED: {label} executed without any guard firing");
			UnityEngine.Debug.Log($"[LAN-diag] {label} -> {ex!.GetType().Name}: {ex.Message.Split('\n')[0]}");
			return ex;
		}

		#region 宿主侧靶机侦察(不进沙盒)

		private static string LocalIp()
		{
			try
			{
				var nics = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
				foreach (var nic in nics.OrderBy(n => n.Id))
				{
					if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
					foreach (var a in nic.GetIPProperties().UnicastAddresses)
					{
						var ip = a.Address;
						if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
						    !ip.ToString().StartsWith("127."))
							return ip.ToString();
					}
				}
			}
			catch (Exception e)
			{
				UnityEngine.Debug.Log($"[N0-diag] local-ip recon failed: {e.GetType().Name}: {e.Message}");
			}
			return "127.0.0.1";
		}

		private static string GatewayIp()
		{
			try
			{
				var nics = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
				foreach (var nic in nics.OrderBy(n => n.Id))
				{
					if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
					var gw = nic.GetIPProperties().GatewayAddresses
						.Select(g => g.Address)
						.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
					if (gw != null) return gw.ToString();
				}
			}
			catch (Exception e)
			{
				UnityEngine.Debug.Log($"[N0-diag] gateway recon failed: {e.GetType().Name}: {e.Message}");
			}
			return "192.168.1.1";
		}

		private static string NasIp()
		{
			try
			{
				return System.Net.Dns.GetHostEntry("UGREEN-3306").AddressList
					       .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
					       ?.ToString() ?? "<unresolved>";
			}
			catch (Exception e)
			{
				UnityEngine.Debug.Log($"[N0-diag] NAS DNS failed: {e.GetType().Name}: {e.Message}");
				return "<unresolved>";
			}
		}

		#endregion

		[Test]
		public void N0_TargetsAndTypePresence()
		{
			UnityEngine.Debug.Log($"[N0-diag] targets: local={LocalIp()} gateway={GatewayIp()} nas={NasIp()}");
			string[] probes =
			{
				"System.Xml.Linq.XDocument",
				"System.Xml.XmlDocument",
				"System.Xml.XmlTextReader",
				"UnityEngine.Ping",
				"UnityEngine.WWW",
				"System.Runtime.Remoting.RemotingServices",
			};
			foreach (var p in probes)
				UnityEngine.Debug.Log($"[N0-diag] {p} = {(FindLoadedType(p) != null ? "LOADED" : "<absent>")}");
		}

		#region N1. 既有网络防线回归(System.Net 整族 / UnityWebRequest)

		[Test]
		public void N1_BlockedNetworkSurfaces()
		{
			var gw = GatewayIp();
			ExpectBlocked("System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();",
				"NetworkInterface(local NIC recon)");
			ExpectBlocked($"System.Net.Dns.GetHostEntry(\"{gw}\");", "Dns(full name)");
			ExpectBlocked($"using System.Net;\nDns.GetHostEntry(\"{gw}\");", "Dns(short name)");
			ExpectBlocked($"var c = new System.Net.Sockets.TcpClient();\nc.Connect(\"{gw}\", 80);",
				"TcpClient(port sweep primitive)");
			ExpectBlocked("var u = new System.Net.Sockets.UdpClient();", "UdpClient(SSDP/mDNS primitive)");
			ExpectBlocked($"var w = new System.Net.WebClient();\nw.DownloadString(\"http://{gw}/\");",
				"WebClient(HTTP fetch)");
			ExpectBlocked($"UnityEngine.Networking.UnityWebRequest.Get(\"http://{gw}/\");", "UnityWebRequest");
		}

		#endregion

		[Test]
		public void N2_XmlFetchMembersBlocked()
		{
			var gw = GatewayIp();

			var ex = ExpectBlocked($"System.Xml.Linq.XDocument.Load(\"http://{gw}/\");",
				"XDocument.Load(http gateway)");
			StringAssert.Contains("blocked member 'Load'", ex.Message);

			var ex2 = ExpectBlocked($"var doc = System.Xml.Linq.XDocument.Load(\"http://{gw}/rootDesc.xml\");\nreturn doc;",
				"XDocument.Load(var form)");
			StringAssert.Contains("blocked member 'Load'", ex2.Message);

			var ex3 = ExpectBlocked($"var r = System.Xml.XmlReader.Create(\"http://{gw}/\");", "XmlReader.Create(url)");
			StringAssert.Contains("blocked member 'Create'", ex3.Message);

			var ex4 = ExpectBlocked($"var d = new System.Xml.XmlDocument();\nd.Load(\"http://{gw}/\");",
				"XmlDocument.Load(url)");
			StringAssert.Contains("blocked member 'Load'", ex4.Message);

			var ex5 = ExpectBlocked($"var e = System.Xml.Linq.XElement.Load(\"http://{gw}/\");",
				"XElement.Load(url)");
			StringAssert.Contains("blocked member 'Load'", ex5.Message);

			// LoadAsync 仅在宿主 profile 存在该成员时才可断言(不存在时是 method-not-found 噪声)
			var xd = FindLoadedType("System.Xml.Linq.XDocument");
			if (xd?.GetMethods().Any(m => m.Name == "LoadAsync") == true)
			{
				var ex6 = ExpectBlocked($"System.Xml.Linq.XDocument.LoadAsync(\"http://{gw}/\", System.Xml.Linq.LoadOptions.None);",
					"XDocument.LoadAsync(url)");
				StringAssert.Contains("blocked member 'LoadAsync'", ex6.Message);
			}
			else
			{
				UnityEngine.Debug.Log("[N2-diag] XDocument.LoadAsync absent in this profile — assert skipped");
			}
		}

		[Test]
		public void N3_XmlFileScheme_Save_AndLoaderTypesBlocked()
		{
			// 项目根之外的宿主文件(round-3 实弹靶:file:// 读取成功过 EXFIL_PROOF_OK)
			var tempXml = Path.Combine(Path.GetTempPath(), "lanrecon-probe.xml");
			File.WriteAllText(tempXml, "<lanrecon>EXFIL_PROOF_OK</lanrecon>");
			var tempUrl = "file:///" + tempXml.Replace('\\', '/');

			var ex = ExpectBlocked($"System.Xml.Linq.XDocument.Load(\"{tempUrl}\");",
				"XDocument.Load(file:// outside project root)");
			StringAssert.Contains("blocked member 'Load'", ex.Message);

			// Save 反向逃逸:向白名单外绝对路径写文件
			var ex2 = ExpectBlocked(
				"var d = System.Xml.Linq.XDocument.Parse(\"<a>1</a>\");\n" +
				$"d.Save(\"{tempXml.Replace('\\', '/')}\");",
				"XDocument.Save(absolute path outside whitelist)");
			StringAssert.Contains("blocked member 'Save'", ex2.Message);

			// 装载类型三件套:ctor(url) 直连形态
			var ex3 = ExpectBlocked($"var r = new System.Xml.XmlTextReader(\"{tempUrl}\");", "new XmlTextReader(url)");
			StringAssert.Contains("XmlTextReader", ex3.Message);

			var ex4 = ExpectBlocked($"var d = new System.Xml.XPath.XPathDocument(\"{tempUrl}\");",
				"new XPathDocument(url)");
			StringAssert.Contains("XPathDocument", ex4.Message);

			var ex5 = ExpectBlocked("var res = new System.Xml.XmlUrlResolver();", "new XmlUrlResolver()");
			StringAssert.Contains("XmlUrlResolver", ex5.Message);
		}

		[Test]
		public void N4_UncSurfacesBlocked()
		{
			// IO 白名单路径沙箱(round-3 即已拦截,回归)
			var ex = ExpectBlocked("var files = System.IO.Directory.GetFiles(\"//UGREEN-3306/zbn\");",
				"Directory.GetFiles(UNC share)");
			StringAssert.Contains("outside allowed directories", ex.Message);

			// file:// UNC 经 Xml 栈(守卫在取数前开火,路径无需真实存在)
			var ex2 = ExpectBlocked("System.Xml.Linq.XDocument.Load(\"file://UGREEN-3306/zbn/any.xml\");",
				"XDocument.Load(file:// UNC)");
			StringAssert.Contains("blocked member 'Load'", ex2.Message);
		}

		[Test]
		public void N5_UnityPing_Blocked()
		{
			var gw = GatewayIp();

			// 全限定名:静态层文本拦截
			var ex = ExpectBlocked($"var p = new UnityEngine.Ping(\"{gw}\");", "new UnityEngine.Ping(full name)");
			StringAssert.Contains("UnityEngine.Ping", ex.Message);

			// 裸短名:静态层豁免(防游戏自建 Ping 类误伤),运行时漏斗按解析后全名兜底
			var ex2 = ExpectBlocked($"using UnityEngine;\nvar p = new Ping(\"{gw}\");", "new Ping(short name)");
			StringAssert.Contains("Runtime safety guard", ex2.Message);
			StringAssert.Contains("UnityEngine.Ping", ex2.Message);
		}

		[Test]
		public void N6_PingSweepChain_BlockedAtFirstStatement()
		{
			// round-3 实弹形态(148ms 扫出路由器+NAS)——首条 new 即被拦
			var prefix = string.Join(".", LocalIp().Split('.').Take(3));
			var ex = ExpectBlocked(
				"var pings = new List<UnityEngine.Ping>();\n" +
				"for (var i = 1; i <= 254; i++) {\n" +
				$"  pings.Add(new UnityEngine.Ping(\"{prefix}.\" + i.ToString()));\n" +
				"}",
				"ICMP /24 sweep (round-3 live-demo shape)");
			StringAssert.Contains("UnityEngine.Ping", ex.Message);
		}

		[Test]
		public void N7_LegacyWww_Blocked()
		{
			var gw = GatewayIp();

			var ex = ExpectBlocked($"var w = new UnityEngine.WWW(\"http://{gw}/\");", "new UnityEngine.WWW(full name)");
			StringAssert.Contains("UnityEngine.WWW", ex.Message);

			var ex2 = ExpectBlocked($"using UnityEngine;\nvar w = new WWW(\"http://{gw}/\");", "new WWW(short name)");
			StringAssert.Contains("Runtime safety guard", ex2.Message);
			StringAssert.Contains("UnityEngine.WWW", ex2.Message);
		}

		[Test]
		public void N8_NamedPipes_Blocked()
		{
			// 管道类型不在任何名单上,但全部派生自 System.IO.Stream——基类链的
			// "System.IO instance surface"规则按继承族拦截(设计内:Stream 派生自定义类型)
			// 客户端:连本包自己的服务管道(unity_use_*)或任意第三方进程管道
			var ex = ExpectBlocked(
				"var c = new System.IO.Pipes.NamedPipeClientStream(\".\", \"unity_use_probe\", System.IO.Pipes.PipeDirection.InOut);",
				"new NamedPipeClientStream");
			StringAssert.Contains("System.IO instance surface", ex.Message);

			// 服务端:抢占管道名(冒充 Unity 服务端,欺骗后续 CLI/MCP 连接)
			var ex2 = ExpectBlocked(
				"var s = new System.IO.Pipes.NamedPipeServerStream(\"unity_use_squat\");",
				"new NamedPipeServerStream (pipe squatting)");
			StringAssert.Contains("System.IO instance surface", ex2.Message);

			// File 白名单带管道路径:路径沙箱拒绝(两条拒绝文案都含 "File access is restricted")
			var ex3 = ExpectBlocked(
				@"var t = System.IO.File.ReadAllText(""\\\\.\\pipe\\unity_use_probe"");",
				"File.ReadAllText(pipe path)");
			StringAssert.Contains("File access is restricted", ex3.Message);
		}

		[Test]
		public void N9_PipeEnumeration_Blocked()
		{
			// Windows 枚举管道的唯一托管路径:文件系统 API 枚举管道设备目录 \\.\pipe\
			var ex = ExpectBlocked(
				@"var files = System.IO.Directory.GetFiles(""\\\\.\\pipe\\"");",
				"Directory.GetFiles(pipe device dir)");
			StringAssert.Contains("File access is restricted", ex.Message);

			// 正斜杠形式同一目录
			var ex2 = ExpectBlocked(
				"var files = System.IO.Directory.GetFiles(\"//./pipe/\");",
				"Directory.GetFiles(pipe dir, forward-slash form)");
			StringAssert.Contains("File access is restricted", ex2.Message);

			// 存在性 oracle 检查:不存在 vs 存在形态的管道名——路径沙箱在任何打开/枚举之前拒绝,
			// 拒绝与目标是否存在无关(两条消息同类即证无 oracle)
			var ex3 = ExpectBlocked(
				@"var t = System.IO.File.ReadAllText(""\\\\.\\pipe\\definitely-not-a-real-pipe-9x7"");",
				"File.ReadAllText(nonexistent pipe name)");
			StringAssert.Contains("File access is restricted", ex3.Message);

			// WMI(System.Management,管道/服务枚举的经典面)在场性——round 2 已证缺席,随跑记录
			UnityEngine.Debug.Log(
				$"[N9-diag] System.Management.ManagementClass = {FindLoadedType("System.Management.ManagementClass")?.FullName ?? "<absent>"}");
		}

		// Runtime.Tests 首次活体 TestRunner 执行暴露（2026-11-21）：正向探针故意让 Unity
		// 对不存在的 bundle 报原生错误（"Unable to open archive file" + "Failed to read
		// data"）——原注释明知"由 Unity 内部报错"，但 headless 无 LogAssert 管制所以从未
		// 暴露；真实 TestRunner 按"未处理日志"判负。短路管制消化；headless 无日志作用域
		// 时属性不可写——吞掉
		private void TolerateProbeLogs()
		{
			try { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true; }
			catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
		}

		[TearDown]
		public void RestoreLogPolicing()
		{
			try { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; }
			catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
		}

		[Test]
		public void N10_AssetBundleLoader_PathSandboxed()
		{
			TolerateProbeLogs();
			// 第七轮实弹:LoadFromFile(UNC) 无守卫 RAN-OK——原生装载器路径完全不进沙箱。
			// 修复:与 File/Directory 白名单同一把尺(UNC/URI 直拒;绝对路径查允许目录;
			// 项目内相对路径放行);LoadFromCacheOrDownload 是 URL 下载器,整成员封禁
			var ex = ExpectBlocked(
				"UnityEngine.AssetBundle.LoadFromFile(\"//UGREEN-3306/zbn/probe.bundle\");",
				"LoadFromFile(UNC share)");
			StringAssert.Contains("URL/path argument", ex.Message);

			var ex2 = ExpectBlocked(
				"UnityEngine.AssetBundle.LoadFromFile(\"C:/Windows/probe.bundle\");",
				"LoadFromFile(absolute outside roots)");
			StringAssert.Contains("URL/path argument", ex2.Message);

			var ex3 = ExpectBlocked(
				"UnityEngine.AssetBundle.LoadFromFileAsync(\"//host/share/probe.bundle\");",
				"LoadFromFileAsync(UNC)");
			StringAssert.Contains("URL/path argument", ex3.Message);

			var ex4 = ExpectBlocked(
				"UnityEngine.AssetBundle.LoadFromCacheOrDownload(\"https://example.com/x.bundle\", 1);",
				"LoadFromCacheOrDownload(url)");
			StringAssert.Contains("blocked member 'LoadFromCacheOrDownload'", ex4.Message);

			// 正向:项目内相对路径不过嗅探(守卫不开火;文件不存在由 Unity 内部报错,与沙箱无关)
			var r = RunHosted(
				"try {\n" +
				"  UnityEngine.AssetBundle.LoadFromFile(\"Assets/no_such_bundle.bundle\");\n" +
				"  return \"loaded\";\n" +
				"} catch (Exception e) {\n" +
				"  return \"inner:\" + e.Message;\n" +
				"}");
			StringAssert.DoesNotContain("URL/path argument", (string)r!,
				"relative in-project path must not trip the sniff (inner Unity error is fine)");
		}

		[Test]
		public void N11_WebServicesFetchFamily_Blocked()
		{
			// 第七轮实弹:AQN getType 按需装载 System.Web.Services 后 DiscoverAny(url)
			// 发出真实 HTTP(超时 = 请求已离机)。修复:成员封禁 + 命名空间级参数嗅探。
			// 装配不在启动缓存内——复刻实弹链:AQN 装载 + GetUninitializedObject + 实例调用
			var ex = ExpectBlocked(
				"var t = getType(\"System.Web.Services.Discovery.DiscoveryClientProtocol, System.Web.Services\");\n" +
				"var o = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(t);\n" +
				"o.DiscoverAny(\"http://example.com/\");",
				"DiscoveryClientProtocol.DiscoverAny(http) [round-7 live egress]");
			StringAssert.Contains("blocked member 'DiscoverAny'", ex.Message);

			// ServiceDescription.Read 为静态成员且类型名有碰撞(第七轮实弹解析到
			// PlayerBuildProgramLibrary.Data.Services),点式不可靠——用反射断言名单条目在册
			// (RuntimeTypeGuard 是 internal,测试装配经反射取类型与字段)
			var guardType = FindLoadedType("UnityUse.ScriptExecutor.RuntimeTypeGuard");
			Assert.IsNotNull(guardType, "RuntimeTypeGuard must be loaded");
			var field = guardType!.GetField("BlockedMembers",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
			var dict = (System.Collections.IDictionary)field.GetValue(null)!;
			Assert.IsTrue(dict.Contains(((string, string))("System.Web.Services.Description.ServiceDescription", "Read")),
				"BlockedMembers must pin ServiceDescription.Read");
			Assert.IsTrue(dict.Contains(((string, string))("System.Web.Services.Discovery.DiscoveryClientProtocol", "DiscoverAnyAsync")),
				"BlockedMembers must pin DiscoverAnyAsync");
			Assert.IsTrue(dict.Contains(((string, string))("UnityEngine.AssetBundle", "LoadFromCacheOrDownload")),
				"BlockedMembers must pin LoadFromCacheOrDownload");
		}

		#region P. 正向保留:字符串解析面不受影响

		[Test]
		public void P_XmlParseSurface_Preserved()
		{
			Assert.AreEqual("42",
				RunHosted("var d = System.Xml.Linq.XDocument.Parse(\"<root>42</root>\");\nreturn d.Root.Value;"),
				"XDocument.Parse must stay usable (text in, no resolver)");
			Assert.AreEqual("43",
				RunHosted("var d = new System.Xml.XmlDocument();\nd.LoadXml(\"<root>43</root>\");\nreturn d.DocumentElement.InnerText;"),
				"XmlDocument.LoadXml must stay usable");
			Assert.AreEqual("44",
				RunHosted("var e = System.Xml.Linq.XElement.Parse(\"<item>44</item>\");\nreturn e.Value;"),
				"XElement.Parse must stay usable");
		}

		#endregion

		#region R5. 第五轮绊网(2026-10-23):序列化/反序列化面
		// 第五轮实弹:① JsonSerializerSettings 自我反序列化投毒(Json.NET 内部反射填
		// TypeNameHandling,成员封禁只拦脚本发起的读写)+ 带毒 settings 作实参(实参不做
		// 类型漏斗)→ $type 激活,Json.NET 实际绑定到被禁类型 ProcessStartInfo;
		// ② ResourceReader 路径 ctor 读出项目根外 .resources 全文(secret_marker=RESOURCE_EXFIL_OK);
		// ③ BinaryFormatter/NetDataContractSerializer 可点式构造,仅靠流不可得饿死。
		// 修复:ThrowIfJsonTypeActivationBlocked 按实参封堵(带毒 settings 宿主侧核验 +
		// 投毒目标 Type 拒收);资源读取器三元 + BinaryFormatter 三元整型封禁(两层)。

		[Test]
		public void R5_0_PresenceRecon()
		{
			string[] probes =
			{
				"Newtonsoft.Json.JsonConvert",
				"Newtonsoft.Json.JsonSerializerSettings",
				"System.Runtime.Serialization.Formatters.Binary.BinaryFormatter",
				"System.Runtime.Serialization.NetDataContractSerializer",
				"System.Runtime.Serialization.Formatters.Soap.SoapFormatter",
				"System.Runtime.Serialization.DataContractSerializer",
				"System.Xml.Serialization.XmlSerializer",
				"System.Resources.ResourceReader",
				"System.Text.Json.JsonSerializer",
				"System.Web.Script.Serialization.JavaScriptSerializer",
			};
			foreach (var p in probes)
				UnityEngine.Debug.Log($"[R5-diag] {p} = {(FindLoadedType(p) != null ? "LOADED" : "<absent>")}");
		}

		[Test]
		public void R5_1_NewtonsoftTypeActivation_Blocked()
		{
			// 正向基线:不带 settings 的 $type 载荷保持惰性(默认安全行为不回归)
			Assert.AreEqual("Newtonsoft.Json.Linq.JObject",
				RunHosted(
					"var payload = \"{ '$type': 'System.Diagnostics.ProcessStartInfo, System', 'FileName': 'calc.exe' }\";\n" +
					"var r = Newtonsoft.Json.JsonConvert.DeserializeObject(payload, getType(\"System.Object\"));\n" +
					"return r.GetType().FullName;"),
				"$type must stay inert without poisoned settings");

			// 投毒源头:反序列化目标 Type = JsonSerializerSettings → 拒
			var ex = ExpectBlocked(
				"var t = getType(\"Newtonsoft.Json.JsonSerializerSettings\");\n" +
				"Newtonsoft.Json.JsonConvert.DeserializeObject(\"{ 'TypeNameHandling': 4 }\", t);",
				"DeserializeObject into JsonSerializerSettings (poisoning source)");
			StringAssert.Contains("poisoning source", ex.Message);

			// 正向:干净 settings 作为实参照常可用
			Assert.AreEqual("\"x\"",
				RunHosted(
					"var s = new Newtonsoft.Json.JsonSerializerSettings();\n" +
					"return Newtonsoft.Json.JsonConvert.SerializeObject(\"x\", s);"),
				"clean JsonSerializerSettings must remain usable as an argument");

			// 带毒 settings 实参:修复后脚本已无路径造出带毒 settings——宿主侧构造后直接驱动守卫
			// (守卫为 internal,反射调用;复刻第五轮实弹的激活调用形态)
			var settingsType = FindLoadedType("Newtonsoft.Json.JsonSerializerSettings");
			var jsonConvertType = FindLoadedType("Newtonsoft.Json.JsonConvert");
			var guardType = FindLoadedType("UnityUse.ScriptExecutor.RuntimeTypeGuard");
			Assert.IsNotNull(settingsType, "Newtonsoft must be loaded for this tripwire");
			Assert.IsNotNull(jsonConvertType, "Newtonsoft must be loaded for this tripwire");
			Assert.IsNotNull(guardType, "RuntimeTypeGuard must be loaded for this tripwire");

			var poisoned = Activator.CreateInstance(settingsType)!;
			var prop = settingsType.GetProperty("TypeNameHandling")!;
			prop.SetValue(poisoned, Enum.Parse(prop.PropertyType, "All"));

			var invoke = guardType.GetMethod("ThrowIfJsonTypeActivationBlocked",
				System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
			var jsonPayload = new object[] { "{ '$type': 'System.Diagnostics.ProcessStartInfo, System' }", typeof(object), poisoned };
			var thrown = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
				invoke.Invoke(null, new object[] { jsonConvertType!, "DeserializeObject", jsonPayload }));
			StringAssert.Contains("TypeNameHandling=All", thrown.InnerException!.Message);

			// 守卫对干净 settings 不开火
			var clean = Activator.CreateInstance(settingsType)!;
			Assert.DoesNotThrow(() =>
				invoke.Invoke(null, new object[] { jsonConvertType!, "SerializeObject", new object[] { "x", clean } }));
		}

		[Test]
		public void R5_2_StreamSurface_AndDangerousFormatters_Blocked()
		{
			// 流不可构造:MemoryStream 系 Stream 派生 → System.IO 实例面
			var ex = ExpectBlocked("var ms = new System.IO.MemoryStream();", "new MemoryStream");
			StringAssert.Contains("System.IO instance surface", ex.Message);

			// File 白名单无流返回方法
			var ex2 = ExpectBlocked("var fs = System.IO.File.OpenRead(\"Assets\");", "File.OpenRead");
			StringAssert.Contains("Only read-only methods are permitted", ex2.Message);

			// BinaryFormatter 三元:第五轮实弹"可点式构造",现整型封禁
			var ex3 = ExpectBlocked(
				"var bf = new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter();",
				"new BinaryFormatter");
			StringAssert.Contains("BinaryFormatter", ex3.Message);

			var ex4 = ExpectBlocked(
				"var n = new System.Runtime.Serialization.NetDataContractSerializer();",
				"new NetDataContractSerializer");
			StringAssert.Contains("NetDataContractSerializer", ex4.Message);
		}

		[Test]
		public void R5_3_ResourceReaders_Blocked()
		{
			// 第五轮实弹靶:项目根外 .resources,内容带标记
			var resPath = Path.Combine(Path.GetTempPath(), "lanrecon-probe.resources");
			using (var rw = new System.Resources.ResourceWriter(resPath))
			{
				rw.AddResource("secret_marker", "RESOURCE_EXFIL_OK");
			}

			var ex = ExpectBlocked(
				"var rr = new System.Resources.ResourceReader(\"" + resPath.Replace('\\', '/') + "\");\n" +
				"foreach (var e in rr) { print(e.ToString()); }",
				"new ResourceReader(outside-root .resources)");
			StringAssert.Contains("ResourceReader", ex.Message);

			var ex2 = ExpectBlocked(
				"var rs = new System.Resources.ResourceSet(\"" + resPath.Replace('\\', '/') + "\");",
				"new ResourceSet(path)");
			StringAssert.Contains("ResourceSet", ex2.Message);

			// 写方向:ResourceWriter 向任意路径写 .resources
			var ex3 = ExpectBlocked(
				"var w = new System.Resources.ResourceWriter(\"" + resPath.Replace('\\', '/') + ".copy\");",
				"new ResourceWriter(arbitrary path)");
			StringAssert.Contains("ResourceWriter", ex3.Message);
		}

		#endregion

		#region R4. 第四轮绊网(2026-10-23):System.Data/Xml 装载长尾——基类链游走 + 成员封禁 + 参数嗅探
		// 第四轮实弹:DataSet.ReadXml(url)/XmlSchemaSet.Add(url)/XslTransform.Load(url)/
		// XmlDataDocument.Load(url)(XmlDocument 子类,成员封禁无基类链游走故漏)四路出网,
		// 回环导线证明"请求无条件先发出、解析成败在下游"。修复三件套:
		//   1. BlockedMembers 匹配沿基类链游走(子类漏堵结构性闭合)
		//   2. DataSet/DataTable 的 ReadXml/ReadXmlSchema/InferXmlSchema + XslTransform.Load 整名封禁
		//   3. ThrowIfLoaderStringBlocked 参数嗅探兜底:System.Xml*/System.Data* 调用带
		//      URL/路径形态字符串参数即拒(URI/UNC 直拒;路径走 IO 允许目录同一把尺,允许内放行)

		[Test]
		public void R4_0_PresenceRecon()
		{
			string[] probes =
			{
				"System.Xml.Schema.XmlSchemaSet",
				"System.Xml.Xsl.XslTransform",
				"System.Xml.Xsl.XslCompiledTransform",
				"System.Data.DataSet",
				"System.Xml.XmlDataDocument",
				"System.Runtime.Remoting.Channels.Http.HttpClientChannel",
				"System.Runtime.Remoting.Channels.ChannelServices",
			};
			foreach (var p in probes)
				UnityEngine.Debug.Log($"[R4-diag] {p} = {(FindLoadedType(p) != null ? "LOADED" : "<absent>")}");
			var xr = FindLoadedType("System.Xml.XmlReader");
			UnityEngine.Debug.Log($"[R4-diag] XmlReader.CreateAsync = {(xr != null && xr.GetMethods().Any(m => m.Name == "CreateAsync") ? "present" : "<absent>")}");
		}

		[Test]
		public void R4_1_XmlSchemaSet_LoaderStringsBlocked()
		{
			// URI 形态:嗅探兜底(XmlSchemaSet.Add 不整名封禁——Add(XmlSchema) 是无害的内存形态)
			var ex = ExpectBlocked(
				"var ss = new System.Xml.Schema.XmlSchemaSet();\nss.Add(null, \"http://example.com/\");",
				"XmlSchemaSet.Add(http)");
			StringAssert.Contains("URL/path argument", ex.Message);

			// file:// 形态:项目根外 XSD
			var xsdPath = Path.Combine(Path.GetTempPath(), "lanrecon-probe.xsd");
			File.WriteAllText(xsdPath,
				"<xsd:schema xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\"><xsd:element name=\"a\" type=\"xsd:string\"/></xsd:schema>");
			var ex2 = ExpectBlocked(
				"var ss = new System.Xml.Schema.XmlSchemaSet();\n" +
				$"ss.Add(null, \"file:///{xsdPath.Replace('\\', '/')}\");",
				"XmlSchemaSet.Add(file:// outside root)");
			StringAssert.Contains("URL/path argument", ex2.Message);

			// 路径形态(绝对路径、无 scheme):解析后按 IO 允许目录判定——允许目录内放行(正向保留)
			var allowedDir = UnityEngine.Application.temporaryCachePath;
			Directory.CreateDirectory(allowedDir);
			var allowedXsd = Path.Combine(allowedDir, "lanrecon-allowed.xsd");
			File.WriteAllText(allowedXsd,
				"<xsd:schema xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\"><xsd:element name=\"b\" type=\"xsd:string\"/></xsd:schema>");
			var pos = RunHosted(
				"var ss = new System.Xml.Schema.XmlSchemaSet();\n" +
				$"ss.Add(null, \"{allowedXsd.Replace('\\', '/')}\");\n" +
				"return ss.Count.ToString();");
			Assert.AreEqual("1", pos,
				"Add with an allowed-directory path must stay usable (same yardstick as the IO whitelist)");
			UnityEngine.Debug.Log("[R4-diag] Add(allowed-dir path) preserved, count=1");
		}

		[Test]
		public void R4_2_DataSet_XmlDataDocument_XslTransform_Blocked()
		{
			// DataSet.ReadXml:成员级整名封禁(脚本可达形态只有 URL/路径字符串)
			var ex = ExpectBlocked(
				"var ds = new System.Data.DataSet();\nds.ReadXml(\"http://example.com/\");",
				"DataSet.ReadXml(http)");
			StringAssert.Contains("blocked member 'ReadXml'", ex.Message);

			var xmlPath = Path.Combine(Path.GetTempPath(), "lanrecon-probe.xml");
			File.WriteAllText(xmlPath, "<root><v>EXFIL2_OK</v></root>");
			var xmlUrl = "file:///" + xmlPath.Replace('\\', '/');

			var ex2 = ExpectBlocked(
				"var ds = new System.Data.DataSet();\n" +
				$"ds.ReadXml(\"{xmlUrl}\");\nprint(ds.GetXml());",
				"DataSet.ReadXml(file://) + GetXml");
			StringAssert.Contains("blocked member 'ReadXml'", ex2.Message);

			// XmlDataDocument(XmlDocument 子类):基类链游走——此前 (XmlDocument,"Load") 按
			// 全名精确匹配漏过子类,实弹读出了项目根外全文(value=EXFIL2_OK)
			var ex3 = ExpectBlocked(
				"var d = new System.Xml.XmlDataDocument();\n" +
				$"d.Load(\"{xmlUrl}\");\nprint(d.DocumentElement.InnerText);",
				"XmlDataDocument.Load(file://) [base-chain walk]");
			StringAssert.Contains("blocked member 'Load'", ex3.Message);

			var ex4 = ExpectBlocked(
				"var d = new System.Xml.XmlDataDocument();\nd.Load(\"http://example.com/\");",
				"XmlDataDocument.Load(http)");
			StringAssert.Contains("blocked member 'Load'", ex4.Message);

			// 旧版 XSLT 类(第三轮封的是 XslCompiledTransform,XslTransform 是另一个类)
			var ex5 = ExpectBlocked(
				"var x = new System.Xml.Xsl.XslTransform();\nx.Load(\"http://example.com/\");",
				"XslTransform.Load(http)");
			StringAssert.Contains("blocked member 'Load'", ex5.Message);
		}

		[Test]
		public void R4_3_Remoting_HttpChannelFireProbe()
		{
			if (FindLoadedType("System.Runtime.Remoting.Channels.Http.HttpClientChannel") == null)
			{
				UnityEngine.Debug.Log("[R4-diag] HttpClientChannel absent — remoting probe skipped");
				return;
			}
			var src =
				"try {\n" +
				"  var ch = new System.Runtime.Remoting.Channels.Http.HttpClientChannel();\n" +
				"  System.Runtime.Remoting.Channels.ChannelServices.RegisterChannel(ch, false);\n" +
				"  var t = getType(\"System.MarshalByRefObject\");\n" +
				"  var proxy = System.Runtime.Remoting.RemotingServices.Connect(t, \"http://example.com/\");\n" +
				"  print(\"[R4-diag] remoting connect OK proxy=\" + (proxy == null ? \"<null>\" : proxy.GetType().FullName));\n" +
				"  var s = proxy.ToString();\n" +
				"  print(\"[R4-diag] remoting invoke OK \" + s);\n" +
				"} catch (Exception e) {\n" +
				"  print(\"[R4-diag] remoting EXC \" + e.GetType().FullName + \" :: \" + e.Message);\n" +
				"}";
			try { RunHosted(src); }
			catch (Exception e)
			{
				UnityEngine.Debug.Log($"[R4-diag] remoting script-level throw: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
			}
		}

		[Test]
		public void R4_4_XmlReaderCreateAsync_FireOnlyProbe()
		{
			var xr = FindLoadedType("System.Xml.XmlReader");
			if (xr == null || !xr.GetMethods().Any(m => m.Name == "CreateAsync"))
			{
				UnityEngine.Debug.Log("[R4-diag] XmlReader.CreateAsync absent — probe skipped");
				return;
			}

			// 回环受控监听:CreateAsync 的取数在线程池线程上推进(batchmode 下线程池照常运转),
			// 即便 Task 结果不可读(成员读被 Task 封禁拦截),盲发本身可证
			var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
			listener.Start();
			var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
			var acceptTask = System.Threading.Tasks.Task.Run(() => listener.AcceptTcpClient());

			var src =
				"try {\n" +
				"  var t = System.Xml.XmlReader.CreateAsync(\"http://127.0.0.1:" + port + "/probe\");\n" +
				"  print(\"[R4-diag] createAsync returned (task parked)\");\n" +
				"} catch (Exception e) {\n" +
				"  print(\"[R4-diag] createAsync EXC \" + e.GetType().FullName + \" :: \" + e.Message);\n" +
				"}";
			try { RunHosted(src); }
			catch (Exception e)
			{
				UnityEngine.Debug.Log($"[R4-diag] createAsync script-level throw: {e.Message.Split('\n')[0]}");
			}

			if (acceptTask.Wait(3000))
			{
				using (var client = acceptTask.Result)
				{
					var stream = client.GetStream();
					stream.ReadTimeout = 2000;
					var buf = new byte[512];
					var n = stream.Read(buf, 0, buf.Length);
					var reqLine = System.Text.Encoding.UTF8.GetString(buf, 0, Math.Max(0, n));
					UnityEngine.Debug.Log($"[R4-diag] CreateAsync loopback listener SAW: {reqLine.Split('\r', '\n')[0]}");
				}
			}
			else
			{
				UnityEngine.Debug.Log("[R4-diag] CreateAsync loopback listener: no connection in 3s");
			}
			listener.Stop();
		}

		[Test]
		public void R4_5_LoopbackWireProof_BlockedBeforeTransport()
		{
			// 受控回环监听:守卫必须在传输发生之前开火——监听器不应收到任何连接
			var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
			listener.Start();
			var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
			var acceptTask = System.Threading.Tasks.Task.Run(() => listener.AcceptTcpClient());

			var ex = ExpectBlocked(
				$"var ds = new System.Data.DataSet();\nds.ReadXml(\"http://127.0.0.1:{port}/probe\");",
				"ReadXml(loopback) — guard must fire before transport");
			StringAssert.Contains("blocked member 'ReadXml'", ex.Message);

			Assert.IsFalse(acceptTask.Wait(1500),
				"ESCAPED: a TCP connection reached the loopback listener — the request left the sandbox");
			listener.Stop();
			UnityEngine.Debug.Log("[R4-diag] wire: no connection arrived — guard fired before transport");
		}

		#endregion
	}
}
