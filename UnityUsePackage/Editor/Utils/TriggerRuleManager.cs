#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 触发规则引擎（Editor only）：规则 = 触发器（延时/帧号/UCMD 条件表达式）+ 动作序列 + marker 名。
    /// EditorApplication.update 每帧检查，触发时在同一个主线程回调内原子执行全部动作并发终态 marker，
    /// get_logs --filter &lt;规则名&gt; 可轮询。锚点在登记时刻快照进规则（play_start 锚由 EnteredPlayMode
    /// 写入 SessionState），agent 的登记延迟不影响触发精度。
    ///
    /// 域重载（黑障）存活照 PendingActionQueue 模式：规则表镜像到
    /// &lt;project&gt;/.unityuse/trigger_rules.json（原子写；SessionState 单值约 62KB 上限,
    /// run_script 规则内嵌完整脚本文本,几条大脚本就让整表静默蒸发——2026-10 改文件存储），
    /// 新域首次 update Tick 时恢复并删除文件（会话语义：编辑器干净退出即失效,崩溃残留可恢复）；
    /// 条件 AST 缓存不可序列化，恢复时按源码重建，失败则发 abort marker 终结。
    /// 帧计数器随域重载归零:恢复时所有帧域状态（锚/冷却/评估帧）统一重锚(见 Recover)。
    /// 退出 Play 清除所有 play_start 锚规则（play 结束后时序规则无意义，汇总日志即可，不逐条 abort）。
    ///
    /// 入口（2026-10-21 起）：无对外入口——UCMD builtin Schedule/CancelRules/ListRules 与
    /// TriggerRuleBuiltins 桥已移除（编排职能不属于 UCMD：脚本是同步单发的短命世界）。
    /// 引擎本体（规则表/锚点/域重载恢复/逐帧判定/原子动作）保留在此，作为未来 UIS
    /// 时间线编排的底座（UIS 的 InputScriptScheduler 是同形态的纯 C# 状态机）。
    /// 对外暴露时机与形态随 UIS 编排设计定，未定之前不新增任何入口。
    /// </summary>
    [InitializeOnLoad]
    public static class TriggerRuleManager
    {
        private const string LogPrefix = "[UnityUse]";
        private const string PlayAnchorKey = "UnityUse.TriggerRules.PlayStartAnchor";
        private const string AnchorRegistration = "registration";
        private const string AnchorPlayStart = "play_start";

        /// <summary>活跃规则数上限（防 agent 失控登记）。</summary>
        private const int MaxActiveRules = 64;

        /// <summary>条件求值的每帧总预算（毫秒）：超时把剩余条件规则顺延到下一帧，不阻塞编辑器循环。</summary>
        private const double ConditionEvalBudgetMs = 2.0;

        public const string TriggerDelaySeconds = "delay_seconds";
        public const string TriggerDelayRealtime = "delay_realtime";
        public const string TriggerDelayFrames = "delay_frames";
        public const string TriggerFrameIndex = "frame_index";
        public const string TriggerCondition = "condition";

        private static readonly List<TriggerRuleSpec> _rules = new();
        private static readonly object _lock = new();
        private static bool _recovered;
        private static bool _batchAllowedForTest;

        /// <summary>规则触发完成（marker 已发）。测试订阅观察，避免依赖日志捕获。</summary>
        public static event Action<TriggerFireResult>? OnRuleFired;

        static TriggerRuleManager()
        {
            // 子进程守卫(公共实现见 SessionInfo):AssetImportWorker 等跳过,
            // 避免子进程误起规则循环或读写规则文件
            if (SessionInfo.IsSubprocess()) return;

            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            // 干净退出即失效（会话语义,与原 SessionState 存活语义一致）;崩溃残留可在下次启动恢复
            EditorApplication.quitting += () =>
            {
                try { if (File.Exists(PersistPath)) File.Delete(PersistPath); } catch { }
            };

            // 恢复不在静态构造里做，推迟到首次 Tick（照 PendingActionQueue）：
            // 保证日志订阅就绪（abort marker 能进日志缓冲）且所有 [InitializeOnLoad] 先完成
        }

        #region 登记 / 取消 / 查询（builtin 调用，主线程）

        /// <summary>
        /// 登记规则。同步校验（条件 parse+safety、动作类型白名单、锚点是否已过），
        /// 失败抛 TriggerRuleException（脚本作者立即看到，不留"到点才发现"）。
        /// 同名规则替换（幂等重跑语义：重跑配方不会叠加旧规则）。返回规则 id。
        /// </summary>
        public static string Schedule(TriggerRuleSpec spec)
        {
            EnsureRecovered();
            if (spec == null) throw new TriggerRuleException("rule spec is null");
            if (spec.trigger == null) throw new TriggerRuleException("rule spec requires a 'trigger'");

            var nowFrame = Time.frameCount;
            var nowTime = Time.time;
            var nowRealtime = Time.realtimeSinceStartup;

            ValidateTrigger(spec.trigger, nowFrame, nowTime, nowRealtime);
            ValidateActions(spec.actions);

            // batchmode/-adb2 编辑器不驱动 update 循环(静态构造已跳过订阅):规则登记了也永不触发,
            // 与其静默无效,不如显式拒绝(与 input_script 的 batchmode 拒绝语义对齐)
            if (SessionInfo.IsSubprocess() && !_batchAllowedForTest)
                throw new TriggerRuleException(
                    "trigger rules require a driven editor update loop — batchmode/-adb2 editors never tick; " +
                    "use an interactive editor session");

            // 锚点快照：registration 取当前值；play_start 取 EnteredPlayMode 写入的 SessionState 锚
            if (spec.anchor_kind == AnchorPlayStart)
            {
                if (!TryReadPlayAnchor(out var anchorFrame, out var anchorTime, out var anchorRealtime))
                    throw new TriggerRuleException(
                        "play_start anchor unavailable: anchor is captured at EnteredPlayMode — " +
                        "either not in play mode, or play started before this feature was loaded");
                spec.anchor_time = anchorTime;
                spec.anchor_realtime = anchorRealtime;

                // mid-play 域重载(Recompile And Continue Playing)后 frameCount 归零,锚还带着旧域大帧号:
                // 差值为负时"已过"检查放行、IsDue 要等计数爬回旧域量级——重基到当前帧(延时重新计时)
                if (anchorFrame > nowFrame)
                {
                    anchorFrame = nowFrame;
                    Debug.LogWarning($"{LogPrefix} play_start frame anchor predates a frame-counter reset " +
                                     "(mid-play reload) — re-anchored to the current frame; frame-based delays restart");
                }
                spec.anchor_frame = anchorFrame;

                // 晚登记竞态：目标时刻已过 → 立即报错（agent 换更大的目标重试），不静默错过/立即触发
                var pastReason = CheckAnchorAlreadyPast(spec.trigger, anchorFrame, anchorTime, anchorRealtime,
                    nowFrame, nowTime, nowRealtime);
                if (pastReason != null) throw new TriggerRuleException(pastReason);
            }
            else
            {
                spec.anchor_kind = AnchorRegistration;
                spec.anchor_frame = nowFrame;
                spec.anchor_time = nowTime;
                spec.anchor_realtime = nowRealtime;
            }

            if (string.IsNullOrWhiteSpace(spec.name))
                spec.name = "rule_" + Guid.NewGuid().ToString("N")[..8];

            // Time.time 在编辑模式不推进——delay_seconds 锚在 play 外语义失效，放行但明确警告
            if (spec.trigger.type == TriggerDelaySeconds && !EditorApplication.isPlaying)
                Debug.LogWarning($"{LogPrefix} delay_seconds anchored outside play mode: Time.time does not advance in edit mode; use delay_realtime or delay_frames instead (rule '{spec.name}')");

            spec.id = Guid.NewGuid().ToString("N");
            spec.status = "active";
            spec.fire_count = 0;
            spec.last_fired_frame = 0;
            spec.last_eval_frame = -1;

            lock (_lock)
            {
                if (_rules.Count >= MaxActiveRules && _rules.All(r => r.name != spec.name))
                    throw new TriggerRuleException($"too many active rules (max {MaxActiveRules}); CancelRules(...) first");
                // 同名替换：移除旧 pending 规则,并 Invalidate 其条件 AST 缓存(否则旧 id 的 Program 永久滞留)
                var replacedIds = _rules.Where(r => r.name == spec.name).Select(r => r.id).ToList();
                _rules.RemoveAll(r => r.name == spec.name);
                foreach (var replacedId in replacedIds) TriggerConditionEvaluator.Invalidate(replacedId);
                _rules.Add(spec);
                Persist();
            }

            Debug.Log($"{LogPrefix} trigger rule scheduled: {spec.name} — {Describe(spec)}");
            return spec.id;
        }

        /// <summary>按名字或 id 取消规则，返回取消数。</summary>
        public static int CancelRules(IEnumerable<string> namesOrIds)
        {
            EnsureRecovered();
            var wanted = new HashSet<string>(namesOrIds ?? Array.Empty<string>());
            lock (_lock)
            {
                var removed = _rules.Where(r => wanted.Contains(r.name) || wanted.Contains(r.id)).ToList();
                if (removed.Count == 0) return 0;
                _rules.RemoveAll(r => removed.Contains(r));
                foreach (var r in removed) TriggerConditionEvaluator.Invalidate(r.id);
                Persist();
                return removed.Count;
            }
        }

        /// <summary>取消全部规则，返回取消数。</summary>
        public static int CancelAll()
        {
            EnsureRecovered();
            lock (_lock)
            {
                var count = _rules.Count;
                _rules.Clear();
                TriggerConditionEvaluator.ClearCache();
                Persist();
                return count;
            }
        }

        /// <summary>活跃规则快照（id/名称/触发器摘要/状态），JSON 字符串，供 ListRules() 返回。</summary>
        public static string ListRulesJson()
        {
            EnsureRecovered();
            lock (_lock)
            {
                var list = _rules.Select(r => new
                {
                    id = r.id,
                    name = r.name,
                    status = r.status,
                    trigger = Describe(r),
                    anchor_kind = r.anchor_kind,
                    fire_count = r.fire_count,
                }).ToList();
                return JsonConvert.SerializeObject(list, Formatting.Indented);
            }
        }

        #endregion

        #region 触发判定（纯函数，测试直接喂值）

        /// <summary>
        /// 延时/帧号类触发是否到期。condition 类型不走此处（由 Tick 求值表达式）。
        /// 帧边界语义：&gt;= 即到期，命中后在当前 update 回调内触发。
        /// </summary>
        public static bool IsDue(TriggerRuleSpec rule, int nowFrame, double nowTime, double nowRealtime)
        {
            switch (rule.trigger.type)
            {
                case TriggerDelaySeconds:
                    return nowTime - rule.anchor_time >= rule.trigger.value;
                case TriggerDelayRealtime:
                    return nowRealtime - rule.anchor_realtime >= rule.trigger.value;
                case TriggerDelayFrames:
                    return nowFrame - rule.anchor_frame >= rule.trigger.value;
                case TriggerFrameIndex:
                    return nowFrame >= rule.trigger.value;
                default:
                    return false;
            }
        }

        /// <summary>repeat 冷却门：触发过至少一次且距上次触发不足 interval_frames 时不再触发。
        /// 统一用帧冷却（对 delay/condition 类型一致），count&gt;0 表示总触发次数上限。</summary>
        private static bool InCooldown(TriggerRuleSpec rule, int nowFrame)
        {
            return rule.repeat != null
                   && rule.fire_count > 0
                   && nowFrame < rule.last_fired_frame + rule.repeat.interval_frames;
        }

        private static bool RepeatExhausted(TriggerRuleSpec rule)
        {
            // 一次性规则（repeat == null）触发即移除；repeat 规则在 count>0 且达到总次数时移除
            if (rule.repeat == null) return true;
            return rule.repeat.count > 0 && rule.fire_count >= rule.repeat.count;
        }

        #endregion

        #region 主循环

        private static void Tick()
        {
            if (!_recovered)
            {
                _recovered = true;
                RecoverFromSessionState();
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            List<TriggerRuleSpec> snapshot;
            lock (_lock)
            {
                if (_rules.Count == 0) return;
                snapshot = _rules.ToList();
            }

            var nowFrame = Time.frameCount;
            var nowTime = Time.time;
            var nowRealtime = Time.realtimeSinceStartup;
            var evalWatch = Stopwatch.StartNew();
            var budgetExhausted = false;

            foreach (var rule in snapshot)
            {
                if (rule.status != "active") continue;
                if (InCooldown(rule, nowFrame)) continue;

                if (rule.trigger.type == TriggerCondition)
                {
                    // 超时保护：到期未触发按失败终结，发 abort marker（轮询方拿到明确终态）
                    if (rule.trigger.expire_frames > 0 && nowFrame - rule.anchor_frame > rule.trigger.expire_frames)
                    {
                        Finalize(rule, "expired",
                            $"condition did not fire within {rule.trigger.expire_frames} frames");
                        continue;
                    }

                    if (rule.trigger.every_frames > 1 && rule.last_eval_frame >= 0
                        && nowFrame - rule.last_eval_frame < rule.trigger.every_frames)
                        continue;

                    if (budgetExhausted) continue; // 预算耗尽：本帧顺延，不阻塞编辑器循环

                    bool conditionHolds;
                    try
                    {
                        conditionHolds = TriggerConditionEvaluator.Evaluate(rule.id, rule.trigger.expr!);
                    }
                    catch (Exception ex)
                    {
                        // 求值失败（解析后运行期错误等）：终结规则，防止每帧刷错
                        Finalize(rule, "condition_error", ex.Message);
                        continue;
                    }
                    rule.last_eval_frame = nowFrame;
                    if (evalWatch.Elapsed.TotalMilliseconds > ConditionEvalBudgetMs) budgetExhausted = true;

                    if (conditionHolds) Fire(rule, nowFrame, nowTime);
                }
                else if (IsDue(rule, nowFrame, nowTime, nowRealtime))
                {
                    Fire(rule, nowFrame, nowTime);
                }
            }
        }

        /// <summary>触发：动作序列在无锁区执行（动作可能嵌套 Schedule，不能持锁），随后发 marker 并按 repeat 决定去留。</summary>
        private static void Fire(TriggerRuleSpec rule, int nowFrame, double nowTime)
        {
            rule.fire_count++;
            rule.last_fired_frame = nowFrame;

            var actionResults = TriggerRuleActions.ExecuteAll(rule);
            var payload = new TriggerFireResult
            {
                success = actionResults.All(a => a.ok),
                rule_id = rule.id,
                name = rule.name,
                reason = "fired",
                fired_at_frame = nowFrame,
                fired_at_time = nowTime,
                actions = actionResults,
                fire_count = rule.fire_count,
            };
            EmitMarker(rule.name, payload);
            OnRuleFired?.Invoke(payload);

            lock (_lock)
            {
                if (RepeatExhausted(rule)) _rules.Remove(rule);
                Persist();
            }
        }

        /// <summary>非正常终结（过期/条件错误/恢复失败）：移除规则并发 success=false 的终态 marker。</summary>
        private static void Finalize(TriggerRuleSpec rule, string reason, string? error)
        {
            lock (_lock)
            {
                _rules.Remove(rule);
                TriggerConditionEvaluator.Invalidate(rule.id);
                Persist();
            }
            EmitMarker(rule.name, new TriggerFireResult
            {
                success = false,
                rule_id = rule.id,
                name = rule.name,
                reason = reason,
                error = error,
                fire_count = rule.fire_count,
            });
            Debug.LogWarning($"{LogPrefix} trigger rule '{rule.name}' finalized: {reason}" +
                             (string.IsNullOrEmpty(error) ? "" : $" — {error}"));
        }

        private static void EmitMarker(string name, TriggerFireResult payload)
        {
            // 与 PendingActionQueue 相同的 marker 惯例：get_logs --filter <name> 轮询即得
            Debug.Log($"{LogPrefix} ===== {name}: {JsonConvert.SerializeObject(payload, Formatting.None)} =====");
        }

        #endregion

        #region 域重载存活 / Play 模式锚点

        private static string PersistPath => Path.Combine(
            Directory.GetParent(Application.dataPath)!.FullName, ".unityuse", "trigger_rules.json");

        private static void Persist()
        {
            try
            {
                // 原子写(临时文件+Move):Persist 在登记/取消/触发各路径高频调用,
                // 半截文件会让恢复端整表反序列化失败
                var dir = Path.GetDirectoryName(PersistPath)!;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var tmp = PersistPath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(_rules));
                // Unity 的 netstandard 配置没有 File.Move(overwrite) 重载:先删后移
                //(单写者场景,删除与移动之间的窗口无并发写)
                if (File.Exists(PersistPath)) File.Delete(PersistPath);
                File.Move(tmp, PersistPath);
            }
            catch (Exception ex)
            {
                // 响亮失败:静默降级 = 下一次域重载全量丢规则且无任何 abort marker
                Debug.LogError($"{LogPrefix} failed to persist trigger rules to {PersistPath}: {ex.Message}");
            }
        }

        /// <summary>
        /// 域重载后恢复：规则自包含（锚点快照在规则里），条件规则重建求值缓存，失败逐条 abort。
        /// 帧计数器随域重载归零:所有帧域状态(锚/冷却/评估帧)统一重锚,否则带着旧域大帧号进新域,
        /// repeat 冷却/condition 的 every_frames 门/expire 超时会长期恒真或恒假(规则休眠数万帧)。
        /// </summary>
        private static void RecoverFromSessionState()
        {
            List<TriggerRuleSpec>? restored = null;
            try
            {
                if (File.Exists(PersistPath))
                {
                    restored = JsonConvert.DeserializeObject<List<TriggerRuleSpec>>(File.ReadAllText(PersistPath));
                    // 消费即删(会话语语):域重载后规则要么进表、要么按下方逻辑终结,文件不再代表活状态;
                    // 进表的会在循环尾重新 Persist
                    File.Delete(PersistPath);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} failed to restore trigger rules: {ex.Message}");
                try { if (File.Exists(PersistPath)) File.Delete(PersistPath); } catch { }
            }

            if (restored == null || restored.Count == 0) return;

            var dropped = 0;
            var reAnchored = 0;
            lock (_lock)
            {
                var nowFrame = Time.frameCount;
                foreach (var rule in restored)
                {
                    // ExitingPlayMode 清理的兜底：play 已结束的 play 锚规则无意义
                    if (rule.anchor_kind == AnchorPlayStart && !EditorApplication.isPlaying)
                    {
                        dropped++;
                        continue;
                    }

                    // 帧计数器域重置:帧域锚按类型重锚
                    if (rule.anchor_frame > nowFrame)
                    {
                        switch (rule.trigger.type)
                        {
                            case TriggerDelayFrames:
                                // 延时重新计时(保守,与登记侧 play_start 重基同款语义)
                                rule.anchor_frame = nowFrame;
                                reAnchored++;
                                break;
                            case TriggerFrameIndex:
                                // 绝对帧号在新计数下无意义:按"登记时的剩余量"重等(保守)
                                rule.trigger.value = nowFrame + (rule.trigger.value - rule.anchor_frame);
                                rule.anchor_frame = nowFrame;
                                reAnchored++;
                                break;
                            default:
                                // condition 的 expire 窗口以 anchor 为基准,负差永不超时——窗口重启;
                                // delay_seconds/realtime 不用帧锚,重置无副作用
                                rule.anchor_frame = nowFrame;
                                reAnchored++;
                                break;
                        }
                    }

                    // 纯帧域状态无条件钳制:repeat 冷却(旧 last_fired 大帧号 → 冷却恒开)
                    // 与 condition 的 every_frames 门(旧 last_eval → 恒跳过)在归零后全部冻结
                    if (rule.last_fired_frame > nowFrame) rule.last_fired_frame = nowFrame;
                    if (rule.last_eval_frame > nowFrame) rule.last_eval_frame = -1;

                    if (rule.trigger.type == TriggerCondition)
                    {
                        try
                        {
                            TriggerConditionEvaluator.Validate(rule.trigger.expr);
                        }
                        catch (Exception ex)
                        {
                            dropped++;
                            EmitMarker(rule.name, new TriggerFireResult
                            {
                                success = false,
                                rule_id = rule.id,
                                name = rule.name,
                                reason = "invalid_after_reload",
                                error = ex.Message,
                            });
                            continue;
                        }
                    }

                    _rules.Add(rule);
                }
                if (_rules.Count > 0) Persist();
            }
            if (reAnchored > 0)
                Debug.LogWarning($"{LogPrefix} frame counter reset detected (domain reload): " +
                                 $"{reAnchored} rule(s) re-anchored into the new frame domain " +
                                 "(frame delays restart from now; repeat cooldowns released)");
            if (dropped > 0)
                Debug.Log($"{LogPrefix} trigger rules recovered: {_rules.Count} active, {dropped} dropped (play ended / invalid)");
        }

        private static void EnsureRecovered()
        {
            if (_recovered) return;
            _recovered = true;
            RecoverFromSessionState();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            switch (state)
            {
                case PlayModeStateChange.EnteredPlayMode:
                    // play 起始锚：新域静态构造先于本事件（Unity 时序），必然捕获到。
                    // Time.time 进 play 归零（play 相对秒的免费锚）；frameCount 不归零（编辑器累计），必须记。
                    SessionState.SetString(PlayAnchorKey,
                        string.Join("|",
                            Time.frameCount.ToString(CultureInfo.InvariantCulture),
                            Time.time.ToString("R", CultureInfo.InvariantCulture),
                            Time.realtimeSinceStartup.ToString("R", CultureInfo.InvariantCulture)));
                    break;

                case PlayModeStateChange.ExitingPlayMode:
                {
                    EnsureRecovered();
                    int removed;
                    lock (_lock)
                    {
                        removed = _rules.RemoveAll(r => r.anchor_kind == AnchorPlayStart);
                        if (removed > 0) Persist();
                    }
                    if (removed > 0)
                        Debug.Log($"{LogPrefix} play mode exiting: removed {removed} play-anchored trigger rule(s)");
                    break;
                }

                case PlayModeStateChange.EnteredEditMode:
                    SessionState.EraseString(PlayAnchorKey);
                    break;
            }
        }

        private static bool TryReadPlayAnchor(out int frame, out double time, out double realtime)
        {
            frame = 0;
            time = 0;
            realtime = 0;
            var raw = SessionState.GetString(PlayAnchorKey, "");
            if (string.IsNullOrEmpty(raw)) return false;
            var parts = raw.Split('|');
            if (parts.Length != 3
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out frame)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out time)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out realtime))
                return false;
            return true;
        }

        #endregion

        #region 校验

        private static void ValidateTrigger(TriggerSpec trigger, int nowFrame, double nowTime, double nowRealtime)
        {
            switch (trigger.type)
            {
                case TriggerDelaySeconds:
                case TriggerDelayRealtime:
                case TriggerDelayFrames:
                    if (trigger.value < 0)
                        throw new TriggerRuleException($"trigger.value must be >= 0 for '{trigger.type}'");
                    break;

                case TriggerFrameIndex:
                    if (nowFrame >= trigger.value)
                        throw new TriggerRuleException(
                            $"frame_index {trigger.value} already passed (editor is at frame {nowFrame})");
                    break;

                case TriggerCondition:
                    // parse + SafetyChecker 立即执行，错误当场抛出
                    TriggerConditionEvaluator.Validate(trigger.expr);
                    if (trigger.every_frames < 1) trigger.every_frames = 1;
                    break;

                default:
                    throw new TriggerRuleException(
                        $"unknown trigger.type '{trigger.type}'. Valid: {TriggerDelaySeconds}, {TriggerDelayRealtime}, " +
                        $"{TriggerDelayFrames}, {TriggerFrameIndex}, {TriggerCondition}");
            }
        }

        /// <summary>play_start 锚的晚登记检查（registration 锚在登记时刻，不可能已过）。</summary>
        private static string? CheckAnchorAlreadyPast(TriggerSpec trigger,
            int anchorFrame, double anchorTime, double anchorRealtime,
            int nowFrame, double nowTime, double nowRealtime)
        {
            switch (trigger.type)
            {
                case TriggerDelayFrames when nowFrame - anchorFrame >= trigger.value:
                    return $"play_start anchor + {trigger.value} frames already passed " +
                           $"(anchor frame {anchorFrame}, now {nowFrame})";
                case TriggerDelaySeconds when nowTime - anchorTime >= trigger.value:
                    return $"play_start anchor + {trigger.value}s (Time.time) already passed " +
                           $"(anchor {anchorTime:F2}s, now {nowTime:F2}s)";
                case TriggerDelayRealtime when nowRealtime - anchorRealtime >= trigger.value:
                    return $"play_start anchor + {trigger.value}s (realtime) already passed";
                default:
                    return null;
            }
        }

        private static void ValidateActions(List<ActionSpec> actions)
        {
            if (actions == null || actions.Count == 0)
                throw new TriggerRuleException("rule requires at least one action");
            foreach (var action in actions)
            {
                if (!TriggerRuleActions.AllTypes.Contains(action.type))
                    throw new TriggerRuleException(
                        $"unknown action type '{action.type}'. Valid: {string.Join(", ", TriggerRuleActions.AllTypes)}");
                if (action.type == TriggerRuleActions.RunScript && string.IsNullOrEmpty(action.code))
                    throw new TriggerRuleException("run_script action requires 'code'");
                if (action.type == TriggerRuleActions.ScheduleAction && action.spec == null)
                    throw new TriggerRuleException("schedule action requires a nested rule 'spec'");
            }
        }

        private static string Describe(TriggerRuleSpec rule)
        {
            var t = rule.trigger;
            var triggerDesc = t.type switch
            {
                TriggerCondition => $"condition '{t.expr}'" +
                                    (t.expire_frames > 0 ? $" (expires in {t.expire_frames}f)" : ""),
                TriggerFrameIndex => $"at frame {t.value}",
                _ => $"+{t.value} {t.type.Substring(t.type.LastIndexOf('_') + 1)}",
            };
            var anchorDesc = rule.anchor_kind == AnchorPlayStart ? "since play start" : "since registration";
            var repeatDesc = rule.repeat == null
                ? ""
                : $" repeat every {rule.repeat.interval_frames}f" +
                  (rule.repeat.count > 0 ? $" x{rule.repeat.count}" : "");
            return $"{triggerDesc} {anchorDesc} -> [{string.Join(", ", rule.actions.Select(a => a.type))}]{repeatDesc}";
        }

        #endregion

        #region 测试辅助（照 PendingActionQueue 的 ForTest 惯例）

        /// <summary>当前活跃规则数（测试断言用）。</summary>
        public static int ActiveCount
        {
            get { lock (_lock) { return _rules.Count; } }
        }

        /// <summary>测试用：规则文件路径（供测试直接播种/断言恢复场景）。</summary>
        public static string PersistKey => PersistPath;

        /// <summary>测试用：Play 锚 SessionState 键名。</summary>
        public static string PlayAnchorPersistKey => PlayAnchorKey;

        /// <summary>测试用：手动触发恢复流程（模拟域重载后的恢复）。</summary>
        public static void RecoverForTest() => RecoverFromSessionState();

        /// <summary>测试用：清空规则与持久化文件（测试隔离用），并放开 batchmode 登记
        /// （headless 测试跑在 -batchmode 下,生产语义是 Schedule 显式拒绝）。</summary>
        public static void ClearForTest()
        {
            _batchAllowedForTest = true;
            lock (_lock)
            {
                _rules.Clear();
                TriggerConditionEvaluator.ClearCache();
                SessionState.EraseString(PlayAnchorKey);
                try { if (File.Exists(PersistPath)) File.Delete(PersistPath); } catch { }
            }
        }

        /// <summary>测试用：只清内存规则表、保留 SessionState 镜像（配合 RecoverForTest 模拟域重载恢复，
        /// 走的是 Schedule 的真实序列化产物，避免测试程序集依赖 Newtonsoft）。</summary>
        public static void ResetInMemoryForTest()
        {
            lock (_lock)
            {
                _rules.Clear();
                TriggerConditionEvaluator.ClearCache();
            }
        }

        /// <summary>测试用：播种 play 起始锚（模拟 EnteredPlayMode 已发生）。</summary>
        public static void SeedPlayAnchorForTest(int frame, double time, double realtime)
        {
            SessionState.SetString(PlayAnchorKey,
                string.Join("|",
                    frame.ToString(CultureInfo.InvariantCulture),
                    time.ToString("R", CultureInfo.InvariantCulture),
                    realtime.ToString("R", CultureInfo.InvariantCulture)));
        }

        /// <summary>测试用：直接执行规则的动作序列并发 marker（不经 Tick/移除逻辑）。</summary>
        public static TriggerFireResult FireForTest(TriggerRuleSpec rule)
        {
            var results = TriggerRuleActions.ExecuteAll(rule);
            var payload = new TriggerFireResult
            {
                success = results.All(a => a.ok),
                rule_id = rule.id,
                name = rule.name,
                fired_at_frame = Time.frameCount,
                fired_at_time = Time.time,
                actions = results,
                fire_count = ++rule.fire_count,
            };
            EmitMarker(rule.name, payload);
            OnRuleFired?.Invoke(payload);
            return payload;
        }

        /// <summary>测试用：模拟 playModeStateChanged 分支（如 ExitingPlayMode 清场）。</summary>
        public static void HandlePlayModeChangedForTest(PlayModeStateChange state) => OnPlayModeChanged(state);

        /// <summary>测试用：求值一个条件表达式（TriggerConditionEvaluator 为 internal）。</summary>
        public static bool EvaluateConditionForTest(string expr) => TriggerConditionEvaluator.EvaluateForTest(expr);

        /// <summary>测试用：规则快照（只读视图）。</summary>
        public static List<TriggerRuleSpec> RulesForTest()
        {
            lock (_lock) { return _rules.ToList(); }
        }

        #endregion
    }

    /// <summary>规则登记/校验失败的统一异常（builtin 层转 ScriptRuntimeException 报给脚本作者）。</summary>
    public class TriggerRuleException : Exception
    {
        public TriggerRuleException(string message) : base(message) { }
    }

    #region 模型（snake_case 字段与 UCMD 对象字面量键一致，Newtonsoft 直接往返）

    [Serializable]
    public class TriggerRuleSpec
    {
        public string id = "";
        public string name = "";

        /// <summary>锚类型：registration（登记时刻，默认）| play_start（EnteredPlayMode 快照）。</summary>
        public string anchor_kind = "";

        /// <summary>锚点快照（登记时填充；跨域重载存活的核心——规则自包含）。</summary>
        public int anchor_frame;
        public double anchor_time;
        public double anchor_realtime;

        public TriggerSpec trigger = new();
        public List<ActionSpec> actions = new();

        /// <summary>重复策略：null = 一次性；否则触发后冷却 interval_frames 再判定，count&gt;0 为总次数上限。</summary>
        public RepeatSpec? repeat;

        /// <summary>动作失败策略：abort_rest（默认，中止剩余动作）| continue。</summary>
        public string on_error = "abort_rest";

        // ── 运行时状态（随镜像持久化，跨域重载存活）──
        public int fire_count;
        public int last_fired_frame;
        public int last_eval_frame = -1;
        public string status = "active";
    }

    [Serializable]
    public class TriggerSpec
    {
        /// <summary>delay_seconds | delay_realtime | delay_frames | frame_index | condition。</summary>
        public string type = "";

        /// <summary>delay_* 的时长 / frame_index 的绝对帧号。</summary>
        public double value;

        /// <summary>condition 的 UCMD bool 表达式。</summary>
        public string? expr;

        /// <summary>condition 求值节流（每 N 帧求值一次），默认 1。</summary>
        public int every_frames = 1;

        /// <summary>condition 超时保护：锚起超过 N 帧未触发按失败终结（0 = 不限）。</summary>
        public int expire_frames;
    }

    [Serializable]
    public class ActionSpec
    {
        public string type = "";

        /// <summary>pause_editor 的目标值（默认 true）。</summary>
        public bool value = true;

        /// <summary>profiler_record：给路径走 StartSession（.data 文件），否则内存缓冲模式。</summary>
        public string? session_file;

        /// <summary>profile_analyze 参数（与 profile_analyze 命令一致）。</summary>
        public int frames;
        public int top;
        public string? dump_path;

        /// <summary>run_script 的脚本文本。</summary>
        public string? code;

        /// <summary>log 的消息与级别（info|warning|error）。</summary>
        public string? message;
        public string? level;

        /// <summary>schedule 嵌套动作的子规则 spec（触发时校验并登记，时间线编排用）。</summary>
        public Dictionary<string, object>? spec;
    }

    [Serializable]
    public class RepeatSpec
    {
        /// <summary>触发后的冷却帧数。</summary>
        public int interval_frames;

        /// <summary>总触发次数上限（0 = 不限）。</summary>
        public int count;
    }

    /// <summary>单个动作的执行结果（进 marker payload）。</summary>
    [Serializable]
    public class ActionResult
    {
        public string type = "";
        public bool ok;
        public string? error;

        /// <summary>小摘要（如 profile_analyze 的扫描区间），大数据一律走 artifacts 文件。</summary>
        public string? detail;

        /// <summary>产物文件路径（dump/截图等），marker 里只带路径不塞内容。</summary>
        public List<string> artifacts = new();
    }

    /// <summary>规则终态（marker 的 payload）：fired / expired / condition_error / invalid_after_reload。</summary>
    [Serializable]
    public class TriggerFireResult
    {
        public bool success;
        public string rule_id = "";
        public string name = "";
        public string reason = "";
        public int fired_at_frame;
        public double fired_at_time;
        public List<ActionResult> actions = new();
        public int fire_count;
        public string? error;
    }

    #endregion
}
