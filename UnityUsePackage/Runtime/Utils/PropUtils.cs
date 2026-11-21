#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor {
	/// <summary>
	/// Editor 工具类，用于在脚本中设置组件的序列化字段（包括 [SerializeField] 私有字段）。
	/// UCMD-only（internal by design）：仅供 UCMD 脚本经隐式别名/全限定名调用，用户程序集
	/// 不可 C# 直调（防意外依赖）；脚本可达性由 ScriptAliasVisibilityTests 锁定，改回 public
	/// 前先读 DesignDecisions.md 决策记录 2026-11-21。
	/// </summary>
	internal class PropUtils
	{
		private static bool _capturePlayWrites;
		private static bool _playWriteSeen;
		internal static bool? PlayModeOverrideForTest;

		/// <summary>每次 execute_* 调用开始一个新的 Play 场景写入收集窗口。</summary>
		public static void BeginPlayWriteCapture()
		{
			_capturePlayWrites = true;
			_playWriteSeen = false;
		}

		/// <summary>结束窗口并返回是否发生过真实 Play 场景写入；重复消费返回 false。</summary>
		public static bool ConsumePlaySceneWrite()
		{
			var seen = _playWriteSeen;
			_capturePlayWrites = false;
			_playWriteSeen = false;
			return seen;
		}

		private static void NotePlaySceneWriteIfNeeded(Object target)
		{
			if (!_capturePlayWrites || !(PlayModeOverrideForTest ?? Application.isPlaying)) return;
			if (target is GameObject go && go.scene.IsValid() ||
			    target is Component component && component.gameObject.scene.IsValid())
			{
				_playWriteSeen = true;
			}
		}

		/// <summary>
		/// 内部哨兵对象，用于 TryGetProperty 区分"属性未找到"和"属性值为 null"
		/// </summary>
		private static readonly object NotFoundSentinel = new object();

		/// <summary>
		/// 查找序列化属性，自动处理 [field: SerializeField] 的属性（backing field）
		/// 以及 Unity 内置组件的 m_ 前缀私有序列化字段（如 mass → m_Mass）。
		/// </summary>
		/// <summary>
		/// property 找不到时的定向诊断（2026-09 LLM-feedback 批次）：
		/// 运行时属性名 vs 序列化字段名（m_ 前缀等）的差异此前毫无提示，调用方只能瞎猜。
		/// 两条线索：同名运行时属性存在（名字对但不是序列化通道）；近似序列化字段（did you mean）。
		/// </summary>
		private static string BuildNotFoundDiagnostic(Object target, string propertyPath)
		{
			var type = target.GetType();
			var baseMsg = $"property '{propertyPath}' not found on {type.Name}";
			var hints = new List<string>();

			// 线索 1：同名运行时属性/公共字段存在——名字是对的，但 PropUtils 走序列化通道
			try
			{
				var runtimeProp = type.GetProperty(propertyPath,
					System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
					System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.FlattenHierarchy);
				if (runtimeProp != null)
					hints.Add($"a runtime property '{propertyPath}' exists but is not a serialized field — PropUtils writes SERIALIZED fields only");
			}
			catch (System.Reflection.AmbiguousMatchException) { /* 重载属性，忽略此线索 */ }

			// 线索 2：近似序列化字段（did you mean）。候选源两条（Round-3 P2）：
			// ① SerializedObject.GetIterator 遍历真实序列化树（native 字段 m_Mass 等天然可见——
			//    Rigidbody/Camera 等内建组件的序列化字段托管反射看不见，此前候选恒为空、提示永不触发）；
			// ② 沿继承链的托管反射（public + [SerializeField]，用户脚本字段）——与 ① 去重合并。
			// 剥掉 m_/_ 前缀后做大小写不敏感的包含匹配（font → m_fontAsset），再叠 Levenshtein
			// 模糊档（置信分层：≤1 且唯一才用肯定口吻）。
			// 查询侧同样剥前缀（2026-10 D4 探针修正）：m_Target 这类"带错误/残缺前缀"的查询
			// 此前不剥（m_target 与候选剥后的 targetgraphic 互不包含），基准实测零提示。
			var queryRaw = propertyPath.ToLowerInvariant();
			var query = queryRaw;
			if (query.StartsWith("m_")) query = query.Substring(2);
			else if (query.StartsWith("_")) query = query.Substring(1);
			var near = new List<string>();
			var strippedCandidates = new List<string>();
			for (var t = type; t != null && t != typeof(object); t = t.BaseType)
			{
				System.Reflection.FieldInfo[] fields;
				try { fields = t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly); }
				catch { continue; }
				foreach (var f in fields)
				{
					if (!f.IsPublic && !f.IsDefined(typeof(SerializeField), false)) continue;
					var stripped = f.Name;
					if (stripped.StartsWith("m_")) stripped = stripped.Substring(2);
					else if (stripped.StartsWith("_")) stripped = stripped.Substring(1);
					stripped = stripped.ToLowerInvariant();
					if (!strippedCandidates.Contains(f.Name)) strippedCandidates.Add(f.Name);

					var hit = (stripped.Contains(query) && query.Length >= 2) ||
					          (query.Contains(stripped) && stripped.Length >= 4);
					if (hit && !near.Contains(f.Name)) near.Add(f.Name);
				}
			}

			// ① 序列化树遍历：depth==0 只收根字段名（m_LocalPosition.x 这类子项不进候选）。
			//    native 组件的迭代器命名不统一：Rigidbody 给 m_Mass、Camera 给 "near clip plane"
			//    （带空格的显示名）——归一化同时剥 m_/_ 前缀和空格
			try
			{
				var so = new SerializedObject(target);
				var it = so.GetIterator();
				while (it.Next(true))
				{
					if (it.depth != 0) continue;
					var fieldName = it.name;
					if (string.IsNullOrEmpty(fieldName) || strippedCandidates.Contains(fieldName)) continue;
					strippedCandidates.Add(fieldName);

					var stripped = fieldName;
					if (stripped.StartsWith("m_")) stripped = stripped.Substring(2);
					else if (stripped.StartsWith("_")) stripped = stripped.Substring(1);
					stripped = stripped.Replace(" ", "").ToLowerInvariant();

					var hit = (stripped.Contains(query) && query.Length >= 2) ||
					          (query.Contains(stripped) && stripped.Length >= 4);
					if (hit && !near.Contains(fieldName)) near.Add(fieldName);
				}
			}
			catch { /* 序列化树不可遍历时退回托管候选（提示是附加信息） */ }

			// 模糊档（massa→m_Mass：包含双向都不中的换位/缺字母错拼）：剥前缀后 Levenshtein，
			// 置信分层——≤1 且唯一才并入 did-you-mean，否则不改写既有提示（低置信不猜）
			if (near.Count == 0 && query.Length >= 4)
			{
				var fuzzy = UnityUse.Runtime.Utils.FuzzyHint.NearestBy(query,
					strippedCandidates.Select(n =>
					{
						var s = n.StartsWith("m_") ? n.Substring(2) : n.StartsWith("_") ? n.Substring(1) : n;
						return s.ToLowerInvariant();
					}).Distinct(), 2);
				if (fuzzy.Count > 0)
				{
					var top = fuzzy.OrderBy(n => n.Dist).ThenBy(n => n.Name, System.StringComparer.Ordinal).Take(3).ToList();
					if (top[0].Dist <= 1 && (top.Count == 1 || top[1].Dist > top[0].Dist))
					{
						var original = strippedCandidates.First(n =>
							(n.StartsWith("m_") ? n.Substring(2) : n.StartsWith("_") ? n.Substring(1) : n)
							.Equals(top[0].Name, System.StringComparison.OrdinalIgnoreCase));
						near.Add(original);
					}
				}
			}

			if (near.Count > 0)
			{
				near.Sort((a, b) => a.Length.CompareTo(b.Length));
				hints.Add($"did you mean '{string.Join("', '", near.Take(3))}'? (PropUtils uses serialized field names; m_-prefixed private fields are common on Unity built-in components)");
			}

			return hints.Count > 0 ? $"{baseMsg} — {string.Join("; ", hints)}" : baseMsg;
		}

		private static SerializedProperty FindPropertyAuto(SerializedObject serializedObject, string propertyPath)
		{
			// Unity 2022+ FindProperty 永不返回 null，需通过 propertyPath 一致性验证
			// 先试 backing field（[field: SerializeField]），再试直接名（[SerializeField]）
			var backingFieldName = $"<{propertyPath}>k__BackingField";
			var property = serializedObject.FindProperty(backingFieldName);
			if (property != null && property.propertyPath == backingFieldName)
				return property;

			property = serializedObject.FindProperty(propertyPath);
			if (property != null && property.propertyPath == propertyPath)
				return property;

			// 回退：尝试 Unity 内置组件的 m_ 前缀私有字段约定（mass → m_Mass）。
			// 用户脚本/agent 通常用公共属性名（mass）而非序列化字段名（m_Mass），
			// 此回退让 PropUtils 能对内置组件（Rigidbody/Collider 等）按属性名写入。
			// 仅当原名不以 m_ 开头时尝试，避免对已带前缀的名字做 m_m_ 重复。
			if (!propertyPath.StartsWith("m_") && propertyPath.Length > 0)
			{
				var prefixedName = "m_" + char.ToUpperInvariant(propertyPath[0]) + propertyPath.Substring(1);
				property = serializedObject.FindProperty(prefixedName);
				if (property != null && property.propertyPath == prefixedName)
					return property;
			}

			return null;
		}

		/// <summary>
		/// 设置对象的序列化属性值。支持 public 字段和 [SerializeField] 私有字段。
		/// 失败时抛出 <see cref="System.InvalidOperationException"/>（消息说明原因与替代方案）——
		/// 直接调用者（如 agent 脚本）必须能感知失败，绝不静默。
		/// </summary>
		/// <param name="target">目标对象（Component 或 ScriptableObject）</param>
		/// <param name="propertyPath">属性路径，支持嵌套如 "config.difficulty"</param>
		/// <param name="value">新值</param>
		/// <returns>设置成功返回 true（失败时抛异常，不会返回 false）</returns>
		public static bool SetProperty(Object target, string propertyPath, object value)
		{
			if (SetPropertyCore(target, propertyPath, value, out var error))
				return true;
			throw new System.InvalidOperationException($"[PropUtils] SetProperty failed: {error}");
		}

		/// <summary>
		/// 与 <see cref="SetProperty(Object,string,object)"/> 相同，但失败时不抛异常、不输出日志——
		/// 供有反射兜底的调用方（如执行器成员赋值链）使用，避免对 'name'/'position'
		/// 等非 SerializedObject 属性的正常回退产生噪音。
		/// </summary>
		public static bool TrySetProperty(Object target, string propertyPath, object value)
			=> SetPropertyCore(target, propertyPath, value, out _);

		/// <summary>
		/// 批量写入多个序列化字段（params 形态：path/value 成对）。
		/// NU-60-A（run3j-CLI S2 的结构性解）：每调用一趟 Apply 的 SetProperty 把 bulk
		/// 场景（261 字段）推向手搓裸 SerializedObject——然后 propertyType 分派写错
		///（Boolean 槽调 intValue 被 Unity 静默拒收 ×261）。本方法给 bulk 一条正当路径：
		/// 单 SerializedObject、单 Apply、单 Undo 记录，逐对复用 SetPropertyValue 的
		/// propertyType 分派与类型校验（DEF-3 引用槽校验在内）。
		/// 原子语义（最重要的设计决策）：先全量解析+校验，再统一写入；任一对失败即抛
		/// InvalidOperationException（点名第几对/路径/原因）——Apply 未发生，零部分
		/// 写入。批量场景 agent 要的是一处报错一处修，不是 244 成 17 败的半张表；
		/// 想要 best-effort 的人本就该逐字段调 SetProperty。
		/// 返回写入的字段数（确认面）。UCMD 两种调用形态都通（binder 已支持 ParamArray
		/// 打包，2026-11-20 活体实测）：变长平铺与预构建 object[]。
		/// </summary>
		/// <param name="target">目标对象（Component 或 ScriptableObject）</param>
		/// <param name="pathValuePairs">path/value 成对参数：("m_Enabled", true, "m_Intensity", 2.5)</param>
		public static int SetProperties(Object target, params object[] pathValuePairs)
		{
			if (pathValuePairs == null || pathValuePairs.Length == 0)
				throw new System.InvalidOperationException("[PropUtils] SetProperties: no path/value pairs given — pass (\"fieldName\", value) pairs");
			if (pathValuePairs.Length % 2 != 0)
				throw new System.InvalidOperationException(
					$"[PropUtils] SetProperties: expected path/value pairs, got {pathValuePairs.Length} arguments (odd count — the last path \"{pathValuePairs[pathValuePairs.Length - 1]}\" has no value)");

			using var serializedObject = new SerializedObject(target);
			var partOfPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(target);

			// 阶段一：全量解析（失败在写入之前——原子性的前半）
			var pairs = new (string path, SerializedProperty prop, string resolvedPath, bool wasOverride)[pathValuePairs.Length / 2];
			for (int i = 0; i < pairs.Length; i++)
			{
				var path = pathValuePairs[i * 2] as string;
				if (string.IsNullOrEmpty(path))
					throw new System.InvalidOperationException(
						$"[PropUtils] SetProperties: pair {i + 1} has a non-string path ({pathValuePairs[i * 2]?.GetType().Name ?? "null"}) — paths are strings");
				var property = FindPropertyAuto(serializedObject, path);
				if (property == null)
					throw new System.InvalidOperationException(
						$"[PropUtils] SetProperties: pair {i + 1} failed: {BuildNotFoundDiagnostic(target, path)}");
				pairs[i] = (path, property, property.propertyPath, partOfPrefabInstance && property.prefabOverride);
			}

			// Record 必须先于任何写入（单条 Undo 记录覆盖整批）
			Undo.RecordObject(target, $"Set {pairs.Length} properties");

			// 阶段二：写入（失败则抛、不 Apply——SerializedObject 未 Apply 的写入随
			// dispose 丢弃，已写的对不落地：原子性的后半）
			for (int i = 0; i < pairs.Length; i++)
			{
				if (!SetPropertyValue(pairs[i].prop, pathValuePairs[i * 2 + 1], out var error))
					throw new System.InvalidOperationException(
						$"[PropUtils] SetProperties: pair {i + 1} ('{pairs[i].path}') failed: {error}");
			}

			var applied = serializedObject.ApplyModifiedProperties();
			if (applied)
				NotePlaySceneWriteIfNeeded(target);
			if (applied && partOfPrefabInstance)
			{
				foreach (var p in pairs)
					ReportPrefabOverrideChange(target, p.resolvedPath, p.wasOverride);
			}
			return pairs.Length;
		}

		private static bool SetPropertyCore(Object target, string propertyPath, object value, out string error)
		{
			error = null;
			if (target == null)
			{
				error = "target is null";
				return false;
			}

			if (string.IsNullOrEmpty(propertyPath))
			{
				error = "propertyPath is empty";
				return false;
			}

			using var serializedObject = new SerializedObject(target);
			var property = FindPropertyAuto(serializedObject, propertyPath);

			if (property == null)
			{
				error = BuildNotFoundDiagnostic(target, propertyPath);
				return false;
			}

			// prefab 实例：记录写入前的 override 状态，Apply 后对比并报告变化（见 ReportPrefabOverrideChange）
			var partOfPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(target);
			var resolvedPath = property.propertyPath;
			var wasOverride = partOfPrefabInstance && property.prefabOverride;

			// Record 必须先于任何写入（包括 Generic 走 boxedValue 失败后的反射写路径），
			// 否则 undo 快照到的是修改后的状态
			Undo.RecordObject(target, $"Set {propertyPath}");
			if (!SetPropertyValue(property, value, out error))
			{
				return false;
			}

			var applied = serializedObject.ApplyModifiedProperties();
			if (applied)
				NotePlaySceneWriteIfNeeded(target);
			if (applied && partOfPrefabInstance)
				ReportPrefabOverrideChange(target, resolvedPath, wasOverride);
			return true;
		}

		/// <summary>
		/// 获取对象的序列化属性值。
		/// </summary>
		/// <param name="target">目标对象</param>
		/// <param name="propertyPath">属性路径</param>
		/// <returns>属性值，如果不存在返回 null</returns>
		public static object GetProperty(Object target, string propertyPath)
		{
			if (target == null || string.IsNullOrEmpty(propertyPath))
				return null;

			using var serializedObject = new SerializedObject(target);
			var property = FindPropertyAuto(serializedObject, propertyPath);

			if (property == null)
				return null;

			return GetPropertyValue(property);
		}

		/// <summary>
		/// 尝试获取对象的序列化属性值，区分"未找到"和"值为 null"。
		/// </summary>
		/// <param name="target">目标对象</param>
		/// <param name="propertyPath">属性路径</param>
		/// <param name="value">属性值</param>
		/// <returns>是否找到属性</returns>
		public static bool TryGetProperty(Object target, string propertyPath, out object value)
		{
			if (target == null || string.IsNullOrEmpty(propertyPath))
			{
				value = null;
				return false;
			}

			try
			{
				using var serializedObject = new SerializedObject(target);
				var property = FindPropertyAuto(serializedObject, propertyPath);
				if (property == null)
				{
					value = null;
					return false;
				}

				// ObjectReference: null 是合法值，始终返回 true
				if (property.propertyType == SerializedPropertyType.ObjectReference)
				{
					value = property.objectReferenceValue;
					return true;
				}

				// Generic（List<T> 等）: SerializedProperty.boxedValue 无法可靠返回托管对象，
				// 返回 false 以回退到反射
				if (property.propertyType == SerializedPropertyType.Generic)
				{
					value = null;
					return false;
				}

				value = GetPropertyValue(property);
				return true;
			}
			catch
			{
				value = null;
				return false;
			}
		}

		/// <summary>
		/// 检查属性是否存在。
		/// </summary>
		public static bool HasProperty(Object target, string propertyPath)
		{
			if (target == null || string.IsNullOrEmpty(propertyPath))
				return false;

			using var serializedObject = new SerializedObject(target);
			return FindPropertyAuto(serializedObject, propertyPath) != null;
		}

		/// <summary>
		/// 获取属性类型名称。
		/// </summary>
		public static string GetPropertyType(Object target, string propertyPath)
		{
			if (target == null || string.IsNullOrEmpty(propertyPath))
				return null;

			using var serializedObject = new SerializedObject(target);
			var property = FindPropertyAuto(serializedObject, propertyPath);

			if (property == null)
				return null;

			return property.propertyType.ToString();
		}

		/// <summary>
		/// 尝试设置数组/列表元素（通过 SerializedObject，支持 Undo 和持久化）。
		/// </summary>
		/// <param name="target">目标 Unity 对象</param>
		/// <param name="fieldPath">数组/列表字段名</param>
		/// <param name="index">元素索引</param>
		/// <param name="value">值</param>
		/// <returns>是否成功</returns>
		public static bool TrySetArrayElement(Object target, string fieldPath, int index, object value)
		{
			if (target == null || string.IsNullOrEmpty(fieldPath))
				return false;

			try
			{
				var elementPath = $"{fieldPath}.Array.data[{index}]";
				using var serializedObject = new SerializedObject(target);
				var property = FindPropertyAuto(serializedObject, elementPath);

				if (property == null)
					return false;

				var partOfPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(target);
				var resolvedPath = property.propertyPath;
				var wasOverride = partOfPrefabInstance && property.prefabOverride;

				if (!SetPropertyValue(property, value, out _))
					return false;

				Undo.RecordObject(target, $"Set {elementPath}");
				var applied = serializedObject.ApplyModifiedProperties();
				if (applied && partOfPrefabInstance)
					ReportPrefabOverrideChange(target, resolvedPath, wasOverride);
				return true;
			}
			catch
			{
				return false;
			}
		}

		/// <summary>
		/// 写入 prefab 实例属性后报告 override 状态（created / updated）。
		/// 仅在值确有变化（ApplyModifiedProperties 返回 true）且目标属于 prefab 实例时调用；
		/// 值未偏离源时不输出。注意 SerializedObject 的 Apply 不会移除已有 override
		/// （即使写回与源一致的值），还原需走 PrefabUtility.Revert*。报告属非关键路径，
		/// 失败不影响写入结果。
		/// </summary>
		private static void ReportPrefabOverrideChange(Object target, string propertyPath, bool wasOverride)
		{
			try
			{
				bool isOverride;
				using (var serializedObject = new SerializedObject(target))
				{
					var property = serializedObject.FindProperty(propertyPath);
					isOverride = property != null && property.propertyPath == propertyPath && property.prefabOverride;
				}

				if (!isOverride)
					return;

				var assetPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(target);
				var verb = wasOverride ? "updated" : "created";
				Debug.Log($"[PropUtils] prefab override {verb}: '{propertyPath}' on '{target.name}' ({target.GetType().Name}), source prefab: {assetPath}");
			}
			catch (System.Exception)
			{
				// 报告失败绝不影响写入
			}
		}

		/// <summary>
		/// 写侧数值化（2026-10-29 D5 修复）：装箱枚举直接拆底层原始值，不走 Convert——
		/// Mono 对装箱枚举的 IConvertible 转发不可靠（Convert.ToInt32 抛 InvalidCastException），
		/// 而 agent 的首选写法就是传枚举值（PropUtils.SetProperty(obj, "type", LightType.Spot)）。
		/// Integer/LayerMask 兜底同用：这两个分支收到枚举值时同理。
		/// </summary>
		private static int ToInt32Value(object value)
		{
			if (!(value is System.Enum)) return System.Convert.ToInt32(value);
			var underlying = System.Enum.GetUnderlyingType(value.GetType());
			// 直接拆箱到底层类型再转 int——完全绕开 IConvertible
			if (underlying == typeof(int)) return (int)(object)value;
			if (underlying == typeof(uint)) return unchecked((int)(uint)(object)value);
			if (underlying == typeof(byte)) return (byte)(object)value;
			if (underlying == typeof(sbyte)) return (sbyte)(object)value;
			if (underlying == typeof(short)) return (short)(object)value;
			if (underlying == typeof(ushort)) return (ushort)(object)value;
			if (underlying == typeof(long)) return (int)(long)(object)value;
			return (int)(ulong)(object)value; // ulong
		}

		private static bool SetPropertyValue(SerializedProperty property, object value, out string error)
		{
			error = null;
			if (value == null)
			{
				if (property.propertyType == SerializedPropertyType.ObjectReference)
				{
					property.objectReferenceValue = null;
					return true;
				}
				if (property.propertyType == SerializedPropertyType.ManagedReference)
				{
					property.managedReferenceValue = null;
					return true;
				}
				if (property.propertyType == SerializedPropertyType.Generic && !property.isArray)
				{
					// 内联 [SerializeField] class：Unity 序列化系统不支持 null（域重载后会被重新实例化），
					// 必须明确拒绝并给出可行替代，绝不静默失败（agent 反馈的真实踩坑）。
					if (property.propertyPath.Contains(".Array.data["))
					{
						// 数组元素位（NU-19，run3g S4：new ViewPreset[3] 全 null 写入被拒）。
						// 元素位的可行解与整字段不同：逐元素 new，或经 Array.size 增长让 Unity
						// 原生物化默认实例——DebugUtils（不持久）/[SerializeReference]（改不了
						// 声明）在这里都是死路，指引必须指向真正可走的路
						error = $"cannot set '{property.propertyPath}' to null: inline-class array elements " +
						        "cannot hold null (Unity re-materializes them as defaults on save/reload). " +
						        "Construct each element (e.g. new ViewPreset()) before writing the array, or grow " +
						        "it with PropUtils.SetProperty(obj, \"fieldName.Array.size\", n) — appended " +
						        "elements become Unity-default instances (same as the Inspector's +).";
					}
					else
					{
						error = $"cannot set '{property.propertyPath}' to null: it is an inline [SerializeField] class, " +
						        "and Unity does not serialize null for inline managed objects (it would be re-instantiated on reload). " +
						        "Use DebugUtils.SetFieldValue for a runtime-only change (not persisted), " +
						        "or declare the field with [SerializeReference] to allow null.";
					}
					return false;
				}
				error = $"cannot set null for property type {property.propertyType}";
				return false;
			}

			switch (property.propertyType)
			{
				case SerializedPropertyType.Integer:
					property.intValue = ToInt32Value(value);
					return true;

				case SerializedPropertyType.Boolean:
					property.boolValue = System.Convert.ToBoolean(value);
					return true;

				case SerializedPropertyType.Float:
					property.floatValue = System.Convert.ToSingle(value);
					return true;

				case SerializedPropertyType.String:
					property.stringValue = value.ToString();
					return true;

				case SerializedPropertyType.Color:
					if (value is Color color)
					{
						property.colorValue = color;
						return true;
					}
					if (value is string colorStr && ColorUtility.TryParseHtmlString(colorStr, out var parsedColor))
					{
						property.colorValue = parsedColor;
						return true;
					}
					break;

				case SerializedPropertyType.ObjectReference:
				{
					// 槽类型兼容校验（2026-11-18 DEF-3，run3h S4）：错误类型的引用写入
					// 曾静默置 null 零报错（Unity 拒收不兼容引用但不抛）。两道防线：
					// ①值不是 UnityEngine.Object → 原有检查；
					// ②值是 Object 但与槽声明类型不兼容（Material 写进 Mesh 槽形态）→
					//   经 targetObject 字段反射拿槽声明类型校验（拿不到字段时跳过——
					//   内置 m_ 别名/托管引用等边缘不误伤，宁可漏检不可误报）
					if (value != null && value is Object refToAssign)
					{
						if (TryResolveFieldOwner(property, out _, out var slotField) &&
						    slotField != null && !slotField.FieldType.IsInstanceOfType(refToAssign))
						{
							error = $"cannot assign {refToAssign.GetType().Name} to reference property '{property.propertyPath}' (slot type: {slotField.FieldType.Name}) — Unity would silently store null";
							return false;
						}
					}
					property.objectReferenceValue = value as Object;
					if (property.objectReferenceValue == null && value != null)
					{
						error = $"cannot assign {value.GetType().Name} to ObjectReference property '{property.propertyPath}'";
						return false;
					}
					return true;
				}

				case SerializedPropertyType.LayerMask:
					property.intValue = ToInt32Value(value);
					return true;

				case SerializedPropertyType.Enum:
					// 2026-10-12 修复（评测 P1 静默失效）：一律写 intValue（枚举原始值）。
					// 此前装箱枚举/int 走 enumValueIndex（enumNames 的"序号"）——含别名成员的枚举
					// （LightType：Rectangle=3 与 [Obsolete]Area=3 同值）序号表非恒等，写错成员
					// 还 return true，直赋 LightType.Spot 静默失效（回读恒 0）。
					// intValue 是原始值通道——与 SerializedObject.FindProperty(...).intValue = N
					// 的评测验证过的 workaround 同语义。
					if (value is int rawInt)
					{
						property.intValue = rawInt;
						return true;
					}
					if (value is string enumName)
					{
						// 名字写入仍按序号表匹配（名字本来就是给人读的序号键）
						var index = System.Array.IndexOf(property.enumNames, enumName);
						if (index >= 0)
						{
							property.enumValueIndex = index;
							return true;
						}
						error = $"enum value '{enumName}' not found. Available: {string.Join(", ", property.enumNames)}";
						return false;
					}
					// 装箱枚举（LightType.Spot 等）：取其原始底层值（ToInt32Value 绕开
					// Mono 对装箱枚举不可靠的 IConvertible 转发，2026-10-29 D5）
					property.intValue = ToInt32Value(value);
					return true;

				case SerializedPropertyType.Vector2:
					if (value is Vector2 v2)
					{
						property.vector2Value = v2;
						return true;
					}
					break;

				case SerializedPropertyType.Vector3:
					if (value is Vector3 v3)
					{
						property.vector3Value = v3;
						return true;
					}
					break;

				case SerializedPropertyType.Vector4:
					if (value is Vector4 v4)
					{
						property.vector4Value = v4;
						return true;
					}
					break;

				case SerializedPropertyType.Rect:
					if (value is Rect rect)
					{
						property.rectValue = rect;
						return true;
					}
					break;

				case SerializedPropertyType.AnimationCurve:
					if (value is AnimationCurve curve)
					{
						property.animationCurveValue = curve;
						return true;
					}
					break;

				case SerializedPropertyType.Bounds:
					if (value is Bounds bounds)
					{
						property.boundsValue = bounds;
						return true;
					}
					break;

				case SerializedPropertyType.Quaternion:
					if (value is Quaternion quat)
					{
						property.quaternionValue = quat;
						return true;
					}
					break;

				case SerializedPropertyType.Vector2Int:
					if (value is Vector2Int v2Int)
					{
						property.vector2IntValue = v2Int;
						return true;
					}
					break;

				case SerializedPropertyType.Vector3Int:
					if (value is Vector3Int v3Int)
					{
						property.vector3IntValue = v3Int;
						return true;
					}
					break;

				case SerializedPropertyType.BoundsInt:
					if (value is BoundsInt boundsInt)
					{
						property.boundsIntValue = boundsInt;
						return true;
					}
					break;

				case SerializedPropertyType.ArraySize:
					// 数组长度写入（NU-19，run3g S4 的 "views.Array.size" 曾被整体拒绝）：
					// intValue 即长度——增长时 Unity 原生为内联类元素物化默认实例（Inspector
					// "+" 同源），也是"先增长后逐元素填充"模式在 SerializedObject 单管道内
					// 的正路（反射写字段 + SerializedObject 写元素混管道曾致 run3g 元素丢失）
					property.intValue = ToInt32Value(value);
					return true;

				case SerializedPropertyType.Generic:
				case SerializedPropertyType.ManagedReference:
					// 数组/List 类型：boxedValue 不支持，需逐元素赋值
					if (property.isArray && value is System.Collections.IList list)
					{
						return SetArrayValue(property, list, out error);
					}
#if UNITY_2022_1_OR_NEWER
					try
					{
						property.boxedValue = value;
						return true;
					}
					catch (System.Exception)
					{
						// boxedValue 的 setter 只支持内置 struct（Vector3/Rect 等）；对自定义
						// 可序列化 struct（如 RectOffset）抛 "could not be serialized"，走反射兜底
						return TrySetBoxedValueViaReflection(property, value, out error);
					}
#else
					return TrySetBoxedValueViaReflection(property, value, out error);
#endif

				case SerializedPropertyType.Gradient:
				case SerializedPropertyType.ExposedReference:
				case SerializedPropertyType.FixedBufferSize:
				case SerializedPropertyType.Character:
				case SerializedPropertyType.Hash128:
				default:
					error = $"SetProperty does not support property type: {property.propertyType} ('{property.propertyPath}')";
					return false;
			}

			error = $"type mismatch for '{property.propertyPath}': expected {property.propertyType}, got {value.GetType().Name}";
			return false;
		}

		/// <summary>
		/// 逐元素赋值数组/List 到 SerializedProperty（替代 boxedValue 不支持的场景）
		/// </summary>
		private static bool SetArrayValue(SerializedProperty property, System.Collections.IList list, out string error)
		{
			error = null;
			property.ClearArray();
			for (int i = 0; i < list.Count; i++)
			{
				property.arraySize++;
				var element = property.GetArrayElementAtIndex(i);
				if (!SetPropertyValue(element, list[i], out error))
				{
					error = $"SetArrayValue failed at index {i} for '{property.propertyPath}': {error}";
					return false;
				}
			}
			return true;
		}

		/// <summary>
		/// 枚举 SerializedProperty → 装箱枚举本体（D17，2026-10-14）。
		/// Unity 2022.3 实测 boxedValue 对 Enum 属性返回底层 System.Int32 而非装箱枚举，
		/// 直接透传会让脚本里 light.type.ToString() 得 "0"。优先接受恰好是枚举的 boxedValue
		/// （版本行为改善时零成本受益）；否则经 targetObject 字段反射拿真实枚举类型，
		/// Enum.ToObject(intValue) 还原——intValue 是原始值通道，含别名成员的枚举也正确。
		/// 反射不可得（嵌套路径/数组元素/原生属性）时退回 int（与旧口径一致，可比较不可 ToString 出名）。
		/// </summary>
		private static object ReadEnumAsBoxedEnum(SerializedProperty property)
		{
#if UNITY_2022_1_OR_NEWER
			var boxed = property.boxedValue;
			if (boxed != null && boxed.GetType().IsEnum)
				return boxed;
#endif
			var raw = property.intValue;
			try
			{
				var path = property.propertyPath;
				// 只处理单段字段路径（m_X）；嵌套（.）与数组（[）路径拿不到宿主字段，退回 int
				if (path.IndexOf('.') < 0 && path.IndexOf('[') < 0)
				{
					var target = property.serializedObject.targetObject;
					var targetType = target?.GetType();
					if (targetType != null)
					{
						const System.Reflection.BindingFlags flags =
							System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
							System.Reflection.BindingFlags.Instance;
						// 托管字段（MonoBehaviour 的 [SerializeField] private enum 字段）
						var field = targetType.GetField(path, flags);
						if (field != null && field.FieldType.IsEnum)
							return System.Enum.ToObject(field.FieldType, raw);
						// 原生组件包装类（Light 等）没有 m_Type 托管字段，但有公共枚举属性 type——
						// 剥 m_ 前缀后忽略大小写找属性（m_Type → type）
						var propName = path.StartsWith("m_") ? path.Substring(2) : path;
						var prop = targetType.GetProperty(propName,
							flags | System.Reflection.BindingFlags.IgnoreCase);
						if (prop != null && prop.PropertyType.IsEnum)
							return System.Enum.ToObject(prop.PropertyType, raw);
					}
				}
			}
			catch
			{
				// 反射失败退回 int
			}
			return raw;
		}

		private static object GetPropertyValue(SerializedProperty property)
		{
			// 数组/List 字段：boxedValue 会抛 "is an array so it cannot be read"，
			// 逐元素枚举返回 List<object>（agent 反馈：返回 null 会被误读为"字段为空"）
			if (property.isArray && property.propertyType == SerializedPropertyType.Generic)
			{
				var count = property.arraySize;
				var elements = new System.Collections.Generic.List<object>(count);
				for (int i = 0; i < count; i++)
					elements.Add(GetPropertyValue(property.GetArrayElementAtIndex(i)));
				return elements;
			}

			return property.propertyType switch
			{
				SerializedPropertyType.Integer => property.intValue,
				SerializedPropertyType.Boolean => property.boolValue,
				SerializedPropertyType.Float => property.floatValue,
				SerializedPropertyType.String => property.stringValue,
				SerializedPropertyType.Color => property.colorValue,
				SerializedPropertyType.ObjectReference => property.objectReferenceValue,
				SerializedPropertyType.LayerMask => property.intValue,
				// 2026-10-12 修复（评测 P1）：返回装箱枚举本体（Light 实例等）而非 enumValueIndex
				// 序号——序号与原始值在含别名成员的枚举上不等价，回读序号让
				// `light.type == LightType.Spot` 恒 false（直赋失效的双重帮凶）
				// 2026-10-14（D17）：2022.3 实测 Enum 属性的 boxedValue 返回底层 System.Int32
				// 而非装箱枚举——脚本里 light.type.ToString() 得 "0"、按枚举名校验全部误判。
				// 经字段反射还原枚举类型（Enum.ToObject），反射不可得时退回 int。
				SerializedPropertyType.Enum => ReadEnumAsBoxedEnum(property),
				SerializedPropertyType.Vector2 => property.vector2Value,
				SerializedPropertyType.Vector3 => property.vector3Value,
				SerializedPropertyType.Vector4 => property.vector4Value,
				SerializedPropertyType.Rect => property.rectValue,
				SerializedPropertyType.AnimationCurve => property.animationCurveValue,
				SerializedPropertyType.Bounds => property.boundsValue,
				SerializedPropertyType.Quaternion => property.quaternionValue,
				SerializedPropertyType.Vector2Int => property.vector2IntValue,
				SerializedPropertyType.Vector3Int => property.vector3IntValue,
				SerializedPropertyType.BoundsInt => property.boundsIntValue,
				_ =>
#if UNITY_2022_1_OR_NEWER
					property.boxedValue
#else
					GetBoxedValueFallback(property)
#endif
			};
		}
	

