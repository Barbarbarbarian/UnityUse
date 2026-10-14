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

	/// <summary>
	/// 子命名空间扩展类：验证扩展方法发现的精确命名空间匹配（C# 的 using 不递归）。
	/// using 父命名空间（UnityUse.Test.Dummies）不应看见它；using 本命名空间才可见。
	/// 目标类型用全局的 UcmdIndexedBag（CustomIndexerDummies.cs）。
	/// </summary>
	public static class UcmdIndexedBagSubNsExtensions
	{
		public static string BagTag(this UcmdIndexedBag bag) => "tagged";
	}
}

/// <summary>全局命名空间 twin：正常查找命中，压过 using 导入。</summary>
public class UcmdShadowTwin
{
	public string Origin = "global";
}
