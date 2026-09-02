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
            // Windows 控制台默认 codepage 非 UTF-8，需显式切换以保证非 ASCII 字符正确输出。
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;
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
                new ListAddonsCommand(),
                new ScanTestCommand(),
                new RunTestsCommand(),
                new PlayModeCommand(),
                new ClickUiCommand(),
                new ProfileAnalyzeCommand()
            );
            shell.ProcessCommandLine(args);
        }
    }
}
