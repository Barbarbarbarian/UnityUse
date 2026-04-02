"use strict";
Object.defineProperty(exports, "__esModule", { value: true });
exports.activate = activate;
exports.deactivate = deactivate;
/**
 * UCMD Debug Adapter 扩展入口
 *
 * VSCode 通过 contributes.debuggers.program 配置自动启动 debug adapter，
 * 入口仅用于需要时注册额外功能（当前为最小入口）。
 */
function activate(_context) {
    // Debug adapter 由 VSCode 根据 package.json 中的
    // contributes.debuggers.program 配置自动启动（out/debugAdapter.js）。
    // 此处无需额外注册。
}
function deactivate() {
    // 无需清理
}
//# sourceMappingURL=extension.js.map