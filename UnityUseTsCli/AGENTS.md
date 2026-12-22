# UnityUseTsCli 开发指南

本目录的维护上下文——改这里的代码前先读（harness 在此目录工作时会自动加载）。
共享库的纪律见 [UnityUseTsCore/AGENTS.md](../UnityUseTsCore/AGENTS.md)。

## 这是什么

C# CLI（`UnityUseCli/`，即 `UnityUse.exe`）的 TypeScript 引擎：同一套冻结的命令面——命令、
别名、参数规则、退出码、`--json` 契约、文本输出——打包成单文件、零依赖的 `dist/UnityUse.mjs`
（Node 18+，bun 可直接跑）。存在的理由：部分 Skill 分发平台不接受二进制文件。
命令面已经完整：冻结表里的 30 个命令（5 个本地命令 + 25 个 Unity 命令）全部有实现，
`tests/cli.test.ts` 断言没有哪一个落回占位。

**对等是契约**：SKILL.md、agent 记忆、用户脚本都锚定 C# 引擎的行为，这里不"顺手改进"。
C# 引擎的怪癖同样照搬——例如 `find_objects -t=Button` 曾在 C# 引擎被当整个选项名拒绝（NU-175 修好后
两个引擎都接受 `-t=Button` 了），黄金里留着重录前后的这条痕迹。要改行为：先改 C# 引擎，再重录黄金
（见下），不要在 TS 侧单独 diverge。有意的例外——换行、颜色、引擎专属措辞这类——逐条记在"有意的差异"里。

## 常用命令

```sh
cd UnityUseTsCli
pnpm install
pnpm run check        # tsc --noEmit（含 UnityUseTsCore 的 src 与 tests）
pnpm test             # node tests/all.ts：共享库测试 + 本包单元测试 + 黄金回放，进程内直跑
pnpm run build        # tsdown → dist/UnityUse.mjs，再把 Docs/Embedded 拷成 dist/references/（文档命令读它）
pnpm run test:bundle  # 黄金用例逐条经子进程跑构建产物；node tests/smoke-bundle.ts <运行时路径> 可换运行时
node tests/<name>.test.ts   # 单跑一个测试文件
node tests/record-golden.ts <UnityUse.exe 路径> [--only id1,id2]   # 重录黄金（从 UnityUseTsCli 下运行）；可只录几条
UNITYUSE_GOLDEN_ONLY=id1,id2 node tests/golden.test.ts              # 只回放这几条（smoke-bundle.ts 认同一个变量）
```

`--only` / `UNITYUSE_GOLDEN_ONLY` 是迭代的捷径：改一条用例后几秒钟就能录完、回放完。提交前仍然整体录、整体放
（CI 两个方向都是全量）。`--only` 也照样核对文档命令（见"对等机制"）。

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
    引擎专属细节→`<ENGINE-ERROR>`（`[UnityUse] ERROR:` 行）、`<SOCKET-ERROR>`、`<JSON-ERROR>`；
    开头已经说清是什么错、后半句是引擎自己措辞的消息只留开头——`Invalid JSON for --args: <ARGS-ERROR>`、
    `Failed to read --args-file '<名字>': <FILE-ERROR>`（C# 报 .NET 的异常文案，这里报 Node 的）。这条规则
    对文本行和 `--json` 信封里的同一句话各写一次；信封里默认编码器把单引号写成 `\u0027`，先还原成 `'` 再比
  - 请求列表（`requests`）按实例分组、实例名排序（探测顺序是枚举顺序），实例内保持到达顺序；
    `auth` 的 proof→`<PROOF>`（每次连接的 nonce 都不同；proof 对不对体现在输出里）；请求 id→`<ID>`
    （引擎自己生成的 GUID，`--json` 透传的响应里带着它）。`await_log` 每轮轮询都是一次新连接
    （`ping`、TCP 上还有 `auth`、然后同一个 `get_logs`）：某实例第一次 `get_logs` 之后的重复轮次全部
    折进第一轮——一秒之内轮询了几次是时序，不是契约
  - 哨兵：`golden.test.ts` 断言没有任何黄金文件含运行目录名、用户目录、Windows / Linux 的
    用户路径——录制时漏掉的本机信息进不了仓库
  - 录制机不是静止的。一条用例只有 `requests` 与黄金不同、输出和退出码全同（见过一次：bun 回放
    `pair-bad-port`，单独重放 30 次、整体再跑两遍都没有再现），先怀疑有别的进程探过脚本实例的管道——
    同一台机器上另一个会话跑 `scan` / `pair`，探的是全部 `unity_use_*`。冒烟脚本会把两边的请求清单都打出来；
    单独重放那一条（`UNITYUSE_GOLDEN_ONLY=<id> node tests/smoke-bundle.ts`），稳定复现才算引擎的问题
