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
pnpm run test:bundle  # 黄金用例逐条经子进程跑构建产物；node tests/smoke-bundle.ts <node路径> 可换运行时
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
  stdout / stderr / exit code 录进 `tests/golden/*.json`（同时重新提取 command-details.json）→
  `tests/golden.test.ts` 用 `run()` 进程内回放并逐字节比较。比较前归一化：CRLF→LF、运行目录→
  `<CWD>`、版本与 build 串→`<VERSION>` / `<BUILD>`
- **CI**：`build` job 用刚构建的 UnityUse.exe 重录并 `git diff --exit-code`——C# 输出变了而
  TS 引擎没跟上就红；`ts` job 在 ubuntu 上回放
- **移植或修改一个命令**：读 C# 命令文件 → 写 `src/commands/` 里的实现并注册 → 在
  golden-cases.ts 加用例（成功、参数错误路径、空结果、失败信封、`--json`）→ 重录 → 回放
  由红转绿。红的时候看 diff 定位，不要凭记忆改期望值——期望值只能来自 C# 引擎的输出

## 结构

```
src/main.ts          进程接线：argv、真实 stdout/stderr、信号、退出码
src/run.ts           run(argv, io, options) → 退出码；剥全局 --json；装配解释器
src/interpreter.ts   命令注册表（大小写不敏感，别名是第二个键）、help、run 批处理、兜底错误
src/args.ts          ParseFlags 移植 + 严格值解析 + Levenshtein did-you-mean
src/context.ts       RunContext（C# 里的静态状态：JsonMode / ExitCode / Console / 环境）+ writeError + ExitNow
src/exitCodes.ts     退出码 = f(error.type)
src/jsonText.ts      System.Text.Json 兼容写出
src/table.ts         冻结命令面
src/commands/        Unity 命令实现的注册表（index.ts）
tests/               golden-cases / golden / record-golden / smoke-bundle + 单元测试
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
- **版本号注入**：tsdown 0.14.2 的 `define` / `env` 静默不生效（实测），版本与 build 串由
  `tsdown.config.ts` 的插件在打包时替换 `src/buildInfo.ts`；从源码直跑时看到的是占位符
  `0.0.0-dev`。`package.json` 的 version 由 `tools/sync-package-version.ps1` 同步，勿手改

## 有意的差异

- 换行一律 LF（C# 引擎在 Windows 上是 CRLF）
- 颜色只在 TTY 上以 ANSI 输出（C# 走 `Console.ForegroundColor`，重定向时同样没有转义）
- `version` 的 build 串带 `.ts` 后缀（`1.0.1+<sha>.ts`），便于支持时分辨引擎

## 契约对齐方式

C# 侧行为变了 → 重录黄金 → 测试变红 → 改 TS 实现。

## 验证记录

- 2026-12-10：71 个黄金用例（入口形式、help 全部 30 个命令的长文本、version、print / cwd、
  批处理、分发错误）与已发布的 UnityUse.exe 1.0.1 逐字节一致——进程内回放，以及构建产物
  `dist/UnityUse.mjs` 在 Node 24.12、Node 18.20、bun 1.3.9 下的子进程回放均全绿
