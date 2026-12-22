#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityUse.Test.Editor
{
	/// <summary>矩阵 fixture 的枚举槽（raw value 通道 = intValue）。</summary>
	public enum Nu111Enum { A = 0, B = 7, C = 13 }

	/// <summary>矩阵 fixture 的嵌套可序列化类（提供 Generic 槽）。</summary>
	[Serializable]
	public class Nu111Nested { public int x; public float y; }

	/// <summary>
	/// 兼容矩阵 probe fixture：每个 SerializedPropertyType 一个字段（NU-111 票面红线——
	/// 矩阵必须实测，不许凭记忆手写）。字段默认值全零/false/空，探针哨兵值全部非零，
	/// 使"读回未变"可判定为拒收。
	/// </summary>
	public class Nu111MatrixSo : ScriptableObject
	{
		public int slotInteger;
		public bool slotBoolean;
		public float slotFloat;
		public string slotString = "";
		public Color slotColor;
		public Texture2D slotObjectReference = null!;
		public LayerMask slotLayerMask;
		public Nu111Enum slotEnum = Nu111Enum.A;
		public Vector2 slotVector2;
		public Vector3 slotVector3;
		public Vector4 slotVector4;
		public Rect slotRect;
		public char slotChar;
		public AnimationCurve slotCurve = new AnimationCurve();
		public Bounds slotBounds;
		public Gradient slotGradient = new Gradient();
		public Quaternion slotQuaternion;
		public Vector2Int slotVector2Int;
		public Vector3Int slotVector3Int;
		public RectInt slotRectInt;
		public BoundsInt slotBoundsInt;
		public Nu111Nested slotGeneric = new Nu111Nested();
		[SerializeReference] public object slotManagedReference = new Nu111Nested();
		public int[] slotArray = new int[] { 0 };
		public Hash128 slotHash128;
	}

	/// <summary>
	/// SerializedProperty 类型化 setter × 槽类型兼容矩阵的实测锁定测试（NU-111）。
	/// Unity 对「setter 写不兼容槽」的拒收形态 = 控制台报错 + 不写值（不抛异常）——
	/// 这正是运行期归因 hint（SerializedPropertyWriteAdvisor）要覆盖的静默陷阱。
	/// 本测试在真实 Unity 上重放全矩阵（setter 面由反射动态发现，绝不手列），把观测
	/// 与 advisor 的 RejectedSlots 严格比对：漏报/误报都算漂移。刷新表 = 重跑本测试，
	/// 按失败消息（或 Temp/nu111-compat-matrix.txt 落盘副本）里的生成源码拷回。
	/// 判定信号：① 该次写入期间捕获的 LogType.Error（主信号——拒收必报错）；
	/// ② 写入前后 boxedValue 是否变化（交叉验证）。两者同时成立 = 拒收；
	/// 抛异常的组合不算静默拒收（脚本会响亮死，无需 hint）。
	/// </summary>
	[TestFixture]
	public class SerializedPropertyCompatMatrixTests
	{
		/// <summary>探针哨兵值（全部非默认，保证"读回未变"可归因拒收）。
		/// 动态发现的 setter 若无哨兵则跳过并在落盘结果中披露。</summary>
		private static readonly Dictionary<string, object> Sentinels = new()
		{
			["intValue"] = 7,
			["uintValue"] = 7u,
			["longValue"] = 7L,
			["ulongValue"] = 7UL,
			["doubleValue"] = 7d,
			["floatValue"] = 3.25f,
			["boolValue"] = true,
			["stringValue"] = "nu111",
			["colorValue"] = new Color(0.25f, 0.5f, 0.75f, 0.5f),
			["vector2Value"] = new Vector2(2.5f, 3.5f),
			["vector3Value"] = new Vector3(2.5f, 3.5f, 4.5f),
			["vector4Value"] = new Vector4(2.5f, 3.5f, 4.5f, 5.5f),
			["vector2IntValue"] = new Vector2Int(5, 6),
			["vector3IntValue"] = new Vector3Int(5, 6, 7),
			["quaternionValue"] = Quaternion.Euler(30f, 60f, 90f),
			["boundsValue"] = new Bounds(new Vector3(1, 2, 3), new Vector3(4, 5, 6)),
			["boundsIntValue"] = new BoundsInt(new Vector3Int(1, 2, 3), new Vector3Int(4, 5, 6)),
			["rectValue"] = new Rect(1f, 2f, 3f, 4f),
			["rectIntValue"] = new RectInt(1, 2, 3, 4),
			["gradientValue"] = new Gradient(),
			["animationCurveValue"] = new AnimationCurve(),
			["boxedValue"] = 7,
			["enumValueIndex"] = 1,
			["arraySize"] = 3,
		};

		/// <summary>哨兵解析：表内直取；需要宿主对象的（objectReferenceValue）与表外补充项
		/// 在此特判；返回 null = 该 setter 跳过（落盘披露）。</summary>
		private static object? SentinelFor(string setterName, ScriptableObject probeTarget) => setterName switch
		{
			"objectReferenceValue" => probeTarget,
			_ => Sentinels.TryGetValue(setterName, out var v) ? v : null,
		};

		/// <summary>锁定断言：advisor 表与实测观测严格相等。有意触发大量 Unity 拒收
		/// 报错——interactive runner 需要 ignoreFailingMessages（headless 反射 runner
		/// 无 LogAssert 管控，设置无效但无害）。</summary>
		[Test]
		public void AdvisorRejectSets_MatchLiveBehavior()
		{
			var wasIgnoring = false;
			try { wasIgnoring = LogAssert.ignoreFailingMessages; LogAssert.ignoreFailingMessages = true; }
			catch (InvalidOperationException) { /* 反射 runner 无 LogScope——跳过 */ }

			Dictionary<string, SortedSet<string>> observed;
			List<string> dump;
			try
			{
				(observed, dump) = ProbeMatrix();
			}
			finally
			{
				try { LogAssert.ignoreFailingMessages = wasIgnoring; } catch (InvalidOperationException) { }
			}

			WriteDumpFile(dump, observed);

			var advisor = UnityUse.ScriptExecutor.SerializedPropertyWriteAdvisor.RejectedSlots;
			var problems = new List<string>();
			foreach (var setter in observed.Keys.Concat(advisor.Keys).Distinct().OrderBy(k => k))
			{
				observed.TryGetValue(setter, out var obsSet);
				advisor.TryGetValue(setter, out var advSet);
				var obs = obsSet ?? new SortedSet<string>();
				var adv = (advSet ?? new HashSet<SerializedPropertyType>()).Select(t => t.ToString());
				foreach (var missing in obs.Except(adv))
					problems.Add($"advisor MISSES a real rejection: {setter} on {missing}");
				foreach (var extra in adv.Except(obs))
					problems.Add($"advisor claims a rejection that did NOT happen: {setter} on {extra}");
			}

			if (problems.Count > 0)
				Assert.Fail("SerializedPropertyWriteAdvisor.RejectedSlots drifted from live behavior " +
					"(NU-111: refresh the table from the generated source below).\n" +
					string.Join("\n", problems) +
					"\n\nGenerated table:\n" + GenerateAdvisorSource(observed));
		}

		/// <summary>全矩阵探针：setter 面与槽面动态发现，返回（拒收集合, 逐组合落盘行）。</summary>
		private static (Dictionary<string, SortedSet<string>> rejected, List<string> dump) ProbeMatrix()
		{
			var lines = new List<string>();
			var rejected = new Dictionary<string, SortedSet<string>>();
			var thrownCount = 0;

			var so = ScriptableObject.CreateInstance<Nu111MatrixSo>();
			try
			{
				var serialized = new SerializedObject(so);

				// 槽清单：fixture 字段 + 数组的 ArraySize 子属性（ArraySize 槽的唯一来源）
				var slotPaths = typeof(Nu111MatrixSo).GetFields(BindingFlags.Public | BindingFlags.Instance)
					.Select(f => f.Name).ToList();
				slotPaths.Add("slotArray.ArraySize");

				// setter 面：运行时反射发现（绝不手列——版本间面有差异），需有公开 setter
				var setters = typeof(SerializedProperty).GetProperties(BindingFlags.Public | BindingFlags.Instance)
					.Where(p => p.CanWrite && (p.Name.EndsWith("Value") || p.Name == "enumValueIndex"))
					.Select(p => p.Name)
					.OrderBy(n => n)
					.ToList();
				var skipped = setters.Where(s => SentinelFor(s, so) == null).ToList();
				setters = setters.Where(s => SentinelFor(s, so) != null).ToList();
				lines.Add($"# setter surface discovered: {string.Join(", ", setters)}");
				if (skipped.Count > 0)
					lines.Add($"# skipped (no sentinel): {string.Join(", ", skipped)}");
				lines.Add($"# slots: {string.Join(", ", slotPaths.Select(p => p + " (" + SlotTypeOf(serialized, p) + ")"))}");
				lines.Add("");

				var errorLogs = new List<string>();
				void OnLog(string condition, string stack, LogType type)
				{
					if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
						errorLogs.Add($"{type}: {condition}");
				}
				Application.logMessageReceived += OnLog;
				try
				{
					foreach (var slotPath in slotPaths)
					{
						var sp = serialized.FindProperty(slotPath);
						if (sp == null) { lines.Add($"!! slot not found: {slotPath}"); continue; }
						var slotName = sp.propertyType.ToString();

						foreach (var setterName in setters)
						{
							var prop = typeof(SerializedProperty).GetProperty(setterName);
							errorLogs.Clear();
							object? before = SafeBoxed(sp);

							string invokeCls;
							// 注意：值直接传哨兵—— SetValue 第二参是值本体，不是参数数组
							//（首版误传 new[]{sentinel}，全部组合 ArgumentException，教训留档）
							try { prop!.SetValue(sp, SentinelFor(setterName, so)); invokeCls = "ok"; }
							catch (Exception ex) { invokeCls = "threw:" + ex.GetBaseException().GetType().Name; thrownCount++; }

							object? after = SafeBoxed(sp);
							bool? changed = null;
							if (before != null || after != null)
								changed = !Equals(before, after);

							bool logged = errorLogs.Count > 0;
							// 拒收判定 = 有拒收日志（唯一干净信号）。读回交叉验证被两个探针
							// 现象污染，只留落盘供人工复核：① 同槽按字母序连续试写，早先被
							// 接受的 setter 已改变基准（enumValueIndex 先把 Enum 写到 B=7，
							// 轮到 intValue 时 7==7 → 假"未变"）；② boxedValue 在数组/PPtr
							// 槽上每次物化新实例或不可读（假"已变"/n/a）。拒收必发日志是
							// run3l/run3j 事故的可见形态，也是本 hint 族的定义
							bool isRejected = logged;

							if (isRejected)
							{
								if (!rejected.TryGetValue(setterName, out var set)) rejected[setterName] = set = new SortedSet<string>();
								set.Add(slotName);
							}
							lines.Add($"{setterName,-22} {slotName,-16} {invokeCls,-18} log={logged} boxedChanged={changed?.ToString() ?? "n/a"}" +
								(logged ? $"  [{errorLogs[0]}]" : ""));
						}
					}
				}
				finally { Application.logMessageReceived -= OnLog; }

				lines.Insert(0, $"# rejected setters: {rejected.Count}, throwing combos: {thrownCount}");
			}
			finally { UnityEngine.Object.DestroyImmediate(so); }

			return (rejected, lines);
		}

		private static SerializedPropertyType SlotTypeOf(SerializedObject so, string path)
		{
			var sp = so.FindProperty(path);
			return sp != null ? sp.propertyType : SerializedPropertyType.Generic;
		}

		/// <summary>boxedValue 读回（个别槽型可能抛——n/a 处理）。</summary>
		private static object? SafeBoxed(SerializedProperty sp)
		{
			try { return sp.boxedValue; }
			catch { return null; }
		}

		/// <summary>观测落盘（刷新表的工作副本；路径推导失败不致命——失败消息里有同款生成源码）。</summary>
		private static void WriteDumpFile(List<string> lines, Dictionary<string, SortedSet<string>> rejected)
		{
			try
			{
				var full = new List<string>(lines)
				{
					"",
					"── GENERATED ADVISOR TABLE（拷入 SerializedPropertyWriteAdvisor.RejectedSlots）──",
					GenerateAdvisorSource(rejected)
				};
				// HeadlessTestProject 布局：<repo>/tools/HeadlessTestProject/Assets → 仓库根 Temp/
				var repoTemp = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "Temp"));
				Directory.CreateDirectory(repoTemp);
				File.WriteAllText(Path.Combine(repoTemp, "nu111-compat-matrix.txt"),
					string.Join("\n", full), new UTF8Encoding(false));
			}
			catch (Exception ex)
			{
				Debug.Log($"[NU111] matrix dump file skipped: {ex.Message}");
			}
		}

		/// <summary>由观测生成 advisor 的 RejectedSlots 字典源码（空集的 setter 不出条目）。</summary>
		private static string GenerateAdvisorSource(Dictionary<string, SortedSet<string>> rejected)
		{
			if (rejected.Count == 0) return "// (no rejections observed)";
			var sb = new StringBuilder();
			sb.AppendLine("internal static readonly Dictionary<string, HashSet<SerializedPropertyType>> RejectedSlots = new()");
			sb.AppendLine("{");
			foreach (var kv in rejected)
				sb.AppendLine($"    [\"{kv.Key}\"] = new HashSet<SerializedPropertyType> {{ " +
					string.Join(", ", kv.Value.Select(v => $"SerializedPropertyType.{v}")) + " },");
			sb.AppendLine("};");
			return sb.ToString();
		}
	}
}
#endif
