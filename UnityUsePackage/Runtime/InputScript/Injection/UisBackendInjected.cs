#nullable enable
using System;
using System.Collections.Generic;
using UnityUse.InputScript;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Key = UnityEngine.InputSystem.Key;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace UnityUse.InputScript.Injection
{
    /// <summary>
    /// injected 后端（UISInputScript.md §6）：Input System 虚拟设备 + 每帧完整状态写入。
    ///
    /// - 虚拟 Mouse/Keyboard 随脚本运行创建、终态销毁（不接管真实设备状态）
    /// - 指针用**绝对 StateEvent**（MouseState：position + 全部按住的按钮）——轮询代码
    ///   （Mouse.current.position）与 InputSystemUIInputModule 一致可见
    /// - 键盘写全量 KeyboardState（组合键正确：Control 按住期间 tap C = {LeftCtrl, C}）
    /// - 射线验证与 dispatch 同一套（UisPointerValidator）；uGUI 事件由输入模块自行派发，
    ///   覆盖 Update 里轮询 Input 的游戏逻辑（dispatch 后端覆盖不了的部分）
    /// - 与真实物理设备并存（不同 device）；测试会话期间建议独占（文档声明）
    /// </summary>
    public sealed class UisBackendInjected : IUisBackend
    {
        public string Name => "injected";
        public bool SupportsKeyboard => true;

        private Mouse _mouse = null!;
        private Keyboard _keyboard = null!;
        private Vector2 _pos;
        private MouseButton _heldButtons;
        private readonly HashSet<Key> _heldKeys = new();
        private readonly List<InputDevice> _suppressedRealDevices = new();
        private bool _released;

        public int EventsDispatched { get; private set; }

        public UisBackendInjected()
        {
            _mouse = InputSystem.AddDevice<Mouse>();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            SuppressRealDevices();
        }

        /// <summary>
        /// 回放期间接管输入语境：InputSystemUIInputModule 把真/虚拟鼠标合并为单一指针——
        /// 真实设备任何事件（鼠标一动）都会偷走共享指针的位置与 hover，合成输入的中途会被
        /// 干扰。禁用真实鼠标/键盘（仅游戏侧输入，编辑器 UI 不受影响）；ReleaseAllHeld
        /// （任何终态必经的清理不变量）恢复，域重载亦天然复位。
        /// </summary>
        private void SuppressRealDevices()
        {
            foreach (var device in InputSystem.devices)
            {
                if (!device.added || ReferenceEquals(device, _mouse) || ReferenceEquals(device, _keyboard)) continue;
                if (device is Mouse or Keyboard)
                {
                    InputSystem.DisableDevice(device);
                    _suppressedRealDevices.Add(device);
                }
            }
        }

        public UisResult MoveTo(UisTarget target)
        {
            if (!UisTargetResolver.TryResolve(target, out var pos, out _, out var error, out var context))
                return UisResult.Fail(context != null ? $"{error} ({context})" : error ?? "resolve failed");

            _pos = pos;
            WriteMouse();
            EventsDispatched++;
            return UisResult.Ok();
        }

        public UisResult PointerDown(UisTarget target, int button)
        {
            var (ok, _, pos, warning, raycastTop, failMsg) = Validate(target);
            if (!ok) return UisResult.Fail(failMsg!);

            _pos = pos;
            _heldButtons |= ButtonMaskOf(button);
            WriteMouse();
            EventsDispatched++;
            return UisResult.Ok(warning, raycastTop);
        }

        public UisResult PointerUp(UisTarget target, int button)
        {
            var (ok, _, pos, warning, raycastTop, failMsg) = Validate(target);
            if (!ok) return UisResult.Fail(failMsg!);

            _pos = pos;
            _heldButtons &= ~ButtonMaskOf(button);
            WriteMouse();
            EventsDispatched++;
            return UisResult.Ok(warning, raycastTop);
        }

        public UisResult DragBegin(UisTarget target, int button)
        {
            // 拖拽语义 = 按下 + 移动（输入模块自行判定 beginDrag），up 由 DragEnd 收尾
            return PointerDown(target, button);
        }

        public UisResult DragMoveTo(double screenX, double screenY)
        {
            _pos = new Vector2((float)screenX, (float)screenY);
            WriteMouse();
            EventsDispatched++;
            return UisResult.Ok();
        }

        public UisResult DragEnd()
        {
            _heldButtons = 0;
            WriteMouse();
            EventsDispatched++;
            return UisResult.Ok();
        }

        public UisResult KeyDown(string keyName)
        {
            var key = KeyMapper.Map(keyName);
            if (key == null)
                return UisResult.Fail(KeyMapper.ErrorFor(keyName));
            _heldKeys.Add(key.Value);
            WriteKeyboard();
            EventsDispatched++;
            return UisResult.Ok();
        }

        public UisResult KeyUp(string keyName)
        {
            var key = KeyMapper.Map(keyName);
            if (key == null)
                return UisResult.Fail(KeyMapper.ErrorFor(keyName));
            _heldKeys.Remove(key.Value);
            WriteKeyboard();
            EventsDispatched++;
            return UisResult.Ok();
        }

        public string? MapTypeChar(char ch, out bool needShift)
        {
            var key = KeyMapper.MapChar(ch, out needShift);
            return key != null ? key.Value.ToString() : null;
        }

        public UisResult TypeChar(char ch)
        {
            if (_keyboard == null || !_keyboard.added)
                return UisResult.Fail("injected keyboard device is not available");
            // TextEvent 入队、下次输入更新派发——与真实打字一致（键状态 + 字符事件成对）。
            // shift 组合已由键状态表达，这里给的是最终字符（大小写/上档形态原样）
            InputSystem.QueueTextEvent(_keyboard, ch);
            EventsDispatched++;
            DeliverCharToFocusedField(ch);
            return UisResult.Ok();
        }

        /// <summary>
        /// 合成字符 → 焦点输入字段的 IMGUI 事件泵。真实键盘由 native 同时喂 Input System 与
        /// legacy Event 队列；合成事件只走 IS 管线，而 TMP_InputField/InputField 的文本输入
        /// 恰恰只消费 Event.PopEvent 队列（TMP 3.0.7 无 onTextInput 路径）——不补投则字段收
        /// 不到字。走两者共有的公开入口 ProcessEvent(Event)（无硬依赖，反射按名匹配）。
        /// </summary>
        private static void DeliverCharToFocusedField(char ch)
        {
            // EventSystem.current 只在 OnEnable 后有值——编辑态（无 ExecuteInEditMode）为 null，
            // 回退场景扫描（每字符一次仅发生在 current 为 null 的编辑态/测试域，播放态零开销）
            var es = EventSystem.current ?? UnityEngine.Object.FindObjectOfType<EventSystem>();
            var selected = es != null ? es.currentSelectedGameObject : null;
            if (selected == null) return;
            foreach (var comp in selected.GetComponents<Component>())
            {
                if (comp == null) continue;
                var t = comp.GetType();
                if (t.Name != "TMP_InputField" && t.Name != "InputField") continue;
                var process = t.GetMethod("ProcessEvent", new[] { typeof(Event) });
                if (process == null) continue;
                var e = new Event { type = EventType.KeyDown, character = ch };
                try { process.Invoke(comp, new object[] { e }); }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[UIS] deliver typed char to {t.Name} failed: {ex.InnerException?.Message ?? ex.Message}");
                }
                return;
            }
        }

        public UisResult Scroll(UisTarget? target, int notches)
        {
            // 目标形态仅用于验证/对齐指针位置；设备级滚动对全部消费者（轮询 scroll、IS UI 模块）可见
            if (target != null)
            {
                if (!UisTargetResolver.TryResolve(target, out var pos, out _, out var error, out var context))
                    return UisResult.Fail(context != null ? $"{error} ({context})" : error ?? "resolve failed");
                _pos = pos;
                WriteMouse();   // 指针先行就位（位置是绝对状态，直写可靠——click 已证）
            }

            // 120/刻度 = Windows raw input 惯例。滚轮必须走事件入队：scroll 是帧内归零的 delta
            // 控件，MouseState 直写会在输入更新读到前被清掉（click 的位置/按键是绝对状态不受
            // 影响）——真实滚轮正是事件路径，InputSystemUIInputModule 的 wheel action 只认它
            InputSystem.QueueDeltaStateEvent(_mouse.scroll, new Vector2(0, 120f * notches));
            EventsDispatched++;
            return UisResult.Ok();
        }

        /// <summary>退出清理不变量 + 设备销毁：任何终态都调用（调度器保证）。</summary>
        public void ReleaseAllHeld()
        {
            if (_released) return;
            _released = true;

            try
            {
                _heldButtons = 0;
                WriteMouse();
                _heldKeys.Clear();
                WriteKeyboard();
            }
            finally
            {
                if (_mouse != null && _mouse.added) InputSystem.RemoveDevice(_mouse);
                if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
                foreach (var device in _suppressedRealDevices)
                    if (device.added) InputSystem.EnableDevice(device);
                _suppressedRealDevices.Clear();
            }
        }

        // ── 内部 ──

        private UisPointerValidator.Result Validate(UisTarget target)
        {
            var ped = new PointerEventData(EventSystem.current);
            return UisPointerValidator.Prepare(target, ped);
        }

        /// <summary>
        /// 按钮序号（0=左/1=右/2=中）→ MouseState.buttons 位掩码。
        /// MouseButton 枚举是 0 基的序号而非位掩码（1.7.0 Mouse.cs:126，leftButton 的
        /// bit=(int)MouseButton.Left=0）——直接把枚举值当掩码会让左键变成"无按键"、
        /// 右/中各错一位（batchmode 无真实鼠标输入兜底，bug 因此在无头测试暴露）。
        /// </summary>
        private static MouseButton ButtonMaskOf(int button) => (MouseButton)(1 << button);

        private void WriteMouse(Vector2? scroll = null)
        {
            if (_mouse == null || !_mouse.added) return;
            // MouseState.buttons 是 ushort 位掩码；位序即 MouseButton 枚举序（bit0=左/bit1=右/bit2=中）
            // 位置/按钮走状态直写即可（action 系统按更新轮询状态，click 的按下射线一直可靠）；
            // 滚轮是唯一必须事件入队的控件（读后归零的 delta，直写会在被读到前清零）——见 Scroll()
            InputState.Change(_mouse, new MouseState
            {
                position = _pos,
                buttons = (ushort)_heldButtons,
                scroll = scroll ?? Vector2.zero
            });
        }

        private void WriteKeyboard()
        {
            if (_keyboard == null || !_keyboard.added) return;
            var keys = new Key[_heldKeys.Count];
            _heldKeys.CopyTo(keys);
            InputState.Change(_keyboard, new KeyboardState(keys));
        }
    }

    /// <summary>
    /// 键名映射：UIS 动词用 Unity KeyCode 风格名（LeftControl/Return/Alpha1），
    /// Input System 用 Key 枚举（LeftCtrl/Enter/Digit1）。先查差异表再 TryParse。
    /// type 的字符也走这里（单字符直接映射，大写由调度器用 Shift 组合表达）。
    /// </summary>
    public static class KeyMapper
    {
        private static readonly Dictionary<string, Key> Differences = new()
        {
            ["LeftControl"] = Key.LeftCtrl,
            ["RightControl"] = Key.RightCtrl,
            ["LeftCommand"] = Key.LeftCommand,
            ["RightCommand"] = Key.RightCommand,
            ["Return"] = Key.Enter,
            ["KeypadEnter"] = Key.NumpadEnter,
            ["BackQuote"] = Key.Backquote,
            ["LeftWindows"] = Key.LeftWindows,
            ["RightWindows"] = Key.RightWindows,
            // KeyCode 无此名但常见别名
            ["LeftCtrl"] = Key.LeftCtrl,
            ["Ctrl"] = Key.LeftCtrl,
            ["Control"] = Key.LeftCtrl,
            ["Shift"] = Key.LeftShift,
            ["Alt"] = Key.LeftAlt,
            ["Esc"] = Key.Escape,
        };

        /// <summary>
        /// 数字 n（0-9）→ 主键盘数字行的 Key。注意 Input System 枚举顺序为
        /// Digit1..Digit9 连续、Digit0 殿后（1.7.0 Keyboard.cs:449-494，紧邻 LeftShift），
        /// 不能按 "Digit0 + n" 连续算——那会把 1..9 全部映射到 Digit0 之后的键
        /// （Alpha1 实际落在 LeftShift 上）。
        /// </summary>
        private static Key DigitKeyOf(int digit) =>
            digit == 0 ? Key.Digit0 : Key.Digit1 + (digit - 1);

        public static Key? Map(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Differences.TryGetValue(name, out var mapped)) return mapped;

            // Alpha0-9 → 主键盘数字行；Keypad0-9 → Numpad0-9（Numpad0..9 连续，可直接偏移）
            if (name.StartsWith("Alpha", StringComparison.Ordinal) && name.Length == 6 && char.IsDigit(name[5]))
                return DigitKeyOf(name[5] - '0');
            if (name.StartsWith("Keypad", StringComparison.Ordinal) && name.Length == 7 && char.IsDigit(name[6]))
                return Key.Numpad0 + (name[6] - '0');

            // 单字符：字母/数字直接映射
            if (name.Length == 1)
            {
                var c = char.ToLowerInvariant(name[0]);
                if (c >= 'a' && c <= 'z') return Key.A + (c - 'a');
                if (c >= '0' && c <= '9') return DigitKeyOf(c - '0');
                if (c == ' ') return Key.Space;
            }

            if (Enum.TryParse<Key>(name, ignoreCase: true, out var key))
                return key;
            return null;
        }

        /// <summary>
        /// type 动词的字符映射（US 键盘布局）：返回 (key, needShift)。不可映射字符返回 null。
        /// 上档符号（_ + : " &lt; &gt; ? { } | ~ !@#$%^&amp;*()）= Shift + 下档键——needShift
        /// 必须置位，否则注入的键状态会打出下档字符（':' 变 ';'）。
        /// </summary>
        public static Key? MapChar(char c, out bool needShift)
        {
            needShift = false;
            if (c >= 'a' && c <= 'z') return Key.A + (c - 'a');
            if (c >= 'A' && c <= 'Z') { needShift = true; return Key.A + (char.ToLowerInvariant(c) - 'a'); }
            if (c >= '0' && c <= '9') return DigitKeyOf(c - '0');

            // out 参数不能被局部函数捕获（CS1628）——经局部变量回写
            var shift = false;
            Key WithShift(Key k) { shift = true; return k; }
            Key? key = c switch
            {
                ' ' => Key.Space,
                '.' => Key.Period,
                ',' => Key.Comma,
                '-' => Key.Minus,
                '_' => WithShift(Key.Minus),
                '=' => Key.Equals,
                '+' => WithShift(Key.Equals),
                '/' => Key.Slash,
                '?' => WithShift(Key.Slash),
                ';' => Key.Semicolon,
                ':' => WithShift(Key.Semicolon),
                '\'' => Key.Quote,
                '"' => WithShift(Key.Quote),
                '[' => Key.LeftBracket,
                '{' => WithShift(Key.LeftBracket),
                ']' => Key.RightBracket,
                '}' => WithShift(Key.RightBracket),
                '\\' => Key.Backslash,
                '|' => WithShift(Key.Backslash),
                '`' => Key.Backquote,
                '~' => WithShift(Key.Backquote),
                '<' => WithShift(Key.Comma),
                '>' => WithShift(Key.Period),
                '!' => WithShift(DigitKeyOf(1)),
                '@' => WithShift(DigitKeyOf(2)),
                '#' => WithShift(DigitKeyOf(3)),
                '$' => WithShift(DigitKeyOf(4)),
                '%' => WithShift(DigitKeyOf(5)),
                '^' => WithShift(DigitKeyOf(6)),
                '&' => WithShift(DigitKeyOf(7)),
                '*' => WithShift(DigitKeyOf(8)),
                '(' => WithShift(DigitKeyOf(9)),
                ')' => WithShift(DigitKeyOf(0)),
                '\t' => Key.Tab,
                '\n' or '\r' => Key.Enter,
                _ => null
            };
            needShift = shift;
            return key;
        }

        public static string ErrorFor(string name) =>
            $"unknown key '{name}' (Unity KeyCode style expected, e.g. LeftControl/Return/Space/A). " +
            "Mapped name differs or key does not exist in Input System Key enum.";
    }
}
