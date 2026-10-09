# UCMD / UnityUse 已知坑清单（Known Gotchas）

> 每个 agent 都会踩的坑，按"症状 / 根因 / 变通 / 复现"组织。**写脚本前扫一遍本页标题**；执行中遇到诡异报错先来此对号入座，再考虑试错。
> 语言能力的权威边界见 [ScriptLanguage.md](ScriptLanguage.md) 与 [CSharpCompatibility.md](CSharpCompatibility.md)（与本文冲突时以实测复现为准）。
> 条目均经活编辑器实测（2026-10，Unity 2022.3）。

---

## A. 解析与声明

### A1. 纯点分类型声明语句不支持（最容易误诊的坑）

- **症状**：`TMPro.TextMeshProUGUI tmp = ...;`、`UnityEngine.UI.Button b = null;`、`UnityEngine.Vector3 v = ...;` 报 `Unexpected token: 'TMPro'`（命名空间首段名），列 1。
- **根因**：语法上**类型声明语句不接受"纯点分"类型名**。这是声明形式的解析错误，不是该类型不可达。
- **判别表（2026-10 活编辑器实测）**：

  | 声明形式 | 结果 |
  |---|---|
  | `var x = ...` | ✅ |
  | `int i = 0;`（基元关键字） | ✅ |
  | `List<int> l = ...;`（短名泛型，需 using） | ✅ |
  | `System.Collections.Generic.List<int> l = ...;`（点分+泛型） | ✅ |
  | `UnityEngine.UI.Button b = null;`（纯点分，无泛型后缀） | ❌ `Unexpected token` |
  | `TMPro.TMP_Text t = ...;`（纯点分，含抽象基类） | ❌ 同上 |

- **变通**：`var` + 右侧表达式；或 `using UnityEngine.UI;` 后写 `Button b = null;`；或泛型形式 `System.Collections.Generic.List<int> l;`。点分名在**表达式位置**始终可用（见 A4）。
- **复现**：`execute_code 'UnityEngine.UI.Button b = null; log("x");'` → `Unexpected token: 'UnityEngine'`。

### A2. 缺分号：干净的 `Expected ';'`（严格分号已落地）

- **症状**：`var x = 1`（无分号）下一行 `log(...)` → `Line 2: Expected ';' (UCMD requires semicolons after statements — statement ends at line 1)`。
- **根因**：2026-10 起严格分号（所有简单语句含 `using`/`break`/`continue`/`return`/`throw` 必须带 `;`）；解析器对缺分号做重解析诊断，专错定位。
- **注意**：①纯点分声明（A1）本身先报解析错，缺分号诊断不会触发——先修声明形式；②行尾是运算符或 `.` 时表达式跨行继续，不受影响；③历史版本"缺分号导致相邻行级联报 Unexpected token"的现象已被重解析诊断吸收，若见到级联式报错，先怀疑点分声明（A1）而非分号。
- **复现**：`execute_code 'var x = 1'` + 换行 `log("done");`。

### A3. 移位运算符 `<<` `>>` 不支持

- **症状**：`1 << 3` → `Unexpected token: '<'`（`<<` 被当两个 `<`）。
- **根因**：语法未收录移位；`&` `|` `^` `~` 已支持（2026-09，优先级同 C#）。
- **变通**：乘除 2 的幂替代移位；枚举标志用 `Enum.ToObject(typeof(T), a + b)`（`枚举 | 整数` 放宽可用）。

### A4. `TMP_Text` 抽象基类："returns null" 多为误诊

- **症状**：agent 报告 "`GetComponent(TMPro.TMP_Text)` returns null（abstract?）"。
- **根因**：多数情况下真实原因是一行**纯点分声明**（A1）失败，或找错了物体；抽象基类在表达式位置完全正常。
- **正确写法**：`var t = go.GetComponentInChildren(TMPro.TMP_Text);`（表达式位置传全限定 Type 实例，返回 `TextMeshProUGUI` 等具体子类）。
- **复现**：对含 TMP 文本的物体跑上行，非 null 且 `t.text` 可读。

---

## B. 物体与查找

### B1. `GameObject.Find` 找不到 inactive 物体

