using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CyberMaestro.CommandInterpreter.Core
{
    public class CommandInterpreter
    {
        private readonly Dictionary<string, Command> _commands = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);
        public Action<string> OnOutput { get; set; }
        public Action OnExit { get; set; }

        public CommandInterpreter()
        {
            RegisterCoreCommands();
        }

        private void RegisterCoreCommands()
        {
            AddCommand(new Command(
                name: "help",
                description: "显示帮助信息",
                usage: "help [命令名]",
                validator: p => p.Length <= 1,
                action: HelpCommand
            ));

            AddCommand(new Command(
                name: "exit",
                description: "退出程序",
                usage: "exit",
                validator: p => p.Length == 0,
                action: _ => OnExit?.Invoke()
            ));

            AddCommand(new Command(
                name: "run",
                description: "执行批处理文件",
                usage: "run <文件路径>",
                validator: p => p.Length == 1,
                action: parameters => RunBatchFile(parameters[0])
            ));
            
            AddCommand(new Command(
	            name: "cwd",
	            description: "查看当前工作目录",
	            usage: "cwd",
	            validator: p => p.Length == 0,
	            action: _ => OnOutput.Invoke(Environment.CurrentDirectory)
            ));
            
            AddCommand(new Command(
	            name:"print",
	            description: "显示提示信息",
	            usage: "print <信息>",
	            validator: p => p.Length > 0,
	            action: p => OnOutput.Invoke(string.Join(" ", p)))
            );
        }

        public void AddCommand(Command cmd)
        {
            _commands.Add(cmd.Name, cmd);
        }

        public bool Execute(string input)
        {
            try
            {
                string[] parts = CommandLineParser.SplitArguments(input);
                if (parts.Length == 0) return true;

                string commandName = parts[0];
                string[] parameters = parts.Length > 1 ? parts.Skip(1).ToArray() : Array.Empty<string>();

                if (!_commands.TryGetValue(commandName, out Command cmd))
                {
                    OnOutput?.Invoke($"未找到命令 '{commandName}'");
                    return true;
                }

                if (!cmd.Validate(parameters))
                {
                    OnOutput?.Invoke($"参数无效。用法：{cmd.Usage}");
                    return true;
                }

                cmd.Execute(parameters);
                return true;
            }
            catch (Exception ex)
            {
	            if (ex is AggregateException aggEx) {
		            OnOutput?.Invoke("执行错误：");
		            foreach (var innerException in aggEx.InnerExceptions) {
			            OnOutput?.Invoke(innerException.Message);
			            OnOutput?.Invoke(innerException.StackTrace);
			            OnOutput?.Invoke("---");
		            }
	            } else {
					OnOutput?.Invoke($"执行错误: {ex.Message}\n{ex.StackTrace}");
	            }
                return false;
            }
        }

        private void HelpCommand(string[] parameters)
        {
            if (parameters.Length == 0)
            {
                OnOutput?.Invoke("可用命令：");
                foreach (var cmd in _commands.Values)
                {
                    OnOutput?.Invoke($"  {cmd.Name.PadRight(10)} {cmd.Description}");
                }
                OnOutput?.Invoke("\n输入 'help <命令名>' 查看具体命令用法");
            }
            else if (_commands.TryGetValue(parameters[0], out Command cmd))
            {
                OnOutput?.Invoke($"命令名称：{cmd.Name}");
                OnOutput?.Invoke($"功能描述：{cmd.Description}");
                OnOutput?.Invoke($"命令格式：{cmd.Usage}");
            }
            else
            {
                OnOutput?.Invoke($"找不到命令 '{parameters[0]}' 的帮助信息");
            }
        }

        private void RunBatchFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                OnOutput?.Invoke($"文件不存在：{filePath}");
                return;
            }

            try
            {
                int lineNumber = 0;
                foreach (string line in File.ReadLines(filePath))
                {
                    lineNumber++;
                    string trimmedLine = line.Trim();
                    
                    if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.StartsWith("//"))
                    {
                        continue;
                    }

                    if (!Execute(trimmedLine))
                    {
                        OnOutput?.Invoke($"[行号 {lineNumber}] 执行中断");
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                OnOutput?.Invoke($"文件操作错误: {ex.Message}");
            }
        }
    }
}