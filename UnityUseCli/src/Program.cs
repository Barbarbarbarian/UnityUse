using System.Runtime.InteropServices;
using System.Text;
using UnityUse.Cli.CliFramework;
using UnityUse.Cli.Commands;
using UnityUse.Core.Services;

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

            // 客户端文件日志：默认关，UNITYUSE_LOG_FILE / UNITYUSE_DEBUG 开启
            // （CLI 是短命进程、stderr 一闪而过，事后排错全靠这个文件）
            Logger.ConfigureFromEnv("cli");

            // 信号处理（2026-10-28）：Ctrl+C 显式退出 130（POSIX 惯例 128+SIGINT）。不处理时
            // Windows 下进程以 NTSTATUS 0xC000013A 终止——pwsh 显示 -1073741510，只有 Git Bash
            // 的 msys 映射碰巧给 130。handler 只做退出（CLI 无状态，Unity 侧靠断连自愈）。
            // Ctrl+Break 无法被 CancelKeyPress 取消；taskkill /F 是 TerminateProcess——都不承诺码。
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                Environment.Exit(ExitCodes.Interrupted);
            };
            // SIGTERM → 143（PosixSignalRegistration 在 Windows 可注册但从不触发，仅 Unix 实际生效）
            PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => Environment.Exit(ExitCodes.Terminated));

            // 全局 --json / --format=json / UNITYUSE_JSON=1：从参数剥离（在任何命令解析之前），
            // 各命令据此透传原始 JSON 响应。注意只精确匹配整token，不影响 --args '{"..."}' 这类值。
            var jsonMode = Environment.GetEnvironmentVariable("UNITYUSE_JSON") == "1";
            var remaining = new List<string>(args.Length);
            foreach (var arg in args)
            {
                if (arg == "--json" || arg == "--format=json" || arg == "--format:json")
                    jsonMode = true;
                else
                    remaining.Add(arg);
            }
            CliOptions.JsonMode = jsonMode;

            var shell = new ConsoleShell(
                PRODUCT_NAME,
                new ScanCommand(),
                new PairCommand(),
                new ListHierarchyCommand(),
                new GetObjectCommand(),
                new FindObjectsCommand(),
                new FindReferencesCommand(),
                new ExecuteScriptCommand(),
                new ExecuteCodeCommand(),
                new ExecuteStdinCommand(),
                new GetLogsCommand(),
                new AwaitLogCommand(),
                new CaptureScreenshotCommand(),
                new RefreshAssetsCommand(),
                new StatusCommand(),
                new ListAddonsCommand(),
                new ScanTestCommand(),
                new RunTestsCommand(),
                new PlayModeCommand(),
                new ClickUiCommand(),
                new FillInputFieldCommand(),
                new UslCommand(),
                new UslStatusCommand(),
                new UslAbortCommand(),
                new ProfileAnalyzeCommand(),
                new WorkflowCommand(),
                new ScriptRefCommand(),
                new UslRefCommand()
            );
            shell.ProcessCommandLine(remaining.ToArray());
        }
    }
}
