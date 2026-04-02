"use strict";
var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", { value: true });
exports.UCMDDebugSession = void 0;
const debugadapter_1 = require("@vscode/debugadapter");
const fs = __importStar(require("fs"));
const path = __importStar(require("path"));
const unityPipe_1 = require("./unityPipe");
const LOG_FILE = path.join(process.env.TEMP || '/tmp', 'ucmd-debug-adapter.log');
function log(msg) {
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
class UCMDDebugSession extends debugadapter_1.LoggingDebugSession {
    constructor() {
        super('ucmd-debug-adapter.log');
        this.sessionId = null;
        this.scriptPath = null;
        this.scriptContent = null;
        this.stopOnEntry = true;
        /** 参数注入导致的行号偏移量（Unity 端行号 = 原始行号 + lineOffset） */
        this.lineOffset = 0;
        // 变量引用计数器
        this.variableHandles = new Map();
        this.nextVarHandle = 1;
        // 当前状态缓存（原始文件坐标）
        this.currentLine = 0;
        this.currentColumn = 0;
        this.pipeClient = new unityPipe_1.UnityPipeClient();
        log('UCMDDebugSession created');
    }
    // ---- 行号转换工具 ----
    /** Unity 行号 → VSCode 行号（用于显示给用户） */
    toVscodeLine(unityLine) {
        return unityLine - this.lineOffset;
    }
    /** VSCode 行号 → Unity 行号（用于发送给 Unity） */
    toUnityLine(vscodeLine) {
        return vscodeLine + this.lineOffset;
    }
    // ---- DAP 请求处理 ----
    initializeRequest(response, args) {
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
        this.sendEvent(new debugadapter_1.InitializedEvent());
    }
    async launchRequest(response, args) {
        log(`launchRequest: program=${args.program}, pipeName=${args.pipeName}, stopOnEntry=${args.stopOnEntry}, args=${JSON.stringify(args.args)}`);
        this.scriptPath = args.program;
        this.stopOnEntry = args.stopOnEntry ?? true;
        // 读取脚本文件
        try {
            this.scriptContent = fs.readFileSync(this.scriptPath, 'utf-8');
            log(`Script loaded: ${this.scriptContent.length} chars`);
        }
        catch (e) {
            const msg = `Failed to read script file: ${e.message}`;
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
        }
        catch (e) {
            const msg = `Failed to connect to Unity: ${e.message}. Make sure Unity is running with UnityUse package.`;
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
                this.sendEvent(new debugadapter_1.StoppedEvent('entry', 1));
            }
            else if (result.is_complete) {
                log('Script already complete');
                this.sendEvent(new debugadapter_1.TerminatedEvent());
            }
        }
        catch (e) {
            const msg = `Failed to start debug session: ${e.message}`;
            log(`ERROR: ${msg}`);
            this.sendErrorResponse(response, 3, msg);
        }
    }
    async setBreakpointsRequest(response, args) {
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
        }
        catch (e) {
            response.body = {
                breakpoints: (args.breakpoints || []).map(bp => ({
                    verified: false,
                    line: bp.line,
                    message: e.message,
                })),
            };
        }
        this.sendResponse(response);
    }
    configurationDoneRequest(response, args) {
        this.sendResponse(response);
        if (!this.stopOnEntry) {
            this.doContinue();
        }
    }
    threadsRequest(response) {
        response.body = {
            threads: [new debugadapter_1.Thread(1, 'Main')],
        };
        this.sendResponse(response);
    }
    async stackTraceRequest(response, args) {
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
                ? new debugadapter_1.Source(this.scriptPath.split(/[/\\]/).pop() || 'script.ucmd', this.scriptPath)
                : undefined;
            response.body = {
                stackFrames: [
                    new debugadapter_1.StackFrame(0, name, source, line, column),
                ],
                totalFrames: 1,
            };
        }
        catch (e) {
            response.body = {
                stackFrames: [],
                totalFrames: 0,
            };
        }
        this.sendResponse(response);
    }
    scopesRequest(response, args) {
        const localsHandle = this.nextVarHandle++;
        const builtinsHandle = this.nextVarHandle++;
        this.variableHandles.set(localsHandle, { type: 'locals', vars: {} });
        this.variableHandles.set(builtinsHandle, { type: 'builtins', vars: {} });
        response.body = {
            scopes: [
                new debugadapter_1.Scope('Locals', localsHandle, false),
                new debugadapter_1.Scope('Builtins', builtinsHandle, false),
            ],
        };
        this.sendResponse(response);
    }
    async variablesRequest(response, args) {
        const reference = args.variablesReference;
        const handle = this.variableHandles.get(reference);
        if (!handle) {
            response.body = { variables: [] };
            this.sendResponse(response);
            return;
        }
        try {
            let vars = {};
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
            const variables = [];
            for (const [name, value] of Object.entries(vars)) {
                variables.push(new debugadapter_1.Variable(name, value));
            }
            response.body = { variables };
        }
        catch (e) {
            response.body = { variables: [] };
        }
        this.sendResponse(response);
    }
    async nextRequest(response, args) {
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
                this.sendEvent(new debugadapter_1.TerminatedEvent());
            }
            else {
                this.sendEvent(new debugadapter_1.StoppedEvent('step', 1));
            }
        }
        catch (e) {
            log(`step error: ${e.message}`);
            this.sendEvent(new debugadapter_1.TerminatedEvent());
        }
    }
    async continueRequest(response, args) {
        this.sendResponse(response);
        await this.doContinue();
    }
    async disconnectRequest(response, args) {
        log('disconnectRequest');
        try {
            if (this.sessionId) {
                await this.pipeClient.sendCommand('debug_stop', {
                    session_id: this.sessionId,
                });
            }
        }
        catch {
            // 忽略关闭错误
        }
        this.pipeClient.disconnect();
        this.sessionId = null;
        this.variableHandles.clear();
        this.sendResponse(response);
    }
    // ---- helpers ----
    async doContinue() {
        try {
            const result = await this.pipeClient.sendCommand('debug_continue', {
                session_id: this.sessionId,
            });
            this.currentLine = this.toVscodeLine(result.current_line ?? this.currentLine + this.lineOffset);
            this.currentColumn = result.current_column ?? this.currentColumn;
            if (result.is_complete) {
                this.sendEvent(new debugadapter_1.TerminatedEvent());
            }
            else if (result.hit_breakpoint) {
                this.sendEvent(new debugadapter_1.StoppedEvent('breakpoint', 1));
            }
            else {
                this.sendEvent(new debugadapter_1.TerminatedEvent());
            }
        }
        catch (e) {
            this.sendEvent(new debugadapter_1.TerminatedEvent());
        }
    }
    inferPipeName() {
        if (!this.scriptPath)
            return 'unknown';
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
exports.UCMDDebugSession = UCMDDebugSession;
// 启动入口 — VSCode 将此文件作为独立进程运行
log('=== UCMD Debug Adapter starting ===');
UCMDDebugSession.run(UCMDDebugSession);
//# sourceMappingURL=debugAdapter.js.map