using System.Text.Json;

namespace UnityUse.Cli.CliFramework
{
    public class CommandInterpreter
    {
        // --json 模式 help 输出的序列化选项（单一 JSON 文档，字段名单词形式无需 naming policy）
        private static readonly JsonSerializerOptions HelpJsonOptions = new() { WriteIndented = true };

        private readonly Dictionary<string, Command> _commands = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);
        public Action<string> OnOutput { get; set; } = _ => { };

        public CommandInterpreter()
        {
            RegisterCoreCommands();
        }

        private void RegisterCoreCommands()
        {
            AddCommand(new Command(
                name: "help",
                description: "Show help information",
                usage: "help [command]",
                validator: p => p.Length <= 1,
                action: HelpCommand
            ));

            AddCommand(new Command(
                name: "run",
                description: "Execute a batch file",
                usage: "run <file_path>",
                validator: p => p.Length == 1,
                action: parameters => RunBatchFile(parameters[0])
            ));

            AddCommand(new Command(
	            name:"cwd",
	            description: "Show current working directory",
	            usage: "cwd",
	            validator: p => p.Length == 0,
	            action: _ => OnOutput.Invoke(Environment.CurrentDirectory)
            ));

            AddCommand(new Command(
	            name:"print",
	            description: "Print a message",
	            usage: "print <message>",
	            validator: p => p.Length > 0,
	            action: p => OnOutput.Invoke(string.Join(" ", p)))
            );

            // NU-129：agent 此前无从自报被测 CLI 版本。纯本地，不连 Unity——所连工程里包的版本在
            // status 的 editor 段（package_version），两者并报才能对出 CLI 与包的版本不一致
            AddCommand(new Command(
                name: "version",
                description: "Show CLI version, build identity and protocol version",
                usage: "version",
                validator: p => p.Length == 0,
                action: _ => PrintVersion()
            ));
        }

        public void AddCommand(Command cmd)
        {
            _commands.Add(cmd.Name, cmd);
            if (!string.IsNullOrEmpty(cmd.Alias))
            {
                _commands.Add(cmd.Alias, cmd);
            }
        }

        /// <summary>去重后的已注册命令集（主名挂一份；别名是同实例的第二键）。
        /// CliHelpManifestTests 用它重建 help --json manifest 做冻结契约比对。</summary>
        public IReadOnlyCollection<Command> Commands => _commands.Values.Distinct().ToList();

        /// <summary>
        /// 从字符串执行（交互模式/批处理用，走 SplitArguments 解析）
        /// </summary>
        public bool Execute(string input)
        {
            return ExecuteParsed(CommandLineParser.SplitArguments(input));
        }

        /// <summary>
        /// 从 OS 已解析的 string[] 执行（命令行入口用，保留引号信息）
        /// </summary>
        public bool Execute(string[] args)
        {
            return ExecuteParsed(args);
        }

        private bool ExecuteParsed(string[] parts)
        {
            try
            {
                if (parts.Length == 0) return true;

                string commandName = parts[0];
                string[] parameters = parts.Length > 1 ? parts.Skip(1).ToArray() : Array.Empty<string>();

                // P1-4: 顶级 --help / -h
                if (commandName == "--help" || commandName == "-h")
                {
                    HelpCommand(Array.Empty<string>());
                    return true;
                }

                // 顶级 --version / -v（NU-129）：与 --help 同级的全局开关
                if (commandName == "--version" || commandName == "-v")
                {
                    PrintVersion();
                    return true;
                }

                // P1-5: 子命令 --help / -h（如 "get_object --help"）
                if (parameters.Length > 0 && (parameters[^1] == "--help" || parameters[^1] == "-h"))
                {
                    if (_commands.TryGetValue(commandName, out _))
                    {
                        HelpCommand(new[] { commandName });
                        return true;
                    }
                }

                if (!_commands.TryGetValue(commandName, out Command? cmd))
                {
                    // 2026-10-28 前：打到 stdout 且 exit 0（失败被伪装成成功）；现在归 cli=2 走 stderr
                    ExitCodes.WriteError($"Command not found: '{commandName}'. Type 'help' for available commands.", "cli");
                    return true;
                }

                if (!cmd.Validate(parameters))
                {
                    ExitCodes.WriteError($"Invalid arguments. Usage: {cmd.Usage}", "cli");
                    return true;
                }

                cmd.Execute(parameters);
                return true;
            }
            catch (Exception ex)
            {
                // 解释器层逃逸异常（2026-10-28 前打 stdout 且 exit 0）：收进 cli 失败信封 + exit 2。
                // message 标注 internal——这是命令实现的 bug，不是用户用法问题
                var detail = ex is AggregateException agg
                    ? string.Join("\n", agg.InnerExceptions.Select(i => $"{i.Message}\n{i.StackTrace}"))
                    : $"{ex.Message}\n{ex.StackTrace}";
                ExitCodes.WriteError($"unexpected CLI error (internal): {detail}", "cli");
                return false;
            }
        }

