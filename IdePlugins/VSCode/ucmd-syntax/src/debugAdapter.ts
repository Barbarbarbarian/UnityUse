import {
    LoggingDebugSession,
    InitializedEvent,
    StoppedEvent,
    TerminatedEvent,
    Thread,
    StackFrame,
    Scope,
    Variable,
    Source,
} from '@vscode/debugadapter';
import { DebugProtocol } from '@vscode/debugprotocol';
import * as fs from 'fs';
import * as path from 'path';
import { UnityPipeClient } from './unityPipe';

const LOG_FILE = path.join(process.env.TEMP || '/tmp', 'ucmd-debug-adapter.log');

function log(msg: string): void {
    const ts = new Date().toISOString();
    const line = `[${ts}] ${msg}\n`;
    fs.appendFileSync(LOG_FILE, line);
}

/**
 * UCMD Debug Adapter 会话
 *
 * 翻译 DAP 协议到 Unity SteppableExecutor 的 named pipe 命令
 *
 * 行号映射：参数注入会在脚本头部添加若干行，导致 Unity 端行号与原始文件行号存在偏移。
 *   - Unity 报告的行号 = 原始文件行号 + lineOffset
 *   - VSCode 显示的行号 = Unity 行号 - lineOffset
 */
export class UCMDDebugSession extends LoggingDebugSession {
    private pipeClient: UnityPipeClient;
    private sessionId: string | null = null;
    private scriptPath: string | null = null;
    private scriptContent: string | null = null;
    private stopOnEntry = true;

    /** 参数注入导致的行号偏移量（Unity 端行号 = 原始行号 + lineOffset） */
    private lineOffset = 0;

    // 变量引用计数器
    private variableHandles = new Map<number, { type: 'locals' | 'builtins'; vars: Record<string, string> }>();
    private nextVarHandle = 1;

    // 当前状态缓存（原始文件坐标）
    private currentLine = 0;
    private currentColumn = 0;

    public constructor() {
        super('ucmd-debug-adapter.log');
        this.pipeClient = new UnityPipeClient();
        log('UCMDDebugSession created');
    }

    // ---- 行号转换工具 ----

    /** Unity 行号 → VSCode 行号（用于显示给用户） */
    private toVscodeLine(unityLine: number): number {
        return unityLine - this.lineOffset;
    }

    /** VSCode 行号 → Unity 行号（用于发送给 Unity） */
    private toUnityLine(vscodeLine: number): number {
        return vscodeLine + this.lineOffset;
    }

    // ---- DAP 请求处理 ----

    protected initializeRequest(
        response: DebugProtocol.InitializeResponse,
        args: DebugProtocol.InitializeRequestArguments
    ): void {
        log('initializeRequest');
        response.body = response.body || {};

        response.body.supportsConfigurationDoneRequest = true;
        response.body.supportsStepBack = false;
        response.body.supportsGotoTargetsRequest = false;
        response.body.supportsStepInTargetsRequest = false;
        response.body.supportsSetVariable = false;
        response.body.supportsRestartFrame = false;
        response.body.supportsRestartRequest = false;
        response.body.supportsTerminateRequest = true;
        response.body.supportsDelayedStackTraceLoading = false;
        response.body.supportsBreakpointLocationsRequest = false;

        this.sendResponse(response);
        this.sendEvent(new InitializedEvent());
    }

