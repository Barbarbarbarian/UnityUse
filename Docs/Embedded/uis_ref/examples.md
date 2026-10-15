## 完整示例

可运行的示例脚本随包位于 `Packages/<包名>/Samples~/UIS/*.uis`（可直接 `run_input_script(script_path: ...)` 试跑），
构建演练场：执行 `input_playground` addon（list_addons 可见）。

```uis
// 登录流程（type 需 injected 后端；纯 click 流程任何后端可跑）
click UisPlayground/MainPanel/OpenDialogBtn
wait-until-active UisPlayground/MainPanel/DialogPanel timeout 5s
click UisPlayground/MainPanel/DialogPanel/ConfirmBtn
```

```uis
// 批量关弹窗（可选步骤用 ?）+ 主操作
click? @Canvas/Popup1
click? @Canvas/Popup2
click   @Canvas/MainHUD
```

```uis
// 背包整理：拖拽 + 循环
drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f
repeat 4 {
    click @Canvas/HUD/SortBtn
    wait 8f
}
```

```uis
// 等结果并严格确认（遮挡/未出现即失败）
wait-until-log "level complete" timeout 30s
click! @Canvas/Result/NextBtn
```
