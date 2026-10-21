## 帧语义

默认时序原则：**贴近物理真实**——复现被测游戏的正常输入分布，不产生变异输入。

- 行与行之间：隐式隔 1 帧。这是"上一行的结果对下一行可见"的构造性保证
  （Canvas 布局重建在帧末——click → 新 UI 出现 → click 新 UI 需要隔帧）。
- `click`/`tap`：down、up 分帧。同帧 down+up 会让轮询代码（GetKeyDown）看到
  低频未测试状态，不产生。
- `type`：每字符 down/up 分帧。
- `hold W 30f`：显式时长，覆盖隐式规则。
- `wait`：叠加在隐式隔帧之上。
- 吞吐：1-2 帧/行 ≈ 60fps 下每秒 30-60 动作，已是超人速度。
- 编辑模式："帧" = EditorApplication.update 的一个 tick；播放态 = player loop。
