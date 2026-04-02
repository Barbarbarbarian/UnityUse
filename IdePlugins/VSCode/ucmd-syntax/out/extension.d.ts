import * as vscode from 'vscode';
/**
 * UCMD Debug Adapter 扩展入口
 *
 * VSCode 通过 contributes.debuggers.program 配置自动启动 debug adapter，
 * 入口仅用于需要时注册额外功能（当前为最小入口）。
 */
export declare function activate(_context: vscode.ExtensionContext): void;
export declare function deactivate(): void;
