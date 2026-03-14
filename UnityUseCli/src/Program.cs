using UnityUse.Cli.CliFramework;
using UnityUse.Cli.Commands;

namespace UnityUse.Cli
{
    class Program
    {
        private const string PRODUCT_NAME = "UnityUse";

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
