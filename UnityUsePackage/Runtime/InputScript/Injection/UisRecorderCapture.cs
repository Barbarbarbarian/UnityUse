#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace UnityUse.InputScript.Injection
{
    /// <summary>
    /// 录制捕获组件（Injection 程序集，Input System）：每帧 Update 轮询设备全量状态，
    /// 构造 UisSample 交给 Runtime 的 UisRecorder（播放态由 recorder 生命周期保证）。
    /// 目标解析（指针射线 → 场景路径）与焦点检测在采样当帧完成——不会"事后场景变了路径解析错"。
    /// 轮询式而非 onEvent 钩子：主线程天然安全、帧数原生可得（与回放的帧语义同构），
    /// 代价是同帧内的超快按压可能被合并（可接受——同帧 down+up 本就是应避免的变异输入）。
    /// </summary>
    public sealed class UisRecorderCapture : MonoBehaviour
    {
        private static readonly List<RaycastResult> Hits = new();

        private void Update()
        {
            var recorder = UisRecorder.Instance;
            if (recorder.State != "recording") return;

            var sample = BuildSample(recorder.Context.Frames);
            if (sample != null) recorder.Accept(sample);
        }

        /// <summary>构造当前帧采样（设备缺失返回 null）。独立于状态机——回环测试直调。</summary>
        public UisSample? BuildSample(int frame)
        {
            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (mouse == null || keyboard == null) return null;

            var recorder = UisRecorder.Instance;
            var keys = new List<string>();
            foreach (var key in keyboard.allKeys)
                if (key != null && key.isPressed) keys.Add(key.keyCode.ToString());

            if (recorder.ShouldFilterSample(keys.ToArray())) return null;   // 热键组合不进录制

            var es = EventSystem.current;

            return new UisSample
            {
                Frame = frame,
                MousePos = mouse.position.value,
                Lmb = mouse.leftButton.isPressed,
                Rmb = mouse.rightButton.isPressed,
                Mmb = mouse.middleButton.isPressed,
                ScrollY = mouse.scroll.ReadValue().y,
                PressedKeys = keys.ToArray(),
                FocusedField = ResolveFocusedField(es),
                HoverPath = RaycastTopPath(es, mouse.position.value),
            };
        }

        private static string? ResolveFocusedField(EventSystem? es)
        {
            var selected = es != null ? es.currentSelectedGameObject : null;
            if (selected == null) return null;
            foreach (var comp in selected.GetComponents<Component>())
            {
                if (comp == null) continue;
                var n = comp.GetType().Name;
                if (n == "TMP_InputField" || n == "InputField")
                    return BuildPath(selected);
            }
            return null;
        }

        private static string? RaycastTopPath(EventSystem? es, Vector2 pos)
        {
            if (es == null) return null;
            var ped = new PointerEventData(es) { position = pos };
            Hits.Clear();
            es.RaycastAll(ped, Hits);
            return Hits.Count > 0 ? BuildPath(Hits[0].gameObject) : null;
        }

        /// <summary>场景路径（DDOL 对象加 scene: 限定——SceneAddress.Qualify 同款约定）。</summary>
        private static string BuildPath(GameObject go)
        {
            var path = go.name;
            var t = go.transform.parent;
            while (t != null)
            {
                path = t.name + "/" + path;
                t = t.parent;
            }
            return go.scene.name == "DontDestroyOnLoad"
                ? "scene:DontDestroyOnLoad/" + path
                : path;
        }
    }
}
