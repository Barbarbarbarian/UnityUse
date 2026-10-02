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
│   │   ├── envelope.ts   #   {id,command,parametersJson} / {id,success,result|error}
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

工具（均为 stateless 短连接，不会占住单实例管道饿死 CLI/MCP）：

- `unity_use_get_logs` — 读控制台日志（level/filter/count）
- `unity_use_execute_script` — 执行 UCMD 脚本（注意：return_value 不回显，脚本内
  `Debug.Log` 后用 `unity_use_get_logs` 读）
- `unity_use_list_hierarchy` — 场景层级

Unity 目标解析：工具参数 `project`（→ `unity_use_<project>` Editor 管道），
否则当前工作目录的 `.unityuse/connection`（与 CLI 同一配置文件）。

## 版本注意

`peerDependencies` 当前为 `*`：正式使用前应对齐你运行中的 DSH 版本
（plugin-manager 安装时做 peer 兼容检查，不匹配会拒绝安装）。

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