#if !UNITY_2022_1_OR_NEWER
		/// <summary>
		/// Unity 2021 下替代 boxedValue 的反射读取。
		/// </summary>
		private static object GetBoxedValueFallback(SerializedProperty property)
		{
			if (TryResolveFieldOwner(property, out var owner, out var field))
				return field?.GetValue(owner);
			return null;
		}
#endif

		/// <summary>
		/// 反射写入 propertyPath 指向的字段。
		/// SerializedProperty.boxedValue 的 setter 只支持内置 struct 类型，对自定义
		/// 可序列化 struct（RectOffset 等）会抛 "could not be serialized"——此处兜底。
		/// </summary>
		private static bool TrySetBoxedValueViaReflection(SerializedProperty property, object value, out string error)
		{
			error = null;
			if (!TryResolveFieldOwner(property, out var owner, out var field))
			{
				error = $"cannot resolve backing field for '{property.propertyPath}'";
				return false;
			}

			if (value == null ? field.FieldType.IsValueType : !field.FieldType.IsInstanceOfType(value))
			{
				error = $"type mismatch for '{property.propertyPath}': expected {field.FieldType.Name}, got {value?.GetType().Name ?? "null"}";
				return false;
			}

			try
			{
				field.SetValue(owner, value);
			}
			catch (System.Exception ex)
			{
				error = ex.Message;
				return false;
			}

			// 让 SerializedObject 与反射写入后的对象同步，随后 ApplyModifiedProperties 无差异可应用；
			// SetDirty 确保场景/预制体保存时落盘
			property.serializedObject.Update();
			EditorUtility.SetDirty(property.serializedObject.targetObject);
			return true;
		}

		private static readonly System.Reflection.BindingFlags FieldFlags =
			System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

		/// <summary>
		/// 解析 propertyPath，找到持有该字段的父对象和 FieldInfo。
		/// 支持嵌套路径（如 "config.difficulty"）和数组路径（如 "items.Array.data[0]"）。
		/// </summary>
		private static bool TryResolveFieldOwner(SerializedProperty property, out object owner, out System.Reflection.FieldInfo field)
		{
			owner = null;
			field = null;

			var target = property.serializedObject.targetObject;
			var segments = property.propertyPath.Split('.');
			object current = target;

			for (int i = 0; i < segments.Length; i++)
			{
				var segment = segments[i];

				// 处理数组元素路径：Array.data[index]
				if (segment == "Array" && i + 2 < segments.Length && segments[i + 1] == "data")
				{
					var match = System.Text.RegularExpressions.Regex.Match(segments[i + 2], @"\[(\d+)\]");
					if (!match.Success) return false;

					var index = int.Parse(match.Groups[1].Value);
					if (current is System.Collections.IList list && index < list.Count)
					{
						current = list[index];
						i += 2;
						continue;
					}
					return false;
				}

				if (i == segments.Length - 1)
				{
					// 最后一段 — 目标字段
					field = current?.GetType().GetField(segment, FieldFlags);
					owner = current;
					return field != null;
				}

				// 中间段 — 导航到嵌套对象
				var f = current?.GetType().GetField(segment, FieldFlags);
				current = f?.GetValue(current);
				if (current == null) return false;
			}

			return false;
		}
	}
}
#endif