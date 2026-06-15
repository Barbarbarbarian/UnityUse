// 故意不声明 namespace —— 用于测试全局命名空间类型的短名解析（#1 方案 A）
// 这类类型在 Unity 项目中很常见：官方教程代码、第三方插件、项目早期遗留代码
public class GlobalNamespaceDummy {
	public string Label = "Global";

	public string Greet(string name) {
		return "Hello, " + name;
	}
}

// 第二个全局类型，用于测试 FindType 短名匹配（first-match-wins）
public class GlobalHelper {
	public int Compute(int x) {
		return x * 2;
	}
}
