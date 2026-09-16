#nullable enable
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace UnityUse.InputScript.Injection
{
    /// <summary>
    /// 输入轮询探针（狗食用，挂到任意物体）：每帧把虚拟设备的关键状态打上屏。
    /// 验证 injected 后端是否被 Update 里轮询 Input 的游戏逻辑看见（P2 验收项）。
    /// GetObject 可读 text 字段断言。
    /// </summary>
    public sealed class InputProbe : MonoBehaviour
    {
        public Text? label;
        public int wFrames;
        public int spaceTaps;
        public int enterTaps;
        public int clicks;
        private bool _lastSpace;
        private bool _lastEnter;
        private bool _lastClick;

        private void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;

            if (kb != null)
            {
                if (kb.wKey.isPressed) wFrames++;
                if (kb.spaceKey.isPressed && !_lastSpace) spaceTaps++;
                _lastSpace = kb.spaceKey.isPressed;
                if (kb.enterKey.isPressed && !_lastEnter) enterTaps++;
                _lastEnter = kb.enterKey.isPressed;
            }
            if (mouse != null)
            {
                if (mouse.leftButton.isPressed && !_lastClick) clicks++;
                _lastClick = mouse.leftButton.isPressed;
            }

            if (label != null)
                label.text = $"W:{wFrames} Space:{spaceTaps} Enter:{enterTaps} Click:{clicks}";
        }
    }
}
