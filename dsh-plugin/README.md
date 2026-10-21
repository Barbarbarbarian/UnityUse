# dsh-plugin — NovaUnityUse 的 DeepSeek Harness 插件

以 DSH 插件形式驱动 Unity Editor/Player，走**现有 stateless UnityUse 协议**（4 字节长度前缀
+ JSON，一命令一连接），与 UnityUseCli 平级——不改协议、不改 UnityUsePackage。

## 目录结构（约定：core 可摘除）

```
dsh-plugin/
├── package.json          # DSH bundle 清单（dsh.bundle.patch → cordis.patch.yml）
├── cordis.patch.yml      # profile 启用本 bundle 时插入的插件行
├── tsconfig.json / tsdown.config.ts
├── src/
│   ├── core/             # ★ 可摘除的协议核心：零 Node、零 DSH 依赖
│   │   ├── protocol.ts   #   帧编解码（镜像 C# PipeProtocol，失步即弃）
│   │   ├── envelope.ts   #   {id,command,parameters_json} / {id,success,result|error}
│   │   ├── connection.ts #   .unityuse/connection 解析、pipe 名推导、IsRemote
│   │   ├── client.ts     #   stateless 请求客户端（Transport 注入）
│   │   └── index.ts      #   摘除入口
│   ├── node/transport.ts #   唯一碰 Node I/O 的地方（named pipe / TCP）
│   └── dsh/index.ts      #   Cordis 插件：工具注册（本包唯一的 DSH 面）
└── tests/core/           # 协议/信封契约测试 + 边界守卫
```

**纪律**：`src/core/` 不得 import `node:*`、`@deepseek-ai/*`，也不得反向引用
`dsh/`、`node/`——`tests/core/boundary.test.ts` 把这条变成测试失败，不是口头约定。
将来的 TS CLI / MCP / 独立客户端 = `core/` + 一个新 transport/入口，半小时的事。

契约对齐方式：C# 侧行为变了 → 先改 `tests/core/envelope.test.ts` 的 fixture，再改代码。

## 常用命令

```sh
cd dsh-plugin
pnpm install
pnpm run check    # tsc --noEmit
pnpm test         # node --test（经 tsx）
pnpm run build    # tsdown → lib/
```

## 安装到 profile

```sh
dsh plugin --profile <name> add <repo>/dsh-plugin
dsh --profile <name> --dump-config   # 应看到 "# == @novaunity/client-plugin-dsh" 层
```

工具（均为 stateless 短连接，不会占住单实例管道饿死 CLI/MCP）——**与 CLI/MCP 工具面对齐**
+ 三个文档工具（24 个，参数文档共用 `../Docs/Tools.md`，参数名即管道层 snake_case）：

| 分组 | 工具 |
|---|---|
| 状态 | `unity_use_ping` |
| 发现 | `unity_use_scan`（本地枚举 `unity_use_*` 管道，无需连接；多编辑器/跨工程任务——如"参考 A 工程配置 B 工程"——先用它拿 project 名，再以 `project` 参数定向） |
| 场景 | `unity_use_list_hierarchy`（path/depth/asset_path/scripts_only/…）、`unity_use_get_object`、`unity_use_find_objects`、`unity_use_find_references` |
| 日志 | `unity_use_get_logs`（level 枚举是 **all/error/warning/log**，与管道一致；另有 exclude/since） |
| 脚本 | `unity_use_execute_script`（文件形态 + args 注入）、`unity_use_execute_code`（内联，短探针首选）、`unity_use_list_addons`、`unity_use_refresh_assets` |
| 测试/性能 | `unity_use_scan_test`、`unity_use_run_tests`（异步 stub，用 get_logs since+filter 轮询）、`unity_use_profile_analyze` |
| 模式/交互 | `unity_use_play_mode`（wait 在插件侧轮询 ping.is_playing）、`unity_use_capture_screenshot`（返回 file_path，图像用宿主自己的读图工具看）、`unity_use_click_ui`、`unity_use_fill_inputfield` |
| 输入脚本 | `unity_use_run_usl`（wait 在插件侧轮询终态）、`unity_use_usl_status`、`unity_use_usl_abort` |
| 文档 | `unity_use_script_ref`、`unity_use_usl_ref`、`unity_use_workflow`（本地 markdown，无需 Unity 连接，见下） |

`wait` / `wait_timeout_sec` 是**插件侧**实现的等待（服务端 DTO 无这些字段，转发前剥离）；
`execute_script` Editor 侧为文件形态（写 `.ucmd` 进工程再传 `script_path`，响应带
`data.return_value`/`data.output`）；截图的 Game 视图帧末异步落盘，读文件前稍候。
未搬：`pair`（CLI 的交互式配对模式——DSH 侧每次调用独立解析目标，`.unityuse/connection` +
`project` 参数 + `unity_use_scan` 已覆盖；无配对状态可管理）、六个 `debug_*` 管道命令
（SteppableExecutor 调试会话——MCP/CLI 同样不封装，脚本调试走编辑器的 Script Debugger 窗口）。

**文档工具**（2026-10-11，对齐 `8703d57` 嵌入文档管线）：单一源是仓库的
`Docs/Embedded/{script_ref,usl_ref,workflow}/*.md`——与 C# 二进制 EmbeddedResource、
MCP 三工具、skill 包 references/ 共用同一批文件。插件安装时经 `prepack`
拷贝 `Docs/Embedded/` 随包分发（`dsh-plugin/Docs/` 是构建产物，已 gitignore），
运行时优先读**随包副本**（模块相对定位），会话工作区里的 `Docs/Embedded` 作开发兜底；
无参调 overview，未知 section 报错并列出可用项（与 MCP 行为一致）。

