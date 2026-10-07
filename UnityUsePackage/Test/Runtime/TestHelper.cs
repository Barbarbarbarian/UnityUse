#nullable enable
using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.Test {
	public class TestHelper {
		public object? ExecuteScript(string source)
		{
			return ExecuteScript(source, configureContext: null);
		}

		public object? ExecuteScript(string source, Action<ExecutionContext>? configureContext)
		{
			// ANTLR 解析（2026-08 起唯一前端；旧手写解析器及其差分断言已移除，
			// 解析回归靠 harness 的 dump-diff 仪式，见 AGENTS.md 工作流）
			var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(source);
			if (errors.Count > 0) {
				Assert.Fail($"parse error: {errors[0]}");
			}

			var executor = new Executor();
			if (configureContext != null) {
				// 经 OnContextInitialized 钩子注入（Editor 层注入 ExecutorSettings 的同一通道）；
				// 订阅须在 Execute 之前、用毕清理，避免泄漏到后续测试
				ExecutorBase.OnContextInitialized = configureContext;
			}
			try {
				var result = executor.Execute(program!);
				if (!result.success) {
					ScriptError? error = result.error;
					if (error == null) {
						throw new Exception("Script Have Errors but not Has ScriptError Object in the result.");
					}
					throw new ScriptRuntimeException(error.line, error.column, error.message);
				}
				// 脚本可以没有 return(或 return null),null 是合法返回值——签名与事实一致
				return result.result?.return_value;
			}
			finally {
				if (configureContext != null) {
					ExecutorBase.OnContextInitialized = null;
				}
			}
		}
	}
}
