using CyberMaestro.CommandInterpreter.Shell;
using CyberMaestro.UnityUseCli.Commands;

namespace CyberMaestro.UnityUseCli
{
    class Program
    {
        private const string PRODUCT_NAME = "UnityUse CLI";

        static void Main(string[] args)
        {
            var shell = new ConsoleShell(
                PRODUCT_NAME,
                new ScanCommand(),
                new ConnectCommand(),
                new ListHierarchyCommand(),
                new GetObjectCommand(),
                new FindObjectsCommand(),
                new ExecuteScriptCommand(),
                new GetLogsCommand(),
                new ListAddonsCommand()
            );
            shell.ProcessCommandLine(args);
        }
    }
}
