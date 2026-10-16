using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UcmdHarness
{
    /// <summary>
    /// UCMD 解析工具。旧手写解析器与差分模式已移除（2026-08：legacy 本身带 bug，
    /// 作为参照系会锚定错误行为；行为回归由 Unity 侧 Executor 测试约束）。
    ///
    /// 用法：
    ///   UcmdHarness --dump <file.ucmd>       打印单文件解析结果（序列化 AST / 全部错误）
    ///   UcmdHarness --dump-corpus [dir]      打印 dir（默认 corpus/）下所有 .ucmd 的
    ///                                        解析结果，排序稳定、适合做前后 diff
    ///   UcmdHarness --extract <test.cs> <outdir>
    ///       从 NUnit 测试源码提取脚本字面量到 corpus 文件
    ///
    /// 语法变更工作流（替代旧差分验收）：改 .g4 / AntlrAstBuilder 前后各跑一次
    /// `dotnet run -- --dump-corpus > before.txt` / `after.txt`，diff 两份输出——
    /// 变化必须全部是"你想要的"，出现计划外的 accept/reject 翻转或 AST 差异即为回归。
    /// </summary>
    internal static partial class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine("usage: UcmdHarness --dump <file.ucmd|dir> | --dump-corpus [dir] | --extract <test.cs> <outdir>");
                return 2;
            }

            switch (args[0])
            {
                case "--dump":
                    return Dump(args[1], Console.Out);
                case "--dump-corpus":
                    return DumpCorpus(args.Length > 1 ? args[1] : "corpus");
                case "--extract":
                    return Extract(args[1], args[2]);
            }

            // 兼容旧用法：裸路径 = 逐个 dump
            var rc = 0;
            foreach (var arg in args)
            {
                if (Directory.Exists(arg))
                {
                    rc |= DumpCorpus(arg);
                }
                else
                {
                    rc |= Dump(arg, Console.Out);
                }
            }
            return rc == 0 ? 0 : 1;
        }

        /// <summary>打印单个脚本的解析结果：ACCEPT + 序列化 AST，或 REJECT + 全部错误。</summary>
        private static int Dump(string path, TextWriter writer)
        {
            var source = File.ReadAllText(path);
            var (program, errors) = AntlrDriver.Parse(source);

            if (errors.Count > 0)
            {
                writer.WriteLine($"REJECT {path}");
                foreach (var e in errors)
                    writer.WriteLine($"  error {e}");
                return 1;
            }

            writer.WriteLine($"ACCEPT {path}");
            writer.WriteLine(AstSerializer.Serialize(program));
            return 0;
        }

        /// <summary>
        /// 逐文件 dump 一个目录（排序稳定）。这是语法变更前后 diff 仪式的实现：
        /// 输出同时覆盖 accept/reject 翻转与 AST 结构差异两类回归。
        /// 注意：返回码只表示"存在 REJECT 用例"（corpus 本就含故意拒绝的用例），
        /// 语法验收看的是 diff 内容，不是返回码。
        /// </summary>
        private static int DumpCorpus(string dir)
        {
            if (!Directory.Exists(dir))
            {
                Console.Error.WriteLine($"directory not found: {dir}");
                return 2;
            }

            var rejected = 0;
            foreach (var f in Directory.GetFiles(dir, "*.ucmd", SearchOption.AllDirectories))
            {
                var rc = Dump(f, Console.Out);
                if (rc != 0) rejected++;
            }

            Console.Error.WriteLine($"dumped {Directory.GetFiles(dir, "*.ucmd", SearchOption.AllDirectories).Length} file(s), {rejected} rejected (rejects are expected for negative corpus cases)");
            return 0;
        }

        // ============================ corpus extraction ============================

        /// <summary>
        /// 从测试源文件提取脚本字面量：
        ///   new Lexer("...") / new Lexer(@"...") 和 var source = @"..." 块。
        /// （历史格式：提取目标曾是旧 Lexer 的构造调用；现在提取自 AntlrDriver 测试源，
        ///  模式保留以兼容既有测试文件的写法。）
        /// </summary>
        private static int Extract(string testFile, string outDir)
        {
            Directory.CreateDirectory(outDir);
            var text = File.ReadAllText(testFile);
            var baseName = Path.GetFileNameWithoutExtension(testFile);
            int count = 0;

            // Track the enclosing test method name for file naming.
            var methodMatches = Regex.Matches(text, @"public\s+void\s+(\w+)\s*\(");
            string MethodNameAt(int pos)
            {
                var name = "script";
                foreach (Match m in methodMatches)
                {
                    if (m.Index < pos) name = m.Groups[1].Value;
                    else break;
                }
                return name;
            }

            // 1) var source = @"..."; blocks (verbatim, may span lines)
            foreach (Match m in Regex.Matches(text, @"var\s+source\s*=\s*@""((?:[^""]|"""")*)""\s*;", RegexOptions.Singleline))
            {
                var script = m.Groups[1].Value.Replace("\"\"", "\"");
                WriteCorpusFile(outDir, baseName, ++count, MethodNameAt(m.Index), script);
            }

            // 2) new Lexer("...") with a regular string literal (single-line content)
            foreach (Match m in Regex.Matches(text, @"new\s+Lexer\(\s*""((?:\\.|[^""\\])*)""\s*\)"))
            {
                var script = UnescapeCSharp(m.Groups[1].Value);
                WriteCorpusFile(outDir, baseName, ++count, MethodNameAt(m.Index), script);
            }

            // 3) new Lexer(@"...") with a verbatim string literal
            foreach (Match m in Regex.Matches(text, @"new\s+Lexer\(\s*@""((?:[^""]|"""")*)""\s*\)", RegexOptions.Singleline))
            {
                var script = m.Groups[1].Value.Replace("\"\"", "\"");
                WriteCorpusFile(outDir, baseName, ++count, MethodNameAt(m.Index), script);
            }

            Console.WriteLine($"extracted {count} script(s) from {testFile} -> {outDir}");
            return 0;
        }

        private static void WriteCorpusFile(string outDir, string baseName, int index, string methodName, string script)
        {
            var file = Path.Combine(outDir, $"{baseName}.{index:000}.{methodName}.ucmd");
            File.WriteAllText(file, script);
        }

        private static string UnescapeCSharp(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char e = s[++i];
                    sb.Append(e switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'r' => '\r',
                        '\\' => '\\',
                        '"' => '"',
                        '\'' => '\'',
                        '0' => '\0',
                        _ => e
                    });
                }
                else
                {
                    sb.Append(s[i]);
                }
            }
            return sb.ToString();
        }
    }
}
