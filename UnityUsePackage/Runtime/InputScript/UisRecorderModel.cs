#nullable enable
using System;
using System.Text;
using UnityEngine;

namespace UnityUse.InputScript
{
    /// <summary>
    /// 帧粒度输入采样（全量状态）。捕获层（Injection，Input System）产生，归纳层
    /// （UisRecorderCompiler，纯逻辑）消费——不含 Input System 类型，headless 单测直接合成。
    /// 变迁（按下/抬起/滚轮）由归纳器比对相邻采样推导，不由捕获层判断。
    /// </summary>
    public sealed class UisSample
    {
        public int Frame;               // 录制开始后的帧号
        public double TimeMs;           // 净录制时钟（暂停窗口扣除）
        public Vector2 MousePos;        // 指针屏幕坐标（左下原点）
        public bool Lmb, Rmb, Mmb;      // 按钮全量状态
        public float ScrollY;           // 本帧滚轮 delta（120/刻度，Windows 惯例）
        public string[] PressedKeys = Array.Empty<string>();   // 当前按住的 Key 名（全量）
        /// <summary>焦点输入框的场景路径（非输入框/无焦点为 null）——type 归纳依据。</summary>
        public string? FocusedField;
        /// <summary>指针处射线顶部的场景路径（无命中为 null）——目标归纳依据。</summary>
        public string? HoverPath;
    }

    /// <summary>归纳设置（"整洁 vs 保真"旋钮；面板可调，默认值即设计值）。</summary>
    [Serializable]
    public sealed class UisGeneralizationSettings
    {
        /// <summary>down/up 位移小于此值算 click，超出算 drag（像素）。</summary>
        public float ClickMaxDriftPx = 10f;
        /// <summary>按键短于此值 tap，否则 hold（毫秒）。</summary>
        public float TapHoldThresholdMs = 300f;
        /// <summary>动作间隙小于此值忽略（隐式隔帧吸收），超出记 wait（毫秒）。</summary>
        public float WaitThresholdMs = 200f;
        /// <summary>wait 生成的单位：false=ms（默认），true=帧。</summary>
        public bool WaitUnitFrames;
        /// <summary>是否记录 move 动作（默认关：click/drag 已隐含移动；hover 测试工作流开启）。</summary>
        public bool RecordMouseMoves;
        /// <summary>指针在新目标上停留多久才产出 move（毫秒，开 moves 时生效）。</summary>
        public float MoveSettleMs = 400f;
    }

    /// <summary>录制元信息（起始时刻采集，生成脚本头；键值格式为将来 # 指令预留）。</summary>
    public sealed class UisRecorderContext
    {
        public string RecordedAt = "";
        public string Scene = "";
        public string Viewport = "";
        public string Module = "none";
        public int Frames;
        public double NetDurationMs;

        public string[] HeaderLines()
        {
            var seconds = NetDurationMs / 1000.0;
            return new[]
            {
                $"// ── recorded {RecordedAt} ──",
                $"// scene: {Scene} | viewport: {Viewport} | module: {Module} | " +
                $"frames: {Frames} (~{seconds:F1}s)"
            };
        }
    }

    /// <summary>目标/路径格式化（归纳输出用）：无路径出坐标，含非常规字符出引号路径。</summary>
    public static class UisPathFormat
    {
        /// <summary>目标文本：路径优先（需要时引号），否则坐标。</summary>
        public static string Target(string? path, Vector2 pos)
        {
            if (!string.IsNullOrEmpty(path))
                return Path(path!);
            return $"{pos.x:F0},{pos.y:F0}";
        }

        /// <summary>路径文本：含空格等非常规字符时用引号形态（list_hierarchy 复制即用语义）。</summary>
        public static string Path(string path) => NeedsQuotes(path) ? $"\"{path}\"" : path;

        /// <summary>
        /// 路径段字符集之外出现任意字符即需引号。精确对齐 UIS 词法 IDENT：
        /// [a-zA-Z_] [a-zA-Z0-9_:-]*（ASCII-only，UisLexer.g4）——Unicode 字母（中文名等）
        /// 不属 IDENT，不引号则回放必炸（词法切不出一条 IDENT 路径）。
        /// </summary>
        public static bool NeedsQuotes(string path)
        {
            foreach (var seg in path.Split('/'))
            {
                if (seg.Length == 0) return true;
                for (var i = 0; i < seg.Length; i++)
                {
                    var c = seg[i];
                    var ok = i == 0
                        ? c is ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '_')
                        : c is ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or ':');
                    if (!ok) return true;
                }
            }
            return false;
        }
    }
}