- **文档命令的正文不进黄金**（`tests/docSections.ts`）：章节的文本就是仓库自己的 `Docs/Embedded`
  （C# 引擎嵌进去的、本引擎读出来的都是它），几乎每个提交都在改，冻结 250 KB 进黄金学不到任何东西。
  查的是"引擎把文件原样打出来"——每一章、每一种能选中它的节名写法：本引擎进程内查
  （`tests/moreTools.test.ts`），C# 引擎每次录制时查（`record-golden.ts`，不过就让录制失败），构建产物
  在 bundle 冒烟里查（文件在它旁边是 `references/`，不读仓库）。黄金里只留不是正文的那些：未知章节的报错、
  参数检查（`docs-*`）
- **已配对目录里的命令**：`paired(id, argv, answering({ <command>: <frame> }))` 起一个按命令脚本化
  应答的实例，并在运行目录里放好指向它的 `.unityuse/connection`——不管录制机上有没有真实编辑器，
  命令都只连它。`project_path` 写 null：占位符在 Windows 上会把裸反斜杠带进 JSON 文档。
  `pairedCase(id, argv, instance, { files, stdin })` 在此之上多放几个文件（`--args-file` 读的）、
  或者往 stdin 里灌代码（`execute_stdin`）；`files` 里的 `.unityuse/connection` 顶替默认的那份
  （TCP 的配对是另一个写法）。不带 `stdin` 的用例，引擎的 stdin 是空设备
- **会变的应答**：`respond` 的值可以是 `{ first, then }`（`ScriptedSequence`）——该命令第一次被问
  答 `first`、之后答 `then`，用来演"日志在两轮轮询之间长出来"
- **应答帧**：`tests/frames.ts`——`fixture(name)` 读 `tests/fixtures/` 里**真实编辑器录下的帧**
  （逐字节保持 Unity 发出的样子，`--json` 是透传它的；录制机的路径已替换，id 是 `<ID>`）；
  `FRAMES.*` 是为没有录到的形态手工搭的帧，字段名与顺序照抄 Unity 侧的结果类（`Editor/Commands`、
  `Runtime/Commands`），每条帧的注释写清它演练哪个分支
- **CI**：`build` job 用刚构建的 UnityUse.exe 重录并 `git diff --exit-code`——C# 输出变了而
  TS 引擎没跟上就红；`ts` job 在 ubuntu 上回放
- **移植或修改一个命令**：读 C# 命令文件 → 写 `src/commands/` 里的实现并注册 → 在
  golden-cases.ts 加用例（成功、参数错误路径、空结果、失败信封、`--json`）→ 重录 → 回放
  由红转绿。红的时候看 diff 定位，不要凭记忆改期望值——期望值只能来自 C# 引擎的输出
- **录不了黄金的流程**用带脚本发现范围的单元测试覆盖（`tests/autoConnect.test.ts`）：把
  `ConnectOptions.discover` / `listLocal` 换成返回固定实例列表的函数，就能在开着真实编辑器的
  机器上测"唯一实例""歧义""一个都没有"这些分支——连上的仍是真实的脚本实例
