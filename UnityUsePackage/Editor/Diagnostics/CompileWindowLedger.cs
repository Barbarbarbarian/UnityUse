#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace UnityUse.Editor
{
    /// <summary>
    /// 编译窗口台账（2026-11-06 BioMed touch 死循环 + 窗口竞态；UnitySandbox 三组活体实验定案）。
    /// "dll mtime 晚于源 = 已编入"有两个反例：
    /// ① 内容相同的改动（touch / git checkout / 改坏后恢复原样）：Bee 重跑 Csc 得到逐字节相同的产物
    ///   后早截断，不跑 ILPostProcess/CopyFiles——dll 不重写、mtime 永不前进；Unity 也只对"已复制或
    ///   失败"的程序集发 assemblyCompilationFinished，其余发 assemblyCompilationNotRequired。旧判据
    ///   因此永久 stale（refresh 每次 post_reload_stale），错误台账在"恢复原样"后永不剪枝。
    /// ② 编译进行中落盘的编辑：Csc 已读旧内容，dll 写入晚于编辑 → 旧判据判 up_to_date，实际不含。
    ///   Bee 存编译前签名，下一次构建自愈——但这之间所有裁决都在撒谎。
    /// 修法：截止线 = 产出/验证当前 dll 那次构建的 compilationStarted 时刻（Unity 在
    /// BeeDriver.BuildAsync 返回后同步触发，早于 Bee 进程读任何源文件）。源 mtime ≤ 截止线即已编入；
    /// 落在 (起点, 终点] 为 raced（编译进行中被改动）。记录与 dll mtime 绑定校验：dll 被未观察到的
    /// 编译改写过就回退旧判据——最坏情况退化为改前行为，绝不更差。
    /// 存 Library/UnityUse.compile-windows.json（同错误台账：跨域重载、跨编辑器重启）。
    /// </summary>
    [InitializeOnLoad]
    internal static class CompileWindowLedger
    {
        /// <summary>一次构建对某程序集的验证记录：窗口起止 + 提交时的 dll mtime（校验锚）。</summary>
        [Serializable]
        public sealed class WindowRecord
        {
            public DateTime start;
            public DateTime end;
            public DateTime dll;
        }

        public enum SourceFreshness
        {
            Compiled,
            Raced,
            Stale,
        }

        private static string DefaultStorePath =>
            Path.Combine(Directory.GetParent(Application.dataPath)!.FullName,
                "Library", "UnityUse.compile-windows.json");

        /// <summary>测试注入用：覆盖存储路径。null 时用工程默认（Library/ 下）。</summary>
        internal static string? StorePathOverride;

        private static string StorePath => StorePathOverride ?? DefaultStorePath;

        // 单次构建的回调汇总（同一域内 compilationStarted → 逐程序集回调 → compilationFinished；
        // 重载发生在 compilationFinished 之后，静态字段足够）
        private static DateTime? _windowStartUtc;
        private static readonly List<string> _finishedOk = new();
        private static readonly List<string> _notRequired = new();
        private static bool _buildFailed;

        static CompileWindowLedger()
        {
            if (UnityUse.Editor.Utils.SessionInfo.IsSubprocess()) return;

            CompilationPipeline.compilationStarted -= OnCompilationStarted;
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyFinished;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyFinished;
#if UNITY_2022_1_OR_NEWER
            // 2022.1+ 事件（Bee early-cut 信号）；2021 上剪枝标记为空，窗口裁决回退完成事件
            CompilationPipeline.assemblyCompilationNotRequired -= OnAssemblyNotRequired;
            CompilationPipeline.assemblyCompilationNotRequired += OnAssemblyNotRequired;
#endif
            CompilationPipeline.compilationFinished -= OnCompilationFinished;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
        }

        /// <summary>
        /// 截止线：记录有效（dll 自记录以来未被改写）用窗口起点，否则回退 dll mtime（旧判据）。
        /// </summary>
        internal static DateTime Cutoff(WindowRecord? record, DateTime dllMtimeUtc) =>
            IsValid(record, dllMtimeUtc) ? record!.start : dllMtimeUtc;

        internal static bool IsValid(WindowRecord? record, DateTime dllMtimeUtc) =>
            record != null && record.dll == dllMtimeUtc;

        /// <summary>单个源文件相对其程序集 dll 的新鲜度（纯函数，headless 时间线单测锁定）。</summary>
        internal static SourceFreshness Classify(DateTime sourceMtimeUtc, WindowRecord? record, DateTime dllMtimeUtc)
        {
            if (!IsValid(record, dllMtimeUtc))
                return sourceMtimeUtc > dllMtimeUtc ? SourceFreshness.Stale : SourceFreshness.Compiled;
            if (sourceMtimeUtc <= record!.start) return SourceFreshness.Compiled;
            return sourceMtimeUtc <= record.end ? SourceFreshness.Raced : SourceFreshness.Stale;
        }

        /// <summary>
        /// 一次构建的回调汇总并入台账。Finished 无错 → 新窗口（已重编并复制）；NotRequired → 仅当整次
        /// 构建无失败时记（失败构建里的 NotRequired 可能是"上游失败、本节点被跳过"，不是验证）；
        /// 有错或未覆盖的程序集保留旧记录（其 dll 未被改写，旧窗口仍正确描述其内容）。
        /// </summary>
        internal static void Merge(
            Dictionary<string, WindowRecord> store,
            DateTime windowStartUtc,
            DateTime windowEndUtc,
            IEnumerable<string> finishedOk,
            IEnumerable<string> notRequired,
            bool buildFailed,
            Func<string, DateTime?> dllMtimeUtc)
        {
            var verified = buildFailed ? finishedOk : finishedOk.Concat(notRequired);
            foreach (var name in verified)
            {
                var dll = dllMtimeUtc(name);
                if (dll == null) continue;
                store[name] = new WindowRecord { start = windowStartUtc, end = windowEndUtc, dll = dll.Value };
            }
        }

        /// <summary>全部记录（键为程序集名）。查询方一次加载、逐文件分类。</summary>
        internal static Dictionary<string, WindowRecord> LoadAll() => Load();

        /// <summary>
        /// 是否编辑器域编译事件：实参路径在 Library/ScriptAssemblies/ 下。Player 脚本编译
        /// （PlayerBuildInterface/BuildPlayer，2026-11-10 UnitySandbox 实证）与编辑器编译共用
        /// CompilationPipeline 事件，但实参是 Player 输出目录（"Temp/&lt;out&gt;/Foo.dll"）且
        /// isCompiling 同样为 true——域只能靠路径判别。Player 构建的 NotRequired 没有"当前源
        /// 已编入产物"的含义（Editor-only 程序集在 Player 构建里必然 NotRequired），记进窗口
        /// 会隐藏未编译的编辑（假 up_to_date → run_tests 假绿）；Player defines 的编译错误
        /// （编辑器域 #if 剪掉、根本不存在的错误）记进错误台账会让 refresh 误报 compile_failed。
        /// </summary>
        internal static bool IsEditorScriptAssemblyEvent(string? assemblyPath) =>
            !string.IsNullOrEmpty(assemblyPath) &&
            assemblyPath!.Replace('\\', '/').StartsWith("Library/ScriptAssemblies/", StringComparison.OrdinalIgnoreCase);

        internal static void OnCompilationStarted(object _)
        {
            _windowStartUtc = DateTime.UtcNow;
            _finishedOk.Clear();
            _notRequired.Clear();
            _buildFailed = false;
        }

        // 事件处理方法 internal 化：headless 时间线测试直接驱动事件序列（静态构造的订阅
        // 在 batchmode 下被 IsSubprocess 守卫跳过）
        internal static void OnAssemblyFinished(string assemblyPath, CompilerMessage[] messages)
        {
            if (_windowStartUtc == null) return;
            if (!IsEditorScriptAssemblyEvent(assemblyPath)) return;
            var hasErrors = messages != null && messages.Any(m => m.type == CompilerMessageType.Error);
            if (hasErrors) _buildFailed = true;
            else _finishedOk.Add(NormalizeAssemblyName(assemblyPath));
        }

        internal static void OnAssemblyNotRequired(string assemblyPath)
        {
            if (_windowStartUtc == null) return;
            if (!IsEditorScriptAssemblyEvent(assemblyPath)) return;
            _notRequired.Add(NormalizeAssemblyName(assemblyPath));
        }

        internal static void OnCompilationFinished(object _)
        {
            if (_windowStartUtc == null) return;
            var start = _windowStartUtc.Value;
            _windowStartUtc = null;
            try
            {
                ApplyBuild(start, DateTime.UtcNow, _finishedOk, _notRequired, _buildFailed, DllMtimeUtc);
            }
            catch (Exception ex)
            {
                // fail-open：台账缺席时裁决回退 dll mtime 旧判据
                Debug.LogWarning($"[UnityUse] compile window ledger update failed (freshness falls back to dll mtime): {ex.Message}");
            }
            finally
            {
                _finishedOk.Clear();
                _notRequired.Clear();
            }
        }

        /// <summary>一次构建的结果落盘：窗口记录并入台账 + 错误台账的早截断剪枝（测试经此注入时间线）。</summary>
        internal static void ApplyBuild(
            DateTime windowStartUtc,
            DateTime windowEndUtc,
            IReadOnlyCollection<string> finishedOk,
            IReadOnlyCollection<string> notRequired,
            bool buildFailed,
            Func<string, DateTime?> dllMtimeUtc)
        {
            var store = Load();
            Merge(store, windowStartUtc, windowEndUtc, finishedOk, notRequired, buildFailed, dllMtimeUtc);
            Save(store);

            // 成功构建里的 NotRequired = 该程序集当前源无编译错误（失败节点每次构建必重跑）。
            // 错误台账只认 Finished 剪枝，"改坏→恢复原样"后产物与上次成功逐字节相同、走
            // NotRequired，台账永不剪枝 → run_tests 永久拒绝（2026-11-06 实验 C 复现）。
            if (buildFailed) return;
            var withErrors = new HashSet<string>(CompileErrorLedger.AssembliesWithErrors(), StringComparer.Ordinal);
            foreach (var name in notRequired.Where(withErrors.Contains))
                CompileErrorLedger.Clear(name);
        }

        private static DateTime? DllMtimeUtc(string assemblyName)
        {
            var dll = Path.Combine(Directory.GetParent(Application.dataPath)!.FullName,
                "Library", "ScriptAssemblies", assemblyName + ".dll");
            return File.Exists(dll) ? File.GetLastWriteTimeUtc(dll) : null;
        }

        private static Dictionary<string, WindowRecord> Load()
        {
            try
            {
                if (!File.Exists(StorePath)) return new();
                return JsonConvert.DeserializeObject<Dictionary<string, WindowRecord>>(File.ReadAllText(StorePath))
                       ?? new();
            }
            catch
            {
                // 存储损坏按空台账起步（fail-open：全部回退 dll mtime 旧判据）
                return new();
            }
        }

        internal static void Save(Dictionary<string, WindowRecord> store)
        {
            var dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(StorePath, JsonConvert.SerializeObject(store, Formatting.Indented));
        }

        /// <summary>
        /// 事件实参是 dll 路径形态（"Library/ScriptAssemblies/Foo.dll"），两个台账统一存裸程序集名。
        /// 两种台账共用这一份（原先各写一份，而错误台账那份只认 '/'：<see cref="IsEditorScriptAssemblyEvent"/>
        /// 已按 '/' 归一化放行反斜杠路径，随后的剥目录却失效，整条路径被当成程序集名入账——
        /// 与按裸名查询/剪枝的 PruneStale、Status 全部对不上，留下一条匹配不上的幽灵条目）。
        /// 两种分隔符都剥；无 .dll 后缀时同样返回已剥目录的文件名。
        /// </summary>
        internal static string NormalizeAssemblyName(string s)
        {
            var slash = s.LastIndexOfAny(new[] { '/', '\\' });
            var file = slash >= 0 ? s[(slash + 1)..] : s;
            return file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
        }
    }
}
