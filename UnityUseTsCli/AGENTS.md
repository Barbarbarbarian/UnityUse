# UnityUseTsCli 开发指南

本目录的维护上下文——改这里的代码前先读（harness 在此目录工作时会自动加载）。
共享库的纪律见 [UnityUseTsCore/AGENTS.md](../UnityUseTsCore/AGENTS.md)。

## 这是什么

C# CLI（`UnityUseCli/`，即 `UnityUse.exe`）的 TypeScript 引擎：同一套冻结的命令面——命令、
别名、参数规则、退出码、`--json` 契约、文本输出——打包成单文件、零依赖的 `dist/UnityUse.mjs`
（Node 18+，bun 可直接跑）。存在的理由：部分 Skill 分发平台不接受二进制文件。

**对等是契约**：SKILL.md、agent 记忆、用户脚本都锚定 C# 引擎的行为，这里不"顺手改进"。
C# 引擎的怪癖同样照搬——例如 `find_objects -t=Button` 报 `Unknown option: -t=Button`（usage
写着 `-t=<TypeName>`，但单横线选项不拆 `=值`，只有 `--type=` 可用）。要改行为：先改 C#
引擎，再重录黄金（见下），不要在 TS 侧单独 diverge。

## 常用命令

```sh
cd UnityUseTsCli
pnpm install
pnpm run check        # tsc --noEmit（含 UnityUseTsCore 的 src 与 tests）
pnpm test             # node tests/all.ts：共享库测试 + 本包单元测试 + 黄金回放，进程内直跑
pnpm run build        # tsdown → dist/UnityUse.mjs
pnpm run test:bundle  # 黄金用例逐条经子进程跑构建产物；node tests/smoke-bundle.ts <运行时路径> 可换运行时
node tests/<name>.test.ts   # 单跑一个测试文件
```

测试方式与 dsh-plugin 相同：Node 原生 TS 类型剥离、进程内直跑，不用 `node --test` / `tsx`
（它们要 spawn 子进程，受限环境下 EPERM）。因此代码只能用**可擦除的 TS 语法**
（无 enum / 参数属性 / namespace / 装饰器）——写了就跑不起来。

## 对等机制（本目录的核心）

- **命令表**是 `tools/cli-help-baseline.json`（C# `help --json` 的冻结基线，`CliHelpManifestTests`
  锁的那份），`src/table.ts` 直接 import；**`help <cmd>` 的长文本**是 `src/command-details.json`。
  两者都是从 C# 引擎提取的数据——不手写、不手改，TS 的 `help` 因此不可能与 C# 漂移
- **黄金**：`tests/golden-cases.ts` 列用例 →
  `node tests/record-golden.ts <UnityUse.exe>` 让 C# 引擎在干净的临时目录里逐条跑一遍，把
  stdout / stderr / exit code、发给 Unity 的请求、写下的 `.unityuse/connection` 录进
  `tests/golden/*.json`（同时重新提取 command-details.json）→ `tests/golden.test.ts` 用 `run()`
  进程内回放并逐字段比较。回放时起同样的脚本实例，连接是真的
- **脚本 Unity**（`tests/fake-unity.ts`）：一个用例可以带若干"实例"——监听**真实命名管道**
  （Windows `\\.\pipe\unity_use_<name>_<hash>`，Unix 是 `CoreFxPipe_` socket，正是两个引擎找
  编辑器的地方）或 127.0.0.1 上的 TCP（远程 Player，可带配对令牌，走真实服务端的挑战-应答
  门）。每个命令的应答由用例脚本化；也能让它闭嘴、断连、吐垃圾字节
