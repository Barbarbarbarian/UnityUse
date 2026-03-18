using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor.Tests {
	public class TestHelper {
		public object ExecuteScript(string source)
		{
			var lexer = new Lexer(source);
			var tokens = lexer.Tokenize();
			var parser = new Parser(tokens);
			var program = parser.Parse();
			var executor = new Executor();
			var result = executor.Execute(program);

			Assert.IsTrue(result.success, $"Script execution failed: {result.error?.message}");
			return result.result?.return_value;
		}
	}
}