using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// 程序集编译错误台账（D9 假绿防线，2026-10-30 评测）：Bee 编译的测试程序集挂掉时
    /// TestRunner 根本看不见它——run_tests 跑出 total:0 的"全绿"、scan_test 静默缺失，
    /// 三层信号集体指向"一切正常"（真实事故：AtomViz.Tests 编译失败被当测试全绿）。
    /// 本台账订阅 assemblyCompilationFinished 把 error 级消息记入 SessionState
    /// （跨域重载存活），成功编译清除；run_tests/scan_test 启动前查询，把
    /// "没编出来"从假绿里捞出来大声报错。
    /// </summary>
    [InitializeOnLoad]
    public static class CompileErrorLedger
    {
        private const string ListKey = "UnityUse.CompileErrors.Assemblies";
        private const string PerAsmPrefix = "UnityUse.CompileErrors.Asm.";

        static CompileErrorLedger()
        {
            // 子进程（AssetImportWorker / batchmode）不订阅，避免与主进程竞争
            if (UnityUse.Editor.Utils.SessionInfo.IsSubprocess()) return;

            CompilationPipeline.assemblyCompilationFinished -= Handle;
            CompilationPipeline.assemblyCompilationFinished += Handle;
        }

        private static void Handle(string assemblyName, CompilerMessage[] messages)
        {
            var errors = messages?.Where(m => m.type == CompilerMessageType.Error).ToList() ?? new();
            // 事件实参是 dll 路径形态（"Library/ScriptAssemblies/Foo.dll"），台账统一存裸程序集名
            var name = NormalizeAssemblyName(assemblyName);
            if (errors.Count > 0) Record(name, errors.Count, Sanitize(errors[0].message));
            else Clear(name);
        }

        private static string NormalizeAssemblyName(string s)
        {
            var slash = s.LastIndexOf('/');
            var file = slash >= 0 ? s[(slash + 1)..] : s;
            return file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? file[..^4] : s;
        }

        /// <summary>记录一个程序集的编译错误（测试可直调注入）。</summary>
        internal static void Record(string assemblyName, int count, string firstMessage)
        {
            SessionState.SetString(PerAsmPrefix + assemblyName, count + "\n" + firstMessage);
            var names = ReadList();
            if (!names.Contains(assemblyName)) { names.Add(assemblyName); WriteList(names); }
        }

        /// <summary>清除一个程序集的记录（编译成功或测试注入清理）。</summary>
        internal static void Clear(string assemblyName)
        {
            // SessionState 没有 ContainsKey——用 GetString 默认值探测存在性
            if (SessionState.GetString(PerAsmPrefix + assemblyName, "").Length == 0 &&
                !ReadList().Contains(assemblyName)) return;
            SessionState.EraseString(PerAsmPrefix + assemblyName);
            var names = ReadList();
            names.Remove(assemblyName);
            WriteList(names);
        }

        /// <summary>查询程序集是否有编译错误记录。</summary>
        public static bool TryGet(string assemblyName, out int errorCount, out string firstMessage)
        {
            errorCount = 0;
            firstMessage = "";
            var raw = SessionState.GetString(PerAsmPrefix + assemblyName, "");
            if (raw.Length == 0) return false;
            var nl = raw.IndexOf('\n');
            if (nl < 0) return false;
            errorCount = int.TryParse(raw[..nl], out var n) ? n : 1;
            firstMessage = raw[(nl + 1)..];
            return true;
        }

        /// <summary>当前会话中有编译错误记录的全部程序集名。</summary>
        public static List<string> AssembliesWithErrors() => ReadList();

        private static List<string> ReadList()
        {
            var raw = SessionState.GetString(ListKey, "");
            return string.IsNullOrEmpty(raw) ? new() : raw.Split('\n').Where(s => s.Length > 0).ToList();
        }

        private static void WriteList(List<string> names) => SessionState.SetString(ListKey, string.Join("\n", names));

        private static string Sanitize(string message) => message.Replace('\n', ' ').Replace('\r', ' ');
    }
}