- **黄金到不了的分支**（远程 Player、文件迟迟不落盘、NaN 坐标、带 NBSP 的 `--id`、POSIX 盘符路径在
  非 Windows 解析器下的行为……）由单元测试守着：`tests/moreTools.test.ts`、`tests/pairing.test.ts`
  直接调导出的函数，期望值同样来自 .NET 探针或 C# 源码

## 结构

```
src/main.ts          进程接线：argv、真实 stdout/stderr、信号、退出码
src/io.ts            CliIo：out（一行）/ write（原样，文档命令用）/ err（一行，可带样式）
src/run.ts           run(argv, io, options) → 退出码；剥全局 --json；装配解释器（表里没实现的命令落回占位）
src/interpreter.ts   命令注册表（大小写不敏感，别名是第二个键）、help、run 批处理、兜底错误
src/args.ts          ParseFlags 移植 + 严格值解析 + Levenshtein did-you-mean
src/context.ts       RunContext（C# 里的静态状态：JsonMode / ExitCode / Console / 环境）+ writeError + ExitNow
src/exitCodes.ts     退出码 = f(error.type)
src/jsonText.ts      System.Text.Json 兼容写出（默认 / 宽松两种编码器）
src/jsonElement.ts   JsonElement：记得自己原文的 JSON 文档（原文、数字记号、重复键、会抛的读）
src/envelope.ts      响应管线：--json 的透传 / 失败归一 / 契约变换；文本模式的 _reminder 与失败检查
src/dotnetNumber.ts .NET 的数字文本：double / float 的 ToString、F 与自定义格式、Math.Round
src/dotnetText.ts   .NET 的文本规则：char.IsWhiteSpace 的字符集、Trim / TrimEnd、IsNullOrWhiteSpace、
                     int / float 的 TryParse、DateTime.TryParse 的 ISO 8601 子集
src/docsRoots.ts     文档命令去哪里找文件（打包时被换成只有 references/ 的版本）
src/relaxedEscapes.ts 生成文件：宽松编码器仍会转义的码点区间（生成方式见下）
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
src/commands/        Unity 命令实现的注册表（index.ts）；shared.ts 是公共助手（发命令、读属性、--args、
                     参数字典、任务桩）；scriptResult.ts 是 execute_* 三个命令共用的结果渲染；
                     capture_screenshot.ts 与 profile_analyze.ts 导出自己的结果渲染（单元测试直接调）
scripts/copy-references.mjs  build 的后半段：Docs/Embedded/{workflow,script_ref,usl_ref} → dist/references/
dist/references/     构建产物的一部分：文档命令在 bundle 旁读它（skill 连同 UnityUse.mjs 一起分发）
tests/               fake-unity、frames + fixtures、golden-*、record-golden、smoke-bundle、docSections（文档命令怎么查）、
                     helpers + 单元测试
```

`src/relaxedEscapes.ts` 不手改：它是 .NET 的 `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` 在绑定的
运行时上实际转义的码点区间表。重新生成（在 UnityUseTsCli 下，探针是 net10.0 的文件式应用）：
`dotnet run tests/probes/RelaxedEscapes.probe.cs | node tests/generate-relaxed-escapes.ts`。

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
- **stdin 只经 `ctx.stdin`**（`redirected` = stdin 不是终端；`readAll()` 读到 EOF）：`execute_stdin` 先看
  `redirected`——是终端就不读（永远等不到 EOF）。读进来的代码**原样**上送：不裁空白、不去 BOM（.NET 的
  Console 读入不识别 BOM，U+FEFF 也不算 `char.IsWhiteSpace`——只灌一个 BOM 进去，两个引擎都把它当代码发出去）。
  进程内的测试用 `run()` 的 `options.stdin` 或 `makeHarness({ stdin })` 喂
