using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace UnityUse.Runtime
{
    /// <summary>
    /// TMP 感知的 UI 文本/控件工具（与 PropUtils / DebugUtils 同为 UCMD 隐式类型别名）。
    ///
    /// 设计约束（2026-10 与 PropUtils/DebugUtils 的差异）：
    /// - 零编译期 TMP 依赖：TMP 类型经 Type.GetType("TMPro.X, 程序集名") 字符串探测
    ///   （InputCommands 反射探测同款哲学）。候选程序集名含 "Unity.TextMeshPro"
    ///   （2022.3 的 com.unity.textmeshpro）与 "Unity.UGUI"（Unity 6 将 TMP 并入 ugui）。
    /// - 运行时常驻：无 #if 蒸发（DebugUtils 模式不可照搬——控件创建是功能路径，
    ///   player 上必须存在），也因此本类不得引用 UnityEditor。
    /// - "TMP 可用"的判定是 TmpRenderable（程序集在 且 TMP_Settings.defaultFontAsset
    ///   非空）：TMP 包在但 Essentials 未导入时 TMP 文本不渲染，比 legacy 更糟，
    ///   故路由一律以 TmpRenderable 为准。该判定纯 UCMD 脚本做不了（TMP_Settings
    ///   的类型解析在无 TMP 工程会失败），这正是本类存在的核心理由。
    /// - 替换/创建失败显式抛错（DebugUtils 修缮先例：不静默 return false）。
    /// - UCMD-only（internal by design）：仅供 UCMD 脚本经隐式别名/全限定名调用，用户程序集
    ///   不可 C# 直调（防意外依赖）；脚本可达性由 ScriptAliasVisibilityTests 锁定，改回 public
    ///   前先读 DesignDecisions.md 决策记录 2026-11-21。
    /// </summary>
    internal static class TmpUtils
    {
        // ── 反射缓存（UI 创建在主线程，无需加锁） ──

        private static bool _probed;
        private static Type _tmpTextType;          // TMPro.TextMeshProUGUI（具体类；TMP_Text 是 abstract，AddComponent 会抛）
        private static Type _tmpSettingsType;      // TMPro.TMP_Settings
        private static Type _tmpDefaultControlsType; // TMPro.TMP_DefaultControls
        private static Type _tmpResourcesType;     // TMP_DefaultControls.Resources（嵌套 struct，与 uGUI 同名不同型）
        private static MethodInfo _tmpCreateButton, _tmpCreateDropdown, _tmpCreateInputField;

        private static void EnsureProbed()
        {
            if (_probed) return;
            _probed = true;
            _tmpTextType = ProbeType("TMPro.TextMeshProUGUI");
            _tmpSettingsType = ProbeType("TMPro.TMP_Settings");
            _tmpDefaultControlsType = ProbeType("TMPro.TMP_DefaultControls");
            if (_tmpDefaultControlsType != null)
            {
                _tmpResourcesType = _tmpDefaultControlsType.GetNestedType("Resources");
                if (_tmpResourcesType != null)
                {
                    _tmpCreateButton = FindCreateMethod("CreateButton");
                    _tmpCreateDropdown = FindCreateMethod("CreateDropdown");
                    _tmpCreateInputField = FindCreateMethod("CreateInputField");
                }
            }
        }

        /// <summary>Type.GetType 不带程序集限定名只搜调用方程序集，必须逐个候选程序集限定探测</summary>
        private static Type ProbeType(string fullName)
        {
            var candidates = new[] { fullName + ", Unity.TextMeshPro", fullName + ", Unity.UGUI" };
            foreach (var candidate in candidates)
            {
                var t = Type.GetType(candidate);
                if (t != null) return t;
            }
            return null;
        }

        private static MethodInfo FindCreateMethod(string name)
        {
            return _tmpDefaultControlsType.GetMethod(name, new[] { _tmpResourcesType });
        }

        // ── 可用性探测 ──

        /// <summary>TMP 程序集是否在（不代表文本可渲染——Essentials 未导入时字体资产为空）</summary>
        public static bool TmpAvailable
        {
            get { EnsureProbed(); return _tmpTextType != null; }
        }

        /// <summary>路由判定：TMP 程序集在且默认字体资产非空（否则 TMP 文本不渲染，应回落 legacy）</summary>
        public static bool TmpRenderable
        {
            get
            {
                if (!TmpAvailable) return false;
                return GetDefaultFontAsset() != null;
            }
        }

        private static UnityEngine.Object GetDefaultFontAsset()
        {
            var prop = _tmpSettingsType != null ? _tmpSettingsType.GetProperty("defaultFontAsset") : null;
            return prop != null ? prop.GetValue(null) as UnityEngine.Object : null;
        }

        // ── 文本创建 ──

        /// <summary>新建文本组件：TmpRenderable 时 TMP 优先，否则 legacy Text 兜底。返回实际组件（TMP_Text 或 Text）</summary>
        public static Component AddText(GameObject go, string text)
        {
            return AddText(go, text, 14, TextAnchor.MiddleCenter, Color.white);
        }

        public static Component AddText(GameObject go, string text, int fontSize)
        {
            return AddText(go, text, fontSize, TextAnchor.MiddleCenter, Color.white);
        }

        public static Component AddText(GameObject go, string text, int fontSize, TextAnchor align, Color color)
        {
            return TmpRenderable
                ? (Component)AddTmpText(go, text, fontSize, align, color)
                : AddLegacyText(go, text, fontSize, align, color);
        }

        /// <summary>强制创建 TMP 文本（TextMeshProUGUI）。默认字体资产缺失时结构照建但不渲染——调用方自担</summary>
        public static Component AddTmpText(GameObject go, string text, int fontSize, TextAnchor align, Color color)
        {
            EnsureProbed();
            if (_tmpTextType == null)
                throw new InvalidOperationException(
                    "TextMeshPro assembly not present in this project — use AddLegacyText or AddText instead.");
            var comp = go.AddComponent(_tmpTextType);
            SetTmpProps(comp, text, fontSize, align, color);
            var font = GetDefaultFontAsset();
            if (font != null) comp.GetType().GetProperty("font").SetValue(comp, font);
            return comp;
        }

        /// <summary>强制创建 legacy Text（显式设内置字体，防 player 上 AddComponent 后 font 为 null 不渲染）</summary>
        public static Component AddLegacyText(GameObject go, string text, int fontSize, TextAnchor align, Color color)
        {
            var t = go.AddComponent<Text>();
            t.font = GetBuiltinFont();
            t.text = text;
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = color;
            return t;
        }

        /// <summary>
        /// 取当前 Unity 版本的内置字体（2022.2+ 为 LegacyRuntime.ttf，此前为 Arial.ttf）。
        /// 不能在 2021 上先试 LegacyRuntime.ttf 再判 null 兜底——Unity 原生层在返回 null 前
        /// 会先打一条 [Assert] Failed to find LegacyRuntime.ttf，污染控制台并打挂 TestRunner。
        /// </summary>
        public static Font GetBuiltinFont()
        {
#if UNITY_2022_2_OR_NEWER
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
        }

        // ── 替换（保持设定） ──

        /// <summary>
        /// 把 legacy Text 替换为 TextMeshProUGUI，保持 text/字号/颜色/对齐/样式/换行/bestFit；
        /// RectTransform 在 GameObject 上，组件替换不影响布局。 !TmpRenderable 时显式抛错
        /// （把可见的 legacy 文本换成不渲染的 TMP 是回归，应由调用方决定放弃替换）。
        /// 仅用于"无人引用"的朴素标签（按钮/开关文本）；InputField/Dropdown 的 textComponent、
        /// captionText 等引用需整体换工厂（CreateInputField/CreateDropdown），勿逐组件替换。
        /// </summary>
        public static Component ReplaceWithTmp(Text legacy)
        {
            if (legacy == null) throw new ArgumentNullException("legacy");
            if (!TmpRenderable)
                throw new InvalidOperationException(
                    "TMP not renderable (assembly missing or TMP Essentials not imported: TMP_Settings.defaultFontAsset is null). " +
                    "Import TMP Essentials, or keep the legacy Text component.");

            var go = legacy.gameObject;
            var oldText = legacy.text;
            var oldFontSize = legacy.fontSize;
            var oldFontStyle = legacy.fontStyle;
            var oldAlign = legacy.alignment;
            var oldColor = legacy.color;
            var oldRaycastTarget = legacy.raycastTarget;
            var wasWrap = legacy.horizontalOverflow == HorizontalWrapMode.Wrap;
            var wasBestFit = legacy.resizeTextForBestFit;
            var minSize = legacy.resizeTextMinSize;
            var maxSize = legacy.resizeTextMaxSize;

            // 必须先删 legacy 再加 TMP：TextMeshProUGUI 检测到同体 legacy Text 时
            // 会自毁，AddComponent 返回 null（2026-10 实测，见 TmpUtilsTests）。
            // 设定值已在上方全部捕获，销毁后不再触碰 legacy。
            if (Application.isPlaying) UnityEngine.Object.Destroy(legacy);
            else UnityEngine.Object.DestroyImmediate(legacy);

            var tmp = go.AddComponent(_tmpTextType);
            if (tmp == null)
                throw new InvalidOperationException(
                    "AddComponent(TextMeshProUGUI) returned null on " + go.name +
                    " — TMP refused to coexist with another text component, or TMP Essentials are broken.");
            SetTmpProps(tmp, oldText, oldFontSize, oldAlign, oldColor);
            tmp.GetType().GetProperty("font").SetValue(tmp, GetDefaultFontAsset());
            TrySet(tmp, "enableWordWrapping", wasWrap);
            TrySet(tmp, "raycastTarget", oldRaycastTarget);
            if (wasBestFit)
            {
                TrySet(tmp, "enableAutoSizing", true);
                TrySet(tmp, "fontSizeMin", minSize);
                TrySet(tmp, "fontSizeMax", maxSize);
            }
            return tmp;
        }

        private static void SetTmpProps(Component tmp, string text, int fontSize, TextAnchor align, Color color)
        {
            var type = tmp.GetType();
            type.GetProperty("text").SetValue(tmp, text);
            type.GetProperty("fontSize").SetValue(tmp, (float)fontSize);
            type.GetProperty("color").SetValue(tmp, color);
            var alignmentProp = type.GetProperty("alignment");
            alignmentProp.SetValue(tmp, TmpAlignment(align, alignmentProp.PropertyType));
        }

        /// <summary>TextAnchor(0..8 行列式) → TextAlignmentOptions 位组合：行 256/512/1024 × 列 1/2/4
        /// （HorizontalAlignmentOptions.Left=1/Center=2/Right=4，如 MiddleCenter→514、UpperRight→260）</summary>
        private static object TmpAlignment(TextAnchor anchor, Type alignmentEnumType)
        {
            var a = (int)anchor;
            var colBits = a % 3 == 0 ? 1 : a % 3 == 1 ? 2 : 4;
            return Enum.ToObject(alignmentEnumType, 256 * (a / 3 + 1) + colBits);
        }

        /// <summary>属性名在不同 TMP 版本可能缺席/更名——缺席即跳过，不视为错误</summary>
        private static void TrySet(Component comp, string name, object value)
        {
            var prop = comp.GetType().GetProperty(name);
            if (prop != null) prop.SetValue(comp, value);
        }

        // ── 复合控件工厂路由 ──
        // Dropdown/InputField/Button 的内部文本（captionText/textComponent/Label）由工厂接线，
        // "TMP 化"必须整体换工厂而非逐组件替换。TMP 不可渲染时回落 uGUI DefaultControls
        //（Unity 2022.3.62+ 的 legacy 工厂产物名为 "Button (Legacy)" 等）。

        /// <summary>TMP 可渲染走 TMP_DefaultControls（与新版菜单默认按钮一致），否则 uGUI DefaultControls</summary>
        public static GameObject CreateButton(DefaultControls.Resources res)
        {
            EnsureProbed();
            if (_tmpCreateButton == null) return DefaultControls.CreateButton(res);
            return (GameObject)_tmpCreateButton.Invoke(null, new[] { BuildTmpResources(res) });
        }

        public static GameObject CreateDropdown(DefaultControls.Resources res)
        {
            EnsureProbed();
            if (_tmpCreateDropdown == null) return DefaultControls.CreateDropdown(res);
            return (GameObject)_tmpCreateDropdown.Invoke(null, new[] { BuildTmpResources(res) });
        }

        public static GameObject CreateInputField(DefaultControls.Resources res)
        {
            EnsureProbed();
            if (_tmpCreateInputField == null) return DefaultControls.CreateInputField(res);
            return (GameObject)_tmpCreateInputField.Invoke(null, new[] { BuildTmpResources(res) });
        }

        /// <summary>uGUI Resources → TMP_DefaultControls.Resources：字段同名不同型（嵌套 struct），逐字段复制</summary>
        private static object BuildTmpResources(DefaultControls.Resources res)
        {
            var boxed = Activator.CreateInstance(_tmpResourcesType);
            var srcType = typeof(DefaultControls.Resources);
            foreach (var dst in _tmpResourcesType.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var src = srcType.GetField(dst.Name, BindingFlags.Public | BindingFlags.Instance);
                if (src != null) dst.SetValue(boxed, src.GetValue(res));
            }
            return boxed;
        }
    }
}
