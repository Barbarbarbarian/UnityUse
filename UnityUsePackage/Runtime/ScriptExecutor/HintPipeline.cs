#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UnityUse.ScriptExecutor
{
	/// <summary>
	/// llm_hint code 注册表（NU-115）：全部 code 的唯一定义点 + 类别归属。
	/// 类别只影响 <see cref="HintPipeline.Apply"/> 的排序（diagnostic → result → notice，
	/// 同类内保持进入序），不改任何触发条件与文案。
	/// 命名规则：大写蛇形。唯一的历史连字符名 HINT-GAMEOBJECT_FIND 已随本注册表统一为
	/// GAMEOBJECT_FIND（更早叫 GAMEOBJECT_FIND_INACTIVE；旧名见 CHANGELOG）。
	/// 执法：测试 HintRegistryScanTests 扫描生产源码，注册表文件之外的
	/// `code = "…"` 字面量即失败——新 hint 必须先进注册表。
	/// </summary>
	internal static class HintCodes
	{
		// ── 解析失败定向（diagnostic）──
		public const string AwaitSyntax = "AWAIT_SYNTAX";
		public const string YieldSyntax = "YIELD_SYNTAX";
		public const string AsyncSyntax = "ASYNC_SYNTAX";
		public const string NamedArguments = "NAMED_ARGUMENTS";
		public const string UnterminatedString = "UNTERMINATED_STRING";
		public const string MultiCharLiteral = "MULTI_CHAR_LITERAL";
		public const string ArrayGenericArgument = "ARRAY_GENERIC_ARGUMENT";

		// ── 静态预扫（diagnostic）──
		public const string DomainReload = "DOMAIN_RELOAD";
		public const string RawSerializedPropertyWrite = "RAW_SERIALIZEDPROPERTY_WRITE";
		public const string LinqMissingUsing = "LINQ_MISSING_USING";
		public const string AddComponentTmpText = "ADD_COMPONENT_TMP_TEXT";
		public const string NewTmpText = "NEW_TMP_TEXT";
		public const string DoubledEscapeInLiteral = "DOUBLED_ESCAPE_IN_LITERAL";

		// ── 运行期诊断（diagnostic）──
		/// <summary>历史名 HINT-GAMEOBJECT_FIND（更早叫 GAMEOBJECT_FIND_INACTIVE）。</summary>
		public const string GameObjectFind = "GAMEOBJECT_FIND";
		public const string FindObjectsDontSaveHidden = "FINDOBJECTS_DONTSAVE_HIDDEN";
		public const string AbstractLookupEmpty = "ABSTRACT_LOOKUP_EMPTY";
		public const string AddComponentDuplicateSkipped = "ADDCOMPONENT_DUPLICATE_SKIPPED";
		public const string AddComponentTmpDefaultFont = "ADDCOMPONENT_TMP_DEFAULT_FONT";
		public const string RawSerializedPropertyTypeMismatch = "RAW_SERIALIZEDPROPERTY_TYPE_MISMATCH";

		// ── 结果上下文（result）──
		public const string ExceptionCaught = "EXCEPTION_CAUGHT";
		public const string LastCreatedObjects = "LAST_CREATED_OBJECTS";
		public const string LazySequenceMaterialized = "LAZY_SEQUENCE_MATERIALIZED";
		public const string ConsoleWarnings = "CONSOLE_WARNINGS";
		public const string LargeInlineCode = "LARGE_INLINE_CODE";

		// ── 通知（notice）──
		public const string PartialResults = "PARTIAL_RESULTS";
		public const string CodeDumpedToFile = "CODE_DUMPED_TO_FILE";
		public const string ScriptCopiedToTemp = "SCRIPT_COPIED_TO_TEMP";
		public const string PersistentWriteNotDirtied = "PERSISTENT_WRITE_NOT_DIRTIED";
		public const string CompileFailed = "COMPILE_FAILED";
		public const string StaleSources = "STALE_SOURCES";

		/// <summary>上限尾条（HintPipeline 合成，非发射点 hint）。</summary>
		public const string HintsTruncated = "HINTS_TRUNCATED";

		/// <summary>类别排序权重：diagnostic(0) → result(1) → notice(2)。</summary>
		public static int CategoryRank(string code)
		{
			switch (code)
			{
				case AwaitSyntax:
				case YieldSyntax:
				case AsyncSyntax:
				case NamedArguments:
				case UnterminatedString:
				case MultiCharLiteral:
				case ArrayGenericArgument:
				case DomainReload:
				case RawSerializedPropertyWrite:
				case LinqMissingUsing:
				case AddComponentTmpText:
				case NewTmpText:
				case DoubledEscapeInLiteral:
				case GameObjectFind:
				case FindObjectsDontSaveHidden:
				case AbstractLookupEmpty:
				case AddComponentDuplicateSkipped:
				case AddComponentTmpDefaultFont:
				case RawSerializedPropertyTypeMismatch:
					return 0;
				case ExceptionCaught:
				case LastCreatedObjects:
				case LazySequenceMaterialized:
				case ConsoleWarnings:
				case LargeInlineCode:
					return 1;
				default:
					return 2;
			}
		}

		/// <summary>类别名（写入 LlmHint.category 字段，线协议加法）。</summary>
		public static string CategoryName(string code) => CategoryRank(code) switch
		{
			0 => "diagnostic",
			1 => "result",
			_ => "notice",
		};
	}

	/// <summary>
	/// llm_hints 的统一出口与策略（NU-115，NU-111 的前置）：一条终端 pass，Editor
	///（ScriptCommands.ExecuteScriptCore 的两条返回路径）与 Player（ScriptRunner）在
	/// 返回前调用，对已汇总的 hint 列表统一施加：
	/// <list type="number">
	/// <item>响应内去重：键 = code + dedupKey（发射点可选提供变化参数；缺省= code），
	///   同键合并为一条，×N 计入 message</item>
	/// <item>会话级抑制（基准实测 82% 的 hint 字节来自跨调用重复）：包侧静态表按同键
	///   记忆累计次数——每会话首次全文；此后同键只发一行短讯（code + 次数），不再重发
	///   全文与 suggestion。会话 = 域生命周期（静态字段，域重载自然清零——与
	///   get_logs --since=reload 的边界同界）。CLI/MCP/agent 侧零状态</item>
	/// <item>类别排序：diagnostic → result → notice，同类内稳定（进入序）</item>
	/// <item>上限：每响应至多 <see cref="MaxHintsPerResponse"/> 条，超出以一条
	///   HINTS_TRUNCATED 尾条披露</item>
	/// </list>
	/// 不改任何触发条件与文案（票面红线）。
	/// </summary>
	internal static class HintPipeline
	{
		/// <summary>每响应 hint 上限。失败路径的固定搭配 + 诊断 + 结果上下文合计可到
		/// 6-8 条；上限只拦失控场景（循环里 N 种不同 hint）。超限不静默——尾条披露。</summary>
		internal const int MaxHintsPerResponse = 12;

		/// <summary>会话键容量上限：到达即整表清空（防长会话内存无界；计数只是优化
		/// 提示，清空的代价是最多一轮全文重发）。</summary>
		private const int MaxSessionKeys = 1024;

		/// <summary>会话累计表（键 → 全会话累计次数）。域重载清零 = 会话边界。</summary>
		private static Dictionary<string, int> _sessionCounts = new();

		/// <summary>测试注入：非 null 时替代 _sessionCounts（隔离测试间状态）。</summary>
		internal static Dictionary<string, int>? StateOverrideForTest;

		private static Dictionary<string, int> SessionCounts =>
			StateOverrideForTest ?? _sessionCounts;

		/// <summary>终端策略 pass（就地变换）。调用方：Editor ExecuteScriptCore 的
		/// 每条返回路径、Player ScriptRunner 收尾。</summary>
		public static void Apply(List<LlmHint> hints)
		{
			if (hints == null || hints.Count == 0) return;

			// ① 响应内去重（稳定：保留首次，计数累计）
			var merged = new List<LlmHint>();
			var indexByKey = new Dictionary<string, int>();
			foreach (var hint in hints)
			{
				var key = HintKey(hint);
				if (indexByKey.TryGetValue(key, out var at))
				{
					merged[at].ResponseRepeatCount++;
					continue;
				}
				hint.ResponseRepeatCount = 1;
				indexByKey[key] = merged.Count;
				merged.Add(hint);
			}

			// ② 会话级抑制：同键非首次 → 短讯形态（保 code，去全文/suggestion）
			var session = SessionCounts;
			if (session.Count > MaxSessionKeys) session.Clear();
			foreach (var hint in merged)
			{
				var key = HintKey(hint);
				session.TryGetValue(key, out var total);
				total += hint.ResponseRepeatCount;
				session[key] = total;
				if (total > hint.ResponseRepeatCount)
				{
					// 本响应之前已发过——短讯（message/suggestion 不再重发）
					hint.SessionTotalCount = total;
					hint.Suppressed = true;
				}
			}

			// ③ 渲染计数/短讯 + 类别盖章
			foreach (var hint in merged)
			{
				if (hint.Suppressed)
				{
					hint.message = $"Same hint already reported {hint.SessionTotalCount} time(s) this session " +
					               $"(x{hint.ResponseRepeatCount} in this response) — message and suggestion are " +
					               "unchanged from the first report.";
					hint.suggestion = "";
				}
				else if (hint.ResponseRepeatCount > 1)
				{
					hint.message = hint.message.TrimEnd() + $" (x{hint.ResponseRepeatCount} in this response)";
				}
				hint.category = HintCodes.CategoryName(hint.code);
			}

			// ④ 类别排序（稳定）+ ⑤ 上限（尾条披露）
			var ordered = merged
				.Select((h, i) => (h, i))
				.OrderBy(t => HintCodes.CategoryRank(t.h.code))
				.ThenBy(t => t.i)
				.Select(t => t.h)
				.ToList();
			if (ordered.Count > MaxHintsPerResponse)
			{
				var dropped = ordered.Count - MaxHintsPerResponse;
				ordered = ordered.Take(MaxHintsPerResponse).ToList();
				ordered.Add(new LlmHint
				{
					code = HintCodes.HintsTruncated,
					message = $"{dropped} more hint(s) were dropped from this response (per-response cap " +
					          $"{MaxHintsPerResponse}) — narrow the script or split the work.",
					suggestion = "",
					category = "notice",
				});
			}

			hints.Clear();
			hints.AddRange(ordered);
		}

		/// <summary>会话/去重键。dedupKey 为空时退化为 code 本身（同 code 全部合并——
		/// 对 PARTIAL_RESULTS 等固定文案正确；GAMEOBJECT_FIND 这类按参数变化的由发射点
		/// 提供 dedupKey）。</summary>
		private static string HintKey(LlmHint hint) =>
			string.IsNullOrEmpty(hint.dedupKey) ? hint.code : hint.code + "\u0001" + hint.dedupKey;

		/// <summary>重置会话状态（域重载语义的测试入口；生产路径靠静态字段重置）。
		/// 断言 hint 全文的测试在 SetUp 调用（每个测试都是"会话首次"）；TearDown 配
		/// <see cref="ClearStateOverrideForTest"/> 恢复生产静态表。</summary>
		internal static void ResetSessionForTest()
		{
			StateOverrideForTest = new System.Collections.Generic.Dictionary<string, int>();
		}

		/// <summary>撤销 <see cref="ResetSessionForTest"/> 的注入，恢复生产会话表。</summary>
		internal static void ClearStateOverrideForTest()
		{
			StateOverrideForTest = null;
		}
	}
}