- **症状**：脚本里 `GameObject.Find("X")` 返回 null——物体在场景里但未激活，或根本不存在。
- **根因**：`GameObject.Find` 只扫激活物体（不存在的名字同样返回 null）。
- **变通**：CLI 端用 `find_objects`（默认含 inactive）；脚本内 `Object.FindObjectsOfType<GameObject>(true)` 按名过滤，或对已知激活父级 `parentTransform.Find("X")`。注意 `GameObject.Find(name, true)` 双参重载**不存在**（2026-10-09 实测：Available overloads: Find(String)）。CLI 结果里附 `HINT-GAMEOBJECT_FIND` 提示（内插实际查找名）。

### B2. 对象创建上限 512/脚本

- **症状**：`Object creation limit exceeded (max 512 per script). To proceed: ask the user to raise the limit in Tools > NovaUnityUse > Control Panel (脚本执行限制), or split the work into multiple smaller scripts / execute_script batches.`
- **根因**：防失控护栏（超时与循环计数是主防线，此为第三层）。
- **变通**：大构建拆成多个 `execute_script` 分批；确需提额请**用户**在 Control Panel 调整。
- **注意**：失败前已创建的对象**不会回滚**（见 D3 PARTIAL_RESULTS）。

### B3. `Destroy` 帧末生效；Edit mode 里可能不及时

- **症状**：点击后同一条命令内断言失败；或 Edit mode 销毁后测量翻倍（新旧共存）。
- **根因**：`Destroy()` 延迟到帧末；Edit mode 无帧驱动，可能长期不落地。
- **变通**：Edit mode 脚本用 `DestroyImmediate()`；Play mode 的"点击→断言"拆成两条命令（每次 CLI 调用泵帧）。

### B4. Prefab 资产 vs 场景实例

- 场景实例有大量 override ≠ 该批量再刷 override——改 prefab 资产本身，或只改你针对的那一个属性。
- **改资产不改实例**：坏资产每次加载都会把坏值压回来（"同一 bug 重载后复活"即此症状）。先修资产，再复查实例。
- `PrefabUtility.SaveAsPrefabAsset` **清空嵌套实例 override**：清理用的同时也会抹掉有意的 override（先备份）并暴露被 override 遮盖的潜在问题（保存后复查）。
- 模板型 prefab（`*Prototype.prefab`）影响**所有实例化它的模块**——一处修全局生效，一处坏全局坏。
- 持久化：资产改动走 `SaveAsPrefabAsset` / `refresh_assets`；场景实例改动需脚本内 `EditorSceneManager.SaveScene(SceneManager.GetActiveScene())` 或用户手动保存。

### B5. Edit mode vs Play mode 的静默差异

- **协程在 Edit mode 永不运行**：调用 `IEnumerator` 方法只构造枚举器不执行。要么手算期望值，要么先 `play_mode --action=enter --wait`。
- **`Destroy()` 在 Edit mode 不及时落地**（见 B3）。
- **Canvas/RectTransform 布局在 Edit mode 不驱动**：尺寸读到 `0×0` 或模板值是环境限制不是场景 bug，布局验证进 Play。
- **click_ui 在 Edit mode 只分发事件**，射线验证跳过（`raycast_validation: "skipped"`）；`--require-hit` 在无法验证时失败关闭。

### B6. `--delete-on-success` 的文件已删

- **症状**：重跑同路径脚本报文件未找到。
- **根因**：上次成功后脚本已被删除（临时脚本工作流的设计行为）。
- **变通**：需要留档复跑就去掉该开关或 `--delete-on-success=false`；一次性探针改用 `execute_code` 内联（无文件往返）。

### B7. `SaveOpenScenes` 不能在 Play 模式调用

- **症状**：Play 模式脚本里 `EditorSceneManager.SaveOpenScenes(...)` 报错/被拒。
- **根因**：场景保存是编辑态操作。
- **变通**：退出 Play（`play_mode --action=exit --wait`）后再保存；Play 期间的状态用别的方式持久化（导出 JSON/资产）。

---

## C. 编辑器状态与工具行为

### C1. 编辑器失焦/暂停 → 截图陈旧帧

