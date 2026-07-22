using System;

namespace UnityUse.Test.Dummies {
	public class PureCsharpClass {
		public string PublicField = "Public Field";
		private string _privateField = "Private Field";

		// 静态成员（用于静态字段/属性读写测试）
		public static string StaticField = "initial";
		public static int StaticProperty { get; set; } = 42;

		// 嵌套类型（用于嵌套类型解析测试）
		public class Nested {
			public static string Value = "nested_initial";
		}

		public enum NestedEnum { Alpha, Beta }

		public static NestedEnum EnumField = NestedEnum.Alpha;
		
		public string PrivateFieldProp {
			get => _privateField;
			set {
				_privateField = value;
				PublicEventOnPropSet?.Invoke(value);
			}
		}

		public event Action<string> PublicEventOnPropSet;
	}
}