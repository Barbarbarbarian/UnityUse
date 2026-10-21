namespace UnityUse.Cli.CliFramework
{
    public class CommandInterpreter
    {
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
        }

        public void AddCommand(Command cmd)
        {
            _commands.Add(cmd.Name, cmd);
            if (!string.IsNullOrEmpty(cmd.Alias))
            {
                _commands.Add(cmd.Alias, cmd);
            }
        }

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
                    OnOutput?.Invoke($"Command not found: '{commandName}'");
                    return true;
                }

                if (!cmd.Validate(parameters))
                {
                    OnOutput?.Invoke($"Invalid arguments. Usage: {cmd.Usage}");
                    return true;
                }

                cmd.Execute(parameters);
                return true;
            }
            catch (Exception ex)
            {
	            if (ex is AggregateException aggEx) {
		            OnOutput?.Invoke("Execution error:");
		            foreach (var innerException in aggEx.InnerExceptions) {
			            OnOutput?.Invoke(innerException.Message);
			            OnOutput?.Invoke(innerException.StackTrace ?? string.Empty);
			            OnOutput?.Invoke("---");
		            }
	            } else {
					OnOutput?.Invoke($"Execution error: {ex.Message}\n{ex.StackTrace}");
	            }
                return false;
            }
        }

        private void HelpCommand(string[] parameters)
        {
            if (parameters.Length == 0)
            {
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
            "  {\"id\",\"success\":false,\"error\":{\"message\",\"type\"},\"_reminder\"}, exit 1. type is one of\n" +
            "  unity|connection|cli|protocol|timeout. Local failures (connection/usage) print the envelope\n" +
            "  on stderr and leave stdout empty. get_object --json additionally maps componentDetails[].\n" +
            "  properties to the structured [{key,value,display}] array and renames children_summary to children.\n" +
            "\nClient-side file logging (off by default; same env vars for CLI, MCP Server and dsh-plugin):\n" +
            "  UNITYUSE_LOG_FILE=1|<path>  append Info/Error log to $TMPDIR/unity-use-cli.log (or <path>).\n" +
            "  UNITYUSE_DEBUG=1            add DEBUG-level traces (connection setup, wire traffic). Files\n" +
            "  over 5 MB rotate to .old at startup. Names never match the unity_use_* pipe glob.";

        private void RunBatchFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                OnOutput?.Invoke($"File not found: {filePath}");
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