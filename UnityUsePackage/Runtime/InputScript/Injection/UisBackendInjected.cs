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
        private bool _released;

        public int EventsDispatched { get; private set; }

        public UisBackendInjected()
        {
            _mouse = InputSystem.AddDevice<Mouse>();
            _keyboard = InputSystem.AddDevice<Keyboard>();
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
            _heldButtons |= ButtonOf(button);
            WriteMouse();
            EventsDispatched++;
            return UisResult.Ok(warning, raycastTop);
        }

        public UisResult PointerUp(UisTarget target, int button)
        {
            var (ok, _, pos, warning, raycastTop, failMsg) = Validate(target);
            if (!ok) return UisResult.Fail(failMsg!);

            _pos = pos;
            _heldButtons &= ~ButtonOf(button);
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
            }
        }

        // ── 内部 ──

        private UisPointerValidator.Result Validate(UisTarget target)
        {
            var ped = new PointerEventData(EventSystem.current);
            return UisPointerValidator.Prepare(target, ped);
        }

        private static MouseButton ButtonOf(int button) => button switch
        {
            1 => MouseButton.Right,
            2 => MouseButton.Middle,
            _ => MouseButton.Left
        };

        private void WriteMouse()
        {
            if (_mouse == null || !_mouse.added) return;
            // MouseState.buttons 是 ushort 位掩码；MouseButton 枚举值即位布局（Left=1/Right=2/Middle=4）
            InputState.Change(_mouse, new MouseState
            {
                position = _pos,
                buttons = (ushort)_heldButtons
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

        public static Key? Map(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Differences.TryGetValue(name, out var mapped)) return mapped;

            // Alpha0-9 → Digit0-9；Keypad0-9 → Numpad0-9
            if (name.StartsWith("Alpha", StringComparison.Ordinal) && name.Length == 6 && char.IsDigit(name[5]))
                return Key.Digit0 + (name[5] - '0');
            if (name.StartsWith("Keypad", StringComparison.Ordinal) && name.Length == 7 && char.IsDigit(name[6]))
                return Key.Numpad0 + (name[6] - '0');

            // 单字符：字母/数字直接映射
            if (name.Length == 1)
            {
                var c = char.ToLowerInvariant(name[0]);
                if (c >= 'a' && c <= 'z') return Key.A + (c - 'a');
                if (c >= '0' && c <= '9') return Key.Digit0 + (c - '0');
                if (c == ' ') return Key.Space;
            }

            if (Enum.TryParse<Key>(name, ignoreCase: true, out var key))
                return key;
            return null;
        }

        /// <summary>type 动词的字符映射：返回 (key, needShift)。不可映射字符返回 null。</summary>
        public static Key? MapChar(char c, out bool needShift)
        {
            needShift = false;
            if (c >= 'a' && c <= 'z') return Key.A + (c - 'a');
            if (c >= 'A' && c <= 'Z') { needShift = true; return Key.A + (char.ToLowerInvariant(c) - 'a'); }
            if (c >= '0' && c <= '9') return Key.Digit0 + (c - '0');
            return c switch
            {
                ' ' => Key.Space,
                '.' => Key.Period,
                ',' => Key.Comma,
                '-' or '_' => Key.Minus,
                '+' or '=' => Key.Equals,
                '/' => Key.Slash,
                ';' or ':' => Key.Semicolon,
                '\'' or '"' => Key.Quote,
                '[' or '{' => Key.LeftBracket,
                ']' or '}' => Key.RightBracket,
                '\\' or '|' => Key.Backslash,
                '`' or '~' => Key.Backquote,
                '\t' => Key.Tab,
                '\n' => Key.Enter,
                _ => null
            };
        }

        public static string ErrorFor(string name) =>
            $"unknown key '{name}' (Unity KeyCode style expected, e.g. LeftControl/Return/Space/A). " +
            "Mapped name differs or key does not exist in Input System Key enum.";
    }
}