- **C# 的文本规则走 `dotnetText.ts`，不要用 JS 的同名词**：`trim()` 的空白集与 `char.IsWhiteSpace` 两头都不一样
  （JS 多 U+FEFF、少 U+0085）；数字解析器（`int.TryParse` / `float.TryParse`）的空白集比 `char.IsWhiteSpace`
  **更窄**——只认 ASCII 空格和 U+0009–U+000D（NBSP / U+0085 / U+3000 都拒，见 `trimNumberWhite`）；`bool.TryParse`
  认的仍是 `char.IsWhiteSpace` 全集。`tryParseSingle` 照 `float.TryParse(NumberStyles.Float, InvariantCulture)`：
  单精度（`Math.fround`）、溢出成 `±Infinity`、下溢成带符号的 0、`NaN`/`Infinity` 不分大小写。
  `Date.parse` 也不是 `DateTime.TryParse`（它接受 `2026-02-30` 这种不存在的日期）。
  `tryParseTimestamp` 返回的是 .NET 那种**本地墙上时钟的 ticks**：带偏移的时间戳先换算到本机时区，不带的照原样——
  C# 比较的就是这个数
- **参数字典与单精度数**：`click_ui` / `fill_input_field` / `run_usl` 在 C# 里填一个稀疏的
  `Dictionary<string, object?>` 再缩进序列化成文本上送——这里走 `jsonDocument`（只写给定的键、保插入顺序、
  默认编码器、两格缩进）。`--pos` / `--at` 解析的是单精度浮点数（`Single` / `wireSingle`）：`NaN` 与 `±Infinity`
  **解析阶段通过**，真正往线上写的时候由 `wireSingle` 抛出 System.Text.Json 自己的拒绝文案——必须在
  `runWithConnection` 的 action 里序列化，好让拒绝和 C# 一样落进 connection 类错误（退出码 3）
- **`--args` 不是透传，是"读成 `Dictionary<string, object>` 再写出去"**（`asArguments`）：重复的键留在第一次
  出现的位置、取最后一次的值；字符串值按默认编码器重写（孤立代理项写成 `\uFFFD`）；其余值（数字、嵌套文档）
  原样抄。`--args-file` 优先于 `--args`，读文件时吃掉 BOM
- **等一个外部事件（`await_log`）**：目标只在开头发连一次并锁定（之后不重新解析，自动配对不会把等待悄悄挪到
  别的实例）；每轮都是一条新连接——连上、`get_logs`、断开——单实例的管道在两轮之间对别的客户端空着，域重载
  也只损失一轮；500ms 一轮，deadline 兜底，超时报 timeout 类（退出码 5）。无 `--since` 时首轮只记地板（已存在
  的最新匹配），之后只认严格更新的条目。`--json` 下由本侧合成的文档用**默认编码器**抄条目
  （`writeValueDefaultEncoded`，`+` 写成 `\u002B`）——与响应管线重写时用的宽松编码器不是一回事
- **异步任务怎么等**（`scan_tests` / `run_tests` 的桩，`click_ui` / `run_usl` / `capture_screenshot` 的异步路径）：
  `taskAnchor` 从结果里取 `task_id`、从**信封**里取 `timestamp`，`Wait:` 行是
  `await_log --filter "task completed id=<task_id>" --since "<信封时间戳>"`。锚点只能是信封的时间戳，永远不是
  本地时钟。`capture_screenshot` 等文件落盘同样有上限（10 秒，300ms 一探）：到点没等到就说没看到
  （`File not visible locally yet — …`），任务的完成标记才是裁决；远程 Player 不找文件
- **大小写**：C# 的 `ToLowerInvariant` / `ToUpperInvariant` 是一对一的简单映射（`ß` 还是 `ß`、`ﬁ` 还是 `ﬁ`），
  JS 的 `toUpperCase()` 会把它们拼开（`SS`、`FI`）。只拿来比较关键词时用 `toLowerCase()` 即可；结果要进输出的，
  按码点逐个映射、映射后长度变了的保留原字符（`get_logs` 的 `upperSimple`）