Unity 目标解析：工具参数 `project`（→ `unity_use_<project>` Editor 管道），
否则当前工作目录的 `.unityuse/connection`（与 CLI 同一配置文件）。

## 联调（对真实编辑器）

```sh
node scripts/smoke.ts [projectDir]   # 默认 C:/Users/zbn/Documents/Dev/Personal/UnitySandbox
```

五步：get_logs → 写 sentinel .ucmd 并 execute_script(delete_on_success) →
get_logs(filter) 回读验证 → list_hierarchy → 非法脚本拿结构化 errors[]。
2026-10-09 对 UnitySandbox 全绿。

**DSH 侧实测（2026-10-10，desktop profile + 两个编辑器）**：三个工具经
plugin_manager 以 `file:` 链接安装后全部通过——list_hierarchy 返回完整层级、
execute_script 的 return_value/output/unity_console_errors/delete_on_success 正确、
get_logs 的 filter/level/count 正常、无目标时结构化错误符合预期。
另有模拟 DSH exec 上下文的直跑脚本 `node tests/dsh/sim.test.mjs`（依赖已构建
lib 与 fixture `tests/dsh/test-workspace/.unityuse/connection`，指向
unitysandbox——需要编辑器在线）；`node tests/dsh/register-smoke.test.mjs` 无需
编辑器，断言 23 个工具全部注册且 schema 合法。扩面后的新命令 2026-10-09 双重
验证通过：构建产物直连真实编辑器 9 项全绿（ping/get_object/find_objects/
execute_code/带参 list_hierarchy/find_references/get_logs/usl_status/
旧式错误帧），完整重启 host 后在真实会话内复验（ping/execute_code/find_objects/
带参 list_hierarchy/get_logs(level=error)/旧式错误形态均正确）。

**插件模块缓存**：host 对 bundle 模块做了缓存——toggle/disable、remove/reinstall
都不触发重载，改代码后必须重启 profile（subagent 会话同样不重载）。

### 连接发现（session-cwd，2026-10-10 修复）

`.unityuse/connection` 自动发现**不能**用相对路径 `readFileSync`——它解析到 host
进程启动目录（`...\deepseek-harness`），既不是会话工作区也不是工具执行目录，
真实 DSH 会话里永远读不到。现按优先级：`exec.agent.session.header.cwd`（DSH
sessionCwd 约定）下的 `.unityuse/connection` → 进程 cwd 下的兜底；两者都失败时
错误附诊断（last error / base / cwd）。

**真实会话验证（2026-10-09，desktop profile 完整重启后）**：三工具均不传 `project`、
仅靠会话 cwd 下的 `.unityuse/connection` 成功——get_logs filter 回读 sentinel、
list_hierarchy 全层级、execute_script 的 return_value/output/delete_on_success 正确。
验证时踩到一个坑：普通重开 app 并不会替换老 host——10 月 3 日启动的旧进程仍占着
web 端口（19387）并缓存着修复前的模块（症状：错误不带诊断 detail）。必须彻底 Quit
到任务管理器里无残留 `DeepSeek Harness.exe` 再启动。

### 联调中钉死的线上契约（fixture 已入库）

1. **请求键是 snake_case**：C# 侧 `JsonNamingPolicy.SnakeCaseLower` 把 `ParametersJson`
   变成线上的 `parameters_json`——发 camelCase 会被服务端**静默丢弃**，所有命令
   按默认参数执行（症状：filter 不生效、"空脚本"执行成功）。envelope.test.ts 有专项断言
2. **单实例管道的重建窗口**：上一连接断开后服务端销毁重建管道实例，紧随其后的连接
   会 ENOENT。NetTransport.connect 对 ENOENT/EPIPE/ETIMEDOUT 做 250ms 间隔、
   5s 预算内的重试
3. **旧式失败帧 `{"Error": "..."}`**：CommandHandler 的兜底（handler 异常 / 未知命令 /
   响应超限）序列化时**不走** snake_case 策略也无 id——PascalCase 的 `Error` 字段。
   2026-10-09 扩工具面时经 get_object 不存在路径实测踩中；core 现把它合成为
   `success:false + HANDLER_ERROR`（CLI 的 `UnityCommandBase.ProcessResponse` 同样接受
   该形态）。业务失败（外层 success=true 但 result.success=false/errors[]）**不抛**，
   原样返回给 agent 自行检视——与 CLI 的信息保留策略一致
4. **get_logs 的 level 枚举是 all/error/warning/log**（管道层口径），不是 error/warning/info
   ——早期版本写错过，`info` 会静默返回空（2026-10-09 修正）

## 版本注意

`peerDependencies` 已按本机 harness 检出收紧（2026-10-09）：`@deepseek-ai/cordis ^4.0.4`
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

## 已知边界 / 将来

- 真正的服务端事件推送需要 Unity 侧**加法**（如独立通知管道），协议帧格式不变——
  本版刻意不做，"实时感"由面板/轮询产生
- `src/dsh/` 目前只有 Host 半工具；Web 面板（client 半）是下一步的自然扩展
- UDP beacon 自动发现未实现（`.unityuse/connection` / 显式 project 已覆盖主要场景）
