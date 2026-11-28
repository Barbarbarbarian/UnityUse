#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Usl
{
    /// <summary>运行选项（调用级；全局上限在 UslSettings / 命令层钳制）。</summary>
    internal sealed class UslRunOptions
    {
        public double TimeoutSec = 60;
        public int MaxEvents = 10000;
        /// <summary>为本次被接受的运行创建并终结一个 Task（调度器单测可关闭）。</summary>
        public bool TrackTask;
        /// <summary>终态回调（主线程）：marker 日志、pause_on_finish、delete_on_success 在命令层挂这里。</summary>
        public Action<UslRunSnapshot>? OnFinished;
    }

    /// <summary>运行状态快照（命令层直接序列化；字段名即响应契约）。</summary>
    [Serializable]
    internal sealed class UslRunSnapshot
    {
        public string status = "idle";                  // idle | running | completed | failed | aborted
        public string finished_reason = "";             // end | step_failed | wait_failed | timeout | aborted | domain_reload
        public int current_line;
        public int total_lines;
        public double elapsed_ms;
        public int events_dispatched;
        /// <summary>任何终态都执行了输入复位（true）；running 中为 null。</summary>
        public bool? input_state_clean;
        public UslFailureInfo? error;
        /// <summary>? 降级警告与射线告警的记录（行号/动词/信息）。</summary>
        public List<string> failures = new();
        /// <summary>环境性告警（编辑模式射线降级等，一次性说明，不逐行刷屏）。</summary>
        public string? note;
        public string? script_path;
        public string task_id = "";
        public string backend = "";
        /// <summary>提交时是否在播放态——退出 Play 的终止裁决用（编辑态提交的脚本跨 Play 继续跑是设计行为）。</summary>
        public bool submitted_in_play;
        public double started_at_unix_ms;

        /// <summary>浅复制（failures 列表换新引用，元素共享——命令层即刻序列化，无后续变异）。</summary>
        public UslRunSnapshot Copy()
        {
            var copy = (UslRunSnapshot)MemberwiseClone();
            copy.failures = new List<string>(failures);
            return copy;
        }
    }

    /// <summary>失败四要素（UISUsl.md §10.4）：位置 / 原因 / 上下文救济 / 补救指向。</summary>
    [Serializable]
    internal sealed class UslFailureInfo
    {
        public int line;
        public string verb = "";
        public string? arg;
        public string message = "";
        public string? context;
        public string? remedy;
        public bool tolerated;
    }

    /// <summary>
    /// 帧调度器：时间线 → 逐 Tick 推进。纯 C# 状态机（不含 UnityEngine 生命周期依赖），
    /// 双宿主驱动（Player/播放态 = MonoBehaviour.Update；编辑态 = EditorApplication.update）；
    /// 单测可直接手动 Tick，确定性最好。
    ///
    /// 帧语义（§3.5，默认贴近物理真实）：行间隔 1 帧；click/tap 内部 down→1帧→up；
    /// type 每字符 down/up 分帧；hold 显式时长覆盖；单帧 down+up 是低频未测试状态，不产生。
    ///
    /// 退出路径不变量（§5.3）：任何终态（end/step_failed/wait_failed/timeout/aborted/domain_reload）
    /// 都调用 backend.ReleaseAllHeld() 并上报 input_state_clean=true。
    ///
    /// 单飞：同一时刻仅一脚本在跑（一个虚拟鼠标）。所有方法只在主线程调用（命令经
    /// RuntimeThreadDispatcher 进主线程，宿主 Tick 也在主线程——无需锁）。
    /// </summary>
    internal sealed class UslScheduler
    {
        /// <summary>全局唯一实例（单飞语义所在）。</summary>
        public static readonly UslScheduler Instance = new();

        private const int MaxExpandedStatements = 100_000;   // repeat 展开上限（跑飞防护第一道）

        private readonly List<UslStmt> _flat = new();
        private IEnumerator<bool>? _runner;
        private IUslBackend? _backend;
        private IUslEnvironment? _env;
        private UslRunOptions? _options;
        private UslRunSnapshot _snapshot = new();

        private bool _abortRequested;
        private double _deadlineSec;

        public UslRunSnapshot Snapshot => CloneSnapshot();

        public bool IsRunning => _snapshot.status == "running";

        private UslScheduler() { }

        /// <summary>
        /// 提交：repeat 展开 + 展开上限检查。已 running 时拒绝（单飞）。
        /// 所有权契约：成功则 env/backend 归调度器（任何终态必清理）；拒绝则就地释放——
        /// 单飞拒绝是常态路径，不清理会泄漏日志订阅，注入后端的虚拟鼠标/键盘永驻
        /// （多余 Mouse 设备会干扰 InputSystemUIInputModule 的设备匹配）。
        /// </summary>
        public bool TrySubmit(UslTimeline timeline, IUslBackend backend, IUslEnvironment env, UslRunOptions options,
            string? scriptPath, out string? rejectReason)
        {
            rejectReason = null;
            if (IsRunning)
            {
                rejectReason = "another input script is already running (single-flight); abort it first or wait for completion";
                CleanupRejected(env, backend);
                return false;
            }

            _flat.Clear();
            if (!ExpandStatements(timeline.Statements, _flat))
            {
                rejectReason = $"script too large after repeat expansion (limit {MaxExpandedStatements} statements); reduce repeat counts";
                CleanupRejected(env, backend);
                return false;
            }

            _backend = backend;
            _env = env;
            _options = options;
            _abortRequested = false;
            _deadlineSec = options.TimeoutSec;
            _lastFailureLine = -1;   // 新运行重新计数：上一轮的失败行去重不能吞本轮失败

            var taskId = options.TrackTask ? TaskRegistry.Schedule("run_usl") : "";
            _snapshot = new UslRunSnapshot
            {
                status = "running",
                total_lines = timeline.TotalLines,
                script_path = scriptPath,
                task_id = taskId,
                backend = backend.Name,
                submitted_in_play = Application.isPlaying,
                started_at_unix_ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            if (taskId.Length > 0)
            {
                TaskRegistry.Start(taskId);
                TaskRegistry.SetPhase(taskId, "running");
            }
            _runner = Run();
            return true;
        }

        /// <summary>宿主每帧调用；idle 时零开销。手动调用（测试）= 确定性驱动一"帧"。</summary>
        public void Tick()
        {
            if (_snapshot.status != "running" || _runner == null) return;

            // 顺序：超时/中止/事件上限 → 推进
            if (_env!.NowSeconds() > _deadlineSec)
            {
                Terminate("failed", "timeout", $"script exceeded timeout ({_options!.TimeoutSec:F0}s)");
                return;
            }
            if (_abortRequested)
            {
                Terminate("aborted", "aborted", null);
                return;
            }
            if (_backend!.EventsDispatched > _options!.MaxEvents)
            {
                Terminate("failed", "timeout",
                    $"event count limit exceeded ({_options.MaxEvents}); a repeat may be runaway — reduce counts or add waits");
                return;
            }

            bool more;
            try
            {
                more = _runner.MoveNext();
            }
            catch (UslScriptFailure f)
            {
                Terminate("failed", f.Reason, null, f.Info);
                return;
            }
            catch (Exception ex)
            {
                // 后端/环境意外异常：按 step_failed 收口，绝不静默
                var info = new UslFailureInfo
                {
                    line = _snapshot.current_line,
                    verb = "internal",
                    message = ex.Message
                };
                Terminate("failed", "step_failed", null, info);
                return;
            }

            if (!more && _snapshot.status == "running")
            {
                // 迭代器自然结束（正常跑完——Run() 末尾已置终态；此处兜底）
                Terminate("completed", "end", null);
            }
        }

        public void RequestAbort() => _abortRequested = true;

        /// <summary>拒绝路径的资源释放（与 Terminate 的清理不变量对称；Dispose/ReleaseAllHeld 均幂等）。</summary>
        private static void CleanupRejected(IUslEnvironment env, IUslBackend backend)
        {
            try { env.Dispose(); }
            catch (Exception ex) { Debug.LogWarning($"[USL] env dispose after rejected submit failed: {ex.Message}"); }
            try { backend.ReleaseAllHeld(); }
            catch (Exception ex) { Debug.LogWarning($"[USL] backend cleanup after rejected submit failed: {ex.Message}"); }
        }

        /// <summary>
        /// 域重载后合成终态：静态实例随重载归零，Editor 宿主凭 SessionState 标记重建
        /// aborted/domain_reload 快照——status 不凭空消失（§5.5），下次查询/提交后覆盖。
        /// 只从 idle（无信息态）合成：任何已有终态不可覆写——快脚本先于重载自然完成的
        /// completed 必须原样保留（marker 与 usl_status 两通道一致）。
        /// </summary>
        public void SynthesizeDomainReloadTerminal(string? scriptPath, string? taskId = null)
        {
            if (_snapshot.status != "idle") return;
            _snapshot = new UslRunSnapshot
            {
                status = "aborted",
                finished_reason = "domain_reload",
                script_path = scriptPath,
                task_id = taskId ?? "",
                backend = "dispatch",
                input_state_clean = true
            };
        }

        // ── 时间线执行（迭代器：yield return true = 等待 1 帧） ──

        private IEnumerator<bool> Run()
        {
            foreach (var stmt in _flat)
            {
                _snapshot.current_line = stmt.Line;
                if (stmt is UslActionStmt act)
                {
                    // 操作过程可观测：每条动作带本地时间戳输出（用户/agent 可见模拟时间线）。
                    // 回显原文在写入前登记进 env 排除集（逐字匹配免重建——时间戳就在原文里）：
                    // wait-until-log 轮询"脚本开始后的日志"，而回显本身是开始后写入且含过滤词
                    // 原文，不排除则任何 wait 立即自匹配、wait_failed 永不可达。log 动词的输出
                    // （[USL] {消息}，无 L{n}: 步骤前缀）不经登记，照常可匹配。
                    var echo = $"[USL] {DateTime.Now:HH:mm:ss.fff} L{stmt.Line}: {Summarize(act)}";
                    _env!.ExcludeLogFromWait(echo);
                    Debug.Log(echo);
                    var step = RunAction(act);
                    while (step.MoveNext())
                        yield return true;
                }
                // 行间隔帧（§3.5 隐式隔帧）：上一行的结果对下一行可见（Canvas 布局重建在帧末）
                yield return true;
            }
            Terminate("completed", "end", null);
        }

        /// <summary>动作摘要（日志用）：动词 + 参数序列，长文本截断。</summary>
        private static string Summarize(UslActionStmt act)
        {
            var parts = new List<string>();
            foreach (var a in act.Args)
            {
                var d = Describe(a) ?? a switch { UslArrowArg => "->", _ => "" };
                if (a is UslStringArg s && s.Value.Length > 40)
                    d = d.Substring(0, 40) + "…";
                if (d.Length > 0) parts.Add(d);
            }
            var severity = act.Severity switch
            {
                UslSeverity.Tolerant => "?",
                UslSeverity.Strict => "!",
                _ => ""
            };
            return $"{act.Verb}{severity} {string.Join(" ", parts)}".TrimEnd();
        }

        private IEnumerator<bool> RunAction(UslActionStmt act)
        {
            switch (act.Verb)
            {
                case "move":
                    Apply(_backend!.MoveTo(TargetOf(act)), act);
                    yield break;

                case "click":
                {
                    var (button, target) = ParseClick(act);
                    // 先就位隔一帧再按下：按下射线取指针记录的当前位置，同帧 teleport+按下
                    // 会以旧位置（新指针记录默认 0,0）落点——与 scroll 的 hover 竞态同构
                    Apply(_backend!.MoveTo(target), act);
                    yield return true;
                    Apply(_backend.PointerDown(target, button), act);
                    yield return true;                       // down → 1 帧 → up：物理真实跨 2 帧
                    Apply(_backend.PointerUp(target, button), act);
                    yield break;
                }

                case "drag":
                {
                    var (from, to, steps) = ParseDrag(act);
                    if (!UslTargetResolver.TryResolve(from, out var fromPos, out _, out var e1, out var c1))
                        ThrowFail(act, from, e1 ?? "resolve failed", c1, "check the path (list_hierarchy/find_objects)");
                    if (!UslTargetResolver.TryResolve(to, out var toPos, out _, out var e2, out var c2))
                        ThrowFail(act, to, e2 ?? "resolve failed", c2, "check the path (list_hierarchy/find_objects)");

                    Apply(_backend!.MoveTo(from), act);      // 先就位隔一帧（与 click/scroll 同构的落点竞态防护）
                    yield return true;
                    Apply(_backend.DragBegin(from, 0), act);
                    yield return true;                       // down 后至少 1 帧才开始移动
                    for (var i = 1; i <= steps; i++)
                    {
                        var t = (float)i / steps;
                        var p = Vector2.Lerp(fromPos, toPos, t);
                        Apply(_backend.DragMoveTo(p.x, p.y), act);
                        yield return true;
                    }
                    Apply(_backend.DragEnd(), act);
                    yield break;
                }

                case "wait":
                {
                    var d = (UslNumberArg)act.Args[0];
                    if (d.Unit == "f")
                    {
                        var frames = Math.Max(1, (int)d.Value);
                        for (var i = 0; i < frames; i++)
                            yield return true;
                    }
                    else
                    {
                        var until = _env!.NowSeconds() + ToSeconds(d);
                        while (_env.NowSeconds() < until)
                            yield return true;
                    }
                    yield break;
                }

                case "wait-until-active":
                {
                    var (path, timeout) = ParseWaitUntil(act, out var target);
                    var start = _env!.NowSeconds();
                    while (true)
                    {
                        if (_env.IsTargetActive(path)) yield break;
                        if (_env.NowSeconds() - start > timeout)
                        {
                            TolerateOrFail(act, target, "wait_failed",
                                $"'{path}' not active within {timeout:F0}s",
                                null,
                                "the object may never appear — verify with find_objects (include_inactive=true); use '?' to tolerate absence");
                            yield break;
                        }
                        yield return true;
                    }
                }

                case "wait-until-log":
                {
                    var (filter, timeout) = ParseWaitUntilLog(act);
                    var start = _env!.NowSeconds();
                    while (true)
                    {
                        if (_env.LogContains(filter, 0)) yield break;
                        if (_env.NowSeconds() - start > timeout)
                        {
                            TolerateOrFail(act, null, "wait_failed",
                                $"no log containing \"{filter}\" within {timeout:F0}s",
                                null,
                                "check the filter text (get_logs to inspect); use '?' to tolerate absence");
                            yield break;
                        }
                        yield return true;
                    }
                }

                case "wait-until-true":
                {
                    var expr = act.Args.OfType<UslStringArg>().First().Value;
                    var timeout = ParseTimeout(act, 5.0);
                    var start = _env!.NowSeconds();
                    while (true)
                    {
                        if (_env.EvalCondition(expr, out var evalError))
                        {
                            yield break;
                        }
                        if (evalError != null)
                        {
                            // 求值失败(编译错/非 bool/运行时异常)≠ 假——按 step_failed 四要素收口
                            ThrowFail(act, act.Args.OfType<UslStringArg>().First(),
                                $"wait-until-true: {evalError}",
                                null, "fix the expression (execute_script can validate it); strict bool required — no truthiness");
                            yield break;
                        }
                        if (_env.NowSeconds() - start > timeout)
                        {
                            TolerateOrFail(act, null, "wait_failed",
                                $"expression never became true within {timeout:F0}s: ({expr})",
                                null,
                                "check the expression (evaluate it via execute_script); use '?' to tolerate");
                            yield break;
                        }
                        yield return true;
                    }
                }

                case "key":
                {
                    var mode = ((UslIdentArg)act.Args[0]).Name;
                    var keyName = ((UslIdentArg)act.Args[1]).Name;
                    Apply(mode == "down" ? _backend!.KeyDown(keyName) : _backend!.KeyUp(keyName), act);
                    yield break;
                }

                case "tap":
                {
                    var keyName = ((UslIdentArg)act.Args[0]).Name;
                    Apply(_backend!.KeyDown(keyName), act);
                    yield return true;                       // down → 1 帧 → up（与 click 同款跨 2 帧）
                    Apply(_backend.KeyUp(keyName), act);
                    yield break;
                }

                case "hold":
                {
                    var keyName = ((UslIdentArg)act.Args[0]).Name;
                    var d = (UslNumberArg)act.Args[1];
                    Apply(_backend!.KeyDown(keyName), act);
                    if (d.Unit == "f")
                    {
                        var frames = Math.Max(1, (int)d.Value);
                        for (var i = 0; i < frames; i++)
                            yield return true;
                    }
                    else
                    {
                        var until = _env!.NowSeconds() + ToSeconds(d);
                        while (_env.NowSeconds() < until)
                            yield return true;
                    }
                    Apply(_backend.KeyUp(keyName), act);
                    yield break;
                }

                case "type":
                {
                    var (typeTarget, text) = ParseType(act);

                    if (typeTarget != null)
                    {
                        // 带目标：先点击聚焦（就位+down/up 各分帧，与 click 相同的落点防护）
                        Apply(_backend!.MoveTo(typeTarget), act);
                        yield return true;
                        Apply(_backend.PointerDown(typeTarget, 0), act);
                        yield return true;
                        Apply(_backend.PointerUp(typeTarget, 0), act);
                        yield return true;
                    }

                    foreach (var ch in text)
                    {
                        // 字符→键映射由后端完成（Key 表在注入程序集）：覆盖全部标点与
                        // Shift 组合语义（US 布局），大写字母与上档符号统一走 needShift
                        var keyName = _backend!.MapTypeChar(ch, out var needShift);
                        if (keyName == null)
                        {
                            Apply(UslResult.Fail(
                                $"type: cannot type character '{ch}' (U+{(int)ch:X4}) — no key mapping for this layout; " +
                                "use fill_inputfield for arbitrary text, or '?' to skip the character"), act);
                            continue;
                        }
                        if (needShift)
                        {
                            Apply(_backend.KeyDown("LeftShift"), act);
                            yield return true;
                        }
                        Apply(_backend.KeyDown(keyName), act);
                        // 文本通道与按下同帧（真实打字语义）：键级消费者读状态，文本级消费者
                        // （TMP/InputField 的 onTextInput / Input.inputString）收字符事件
                        Apply(_backend.TypeChar(ch), act);
                        yield return true;
                        Apply(_backend.KeyUp(keyName), act);
                        yield return true;
                        if (needShift)
                        {
                            Apply(_backend.KeyUp("LeftShift"), act);
                            yield return true;
                        }
                    }
                    yield break;
                }

                case "scroll":
                {
                    var (scrollTarget, notches) = ParseScroll(act);
                    if (scrollTarget != null)
                    {
                        // 先就位并隔一帧再发滚轮：滚轮分发走模块的 hover 链（pointerEnter），
                        // 同帧 teleport+滚轮会在 hover 完成前把滚轮派发到 null（一次性消费）；
                        // 位置先行一帧，模块完成 raycast/enter 后滚轮才有落点。
                        // 第二帧仍带目标：injected 同位置重解析幂等（hover 已建立）；
                        // dispatch 的目标形态直接分发（编辑态裸坐标无射线可用）
                        Apply(_backend!.MoveTo(scrollTarget), act);
                        yield return true;
                    }
                    Apply(_backend!.Scroll(scrollTarget, notches), act);
                    yield break;
                }

                // ── 动作动词（2026-10 批次）：世界/编辑器操作，与输入动词两族并存 ──

                case "log":
                {
                    var (message, level) = ParseLog(act);
                    switch (level)
                    {
                        case "warning": Debug.LogWarning($"[USL] {message}"); break;
                        case "error": Debug.LogError($"[USL] {message}"); break;
                        default: Debug.Log($"[USL] {message}"); break;
                    }
                    yield break;
                }

                case "pause_editor":
                case "stop_play":
                case "profiler_record":
                case "profiler_stop":
                {
                    var args = ParseActionArgs(act);
                    var hook = UslEditorHooks.RunEditorAction;
                    if (hook == null)
                    {
                        // Player/无编辑器宿主：按失败收口（`?` 容忍）——动作动词是 Editor 能力
                        Apply(UslResult.Fail(
                            $"'{act.Verb}' is an editor-only action (no editor host in this build); " +
                            "suffix '?' to tolerate when targeting player builds"), act);
                        yield break;
                    }
                    Apply(hook(act.Verb, args), act);
                    yield break;
                }

                case "screenshot":
                {
                    var args = ParseActionArgs(act);
                    var hook = UslEditorHooks.RunEditorAction;
                    if (hook != null)
                    {
                        Apply(hook(act.Verb, args), act);
                    }
                    else
                    {
                        // Player 兜底：设备级截屏（帧末异步落盘；无 view/output 定制）
                        var path = args.Length > 0 ? args[0] as string : null;
                        var file = path != null && path.Trim().Length > 0 ? path : $"usl_shot_{DateTime.Now:HHmmss}.png";
                        UnityEngine.ScreenCapture.CaptureScreenshot(file);
                        Debug.Log($"[USL] screenshot (player) -> {file} (written at end of frame)");
                    }
                    yield break;
                }

                default:
                    ThrowFail(act, null,
                        $"verb '{act.Verb}' is not executable on this backend",
                        null, "known verbs: " + string.Join(", ", UslDriver.KnownVerbs));
                    yield break;
            }
        }

        /// <summary>log 动词参数：STRING 消息 + 可选 IDENT 级别（info|warning|error，校验层已保证）。</summary>
        private static (string message, string level) ParseLog(UslActionStmt act)
        {
            var message = "";
            var level = "info";
            foreach (var a in act.Args)
            {
                if (a is UslStringArg s) message = s.Value;
                else if (a is UslIdentArg id) level = id.Name;
            }
            return (message, level);
        }

        /// <summary>动作动词参数 → object?[]（校验层保证形状；字符串解引号、bool 解析）。</summary>
        private static object?[] ParseActionArgs(UslActionStmt act)
        {
            var list = new List<object?>();
            foreach (var a in act.Args)
            {
                switch (a)
                {
                    case UslStringArg s: list.Add(s.Value); break;
                    case UslIdentArg id:
                        if (id.Name == "true") list.Add(true);
                        else if (id.Name == "false") list.Add(false);
                        else list.Add(id.Name);
                        break;
                }
            }
            return list.ToArray();
        }

        private static (UslTarget? target, int notches) ParseScroll(UslActionStmt act)
        {
            UslTarget? target = null;
            var notches = 1;
            foreach (var a in act.Args)
            {
                var t = ToTarget(a);
                if (t != null) target = t;
                else if (a is UslNumberArg n) notches = (int)n.Value;
            }
            return (target, notches);
        }

        private static (UslTarget? target, string text) ParseType(UslActionStmt act)
        {
            // 位置消歧（与 UslDriver 校验层同款）：两个 STRING → 第一个是引号目标、第二个是文本；
            // 单个 STRING → 文本（目标缺省 = 当前焦点）。目标亦可显式给路径/坐标/单段 IDENT。
            var strs = act.Args.OfType<UslStringArg>().ToList();
            var targetArg = act.Args.FirstOrDefault(a => a is UslPathArg or UslCoordArg or UslIdentArg)
                            ?? (strs.Count == 2 ? strs[0] : null);
            var text = (strs.Count == 2 ? strs[1].Value : strs.FirstOrDefault()?.Value) ?? "";
            return (targetArg == null ? null : ToTarget(targetArg), text);
        }

        // ── 严重度裁决（§3.4/§10.1：默认居中，? 降档，! 升档） ──

        private void Apply(UslResult r, UslActionStmt act)
        {
            if (r.Error != null)
            {
                if (act.Severity == UslSeverity.Tolerant)
                {
                    RecordFailure(act, null, r.Error, tolerated: true);
                    return;
                }
                ThrowFail(act, null, r.Error, null,
                    "check the path (list_hierarchy/find_objects) or coordinates; use '?' on this line to tolerate failure");
            }
            if (r.Warning != null)
            {
                if (act.Severity == UslSeverity.Strict)
                    ThrowFail(act, null, r.Warning, null,
                        "'!' requires raycast hit — target is blocked or validation unavailable; remove '!' or clear the occluder");
                RecordFailure(act, null, r.Warning, tolerated: act.Severity == UslSeverity.Tolerant);
            }
            if (r.Detail != null)
            {
                // NU-137：信息性回执（screenshot 的输出路径/捕获任务号）——追加进快照 note，
                // 不参与严重度裁决、不进 failures（成功动词的回执不是失败）；追加而非 ??=，
                // 与 raycast-skip 的一次性 note 共存
                _snapshot.note = _snapshot.note == null ? r.Detail : _snapshot.note + "; " + r.Detail;
            }
        }

        private void TolerateOrFail(UslActionStmt act, UslArg? arg, string reason, string message, string? context, string remedy)
        {
            if (act.Severity == UslSeverity.Tolerant)
            {
                RecordFailure(act, arg, message, tolerated: true);
                return;
            }
            ThrowFail(act, arg, message, context, remedy, reason);
        }

        private void RecordFailure(UslActionStmt act, UslArg? arg, string message, bool tolerated)
        {
            // raycast-skip 类环境告警：一次性进快照 note，不逐行刷屏（编辑模式降级属环境状态而非该行问题）
            if (message.StartsWith("raycast skipped"))
            {
                _snapshot.note ??= message;
                return;
            }
            // 每语句只记一条（click 的 down/up 两次解析失败不重复刷屏）
            if (_lastFailureLine == act.Line) return;
            _lastFailureLine = act.Line;
            _snapshot.failures.Add($"line {act.Line} ({act.Verb}{(tolerated ? "?" : "")}): {message}");
        }

        private int _lastFailureLine = -1;

        private void ThrowFail(UslActionStmt act, object? arg, string message, string? context, string remedy, string reason = "step_failed")
        {
            throw new UslScriptFailure(new UslFailureInfo
            {
                line = act.Line,
                verb = act.Verb,
                arg = Describe(arg),
                message = message,
                context = context,
                remedy = remedy,
                tolerated = false
            }, reason);
        }

        // ── 参数解读 ──

        private static UslTarget TargetOf(UslActionStmt act)
        {
            foreach (var a in act.Args)
            {
                var t = ToTarget(a);
                if (t != null) return t;
            }
            throw new InvalidOperationException("no target argument");
        }

        private static (int button, UslTarget target) ParseClick(UslActionStmt act)
        {
            var button = 0;
            UslTarget? target = null;
            for (var i = 0; i < act.Args.Count; i++)
            {
                var a = act.Args[i];
                // 按钮名 IDENT 是修饰词的两种形态：目标已定（尾缀 click @A right）或其后紧跟目标
                // （前缀 click right @A，覆盖 UslDriver 校验层背书的 [button] target 形态）。
                // 单独出现（click right）按单段路径解释——与校验层一致。
                if (a is UslIdentArg id && IsButtonName(id.Name) &&
                    (target != null || (i + 1 < act.Args.Count && IsPotentialTarget(act.Args[i + 1]))))
                {
                    if (id.Name == "right") button = 1;
                    else if (id.Name == "middle") button = 2;
                    if (target == null)
                    {
                        i++;
                        target = ToTarget(act.Args[i]) ?? target;
                    }
                }
                else
                {
                    var t = ToTarget(a);
                    if (t != null) target = t;
                }
            }
            return (button, target ?? throw new InvalidOperationException("click: no target"));
        }

        private static bool IsPotentialTarget(UslArg a) =>
            a is UslPathArg or UslCoordArg or UslIdentArg;

        private static bool IsButtonName(string s) => s is "left" or "right" or "middle";

        private static (UslTarget from, UslTarget to, int steps) ParseDrag(UslActionStmt act)
        {
            var arrow = act.Args.FindIndex(a => a is UslArrowArg);
            var from = ToTarget(act.Args[arrow - 1]) ?? throw new InvalidOperationException("drag: no from");
            var to = ToTarget(act.Args[arrow + 1]) ?? throw new InvalidOperationException("drag: no to");
            var steps = 10;
            if (act.Args.Count > arrow + 2 && act.Args[arrow + 3] is UslNumberArg n && n.Unit != null)
                steps = Math.Max(1, (int)(n.Unit == "f" ? n.Value : ToSeconds(n) * 60));   // 秒×参考帧率；ms/s 经 ToSeconds 折算
            return (from, to, steps);
        }

        private static (string path, double timeoutSec) ParseWaitUntil(UslActionStmt act, out UslArg targetArg)
        {
            targetArg = act.Args.FirstOrDefault(a => a is UslPathArg or UslCoordArg or UslStringArg)
                        ?? act.Args.FirstOrDefault(a => a is UslIdentArg ia && ia.Name != "timeout")
                        ?? throw new InvalidOperationException("wait-until-active: no target");
            var path = targetArg switch
            {
                UslPathArg p => p.Path,
                UslIdentArg id => id.Name,          // 单段路径
                UslStringArg sq => sq.Value,        // 引号路径（含空格名字）
                _ => throw new InvalidOperationException("wait-until-active: target must be a path")
            };
            return (path, ParseTimeout(act, 5.0));
        }

        private static (string filter, double timeoutSec) ParseWaitUntilLog(UslActionStmt act)
        {
            // 与 ParseWaitUntil 同款：引号 filter 优先，裸词（IDENT，UslDriver 接受的 single-word
            // filter 形态）兜底——原实现 FirstOrDefault 只认 UslStringArg，裸词落到 throw 变 internal
            var filterArg = act.Args.FirstOrDefault(a => a is UslStringArg)
                            ?? act.Args.FirstOrDefault(a => a is UslIdentArg ia && ia.Name != "timeout");
            var filter = filterArg switch
            {
                UslStringArg s => s.Value,
                UslIdentArg id => id.Name,
                _ => throw new InvalidOperationException("wait-until-log: no filter")
            };
            return (filter, ParseTimeout(act, 5.0));
        }

        private static double ParseTimeout(UslActionStmt act, double defaultSec)
        {
            for (var i = 0; i + 1 < act.Args.Count; i++)
            {
                if (act.Args[i] is UslIdentArg id && id.Name == "timeout" && act.Args[i + 1] is UslNumberArg n)
                    return ToSeconds(n);
            }
            return defaultSec;
        }

        private static double ToSeconds(UslNumberArg n) => n.Unit switch
        {
            "f" => n.Value / 60.0,      // 帧按 60fps 折算（编辑态 update 频率不定，统一按参考帧率）
            "ms" => n.Value / 1000.0,
            "s" => n.Value,
            _ => n.Value
        };

        private static UslTarget? ToTarget(UslArg a) => a switch
        {
            UslPathArg p => new UslTarget
            {
                Path = p.Path,
                HasOffset = p.Offset != null,
                OffX = p.Offset?.X ?? 0,
                OffY = p.Offset?.Y ?? 0
            },
            // 引号路径（A2）：名字含空格/特殊字符的路径（如 "Scroll View"）——目标位动词的
            // STRING 参数按路径解释（type 的文本参数由位置消歧：目标在前、文本在后）
            UslStringArg sq => new UslTarget { Path = sq.Value, Quoted = true },
            UslCoordArg c => new UslTarget { HasCoord = true, X = c.X, Y = c.Y },
            UslIdentArg id => new UslTarget { Path = id.Name },   // 单段路径
            _ => null
        };

        private static bool IsTargetish(UslArg a) => a is UslPathArg or UslCoordArg;

        private static string? Describe(object? a) => a switch
        {
            UslPathArg p => p.Path,
            UslCoordArg c => $"{c.X},{c.Y}",
            UslTarget t => t.HasCoord ? $"{t.X},{t.Y}" : t.Path,
            UslStringArg s => s.Value,
            UslIdentArg i => i.Name,
            UslNumberArg n => n.Unit != null ? $"{n.Value}{n.Unit}" : n.Value.ToString(CultureInfo.InvariantCulture),
            _ => null
        };

        // ── 展开 / 终态 ──

        private static bool ExpandStatements(List<UslStmt> source, List<UslStmt> sink)
        {
            foreach (var stmt in source)
            {
                if (sink.Count >= MaxExpandedStatements) return false;
                if (stmt is UslRepeatStmt rep)
                {
                    for (var i = 0; i < rep.Count; i++)
                    {
                        if (!ExpandStatements(rep.Body, sink)) return false;
                    }
                }
                else
                {
                    sink.Add(stmt);
                }
            }
            return true;
        }

        private void Terminate(string status, string reason, string? message, UslFailureInfo? error = null)
        {
            if (_snapshot.status != "running") return;

            try
            {
                _backend?.ReleaseAllHeld();   // 退出清理不变量：任何终态都不留悬空按键
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[USL] ReleaseAllHeld failed during cleanup: {ex.Message}");
            }

            _snapshot.status = status;
            _snapshot.finished_reason = reason;
            _snapshot.elapsed_ms = _env?.NowSeconds() * 1000.0 ?? 0;
            _snapshot.events_dispatched = _backend?.EventsDispatched ?? 0;
            _snapshot.input_state_clean = true;
            if (error != null) _snapshot.error = error;
            if (message != null && _snapshot.error == null)
                _snapshot.error = new UslFailureInfo { line = _snapshot.current_line, message = message };

            _env?.Dispose();

            // Task 终态先于命令层 marker：status(task_id) 与旧 marker 由同一快照收口。
            if (_options?.TrackTask == true && _snapshot.task_id.Length > 0)
            {
                var terminal = _snapshot.status == "completed"
                    ? TaskRegistry.StatusCompleted
                    : _snapshot.status == "failed"
                        ? TaskRegistry.StatusFailed
                        : TaskRegistry.StatusCancelled;
                TaskRegistry.Complete(
                    _snapshot.task_id, terminal, CloneSnapshot(),
                    _snapshot.finished_reason,
                    _snapshot.error?.message ?? $"USL run ended: {_snapshot.finished_reason}");
            }

            var cb = _options?.OnFinished;
            _runner = null;
            cb?.Invoke(CloneSnapshot());
        }

        private UslRunSnapshot CloneSnapshot()
        {
            var clone = _snapshot.Copy();
            if (IsRunning)
                clone.elapsed_ms = _env?.NowSeconds() * 1000.0 ?? 0;
            clone.events_dispatched = _backend?.EventsDispatched ?? clone.events_dispatched;
            return clone;
        }

        private sealed class UslScriptFailure : Exception
        {
            public readonly UslFailureInfo Info;
            public readonly string Reason;

            public UslScriptFailure(UslFailureInfo info, string reason) : base(info.message)
            {
                Info = info;
                Reason = reason;
            }
        }
    }
}
