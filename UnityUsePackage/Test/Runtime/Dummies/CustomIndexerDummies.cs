#nullable enable
// 自定义 this[] 索引器反射兜底的夹具类型（ExecutorCustomIndexerTests 配套，2026-10）。
// 大部分类型故意不声明 namespace —— 测脚本短名解析（同 GlobalNamespaceDummy 先例）；
// System.Net 命名空间探针用于单独测 guard 成员读写漏斗（实例经允许类型的工厂递入，
// 绕开实例化漏斗）。
using System.Collections.Generic;

/// <summary>string 键自定义索引器（既非 IList 也非 IDictionary）。</summary>
public class UcmdIndexedBag
{
	private readonly Dictionary<string, object?> _values = new Dictionary<string, object?>();

	public object? this[string key]
	{
		get => _values.TryGetValue(key, out var v) ? v : null;
		set => _values[key] = value;
	}
}

/// <summary>int 键自定义索引器，不实现 IList（int 下标必须走反射兜底而非 fast path）。</summary>
public class UcmdIntIndexedBag
{
	private readonly List<string> _items = new List<string> { "a", "b", "c" };

	public string? this[int index] => index >= 0 && index < _items.Count ? _items[index] : null;
}

/// <summary>
/// JObject 形态的重载对：Item[object] 与 Item[string] 并存。
/// string 键必须选 Item[string]（走错重载会读写 object 桶，读回哨兵 "object-overload"）。
/// </summary>
public class UcmdOverloadIndexedBag
{
	public string? ObjectBucketRead;
	public string? StringBucketRead;
	public readonly Dictionary<string, string?> Store = new Dictionary<string, string?>();

	public string? this[string key]
	{
		get { StringBucketRead = key; return Store.TryGetValue(key, out var v) ? v : null; }
		set => Store[key] = value;
	}

	public string this[object key]
	{
		get { ObjectBucketRead = key?.ToString(); return "object-overload"; }
		set => Store["object:" + key] = value?.ToString();
	}
}

/// <summary>无索引器类型：兜底探测应给出终结错误。</summary>
public class UcmdNoIndexBag
{
	public int Value;
}

/// <summary>可变 struct + int 索引器：写侧必须显式拒绝（装箱副本丢失），读侧可用。</summary>
public struct UcmdStructIndexed
{
	private int _a;

	public int this[int i]
	{
		get => _a + i;
		set => _a = value;
	}
}

/// <summary>把 System.Net 命名空间实例递给脚本（绕开实例化漏斗，单测成员读写漏斗）。</summary>
public static class UcmdGuardProbeFactory
{
	public static System.Net.UcmdGuardProbeBag Make() => new System.Net.UcmdGuardProbeBag();
}

namespace System.Net
{
	/// <summary>落在封禁命名空间前缀 System.Net 下的索引器类型：读写漏斗都应拦截。</summary>
	public class UcmdGuardProbeBag
	{
		public string this[string key]
		{
			get => "v";
			set { }
		}
	}
}
