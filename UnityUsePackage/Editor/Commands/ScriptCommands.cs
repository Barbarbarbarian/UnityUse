#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityUse.Editor;
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;
using UnityUse.ScriptExecutor.Ast;
using Newtonsoft.Json.Linq;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 脚本执行命令入口
    /// </summary>
    internal static class ScriptCommands
    {
        // C# 上下文关键字（2026-10-25 提示批次）：await/async/yield 不是 UCMD 关键字
        //（合法标识符，与 C# 一致），但事故形态（await Foo() / async 修饰 / yield return）
        // 解析必败——仅在解析失败分支匹配追加，合法标识符用法不会到达那里
        private static readonly System.Text.RegularExpressions.Regex AwaitRegex =
            new System.Text.RegularExpressions.Regex(@"\bawait\b",
                System.Text.RegularExpressions.RegexOptions.Compiled);

        private static readonly System.Text.RegularExpressions.Regex YieldIteratorRegex =
            new System.Text.RegularExpressions.Regex(@"\byield\s+(?:return|break)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled);

        private static readonly System.Text.RegularExpressions.Regex AsyncModifierRegex =
            new System.Text.RegularExpressions.Regex(@"\basync\b",
                System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>
        /// 执行脚本命令（文件形态）
        /// </summary>
        public static ExecuteScriptResult ExecuteScript(string? parametersJson)
        {
            string? contextObjectPath = null;
            string? scriptPath = null;
            Dictionary<string, object>? args = null;
            string? argsError = null;
            bool deleteOnSuccess = false;
            string? resolvedScriptPath = null;  // 解析后的完整路径（用于删除）

            // 解析参数
            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var jObj = JObject.Parse(parametersJson!);

                    // 提取基本字段
                    contextObjectPath = jObj["context_object_path"]?.ToString();
                    scriptPath = jObj["script_path"]?.ToString();
                    deleteOnSuccess = jObj["delete_on_success"]?.Value<bool>() ?? false;

                    // 解析 args 参数（形态错误显式失败，不静默回落默认值——见 ParseArgsToken）
                    (args, argsError) = ParseArgsToken(jObj["args"]);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[ScriptExecutor] Failed to parse parameters: {ex.Message}");
                }
            }

            var result = new ExecuteScriptResult { success = true };

            if (argsError != null)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError { message = argsError }
                };
                LogScriptFailure(result);
                return result;
            }

            // script_path 是必需的
            if (string.IsNullOrWhiteSpace(scriptPath))
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError { message = "script_path is required" }
                };
                LogScriptFailure(result);
                return result;
            }

            // 从文件加载脚本
            string script;
            try
            {
                resolvedScriptPath = ResolveScriptPath(scriptPath!);
                script = LoadScriptFromFile(scriptPath!);
            }
            catch (Exception ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError { message = $"Failed to load script file: {ex.Message}" }
                };
                LogScriptFailure(result);
                return result;
            }

            // delete_on_success 收紧(2026-10 P1-1):只删工程内的 .ucmd 脚本。
            // 不限扩展名时它就是"点名删任意文件"原语(Assets 资产、工程外文件都行);
            // 非 .ucmd 文件请 agent 用自己的文件工具删——那样操作对用户可见。
            if (deleteOnSuccess && !resolvedScriptPath!.EndsWith(".ucmd", StringComparison.OrdinalIgnoreCase))
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError
                    {
                        message =
                            "delete_on_success only removes '*.ucmd' script files inside the project " +
                            $"(got '{Path.GetFileName(resolvedScriptPath)}'). Delete other files with your " +
                            "own file tools so the action stays visible to the user."
                    }
                };
                LogScriptFailure(result);
                return result;
            }

            result = ExecuteScriptCore(script, contextObjectPath, args);
            result.script_path = scriptPath;  // 记录脚本路径

            // 成功后删除临时脚本文件
            if (result.success && deleteOnSuccess && !string.IsNullOrEmpty(resolvedScriptPath))
            {
                try
                {
                    File.Delete(resolvedScriptPath);
                    Debug.Log($"[ScriptExecutor] Deleted temporary script: {resolvedScriptPath}");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[ScriptExecutor] Failed to delete temporary script: {ex.Message}");
                }
            }

            // 脚本执行失败时，将脚本复制到 Temp 目录。
            // 2026-10-30 消费侧复盘：此前只有 Debug.Log（agent 常漏看），且命名/覆盖语义与
            // 内联失败的 last_error_code.ucmd 不一致（那边固定名恒在、这边按名覆盖）——
            // 补 llm_hint 显式说明语义，"这次还在不在"不再靠猜
            if (!result.success && !string.IsNullOrEmpty(resolvedScriptPath) && File.Exists(resolvedScriptPath))
            {
                try
                {
                    CopyFailedScriptToTemp(resolvedScriptPath);
                    result.llm_hints.Add(new LlmHint
                    {
                        code = "SCRIPT_COPIED_TO_TEMP",
                        message = $"The failing script was copied to 'Temp/ERROR_{Path.GetFileNameWithoutExtension(resolvedScriptPath)}.ucmd' " +
                                  "(per-script name, each failure of the SAME script overwrites it).",
                        suggestion = "The ORIGINAL script file is untouched — edit the original directly and re-run; " +
                                     "the Temp copy is only a snapshot of the failing version (useful if you already " +
                                     "rewrote the original and want to diff what failed)."
                    });
                }
                catch (Exception copyEx)
                {
                    Debug.LogWarning($"[ScriptExecutor] Failed to copy error script to Temp: {copyEx.Message}");
                }
            }

            return result;
        }

        /// <summary>
        /// 执行内联代码命令（2026-10）：与 execute_script 同一执行器与语义——相同的对象上限、
        /// 相同的 PARTIAL_RESULTS 提示、相同的错误格式（行号/列相对<b>传入代码</b>计算）。
        /// 差异只在载荷：code 直接送字符串，不经文件系统——无路径沙箱、无 --delete-on-success、
        /// 失败也不落 Temp 副本。审计线：内联模式没有磁盘 trail，执行前把代码回显到 Unity
        /// console（成功/失败都回显，超长截断 ~500 字符）。
        /// </summary>
        public static ExecuteScriptResult ExecuteCode(string? parametersJson)
        {
            string? contextObjectPath = null;
            string? code = null;
            Dictionary<string, object>? args = null;
            string? argsError = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var jObj = JObject.Parse(parametersJson!);
                    contextObjectPath = jObj["context_object_path"]?.ToString();
                    code = jObj["code"]?.ToString();
                    (args, argsError) = ParseArgsToken(jObj["args"]);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[ScriptExecutor] Failed to parse parameters: {ex.Message}");
                }
            }

            var result = new ExecuteScriptResult { success = true };

            if (argsError != null)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError { message = argsError }
                };
                LogScriptFailure(result);
                return result;
            }

            if (string.IsNullOrEmpty(code))
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError { message = "code is required" }
                };
                LogScriptFailure(result);
                return result;
            }

            // 审计回显：console 是内联代码唯一的审计线（execute_script 的磁盘路径 + Temp 副本都没有）
            Debug.Log($"[UCMD] execute_code ({code!.Length} chars):\n{EchoTruncate(code)}");

            result = ExecuteScriptCore(code, contextObjectPath, args);

            // 失败转储（2026-10）：把出错的代码原样落到 Temp/last_error_code.ucmd（每次失败覆盖），
            // 并以 llm_hint 告知路径。提示语按撕裂特征分岔（2026-10-30 消费侧复盘）：
            // --code 失败的主因是 shell 转义撕裂（转储里是残骸，改了也没用、重发再碎一次），
            // 此时的正确指引是换传输方式而非"编辑转储再跑"；真代码错误才走编辑重跑路径
            if (!result.success)
            {
                try
                {
                    DumpFailedCodeToTemp(code);
                    Debug.Log("[ScriptExecutor] Dumped failed inline code to: Temp/last_error_code.ucmd");
                    result.llm_hints.Add(LooksShellShredded(code)
                        ? ShreddedDumpHint()
                        : EditableDumpHint());
                }
                catch (Exception dumpEx)
                {
                    Debug.LogWarning($"[ScriptExecutor] Failed to dump inline code to Temp: {dumpEx.Message}");
                }
            }

            // NU-155：大内联代码的传输成本提示。失败重试会把整段代码重新计入输出 token
            //（run3n 实测：~2750 行内联失败 5 次，缓存放大后整轮 token 近翻倍）——文件形式
            // 重试只重发路径。成功时同样提示：下一个同类脚本别再内联
            if (code.Length > LargeInlineCodeChars)
                result.llm_hints.Add(LargeInlineCodeHint());

            return result;
        }

        /// <summary>NU-155 阈值：超过即挂 LARGE_INLINE_CODE 提示（8KB ≈ 数百行 UCMD）。</summary>
        private const int LargeInlineCodeChars = 8 * 1024;

        private static LlmHint LargeInlineCodeHint() => new()
        {
            code = "LARGE_INLINE_CODE",
            message = $"This inline code exceeds {LargeInlineCodeChars} characters — every retry of this " +
                      "execute_code call re-sends (and re-bills) the full text as output tokens.",
            suggestion = "Write it to a .ucmd file and run execute_script instead: retries then re-send only " +
                         "the path, and the script survives for editing/reuse. A failed call already dumped " +
                         "the code to Temp/last_error_code.ucmd — that file is the ready-made starting point."
        };

        /// <summary>
        /// 高置信 shell 撕裂特征（2026-10-30 消费侧复盘）：双引号数量为奇——合法 UCMD 的
        /// 引号（含插值字符串内嵌）几乎必然成对，奇数意味着有引号被传输层吃掉。
        /// 只用于切换提示语措辞，不改任何行为：误报的代价只是给了一条仍属合理的建议。
        /// </summary>
        internal static bool LooksShellShredded(string code)
        {
            var quotes = 0;
            foreach (var ch in code)
                if (ch == '"') quotes++;
            return quotes % 2 != 0;
        }

        private static LlmHint EditableDumpHint() => new()
        {
            code = "CODE_DUMPED_TO_FILE",
            message = "The failing inline code was dumped to 'Temp/last_error_code.ucmd' " +
                      "(relative to the connected project root; fixed name, each failure OVERWRITES it).",
            suggestion = "Edit just the failing part in that file, then re-run it with " +
                         "execute_script Temp/last_error_code.ucmd (re-pass --args if the code " +
                         "declares @param parameters) — no need to resend the whole code. If you keep " +
                         "hitting shell-escaping errors with --code, prefer writing the script to a " +
                         "file and passing its path, or use --code-b64 / execute_stdin."
        };

        private static LlmHint ShreddedDumpHint() => new()
        {
            code = "CODE_DUMPED_TO_FILE",
            message = "The code AS RECEIVED was dumped to 'Temp/last_error_code.ucmd' — it looks " +
                      "SHELL-SHREDDED (unbalanced quotes), so the dump probably holds transport " +
                      "wreckage, not your intended code.",
            suggestion = "Most likely the error is in TRANSPORT, not the code — editing the dump won't help " +
                         "and resending via --code will shred it again. Switch transport: --code-b64 (base64 " +
                         "of the exact source), pipe via execute_stdin, or write a file and execute_script it. " +
                         "Before deciding: READ the dump — a legal '\"' char literal or a quote inside a comment " +
                         "also trips this check; if your code arrived intact, treat it as a normal failure dump " +
                         "and edit it as usual."
        };

        /// <summary>
        /// 把失败的内联代码写到工程 Temp/last_error_code.ucmd（固定名，每次失败覆盖——
        /// "最近一次出错代码"语义）。Temp/ 为 Unity 生命周期目录（不导入、可随时清）。
        /// </summary>
        private static void DumpFailedCodeToTemp(string code)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName
                              ?? throw new InvalidOperationException("Cannot determine project root (Application.dataPath has no parent)");
            var tempDir = Path.Combine(projectRoot, "Temp");
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "last_error_code.ucmd"), code);
        }

        /// <summary>
        /// PARTIAL_RESULTS 的未保存场景附注（2026-10 D9 配套）：场景 dirty（有未保存修改）时追加
        /// 一句落盘指引。保存的正确姿势是显式路径 SaveScene——SaveOpenScenes 对无标题场景会弹
        /// 阻塞式另存为（RuntimeTypeGuard.ThrowIfSceneSaveWouldOpenModal 已拦，这里做的是失败
        /// 提示里的事前教学）。不 dirty 则为空串，提示保持原样。
        /// </summary>
        private static string SceneUnsavedChangesNote()
        {
            // 场景枚举走运行时侧 SceneManager（两程序集均引用不到 UnityEditor.SceneManagerModule；
            // 编辑器下枚举同一份场景状态，isDirty/path 均可得）
            var count = UnityEngine.SceneManagement.SceneManager.sceneCount;
            for (var i = 0; i < count; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isDirty) continue;

                return scene.path == ""
                    ? " NOTE: the untitled scene '" + scene.name + "' has unsaved changes (path == \"\" — never " +
                      "saved). To persist them save explicitly: EditorSceneManager.SaveScene(scene, \"Assets/Scenes/" +
                      scene.name + ".unity\")."
                    : " NOTE: scene '" + scene.path + "' has unsaved changes. To persist them: " +
                      "EditorSceneManager.SaveScene(scene, \"" + scene.path + "\").";
            }
            return "";
        }

        /// <summary>console 审计回显截断：~500 字符，注明总长（全文在发送方手里）。</summary>
        private static string EchoTruncate(string code) =>
            code.Length <= 500 ? code : code.Substring(0, 500) + $"\n... (echo truncated, {code.Length} chars total)";

        /// <summary>
        /// 文件形态与内联形态的共享执行核心：字符串进 → ExecuteScriptResult 出。
        /// llm_hints → 参数注入 → ANTLR 解析 → 安全检查 → 执行（含 Unity console 错误捕获）→
        /// 结果组装（含 PARTIAL_RESULTS 提示）。调用方负责文件相关的装载/删除/Temp 副本
        /// 与内联形态的审计回显。
        /// </summary>
        private static ExecuteScriptResult ExecuteScriptCore(string script, string? contextObjectPath, Dictionary<string, object>? args)
        {
            var result = new ExecuteScriptResult { success = true };
            // 参数注入会改写 script；行号换算与代码上下文渲染都要调用方传入的原始文本
            var originalScript = script;
            // @param 注入前导的行数。> 0 时执行器给出的一切行号都是注入后脚本的坐标
            int lineOffset = 0;

            // LLM 提示检查(检查常见错误模式)——无论成功/失败/语法错误都返回,
            // 语法错误时 LLM 最需要这些提示,因此必须在任何提前 return 之前填充
            result.llm_hints = LlmHintChecker.Check(script);

            try
            {
                // 注入参数变量（包含默认值处理）。放在 try 内：注入失败时变成结构化脚本错误，
                // 而不是逃逸成 CommandHandler 的泛化 "Handler error"。
                (script, lineOffset) = InjectParameters(script, args ?? new Dictionary<string, object>());
                result.line_offset = lineOffset;  // 记录行号偏移量供调用者使用（返回前由 RemapLinesToSource 归零）

                Program program;

                // 1-2. ANTLR 词法/语法分析（收集所有错误；2026-08 起唯一前端）
                var (antlrProgram, antlrErrors) = Antlr.AntlrDriver.Parse(script);

                if (antlrErrors.Count > 0)
                {
                    result.success = false;
                    result.errors = new List<ExecuteScriptError>();
                    foreach (var err in antlrErrors)
                    {
                        result.errors.Add(new ExecuteScriptError
                        {
                            line = err.Line,
                            column = err.Column,
                            message = err.Message
                        });
                    }
                    // LAMBDA_SYNTAX / SWITCH_EXPRESSION 定向提示已退役（2026-10 T2 批次）：
                    // 语句体 lambda 与 switch 表达式均已合法，两提示文案（"不支持"）对合法
                    // 脚本为假——解析失败路径不再需要专门的 =>/switch { 指路
                    // C# 异步/迭代器事故形态（2026-10-25）：解析必败，定向提示指路
                    //（词本身是合法标识符——await/async/yield 的标识符用法不会解析失败）
                    if (AwaitRegex.IsMatch(script))
                        result.llm_hints.Add(LlmHintChecker.AwaitSyntaxHint());
                    if (YieldIteratorRegex.IsMatch(script))
                        result.llm_hints.Add(LlmHintChecker.YieldSyntaxHint());
                    if (AsyncModifierRegex.IsMatch(script))
                        result.llm_hints.Add(LlmHintChecker.AsyncSyntaxHint());
                    // 命名参数事故形态（2026-11-25 NU-71 裁决②尾巴）：Foo(x: 1) 解析必败，
                    // 1.0 冻结"不支持"。与上面三个词形提示不同：冒号形态需掩码匹配
                    //（字面量里的 "time: 5" 不得触发），判定收在 LlmHintChecker.HasNamedArgumentCall
                    if (LlmHintChecker.HasNamedArgumentCall(script))
                        result.llm_hints.Add(LlmHintChecker.NamedArgumentsHint());
                    // 未闭合字符串（NU-99）：报错本身只说"哪里没闭合"，这里补上反误判信息
                    //（语句可以跨行、字符串里的换行怎么写）。插在最前——它是本次失败的直接
                    // 原因，其余源码级提示只是一般性模式警告
                    if (antlrErrors.Any(e => e.UnterminatedString))
                        result.llm_hints.Insert(0, LlmHintChecker.UnterminatedStringHint());
                    // 多字符 char 字面量（NU-109）：'ab' 碎片化后语法层只报裸 Unexpected token，
                    // 定向报错已换掉级联，这里补"用字符串写 <$ 这类多字符文本"的指路（插最前，
                    // 它是本次失败的直接原因）
                    if (antlrErrors.Any(e => e.MultiCharLiteral))
                        result.llm_hints.Insert(0, LlmHintChecker.MultiCharLiteralHint());
                    // 数组泛型实参（NU-123）：解析失败且源码含该形状时给定向提示，并抑制
                    // 该场景的 LINQ_MISSING_USING presence 误报（脚本没有任何 LINQ 调用也挂）
                    LlmHintChecker.ApplyArrayGenericArgumentHint(result.llm_hints, script);
                    return result;
                }

                // 编译期降级备注并入 llm_hints:catch/throw 丢弃只进 Unity 控制台时,
                // 只看结果的 agent 会误以为自己的 catch 生效了
                foreach (var hint in LlmHintChecker.FromCompilerNotes(antlrProgram!))
                    result.llm_hints.Add(hint);

                program = antlrProgram!;

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(program);

                // 4. 执行
                // 捕获执行窗口内 Unity 内部 API（如 PrefabUtility.SaveAsPrefabAsset）打的
                // LogError/Exception——这些不抛异常、不影响 success，但意味着 Unity 拒绝了操作。
                // 没有这一层，agent 会看到 success=true 误以为保存成功。
                // NU-121：Warning 同窗捕获——失败的真实原因可能只以 Warning 记录
                //（TMP 3.0.7 CreateFontAsset 失败时先 LogWarning 再 return null），
                // 失败输出此前只回显 Error，agent 只能靠 get_logs --level=warning 盲查
                var capturedUnityErrors = new List<string>();
                var capturedUnityWarnings = new List<string>();
                void CaptureUnityLog(string condition, string stackTrace, LogType type)
                {
                    if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                    {
                        capturedUnityErrors.Add(condition);
                    }
                    else if (type == LogType.Warning)
                    {
                        capturedUnityWarnings.Add(condition);
                    }
                }
                Application.logMessageReceived += CaptureUnityLog;

                ScriptResult scriptResult;
                Executor executor;
                PropUtils.BeginPlayWriteCapture();
                PersistentWriteTracker.BeginCapture();
                try
                {
                    executor = new Executor();
                    scriptResult = executor.Execute(program, script, contextObjectPath);
                }
                finally
                {
                    Application.logMessageReceived -= CaptureUnityLog;
                    if (PropUtils.ConsumePlaySceneWrite())
                    {
                        result.play_session_only = true;
                        result.persistence_note = "This change affects only the current Play session. It is not saved to the scene asset and will be discarded when Play mode exits. To persist, exit Play, apply the change, and save the scene.";
                    }
                }

                // NU-148（atp2-fx 第 3 诉求）：持久资产被裸反射写过（绕过 SerializedObject
                // 的自动标脏）——SaveAssets 对未标脏对象静默跳过，agent 只看响应会以为
                // 已存上。纯披露（失败路径同样适用：写了没标脏的资产照样不落盘）
                var persistentWrites = PersistentWriteTracker.Consume();
                if (persistentWrites.Count > 0)
                {
                    const int listCap = 5;
                    var listText = string.Join(", ",
                        System.Linq.Enumerable.Range(0, System.Math.Min(listCap, persistentWrites.Count))
                            .Select(i => $"'{persistentWrites[i].name}' ({persistentWrites[i].GetType().Name})"));
                    if (persistentWrites.Count > listCap) listText += $", (+{persistentWrites.Count - listCap} more)";
                    result.llm_hints.Add(new LlmHint
                    {
                        code = "PERSISTENT_WRITE_NOT_DIRTIED",
                        message = $"{persistentWrites.Count} persistent asset object(s) were modified by this script through " +
                                  $"plain reflection (not the SerializedObject channel): {listText}. " +
                                  "AssetDatabase.SaveAssets() silently skips objects that are not dirty, so these " +
                                  "changes will NOT persist unless each object is marked dirty first.",
                        suggestion = "Call EditorUtility.SetDirty(obj) on every modified object before " +
                                     "AssetDatabase.SaveAssets(), or write these fields through " +
                                     "PropUtils.SetProperty / SetProperties (they go through SerializedObject and " +
                                     "mark dirty automatically)."
                    });
                }

                // 运行期 hints（2026-10-12）：GameObject.Find 实际落空等只有执行时才知道的
                // 提示，从执行上下文汇入结果 llm_hints——与源码级提示同通道同渲染
                if (executor.LastContext?.RuntimeHints.Count > 0)
                {
                    result.llm_hints.AddRange(executor.LastContext.RuntimeHints);
                }

                // 5. 返回结果
                result.success = scriptResult.success;
                result.data = scriptResult.result;

                // 把 Unity Console 错误挂到结果数据，让调用方得知 Unity 拒绝了操作
                if (scriptResult.result != null && capturedUnityErrors.Count > 0)
                {
                    scriptResult.result.unity_console_errors = AggregateConsoleErrors(capturedUnityErrors);
                    // 有 Unity 错误但脚本逻辑没报错时，仍然保留 success=true（脚本本身确实跑完了），
                    // 但通过 unity_console_errors 字段把信息暴露给调用方，由 CLI/agent 决定如何处理。
                    // 不强行改 success 是为了不破坏"脚本异常 vs Unity 拒绝"的语义区分。
                }

                if (scriptResult.error != null)
                {
                    result.errors = new List<ExecuteScriptError>
                    {
                        new ExecuteScriptError
                        {
                            line = scriptResult.error.line,
                            column = scriptResult.error.column,
                            message = scriptResult.error.message,
                            code = scriptResult.error.code,
                            stack_trace = scriptResult.error.stack_trace,
                            variable_dump = scriptResult.error.variable_dump
                        }
                    };
                }

                // 运行期失败（含超时）：执行已开始、无回滚承诺——提醒 agent 检查并按需清理部分成果。
                // 解析错误/安全拒绝/加载失败都发生在执行开始前，不产生残留，不加此提示（避免噪音）
                if (!scriptResult.success)
                {
                    result.llm_hints.Add(new LlmHint
                    {
                        code = "PARTIAL_RESULTS",
                        message = "Failed scripts are NOT rolled back — objects created, properties changed, " +
                                  "or assets written before the failure may still exist; if this was a retry, " +
                                  "leftovers from earlier failed attempts may also remain in the scene.",
                        suggestion = "Clean up if needed: compare the scene against your plan with list_hierarchy / " +
                                     "get_object, destroy unwanted objects (DestroyImmediate); retry only after " +
                                     "the scene is clean." +
                                     SceneUnsavedChangesNote()
                    });

                    // NU-121：失败的真实原因可能只以 Warning 记录在 Unity 控制台——失败输出
                    // 此前只回显 Error 级，agent 无从得知要去查 warning（D8"如实披露"口径：
                    // NU-58 聚合的是 errors，warnings 完全缺席）。带计数与首条，指针指向
                    // get_logs 的 since 锚点（响应信封 timestamp，唯一被认可的时钟句柄）
                    if (capturedUnityWarnings.Count > 0)
                    {
                        result.llm_hints.Add(new LlmHint
                        {
                            code = "CONSOLE_WARNINGS",
                            message = $"{capturedUnityWarnings.Count} Unity console warning(s) were logged while this " +
                                      $"script ran — the failure's real cause may only be described there (an API can " +
                                      $"warn and then return null instead of throwing). First: " +
                                      TruncateForHint(capturedUnityWarnings[0]),
                            suggestion = "See all of them: UnityUse get_logs --level=warning --since <the envelope " +
                                         "timestamp of this execute_script response> (the \"timestamp\" field on this response)."
                        });
                    }
                }

                // NU-138：编译台账不干净时脚本是在旧程序集上执行的——结果不可信却看不出来
                //（"Member not found" 读起来像笔误，真实原因是旧 dll）。带警告 hint 指向真实
                // 原因；不改拒绝语义（run_tests 的拒启 + --force 是另一档裁决）。
                // 解析失败/安全拒绝路径不经过这里（脚本未执行，无"不可信结果"可言）
                TryAddCompileStateHints(result);

                // result 已包含 output 和 objects，无需额外复制
            }
            catch (ScriptSafetyException ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError
                    {
                        line = ex.Line,
                        column = ex.Column,
                        message = $"Safety violation: {ex.Message}"
                    }
                };
            }
            catch (ScriptRuntimeException ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError
                    {
                        line = ex.Line,
                        column = ex.Column,
                        message = $"Runtime error: {ex.Message}",
                        stack_trace = ex.StackTrace
                    }
                };
            }
            catch (Exception ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError
                    {
                        message = $"Execution error: {ex.Message}",
                        stack_trace = ex.ToString()
                    }
                };
            }
            finally
            {
                // 行号坐标（NU-90）：与 LogScriptFailure 同在 finally——所有退出路径（解析失败
                // 提前 return / 异常 / 执行失败）都要过，且必须先于日志落盘，get_logs 取回的
                // 行号才与响应一致
                RemapLinesToSource(result, originalScript, lineOffset);

                // NU-115 统一出口：所有来源（静态表/解析失败定向/运行期/命令层通知）已在
                // result.llm_hints 汇总——返回前过一遍策略（响应内 ×N 去重、会话级抑制、
                // 类别排序、上限）。在 Remap 之后：行号字段先换算到调用方坐标
                HintPipeline.Apply(result.llm_hints);

                // 失败时把错误打到 Unity 日志（get_logs 只捕获 UnityEngine.Debug 输出）。
                // 放在 finally 里：无论从哪个路径返回（解析失败提前 return / 异常 / 执行失败）都覆盖，
                // 否则脚本解析/运行失败对 get_logs 完全静默，用户无法区分"编译失败 / 脚本未加载 / 运行崩溃"。
                LogScriptFailure(result);

                // 长脚本的可取消进度条在此收尾（取消本身走 ScriptRuntimeException 路径）
                ScriptProgressCancellation.Clear();
            }

            // （llm_hints 已在参数注入后、解析之前填充，确保语法错误时也能返回）

            return result;
        }

        #region Models

        [Serializable]
        public class ExecuteScriptResult
        {
            public bool success;
            public bool play_session_only;
            public string? persistence_note;
            public ScriptResultData? data;
            public List<ExecuteScriptError>? errors;  // 所有错误（统一使用 errors）
            public string? script_path;  // 实际加载的脚本路径
            public int line_offset;  // 恒为 0：errors[].line 返回前已换算到调用方坐标（RemapLinesToSource）；保留仅为线协议兼容
            public List<LlmHint> llm_hints = new List<LlmHint>();  // LLM 提示（顶层，确保语法错误时也能返回）
        }

        [Serializable]
        public class ExecuteScriptError
        {
            public int line;
            public int column;
            public string message = "";
            public string? code;          // 错误上下文代码
            public string? stack_trace;
            public string? variable_dump; // 错误发生时的变量 dump
        }

        #endregion

        #region 行号坐标换算（NU-90）

        /// <summary>"Expected ';'" 定向报错文案里内嵌的语句结束行号（AntlrDriver.DiagnoseMissingSemicolons）。</summary>
        private static readonly Regex StatementEndsAtLine = new Regex(@"statement ends at line (\d+)");

        /// <summary>hint 文案里的行号引用（"at L{n}"）——重建文案时按结构化字段的
        /// 换算值替换（NU-115：字段是真相源，文案只是展示）。</summary>
        private static readonly Regex LineRef = new Regex(@"\bL(\d+)\b");

        /// <summary>替换文本中第二个 L{n} 引用（EXCEPTION_CAUGHT 的 catch 行位置）。</summary>
        private static string ReplaceSecondLineRef(string text, int newLine)
        {
            var first = LineRef.Match(text);
            if (!first.Success) return text;
            var second = LineRef.Match(text, first.Index + first.Length);
            if (!second.Success) return text;
            return text.Substring(0, second.Index) + "L" + newLine + text.Substring(second.Index + second.Length);
        }

        /// <summary>
        /// 把结果里的行号从"注入后脚本的坐标"换算回"调用方传入脚本的坐标"。
        /// <para>
        /// 带 @param 的脚本执行前会在开头拼一段前导（2 行注释 + 每个参数一行声明，见
        /// ScriptParameterHelper.InjectParameters），解析错误、运行期错误、慢语句警告、
        /// EXCEPTION_CAUGHT 提示里的行号因此整体后移 lineOffset 行——50 行的脚本报 Line 52，
        /// agent 无从定位。契约：响应里的位置一律相对调用方传入的代码（execute_code 的
        /// "行号相对传入代码"承诺，对带参数的脚本同样兑现）。
        /// </para>
        /// <para>
        /// 只动结果，不动执行器：断点调试（DebugCommands）按注入后坐标下断点，那边不受影响。
        /// line_offset 字段随之归零——它此前只有 Script Debugger 窗口会减，对 0 的减法是空操作。
        /// </para>
        /// <para>internal：纯结果变换，直接以构造的结果对象做单元测试。</para>
        /// </summary>
        internal static void RemapLinesToSource(ExecuteScriptResult result, string originalScript, int lineOffset)
        {
            if (lineOffset <= 0) return;

            var sourceLines = originalScript.Split('\n');
            if (result.errors != null)
            {
                foreach (var error in result.errors)
                    RemapError(error, sourceLines, lineOffset);
            }

            var warnings = result.data?.slow_statement_warnings;
            if (warnings != null)
            {
                // 前导里的声明不可能成为慢语句——行号必然在调用方脚本内
                foreach (var warning in warnings)
                    warning.line -= lineOffset;
            }

            foreach (var hint in result.llm_hints)
            {
                // NU-115：位置走结构化字段（line=throw 行，line2=catch 行），换算不再从
                // 文案正则拆数；文案里的 "at L12 ... at L14" 按同一对字段重建——异常消息
                // 正文（冒号后）里的 "L5"（图层名之类）不是行号，原样保留
                if (hint.line == null && hint.line2 == null) continue;
                var separator = hint.message.IndexOf(": ", StringComparison.Ordinal);
                var tail = separator >= 0 ? hint.message.Substring(separator) : "";
                var head = separator >= 0 ? hint.message.Substring(0, separator) : hint.message;
                if (hint.line != null)
                {
                    hint.line = System.Math.Max(1, hint.line.Value - lineOffset);
                    head = LineRef.Replace(head, m => "L" + hint.line.Value, 1);
                }
                if (hint.line2 != null)
                {
                    hint.line2 = System.Math.Max(1, hint.line2.Value - lineOffset);
                    head = ReplaceSecondLineRef(head, hint.line2.Value);
                }
                hint.message = head + tail;
            }

            result.line_offset = 0;
        }

        private static void RemapError(ExecuteScriptError error, string[] sourceLines, int lineOffset)
        {
            if (error.line <= 0) return;   // 无位置的报错（如参数未声明——注入本身就失败了）

            // 前导是生成的代码，调用方脚本里没有对应行：指到第 1 行并在文案里说明出处
            var inPreamble = error.line <= lineOffset;
            var line = inPreamble ? 1 : error.line - lineOffset;

            error.message = StatementEndsAtLine.Replace(error.message,
                m => "statement ends at line " + (int.Parse(m.Groups[1].Value) - lineOffset));
            if (inPreamble)
                error.message = "[error in the injected @param preamble, not in your script] " + error.message;

            error.line = line;
            if (!string.IsNullOrEmpty(error.code))
                error.code = inPreamble ? null : ExecutionContext.FormatCodeContext(sourceLines, line);
        }

        #endregion

        #region File Loading

        /// <summary>
        /// 脚本失败时把错误输出到 Unity 日志（get_logs 只捕获 UnityEngine.Debug 输出）。
        /// 否则脚本解析/运行失败在 get_logs 里完全静默，用户无法判断脚本是否执行、卡在哪一行。
        /// </summary>
        private static void LogScriptFailure(ExecuteScriptResult result)
        {
            if (result == null || result.success || result.errors == null || result.errors.Count == 0) return;

            foreach (var err in result.errors)
            {
                var loc = err.line > 0 ? $" L{err.line}" : "";
                var msg = $"[UCMD] Script failed{loc}: {err.message}";
                if (!string.IsNullOrEmpty(err.stack_trace))
                    msg += $"\n{err.stack_trace}";
                if (!string.IsNullOrEmpty(err.variable_dump))
                    msg += $"\n{err.variable_dump}";
                Debug.LogError(msg);
            }
        }

        /// <summary>NU-121：hint 文案里的 warning 首条——单行化（warning 可带内嵌换行的
        /// 详情）、超长截断；全文走 get_logs 通道。</summary>
        private static string TruncateForHint(string warning)
        {
            const int max = 200;
            if (string.IsNullOrEmpty(warning)) return "";
            var one = warning.Replace("\r", "").Replace("\n", " ").TrimEnd();
            return one.Length <= max ? one : one.Substring(0, max) + $"… ({one.Length} chars total, see get_logs)";
        }

        /// <summary>
        /// NU-138：编译台账不干净（最后一轮编译失败 / 存在源比 dll 新的程序集）时给执行结果
        /// 附加警告 hint——脚本跑在可能过期的程序集上，报错（如 Member not found）的真实原因
        /// 是旧 dll 而非笔误；会 SaveAssets/SaveScene 的脚本尤其不该在旧程序集上跑。只加提示
        /// 不改拒绝语义（run_tests 的拒启 + --force 是另一档，未裁决）。台账读取失败时静默
        /// 跳过——hint 不是命令的一部分，不能拖垮它（AddDontSaveHiddenHint 同款哲学）
        /// </summary>
        private static void TryAddCompileStateHints(ExecuteScriptResult result)
        {
            RefreshCompileNote.ScriptCompileVerdict verdict;
            try
            {
                verdict = SceneCommands.BuildScriptCompileVerdict(preState: false);
            }
            catch (Exception)
            {
                // 台账读取失败不给提示——hint 不能拖垮命令本身
                return;
            }

            if (verdict.state == RefreshCompileNote.StateFailed && verdict.failed_assemblies.Count > 0)
            {
                result.llm_hints.Add(new LlmHint
                {
                    code = "COMPILE_FAILED",
                    message = $"The editor's compile state is failed ({verdict.failed_assemblies.Count} assemblies) — " +
                              "this script ran against the last good dll; members added in the pending changes are " +
                              "missing, so a 'Member not found' here may be the stale dll rather than a typo. " +
                              $"First error: {TruncateForHint(verdict.first_error)}",
                    suggestion = "See get_logs --level=error for the compile errors, fix them, then refresh_assets and " +
                                 "wait for its task to complete. Re-run scripts that depended on the pending members — " +
                                 "especially ones that saved scenes or assets in the meantime."
                });
                return;
            }

            if (verdict.state == RefreshCompileNote.StateStale && verdict.stale_assemblies.Count > 0)
            {
                var names = string.Join(", ", verdict.stale_assemblies.Take(3)) +
                            (verdict.stale_assemblies.Count > 3
                                ? $" (+{verdict.stale_assemblies.Count - 3} more)"
                                : "");
                result.llm_hints.Add(new LlmHint
                {
                    code = "STALE_SOURCES",
                    message = $"{verdict.stale_assemblies.Count} assemblies have sources newer than their dlls " +
                              $"({names}) — this script ran against possibly-stale code (a compile is pending or failed).",
                    suggestion = "Run refresh_assets and wait for its task to complete before steps that depend on the " +
                                 "new code; re-run this script afterwards if it used pending members."
                });
            }
        }

        /// <summary>
        /// NU-58（run3j-CLI S2，2026-11-20）：同文本控制台错误曾全量原样回传——261 条
        /// "type is not a supported int value" 把单条结果灌到 20KB+（重复占 38%，全库
        /// 92% 会话命中污染模式）。聚合规则：同文本合并为 "<msg> (×N)"；按首现顺序保留
        /// （最老的最有因果实价）；去重后封顶 10 条 + 溢出行（指向 get_logs 全量通道）。
        /// 单条出现的消息保持原样——聚合后语义无损，只有重复才标注。
        /// </summary>
        public static List<string> AggregateConsoleErrors(List<string> errors)
        {
            const int maxDistinct = 10;
            var firstSeenOrder = new List<string>();
            var counts = new Dictionary<string, int>();
            foreach (var e in errors)
            {
                if (counts.ContainsKey(e)) counts[e]++;
                else
                {
                    counts[e] = 1;
                    firstSeenOrder.Add(e);
                }
            }

            var aggregated = new List<string>();
            var omittedGroups = 0;
            var omittedOccurrences = 0;
            for (var i = 0; i < firstSeenOrder.Count; i++)
            {
                if (i < maxDistinct)
                {
                    aggregated.Add(counts[firstSeenOrder[i]] > 1
                        ? $"{firstSeenOrder[i]} (×{counts[firstSeenOrder[i]]})"
                        : firstSeenOrder[i]);
                }
                else
                {
                    omittedGroups++;
                    omittedOccurrences += counts[firstSeenOrder[i]];
                }
            }
            if (omittedGroups > 0)
            {
                aggregated.Add($"... and {omittedGroups} more distinct error(s) ({omittedOccurrences} occurrences) — " +
                               "get_logs --level=error carries the full list");
            }
            return aggregated;
        }

        /// <summary>
        /// 将执行失败的脚本复制到 Temp 目录
        /// </summary>
        private static void CopyFailedScriptToTemp(string scriptPath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null) return;

            var tempDir = Path.Combine(projectRoot, "Temp");
            if (!Directory.Exists(tempDir))
            {
                Directory.CreateDirectory(tempDir);
            }

            var originalName = Path.GetFileNameWithoutExtension(scriptPath);
            var destPath = Path.Combine(tempDir, $"ERROR_{originalName}.ucmd");

            File.Copy(scriptPath, destPath, overwrite: true);
            Debug.Log($"[ScriptExecutor] Copied failed script to: {destPath}");
        }

        /// <summary>
        /// 从文件加载脚本
        /// </summary>
        private static string LoadScriptFromFile(string scriptPath)
        {
            // 支持多种路径格式
            string fullPath = ResolveScriptPath(scriptPath!);

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"Script file not found: {scriptPath}");
            }

            // 读取文件内容
            string content = File.ReadAllText(fullPath);
            
            return content;
        }

        /// <summary>
        /// 解析脚本路径。安全修复(2026-10 P1-1):解析结果必须在工程根内——
        /// 此前任意绝对路径直接放行,execute_script 可加载(并配合 delete_on_success
        /// 删除)工程外任意文件。工程内的绝对路径仍允许。
        /// </summary>
        private static string ResolveScriptPath(string scriptPath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null)
            {
                throw new FileNotFoundException("Cannot determine Unity project root.", scriptPath);
            }

            string fullPath;
            if (Path.IsPathRooted(scriptPath))
            {
                // 1. 绝对路径(需在工程根内)
                fullPath = Path.GetFullPath(scriptPath);
            }
            else
            {
                // 2. 相对于项目根目录
                fullPath = Path.Combine(projectRoot, scriptPath);

                // 3. 相对于 Assets 目录(历史回退)
                if (!File.Exists(fullPath))
                {
                    var assetsPath = Path.Combine(Application.dataPath, scriptPath);
                    if (File.Exists(assetsPath))
                    {
                        fullPath = assetsPath;
                    }
                }
            }

            // 归一 .. 和 .(词法级):Combine 出的字符串可能仍以工程根开头但实际
            // 指向外部("C:\proj\..\..\x.ucmd" 会骗过 StartsWith 边界判断)。
            // 注:与 IO 白名单同级——不解析 junction/symlink,符号链接逃逸不在本层范围
            fullPath = Path.GetFullPath(fullPath);

            if (!BuiltinFunctions.IsWithinRoot(fullPath, projectRoot))
            {
                // 带上所连工程的标识（2026-10-07 串线排查）：多工程并开时，agent 拿到
                // "outside the Unity project" 却不知道边界是哪个工程的根，会把跨工程串线
                // 误诊为"绝对路径不支持"（实测案例：文件写在 UnitySandbox、命令发到了 BioMed）
                var projectName = Path.GetFileName(projectRoot.TrimEnd('\\', '/'));
                throw new FileNotFoundException(
                    $"Script path is outside the Unity project directory: {scriptPath}. " +
                    $"The connected Unity project is '{projectName}' (root: {projectRoot}); your path points into a different directory/project. " +
                    "execute_script is sandboxed to the connected project root. " +
                    "Fix: copy the script into the connected project (e.g. Temp/ or Assets/) and reference it with a relative path, " +
                    "or re-pair the CLI/MCP connection to the intended project (e.g. 'UnityUse pair /path/to/that/project', or just the project folder name).",
                    fullPath);
            }

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"Script file not found: {scriptPath}", fullPath);
            }

            return fullPath;
        }

        #endregion

        #region JSON Parsing

        /// <summary>
        /// 解析 execute_script/execute_code 的 args 载荷（D11，2026-10-14）。
        /// 标准形态是 JSON 对象；字符串形态也接受——DSH 面把 args 声明为无约束 json，
        /// 模型常把对象序列化成字符串发出。历史上字符串形态被静默丢弃、脚本回落
        /// @param 默认值（success=true 的静默失败），现在改为：对象/对象字符串 → 注入；
        /// 其余形态 → 显式报错，让调用方立刻看到。
        /// </summary>
        internal static (Dictionary<string, object>? Args, string? Error) ParseArgsToken(JToken? token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return (null, null); // 未传 args：合法，不注入

            if (token.Type == JTokenType.Object)
                return (JObjectToDictionary((JObject)token), null);

            if (token.Type == JTokenType.String)
            {
                var text = token.Value<string>();
                try
                {
                    var inner = JToken.Parse(text!);
                    if (inner.Type == JTokenType.Object)
                        return (JObjectToDictionary((JObject)inner), null);
                    return (null,
                        $"args was passed as a JSON-encoded string but decodes to a {DescribeJsonType(inner.Type)}, " +
                        "not an object. Pass args as a JSON object: {\"name\": value, ...} matching the script's @param declarations.");
                }
                catch (Exception ex)
                {
                    return (null,
                        $"args was passed as a string but is not valid JSON ({ex.Message}). " +
                        "Pass args as a JSON object: {\"name\": value, ...} matching the script's @param declarations.");
                }
            }

            return (null,
                $"args must be a JSON object mapping @param names to values (got {DescribeJsonType(token.Type)}). " +
                "Example: {\"a\": 7, \"b\": \"hello\"} for '// @param a : int' / '// @param b : string'.");
        }

        private static string DescribeJsonType(JTokenType type)
        {
            return type switch
            {
                JTokenType.Array => "an array",
                JTokenType.Integer or JTokenType.Float => "a number",
                JTokenType.Boolean => "a boolean",
                JTokenType.String => "a string",
                _ => type.ToString().ToLowerInvariant(),
            };
        }

        /// <summary>
        /// 将 JObject 转换为 Dictionary
        /// </summary>
        internal static Dictionary<string, object> JObjectToDictionary(JObject jObj)
        {
            var result = new Dictionary<string, object>();
            foreach (var kvp in jObj)
            {
                result[kvp.Key] = JTokenToValue(kvp.Value)!;
            }
            return result;
        }

        /// <summary>
        /// 将 JToken 转换为对应的值
        /// </summary>
        internal static object? JTokenToValue(JToken? token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return null;

            switch (token.Type)
            {
                case JTokenType.Object:
                    return JObjectToDictionary((JObject)token);
                case JTokenType.Array:
                    var arr = (JArray)token;
                    var list = new List<object?>();
                    foreach (var item in arr)
                    {
                        list.Add(JTokenToValue(item));
                    }
                    return list;
                case JTokenType.Integer:
                    return token.Value<long>();
                case JTokenType.Float:
                    return token.Value<float>();
                case JTokenType.String:
                    return token.Value<string>();
                case JTokenType.Boolean:
                    return token.Value<bool>();
                default:
                    return token.ToString();
            }
        }

        #endregion

        #region Parameter Injection (delegates to ScriptParameterHelper)

        /// <summary>
        /// 解析脚本中的 @param 元数据
        /// </summary>
        private static Dictionary<string, (string Type, string? DefaultValue)> ParseParamMetadata(string script)
        {
            var parsed = ScriptParameterHelper.ParseParamMetadata(script);
            var result = new Dictionary<string, (string Type, string? DefaultValue)>();
            foreach (var kvp in parsed)
            {
                result[kvp.Key] = (kvp.Value.Type, kvp.Value.DefaultValue);
            }
            return result;
        }

        /// <summary>
        /// 在脚本开头注入参数变量（包含默认值处理）
        /// </summary>
        internal static (string Script, int LineOffset) InjectParameters(string script, Dictionary<string, object> args)
        {
            return ScriptParameterHelper.InjectParameters(script, args);
        }

        /// <summary>
        /// 解析默认值字符串为对应的值
        /// </summary>
        private static object? ParseDefaultValue(string type, string defaultValue)
        {
            return ScriptParameterHelper.ParseDefaultValue(type, defaultValue);
        }

        /// <summary>
        /// 将值转换为脚本字面量
        /// </summary>
        private static string ValueToLiteral(object? value)
        {
            return ScriptParameterHelper.ValueToLiteral(value);
        }

        #endregion
    }
}
