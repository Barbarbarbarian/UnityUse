#nullable enable
using System;
using System.Collections.Generic;

namespace UnityUse.Runtime.Utils
{
	/// <summary>
	/// 错误路径的模糊提示共用件（2026-10 Round-3 P1/P3）。
	/// 设计原则（inform, never act，见 DesignDecisions 2026-10-15）：
	/// 只提供环境已知的事实（最接近的现存名字），永不替 agent 修正并执行猜测；
	/// 置信分层由调用方按距离分档口吻（≤1 且唯一才用肯定句，否则列候选 + 指路）。
	/// 性能口径：全部运行在失败已发生的错误路径上；长度预过滤（距离 ≥ 长度差）先剪枝，
	/// DP 两行滚动数组按 NearestBy 单次分配复用——500 候选的大类约 1ms 量级。
	/// </summary>
	internal static class FuzzyHint
	{
		/// <summary>
		/// Levenshtein 编辑距离（两行滚动数组）。默认大小写不敏感（UCMD 错误提示的模糊匹配口径）；
		/// caseSensitive=true 供 USL 动词建议等严格匹配场景（该调用点的 StartsWith 守卫也是
		/// Ordinal——包内唯一实现，UslDriver 的私有版已并 herein）。
		/// </summary>
		public static int Distance(string? a, string? b, bool caseSensitive = false)
		{
			if (a == null || b == null) return int.MaxValue;
			if (a.Length == 0) return b.Length;
			if (b.Length == 0) return a.Length;
			if (a.Length < b.Length) (a, b) = (b, a);   // 让 b 是短串，行数组更小

			var prev = new int[b.Length + 1];
			var curr = new int[b.Length + 1];
			for (int j = 0; j <= b.Length; j++) prev[j] = j;

			for (int i = 1; i <= a.Length; i++)
			{
				curr[0] = i;
				var ca = caseSensitive ? a[i - 1] : char.ToLowerInvariant(a[i - 1]);
				for (int j = 1; j <= b.Length; j++)
				{
					var cost = ca == (caseSensitive ? b[j - 1] : char.ToLowerInvariant(b[j - 1])) ? 0 : 1;
					curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
				}
				(prev, curr) = (curr, prev);
			}
			return prev[b.Length];
		}

		/// <summary>
		/// 候选中距 requested ≤ maxDistance 的近邻（升序不稳定，调用方自行排序分层）。
		/// 长度预过滤：距离 ≥ 长度差，差超过 maxDistance 的候选不进 DP。
		/// </summary>
		public static List<(string Name, int Dist)> NearestBy(string requested, IEnumerable<string> candidates, int maxDistance)
		{
			var result = new List<(string, int)>();
			foreach (var c in candidates)
			{
				if (string.IsNullOrEmpty(c)) continue;
				if (Math.Abs(c.Length - requested.Length) > maxDistance) continue;  // 免 DP 剪枝
				var d = Distance(requested, c);
				if (d <= maxDistance) result.Add((c, d));
			}
			return result;
		}

		/// <summary>
		/// get_object 定位键缺失时的错键指路（P3）：对原始 JSON 的键做归一化（去下划线小写）
		/// 三层匹配——精确（scenePath→scene_path）→ Levenshtein ≤2 → 包含（path ⊂ scene_path）。
		/// 命中返回 " — did you mean 'X'?" 形态的后缀；无命中/解析失败返回 null（保留原报错）。
		/// 优先序 scene_path &gt; instance_id &gt; asset_path（场景物体是 agent 最常见意图）。
		/// json 接受 null（调用方的 parametersJson 就是可空的——JObject.Parse(null) 抛
		/// ArgumentNullException 被下方 catch 收编为"无提示"，与空串行为一致）。
		/// </summary>
		public static string? LocatorKeyHint(string? json)
		{
			if (string.IsNullOrEmpty(json)) return null;
			try
			{
				var obj = Newtonsoft.Json.Linq.JObject.Parse(json!);
				if (obj.Count == 0) return null;

				var legal = new[] { "scene_path", "instance_id", "asset_path" };   // 优先序
				string? best = null;
				var bestDist = int.MaxValue;
				foreach (var prop in obj.Properties())
				{
					var norm = prop.Name.ToLowerInvariant().Replace("_", "");
					if (norm.Length == 0) continue;
					for (var li = 0; li < legal.Length; li++)
					{
						var lnorm = legal[li].Replace("_", "");
						int d;
						if (norm == lnorm) d = 0;
						else if (lnorm.Contains(norm)) d = 1;              // path ⊂ scene_path：包含视为强信号
						else d = Distance(norm, lnorm);
						// 同距离时保留优先序更靠前的（< 而非 <=）
						if (d < bestDist && d <= 2) { bestDist = d; best = legal[li]; }
					}
				}
				return best == null ? null : $" — did you mean '{best}'?";
			}
			catch
			{
				return null;   // 提示是附加信息，原始 JSON 解析失败不干扰原报错
			}
		}
	}
}
