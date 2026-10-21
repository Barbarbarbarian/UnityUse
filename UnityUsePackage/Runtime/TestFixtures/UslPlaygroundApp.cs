#nullable enable
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace UnityUse.Runtime.TestFixtures
{
    /// <summary>
    /// 演练场交互接线（input_playground addon 的行为层）：
    /// OpenDialogBtn 打开对话框（并清空输入框）；ConfirmBtn 把输入框文本显示到背景面板
    /// 并关闭；CancelBtn 仅关闭。CounterLabel 统计按钮点击次数。
    ///
    /// 字段按名字在自身层级内解析（builder 先建层级、后挂本组件）；对话框由 builder
    /// 预置为 inactive。输入框为 TMP_InputField 或 InputField——text 经反射读写，
    /// 避免 TMP 硬依赖（headless 宿主无 TMP 也要能编译）。
    /// Awake 走 EnsureWired 惰性接线：编辑模式 AddComponent 不触发 Awake（无
    /// [ExecuteAlways]），单测显式调用 EnsureWired。
    /// </summary>
    public class UslPlaygroundApp : MonoBehaviour
    {
        private const string MessagePrefix = "Message: ";

        private GameObject? _dialog;
        private Text? _display;
        private Text? _counter;
        private Component? _field;          // TMP_InputField / InputField
        private PropertyInfo? _fieldText;
        private int _clicks;
        private bool _wired;

        private void Awake() => EnsureWired();

        public void EnsureWired()
        {
            if (_wired) return;
            _wired = true;

            var main = transform.Find("MainPanel");
            if (main == null) return;

            _dialog = main.Find("DialogPanel")?.gameObject;
            _display = main.Find("DisplayText")?.GetComponent<Text>();
            _counter = main.Find("CounterLabel")?.GetComponent<Text>();

            var fieldTf = _dialog != null ? _dialog.transform.Find("TmpField") : null;
            if (fieldTf != null)
            {
                foreach (var comp in fieldTf.GetComponents<Component>())
                {
                    if (comp != null && comp.GetType().Name.EndsWith("InputField"))
                    {
                        _field = comp;
                        _fieldText = comp.GetType().GetProperty("text");
                        break;
                    }
                }
            }

            Bind(main, "OpenDialogBtn", OnOpen);
            Bind(_dialog!.transform, "ConfirmBtn", OnConfirm);
            Bind(_dialog.transform, "CancelBtn", OnCancel);
        }

        private void Bind(Transform parent, string name, UnityAction action)
        {
            var btn = parent.Find(name)?.GetComponent<Button>();
            if (btn != null) btn.onClick.AddListener(action);
        }

        private void OnOpen()
        {
            _clicks++;
            SetFieldText("");
            if (_dialog != null) _dialog.SetActive(true);
            UpdateCounter();
        }

        private void OnConfirm()
        {
            _clicks++;
            if (_display != null)
                _display.text = MessagePrefix + (ReadFieldText() ?? "");
            if (_dialog != null) _dialog.SetActive(false);
            UpdateCounter();
        }

        private void OnCancel()
        {
            _clicks++;
            if (_dialog != null) _dialog.SetActive(false);
            UpdateCounter();
        }

        private void UpdateCounter()
        {
            if (_counter != null) _counter.text = "Clicks: " + _clicks;
        }

        private string? ReadFieldText() => _fieldText?.GetValue(_field) as string;

        private void SetFieldText(string value) => _fieldText?.SetValue(_field, value);
    }
}
