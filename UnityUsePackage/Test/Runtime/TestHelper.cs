using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;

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
			if (!result.success) {
				ScriptError error = result.error;
				if (error == null) {
					throw new Exception("Script Have Errors but not Has ScriptError Object in the result.");
				}
				throw new ScriptRuntimeException(error.line,  error.column, error.message);
			}
			return result.result?.return_value;
		}
	}
}