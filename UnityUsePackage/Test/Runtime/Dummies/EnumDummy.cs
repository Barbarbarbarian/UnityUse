namespace UnityUse.Test.Dummies {
	/// <summary>
	/// 枚举参数传递测试 dummy：覆盖「枚举静态成员作为方法参数」与「int→enum 强转」两条路径。
	/// </summary>
	public class EnumDummy {
		public enum DummyEnum { A = 0, B = 1, C = 2 }

		// long 底层枚举（2026-09 hex 批次）：0x100000001 超出 int，验证 long 档 hex 与枚举互转
		public enum DummyLongEnum : long { L = 0x100000001 }

		// 静态方法接收枚举——验证 FindBestMethod 路径下的 StaticMemberReference 解析
		public static string TakeStaticEnum(DummyEnum e) => "static:" + e;

		// 实例方法接收枚举——验证 ReflectionHelper.InvokeMethod → ConvertValue 路径下的解析
		public string TakeEnum(DummyEnum e) => "instance:" + e;

		// 两参（GameObject 风格：一个普通参数 + 一个枚举），贴近 PrefabUtility.UnpackPrefabInstance 形态
		public static string TakeObjectAndEnum(object o, DummyEnum e) => "obj:" + o + ",enum:" + e;

		// long 底层枚举参数——hex 批次：long 档十六进制字面量直达枚举形参
		public static string TakeLongEnum(DummyLongEnum e) => "longenum:" + e;
	}
}
