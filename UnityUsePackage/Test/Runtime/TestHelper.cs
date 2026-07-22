#nullable enable
using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.Test {
	public class TestHelper {
		public object ExecuteScript(string source)
		{
			// 1) 旧手写解析器（参照实现，保留原有失败语义）
			var lexer = new Lexer(source);
			var tokens = lexer.Tokenize();
			var parser = new Parser(tokens);
			var legacyProgram = parser.Parse();

			// 2) ANTLR 解析器：必须同样接受，且产出结构完全一致的 AST
			var (antlrProgram, antlrErrors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(source);
			if (antlrErrors.Count > 0) {
				Assert.Fail($"ANTLR parser rejected a legacy-valid script: {antlrErrors[0]}");
			}
			var diff = AstSerializer.FindFirstDifference(legacyProgram, antlrProgram);
			if (diff != null) {
				Assert.Fail($"AST mismatch between legacy and ANTLR parsers: {diff}");
			}

			// 3) 执行 ANTLR 产出的 AST，让全部 Executor 测试覆盖 ANTLR→Executor 路径
			var executor = new Executor();
			var result = executor.Execute(antlrProgram!);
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