- **选项名大小写**：每个命令的 `FlagSpec` 必须写明 `ignoreCase`，照抄 C# 那个命令的
  `HashSet` 比较器——多数是 `OrdinalIgnoreCase`，五个用默认比较器（区分大小写：`status`、`play_mode`、
  `click_ui`、`fill_input_field`、`run_usl`）
- **读 Unity 的响应只用 `JsonElement`**（`JsonElement.parse(frame)`），不用 `JSON.parse`：命令靠
  C# `JsonElement` 的几条规矩决定输出，缺一条输出就不同——
  - `get(key)` 对非对象**会抛**（C# `TryGetProperty` 也抛），所以 C# 里的 `a.TryGetProperty("x") || …`
  短路顺序要照搬：`result` 缺席和 `result` 不是对象可能走两条报错
  - 读错的文案就是 C# 异常的文案（`The requested operation requires an element of type 'String',
    but the target element has type 'Number'.`、缺席元素上的 `Operation is not valid due to the
    current state of the object.`、`One of the identified items was in an invalid format.`）——
    `list_addons` 把 `ex.Message` 原样打给用户
  - `getString()` 只认字符串；C# 未加检查直接调 `GetString()` 的地方用 `readString()`（JSON null 读成 null）；
    在 C# 字符串插值里用 `GetStringProperty` 时 null 会插成空串——这里用 `text(obj, name)`，别把 `stringProperty`
    直接塞进模板字符串（会印出 `"null"`）；
    C# 的索引器 / `GetProperty`（键必须在）用 `property()`——缺席时抛的是 KeyNotFoundException 的裸文案
  - 数字记号原样保留（`raw`）：`status` 打印任务的 `result` 用 `GetRawText()`；`profile_analyze` 把整份响应
    缩进重写（`stringifyElementIndented`：两格缩进、空容器 `[]`/`{}`、默认编码器、数字原样、重复键保留；
    孤立 UTF-16 代理项同样抛，被命令的 catch 兜住后回退打印原帧）
  - 兜底的 `catch` 里**先放行 `ExitNow`**（包括 `autoConnect.ts` 的连接包装器——命令在 action 里调
    `exitWithCurrentCode` 不能被吃成 connection 错误），其余照 C# 的 catch 范围处理（`catch (JsonException)`
    只对应 `JsonSyntaxError`；`JsonReadError` 该往上抛就抛）
- **`emitRawJson` 与 `processResponse` 的先后顺序照抄 C#**，不是笔误：多数命令先 `emitRawJson`
  （`--json` 下失败响应归一后打到 **stdout**）；`refresh_assets` 先 `processResponse`（失败信封打到
  **stderr**、stdout 为空）再验形状、最后才 `emitRawJson`
- **逃逸出命令的异常也照搬**：C# 的兜底 catch 把 `ex.Message` 写成 connection 类型的失败（退出码 3）。
  `JsonReadError` 的文案与 .NET 异常逐字相同，所以这条路径两个引擎输出一致——命令里**不要**随手把
  `JsonReadError` 吞掉或改写
- **文本里的数字走 `dotnetNumber.ts`**：`double.ToString()`（`formatDouble`，科学计数法阈值与 JS 不同）、
  `F1`（`formatFixed`，按**精确二进制值**四舍六入五成双）、`0.#` / `0.0##`（`formatCustom(value, minDecimals, maxDecimals)`——
  第二参是**最少**小数位、第三参是**最多总**小数位，`0.0##` 是 `(v, 1, 3)` 不是 `(v, 1, 2)`，先缩到 15 位有效数字再
  **远离零**舍入）、`GetSingle():F0`、`Math.Round`。C# 的布尔插值是 `True` / `False`
