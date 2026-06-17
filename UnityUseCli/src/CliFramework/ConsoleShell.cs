namespace UnityUse.Cli.CliFramework
{
    public class ConsoleShell
    {
        private readonly CommandInterpreter _interpreter;
        private readonly string _prompt;
        public ConsoleShell(string prompt, params Command[] commands)
        {
	        _prompt = prompt;
            _interpreter = new CommandInterpreter();
            _interpreter.OnOutput += Console.WriteLine;

            foreach (var command in commands)
            {
                _interpreter.AddCommand(command);
            }
        }

        public void ProcessCommandLine(string[] args)
        {
            if (args.Length > 0)
            {
                _interpreter.Execute(string.Join(" ", args));
            }
            else
            {
                // 无参数时打印 usage 并退出（不进入交互模式，避免 Agent 子进程挂起）
                Console.WriteLine($"Usage: {_prompt} <command> [options]");
                Console.WriteLine($"Type '{_prompt} help' for available commands.");
                Environment.Exit(0);
            }
        }
    }
}