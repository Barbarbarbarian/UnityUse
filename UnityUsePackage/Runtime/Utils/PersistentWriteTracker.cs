using System.Collections.Generic;
using UnityEngine;

namespace UnityUse.Editor
{
	/// <summary>
	/// 持久资产裸写跟踪（NU-148，atp2-fx 反馈第 3 诉求）：纯披露，无语义变更。
	/// 裸反射写入（DebugUtils.SetFieldValue / 成员赋值链的反射兜底）绕过脏标记管线
	/// ——改动只在内存，AssetDatabase.SaveAssets() 对未标脏对象静默跳过，agent 要到
	/// 下一次外部核对面才发现没存上。本跟踪器在 execute_* 执行窗口内记录"被裸反射
	/// 写过的持久对象"（EditorUtility.IsPersistent——场景对象不入列，它们走场景
	/// dirty；PropUtils 走 SerializedObject.ApplyModifiedProperties 自动标脏，也不入列），
	/// ScriptCommands 收尾时汇成 PERSISTENT_WRITE_NOT_DIRTIED llm_hint——把
	/// "写了但不会持久化"从 Console 噪声变成响应内可见。
	/// 窗口模式照抄 PropUtils 的 Play 写捕获（BeginPlayWriteCapture/ConsumePlaySceneWrite）。
	/// Player 无持久资产概念：RecordIfPersistent 恒 no-op（窗口方法保持可编译，恒空表）。
	/// UCMD-only（internal by design，PropUtils 家族口径）。
	/// </summary>
	internal static class PersistentWriteTracker
	{
		private static readonly List<Object> _written = new();
		private static readonly HashSet<Object> _seen = new();
		private static bool _capturing;

		/// <summary>每次 execute_* 调用开始一个新的捕获窗口。</summary>
		internal static void BeginCapture()
		{
			_capturing = true;
			_written.Clear();
			_seen.Clear();
		}

		/// <summary>结束窗口并返回本次捕获的持久对象（去重、按首次写入序）；重复消费返回空表。
		/// 消费时按 IsDirty 过滤（NU-202）：到收尾时已标脏的对象会正常落盘，披露它们就是
		/// 误报——NU-189 抱怨的自标脏 setter 形态、以及 NU-202 起反射兜底路径自带的
		/// RecordObject+SetDirty，都在此消化。</summary>
		internal static List<Object> Consume()
		{
			_capturing = false;
#if UNITY_EDITOR
			var snapshot = new List<Object>();
			foreach (var obj in _written)
				if (obj != null && !UnityEditor.EditorUtility.IsDirty(obj))
					snapshot.Add(obj);
#else
			var snapshot = new List<Object>(_written);
#endif
			_written.Clear();
			_seen.Clear();
			return snapshot;
		}

		/// <summary>成功完成一次裸反射成员写后调用：目标持久则入列（同一对象只记一次）。
		/// 静态成员（target 为反射所属类型）无对象身份，天然不入列。</summary>
		internal static void RecordIfPersistent(object target)
		{
#if UNITY_EDITOR
			if (!_capturing || target is not Object unityObject) return;
			if (!UnityEditor.EditorUtility.IsPersistent(unityObject)) return;
			if (_seen.Add(unityObject))
				_written.Add(unityObject);
#endif
		}
	}
}
