# Runtime Player 实时调试（Runtime Live Debug）

> **状态：实验性特性**——可用但文档不再展开、缺陷修复进排队（共享核心回归除外）；真实工作流出现时可转正。本页按现状维护，内容随实现更新。


> UnityUse 不仅能连 Unity Editor，还能连接**已打包的 Player**（Windows/macOS/Linux standalone）做实时调试。

## 启用步骤

1. 场景中任意 GameObject 挂 `UnityUseRuntimeServer` 组件，并在 Inspector 设置 **TCP Port**（默认 0=关闭——网络监听一律显式开启，也避免打包 Player 一启动就触发防火墙弹窗；存量组件的已序列化端口不受影响）
2. 远程访问建议设置**配对令牌**（Inspector 的 Pairing Token 输入框：明文即时哈希落盘，组件只存 sha256；Generate 按钮产 32 字节随机值）。规则：**Release 构建为空则拒绝启动 TCP**（发布二进制不得携带无鉴权命令面；本地管道不受影响）；Development 构建可为空（TCP 监听时打未鉴权警告）。本地管道豁免鉴权（OS 已做同用户隔离）
3. 构建并运行 Player
4. `UnityUse scan --include-lan` 发现运行时实例（本地 NamedPipe 恒可见；局域网 Player 需勾选 **Enable Lan Discovery** + 本 flag，经 UDP probe-response——两端显式开启）。信标 `name` 为可读形态 `unity_use_runtime_<product>`（无哈希后缀，纯展示元数据）；同机本地管道名为 `unity_use_runtime_<product>_<构建路径哈希8位>`，同名产品多构建共存不互抢
5. `UnityUse pair` 连接：`pair <host>:<port> --token <令牌>`（令牌存入 .unityuse/connection；线缆上只有一次性 proof，明文不上线）

## Runtime 模式可用命令

| 命令                   | 支持  | 说明                                                                     |
| -------------------- | :-: | ---------------------------------------------------------------------- |
| `scan` / `pair`      |  ✅  | 同 Editor；TCP 经 UDP 探测发现（`--include-lan`，两端显式开启）                |
| `list_hierarchy`     |  ✅  | 场景层级（无 Prefab/asset_path）                                              |
| `execute_script`     |  ✅  | UCMD 脚本（无 `UnityEditor` 默认导入——Player 中该程序集不存在）                         |
| `get_object`         |  ✅  | `scene_path` / `instance_id`；`asset_path` 仅 Resources 目录               |
| `find_objects`       |  ✅  | 名称（子串/正则）与组件类型搜索完整支持                                                   |
| `list_addons`        |  ✅  | 与 Editor 同一扫描器；打包 Player 通常无源码 .ucmd，结果可能为空                            |
| `click_ui`           |  ✅  | dispatch 后端，同 Editor                                                   |
| `get_logs`           |  ✅  | 环形缓冲（最近 4000 条）；支持 level/filter/since/count                            |
| `status`             |  ✅  | 只读快照：身份 + 平台/设备（platform/device/os/screen）+ 存活面（uptime/focused/persistent_data）+ usl；`task_id`/`tasks` 查询进程内存 TaskRegistry（无 compile 节——Player 不编译） |
| `capture_screenshot` |  ✅  | 仅 Game 视图；返回 task_id，`RuntimeScreenshotWatcher` 以新鲜非空文件或 10s 超时终结（远程路径标注 `(remote)`） |

## 注意事项

- **后台运行**：Runtime 服务自动开启 `Application.runInBackground`，Player 失焦时管道保持响应。TaskRegistry 为进程内存：场景切换/域无关，进程重启清空。
- **完整日志**：CLI 没有独立 `ping` 命令（仅内部握手与 `play_mode --wait` 轮询用）；完整日志路径（`Application.consoleLogPath`，即 Player.log）随 ping/status 载荷返回。要看环形缓冲之外的完整日志直接读 Player 日志：Windows 在 `<用户>/AppData/LocalLow/<公司>/<产品>/Player.log`。
- **编辑器专属能力不可用**：`refresh_assets`/`play_mode`/`scan_test`/`run_tests`/`find_references`/`profile_analyze`/`record_input`（已移除）均为 Editor only——Runtime 连接上调用会得到明确报错。
- **is_playing 恒 true**：Player 无"编辑态"概念（构建即播放态），该字段无判别意义；判断存活/重启用 status 的 `uptime_seconds`，判断挂起用 `is_focused`（移动端后台会真挂起）。
- 脚本语言面差异：`UnityEditor` API 不可用（程序集不存在）；`DebugUtils` 在非 Development 构建中被编译剔除；非公共成员读取在 Release 构建被拦截。沙箱与构建差异详见 `script_ref` 的 safety 章节（本包 references/script_ref/safety.md）。
