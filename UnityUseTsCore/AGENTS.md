# UnityUseTsCore 开发指南

本目录的维护上下文——改这里的代码前先读（harness 在此目录工作时会自动加载）。

## 这是什么

UnityUse 的 TypeScript 客户端共用的库：协议核心（`src/core/`，与运行时无关）+ Node 传输层
（`src/node/`）。当前两个消费者：

- `dsh-plugin/`（`src/dsh/`）——DeepSeek Harness 插件
- `UnityUseTsCli/`（`src/`）——TS 版 CLI，C# CLI（`UnityUseCli/`）的对等移植

**没有 package.json，也不发 npm**：消费者用相对路径 import 源码，由各自的 tsdown 打成自包含
bundle。不引入 pnpm workspace 是有意的——workspace 包链接是 junction，而 DSH 沙箱里 junction
解析不可靠（见 `dsh-plugin/pnpm-workspace.yaml` 的 `nodeLinker: hoisted` 注释）；且 DSH 插件以
自包含 bundle 分发，`workspace:` 依赖对它没有收益。将来要发 npm 再升级成真正的包。

## 模块纪律

- **`src/core/`**：帧编解码（`protocol.ts`）、信封（`envelope.ts`）、连接目标解析
  （`connection.ts`）、无状态客户端与会话（`client.ts`）、时间戳（`time.ts`）。只能 import
  `core/` 内部——不得有 `node:*`，不得有任何 npm 包
- **`src/node/`**：唯一碰 I/O 的一层——`transport.ts`（named pipe / TCP）、`pipes.ts`（管道
  枚举）、`docs.ts`（文档查找）、`log.ts`（文件日志）。只能 import `core/`、`node/` 与 `node:*`
  内置模块，不得有 npm 包
- **消费者**只能 import 本库的 `src/`，不得互相 import，也不得 import 本库的 `tests/`；
  `@deepseek-ai/*` 只允许出现在 `dsh-plugin/`
- 以上由 `tests/boundary.test.ts` 强制——把 import 说明符解析到实际路径后判断归属，而不是
  正则匹配字面量，换一种写法绕不过去。违反即测试失败，不是口头约定

## 常用命令

```sh
node UnityUseTsCore/tests/all.ts          # 全部测试，进程内直跑（仓库根执行）
node UnityUseTsCore/tests/client.test.ts   # 单个文件也能直接跑
```

Node 原生 TS 类型剥离，零构建、零子进程、零依赖（本目录没有 node_modules）。因此**代码只能用
可擦除的 TS 语法**（无 enum / 参数属性 / namespace / 装饰器）。不要改回 `node --test` /
`tsx`——它们要 spawn 子进程，在受限环境下会 EPERM。`dsh-plugin` 的 `pnpm test` 跑的就是
`tests/all.ts`。

本目录没有自己的 tsconfig：类型检查由消费者的 `tsc --noEmit` 覆盖（`dsh-plugin/tsconfig.json`
的 `include` 含 `../UnityUseTsCore/**/*.ts`）。

## 线上契约（fixture 已入库）

1. **请求键是 snake_case**：C# 侧 `JsonNamingPolicy.SnakeCaseLower` 把 `ParametersJson`
   变成线上的 `parameters_json`——发 camelCase 会被服务端**静默丢弃**，所有命令
   按默认参数执行（症状：filter 不生效、"空脚本"执行成功）。envelope.test.ts 有专项断言
2. **单实例管道的重建窗口**：上一连接断开后服务端销毁重建管道实例，紧随其后的连接
   会 ENOENT。NetTransport.connect 对 ENOENT/EPIPE/ETIMEDOUT 做 250ms 间隔、
   预算内的重试（默认 5s；`connectRetryBudgetMs` 可改——.NET 的 `ConnectAsync(token)` 对
   "管道不存在 / 忙" 也是重试到 token 的截止时间，CLI 传它自己的连接超时）
