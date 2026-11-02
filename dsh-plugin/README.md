# dsh-plugin — NovaUnityUse 的 DeepSeek Harness 插件

以 DSH 插件形式驱动 Unity Editor/Player，走**现有 stateless UnityUse 协议**（4 字节长度前缀
+ JSON，一命令一连接），与 UnityUseCli 平级——不改协议、不改 UnityUsePackage。

> 改这个插件的代码？先读 [AGENTS.md](AGENTS.md)——模块纪律、线上契约、环境前提、联调步骤都在那里。

## 安装到 profile

```sh
dsh plugin --profile <name> add <repo>/dsh-plugin
dsh --profile <name> --dump-config   # 应看到 "# == @novaunity/client-plugin-dsh" 层
```

## 工具面

与 CLI/MCP **同一工具面**——状态（ping）、发现（scan）、场景（层级/对象/搜索/引用）、日志、
脚本执行、测试、Play 模式、点击/填充、USL 三命令，外加三个文档工具。工具清单与参数的
真相源是各工具的注册 schema（`register-smoke` 测试断言注册完整），参数名即管道层
snake_case。所有工具均为 stateless 短连接，不会占住单实例管道饿死 CLI/MCP。

多编辑器/跨工程任务（如"参考 A 工程配置 B 工程"）先用 `unity_use_scan` 拿 project 名
（本地枚举，无需连接），再以 `project` 参数定向。

DSH 特有语义：

- `wait` / `wait_timeout_sec` 是**插件侧**实现的等待（服务端 DTO 无这些字段，转发前剥离）
  ——`run_usl` / `play_mode` 均按 stub 返回的 task_id 轮询 `status(task_id)`，后一次运行不会抢走前一次等待的终态
- `unity_use_execute_script` Editor 侧为文件形态（写 `.ucmd` 进工程再传 `script_path`，
  响应带 `data.return_value`/`data.output`）；`unity_use_execute_code` 内联，短探针首选
- `unity_use_refresh_assets` 返回 `task_id` 和 pre-state；`unity_use_get_logs` 以
  `task completed id=<task_id>` 为完成过滤，`unity_use_status` 的 `task_id`/`tasks`
  参数提供跨域重载后的 pull 查询，最终真值是完成结果中的 post-state
- `unity_use_capture_screenshot` 异步路径返回 task_id + file_path——以 `status(task_id)` /
  `task completed` 为文件终态，图像用宿主自己的读图工具看
- 三个文档工具（`unity_use_script_ref` / `unity_use_usl_ref` / `unity_use_workflow`）随包
  携带本地 markdown 副本，无需 Unity 连接；无参返回 overview，未知 section 报错并列出可用项
  （与 MCP 行为一致）
- 未搬 `pair`（每次调用独立解析目标，`.unityuse/connection` + `project` 参数 + scan 已覆盖）
  与 `debug_*` 管道命令（MCP/CLI 同样不封装，脚本调试走编辑器的 Script Debugger 窗口）

## 连接与目标解析

工具参数 `project` 按哈希剥离基名匹配唯一活动管道（零或多命中都会报错并列出实例——
裸名不再是管道名本身）；不传时读当前工作目录的 `.unityuse/connection`（与 CLI 同一配置文件）。

## 已知边界 / 将来

- 真正的服务端事件推送需要 Unity 侧**加法**（如独立通知管道），协议帧格式不变——
  本版刻意不做，"实时感"由面板/轮询产生
- `src/dsh/` 目前只有 Host 半工具；Web 面板（client 半）是下一步的自然扩展
- UDP beacon 自动发现未实现（`.unityuse/connection` / 显式 project 已覆盖主要场景）
