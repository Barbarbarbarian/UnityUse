#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UnityUse.InputScript
{
    /// <summary>
    /// 流式动作归纳器：逐帧 Feed(UisSample)，实时产出动作行（面板 Live feed 直接消费），
    /// Finalize 收尾（flush 挂起状态）并拼出完整 .usl 文本（元信息头 + 动作序列）。
    ///
    /// 归纳规则（UISInputScript.md §17）：
    /// - click：LMB down/up 位移 < ClickMaxDriftPx；目标取 down 时刻 HoverPath
    /// - drag：位移超阈值；两端各自取 HoverPath（无则坐标），over = 帧差
    /// - tap/hold：按键时长分档；被其他动作打断的按住键以 key down…key up 对呈现（组合键）
    /// - type：焦点在输入框时的可打印按键累积（Shift 判大写、Backspace 删尾）；
    ///   焦点离开/他动作介入/结束时 flush
    /// - scroll：连续滚轮帧合并为 ±N（120/刻度），目标取首帧 HoverPath
    /// - wait：动作间隙 ≥ WaitThresholdMs 才记（暂停间隔不记——拼接语义）
    /// - move（可选）：指针在新目标停留 ≥ MoveSettleMs
    /// 已知限制：Ctrl+V 粘贴不产生按键事件，type 漏粘贴文本（设置区将来项）。
    /// </summary>
    public sealed class UisRecorderCompiler
    {
        private readonly UisGeneralizationSettings _s;
        private readonly UisRecorderContext _ctx;
        private readonly List<string> _actions = new();

        private UisSample? _prev;
        private double _lastActionMs;
        private int _lastActionFrame = -1;   // -1 = 尚无动作（首动作前不插 wait）

        // LMB 按下挂起（click/drag 在 up 时判定）
        private UisSample? _lmbDown;

        // 按键挂起：key -> (downMs, flushedAsDown)
        private readonly Dictionary<string, (double downMs, int downFrame, bool flushed, bool wasTypeKey)> _keys = new();

        // type 累积
        private string? _typeField;
        private readonly StringBuilder _typeText = new();

        // scroll 累积
        private float _scrollAccum;
        private string? _scrollTarget;
        private bool _scrolling;

        // move（可选）
        private string? _moveTarget;
        private double _moveSettleSince = -1;
        private UnityEngine.Vector2 _movePos;

        public UisRecorderCompiler(UisGeneralizationSettings settings, UisRecorderContext context)
        {
            _s = settings;
            _ctx = context;
        }

        /// <summary>已产出的动作行（Live feed 消费；含 wait）。</summary>
        public IReadOnlyList<string> Actions => _actions;

        /// <summary>逐帧喂入采样，返回本帧新产出的动作行（通常 0 或 1 条）。</summary>
        public List<string> Feed(UisSample sample)
        {
            var emitted = new List<string>();
            _prev ??= sample;

            // ── scroll 归纳（先于按键/点击：滚轮期间通常无其他动作） ──
            if (MathfAbs(sample.ScrollY) > 0.01f)
            {
                if (!_scrolling)
                {
                    FlushPending(emitted, sample);
                    _scrolling = true;
                    _scrollAccum = 0;
                    _scrollTarget = sample.HoverPath;
                }
                _scrollAccum += sample.ScrollY;
            }
            else if (_scrolling)
            {
                EmitScroll(emitted, sample);
            }

            // ── type：焦点变化时 flush/开新缓冲 ──
            if (sample.FocusedField != _typeField && _typeText.Length > 0)
                FlushType(emitted, sample);
            _typeField = sample.FocusedField;

            // ── 按键变迁 ──
            HandleKeyTransitions(emitted, sample);

            // ── LMB 变迁：click/drag 在 up 判定 ──
            if (!_prev.Lmb && sample.Lmb)
            {
                _lmbDown = sample;
            }
            else if (_prev.Lmb && !sample.Lmb && _lmbDown != null)
            {
                var drift = UnityEngine.Vector2.Distance(_lmbDown.MousePos, sample.MousePos);
                if (drift < _s.ClickMaxDriftPx)
                    Emit(emitted, sample,
                        $"click {UisPathFormat.Target(_lmbDown.HoverPath, _lmbDown.MousePos)}");
                else
                    Emit(emitted, sample,
                        $"drag {UisPathFormat.Target(_lmbDown.HoverPath, _lmbDown.MousePos)} -> " +
                        $"{UisPathFormat.Target(sample.HoverPath, sample.MousePos)} " +
                        $"over {System.Math.Max(1, sample.Frame - _lmbDown.Frame)}f");
                _lmbDown = null;
            }

            // ── move（可选；无按键无按钮时指针在新目标上停留） ──
            if (_s.RecordMouseMoves && !sample.Lmb && !sample.Rmb && !sample.Mmb
                && sample.PressedKeys.Length == 0 && sample.HoverPath != null)
            {
                if (sample.HoverPath != _moveTarget)
                {
                    _moveTarget = sample.HoverPath;
                    _moveSettleSince = sample.TimeMs;
                    _movePos = sample.MousePos;
                }
                else if (_moveSettleSince >= 0 && sample.TimeMs - _moveSettleSince >= _s.MoveSettleMs)
                {
                    Emit(emitted, sample, $"move {UisPathFormat.Target(_moveTarget, _movePos)}");
                    _moveSettleSince = -1;
                }
            }
            else
            {
                _moveTarget = sample.HoverPath == null ? null : _moveTarget;   // 保持目标，打断计时
                _moveSettleSince = -1;
            }

            _prev = sample;
            _ctx.Frames = sample.Frame + 1;
            _ctx.NetDurationMs = sample.TimeMs;
            return emitted;
        }

        /// <summary>收尾：flush 全部挂起状态，拼出完整脚本文本。</summary>
        public string Finalize(string? trailingNote = null)
        {
            var tail = new List<string>();
            var dummy = _prev ?? new UisSample();
            if (_scrolling) EmitScroll(tail, dummy);
            if (_typeText.Length > 0) FlushType(tail, dummy);
            foreach (var kv in _keys)
                if (!kv.Value.flushed)
                    tail.Add($"key down {KeyDisplay(kv.Key)}");   // 录制止于按住：留给回放端 ReleaseAllHeld 收

            var sb = new StringBuilder();
            foreach (var line in _ctx.HeaderLines()) sb.AppendLine(line);
            foreach (var a in _actions) sb.AppendLine(a);
            foreach (var a in tail) sb.AppendLine(a);
            if (!string.IsNullOrEmpty(trailingNote))
                sb.AppendLine($"// {trailingNote}");
            return sb.ToString();
        }

        /// <summary>
        /// 非侵入式部分转储：只读已归纳动作（含头部），不 flush 挂起状态——可安全周期调用。
        /// 域重载恢复用（Finalize 会清 _typeText/_scrollAccum 等挂起状态，不能用于周期落盘）。
        /// </summary>
        public string DumpPartial()
        {
            var sb = new StringBuilder();
            foreach (var line in _ctx.HeaderLines()) sb.AppendLine(line);
            foreach (var a in _actions) sb.AppendLine(a);
            return sb.ToString();
        }

        // ── 内部 ──

        private static float MathfAbs(float v) => v < 0 ? -v : v;

        /// <summary>动作发射口：wait 插入（间隙 ≥ 阈值）+ 组合键挂起 flush。</summary>
        private void Emit(List<string> emitted, UisSample sample, string action)
        {
            FlushPending(emitted, sample);

            var gapMs = sample.TimeMs - _lastActionMs;
            var gapFrames = sample.Frame - _lastActionFrame;
            if (_lastActionFrame >= 0 && (gapMs >= _s.WaitThresholdMs || gapFrames >= 1 && _s.WaitUnitFrames && gapMs >= _s.WaitThresholdMs))
            {
                var wait = _s.WaitUnitFrames
                    ? $"wait {System.Math.Max(1, gapFrames - 1)}f"
                    : $"wait {(int)gapMs}ms";
                _actions.Add(wait);
                emitted.Add(wait);
            }

            _actions.Add(action);
            emitted.Add(action);
            _lastActionMs = sample.TimeMs;
            _lastActionFrame = sample.Frame;
        }

        /// <summary>组合键：即将发射其他动作时，按住中的键先补 key down（up 在其抬起时配对）。</summary>
        private void FlushPending(List<string> emitted, UisSample sample)
        {
            foreach (var key in _keys.Keys.ToList())
            {
                // type 键在输入中是内容不是和弦——焦点 flush 等动作发射时不冲刷它们
                if (_typeField != null && IsTypeKey(key, out _)) continue;
                var (downMs, downFrame, flushed, _) = _keys[key];
                if (!flushed)
                {
                    var line = $"key down {KeyDisplay(key)}";
                    _actions.Add(line);
                    emitted.Add(line);
                    _keys[key] = (downMs, downFrame, true, false);
                }
            }
        }

        private void HandleKeyTransitions(List<string> emitted, UisSample sample)
        {
            var prevSet = new HashSet<string>(_prev!.PressedKeys);
            var curSet = new HashSet<string>(sample.PressedKeys);

            // 抬起：tap / hold / key up（组合键配对）
            foreach (var k in prevSet)
            {
                if (curSet.Contains(k)) continue;
                if (_keys.TryGetValue(k, out var st))
                {
                    _keys.Remove(k);
                    if (st.flushed)
                    {
                        Emit(emitted, sample, $"key up {KeyDisplay(k)}");
                    }
                    else if (st.wasTypeKey)
                    {
                        // type 键不单独成行；Enter 提交（flush + tap）、Escape 仅 flush
                        if (k == "Enter")
                        {
                            FlushType(emitted, sample);
                            Emit(emitted, sample, "tap Enter");
                        }
                        else if (k == "Escape")
                        {
                            FlushType(emitted, sample);
                        }
                    }
                    else if (k == "LeftShift" || k == "RightShift")
                    {
                        // Shift 纯按放（未与其他动作成弦）是打字副产物——静默丢弃
                    }
                    else
                    {
                        var heldMs = sample.TimeMs - st.downMs;
                        var heldFrames = System.Math.Max(1, sample.Frame - st.downFrame);
                        Emit(emitted, sample, heldMs >= _s.TapHoldThresholdMs
                            ? $"hold {KeyDisplay(k)} {heldFrames}f"
                            : $"tap {KeyDisplay(k)}");
                    }
                }
            }

            // 按下：type 键入缓冲；其余挂起（tap/hold 在抬起时才可判定）
            foreach (var k in curSet)
            {
                if (prevSet.Contains(k) || _keys.ContainsKey(k)) continue;
                char? ch = null;
                var inType = _typeField != null && IsTypeKey(k, out ch);
                _keys[k] = (sample.TimeMs, sample.Frame, false, inType);
                if (inType)
                {
                    var shift = curSet.Contains("LeftShift") || curSet.Contains("RightShift");
                    if (k == "Backspace") { if (_typeText.Length > 0) _typeText.Length--; }
                    else if (ch.HasValue) _typeText.Append(shift ? char.ToUpperInvariant(ch.Value) : ch.Value);
                }
            }
        }

        private void FlushType(List<string> emitted, UisSample sample)
        {
            if (_typeText.Length == 0) { _typeField = sample.FocusedField; return; }
            Emit(emitted, sample, $"type {UisPathFormat.Target(_typeField, sample.MousePos)} \"{_typeText}\"");
            _typeText.Clear();
        }

        private void EmitScroll(List<string> emitted, UisSample sample)
        {
            _scrolling = false;
            var notches = (int)System.Math.Round(_scrollAccum / 120.0);
            if (notches != 0)
            {
                var target = _scrollTarget != null ? UisPathFormat.Path(_scrollTarget) + " " : "";
                Emit(emitted, sample, $"scroll {target}{(notches > 0 ? "+" : "")}{notches}");
            }
            _scrollAccum = 0;
            _scrollTarget = null;
        }

        /// <summary>
        /// type 可消费的键（Key 枚举 ToString 形态）：单字母 A-Z / Digit0-9 / Space（可打印）、
        /// Backspace（删尾）/ Enter（提交）/ Escape（仅 flush）。
        /// </summary>
        private static bool IsTypeKey(string key, out char? ch)
        {
            ch = null;
            if (key == "Backspace" || key == "Enter" || key == "Escape") return true;
            if (key == "Space") { ch = ' '; return true; }
            if (key.Length == 1)
            {
                var c = key[0];
                if (c >= 'A' && c <= 'Z') { ch = char.ToLowerInvariant(c); return true; }
            }
            if (key.Length == 6 && key.StartsWith("Digit") && key[5] >= '0' && key[5] <= '9')
            {
                ch = key[5];
                return true;
            }
            return false;
        }

        /// <summary>UIS 动词键名（KeyCode 风格）；Key 枚举名大多直接可用（KeyMapper 有别名与 TryParse 兜底）。</summary>
        private static string KeyDisplay(string key) => key switch
        {
            "LeftCtrl" => "LeftControl",
            "RightCtrl" => "RightControl",
            _ => key,
        };
    }
}
