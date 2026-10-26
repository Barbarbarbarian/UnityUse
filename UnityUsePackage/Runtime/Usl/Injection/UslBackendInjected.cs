#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityUse.Usl;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using Key = UnityEngine.InputSystem.Key;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace UnityUse.Usl.Injection
{
    /// <summary>
    /// injected 后端（UISUsl.md §6）：Input System 虚拟设备 + 每帧完整状态写入。
    ///
    /// - 播放态：虚拟 Mouse/Keyboard 为 **Play 会话级共享设备**（UslSessionDevices）——
    ///   InputSystemUIInputModule 的合并指针在设备移除后绑定悬空（跨脚本
    ///   module_not_tracking 的根因），共享设备绑定一次、永不悬空；真实设备抑制引用
    ///   计数化（被拒提交的第二个后端不影响运行中脚本）。退出 Play 由宿主对象销毁
    /// - 编辑态：虚拟设备随脚本运行创建、终态销毁（历史语义，模块本就不跑 update）
    /// - 指针用**绝对 StateEvent**（MouseState：position + 全部按住的按钮）——轮询代码
    ///   （Mouse.current.position）与 InputSystemUIInputModule 一致可见
    /// - 键盘写全量 KeyboardState（组合键正确：Control 按住期间 tap C = {LeftCtrl, C}）
    /// - 射线验证与 dispatch 同一套（UslPointerValidator）；uGUI 事件由输入模块自行派发，
    ///   覆盖 Update 里轮询 Input 的游戏逻辑（dispatch 后端覆盖不了的部分）
    /// - 与真实物理设备并存（不同 device）；测试会话期间建议独占（文档声明）
    /// </summary>
    public sealed class UslBackendInjected : IUslBackend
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
        /// <summary>构造时捕获的设备归属模式（播放态共享 / 编辑态每脚本私有）——
        /// 释放时不能重读 Application.isPlaying：Play 退出后的 abort Tick 里它已翻转。</summary>
        private readonly bool _sessionDevices;

        public int EventsDispatched { get; private set; }

        public UslBackendInjected()
        {
            if (Application.isPlaying)
            {
                _sessionDevices = true;
                (_mouse, _keyboard) = UslSessionDevices.Acquire();
            }
            else
            {
                _mouse = InputSystem.AddDevice<Mouse>();
                _keyboard = InputSystem.AddDevice<Keyboard>();
                SuppressRealDevices();
            }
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

        public UslResult MoveTo(UslTarget target)
        {
            if (!UslTargetResolver.TryResolve(target, out var pos, out _, out var error, out var context))
                return UslResult.Fail(context != null ? $"{error} ({context})" : error ?? "resolve failed");

            _pos = pos;
            WriteMouse();
            EventsDispatched++;
            return UslResult.Ok();
        }

        public UslResult PointerDown(UslTarget target, int button)
        {
            var (ok, _, pos, warning, raycastTop, failMsg) = Validate(target);
            if (!ok) return UslResult.Fail(failMsg!);

            // 就位帧已过：此刻模块应已跟踪我们的指针（记录绑定 + 位置跟随）——
            // 否则按下会派发到空气，脚本却照报成功（静默空打）。显式失败并给操作指引
            var engagement = VerifyModuleEngagement(requireHover: false);
            if (engagement != null) return engagement.Value;

            _pos = pos;
            _heldButtons |= ButtonMaskOf(button);
            WriteMouse();
            EventsDispatched++;
            return UslResult.Ok(warning, raycastTop);
        }

        public UslResult PointerUp(UslTarget target, int button)
        {
            var (ok, _, pos, warning, raycastTop, failMsg) = Validate(target);
            if (!ok) return UslResult.Fail(failMsg!);

            _pos = pos;
            _heldButtons &= ~ButtonMaskOf(button);
            WriteMouse();
            EventsDispatched++;
            return UslResult.Ok(warning, raycastTop);
        }

        public UslResult DragBegin(UslTarget target, int button)
        {
            // 拖拽语义 = 按下 + 移动（输入模块自行判定 beginDrag），up 由 DragEnd 收尾
            return PointerDown(target, button);
        }

        public UslResult DragMoveTo(double screenX, double screenY)
        {
            _pos = new Vector2((float)screenX, (float)screenY);
            WriteMouse();
            EventsDispatched++;
            return UslResult.Ok();
        }

        public UslResult DragEnd()
        {
            _heldButtons = 0;
            WriteMouse();
            EventsDispatched++;
            return UslResult.Ok();
        }

        public UslResult KeyDown(string keyName)
        {
            var key = KeyMapper.Map(keyName);
            if (key == null)
                return UslResult.Fail(KeyMapper.ErrorFor(keyName));
            _heldKeys.Add(key.Value);
            WriteKeyboard();
            EventsDispatched++;
            return UslResult.Ok();
        }

        public UslResult KeyUp(string keyName)
        {
            var key = KeyMapper.Map(keyName);
            if (key == null)
                return UslResult.Fail(KeyMapper.ErrorFor(keyName));
            _heldKeys.Remove(key.Value);
            WriteKeyboard();
            EventsDispatched++;
            return UslResult.Ok();
        }

        public string? MapTypeChar(char ch, out bool needShift)
        {
            var key = KeyMapper.MapChar(ch, out needShift);
            return key != null ? key.Value.ToString() : null;
        }

        public UslResult TypeChar(char ch)
        {
            if (_keyboard == null || !_keyboard.added)
                return UslResult.Fail("injected keyboard device is not available");
            // TextEvent 入队、下次输入更新派发——与真实打字一致（键状态 + 字符事件成对）。
            // shift 组合已由键状态表达，这里给的是最终字符（大小写/上档形态原样）
            InputSystem.QueueTextEvent(_keyboard, ch);
            EventsDispatched++;
            DeliverCharToFocusedField(ch);
            return UslResult.Ok();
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
                    Debug.LogWarning($"[USL] deliver typed char to {t.Name} failed: {ex.InnerException?.Message ?? ex.Message}");
                }
                return;
            }
        }

        public UslResult Scroll(UslTarget? target, int notches)
        {
            // 目标形态仅用于验证/对齐指针位置；设备级滚动对全部消费者（轮询 scroll、IS UI 模块）可见
            if (target != null)
            {
                if (!UslTargetResolver.TryResolve(target, out var pos, out _, out var error, out var context))
                    return UslResult.Fail(context != null ? $"{error} ({context})" : error ?? "resolve failed");

                // 就位帧已过：滚轮分发走模块 hover 链（GetEventHandler(pointerEnter)）——
                // hover 为空则一次性滚轮必派发到空气。显式失败并给操作指引
                var engagement = VerifyModuleEngagement(requireHover: true);
                if (engagement != null) return engagement.Value;

                _pos = pos;
                WriteMouse();   // 指针先行就位（位置是绝对状态，直写可靠——click 已证）
            }

            // 120/刻度 = Windows raw input 惯例。滚轮必须走事件入队：scroll 是帧内归零的 delta
            // 控件，MouseState 直写会在输入更新读到前被清掉（click 的位置/按键是绝对状态不受
            // 影响）——真实滚轮正是事件路径，InputSystemUIInputModule 的 wheel action 只认它
            InputSystem.QueueDeltaStateEvent(_mouse.scroll, new Vector2(0, 120f * notches));
            EventsDispatched++;
            return UslResult.Ok();
        }

        /// <summary>
        /// 退出清理不变量：任何终态都调用（调度器保证）。播放态共享设备只清持有状态
        /// （最后一个持有者执行——被拒提交路径不得清掉运行中脚本的按住状态）、恢复真实
        /// 设备，设备本体保留到 Play 会话结束；编辑态维持"清状态 + 销毁设备"的历史语义。
        /// </summary>
        public void ReleaseAllHeld()
        {
            if (_released) return;
            _released = true;

            try
            {
                if (_sessionDevices)
                {
                    if (UslSessionDevices.Release())
                    {
                        _heldButtons = 0;
                        WriteMouse();
                        _heldKeys.Clear();
                        WriteKeyboard();
                    }
                    return;
                }
                _heldButtons = 0;
                WriteMouse();
                _heldKeys.Clear();
                WriteKeyboard();
            }
            finally
            {
                if (!_sessionDevices)
                {
                    if (_mouse != null && _mouse.added) InputSystem.RemoveDevice(_mouse);
                    if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
                    foreach (var device in _suppressedRealDevices)
                        if (device.added) InputSystem.EnableDevice(device);
                    _suppressedRealDevices.Clear();
                }
            }
        }

        // ── 内部 ──

        // ── 模块落点检测（显式报错家族，2026-10）──
        // 调度器层 completed ≠ 游戏层落地：合并指针暖机/中途场景加载/设备重绑定都会让合成输入
        // 空打且不报错。健康不变量（就位帧之后，实测建立）：模块指针表存在绑定本虚拟鼠标的
        // 记录、其 position 跟随 _pos、（悬停类分发时）pointerEnter 非空。任一不满足 → 显式失败。
        // 反射结构按名读取（1.14 实证）：InlinedArray 公共字段 length/firstValue/additionalValues；
        // PointerModel.eventData 公共字段；ExtendedPointerEventData.device/position/pointerEnter 公共属性。
        private static bool _moduleReflectionResolved;
        private static System.Reflection.FieldInfo? _pointerStatesField;
        private static System.Reflection.FieldInfo? _statesFirstValueField;
        private static System.Reflection.FieldInfo? _statesAdditionalField;
        private static System.Reflection.FieldInfo? _statesLengthField;
        private static System.Reflection.FieldInfo? _entryEventDataField;
        private static System.Reflection.PropertyInfo? _edDeviceProp;
        private static System.Reflection.PropertyInfo? _edPositionProp;
        private static System.Reflection.PropertyInfo? _edEnterProp;

        private static void ResolveModuleReflection()
        {
            if (_moduleReflectionResolved) return;
            _moduleReflectionResolved = true;
            const System.Reflection.BindingFlags PubInst = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;

            _pointerStatesField = typeof(InputSystemUIInputModule)
                .GetField("m_PointerStates", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var statesType = _pointerStatesField?.FieldType;
            _statesLengthField = statesType?.GetField("length", PubInst);
            _statesFirstValueField = statesType?.GetField("firstValue", PubInst);
            _statesAdditionalField = statesType?.GetField("additionalValues", PubInst);
            _entryEventDataField = _statesFirstValueField?.FieldType.GetField("eventData", PubInst);
            var edType = _entryEventDataField?.FieldType;
            _edDeviceProp = edType?.GetProperty("device", PubInst);
            _edPositionProp = edType?.GetProperty("position", PubInst);
            _edEnterProp = edType?.GetProperty("pointerEnter", PubInst);
        }

        /// <summary>
        /// 检查 InputSystemUIInputModule 是否在跟踪本虚拟鼠标。返回 null = 健康；
        /// 返回 Fail = 合成输入不会到达 UI（带 module_not_tracking 码与操作指引）。
        /// 仅播放态检测（编辑态模块不跑 update，指针表恒空）；结构不匹配时静默退位——
        /// 诊断本身绝不成为故障源。
        /// </summary>
        private UslResult? VerifyModuleEngagement(bool requireHover)
        {
            if (!Application.isPlaying) return null;
            ResolveModuleReflection();
            if (_pointerStatesField == null || _entryEventDataField == null) return null;

            if (EventSystem.current?.currentInputModule is not InputSystemUIInputModule module) return null;

            var states = _pointerStatesField.GetValue(module);
            if (states == null || _statesLengthField == null) return null;
            var length = _statesLengthField.GetValue(states) as int? ?? 0;

            for (var i = 0; i < length; i++)
            {
                object? entry;
                if (i == 0)
                {
                    entry = _statesFirstValueField?.GetValue(states);
                }
                else
                {
                    var additional = _statesAdditionalField?.GetValue(states) as Array;
                    if (additional == null || i - 1 >= additional.Length) continue;
                    entry = additional.GetValue(i - 1);
                }
                var ed = entry != null ? _entryEventDataField.GetValue(entry) : null;
                if (ed == null) continue;

                // 只看绑定本虚拟鼠标的指针记录（合并指针：脚本期间记录应跟随最后活跃设备=我们）
                if (!ReferenceEquals(_edDeviceProp?.GetValue(ed), _mouse)) continue;

                if (requireHover && _edEnterProp?.GetValue(ed) == null)
                    return UslResult.Fail(ModuleNotTrackingMessage(
                        $"the module's pointer hover (pointerEnter) is null — hover-based dispatch would go nowhere"));
                if (_edPositionProp?.GetValue(ed) is Vector2 modulePos &&
                    (modulePos - _pos).sqrMagnitude > PositionGracePx * PositionGracePx)
                    return UslResult.Fail(ModuleNotTrackingMessage(
                        $"the module's pointer position ({modulePos.x:F0},{modulePos.y:F0}) is not following the synthetic mouse ({_pos.x:F0},{_pos.y:F0})"));
                return null;   // 记录绑定 + 位置跟随（+ hover 如需）——健康
            }

            return UslResult.Fail(ModuleNotTrackingMessage(
                "no pointer record in the input module is bound to the synthetic mouse"));
        }

        private static string ModuleNotTrackingMessage(string detail) =>
            $"[module_not_tracking] {detail} — synthetic input will NOT reach the UI even though " +
            "the script would otherwise report success. Usually caused by a mid-play scene load, " +
            "input-module warm-up, or device rebind. Fix: exit and re-enter play mode, then resubmit " +
            "the script (one clean re-entry is enough).";

        /// <summary>
        /// 位置跟拍的容差窗口（px）：模块指针在大跳（scroll 位移内容/跨面板传送）后需要
        /// 一个处理节拍追上合成鼠标——实测残留可达 ~18px，零容差（旧 &gt;2px）把它当死绑定
        /// 误报。真异常（死绑定/场景切换冻结）的距离是屏幕尺度（数百 px），48px 窗口
        /// 稳稳区分两者。
        /// </summary>
        private const float PositionGracePx = 48f;

        private UslPointerValidator.Result Validate(UslTarget target)
        {
            var ped = new PointerEventData(EventSystem.current);
            // injected 无强制送达手段（uGUI 事件由模块按射线分发）——不可命中目标显式失败
            // 而非警告放行，警告放行等于必然静默空打（真实用户也点不到视口外/mask 外的目标）
            return UslPointerValidator.Prepare(target, ped, failOnUnhittable: true);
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

    /// <summary>
    /// Play 会话级共享虚拟设备（2026-10 跨脚本 module_not_tracking 修复）：
    /// InputSystemUIInputModule 的合并指针绑定"绑定时刻在场"的设备——每脚本新建+
    /// 终态移除会让绑定悬空（指针停在 (0,0)，第二个脚本起 module_not_tracking）。
    /// 共享设备绑定一次、永不悬空；名标设备跨域重载可回收（native 设备存活而托管
    /// 静态归零时按名找回）。真实设备抑制引用计数化：被拒提交的后端实例 release
    /// 不影响运行中脚本的抑制；持有清零仅由最后一个持有者执行。
    /// 生命周期：DDOL 宿主随 Play 退出销毁 → OnDestroy 拆设备 + 恢复真实设备；
    /// 域重载（含 Recompile And Continue Playing）由宿主 OnEnable 做抑制恢复。
    /// </summary>
    internal static class UslSessionDevices
    {
        private const string MouseName = "USL-Session-Mouse";
        private const string KeyboardName = "USL-Session-Keyboard";

        private static Mouse? _mouse;
        private static Keyboard? _keyboard;
        private static UslSessionDeviceHost? _host;
        private static int _refcount;

        public static (Mouse mouse, Keyboard keyboard) Acquire()
        {
            _mouse ??= FindOrCreate<Mouse>(MouseName);
            _keyboard ??= FindOrCreate<Keyboard>(KeyboardName);
            if (_host == null)
            {
                // 宿主跨域重载存活（DDOL），重载后静态归零——按类型找回旧宿主，不重复创建
                _host = UnityEngine.Object.FindObjectsOfType<UslSessionDeviceHost>(true).FirstOrDefault();
                if (_host == null)
                {
                    var go = new GameObject("UslSessionDevices");
                    UnityEngine.Object.DontDestroyOnLoad(go);   // 不用 HideAndDontSave：DontSave 跨重载残留干扰后续会话
                    _host = go.AddComponent<UslSessionDeviceHost>();
                }
            }
            if (_refcount++ == 0) SetRealDevicesEnabled(false);
            return (_mouse, _keyboard);
        }

        /// <summary>引用计数释放。返回 true = 本实例是最后一个持有者（只有它清设备状态）。</summary>
        public static bool Release()
        {
            if (_refcount == 0) return false;
            var last = --_refcount == 0;
            if (last) SetRealDevicesEnabled(true);
            return last;
        }

        /// <summary>宿主 OnEnable（创建时 + 域重载后）：恢复被已死后端遗留禁用的真实设备。</summary>
        public static void RecoverFromDomainReload() => SetRealDevicesEnabled(true);

        /// <summary>宿主 OnDestroy（Play 退出）：拆会话设备 + 恢复真实设备 + 静态归零。</summary>
        public static void Teardown()
        {
            foreach (var device in InputSystem.devices.ToArray())
                if (device.name == MouseName || device.name == KeyboardName)
                    InputSystem.RemoveDevice(device);
            _mouse = null;
            _keyboard = null;
            _host = null;
            _refcount = 0;
            SetRealDevicesEnabled(true);
        }

        /// <summary>按名找回会话设备（域重载后 native 存活）；找不到则清同名残留后新建。</summary>
        private static T FindOrCreate<T>(string name) where T : InputDevice
        {
            foreach (var device in InputSystem.devices)
                if (device.added && device.name == name && device is T typed)
                    return typed;
            foreach (var device in InputSystem.devices.ToArray())
                if (device.name == name)
                    InputSystem.RemoveDevice(device);   // 同名异形态残留——清场再建
            return (T)InputSystem.AddDevice(typeof(T).Name, name);
        }

        private static void SetRealDevicesEnabled(bool enabled)
        {
            foreach (var device in InputSystem.devices)
            {
                if (!device.added) continue;
                if (device.name == MouseName || device.name == KeyboardName) continue;
                if (device is not (Mouse or Keyboard)) continue;
                if (device.enabled == enabled) continue;
                if (enabled) InputSystem.EnableDevice(device);
                else InputSystem.DisableDevice(device);
            }
        }
    }

    /// <summary>
    /// 会话设备的 Play 生命周期锚：DDOL（场景切换存活、Play 退出销毁、域重载存活）。
    /// OnEnable 在域重载后重跑——做抑制恢复（重载杀死了后端实例，ReleaseAllHeld
    /// 不再会跑，真实设备停留在禁用）；OnDestroy 在 Play 退出拆设备。
    /// </summary>
    internal sealed class UslSessionDeviceHost : MonoBehaviour
    {
        private void OnEnable() => UslSessionDevices.RecoverFromDomainReload();
        private void OnDestroy() => UslSessionDevices.Teardown();
    }
}
