## Complete Examples

Runnable example scripts ship with the package at `Packages/<package name>/Samples~/USL/*.usl` (try them directly with `run_usl(script_path: ...)`).
To build the playground: run the `input_playground` addon (visible in list_addons).

```usl
// Login flow (type requires the injected backend; a pure click flow runs on any backend)
// Prerequisite: against the UslPlayground playground, run in Play mode — in edit mode the dialog never opens and wait-until-active times out
click UslPlayground/MainPanel/OpenDialogBtn
wait-until-active UslPlayground/MainPanel/DialogPanel timeout 5s
click UslPlayground/MainPanel/DialogPanel/ConfirmBtn
```

```usl
// Batch-dismiss popups (optional steps use ?) + the main action
click? @Canvas/Popup1
click? @Canvas/Popup2
click   @Canvas/MainHUD
```

```usl
// Inventory sorting: drag + loop
drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f
repeat 4 {
    click @Canvas/HUD/SortBtn
    wait 8f
}
```

```usl
// Wait for the result and confirm strictly (occlusion / non-appearance = failure)
// Prerequisite: click! needs raycast verification and always fails explicitly in edit mode — this example must run in Play mode
wait-until-log "level complete" timeout 30s
click! @Canvas/Result/NextBtn
```
