import * as vscode from 'vscode';

/**
 * UCMD Debug Adapter 扩展入口
 *
 * VSCode 通过 contributes.debuggers.program 配置自动启动 debug adapter，
 * 入口仅用于需要时注册额外功能（当前为最小入口）。
 */
export function activate(_context: vscode.ExtensionContext): void {
    // Debug adapter 由 VSCode 根据 package.json 中的
    // contributes.debuggers.program 配置自动启动（out/debugAdapter.js）。
    // 此处无需额外注册。
}

export function deactivate(): void {
    // 无需清理
}
