## 后端能力（P2 现状）

| 后端 | 动词 | 状态 |
|------|------|------|
| dispatch（ExecuteEvents） | click / drag / move / wait* / repeat | ✅ 恒可用 |
| injected（Input System 虚拟设备） | 全部（含 key / tap / hold / type） | ✅ 工程含 Input System 包时可用 |

后端选择：`backend` 参数 auto（默认，启发式：脚本含键盘动词→injected；否则场景 EventSystem
用 InputSystemUIInputModule→injected、legacy 模块→dispatch）/ dispatch / injected。
能力探测：get_input_status 的 `input_backends` 字段。

injected 覆盖：轮询 Input 的游戏逻辑（Mouse.current / Keyboard.current 直读）+
InputSystemUIInputModule 驱动的 uGUI。注意：uGUI 文本落框（type）需要工程自身的
InputSystemUIInputModule 带配置（标准 Input System 工程已具备）；legacy
StandaloneInputModule 的工程只见设备状态、不见 UI 事件——用 click（dispatch）或
fill_inputfield 替代。运行期间与真实物理设备并存（不同 device），建议测试会话独占。
输入录制（由人经 Input Recorder 面板 / Ctrl+Alt+R 热键发起，无 agent 入口）同样依赖
Input System（捕获层在条件程序集）；录制产物路径经 get_logs --filter "input_record finished" 获取（marker 携带 path=）。
