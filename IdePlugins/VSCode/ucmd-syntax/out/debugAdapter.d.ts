import { LoggingDebugSession } from '@vscode/debugadapter';
import { DebugProtocol } from '@vscode/debugprotocol';
/**
 * UCMD Debug Adapter 会话
 *
 * 翻译 DAP 协议到 Unity SteppableExecutor 的 named pipe 命令
 *
 * 行号映射：参数注入会在脚本头部添加若干行，导致 Unity 端行号与原始文件行号存在偏移。
 *   - Unity 报告的行号 = 原始文件行号 + lineOffset
 *   - VSCode 显示的行号 = Unity 行号 - lineOffset
 */
export declare class UCMDDebugSession extends LoggingDebugSession {
    private pipeClient;
    private sessionId;
    private scriptPath;
    private scriptContent;
    private stopOnEntry;
    /** 参数注入导致的行号偏移量（Unity 端行号 = 原始行号 + lineOffset） */
    private lineOffset;
    private variableHandles;
    private nextVarHandle;
    private currentLine;
    private currentColumn;
    constructor();
    /** Unity 行号 → VSCode 行号（用于显示给用户） */
    private toVscodeLine;
    /** VSCode 行号 → Unity 行号（用于发送给 Unity） */
    private toUnityLine;
    protected initializeRequest(response: DebugProtocol.InitializeResponse, args: DebugProtocol.InitializeRequestArguments): void;
    protected launchRequest(response: DebugProtocol.LaunchResponse, args: DebugProtocol.LaunchRequestArguments & {
        program: string;
        pipeName?: string;
        stopOnEntry?: boolean;
        args?: Record<string, unknown>;
    }): Promise<void>;
    protected setBreakpointsRequest(response: DebugProtocol.SetBreakpointsResponse, args: DebugProtocol.SetBreakpointsArguments): Promise<void>;
    protected configurationDoneRequest(response: DebugProtocol.ConfigurationDoneResponse, args: DebugProtocol.ConfigurationDoneArguments): void;
    protected threadsRequest(response: DebugProtocol.ThreadsResponse): void;
    protected stackTraceRequest(response: DebugProtocol.StackTraceResponse, args: DebugProtocol.StackTraceArguments): Promise<void>;
    protected scopesRequest(response: DebugProtocol.ScopesResponse, args: DebugProtocol.ScopesArguments): void;
    protected variablesRequest(response: DebugProtocol.VariablesResponse, args: DebugProtocol.VariablesArguments): Promise<void>;
    protected nextRequest(response: DebugProtocol.NextResponse, args: DebugProtocol.NextArguments): Promise<void>;
    protected continueRequest(response: DebugProtocol.ContinueResponse, args: DebugProtocol.ContinueArguments): Promise<void>;
    protected disconnectRequest(response: DebugProtocol.DisconnectResponse, args: DebugProtocol.DisconnectArguments): Promise<void>;
    private doContinue;
    private inferPipeName;
}
