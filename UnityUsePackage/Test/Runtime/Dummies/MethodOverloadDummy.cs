namespace UnityUse.Test.Dummies {
	public class MethodOverloadDummy {
		public string Echo(int value) => "int:" + value;
		public string Echo(string value) => "string:" + value;
		public string Echo(float value) => "float:" + value;

		public string Merge(int a, int b) => "int:" + (a + b);
		public string Merge(string a, string b) => "string:" + a + b;
	}
}
