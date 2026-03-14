using CyberMaestro.CommandInterpreter.Core;

namespace CyberMaestro.CommandInterpreter.Shell
{
    public class ConsoleShell
    {
        private readonly Core.CommandInterpreter _interpreter;
        private readonly string _prompt;
        public ConsoleShell(string prompt, params Command[] commands)
        {
	        _prompt = prompt;
            _interpreter = new Core.CommandInterpreter();
            _interpreter.OnOutput += Console.WriteLine;
            _interpreter.OnExit += () => Environment.Exit(0);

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
                InteractiveMode();
            }
        }

        private void InteractiveMode()
        {
            Console.WriteLine($"{_prompt} CLI started. Type 'help' for commands, 'exit' to quit.");
            
            while (true)
            {
                Console.Write($"{_prompt}> ");
                string input = Console.ReadLine()?.Trim() ?? "";
                if (string.IsNullOrEmpty(input)) continue;
                
                _interpreter.Execute(input);
            }
            
            // Never reach there.
        }
    }
}