using System.Collections.Generic;
using System.IO;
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
		/// <summary>每个入列对象首次被写时其资产文件的最后写入时间（UTC）——收尾时再读一次，变了就是写入之后被存过盘。
		/// （本文件不 using System：Object 会与 UnityEngine.Object 歧义，DateTime 一律全名。）</summary>
		private static readonly Dictionary<Object, System.DateTime> _fileWriteTimeAtRecord = new();
		private static bool _capturing;

		/// <summary>每次 execute_* 调用开始一个新的捕获窗口。</summary>
		internal static void BeginCapture()
		{
			_capturing = true;
			_written.Clear();
			_seen.Clear();
			_fileWriteTimeAtRecord.Clear();
		}

		/// <summary>结束窗口并返回本次捕获的持久对象（去重、按首次写入序）；重复消费返回空表。
		/// 消费时两道过滤，留下的都是"改动只会留在内存"的形态（NU-202 / NU-189）：
		/// ① 到收尾时已标脏（IsDirty）——下一次 SaveAssets 会正常落盘，披露它们就是误报
		///   （自标脏的 Unity 属性 setter、NU-202 起反射兜底路径自带的 RecordObject+SetDirty）；
		/// ② 写入之后资产文件又被写过——脚本自己 SaveAssets / SaveAssetIfDirty 存了盘，此时对象
		///   已不脏，只看 ① 会把已经在盘上的改动说成"不会持久化"（NU-189 票面的原始形态）。</summary>
		internal static List<Object> Consume()
		{
			_capturing = false;
#if UNITY_EDITOR
			var snapshot = new List<Object>();
			foreach (var obj in _written)
			{
				if (obj == null || UnityEditor.EditorUtility.IsDirty(obj)) continue;
				if (SavedSinceRecorded(obj)) continue;
				snapshot.Add(obj);
			}
#else
			var snapshot = new List<Object>(_written);
#endif
			_written.Clear();
			_seen.Clear();
			_fileWriteTimeAtRecord.Clear();
			return snapshot;
		}

		/// <summary>成功完成一次裸反射成员写后调用：目标持久则入列（同一对象只记一次），并记下此刻
		/// 其资产文件的最后写入时间。静态成员（target 为反射所属类型）无对象身份，天然不入列。</summary>
		internal static void RecordIfPersistent(object target)
		{
#if UNITY_EDITOR
			if (!_capturing || target is not Object unityObject) return;
			if (!UnityEditor.EditorUtility.IsPersistent(unityObject)) return;
			if (_seen.Add(unityObject))
			{
				_written.Add(unityObject);
				_fileWriteTimeAtRecord[unityObject] = FileWriteTimeUtc(unityObject);
			}
#endif
		}

#if UNITY_EDITOR
		/// <summary>入列之后该对象的资产文件是否被写过。任一侧读不到时间（没有可读的文件 / 读失败）
		/// 按"没写过"处理——退回只按 IsDirty 过滤，不劣于旧行为。时间戳粒度由文件系统决定
		/// （FAT 为 2 秒），同一粒度窗口内的保存分辨不出。</summary>
		private static bool SavedSinceRecorded(Object obj)
		{
			if (!_fileWriteTimeAtRecord.TryGetValue(obj, out var atRecord) || atRecord == System.DateTime.MinValue) return false;
			var now = FileWriteTimeUtc(obj);
			return now != System.DateTime.MinValue && now != atRecord;
		}

		/// <summary>资产文件的最后写入时间（UTC）；没有可读的文件返回 DateTime.MinValue。
		/// 路径按工程根解析，不依赖进程当前目录。</summary>
		private static System.DateTime FileWriteTimeUtc(Object obj)
		{
			try
			{
				var assetPath = UnityEditor.AssetDatabase.GetAssetPath(obj);
				if (string.IsNullOrEmpty(assetPath)) return System.DateTime.MinValue;
				var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
				if (string.IsNullOrEmpty(projectRoot)) return System.DateTime.MinValue;
				var fullPath = Path.GetFullPath(Path.Combine(projectRoot, assetPath));
				return File.Exists(fullPath) ? File.GetLastWriteTimeUtc(fullPath) : System.DateTime.MinValue;
			}
			catch
			{
				return System.DateTime.MinValue;
			}
		}
#endif
	}
}
