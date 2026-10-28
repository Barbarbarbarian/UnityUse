# dsh-plugin 开发指南

本目录的维护上下文——改这个插件的代码前先读（harness 在此目录工作时会自动加载）。
用户向说明（安装 / 工具面 / 目标解析）见 [README.md](README.md)。

## 模块纪律

- **结构**：`src/core/`（可摘除的协议核心：`protocol.ts` 帧编解码、`envelope.ts` 信封、
  `connection.ts` 连接目标解析、`client.ts` stateless 客户端）｜`src/node/transport.ts`
  （唯一碰 Node I/O 的地方：named pipe / TCP）｜`src/dsh/index.ts`（Cordis 插件，工具注册，
  本包唯一的 DSH 面）｜`tests/core/`（协议/信封契约测试 + 边界守卫）
- **依赖边界**：`src/core/` 不得 import `node:*`、`@deepseek-ai/*`，也不得反向引用
  `dsh/`、`node/`——`tests/core/boundary.test.ts` 把这条变成测试失败，不是口头约定。
  将来的 TS CLI / MCP / 独立客户端 = `core/` + 一个新 transport/入口
- **契约对齐方式**：C# 侧行为变了 → 先改 `tests/core/envelope.test.ts` 的 fixture，再改代码
- **文档工具内容**：单一源是仓库 `Docs/Embedded/{script_ref,usl_ref,workflow}/*.md`（与 C#
  二进制 EmbeddedResource、MCP 工具、skill 包 references/ 同源），安装时经 `prepack` 拷贝
  随包分发（`dsh-plugin/Docs/` 是构建产物，已 gitignore）；运行时优先读随包副本（模块相对
  定位），会话工作区的 `Docs/Embedded` 作开发兜底

## 常用命令

```sh
cd dsh-plugin
pnpm install
pnpm run check    # tsc --noEmit
pnpm test         # node tests/core/*.test.ts 进程内直跑
pnpm run build    # tsdown → lib/
```

## 联调（对真实编辑器）

```sh
node scripts/smoke.ts [projectDir]      # 默认 C:/Users/zbn/Documents/Dev/Personal/UnitySandbox
node tests/dsh/sim.test.mjs             # 模拟 DSH exec 上下文直跑（需已构建 lib + fixture，编辑器在线）
node tests/dsh/register-smoke.test.mjs  # 无需编辑器：断言全部工具注册且 schema 合法 + 文档工具功能
```

smoke 五步：get_logs → 写 sentinel `.ucmd` 并 execute_script(delete_on_success) →
get_logs(filter) 回读验证 → list_hierarchy → 非法脚本拿结构化 errors[]。

## 线上契约（fixture 已入库）

1. **请求键是 snake_case**：C# 侧 `JsonNamingPolicy.SnakeCaseLower` 把 `ParametersJson`
   变成线上的 `parameters_json`——发 camelCase 会被服务端**静默丢弃**，所有命令
   按默认参数执行（症状：filter 不生效、"空脚本"执行成功）。envelope.test.ts 有专项断言
2. **单实例管道的重建窗口**：上一连接断开后服务端销毁重建管道实例，紧随其后的连接
   会 ENOENT。NetTransport.connect 对 ENOENT/EPIPE/ETIMEDOUT 做 250ms 间隔、
   5s 预算内的重试
3. **旧式失败帧 `{"Error": "..."}`**：CommandHandler 的兜底（handler 异常 / 未知命令 /
   响应超限）序列化时**不走** snake_case 策略也无 id——PascalCase 的 `Error` 字段
   （扩工具面时经 get_object 不存在路径实测踩中）。core 现把它合成为
   `success:false + HANDLER_ERROR`（CLI 的 `UnityCommandBase.ProcessResponse` 同样接受
   该形态）。业务失败（外层 success=true 但 result.success=false/errors[]）**不抛**，
   原样返回给 agent 自行检视——与 CLI 的信息保留策略一致
4. **get_logs 的 level 枚举是 all/error/warning/log**（管道层口径），不是 error/warning/info
   ——写错 `info` 会静默返回空

## 已知坑

- **插件模块缓存**：host 对 bundle 模块做了缓存——toggle/disable、remove/reinstall
  都不触发重载，**改代码后必须重启 profile**（subagent 会话同样不重载）
- **重启要彻底**：普通重开 app 不替换老 host——旧进程仍占 web 端口（19387）并缓存
  旧模块（症状：错误不带诊断 detail）。必须 Quit 到任务管理器里无残留
  `DeepSeek Harness.exe` 再启动
- **连接发现不能用相对路径 `readFileSync`**：它会解析到 host 进程启动目录（既不是会话
  工作区也不是工具执行目录），真实 DSH 会话里永远读不到。按优先级：
  `exec.agent.session.header.cwd`（DSH sessionCwd 约定）下的 `.unityuse/connection`
  → 进程 cwd 兜底；两者都失败时错误附诊断（last error / base / cwd）

## 版本注意

`peerDependencies` 已按本机 harness 检出收紧：`@deepseek-ai/cordis ^4.0.4`
（vendored，不参与 runtime 兼容检查）、`@deepseek-ai/dsh-tools` / `dsh-util-values`
`^0.2.0-rc.2`。plugin-manager 对 `@deepseek-ai/dsh*` peer 做 runtime 语义化版本检查
（含 prerelease），不匹配会在安装/启动时拒绝。升级 DSH 后若被拒，同步更新这里的范围。

## 开发环境要点（本机特有，均已配置好）

- **类型检查**：`tsconfig.json` 的 `paths` 把 `@deepseek-ai/*` 映射到本地
  `../deepseek-harness` 检出的**已构建** `lib/types/*.d.ts`（源码路径会追逐整个
  workspace 依赖链，勿改回 src）。若 harness 检出不在该位置或未 `pnpm run build`，
  `pnpm run check` 会因找不到模块而失败——只影响 `src/dsh/`，`src/core/` 无此依赖
- **pnpm 11**：配置在 `pnpm-workspace.yaml`（不是 `.npmrc`）。`autoInstallPeers: false`
  是硬前提——`@deepseek-ai/*` 不在公共 npm 上，自动安装 peers 会 404。
  `nodeLinker: hoisted` 规避 junction 解析问题
- **测试**：`node tests/core/*.test.ts` 进程内直跑（Node 24 原生 TS 类型剥离，
  零构建、零子进程）。不要改回 `node --test` / `tsx`——它们要 spawn 子进程，
  在受限环境下会 EPERM

## 验证记录

- 2026-10-09：smoke 对 UnitySandbox 全绿；同日扩工具面双重验证——构建产物直连真实
  编辑器 9 项全绿（ping / get_object / find_objects / execute_code / 带参 list_hierarchy /
  find_references / get_logs / usl_status / 旧式错误帧），完整重启 host 后真实会话复验通过
- 2026-10-09：真实会话三工具均不传 `project`、仅靠会话 cwd 下的 `.unityuse/connection`
  成功（session-cwd 修复的活体验证）
- 2026-10-10：desktop profile + 两个编辑器实测——list_hierarchy 完整层级、execute_script
  的 return_value/output/unity_console_errors/delete_on_success 正确、get_logs 的
  filter/level/count 正常、无目标时结构化错误符合预期