- **黄金必须与机器无关**（录制机上有真实编辑器在跑，CI 上一个都没有）。所以：
  - 脚本实例要么被显式寻址（`pair <name>` / 管道名 / 路径 / `host:port`），要么经只命中它的
    `scan` 查询找到；"唯一实例"类快捷路径录不了（录制机上它永远不唯一）——`pair` 无参的用例
    用**两个**脚本实例，让 cwd 规则或歧义分支确定地触发
  - 会**列出全部在线实例**的输出（`pair` 的 not-found / 歧义报错）给用例标
    `listsInstances: true`：比较时只留脚本实例（其余行丢弃、重新编号、排序——顺序是操作系统的
    枚举顺序）。没标的用例，归一化器绝不碰带编号的行，免得吞掉别的命令的输出
  - `--json` 下的实例清单嵌在 JSON 字符串里，没法安全裁剪——不做黄金，由
    `tests/pairing.test.ts` 断言（`pair-ambiguous-json`）
  - 归一化（`tests/golden.ts` 的 `normalizeGolden`）：CRLF→LF；运行目录、脚本实例的工程路径、
    管道名、TCP 端口→`<CWD>` / `<PROJECT:name>` / `<PIPE:name>` / `<PORT:name>`（原样与
    JSON 转义两种形态都换），其后紧跟的路径分隔符→`/`（C# 在 Windows 上录、CI 在 Linux 上重录）；
    "N other instance(s) live" 整句删掉、`found N instances` /
    `N live instances match` 的计数→`<N>`；版本与 build 串→`<VERSION>` / `<BUILD>`；
    引擎专属细节→`<ENGINE-ERROR>`（`[UnityUse] ERROR:` 行）、`<SOCKET-ERROR>`、`<JSON-ERROR>`
  - 请求列表（`requests`）按实例分组、实例名排序（探测顺序是枚举顺序），实例内保持到达顺序；
    `auth` 的 proof→`<PROOF>`（每次连接的 nonce 都不同；proof 对不对体现在输出里）
  - 哨兵：`golden.test.ts` 断言没有任何黄金文件含运行目录名、用户目录、Windows / Linux 的
    用户路径——录制时漏掉的本机信息进不了仓库
- **CI**：`build` job 用刚构建的 UnityUse.exe 重录并 `git diff --exit-code`——C# 输出变了而
  TS 引擎没跟上就红；`ts` job 在 ubuntu 上回放
- **移植或修改一个命令**：读 C# 命令文件 → 写 `src/commands/` 里的实现并注册 → 在
  golden-cases.ts 加用例（成功、参数错误路径、空结果、失败信封、`--json`）→ 重录 → 回放
  由红转绿。红的时候看 diff 定位，不要凭记忆改期望值——期望值只能来自 C# 引擎的输出
- **录不了黄金的流程**用带脚本发现范围的单元测试覆盖（`tests/autoConnect.test.ts`）：把
  `ConnectOptions.discover` / `listLocal` 换成返回固定实例列表的函数，就能在开着真实编辑器的
  机器上测"唯一实例""歧义""一个都没有"这些分支——连上的仍是真实的脚本实例

## 结构

```
src/main.ts          进程接线：argv、真实 stdout/stderr、信号、退出码
src/run.ts           run(argv, io, options) → 退出码；剥全局 --json；装配解释器
src/interpreter.ts   命令注册表（大小写不敏感，别名是第二个键）、help、run 批处理、兜底错误
src/args.ts          ParseFlags 移植 + 严格值解析 + Levenshtein did-you-mean
src/context.ts       RunContext（C# 里的静态状态：JsonMode / ExitCode / Console / 环境）+ writeError + ExitNow
src/exitCodes.ts     退出码 = f(error.type)
src/jsonText.ts      System.Text.Json 兼容写出
src/logger.ts        Logger：Error 上 stderr 并进日志文件；Info / Debug 只进日志文件
src/table.ts         冻结命令面
src/connection/      UnityUseCore 连接层的移植
  pipeName.ts        管道命名约定、工程路径比较（大小写、分隔符、链接）
  pairing.ts         PairingPolicy：一个 pair 参数（或无参）指哪个实例——纯函数
  config.ts          .unityuse/connection 的读写（ConfigManager）
  enumerate.ts       本地管道枚举（NamedPipeEnumerator）
  manager.ts         连接 + ping 验证、TCP 配对鉴权、一次命令的收发、探测、信封校验
  beacon.ts          LAN 发现（UDP 探测，只在 --include-lan 时发生）
  autoConnect.ts     命令怎么拿到连接：保存的配对 → 自愈 / 宽限 → 自动配对（UnityCommandBase）
  errors.ts          四种失败：Protocol / ResponseTimeout / ResponseReceive / TransientConnection
src/commands/        Unity 命令实现的注册表（index.ts）；shared.ts 是公共输出助手
tests/               fake-unity、golden-*、record-golden、smoke-bundle、helpers + 单元测试
```

## 约定

- **一切经 `run(argv, io, options)`**：除 `main.ts` 外不碰 `process.stdout` / `process.exit`。
  命令拿到 `ctx`（RunContext）；报错只用 `writeError(ctx, message, type)`，立即退出用
  `exitWithCurrentCode(ctx)`（抛 `ExitNow`）。**相对路径一律按 `ctx.cwd` 解析**——进程内测试
  的工作目录不是进程的 cwd，直接 `readFileSync('x')` 会读错地方
