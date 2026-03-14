using CyberMaestro.CommandInterpreter.Shell;
using CyberMaestro.UnityUseCli.Commands;

namespace CyberMaestro.UnityUseCli
{
    class Program
    {
        private const string PRODUCT_NAME = "Unity Use CLI";
        static void Main(string[] args)
        {
            var shell = new ConsoleShell(
                PRODUCT_NAME,
                new ScanCommand()
            );
            shell.ProcessCommandLine(args);
        }
    }
}