    protected async launchRequest(
        response: DebugProtocol.LaunchResponse,
        args: DebugProtocol.LaunchRequestArguments & {
            program: string;
            pipeName?: string;
            stopOnEntry?: boolean;
            args?: Record<string, unknown>;
        }
    ): Promise<void> {
        log(`launchRequest: program=${args.program}, pipeName=${args.pipeName}, stopOnEntry=${args.stopOnEntry}, args=${JSON.stringify(args.args)}`);
        this.scriptPath = args.program;
        this.stopOnEntry = args.stopOnEntry ?? true;

        // 读取脚本文件
        try {
            this.scriptContent = fs.readFileSync(this.scriptPath, 'utf-8');
            log(`Script loaded: ${this.scriptContent.length} chars`);
        } catch (e) {
            const msg = `Failed to read script file: ${(e as Error).message}`;
            log(`ERROR: ${msg}`);
            this.sendErrorResponse(response, 1, msg);
            return;
        }

        // 连接 Unity
        const pipeName = args.pipeName || this.inferPipeName();
        log(`Connecting to Unity pipe: ${pipeName}`);
        try {
            await this.pipeClient.connect(pipeName);
            log('Connected to Unity');
        } catch (e) {
            const msg = `Failed to connect to Unity: ${(e as Error).message}. Make sure Unity is running with UnityUse package.`;
            log(`ERROR: ${msg}`);
            this.sendErrorResponse(response, 2, msg);
            return;
        }

        // 初始化调试会话
        try {
            log('Sending debug_start...');
            const result = await this.pipeClient.sendCommand('debug_start', {
                script_content: this.scriptContent,
                breakpoints: [],
                args: args.args, // 传入参数，Unity 端会自动解析 @param 默认值并合并
            });

            this.sessionId = result.session_id;
            this.lineOffset = result.line_offset ?? 0;
            this.currentLine = this.toVscodeLine(result.current_line ?? 1);
            this.currentColumn = result.current_column ?? 1;
            log(`debug_start OK: session=${this.sessionId}, lineOffset=${this.lineOffset}, unityLine=${result.current_line}, vscodeLine=${this.currentLine}, complete=${result.is_complete}`);

            this.sendResponse(response);

            if (this.stopOnEntry && !result.is_complete) {
                log('Sending stopped event (entry)');
                this.sendEvent(new StoppedEvent('entry', 1));
            } else if (result.is_complete) {
                log('Script already complete');
                this.sendEvent(new TerminatedEvent());
            }
        } catch (e) {
            const msg = `Failed to start debug session: ${(e as Error).message}`;
            log(`ERROR: ${msg}`);
            this.sendErrorResponse(response, 3, msg);
        }
    }

    protected async setBreakpointsRequest(
        response: DebugProtocol.SetBreakpointsResponse,
        args: DebugProtocol.SetBreakpointsArguments
    ): Promise<void> {
        // VSCode 断点行号是原始文件坐标，需转为 Unity 坐标
        const unityBreakpoints = (args.breakpoints || []).map(bp => this.toUnityLine(bp.line));
        log(`setBreakpointsRequest: vscode=[${(args.breakpoints || []).map(bp => bp.line)}] → unity=[${unityBreakpoints}]`);

        try {
            if (this.sessionId) {
                await this.pipeClient.sendCommand('debug_set_breakpoints', {
                    session_id: this.sessionId,
                    breakpoints: unityBreakpoints,
                });
            }

            // 返回给 VSCode 的行号保持原始文件坐标
            response.body = {
                breakpoints: (args.breakpoints || []).map(bp => ({
                    verified: true,
                    line: bp.line,
                })),
            };
        } catch (e) {
            response.body = {
                breakpoints: (args.breakpoints || []).map(bp => ({
                    verified: false,
                    line: bp.line,
                    message: (e as Error).message,
                })),
            };
        }

        this.sendResponse(response);
    }

    protected configurationDoneRequest(
        response: DebugProtocol.ConfigurationDoneResponse,
        args: DebugProtocol.ConfigurationDoneArguments
    ): void {
        this.sendResponse(response);

        if (!this.stopOnEntry) {
            this.doContinue();
        }
    }

    protected threadsRequest(response: DebugProtocol.ThreadsResponse): void {
        response.body = {
            threads: [new Thread(1, 'Main')],
        };
        this.sendResponse(response);
    }

    protected async stackTraceRequest(
        response: DebugProtocol.StackTraceResponse,
        args: DebugProtocol.StackTraceArguments
    ): Promise<void> {
        try {
            let line = this.currentLine;
            let column = this.currentColumn;

            if (this.sessionId) {
                const state = await this.pipeClient.sendCommand('debug_get_state', {
                    session_id: this.sessionId,
                });
                // Unity 返回的是注入后行号，转为原始文件行号
                line = this.toVscodeLine(state.line ?? 1);
                column = state.column ?? 1;
            }

            const name = 'UCMD Script';
            const source = this.scriptPath
                ? new Source(
                    this.scriptPath.split(/[/\\]/).pop() || 'script.ucmd',
                    this.scriptPath
                )
                : undefined;

            response.body = {
                stackFrames: [
                    new StackFrame(0, name, source, line, column),
                ],
                totalFrames: 1,
            };
        } catch (e) {
            response.body = {
                stackFrames: [],
                totalFrames: 0,
            };
        }

        this.sendResponse(response);
    }