- **发命令的命令走 `runWithConnection(ctx, action)`**：拿到的是已通过 ping 验证的连接，
  action 里只管 `connection.sendCommand(command, parameters, timeoutMs)`。action 抛出的四种
  错误由它映射成退出码——发出去之后超时（timeout, 5）和断连（connection, 3）**绝不重发**，
  只有"发出之前"的瞬态故障才自动重试一次
- **连接 = TCP/管道连通 + ping 应答**，两个阶段各有截止时间（连接 10s，ping 3s）。任何
  "等一个可能永远不来的应答"都必须有截止时间——漏一个就是挂死，不是报错
- **ping 的结果按模型读**：缺字段取模型默认值，类型不对算 `Malformed ping response`（C# 的
  模型绑定就是这么严）。别把线上 JSON 原样透传成结果
- **打包时替换的两个模块**：tsdown 0.14.2 的 `define` / `env` 静默不生效（实测），`tsdown.config.ts` 的插件
  `stampBuildModules` 在打包时替换两份源码：①`src/buildInfo.ts` 注入真实版本与 build 串（从源码直跑时是占位符
  `0.0.0-dev`；`package.json` 的 version 由 `tools/sync-package-version.ps1` 同步，勿手改）；②`src/docsRoots.ts`
  去掉指向仓库 `Docs/Embedded` 的第二根，只留 bundle 旁的 `references/`（由 `scripts/copy-references.mjs` 在
  `pnpm run build` 末尾拷进去）。文档命令 `script_ref` / `usl_ref` 走 `CliIo.write`（对应 `Console.Write`，不加换行），
  `workflow` 走 `ctx.out`（对应 `Console.WriteLine`，补一个换行）

## 有意的差异

- 换行一律 LF（C# 引擎在 Windows 上是 CRLF；文档命令打印的 markdown 文件原样保留磁盘上的换行）
- 颜色只在 TTY 上以 ANSI 输出（C# 走 `Console.ForegroundColor`，重定向时同样没有转义）
- `version` 的 build 串带 `.ts` 后缀（`1.0.1+<sha>.ts`），便于支持时分辨引擎
- `[UnityUse] ERROR:` 只有一行：C# 引擎把异常的整个调用栈也打到 stderr，这里把栈写进
  日志文件（`UNITYUSE_LOG_FILE`）
- 引擎专属的文字不同：JSON 解析失败的具体原因、socket 错误的系统文案、异常类名
  （`Unity is not responding (<类名>: …)`）、`JsonException` 的报错原因。给 agent 的指引部分一致
- 数字与日期一律不变文化（invariant）：C# 引擎的文本输出跟随操作系统的区域格式（德语区的小数
  分隔符是逗号），`--json` 两边都不受影响。给 agent 读的文本应当稳定，所以这里不跟随
- `await_log --since` 只认 ISO 8601。C# 的 `DateTime.TryParse` 还接受操作系统的区域格式（`10/30/2026`、
  `Oct 30, 2026`），那些因机器而异，这里不接
- `Invalid JSON for --args:` 后面的原因、读 `--args-file` 失败的原因，是各自运行时的措辞（.NET 的
  `JsonException` / `IOException` 文案对 Node 的）；开头与"怎么办"的部分一致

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
- 2026-12-11：新增 `status` / `list_addons` / `refresh_assets` / `play_mode` / `find_objects` /
  `find_references`。黄金 233 条（新增 121：六个命令的成功、参数错误、空结果、三种失败信封的文本与
  `--json`、`refresh_assets` 先检查后透传的顺序、闭嘴 / 断连 / 垃圾字节的实例，以及一条带中文、
  转义、代理对、`1.50` / `1E+05` / `-0` / 20 位整数的帧）与仓库源码现构建的 UnityUse.exe 的输出、
  退出码、请求、保存的配对逐字段一致。`jsonElement` / `envelope` / `dotnetNumber` 的期望值来自
  在绑定的 .NET 10 运行时上实测的探针（含 `F1` 与 `0.#` 两种舍入规则的差别）。全套 427 项在
  进程内通过；`dist/UnityUse.mjs` 在 Node 24.12、Node 18.20、bun 1.3.9 下的子进程回放各 234 项全绿
