using System.Text;
using UnityUse.Cli.CliFramework;
using UnityUse.Cli.Commands;

namespace UnityUse.Cli
{
    class Program
    {
        private const string PRODUCT_NAME = "UnityUse";

        static void Main(string[] args)
        {
	        Console.OutputEncoding = Encoding.UTF8;
            var shell = new ConsoleShell(
                PRODUCT_NAME,
                new ScanCommand(),
                new PairCommand(),
                new ListHierarchyCommand(),
                new GetObjectCommand(),
                new FindObjectsCommand(),
                new FindReferencesCommand(),
                new ExecuteScriptCommand(),
                new GetLogsCommand(),
                new CaptureScreenshotCommand(),
                new RefreshAssetsCommand(),
                new ListAddonsCommand()
            );
            shell.ProcessCommandLine(args);
        }
    }
}
