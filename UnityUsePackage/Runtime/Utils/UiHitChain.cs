#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityUse.Runtime.Utils
{
	/// <summary>
	/// uGUI 射线命中链判定（NU-132 提取消重）：click 派发验证（InputCommands）与 USL 指针
	/// 验证（UslPointerValidator）曾各自维护一份逐字节相同的实现（Refrain t2_alpha 抓出，
	/// identical_after_rename=true）——收敛为单份，落实 NU-139 的共享判定收敛方向。
	/// 语义：命中列表中任一命中物体是目标自身、目标的祖先、或目标的子孙（Button 内的
	/// Text 被命中即视为 Button 可达），都算目标命中链可达。
	/// </summary>
	internal static class UiHitChain
	{
		/// <summary>射线命中列表中是否包含目标或其层级近邻（子物体命中视为命中目标链）。</summary>
		internal static bool ContainsTarget(List<RaycastResult> hits, GameObject target)
		{
			foreach (var hit in hits)
			{
				var t = hit.gameObject.transform;
				while (t != null)
				{
					if (t.gameObject == target) return true;
					t = t.parent;
				}
				// 目标的子孙被命中也算（如 Button 内的 Text）
				t = target.transform;
				while (t != null)
				{
					if (t.gameObject == hit.gameObject) return true;
					t = t.parent;
				}
			}
			return false;
		}
	}
}