        /// <summary>
        /// CLI 自报版本（NU-129）：version 命令与顶级 --version / -v 共用。纯本地、不连 Unity、恒 exit 0。
        /// 所连工程里包的版本不在这里——那是 status 的 editor.package_version；两者并报才能对出
        /// 「CLI 已更新、工程里的包还是旧版」。
        /// </summary>
        private void PrintVersion()
        {
            if (CliOptions.JsonMode)
            {
                var doc = new
                {
                    cli_version = CliVersion.Version,
                    build = CliVersion.Build,
                    protocol_version = CliVersion.ProtocolVersion
                };
                Console.WriteLine(JsonSerializer.Serialize(doc, HelpJsonOptions));
                return;
            }

            OnOutput?.Invoke($"{CliVersion.Product} {CliVersion.Version} (build {CliVersion.Build}) — protocol {CliVersion.ProtocolVersion}");
            OnOutput?.Invoke("The version of the UnityUse package inside the connected project is reported by: status (editor.package_version)");
        }

        private void HelpCommand(string[] parameters)
        {
            if (parameters.Length == 0)
            {
                if (CliOptions.JsonMode)
                {
                    // --json 模式：help 也是单一 JSON 文档（携带退出码表），stdout 可被 jq 解析
                    var doc = new
                    {
                        commands = _commands.Values.Distinct().Select(c => new
                        {
                            name = c.Name,
                            alias = c.Alias,
                            description = c.Description,
                            usage = c.Usage
                        }).ToList(),
                        exit_codes = ExitCodes.Table.Select(r => new
                        {
                            code = r.Code,
                            name = r.Name,
                            type = r.Type == "" ? null : r.Type,
                            retry = r.Retry,
                            meaning = r.Meaning
                        }).ToList()
                    };
                    Console.WriteLine(JsonSerializer.Serialize(doc, HelpJsonOptions));
                    return;
                }
                OnOutput?.Invoke("Available commands:");
                var seenCommands = new HashSet<Command>();
                foreach (var kvp in _commands)
                {
                    var cmd = kvp.Value;
                    if (seenCommands.Add(cmd))
                    {
                        var aliasText = cmd.Alias != null ? $" ({cmd.Alias})" : "";
                        OnOutput?.Invoke($"  {cmd.Name.PadRight(10)}{aliasText.PadRight(10)} {cmd.Description}");
                    }
                }
                OnOutput?.Invoke("\nType 'help <command>' for details");
                OnOutput?.Invoke(GlobalOptionsHelp);
                OnOutput?.Invoke("\n" + ExitCodes.HelpTable());
            }
            else if (_commands.TryGetValue(parameters[0], out Command? cmd))
            {
                OnOutput?.Invoke($"Command: {cmd.Name}");
                if (cmd.Alias != null)
                {
                    OnOutput?.Invoke($"Alias: {cmd.Alias}");
                }
                OnOutput?.Invoke($"Description: {cmd.Description}");
                OnOutput?.Invoke($"Usage: {cmd.Usage}");
                if (cmd.DetailDescription != null)
                {
                    OnOutput?.Invoke($"Details:\n {cmd.DetailDescription}");
                }
            }
            else
            {
                OnOutput?.Invoke($"No help available for '{parameters[0]}'");
            }
        }

        /// <summary>
        /// 全局 --json 选项说明（help / --help 共用）。与 UnityCommandBase.EmitRawJsonIfEnabled
        /// 的实际契约保持一致——改动输出契约时同步更新这里。
        /// </summary>
        private const string GlobalOptionsHelp =
            "\nGlobal option --json (or --format=json, or env UNITYUSE_JSON=1), usable with ANY command:\n" +
            "  stdout is always a single JSON document. Success -> {\"id\",\"success\":true,\"result\",...}, exit 0.\n" +
            "  Any failure (Unity handler error, business error, connection, protocol limit) ->\n" +
            "  {\"id\",\"success\":false,\"error\":{\"message\",\"type\",\"exit_code\",\"retryable\"},\"_reminder\"}. The\n" +
            "  process exit code = f(error.type) (see Exit codes) — nonzero on failure. type is one of\n" +
            "  unity|connection|cli|protocol|timeout. Local failures (connection/usage) print the envelope\n" +
            "  on stderr and leave stdout empty. get_object --json additionally maps componentDetails[].\n" +
            "  properties to the structured [{key,value,display}] array and renames children_summary to children.\n" +
            "\nClient-side file logging (off by default; same env vars for CLI, MCP Server and dsh-plugin):\n" +
            "  UNITYUSE_LOG_FILE=1|<path>  append Info/Error log to $TMPDIR/unity-use-cli.log (or <path>).\n" +
            "  UNITYUSE_DEBUG=1            add DEBUG-level traces to the log FILE (connection setup, wire traffic, await_log per-poll timings). stderr carries only real errors; tail -f the log file for a live stream. Files\n" +
            "  over 5 MB rotate to .old at startup. Names never match the unity_use_* pipe glob.";

        private void RunBatchFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                // 2026-10-28 前：打到 stdout 且 exit 0
                ExitCodes.WriteError($"run: file not found: {filePath}", "cli");
                return;
            }

            try
            {
                int lineNumber = 0;
                foreach (string line in File.ReadLines(filePath))
                {
                    lineNumber++;
                    string trimmedLine = line.Trim();

                    if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.StartsWith("//", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!Execute(trimmedLine))
                    {
                        OnOutput?.Invoke($"[Line {lineNumber}] Execution stopped");
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                OnOutput?.Invoke($"File error: {ex.Message}");
            }
        }
    }
}