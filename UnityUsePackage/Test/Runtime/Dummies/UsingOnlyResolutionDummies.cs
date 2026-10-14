#nullable enable
// using-only 类型解析（CoreTypeNames 移除，2026-10-14）的夹具类型，
// ExecutorUsingOnlyResolutionTests 配套。
// ShadowTwin 对用于实证 C# 语义：全局命名空间类型在正常查找即命中，
// 显式 using 导入的同名类型不被咨询（using 只在查找失败时兜底）。

namespace UnityUse.Test.Dummies.UsingOnlyNs
{
	/// <summary>命名空间内的 twin：脚本显式 using 后仍应输给全局同名类型。</summary>
	public class UcmdShadowTwin
	{
		public string Origin = "ns";
	}
}

/// <summary>全局命名空间 twin：正常查找命中，压过 using 导入。</summary>
public class UcmdShadowTwin
{
	public string Origin = "global";
}