- 2026-12-11：新增 `list_hierarchy` / `get_object`。黄金 286 条（新增 53：真实编辑器录下的层级树
  的文本与 `--json`、`--scripts-only`、`--include-prefab-info`、Prefab 资产查询、Unity 监听端真实发出的
  `RESPONSE_TOO_LARGE` 旧式帧、`get_object` 的组件明细 / `--children` / `--props` / Prefab override /
  ScriptableObject，以及 `--json` 的两个契约变换——`property_entries` 顶替 `properties`、
  `children_summary` 改名 `children`，重写时 `1.0` / `60.0` / 20 位整数原样保留）。一个没有 `name`
  的树节点让 KeyNotFoundException 逃出命令的 catch，两个引擎都报 `Error: The given key was not
  present in the dictionary.`、退出码 3。同一次录制重复两次逐字节相同。全套 480 项在进程内通过；
  `dist/UnityUse.mjs` 在 Node 24.12、Node 18.20、bun 1.3.9 下的子进程回放各 287 项全绿
- 2026-12-14：新增 `execute_script` / `execute_code` / `execute_stdin` / `get_logs` / `await_log`。黄金 445 条
  （新增 159：脚本结果的各种形态——输出 / 对象 / 返回值 / 提示 / Unity 自己的报错 / 失败时的错误清单与
  失败前的产物；`--args` 的对象、重复键、shell 转义后的几种样子、`--args-file` 压过 `--args`；`--code-b64`
  的换行包裹、非规范填充位、非法 UTF-8 与各种拒绝；stdin 的 CRLF、不裁空白、只有 BOM；`get_logs` 的每种
  日志级别、稀疏条目、截断表头、真实编辑器录下的三帧；`await_log` 的 `--since` 命中、无 `--since` 的地板与
  下一次出现、三种超时、解析不了实例的编辑器、TCP 令牌门下的轮询）与仓库源码现构建的 UnityUse.exe 的
  输出、退出码、请求、保存的配对逐字段一致，同一台机器两次完整录制逐字节相同。`await_log --json` 合成的
  文档用默认编码器抄条目（`+` 写成 `\u002B`），与响应管线的宽松编码器不同——最初就差在这一处。
  `char.IsWhiteSpace` 的字符集、`Convert.FromBase64String` 的接受范围、控制台 stdin 对 BOM 的处理（不识别）、
  `ToLowerInvariant` / `ToUpperInvariant` 的一对一映射、`DateTime.TryParse` 的接受范围，都是在绑定的 .NET 10
  运行时上实测的探针。全套 662 项在进程内通过；`dist/UnityUse.mjs` 在 Node 24.12、Node 18.20、bun 1.3.9
  下的子进程回放各 446 项全绿