- **症状**：`capture_screenshot` 返回的图没有反映刚才的改动；或 5 秒超时错误（附 `isPaused`/`editorFocused`/`runInBackground`/`gameViewOpen` 诊断）。
- **根因**：帧泵停了——Play + 失焦 + `runInBackground=false` 时 Unity 不再泵帧；`isPaused` 时本版本 Game 视图不重渲染。
- **现状（2026-10 修复后）**：截图服务在截图前**自动解除暂停**并在落盘后恢复（响应 `unpaused: true` 披露，模拟时间约前进一帧）；失焦时服务持续强制重绘，5 秒无帧则报超时而非静默回陈旧帧。响应带 `frame_before`，完成日志带 `frame_before/frame_after`——**改了可见状态但帧号没动 = 陈旧捕获**。
- **变通**：验证 UI 状态变化优先用确定性手段（`get_object` 读 `active` 字段，见 [VerificationPatterns.md](VerificationPatterns.md)），淡出/动画类效果截图验证时先确认帧号推进。

### C2. 一次 pwsh 串联多条命令 → 输出混合

- **症状**：`cmd1 && cmd2 && cmd3` 的输出粘在一起，失败时无法确定哪段出错。
- **根因**：串联命令共享一个 stdout 流。
- **变通**：构建/验证类操作分段执行；或给每段加 `echo "=== step ==="` 分隔并检查 `$LASTEXITCODE`。

### C3. asmdef 陷阱：CS0246 与编译链卡死

**asmdef 的 `references` 不能引用预定义程序集**（`Assembly-CSharp` 等）——Unity **静默丢弃**这类引用，无导入错误无警告，事后才以 CS0246（类型存在却找不到）爆发，并可能卡死编译链（域不重载，后续改动"全部无效"的假象）。

- **症状**：类型明明存在却 CS0246 + 编译错误持续 + `refresh_assets` 后域不重载。
- **修复**：给目标代码建自己的 asmdef 供引用；或调用逻辑留在 UCMD（UCMD 可用全限定名直达 `Assembly-CSharp` 类型）。
- **短名歧义**：唯一后缀匹配的裸短名自动解析；多个候选时报错列出全部候选及所在程序集——改用全限定名。
- **包内诊断**：本包在 asmdef 导入时、编译失败归因时（`Library/UnityUse/lastGoodTypes.json` 快照）、UCMD 脚本报错时三处输出 `[UnityUse][asmdef]` 日志；包内（`Packages/`、`PackageCache/`）对不存在程序集的引用是合法的可选依赖模式，不误报。

### C4. 安全沙箱边界（脚本不能做什么）

- **允许**：场景读写（修改走可撤销通道）、`System.IO.File`/`Directory` 只读白名单（限工程目录与 Unity 数据目录内）、反射**读**（`typeof`/`GetType()`/`GetField(s)`/`FieldInfo.GetValue`）。
- **拒绝**：网络（`WebClient`/`HttpClient`/`UnityEngine.Networking`）、进程（`Process.*`）、注册表、反射**写**与任意 `Invoke`（字段写入走 `PropUtils`（序列化字段，Undo）/`DebugUtils.SetFieldValue`（纯 C# 对象））、`Application.OpenURL`/`EditorApplication.Exit`/`DisplayDialog` 等成员级黑名单。
- **语言层**：无 Lambda、无 catch/throw（try/finally 可用）、无 switch、无 async、无类定义；LINQ 仅无参方法。
- 黑名单是纵深防御的一层，**不是隔离边界——不要执行不可信脚本**。权威清单见 [ScriptLanguage.md](ScriptLanguage.md) 安全模型章节。

### C5. 批量修改前三步

1. **备份将被重写的文件**（`cp Foo.prefab Temp/Foo.prefab.bak`）——脚本重写不可撤销。
2. **先读旧值再写**（read → compare → write）：场景常有同名物体，先以完整路径或 instance id 消歧再改。
3. 改完 `.cs`/资产：`refresh_assets` → `get_logs --since <ts> --level=error`，干净后再继续（见 SKILL.md Compilation Loop）。

### C6. 调试工具速记

`log()`/`print()` 输出；`dump()` 检查变量；`findType("X")`/`canResolveType("X")` 诊断类型解析；`get_logs`（配 `--since`/`--filter`/`--exclude`）看 Console；失败脚本的变量转储在错误响应的 `variables` 字段。