- **流纪律**：stdout 只有数据；连接公告、`_reminder`、错误全走 stderr。`--json` 下本地失败的
  信封走 stderr、stdout 保持空（管道可以无条件接 jq）
- **TS 自己写出的 JSON 一律经 `jsonText.ts`**：System.Text.Json 的默认编码器会转义
  `" & ' + < >` 加反引号，以及全部非 ASCII（大写十六进制 `\uXXXX`），`JSON.stringify` 不会——
  直接用 `JSON.stringify` 就与 C# 输出差一个字节。从线上来的数字用 `RawNumber` 保原样
  （`1.0` 不能变成 `1`，20 位的 id 不能丢精度）
- **选项名大小写**：每个命令的 `FlagSpec` 必须写明 `ignoreCase`，照抄 C# 那个命令的
  `HashSet` 比较器——多数是 `OrdinalIgnoreCase`，个别用默认比较器（区分大小写）
- **发命令的命令走 `runWithConnection(ctx, action)`**：拿到的是已通过 ping 验证的连接，
  action 里只管 `connection.sendCommand(command, parameters, timeoutMs)`。action 抛出的四种
  错误由它映射成退出码——发出去之后超时（timeout, 5）和断连（connection, 3）**绝不重发**，
  只有"发出之前"的瞬态故障才自动重试一次
- **连接 = TCP/管道连通 + ping 应答**，两个阶段各有截止时间（连接 10s，ping 3s）。任何
  "等一个可能永远不来的应答"都必须有截止时间——漏一个就是挂死，不是报错
- **ping 的结果按模型读**：缺字段取模型默认值，类型不对算 `Malformed ping response`（C# 的
  模型绑定就是这么严）。别把线上 JSON 原样透传成结果
- **版本号注入**：tsdown 0.14.2 的 `define` / `env` 静默不生效（实测），版本与 build 串由
  `tsdown.config.ts` 的插件在打包时替换 `src/buildInfo.ts`；从源码直跑时看到的是占位符
  `0.0.0-dev`。`package.json` 的 version 由 `tools/sync-package-version.ps1` 同步，勿手改

## 有意的差异

- 换行一律 LF（C# 引擎在 Windows 上是 CRLF）
- 颜色只在 TTY 上以 ANSI 输出（C# 走 `Console.ForegroundColor`，重定向时同样没有转义）
- `version` 的 build 串带 `.ts` 后缀（`1.0.1+<sha>.ts`），便于支持时分辨引擎
- `[UnityUse] ERROR:` 只有一行：C# 引擎把异常的整个调用栈也打到 stderr，这里把栈写进
  日志文件（`UNITYUSE_LOG_FILE`）
- 引擎专属的文字不同：JSON 解析失败的具体原因、socket 错误的系统文案、异常类名
  （`Unity is not responding (<类名>: …)`）。给 agent 的指引部分一致

## 契约对齐方式

C# 侧行为变了 → 重录黄金 → 测试变红 → 改 TS 实现。

## 验证记录

- 2026-12-10：71 个黄金用例（入口形式、help 全部 30 个命令的长文本、version、print / cwd、
  批处理、分发错误）与已发布的 UnityUse.exe 1.0.1 逐字节一致——进程内回放，以及构建产物
  `dist/UnityUse.mjs` 在 Node 24.12、Node 18.20、bun 1.3.9 下的子进程回放均全绿
- 2026-12-11：112 个黄金用例（新增 `scan`、`pair`——本地编辑器的各种寻址方式、无参的 cwd /
  歧义分支、TCP Player 的配对令牌、拒绝连接、主循环卡死的编辑器）与已发布的 UnityUse.exe
  1.0.1 的输出、退出码、发给 Unity 的请求、保存的配对逐字段一致；同一台机器两次录制逐字节
  相同，用仓库源码现构建的 UnityUse.exe（CI 重录用的那份）重录结果也相同。连接层决策表移植自 `tools/ConnectionLogicTests.cs`（`tests/pairing.test.ts`、
  `tests/pipeName.test.ts`）；自动连接的"列全部实例"分支由脚本发现范围的单元测试覆盖
  （`tests/autoConnect.test.ts`）。全套 256 项在进程内通过；`dist/UnityUse.mjs` 在 Node 24.12、
  Node 18.20、bun 1.3.9 下的子进程回放各 113 项全绿