3. **旧式失败帧 `{"Error": "..."}`**：CommandHandler 的兜底（handler 异常 / 未知命令 /
   响应超限）序列化时**不走** snake_case 策略也无 id——PascalCase 的 `Error` 字段
   （扩工具面时经 get_object 不存在路径实测踩中）。core 现把它合成为
   `success:false + HANDLER_ERROR`（CLI 的 `UnityCommandBase.ProcessResponse` 同样接受
   该形态）。业务失败（外层 success=true 但 result.success=false/errors[]）**不抛**，
   原样返回给调用方自行检视——与 CLI 的信息保留策略一致
4. **get_logs 的 level 枚举是 all/error/warning/log**（管道层口径），不是 error/warning/info
   ——写错 `info` 会静默返回空

## 客户端 API 约定

- **无状态**：`request` / `requestFull` / `requestRaw`——连接 → 发送 → 接收 → 关闭，一命令
  一连接，一个硬超时覆盖连接 + 往返。Editor 管道是单实例的，握着连接会饿死其他客户端
- **会话**：`openSession`——一条连接上依次发多个请求（ping → token 挑战 → 命令，见 C#
  `ConnectionManager.SendPingTcpWithAuthAsync`）。失败的交换会关闭会话：此后帧边界不可信，
  迟到的帧不能冒充下一个请求的答案
- `requestRaw` / `Session.send` 返回**原始帧文本**（`json`，不重新序列化）、解析后的信封、
  请求本身与 `sentAt`——CLI 的 `--json` 要把 Unity 的响应原样回显
- **`Transport.write` 的两种结局**：字节交给操作系统时 resolve，连接已断时 reject——调用方
  必须分得清"没发出去"（可安全重试）和"发了没回音"（可能已执行）。它不等 drain：对端已经
  关闭时 drain 永远不来（由 `tests/transport.test.ts` 对真实管道测出）
- **直接用 `Transport` 等响应时自带截止时间**：传输层不知道一条命令该等多久，一个接受连接
  却不应答的对端（主循环卡死的编辑器）会让没有截止时间的 `read()` 永远挂着。无状态 API 与
  会话 API 都替你管超时；绕开它们就得自己管
- 失败一律抛 `UnityUseError`：`type`（unity|connection|cli|protocol|timeout）、`exitCode`、
  `retryable`；线上失败另带 `requestId` / `sentAt`（C# CLI 的超时消息要引用这两项）
- 时间戳用 `localRoundTrip()`（.NET "o" 格式，本地时间）：与 C# 客户端和 Unity 信封同一格式，
  从任一客户端输出里复制的 `--since` 锚点可以原样喂给另一个
- **只做加法**：新增需求时加新函数/新可选字段，不改既有函数的签名、报错文案与语义——DSH 插件
  的行为以这些为准，由 `dsh-plugin/tests/dsh/*` 锁定

## 契约对齐方式

C# 侧行为变了 → 先改 `tests/envelope.test.ts` / `tests/client.test.ts` 的 fixture，再改代码。

## 已知坑

- **文档工具内容**的单一源是仓库 `Docs/Embedded/{script_ref,usl_ref,workflow}/*.md`（与 C#
  二进制 EmbeddedResource、MCP 工具、skill 包 references/ 同源）。`docs.ts` 只负责跨 root
  找文件；"section 不存在 / 文档缺失"的报错文案各消费者自己写（措辞不同）
- **日志文件名不得以 `unity_use_` 开头**：那是管道枚举的命名空间，同名普通文件会在 scan 里
  变成幽灵编辑器实例（2026-10-21）。`createFileLog(name)` 的 name 用客户端名
  （`unity-use-cli` / `unity-use-dsh`）
- **EOF 是粘性的**：服务端读完请求直接断开时，`end` 事件可能早于 `read()` 到达——传输层
  记住它，让后续 `read()` 立即返回"已关闭"；不记的话只能等到超时（2026-12-10 摘出本库时由
  `tests/transport.test.ts` 对真实 TCP 服务测出）
- 无状态请求超时/被取消后必须关掉传输：输掉 race 的那次读取会一直挂着，否则套接字要等对端
  关闭或进程退出才释放
