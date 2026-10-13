# 数值验收方法论（Verification Patterns）

> 从真实 multi-round 交付（ATP 合酶 demo：四轮迭代、13/13 验收项闭环）沉淀的验收方法。核心原则：**用测量数据说话，不用"看起来对了"**。
> 配套：状态读回用 `get_object`，证据截图用 `capture_screenshot`，全量回归用 `run_tests`（契约见 SKILL.md Async Commands）。

## 1. 最近距离采样法（几何/相位验证）

**场景**：验证两个视觉元素是否对齐（如轨道路径标记 vs 通道标记）、旋转相位是否正确。

**方法**：
1. 以小步进（细验证 0.25°，粗扫 1°）遍历角度 θ，对每个 θ 用 UCMD 计算两元素的世界坐标距离；
2. 记录 `min(距离)` 及其出现位置 `argmin`；
3. **报告 min 与 argmin**，而非"对齐了"。

```csharp
// 骨架：步进采样两 transform 的最近距离
var best = 1e10f;
var bestDeg = 0f;
for (var deg = 0f; deg < 360f; deg += 1f) {
    // ……按你的场景旋转/摆放标记……
    var d = Vector3.Distance(markerA.position, markerB.position);
    if (d < best) { best = d; bestDeg = deg; }
}
log("min_dist=" + best + " at " + bestDeg + "deg");
```

**判读**：min 与目标容差比较；argmin 偏离期望角度 = 相位偏差的具体数值，可直接写进修复要求。

## 2. before/after 证据配对

**场景**：任何"我改好了"的声明。

**方法**：
1. 修改前：`capture_screenshot --output=Temp/before_<主题>.png` + `get_object --props=<关键字段>` 存 JSON 证据；
2. 修改后：同样两步，`after_<主题>.png`；
3. 对比数值证据（transform/active/字段值），截图作为视觉附录。

**命名带主题与序号**（`before_slider_01.png`），验收人可回放整个证据链。JSON 数值证据是主证，截图是辅证。

## 3. UCMD 状态读回优于像素验证

**场景**：验证面板激活、文本更新、滑条值等 UI 状态。

**方法**：优先 `get_object "Canvas/Panel" --props=active,m_IsActive` / 读字段值，而不是截图后让人（或视觉模型）判断。

**理由**：
- 读回是确定性布尔/数值，截图受帧新鲜度（见 [KnownGotchas.md](KnownGotchas.md) C1）、遮挡、分辨率干扰；
- 读回可以进断言循环（`if (panel.active)`），截图不能。

**例外**：纯视觉属性（颜色、动画中间帧、布局观感）只能截图，此时按 C1 检查帧号推进，并优先确定性摆位（直接 `SetActive`/设值）而非等待动画到达。

## 4. 先核实，不该改就不改

**场景**：验收方（或用户）声称"缺少 X""Y 坏了"。

**方法**：
1. 先用测量验证该说法：`get_object` 读状态、`get_logs` 查错误、必要时小脚本采样；
2. 属实 → 修复并按模式 2 给 before/after；
3. **不属实 → 以测量数据回复"无需修改"**，附上证明（如"入口配对实测正确：`GetComponent(ADP)` 与 `GetComponent(Pi)` 各自命中独立子物体"），不要为了迎合反馈而改对的东西。

这是对 agent 主体的要求：**忠实于测量，不忠实于假设**。

## 5. 多 θ 边界采样（周期/相位行为验证）

**场景**：验证随角度周期变化的行为（旋转催化、往复动画、刻度盘）。

**方法**：
1. 在理论边界（如 β 亚基的开/闭切换角）两侧各采 2-3 个 θ：`boundary-ε`、`boundary`、`boundary+ε`；
2. 中段随机补采 2-3 个 θ 确认无异常状态；
3. 每个 θ 记录状态字段值（如 `state: Open/Closed`）+ 数值证据；
4. **验证状态切换的 θ 与理论边界一致**，报告切换点。

## 6. 回归保护

- 多轮迭代要求 **"测试保持全绿、零回退"**：每轮修改后 `run_tests`（stub + marker 轮询）确认既有测试不红；
- 新功能随修随补测试（EditMode NUnit），把验收数值断言固化成测试（如"路径-标记最近距离 < 容差"）；
- 修完一项报一项，每项附数值验证（参考格式："路径与通道标记最近距离 0.000（原 0.42），13/13 项全部闭环"）。
