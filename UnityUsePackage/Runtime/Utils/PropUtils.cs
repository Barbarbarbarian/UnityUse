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

		// ── 名字猜测命中的权威存储校验 ──
		// FindPropertyAuto 的第三级按 "m_" + 首字母大写猜字段（color → m_Color），只看字段名是否存在。
		// 对内置组件的原生属性这成立（Rigidbody.mass ↔ m_Mass：原生侧从序列化数据同步属性），但同名
		// 公共属性完全可以另有存储或派生逻辑——猜错时写入落到无人读取的字段上，读回的也是同一个错
		// 字段，脚本既不报错也无法靠读回发现。实测两处：
		//   · TMP_Text.color 重写后读写 m_fontColor 并置脏，名字猜测却命中基类 Graphic.m_Color；
		//   · RectTransform.localPosition 的 x/y 由 m_AnchoredPosition 派生，写 m_LocalPosition 只剩 z。
		// 裁决只降级不升级——"非权威"才是可证明的结论（RectTransform 锚点在原点时写什么 x/y 都与
		// getter 一致，单次一致证明不了权威），所以缓存里只有非权威，其余每次都校验：
		//   静态：属性与 m_ 字段都是托管成员、却声明在不同类型上——访问器被更派生的类型重新声明，以它为准；
		//   动态：读时序列化值与 getter 不一致，或写后 getter 回读不等于请求值。
		// 动态校验只对值类型槽做：引用类型的 getter 可能有副作用（MeshFilter.mesh 在编辑模式下会
		// 实例化并泄漏网格，Unity 自己会报错），字符串/数组/内联类维持原行为。
		// 读写两侧共用同一裁决，否则 a.b += v 这类"读再写"会读写异源。只有"猜"来的命中受管：
		// 直接写字段名（m_Color）、或属性名恰好就是字段名的访问一律不变。
		private static readonly HashSet<(System.Type, string)> NonAuthoritativeStores = new HashSet<(System.Type, string)>();
		private static readonly HashSet<(System.Type, string)> StaticRuleChecked = new HashSet<(System.Type, string)>();
		private static readonly object StoreVerdictLock = new object();

		private static readonly HashSet<SerializedPropertyType> ValueSlotTypes = new HashSet<SerializedPropertyType>
		{
			SerializedPropertyType.Integer,
			SerializedPropertyType.Boolean,
			SerializedPropertyType.Float,
			SerializedPropertyType.Color,
			SerializedPropertyType.LayerMask,
			SerializedPropertyType.Enum,
			SerializedPropertyType.Vector2,
			SerializedPropertyType.Vector3,
			SerializedPropertyType.Vector4,
			SerializedPropertyType.Rect,
			SerializedPropertyType.Bounds,
			SerializedPropertyType.Quaternion,
			SerializedPropertyType.Vector2Int,
			SerializedPropertyType.Vector3Int,
			SerializedPropertyType.BoundsInt,
		};

		/// <summary>命中是否来自"按属性名猜 m_ 字段"（成员名本身不是那个字段名）。</summary>
		private static bool IsNameGuess(string memberName, string resolvedPath)
		{
			if (memberName.Length == 0 || memberName == resolvedPath) return false;
			if (memberName.StartsWith("m_", System.StringComparison.Ordinal)) return false;
			return resolvedPath == "m_" + char.ToUpperInvariant(memberName[0]) + memberName.Substring(1);
		}

		/// <summary>
		/// 名字猜测命中、且目标类型上有同名公共属性时返回它；writing 决定要求 setter 还是 getter。
		/// 索引器不参与（无参属性才可能对应序列化字段）。
		/// </summary>
		private static System.Reflection.PropertyInfo FindGuessedProperty(Object target, string memberName, string resolvedPath, bool writing)
		{
			if (!IsNameGuess(memberName, resolvedPath)) return null;

			const System.Reflection.BindingFlags flags =
				System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
			System.Reflection.PropertyInfo property;
			try
			{
				property = target.GetType().GetProperty(memberName, flags);
			}
			catch (System.Reflection.AmbiguousMatchException)
			{
				// new 隐藏 / 显式接口实现：取派生度最高的声明（GetProperties 按派生→基类返回）
				property = null;
				foreach (var candidate in target.GetType().GetProperties(flags))
				{
					if (candidate.Name != memberName) continue;
					property = candidate;
					break;
				}
			}
			if (property == null || property.GetIndexParameters().Length > 0) return null;
			if (writing ? property.GetSetMethod() == null : property.GetGetMethod() == null) return null;
			return property;
		}

		/// <summary>
		/// 这次名字猜测命中是否必须改走运行时属性（已判定非权威，或值类型槽读出来与 getter 对不上）。
		/// 新判定的非权威结论会记入缓存。
		/// </summary>
		private static bool UsesRuntimeProperty(Object target, System.Reflection.PropertyInfo property, SerializedProperty slot)
		{
			var type = target.GetType();
			var key = (type, property.Name);
			bool staticChecked;
			lock (StoreVerdictLock)
			{
				if (NonAuthoritativeStores.Contains(key)) return true;
				staticChecked = StaticRuleChecked.Contains(key);
				StaticRuleChecked.Add(key);
			}

			if (!staticChecked && DeclaredAwayFromField(type, property, slot.propertyPath))
			{
				MarkNonAuthoritative(type, property.Name);
				return true;
			}

			// 动态：值类型槽才拿 getter 比对（引用类型 getter 可能有副作用，见上）
			if (!IsValueSlot(property, slot)) return false;
			if (!TryReadRuntimeValue(target, property, out var runtimeValue)) return false;
			if (StoreValuesEqual(GetPropertyValue(slot), runtimeValue)) return false;
			MarkNonAuthoritative(type, property.Name);
			return true;
		}

		private static bool IsValueSlot(System.Reflection.PropertyInfo property, SerializedProperty slot) =>
			ValueSlotTypes.Contains(slot.propertyType) && property.PropertyType.IsValueType;

		/// <summary>
		/// 静态裁决（不发任何读写）：属性与 m_ 字段都是托管成员、却声明在不同类型上——
		/// 访问器被更派生的类型重新声明（TMP_Text.color 之于 Graphic.m_Color），以访问器为准。
		/// 原生序列化字段（Transform/Camera 等）托管侧不可见，这里判不了，交给动态校验。
		/// </summary>
		private static bool DeclaredAwayFromField(System.Type type, System.Reflection.PropertyInfo property, string fieldName)
		{
			var field = FindManagedField(type, fieldName);
			return field != null && field.DeclaringType != property.DeclaringType;
		}

		private static System.Reflection.FieldInfo FindManagedField(System.Type type, string name)
		{
			const System.Reflection.BindingFlags flags =
				System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
			for (var t = type; t != null && t != typeof(object); t = t.BaseType)
			{
				var field = t.GetField(name, flags);
				if (field != null) return field;
			}
			return null;
		}

		private static void MarkNonAuthoritative(System.Type type, string memberName)
		{
			lock (StoreVerdictLock)
			{
				NonAuthoritativeStores.Add((type, memberName));
			}
		}

		/// <summary>
		/// 存储比对（读时序列化值 vs getter、写后请求值 vs getter 回读）。先做表示归一：LayerMask 属性的
		/// 序列化槽读回来是 int（GraphicRaycaster.blockingMask 实测）——同一个值的两种写法不算"字段不是
		/// 它的存储"，否则读返回类型会无故从 int 变成 LayerMask。
		/// </summary>
		private static bool StoreValuesEqual(object serializedOrRequested, object runtimeValue)
		{
			if (serializedOrRequested is LayerMask requestedMask) serializedOrRequested = requestedMask.value;
			if (runtimeValue is LayerMask runtimeMask) runtimeValue = runtimeMask.value;
			return ValuesEquivalent(serializedOrRequested, runtimeValue);
		}

		/// <summary>读属性 getter。抛异常 = 判不了（保持序列化通道的既有行为），返回 false。</summary>
		private static bool TryReadRuntimeValue(Object target, System.Reflection.PropertyInfo property, out object value)
		{
			value = null;
			try
			{
				value = property.GetValue(target, null);
				return true;
			}
			catch (System.Exception)
			{
				return false;
			}
		}

		/// <summary>
		/// 走属性自己的 setter——序列化字段不是它的存储时的唯一正确写法。与反射兜底同等的守卫与
		/// 值转换，并补上反射路径没有的 Undo 记录与标脏（SerializedObject 优先的设计就是为了这两件事）。
		/// 值转换失败返回 false（调用方照常落到反射兜底，由它给出"值类型不兼容"的完整诊断）；
		/// setter 本身抛异常则上抛带真实异常消息的错误——不返回 false，否则调用方会把同一个 setter
		/// 再调一次。
		/// </summary>
		private static bool SetThroughPropertySetter(Object target, System.Reflection.PropertyInfo property, string memberName, object value, out string error)
		{
			error = null;
			UnityUse.ScriptExecutor.RuntimeTypeGuard.ThrowIfMemberWriteBlocked(target.GetType(), memberName);
			if (value is System.Delegate)
			{
				throw new UnityUse.ScriptExecutor.ScriptRuntimeException(
					UnityUse.ScriptExecutor.RuntimeTypeGuard.DelegateValueBlockedMessage("Storing into an object member",
						"Event subscriptions would defer unchecked code past the script. Keep the value in a " +
						"script variable if you only need to inspect it (f.Method)."));
			}

			object converted;
			try
			{
				converted = UnityUse.ScriptExecutor.ReflectionHelper.ConvertValue(value, property.PropertyType);
			}
			catch (System.Exception)
			{
				error = $"value type incompatible with property '{memberName}' ({value?.GetType().Name ?? "null"} → {property.PropertyType.Name})";
				return false;
			}

			// 一次赋值一条 Undo：调用方可能先做过试写（写后回读判负的那次），合并进同一组
			Undo.IncrementCurrentGroup();
			var undoGroup = Undo.GetCurrentGroup();
			try
			{
				Undo.RecordObject(target, $"Set {memberName}");
				property.GetSetMethod()!.Invoke(target, new[] { converted });
				// 真实 setter 不经 SerializedObject 的自动标脏：不标的话 AssetDatabase.SaveAssets 会跳过
				EditorUtility.SetDirty(target);
				NotePlaySceneWriteIfNeeded(target);
			}
			catch (System.Exception ex)
			{
				var inner = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null
					? tie.InnerException
					: ex;
				throw new UnityUse.ScriptExecutor.ScriptRuntimeException(
					$"Failed to set '{memberName}' on {target.GetType().Name}: the property's setter threw " +
					$"{inner.GetType().Name}: {inner.Message}. (The serialized field is not this property's storage, " +
					"so the property's own setter was called.)");
			}
			finally
			{
				Undo.CollapseUndoOperations(undoGroup);
			}
			return true;
		}

		/// <summary>
		/// 写后回读判负时，把试写进序列化字段的值还原——探针不留痕（否则基类上那个无人读取的字段
		/// 会留着一次过期写入，prefab 实例上还会多出一条 override）。还原失败不改变结论：真实 setter
		/// 照常写入，最坏是那个字段留着与请求值相同的旧状态。
		/// </summary>
		private static void RevertSerializedWrite(Object target, string propertyPath, object original, bool wasOverride)
		{
			try
			{
				using var serializedObject = new SerializedObject(target);
				var property = serializedObject.FindProperty(propertyPath);
				if (property == null || property.propertyPath != propertyPath) return;

				if (PrefabUtility.IsPartOfPrefabInstance(target) && property.prefabOverride && !wasOverride)
				{
					// 试写新建了一条 prefab override：还原到源值并移除这条 override（Apply 不会自动移除）
					PrefabUtility.RevertPropertyOverride(property, InteractionMode.AutomatedAction);
					return;
				}

				if (!SetPropertyValue(property, original, out _, out _)) return;
				serializedObject.ApplyModifiedPropertiesWithoutUndo();
			}
			catch (System.Exception)
			{
				// 见方法注释：还原是尽力而为
			}
		}

		/// <summary>测试用：清空权威存储裁决缓存（各用例从"未判定"起步）。</summary>
		internal static void ClearStoreVerdictsForTest()
		{
			lock (StoreVerdictLock)
			{
				NonAuthoritativeStores.Clear();
				StaticRuleChecked.Clear();
			}
		}

		/// <summary>测试用：某 (类型, 成员) 是否已判定为"序列化字段不是它的权威存储"。</summary>
		internal static bool IsNonAuthoritativeForTest(System.Type type, string memberName)
		{
			lock (StoreVerdictLock)
			{
				return NonAuthoritativeStores.Contains((type, memberName));
			}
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

		/// <summary>SetProperties 逐字段回读（NU-154）：Apply 后新 SerializedObject 读回的实际值。</summary>
		public class SetPropertiesFieldEcho
		{
			/// <summary>解析后的 canonical propertyPath（数组元素路径含 .Array.data[i]）</summary>
			public string path;
			/// <summary>回读值与请求值等价（宽松数值/字符串双向等价，见 ValuesEquivalent）。
			/// false = 写入通过但落了别的值（静默偏移家族的同一响应暴露面）。</summary>
			public bool valueSet;
			/// <summary>调用方传入的原始值</summary>
			public object requested;
			/// <summary>Apply 后的回读值</summary>
			public object readBack;
			/// <summary>写入成功但需要调用方知道的语义警告（enum 双解释等）；null = 无</summary>
			public string warning;
		}

		/// <summary>SetProperties 的返回（NU-154，1.1.0 起）：echo 结果 + 兼容字段。</summary>
		public class SetPropertiesResult
		{
			/// <summary>写入的字段数（旧返回值的确认面，保留为字段）</summary>
			public int count;
			/// <summary>逐字段回读；valueSet=false 的字段即本轮要修的对象</summary>
			public List<SetPropertiesFieldEcho> fields = new List<SetPropertiesFieldEcho>();
		}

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
		/// NU-154（run3n 复盘：静默跳过字段要到外部验收轮才暴露，rework 大头）：
		/// 返回 SetPropertiesResult——Apply + Save 后用新 SerializedObject 逐字段回读，
		/// valueSet 标记落值与请求是否等价，把 detect-verify-repair 从"外部验收往返"
		/// 压缩到"同一响应零延迟"。UCMD 两种调用形态都通（binder 已支持 ParamArray
		/// 打包，2026-11-20 活体实测）：变长平铺与预构建 object[]。
		/// </summary>
		/// <param name="target">目标对象（Component 或 ScriptableObject）</param>
		/// <param name="pathValuePairs">path/value 成对参数：("m_Enabled", true, "m_Intensity", 2.5)</param>
		public static SetPropertiesResult SetProperties(Object target, params object[] pathValuePairs)
		{
			if (pathValuePairs == null || pathValuePairs.Length == 0)
				throw new System.InvalidOperationException("[PropUtils] SetProperties: no path/value pairs given — pass (\"fieldName\", value) pairs");
			if (pathValuePairs.Length % 2 != 0)
				throw new System.InvalidOperationException(
					$"[PropUtils] SetProperties: expected path/value pairs, got {pathValuePairs.Length} arguments (odd count — the last path \"{pathValuePairs[pathValuePairs.Length - 1]}\") has no value)");

			using var serializedObject = new SerializedObject(target);
			var partOfPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(target);

			// 阶段一：全量解析（失败在写入之前——原子性的前半）。名字猜测命中的项同时裁决
			// 权威存储：已判定非权威、或值类型槽读出来与 getter 对不上的，改走属性自己的 setter
			//（prop = null）；其余未判定的值类型槽记下原值，写后回读校验
			var pairs = new BulkPair[pathValuePairs.Length / 2];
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
				var pair = new BulkPair
				{
					path = path,
					prop = property,
					resolvedPath = property.propertyPath,
					wasOverride = partOfPrefabInstance && property.prefabOverride,
				};
				var guessed = FindGuessedProperty(target, path, property.propertyPath, writing: true);
				if (guessed != null && UsesRuntimeProperty(target, guessed, property))
				{
					pair.runtimeProperty = guessed;
					pair.prop = null;
				}
				else if (guessed != null && IsValueSlot(guessed, property))
				{
					pair.runtimeProperty = guessed;
					pair.original = GetPropertyValue(property);
				}
				pairs[i] = pair;
			}

			// 走属性 setter 的项与写后回读可能触发的还原各记一次 Undo：整批合并成一条
			var undoGroup = -1;
			if (System.Array.Exists(pairs, p => p.runtimeProperty != null))
			{
				Undo.IncrementCurrentGroup();
				undoGroup = Undo.GetCurrentGroup();
			}
			var warnings = new string[pairs.Length];
			try
			{
				// 阶段二：按参数顺序写入。相邻的序列化项成一批（单 Record、单 Apply——任一对失败则抛、
				// 不 Apply，该批整体不落地）；走属性 setter 的项在它所处的位置执行，不越过参数顺序
				//（否则会覆盖排在它后面的显式字段写入）。setter 无法在写入前校验：它失败时它前面的
				// 批与 setter 已经落地，错误消息里如实说明
				for (int i = 0; i < pairs.Length;)
				{
					if (pairs[i].prop == null)
					{
						InvokePairSetter(i);
						i++;
						continue;
					}

					var batchStart = i;
					while (i < pairs.Length && pairs[i].prop != null) i++;

					// 属性 setter / 还原是本 SerializedObject 之外的写入，快照会过期：每批落笔前刷新并重新取句柄
					serializedObject.Update();
					// Record 必须先于任何写入（单条 Undo 记录覆盖整批）
					Undo.RecordObject(target, $"Set {i - batchStart} properties");
					for (int j = batchStart; j < i; j++)
					{
						var slot = serializedObject.FindProperty(pairs[j].resolvedPath);
						if (slot != null) pairs[j].prop = slot;
						// 写入成功但带语义警告（enum 双解释等）的字段记下，进 echo 供响应侧看到
						if (!SetPropertyValue(pairs[j].prop, pathValuePairs[j * 2 + 1], out var error, out warnings[j]))
						{
							// 本批没 Apply（整批不落地）；但前面若有已执行的批/属性 setter、后面还有不会
							// 执行的项，就不再是"零写入"——与 setter 失败同一句话如实说明
							var othersTouched = batchStart > 0 || i < pairs.Length;
							throw new System.InvalidOperationException(
								$"[PropUtils] SetProperties: pair {j + 1} ('{pairs[j].path}') failed: {error}" +
								(othersTouched ? " Other pairs were already applied or will not be applied." : ""));
						}
					}

					var applied = serializedObject.ApplyModifiedProperties();
					if (applied)
						NotePlaySceneWriteIfNeeded(target);
					for (int j = batchStart; j < i; j++)
					{
						var p = pairs[j];
						if (applied && partOfPrefabInstance)
							ReportPrefabOverrideChange(target, p.resolvedPath, p.wasOverride);

						// 写后回读：写进字段了、属性却不是请求值 = 字段不是它的存储。还原后走属性 setter
						if (p.runtimeProperty == null ||
						    !TryReadRuntimeValue(target, p.runtimeProperty, out var readBack) ||
						    StoreValuesEqual(pathValuePairs[j * 2 + 1], readBack))
							continue;
						RevertSerializedWrite(target, p.resolvedPath, p.original, p.wasOverride);
						MarkNonAuthoritative(target.GetType(), p.path);
						p.prop = null;
						InvokePairSetter(j);
					}
				}

				void InvokePairSetter(int index)
				{
					var pair = pairs[index];
					try
					{
						if (!SetThroughPropertySetter(target, pair.runtimeProperty, pair.path, pathValuePairs[index * 2 + 1], out var setterError))
							throw new System.InvalidOperationException(setterError);
					}
					catch (System.Exception ex) when (ex is UnityUse.ScriptExecutor.ScriptRuntimeException ||
					                                      ex is System.InvalidOperationException)
					{
						throw new System.InvalidOperationException(
							$"[PropUtils] SetProperties: pair {index + 1} ('{pair.path}') failed: {ex.Message}" +
							(pairs.Length > 1 ? " Other pairs were already applied or will not be applied." : ""), ex);
					}
				}

				// 阶段三（NU-154）：Apply 后逐字段回读——与请求宽松等价比较（数值/字符串双向），
				// 不等的字段即响应内可见的静默偏移
				var result = new SetPropertiesResult { count = pairs.Length };
				using (var readBack = new SerializedObject(target))
				{
					for (int i = 0; i < pairs.Length; i++)
					{
						var p = pairs[i];
						object landed;
						if (p.prop == null)
						{
							// 走了属性 setter：按属性回读（序列化字段不是它的存储，读字段没有意义）
							TryReadRuntimeValue(target, p.runtimeProperty, out landed);
						}
						else
						{
							// 2021 的 FindProperty 对消失路径返回 null（2022 返回 dummy）——null 回读
							// 本身就是偏差信号（valueSet=false），不抛
							var landedProp = readBack.FindProperty(p.resolvedPath);
							landed = landedProp != null ? GetPropertyValue(landedProp) : null;
						}
						if (warnings[i] != null)
							Debug.LogWarning("[PropUtils] " + warnings[i]);
						result.fields.Add(new SetPropertiesFieldEcho
						{
							path = p.prop == null ? p.path : p.resolvedPath,
							requested = pathValuePairs[i * 2 + 1],
							readBack = landed,
							valueSet = ValuesEquivalent(pathValuePairs[i * 2 + 1], landed),
							warning = warnings[i],
						});
					}
				}
				return result;
			}
			finally
			{
				if (undoGroup >= 0) Undo.CollapseUndoOperations(undoGroup);
			}
		}

		/// <summary>SetProperties 的解析结果：prop 为 null 的对走属性自己的 setter。</summary>
		private sealed class BulkPair
		{
			public string path = "";
			public SerializedProperty prop;
			public string resolvedPath = "";
			public bool wasOverride;
			/// <summary>名字猜测命中的同名公共可写属性；null = 这次命中不受权威存储校验管辖。</summary>
			public System.Reflection.PropertyInfo runtimeProperty;
			/// <summary>写后回读校验用的原值（仅未判定的值类型槽）。</summary>
			public object original;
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

			// 名字猜测命中 + 同名公共可写属性：序列化字段不一定就是它的存储。已判定非权威、或
			// 值类型槽当前读出来与 getter 对不上（RectTransform 锚点不在原点时的 localPosition）
			// → 直接走属性自己的 setter，不做试写
			var guessed = FindGuessedProperty(target, propertyPath, property.propertyPath, writing: true);
			if (guessed != null && UsesRuntimeProperty(target, guessed, property))
				return SetThroughPropertySetter(target, guessed, propertyPath, value, out error);

			// 未判定的值类型槽：写后用 getter 回读一次。锚点在原点的 RectTransform 写什么 x/y 都
			// 与 m_LocalPosition 一致，只有真写一笔才知道字段算不算数
			var verifyAfterWrite = guessed != null && IsValueSlot(guessed, property);

			// prefab 实例：记录写入前的 override 状态，Apply 后对比并报告变化（见 ReportPrefabOverrideChange）
			var partOfPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(target);
			var resolvedPath = property.propertyPath;
			var wasOverride = partOfPrefabInstance && property.prefabOverride;
			var original = verifyAfterWrite ? GetPropertyValue(property) : null;

			// 试写 + 可能的还原 + 真实 setter 合并成一条 Undo
			if (verifyAfterWrite) Undo.IncrementCurrentGroup();
			var undoGroup = verifyAfterWrite ? Undo.GetCurrentGroup() : -1;
			try
			{
				// Record 必须先于任何写入（包括 Generic 走 boxedValue 失败后的反射写路径），
				// 否则 undo 快照到的是修改后的状态
				Undo.RecordObject(target, $"Set {propertyPath}");
				if (!SetPropertyValue(property, value, out error, out var semanticWarning))
				{
					return false;
				}
				if (semanticWarning != null)
					Debug.LogWarning("[PropUtils] " + semanticWarning);

				var applied = serializedObject.ApplyModifiedProperties();
				if (applied)
					NotePlaySceneWriteIfNeeded(target);
				if (applied && partOfPrefabInstance)
					ReportPrefabOverrideChange(target, resolvedPath, wasOverride);

				if (verifyAfterWrite && TryReadRuntimeValue(target, guessed!, out var readBack) &&
				    !StoreValuesEqual(value, readBack))
				{
					// 写进字段了，属性却没变：字段不是它的存储。还原后走真实 setter
					RevertSerializedWrite(target, resolvedPath, original, wasOverride);
					MarkNonAuthoritative(target.GetType(), propertyPath);
					return SetThroughPropertySetter(target, guessed!, propertyPath, value, out error);
				}
				return true;
			}
			finally
			{
				if (undoGroup >= 0) Undo.CollapseUndoOperations(undoGroup);
			}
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

				// 名字猜测命中 + 同名公共属性：序列化字段不一定是它的存储——读错字段正是这类缺陷
				// "读回骗人"的那一半（TMP_Text.color 读 m_Color）。改走反射 getter
				var guessed = FindGuessedProperty(target, propertyPath, property.propertyPath, writing: false);
				if (guessed != null && UsesRuntimeProperty(target, guessed, property))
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

				if (!SetPropertyValue(property, value, out _, out _))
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

		/// <summary>调测友好地描述输入值（字符串带引号、其他带类型名），长串截断。</summary>
		private static string DescribeInput(object value)
		{
			if (value is string s)
			{
				if (s.Length > 40) s = s.Substring(0, 40) + "…";
				return $"\"{s}\"";
			}
			return $"{value} ({value.GetType().Name})";
		}

		/// <summary>NU-159：Integer 槽的受控转换——数字串（"0"）是既有合法形态（上行保持），
		/// 不可解析输入不再泄漏裸 FormatException，而是点名槽类型与值的定向报错。</summary>
		private static bool TryConvertInt32(object value, out int result, out string error)
		{
			result = 0;
			error = null;
			try { result = ToInt32Value(value); return true; }
			catch (System.FormatException)
			{
				error = $"{DescribeInput(value)} is not a whole number — pass an integer (2), a numeric string (\"2\"), or an enum value";
				return false;
			}
			catch (System.OverflowException)
			{
				error = $"{DescribeInput(value)} is out of Int32 range";
				return false;
			}
			catch (System.InvalidCastException)
			{
				error = $"{DescribeInput(value)} cannot be converted to a whole number — pass an integer (2) or a numeric string (\"2\")";
				return false;
			}
		}

		/// <summary>NU-159：Float 槽的受控转换（数字串是既有合法形态，保留）。</summary>
		private static bool TryConvertSingle(object value, out float result, out string error)
		{
			result = 0f;
			error = null;
			try { result = System.Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture); return true; }
			catch (System.FormatException)
			{
				error = $"{DescribeInput(value)} is not a number — pass a number (1.5) or a numeric string (\"1.5\")";
				return false;
			}
			catch (System.OverflowException)
			{
				error = $"{DescribeInput(value)} is out of Float range";
				return false;
			}
			catch (System.InvalidCastException)
			{
				error = $"{DescribeInput(value)} cannot be converted to a number";
				return false;
			}
		}

		/// <summary>NU-159：Boolean 槽的受控转换（"true"/"false" 串与 0/1 数值都是既有合法形态，保留）。</summary>
		private static bool TryConvertBoolean(object value, out bool result, out string error)
		{
			result = false;
			error = null;
			try { result = System.Convert.ToBoolean(value); return true; }
			catch (System.FormatException)
			{
				error = $"{DescribeInput(value)} is not a boolean — pass true/false, 1/0, \"true\", or \"false\"";
				return false;
			}
			catch (System.InvalidCastException)
			{
				error = $"{DescribeInput(value)} cannot be converted to a boolean — pass true/false, 1/0, \"true\", or \"false\"";
				return false;
			}
		}

		/// <summary>纯数字串判定（可选负号）——数字串在 enum 槽按 VALUE 语义处理（NU-152），
		/// 不再落进成员名匹配。</summary>
		private static bool IsWholeNumberString(string s)
		{
			if (string.IsNullOrEmpty(s)) return false;
			int start = s[0] == '-' ? 1 : 0;
			if (start == s.Length) return false;
			for (int i = start; i < s.Length; i++)
				if (s[i] < '0' || s[i] > '9') return false;
			return true;
		}

		/// <summary>装箱枚举 → long 原始值（复用 ToInt32Value 的底层拆箱策略——Mono 对
		/// 装箱枚举的 IConvertible 转发不可靠，见 D5）。</summary>
		private static long EnumToLong(object boxedEnum)
		{
			var underlying = System.Enum.GetUnderlyingType(boxedEnum.GetType());
			if (underlying == typeof(int)) return (int)boxedEnum;
			if (underlying == typeof(uint)) return unchecked((int)(uint)boxedEnum);
			if (underlying == typeof(byte)) return (byte)boxedEnum;
			if (underlying == typeof(sbyte)) return (sbyte)boxedEnum;
			if (underlying == typeof(short)) return (short)boxedEnum;
			if (underlying == typeof(ushort)) return (ushort)boxedEnum;
			if (underlying == typeof(long)) return (long)boxedEnum;
			return unchecked((long)(ulong)boxedEnum);
		}

		/// <summary>解析 enum 槽的 (成员名, 成员值) 表；反射不可得（嵌套路径/内置原生属性）返回 null。</summary>
		private static (string[] names, long[] values)? TryResolveEnumMembers(SerializedProperty property)
		{
			try
			{
				if (!TryResolveFieldOwner(property, out _, out var field) || field == null) return null;
				var enumType = field.FieldType;
				if (!enumType.IsEnum) return null;
				var names = System.Enum.GetNames(enumType);
				var rawValues = System.Enum.GetValues(enumType);
				var values = new long[rawValues.Length];
				for (int i = 0; i < rawValues.Length; i++)
					values[i] = EnumToLong(rawValues.GetValue(i));
				return (names, values);
			}
			catch { return null; }
		}

		private static string FormatEnumMembers(string[] names, long[] values)
		{
			const int cap = 8;
			var shown = System.Linq.Enumerable.Range(0, System.Math.Min(cap, names.Length))
				.Select(i => $"{names[i]}={values[i]}");
			var suffix = names.Length > cap ? $", (+{names.Length - cap} more)" : "";
			return string.Join(", ", shown) + suffix;
		}

		/// <summary>
		/// NU-152（run3n：Camera m_ClearFlags 期望 2 落成 3——裸 serialized 通道把数字当
		/// 成员"序号"）：数字串在 enum 槽一律按 VALUE 写（与 int 实参同通道），写入前按
		/// 成员值校验。值命中：写值；同一数字在序号空间另有所指时警告双解释。值不中而
		/// 序号空间命中：仍按值写（语义自洽），警告给出序号解释与"想按序号选就传成员名"。
		/// 两头不中：显式拒绝并枚举成员值。反射不可得：写值 + 无验证警告。
		/// </summary>
		private static bool TryWriteEnumNumericString(SerializedProperty property, long n, out string error, out string warning)
		{
			error = null;
			warning = null;
			var members = TryResolveEnumMembers(property);
			if (members == null)
			{
				warning = $"enum slot '{property.propertyPath}': wrote {n} as the raw enum value (enum type not resolvable for member validation)";
				property.intValue = unchecked((int)n);
				return true;
			}
			var (names, values) = members.Value;
			string valueName = null;
			for (int i = 0; i < values.Length; i++)
				if (values[i] == n) { valueName = names[i]; break; }
			var serializedNames = property.enumNames;
			var indexName = (n >= 0 && n < serializedNames.Length) ? serializedNames[n] : null;

			if (valueName == null && indexName == null)
			{
				error = $"enum slot '{property.propertyPath}': {n} matches no member value and is out of index range " +
				        $"(member values: {FormatEnumMembers(names, values)}). Numbers here are member VALUES, not positions — pass a member name or a valid value.";
				return false;
			}
			if (valueName != null)
			{
				if (indexName != null && indexName != valueName)
					warning = $"enum slot '{property.propertyPath}': {n} is the VALUE of member '{valueName}' but as an INDEX it would select '{indexName}' — " +
					          $"wrote the value ('{valueName}'); to select by position pass the member name '{indexName}'";
			}
			else
			{
				warning = $"enum slot '{property.propertyPath}': {n} matches no member value (member values: {FormatEnumMembers(names, values)}) " +
				          $"but as an INDEX it would select '{indexName}' — wrote {n} as the raw value; if you meant '{indexName}', pass the member name '{indexName}'";
			}
			property.intValue = unchecked((int)n);
			return true;
		}

		/// <summary>NU-157：向量槽的分量字符串（"x,y" / "x,y,z" / "x,y,z,w"，InvariantCulture，
		/// 允许分量间空白）——通用 writer 的统一向量形态。</summary>
		private static bool TryParseVectorComponents(string text, int arity, out float[] components, out string error)
		{
			components = null;
			if (text == null)
			{
				error = "value is null";
				return false;
			}
			var form = arity == 2 ? "x,y" : arity == 3 ? "x,y,z" : "x,y,z,w";
			var parts = text.Split(',');
			if (parts.Length != arity)
			{
				error = $"expected {arity} comma-separated numbers (\"{form}\"), got {parts.Length} component(s) in {DescribeInput(text)}";
				return false;
			}
			var result = new float[arity];
			for (int i = 0; i < arity; i++)
			{
				if (!float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float,
					    System.Globalization.CultureInfo.InvariantCulture, out result[i]))
				{
					error = $"'{parts[i].Trim()}' is not a number — expected the form \"{form}\" (InvariantCulture)";
					return false;
				}
			}
			components = result;
			error = null;
			return true;
		}

		/// <summary>echo 等价判定的数值视图：基元数值/装箱枚举原始值/数字串 → double；其余 false。
		/// bool 刻意不并入数值族（与 0/1 的等价由布尔分支单独处理）。</summary>
		private static bool IsNumericLike(object v, out double d)
		{
			d = 0;
			switch (v)
			{
				case bool: return false;
				case char: return false;
				case int i: d = i; return true;
				case uint u: d = u; return true;
				case short s: d = s; return true;
				case ushort us: d = us; return true;
				case byte b: d = b; return true;
				case sbyte sb: d = sb; return true;
				case long l: d = l; return true;
				case ulong ul: d = ul; return true;
				case float f: d = f; return true;
				case double dd: d = dd; return true;
				case decimal m: d = (double)m; return true;
				case System.Enum e: d = EnumToLong(e); return true;
				case string str:
					return double.TryParse(str.Trim(), System.Globalization.NumberStyles.Float,
						System.Globalization.CultureInfo.InvariantCulture, out d);
				default: return false;
			}
		}

		/// <summary>字符串请求值与落地值的等价（③ 字符串族）：串↔串、串↔枚举名/数字串、
		/// 串↔向量分量串（NU-157 写入形态）、串↔颜色 "#RRGGBB"。</summary>
		private static bool StringEquivalent(string s, object other)
		{
			switch (other)
			{
				case string os: return s == os;
				case System.Enum e:
					return s == e.ToString() ||
					       (IsNumericLike(s, out var sv) && sv == EnumToLong(e));
				case Vector2 v2:
					return TryParseVectorComponents(s, 2, out var c2, out _) && c2[0] == v2.x && c2[1] == v2.y;
				case Vector3 v3:
					return TryParseVectorComponents(s, 3, out var c3, out _) && c3[0] == v3.x && c3[1] == v3.y && c3[2] == v3.z;
				case Vector4 v4:
					return TryParseVectorComponents(s, 4, out var c4, out _) && c4[0] == v4.x && c4[1] == v4.y && c4[2] == v4.z && c4[3] == v4.w;
				case Color col:
					return ColorUtility.TryParseHtmlString(s, out var pc) && pc == col;
				default:
					return false;
			}
		}

		/// <summary>布尔视图（② 布尔族）：bool 本体、0/1 数值、"true"/"false"/"1"/"0" 串；
		/// 其他形态 null（不参与布尔比较）。</summary>
		private static bool? AsBoolLike(object v)
		{
			switch (v)
			{
				case bool b: return b;
				case string s:
					if (bool.TryParse(s.Trim(), out var pb)) return pb;
					return IsNumericLike(s, out var sd) ? (bool?)(sd != 0) : null;
				default:
					return IsNumericLike(v, out var d) ? (bool?)(d != 0) : null;
			}
		}

		/// <summary>
		/// NU-154 echo 的宽松等价：数值族（含装箱枚举原始值与数字串——int 槽收 "0" 的
		/// 上行、float 槽回读 float 的精度差都在此吸收）按 1e-6 相对容差比较；布尔与
		/// 0/1/"true" 互认；字符串与枚举名/向量分量串/颜色串互认；其余走 typed Equals
		///（Vector/Color/Rect/同实例 Object 引用）。
		/// </summary>
		private static bool ValuesEquivalent(object requested, object landed)
		{
			if (requested == null && landed == null) return true;
			if (requested == null || landed == null) return false;

			// ① 数值族（双向数字串在此消化，不再往后走字符串分支；bool 不并入数值族）
			if (IsNumericLike(requested, out var da) && IsNumericLike(landed, out var db))
			{
				var scale = System.Math.Max(1.0, System.Math.Max(System.Math.Abs(da), System.Math.Abs(db)));
				return System.Math.Abs(da - db) <= 1e-6 * scale;
			}
			// ② 布尔族：bool ↔ bool / 0/1 数值 / "true"/"false"/"1"/"0" 串（Convert.ToBoolean 的
			//    宽容面在 echo 侧等价吸收：int 1 写 Boolean 槽落 true，不是偏差）
			if (requested is bool || landed is bool)
			{
				var rb = AsBoolLike(requested);
				var lb = AsBoolLike(landed);
				return rb.HasValue && lb.HasValue && rb.Value == lb.Value;
			}
			// ③ 字符串族（非数字形态）：串↔串、串↔枚举名、串↔向量分量、串↔颜色
			if (requested is string sr) return StringEquivalent(sr, landed);
			if (landed is string sl) return StringEquivalent(sl, requested);
			// ④ typed Equals 兜底（Vector/Color/Rect/同实例引用等）
			return requested.Equals(landed);
		}

		private static bool SetPropertyValue(SerializedProperty property, object value, out string error, out string warning)
		{
			error = null;
			warning = null;
			string vecErr = null;   // 向量槽三分支共用（见 Vector2/3/4 case）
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
				{
					// NU-159：数值槽的字符串输入是合法形态（"0" == 0，int 槽收数字串的
					// 既有上行保持），但不可解析的输入此前泄漏裸 FormatException——
					// 现在 contextual 报错点名槽类型与值，让 runner 同轮自纠
					if (!TryConvertInt32(value, out var intVal, out var intErr))
					{
						error = $"cannot write {DescribeInput(value)} to Integer slot '{property.propertyPath}': {intErr}";
						return false;
					}
					property.intValue = intVal;
					return true;
				}

				case SerializedPropertyType.Boolean:
				{
					if (!TryConvertBoolean(value, out var boolVal, out var boolErr))
					{
						error = $"cannot write {DescribeInput(value)} to Boolean slot '{property.propertyPath}': {boolErr}";
						return false;
					}
					property.boolValue = boolVal;
					return true;
				}

				case SerializedPropertyType.Character:
				{
					// NU-199：Character 槽（InputField.m_AsteriskChar 一族）曾落 default 拒收。
					// intValue 是 Character 槽的原始值通道（NU-111 锁定矩阵：整数族 setter 落
					// Character 槽）；读侧 GetPropertyValue 走 boxedValue，2022.3 实测装箱的是
					// 字符码本体（int 形态——Enum 的 D17 同款），还原路径以 int 回写仍走本分派。
					// 接受 char、单字符字符串与整数字符码
					char charVal;
					if (value is char c) charVal = c;
					else if (value is string s && s.Length == 1) charVal = s[0];
					else if (TryConvertInt32(value, out var code, out _) && code >= 0 && code <= 0xFFFF) charVal = (char)code;
					else
					{
						error = $"cannot write {DescribeInput(value)} to Character slot '{property.propertyPath}': " +
						        "expected a char, a single-character string, or a character code";
						return false;
					}
					property.intValue = charVal;
					return true;
				}

				case SerializedPropertyType.Float:
				{
					if (!TryConvertSingle(value, out var floatVal, out var floatErr))
					{
						error = $"cannot write {DescribeInput(value)} to Float slot '{property.propertyPath}': {floatErr}";
						return false;
					}
					property.floatValue = floatVal;
					return true;
				}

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
				{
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
						// NU-152（run3n：Camera m_ClearFlags 期望 2 落成 3——"2"被当成员序号）：
						// 数字串是 VALUE 语义（与 int 实参同通道），不再落进名字匹配。按成员值
						// 校验：值命中即写（序号另有他指时警告双解释）；值不中而序号空间命中时
						// 警告并仍按值写（自洽语义，想按序号选就传成员名）；两头不中显式拒绝。
						if (IsWholeNumberString(enumName))
						{
							var n = long.Parse(enumName, System.Globalization.CultureInfo.InvariantCulture);
							if (!TryWriteEnumNumericString(property, n, out error, out warning))
								return false;
							return true;
						}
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
				}

				case SerializedPropertyType.Vector2:
					if (value is Vector2 v2)
					{
						property.vector2Value = v2;
						return true;
					}
					if (value is string vs2 && TryParseVectorComponents(vs2, 2, out var c2, out vecErr))
					{
						property.vector2Value = new Vector2(c2[0], c2[1]);
						return true;
					}
					if (value is string vs2Bad)
					{
						error = $"invalid Vector2 value for '{property.propertyPath}': {vecErr ?? $"expected 2 comma-separated numbers \"x,y\", got {DescribeInput(vs2Bad)}"}";
						return false;
					}
					break;

				case SerializedPropertyType.Vector3:
					if (value is Vector3 v3)
					{
						property.vector3Value = v3;
						return true;
					}
					if (value is string vs3 && TryParseVectorComponents(vs3, 3, out var c3, out vecErr))
					{
						property.vector3Value = new Vector3(c3[0], c3[1], c3[2]);
						return true;
					}
					if (value is string vs3Bad)
					{
						error = $"invalid Vector3 value for '{property.propertyPath}': {vecErr ?? $"expected 3 comma-separated numbers \"x,y,z\", got {DescribeInput(vs3Bad)}"}";
						return false;
					}
					break;

				case SerializedPropertyType.Vector4:
					// NU-157（run3n：m_RaycastPadding/m_margin/m_maskOffset——Vector4 槽曾只能
					// 走 typed 实例，通用 writer 传 "x,y,z,w" 串直接抛）：补齐与 Vector2/3 同
					/// 权的分量字符串形态，通用 writer 不再为 4 分量单开 SerializedObject 旁路
					if (value is Vector4 v4)
					{
						property.vector4Value = v4;
						return true;
					}
					if (value is string vs4 && TryParseVectorComponents(vs4, 4, out var c4, out vecErr))
					{
						property.vector4Value = new Vector4(c4[0], c4[1], c4[2], c4[3]);
						return true;
					}
					if (value is string vs4Bad)
					{
						error = $"invalid Vector4 value for '{property.propertyPath}': {vecErr ?? $"expected 4 comma-separated numbers \"x,y,z,w\", got {DescribeInput(vs4Bad)}"}";
						return false;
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
						return SetArrayValue(property, list, out error, out warning);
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
		private static bool SetArrayValue(SerializedProperty property, System.Collections.IList list, out string error, out string warning)
		{
			error = null;
			warning = null;
			property.ClearArray();
			for (int i = 0; i < list.Count; i++)
			{
				// 先增长再取元素：arraySize++ 物化第 i 槽（原序，勿动）
				property.arraySize++;
				var element = property.GetArrayElementAtIndex(i);
				if (!SetPropertyValue(element, list[i], out error, out var elementWarning))
				{
					error = $"SetArrayValue failed at index {i} for '{property.propertyPath}': {error}";
					return false;
				}
				if (elementWarning != null)
					warning = warning == null ? elementWarning : warning + " | " + elementWarning;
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