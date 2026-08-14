namespace UnityUse.Test.Dummies {
	/// <summary>
	/// 枚举参数传递测试 dummy：覆盖「枚举静态成员作为方法参数」与「int→enum 强转」两条路径。
	/// </summary>
	public class EnumDummy {
		public enum DummyEnum { A = 0, B = 1, C = 2 }

		// 静态方法接收枚举——验证 FindBestMethod 路径下的 StaticMemberReference 解析
		public static string TakeStaticEnum(DummyEnum e) => "static:" + e;

		// 实例方法接收枚举——验证 ReflectionHelper.InvokeMethod → ConvertValue 路径下的解析
		public string TakeEnum(DummyEnum e) => "instance:" + e;

		// 两参（GameObject 风格：一个普通参数 + 一个枚举），贴近 PrefabUtility.UnpackPrefabInstance 形态
		public static string TakeObjectAndEnum(object o, DummyEnum e) => "obj:" + o + ",enum:" + e;
	}
}