- 2026-12-14：新增 `scan_tests` / `run_tests` / `click_ui` / `fill_input_field` / `run_usl` / `capture_screenshot` /
  `profile_analyze` 与三个文档命令，命令面完整（冻结表 30 个命令全部有实现）。黄金 567 条（新增 122：测试桩与被拒；
  `click_ui` 的按 id / 按坐标、三种后端裁决、被遮挡、无裁决、NaN 坐标、带 NBSP 的 `--id`；`fill_input_field` 的改与没改；
  `run_usl` 的行数、内联代码、解析错误清单；截图的同步 / 异步 / 失败 / 文件已在 / 越界的坐标；`profile_analyze` 的整份
  缩进文档与 dump；文档命令的报错路径）与仓库源码现构建的 UnityUse.exe 的输出、退出码、请求、保存的配对逐字段一致；
  同一台机器多次完整录制逐字节相同，此前提交的 445 条一条未变。文档命令的 16 种打印（每一章、每种能选中它的节名写法）
  不进黄金：录制时对 C# 引擎、bundle 冒烟时对构建产物逐一核对 `Docs/Embedded` 的文件；对已发布的 1.0.1 抽查了 5 种，也一致。
  真实编辑器对照（只读命令：仓库构建的 UnityUse.exe 与 `dist/UnityUse.mjs` 在同一目录先后运行，互相读对方保存的配对）
  83 项一致，顺带查出并修了 `pair --json` 的 `default_value`（黄金 `pair-addon-params-json`）。
  `float.TryParse` 的溢出 / 下溢 / NaN / 单精度舍入、`int.TryParse` 的空白集、`Dictionary<string, object?>` 的缩进序列化、
  `JsonSerializer.Serialize<JsonElement>` 的缩进写出（空容器、重复键、孤立代理项），都是在绑定的 .NET 10 运行时上实测的探针。
  全套 796 项在进程内通过；`dist/UnityUse.mjs` 在 Node 24.12、Node 18.20、bun 1.3.9 下的子进程回放各 569 项全绿
- 2026-12-22：同步 master（1.0.2 线，32 个提交）并移植四项 CLI 行为：单横线选项的 `=值` 拆分（NU-175）、
  pair 管道名命中公告 "matched by pipe name"（NU-176）、POSIX 盘符路径作为参数的第二解释（NU-163；黄金用
  `<PROJECT-POSIX>` 占位，Linux 上退化为原路径、配对结果相同）、get_logs 文本模式接三形态失败检测（NU-177；
  `detectResponseFailure` 从响应管线导出共用——坏的 `--filter` 正则从 "Logs (0 entries):" 退出 0 变为报错
  退出 1，旧式 `{"Error"}` 帧同）。`--args` 单引号（NU-174）与文档节名越界（NU-178）随 C# 修复成为对等，
  两条"有意差异"随之删除、用例转为黄金。`--since=reload`（NU-84）本就透传给 Unity，补黄金锁定线上参数；
  `post_processing` 回执（NU-146）文本不打印、`--json` 逐字节透传，各补一条黄金。黄金 578 条（新增 11、
  重录变化 9——每条 diff 对应上述一项；`help get_logs` 长文本随之更新）与合并后现构建的 UnityUse.exe
  （win-x64）逐字段一致。全套 808 项在进程内通过；版本同步 1.0.2；`dist/UnityUse.mjs` 在 Node 24.12、
  Node 18.20、bun 1.3.9 下的子进程回放各 580 项全绿
- 2026-12-22：CI 首跑验证关闭（NU-183）。`ts` job（ubuntu）一次全绿——578 条黄金回放、bundle 冒烟、共享库
  测试在 Linux 上直接通过（`CoreFxPipe_` socket 传输、路径归一、POSIX 用例的占位退化全部成立）；
  `build` job 在 en-US 的 windows-latest 重录与提交黄金一致。首跑实际暴露三点、修于同一提交：CI runner 的
  `TEMP` 是 8.3 短名而 C# 引擎回显长名（运行目录现在 `realpathSync` 规范化，录制器逐条跑泄漏哨兵——泄漏
  在录制时就失败）；`pathContains` 的混合分隔符断言在 POSIX 下把开头的 `\` 当了根（测试改写）；
  POSIX 盘符配对测试在 Linux 的期望写反（`C:\...` 在那里是相对路径，两个引擎都经 cwd 解析后相等命中
  by-path——与 C# 的 `PairingPolicy` 在 linux 上核对过），期望已改、平台分支已删。此前的 445/578 条黄金在
  两个平台两轮 CI 上原样通过，归一化与哨兵经受住了第一次异机异区域验证
