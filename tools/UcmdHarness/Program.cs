using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityUse.ScriptExecutor;

namespace UcmdHarness
{
    /// <summary>
    /// Differential test harness: parses UCMD sources with the legacy hand-written
    /// parser and the ANTLR-generated parser + AntlrAstBuilder, comparing results.
    ///
    /// Usage:
    ///   UcmdHarness <file.ucmd|dir> ...   differential comparison (default)
    ///   UcmdHarness --dump <file>          print legacy-parser AST serialization
    ///   UcmdHarness --dump-antlr <file>    print ANTLR-parser AST serialization
    ///   UcmdHarness --extract <test.cs> <outdir>
    ///       extract script string literals from NUnit test sources into corpus files
    ///
    /// Exit code: 0 when all compared inputs agree (accept/reject parity AND
    /// structural AST equality on accepted inputs). Rejected inputs additionally
    /// compare first-error line/column, reported as a warning metric.
    /// </summary>
    internal static partial class Program
    {
        private static int _total;
        private static int _acceptBoth;
        private static int _rejectBoth;
        private static int _rejectPosMatch;
        private static int _rejectPosMismatch;
        private static int _relaxed;
        private static int _failed;

        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine("usage: UcmdHarness [--dump|--dump-antlr|--extract] <file.ucmd|dir> ...");
                return 2;
            }

            switch (args[0])
            {
                case "--dump":
                    return Dump(args[1], useAntlr: false);
                case "--dump-antlr":
                    return Dump(args[1], useAntlr: true);
                case "--extract":
                    return Extract(args[1], args[2]);
            }

            foreach (var arg in args)
            {
                if (Directory.Exists(arg))
                {
                    foreach (var f in Directory.GetFiles(arg, "*.ucmd", SearchOption.AllDirectories))
                    {
                        RunDiff(f);
                    }
                }
                else
                {
                    RunDiff(arg);
                }
            }

            Console.WriteLine();
            Console.WriteLine($"total={_total} accept_both={_acceptBoth} reject_both={_rejectBoth} " +
                              $"reject_pos_match={_rejectPosMatch} reject_pos_mismatch={_rejectPosMismatch} " +
                              $"relaxed={_relaxed} FAILED={_failed}");
            return _failed == 0 ? 0 : 1;
        }

        private static void RunDiff(string path)
        {
            _total++;
            var source = File.ReadAllText(path);

            bool legacyOk;
            UnityUse.ScriptExecutor.Ast.Program? legacyProgram = null;
            List<UnityUse.ScriptExecutor.Models.ScriptParseError> legacyErrors;
            try
            {
                (legacyProgram, legacyErrors) = ParseLegacy(source);
                legacyOk = legacyErrors.Count == 0;
            }
            catch (Exception ex)
            {
                legacyOk = false;
                legacyErrors = new List<UnityUse.ScriptExecutor.Models.ScriptParseError>
                {
                    new UnityUse.ScriptExecutor.Models.ScriptParseError { line = 0, column = 0, message = ex.GetType().Name + ": " + ex.Message }
                };
            }

            var (antlrProgram, antlrErrors) = AntlrDriver.Parse(source);
            bool antlrOk = antlrErrors.Count == 0;

            if (legacyOk != antlrOk)
            {
                // Intentional relaxations: corpus/relaxed/ contains cases where the ANTLR
                // parser deliberately accepts what the legacy parser rejects (see tools/antlr/RELAXATIONS.md).
                bool isRelaxedCase = path.Replace('\\', '/').Contains("/relaxed/");
                if (isRelaxedCase && !legacyOk && antlrOk)
                {
                    _relaxed++;
                    Console.WriteLine($"[RELAXED] {path} (legacy rejects, antlr accepts — intentional)");
                    return;
                }

                _failed++;
                Console.WriteLine($"[PARITY-FAIL] {path}: legacy={(legacyOk ? "accept" : "reject")} antlr={(antlrOk ? "accept" : "reject")}");
                if (!legacyOk) Console.WriteLine($"    legacy first error: L{legacyErrors[0].line}:{legacyErrors[0].column} {legacyErrors[0].message}");
                if (!antlrOk) Console.WriteLine($"    antlr  first error: L{antlrErrors[0].Line}:{antlrErrors[0].Column} {antlrErrors[0].Message}");
                return;
            }

            if (legacyOk)
            {
                _acceptBoth++;
                var diff = AstSerializer.FindFirstDifference(legacyProgram, antlrProgram);
                if (diff != null)
                {
                    _failed++;
                    Console.WriteLine($"[AST-DIFF] {path}: {diff}");
                }
                else
                {
                    Console.WriteLine($"[OK] {path}");
                }
            }
            else
            {
                _rejectBoth++;
                var le = legacyErrors[0];
                var ae = antlrErrors[0];
                if (le.line == ae.Line && le.column == ae.Column)
                {
                    _rejectPosMatch++;
                    Console.WriteLine($"[REJECT-OK] {path} (both reject at L{le.line}:{le.column})");
                }
                else
                {
                    _rejectPosMismatch++;
                    Console.WriteLine($"[REJECT-pos] {path} (legacy L{le.line}:{le.column} \"{le.message}\" | antlr L{ae.Line}:{ae.Column} \"{ae.Message}\")");
                    if (Environment.GetEnvironmentVariable("UCMD_HARNESS_VERBOSE") == "1")
                    {
                        foreach (var e in antlrErrors) Console.WriteLine($"      antlr error: {e}");
                        foreach (var e in legacyErrors) Console.WriteLine($"      legacy error: L{e.line}:{e.column} {e.message}");
                    }
                }
            }
        }

        private static int Dump(string path, bool useAntlr)
        {
            var source = File.ReadAllText(path);
            if (useAntlr)
            {
                var (program, errors) = AntlrDriver.Parse(source);
                if (errors.Count > 0)
                {
                    foreach (var e in errors) Console.WriteLine($"error {e}");
                    return 1;
                }
                Console.WriteLine(AstSerializer.Serialize(program));
                return 0;
            }

            var (legacyProgram, legacyErrors) = ParseLegacy(source);
            if (legacyErrors.Count > 0)
            {
                foreach (var e in legacyErrors) Console.WriteLine($"error L{e.line}:{e.column} {e.message}");
                return 1;
            }
            Console.WriteLine(AstSerializer.Serialize(legacyProgram));
            return 0;
        }

        internal static (UnityUse.ScriptExecutor.Ast.Program? program, List<UnityUse.ScriptExecutor.Models.ScriptParseError> errors) ParseLegacy(string source)
        {
            var tokens = new Lexer(source).Tokenize();
            var parser = new Parser(tokens);
            var result = parser.ParseWithErrors();
            return (result.HasErrors ? null : result.Program, result.Errors);
        }

        // ============================ corpus extraction ============================

        /// <summary>
        /// Extracts script literals from a test source file:
        ///   new Lexer("...") / new Lexer(@"...") and var source = @"..." blocks.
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
