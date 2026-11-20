# 项目亮点

> NovaUnityUse 的能力清单,按"AI 用得顺、人用得顺、工程靠得住"三个维度组织。
> 每一条只陈述本项目做什么——具体用法见各链接文档。

---

## 一、一个脚本入口,覆盖长尾操作

- **`execute_script` + UCMD 语言**:C# 兼容语法子集,支持 `try/catch/finally/throw`(真语义)、`default(T)`、`nameof`、`is T`、位运算、隐式/显式转换、十六进制/`char` 字面量、字符串插值格式说明符、集合/对象初始化器、`T[] x = {...}` 简写、`params` 展开、多变量声明、完整 truthiness。LLM 写出的代码接近原生 C#,可执行也可直接复制进项目
- **宽容输入**:`GetComponent("Rigidbody")`、`GetComponent(Rigidbody)` 等 LLM 高频非标准写法直接放行;默认导入 `UnityEngine`、`System`、`System.Collections.Generic`(编辑器下加 `UnityEditor`),其余命名空间——含 `System.Linq`——显式 using,与真实 Unity C# 一致(缺 using 的 LINQ 调用有静态提示)
- **语言追着 LLM 的坑跑**:每个实测踩坑都变成语言修复或静态检查模式,配 251 案例语料回归(见 [CI 门禁](#十工程纪律作为特性)),修复永不回退

详见[脚本语言](Embedded/script_ref/overview.md)。

## 二、面向 AI 的错误与输出工程

这一层的设计假设是:**agent 会犯错,把每个可预测的错误在机制上接住**。

### 静态坑位检查(`llm_hints`)

脚本执行前经正则模式库扫描,已知 LLM 错误模式各产出 `{code, message, suggestion}` 三元组,**解析失败时提示依然已附上**:

| 模式 | 提示内容(节选) |
|------|----------------|
| `TMP_TEXT` / `ADD_COMPONENT_TMP_TEXT` / `NEW_TMP_TEXT` | TMP_Text 是抽象基类,应使用 TextMeshProUGUI / TextMeshPro |
| `THREADING_BLOCK` | Thread.Sleep 等会冻结编辑器主线程,给出"拆多次调用 + Bash sleep"的具体方案 |
| `HINT-GAMEOBJECT_FIND` | GameObject.Find 落空（不存在或未激活）合并诊断并内插实际查找名,指向 find_objects / FindObjectsOfType(true) / transform.Find |
| `DOMAIN_RELOAD` | isPlaying 赋值/AssetDatabase 导入等会触发域重载,指向 play_mode 工具与 `--since` 日志模式 |
| `LOCK_STATEMENT` | 单线程无需锁,给出删除 lock 的改写 |
| `LINQ_MISSING_USING` | 缺 `using System.Linq;` 的 LINQ 调用,给出补 using 建议 |
| `ASYNC_SYNTAX` / `AWAIT_SYNTAX` / `YIELD_SYNTAX` | await/async/yield 是合法标识符但这些事故形态解析必败,给出循环/回调改写 |
| `REFLECTION_USAGE` | `SetValue` 写 / `InvokeMember` / `Assembly.Load` 等会被拦截的形态,预先给出正确写通道（读侧放行） |

### 错误自带处方

- 反射写被拦截时,按场景给出路:Unity 对象序列化字段 → `PropUtils.SetProperty`(Editor,Undo + 持久化);纯 C# 对象 / Player → `DebugUtils.SetFieldValue`
- 方法无匹配重载时,指引 `listTypesInAssembly` 列出候选
- 类型解析失败区分"类型不存在"与"类型在命名空间中"
- 错误带行号、列号;ANTLR 解析错误一次报告多个

### 防假成功体系

agent 最大的浪费不是失败,是**以为成功了**。以下机制让"半成功"显形:

- **`unity_console_errors`**:脚本执行期间 Unity Console 的 Error/Exception 被捕获并塞进响应——`SaveAsPrefabAsset` 等 Unity 侧拒绝不再隐形。同文本重复错误聚合为 `(×N)` 并封顶 10 条 + 溢出行（全量经 `get_logs --level=error`）
- 静态成员拼接未解析 → 响亮报错而非静默 null
- 对 prefab 实例写入时报告 override 状态,agent 知道写入为什么"看起来没生效"
- CLI 绝不静默连到另一个 Unity 实例(宁可报错)
- 公共成员赋值失败不再静默吞掉

### 输出预推导

把 agent 会推错的部分在 Unity 侧先算好,附加在原始字段之后:

- **`layout_source`**:RectTransform 的最终尺寸由谁驱动(父 LayoutGroup[精确到控制哪个轴] / 自身 ContentSizeFitter / LayoutElement / 手动锚点)——写错对象前就知道权限在哪。以组件级注记(`componentDetails[].note`)输出,不混入字段列表
- **`screen_rect` / `screen_pos`**:屏幕几何由 `UiScreenGeom` 单一换算链统一计算(处理三种 Canvas 渲染模式),get_object / click_ui / USL / 截图标注四处同源
- `m_LocalRotation` 条目自动附局部欧拉注记(`note: "euler: (x, y, z)"`,文本模式渲染为紧邻字段的 `── euler:` 行)——欧拉是旋转字段的派生表示,不是独立字段;请求 `m_LocalRotation` 即获得
- 超长字段截断附 `... (N)` 计数;≥3 字段的组件自动多行排版

### 响应内渐进教学(reminder)

10% 概率在成功响应附一条提示(共 7 条:addon 复用、序列化字段写法、反射读已放行、parseJson、Temp 脚本转正、instance_id 用法、refresh 时间戳 + `get_logs --since`),并**显式标注"与本次结果无关"**——防止模型把随机提示误读为本次命令的诊断信息。

### 按需文档

`script_ref`(无参 overview + builtin/csharp_diff/safety/addon——与 C# 相同的部分不重复,只讲差异与宿主 API)、`usl_ref`(overview/reference/examples)、`workflow`、CLI `help` / `help <cmd>`(含示例)——agent 随时自取知识,不占常驻上下文。

### 类型自诊断

`findType` / `canResolveType` / `listAssemblies` / `listTypesInAssembly`——类型问题先验证再提交,不拿执行当试错。

### 确定性

- 全部字符串/数值操作 culture-invariant,系统区域不影响解析行为
- CLI `--json` 输出契约:单文档、五类 typed error(`unity|connection|cli|protocol|timeout`)、退出码语义

## 三、带安全边界的执行

- **双层名单制沙箱**:静态层看源码里的名字(SafetyChecker),运行时层看解析出的真实类型(RuntimeTypeGuard——别名、`getType`、返回值链、基类链都收口);反射**读**放行(`typeof` / `GetFields` / `GetValue` 等),**写**路由到 SerializedObject / PropUtils(带 Undo);`Invoke`、`Assembly` 装载拦截
- **文件沙箱**:`System.IO` 只读白名单方法 + 路径限制在工程目录及 Unity 应用数据目录;网络 / 进程 / 注册表 / 线程等已知危险类目按名单拦截,`@param` 防注入、脚本路径限工程内
- **如实声明**:黑名单无法穷尽 API 面——沙箱是纵深防御的一层,不是隔离边界,不可信来源的脚本不执行(完整安全模型见脚本语言文档)
- **持续红队演进**:多轮实弹审计(伪装成 agent 的逃逸尝试逐轮封堵),覆盖网络出网/进程衍生/序列化 RCE/委托铸造/用户私有通道/资产写入投毒等逃逸面,每轮均有回归测试锁定——审计明细见 CHANGELOG 的 security 条目
- **执行限额**:超时、循环次数、对象创建数、调用深度可配(Control Panel 中调整),慢语句自动告警
- **守护即教学**:每次拦截都附"为什么拦 + 该用什么代替",不是裸拒绝

## 四、编辑器与打包后 Player 通吃

- **同一套命令,两个世界**:Editor(命名管道)与打包 Player(TCP + UDP 局域网信标发现)行为一致;`execute_script` 的解释器是纯托管实现,**生产 IL2CPP Player 里照跑**
- **无状态连接 + 域重载韧性**:每次调用独立建连,编译断连无感;管道服务自动复活;瞬时管道错误自动重试一次;异步命令(`refresh_assets` / `run_tests` / `play_mode`)跨域重载存活,marker log + `--since` 时间戳取回结果
- **多实例零冲突**:每实例独立管道(工程路径哈希派生命名),`scan` 以 project_path 标识实例、`pair` 按路径选择,不存在会话路由状态
- **双前端共享内核**:MCP Server 与 CLI 引用同一 UnityUseCore;CLI 是自包含单文件 exe,零运行时依赖,agent 用 Bash 直接调

## 五、帧级时序自动化(USL 时序脚本)

agent 一轮"观察-决策"往返以秒计,游戏的反应窗口以帧计——USL 把反应闭环搬进 Unity 进程内:

- **`.usl` 时序脚本按帧调度**:行间隐式隔 1 帧、click 跨 2 帧,`hold 30f` 级别的精确输入序列可表达;wait-until-true 轮询任意 UCMD 谓词
- **双后端注入**:dispatch 后端(uGUI 事件分发)+ 注入后端(Input System 虚拟设备 + StateEvent,`--real` 走真实设备层),`input_backends` 探测能力
- **交互命令族**:`click_ui`(元素级)、`fill_inputfield`、`status`、`play_mode`(带 wait 与状态语义)
- **视觉 grounding 基建**:截图可叠加**带数值标签的坐标网格 + 原点标记**——图像自身携带坐标系,不依赖模型的坐标习惯;`--at` 十字线做"预测 → 渲染 → 目视确认"闭环
- **UI 测试 playground**:执行 `input_playground` addon 即建演练场靶标,示例脚本随包位于 `Samples~/USL/`

详见 [USL 设计文档](USL.md)。

## 六、性能分析

- **`profile_analyze`**:读 Profiler 缓冲、最差帧归因、报告输出——性能问题不用开 Profiler 窗口,agent 一条命令拿到结构化结果

## 七、全链路调试与回归

- **单步调试解释器**:断点、逐语句执行、变量快照——解释执行独有的调试深度
- **内置脚本 IDE**(`Tools/NovaUnityUse/Script Debugger`):语法校验、多错误收集、执行、单步(Step Into / Run To Line)、变量面板、`@param` 自动生成参数控件
- **回归基建**:251 案例语料库 + dump-diff 仪式(CI 里做 baseline 门禁)、headless 测试 runner(一条命令全量回归)、Executor/SteppableExecutor 一致性 harness(33 案例零分叉)、T4 生成物漂移检查
- **CI**:构建 + CLI 冒烟、语料门禁、生成物一致性、自托管 Unity 全量测试

## 八、可复用能力:Addon 系统

- **参数化脚本即资产**:`.ucmd` + `@name/@param` 元数据,`list_addons` 发现、`pair` 顺带返回清单、reminder 引导复用、Editor 浏览器(UI 可搜可点)
- **复杂参数过边界**:`fields_json` 模式——嵌套结构以 JSON 传参、脚本内 `parseJson` 展开
- **演进路径**:临时脚本 → 加元数据转 Addon → 高频的固化为正式 C# 工具,全程零编译
- **双用途**:同一份 Addon 既可在 Script Debugger 手动执行,也可被 agent 通过 `execute_script` 调用

## 九、人的工作流(不需要 AI 也能用)

- **Hierarchy 右键菜单**:
  - Copy Scene Path — 自动附 InstanceID(`Parent/Child (InstanceID: 12345)`),粘贴即可被 agent 精确定位
  - Copy Hierarchy — 深度可选(1/2/3/5/All)的结构树,含组件与激活态
  - Copy Object Info — 全组件属性清单
- **Control Panel**:服务状态、执行限额、通信日志开关
- **UcmdBehaviour 组件**:`.ucmd` 文件 / 内联脚本映射到 Unity 生命周期(Awake/Start/Update…,每事件可开关),支持**保留变量的热重载**,Inspector 显示函数列表与变量状态

## 十、工程纪律作为特性

- **带日期的决策记录**([DesignDecisions.md](DesignDecisions.md)):为什么做、为什么不做、何时改主意——包括被推翻的决策与"考虑过但否决"的记录
- **版本与变更可追溯**:Directory.Build.props 单一版本源(CI 拦漂移)、Keep a Changelog 格式、"变更与 changelog 同 commit"制度
- **为下一个 agent 写的文档**:AGENTS.md 里的编译验证协议、dump-diff 仪式——工程知识沉淀给人类和 AI 共用

---

## 相关文档

- [脚本语言](Embedded/script_ref/overview.md) | [USL 时序脚本](USL.md)
- [设计决策](DesignDecisions.md) | [架构](ARCHITECTURE.md) | [脚本调试器](../UnityUsePackage/Docs/ScriptDebugger.md)
