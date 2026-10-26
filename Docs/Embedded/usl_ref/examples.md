## 完整示例

可运行的示例脚本随包位于 `Packages/<包名>/Samples~/USL/*.usl`（可直接 `run_usl(script_path: ...)` 试跑），
构建演练场：执行 `input_playground` addon（list_addons 可见）。

```usl
// 登录流程（type 需 injected 后端；纯 click 流程任何后端可跑）
// 前置：对 UslPlayground 演练场要进 Play 模式跑——编辑模式对话框不会打开，wait-until-active 超时
click UslPlayground/MainPanel/OpenDialogBtn
wait-until-active UslPlayground/MainPanel/DialogPanel timeout 5s
click UslPlayground/MainPanel/DialogPanel/ConfirmBtn
```

```usl
// 批量关弹窗（可选步骤用 ?）+ 主操作
click? @Canvas/Popup1
click? @Canvas/Popup2
click   @Canvas/MainHUD
```

```usl
// 背包整理：拖拽 + 循环
drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f
repeat 4 {
    click @Canvas/HUD/SortBtn
    wait 8f
}
```

```usl
// 等结果并严格确认（遮挡/未出现即失败）
// 前置：click! 需要射线验证，编辑模式一律显式失败——本例要进 Play 模式跑
wait-until-log "level complete" timeout 30s
click! @Canvas/Result/NextBtn
```