    protected scopesRequest(
        response: DebugProtocol.ScopesResponse,
        args: DebugProtocol.ScopesArguments
    ): void {
        const localsHandle = this.nextVarHandle++;
        const builtinsHandle = this.nextVarHandle++;

        this.variableHandles.set(localsHandle, { type: 'locals', vars: {} });
        this.variableHandles.set(builtinsHandle, { type: 'builtins', vars: {} });

        response.body = {
            scopes: [
                new Scope('Locals', localsHandle, false),
                new Scope('Builtins', builtinsHandle, false),
            ],
        };
        this.sendResponse(response);
    }

    protected async variablesRequest(
        response: DebugProtocol.VariablesResponse,
        args: DebugProtocol.VariablesArguments
    ): Promise<void> {
        const reference = args.variablesReference;
        const handle = this.variableHandles.get(reference);

        if (!handle) {
            response.body = { variables: [] };
            this.sendResponse(response);
            return;
        }

        try {
            let vars: Record<string, string> = {};

            if (this.sessionId) {
                const state = await this.pipeClient.sendCommand('debug_get_state', {
                    session_id: this.sessionId,
                });

                if (state.variables) {
                    const source = handle.type === 'locals'
                        ? state.variables.user_variables
                        : state.variables.builtin_variables;
                    vars = source || {};
                }
            }

            const variables: DebugProtocol.Variable[] = [];
            for (const [name, value] of Object.entries(vars)) {
                variables.push(new Variable(name, value));
            }

            response.body = { variables };
        } catch (e) {
            response.body = { variables: [] };
        }

        this.sendResponse(response);
    }

    protected async nextRequest(
        response: DebugProtocol.NextResponse,
        args: DebugProtocol.NextArguments
    ): Promise<void> {
        log('nextRequest (step)');
        this.sendResponse(response);

        try {
            const result = await this.pipeClient.sendCommand('debug_step', {
                session_id: this.sessionId,
            });

            // Unity 行号 → 原始文件行号
            this.currentLine = this.toVscodeLine(result.current_line ?? this.currentLine + this.lineOffset);
            this.currentColumn = result.current_column ?? this.currentColumn;
            log(`step result: unityLine=${result.current_line}, vscodeLine=${this.currentLine}, complete=${result.is_complete}`);

            if (result.is_complete) {
                this.sendEvent(new TerminatedEvent());
            } else {
                this.sendEvent(new StoppedEvent('step', 1));
            }
        } catch (e) {
            log(`step error: ${(e as Error).message}`);
            this.sendEvent(new TerminatedEvent());
        }
    }

    protected async continueRequest(
        response: DebugProtocol.ContinueResponse,
        args: DebugProtocol.ContinueArguments
    ): Promise<void> {
        this.sendResponse(response);
        await this.doContinue();
    }

    protected async disconnectRequest(
        response: DebugProtocol.DisconnectResponse,
        args: DebugProtocol.DisconnectArguments
    ): Promise<void> {
        log('disconnectRequest');
        try {
            if (this.sessionId) {
                await this.pipeClient.sendCommand('debug_stop', {
                    session_id: this.sessionId,
                });
            }
        } catch {
            // 忽略关闭错误
        }

        this.pipeClient.disconnect();
        this.sessionId = null;
        this.variableHandles.clear();
        this.sendResponse(response);
    }

    // ---- helpers ----

    private async doContinue(): Promise<void> {
        try {
            const result = await this.pipeClient.sendCommand('debug_continue', {
                session_id: this.sessionId,
            });

            this.currentLine = this.toVscodeLine(result.current_line ?? this.currentLine + this.lineOffset);
            this.currentColumn = result.current_column ?? this.currentColumn;

            if (result.is_complete) {
                this.sendEvent(new TerminatedEvent());
            } else if (result.hit_breakpoint) {
                this.sendEvent(new StoppedEvent('breakpoint', 1));
            } else {
                this.sendEvent(new TerminatedEvent());
            }
        } catch (e) {
            this.sendEvent(new TerminatedEvent());
        }
    }

    private inferPipeName(): string {
        if (!this.scriptPath) return 'unknown';

        const parts = this.scriptPath.replace(/\\/g, '/').split('/');

        const assetsIndex = parts.lastIndexOf('Assets');
        if (assetsIndex > 0) {
            return parts[assetsIndex - 1].toLowerCase().replace(/[^a-z0-9_]/g, '_');
        }

        if (parts.length >= 2) {
            return parts[parts.length - 2].toLowerCase().replace(/[^a-z0-9_]/g, '_');
        }

        return 'unknown';
    }
}

// 启动入口 — VSCode 将此文件作为独立进程运行
log('=== UCMD Debug Adapter starting ===');
UCMDDebugSession.run(UCMDDebugSession);
