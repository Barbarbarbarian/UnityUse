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
    /// 程序集编译错误台账（D9 假绿防线，2026-10-30 评测；D9-R1 同日热修为文件持久化）。
    /// Bee 编译的测试程序集挂掉时 TestRunner 根本看不见它——run_tests 跑出 total:0 的
    /// "全绿"、scan_test 静默缺失（真实事故：AtomViz.Tests 编译失败被当测试全绿）。
    /// 更糟的复发形态：编辑器重启后 SessionState 清空、坏源码还在盘上、旧 dll 还在
    /// ScriptAssemblies，runner 加载陈旧 dll 跑旧测试——带数字的绿。因此台账落
    /// Library/UnityUse.compile-errors.json（跨域重载、跨编辑器重启，工程级缓存），
    /// 成功编译即剪枝；run_tests/scan_test 启动前查询。早截断的成功（"改坏→恢复原样"后产物与上次
    /// 成功逐字节相同，Unity 发 NotRequired 而非 Finished）由 CompileWindowLedger 代为剪枝。
    /// 陈旧条目防护：PruneStale() 剔除"既不在当前编译清单、又没有 dll"的程序集
    /// （asmdef/目录被删除的场景），由 TestCommands 在查询前调用。
    /// <para>
    /// 归因新鲜度（NU-56，2026-11-25 UnitySandbox 复现）：上游程序集编译失败时 Bee 跳过其下游，
    /// 下游没有 assemblyCompilationFinished 事件，条目不刷新——上一轮的失败曾被当成本轮失败上报
    /// （已修好的测试程序集仍被报 "failed (1 errors)" 并带陈旧错误文本，agent 被派去修错的程序集）。
    /// 现按编译轮次判定：compilationStarted 开轮，本轮收到失败事件的才是当前失败；其余条目若
    /// （经传递）依赖某个本轮失败，改判"被上游阻塞"（Status().Blocked，不进 failed 列表）；
    /// 本轮收到 NotRequired（产物与上次成功一致）且图已知、未被阻塞的，直接剪枝。
    /// 图未知一律保留原上报（fail-closed：宁可多报失败，不可漏报）。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class CompileErrorLedger
    {
        private static string DefaultStorePath =>
            Path.Combine(Directory.GetParent(Application.dataPath)!.FullName,
                "Library", "UnityUse.compile-errors.json");

        /// <summary>测试注入用：覆盖存储路径。null 时用工程默认（Library/ 下）。</summary>
        internal static string? StorePathOverride;

        private static string StorePath => StorePathOverride ?? DefaultStorePath;

        [Serializable]
        private class Entry
        {
            public int count;
            public string first = "";
            public string at = "";
            /// <summary>首错引用的源文件（工程相对路径，如 "Assets/Foo.cs"）。R1b 死锁边的剪枝依据：
            /// 删除坏文件且无其他内容变更时 Bee 空转（内容哈希驱动，mtime 骗不过）→ 永无成功编译
            /// 事件 → 台账永不剪枝 → run_tests 永久拒绝。查询时校验该文件是否还在盘上，不在即剪。
            /// 旧记录（无此字段）为 null，跳过该校验。</summary>
            public string? file;
        }

        static CompileErrorLedger()
        {
            // 子进程（AssetImportWorker / batchmode）不订阅，避免与主进程竞争
            if (UnityUse.Editor.Utils.SessionInfo.IsSubprocess()) return;

            CompilationPipeline.assemblyCompilationFinished -= Handle;
            CompilationPipeline.assemblyCompilationFinished += Handle;
            CompilationPipeline.compilationStarted -= OnCompilationStarted;
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.assemblyCompilationNotRequired -= OnNotRequired;
            CompilationPipeline.assemblyCompilationNotRequired += OnNotRequired;
        }

        // 编译轮次状态：域内存活即可——编译失败不重载域；编译成功重载时条目已被成功事件/
        // NotRequired 剪枝清空。编辑器重启后 _roundActive=false，全部条目按现状上报
        // （盘上的坏源码仍在），直到下一轮编译给出事实。
        private static bool _roundActive;
        private static readonly HashSet<string> _failedThisRound = new(StringComparer.Ordinal);
        private static readonly HashSet<string> _notRequiredThisRound = new(StringComparer.Ordinal);

        /// <summary>internal 化：测试直接驱动轮次（静态构造的订阅在 batchmode 下被守卫跳过）。</summary>
        internal static void OnCompilationStarted(object _)
        {
            _roundActive = true;
            _failedThisRound.Clear();
            _notRequiredThisRound.Clear();
        }

        internal static void OnNotRequired(string assemblyPath)
        {
            if (!CompileWindowLedger.IsEditorScriptAssemblyEvent(assemblyPath)) return;
            _notRequiredThisRound.Add(NormalizeAssemblyName(assemblyPath));
        }

        /// <summary>测试用：回到"编辑器刚启动、尚未编译"的状态。</summary>
        internal static void ResetRoundForTest()
        {
            _roundActive = false;
            _failedThisRound.Clear();
            _notRequiredThisRound.Clear();
        }

        /// <summary>本轮编译失败（编译失败）的程序集快照。</summary>
        internal sealed class FailureInfo
        {
            public string Assembly = "";
            public int Count;
            public string First = "";
            public string? File;
        }

        /// <summary>本轮未被编译的程序集——被列出的上游根因（本轮失败）阻塞。</summary>
        internal sealed class BlockedInfo
        {
            public string Assembly = "";
            public List<string> BlockedBy = new();
        }

        internal sealed class LedgerStatus
        {
            /// <summary>当前失败（含图未知/轮次未知时按现状上报的全部条目）。</summary>
            public List<FailureInfo> Failed = new();
            /// <summary>历史失败条目，本轮因上游失败被跳过——不是当前失败。</summary>
            public List<BlockedInfo> Blocked = new();
        }

        /// <summary>
        /// 台账的归因视图（先惰性清扫）。轮次未开或图不可用时 Blocked 恒空、Failed 即全部条目。
        /// </summary>
        internal static LedgerStatus Status()
        {
            PruneStale();
            var status = new LedgerStatus();
            var graph = _roundActive ? AssemblyGraphProvider.Current : null;
            foreach (var kv in Load())
            {
                var entry = kv.Value;
                var failure = new FailureInfo
                {
                    Assembly = kv.Key,
                    Count = entry?.count ?? 0,
                    First = entry?.first ?? "",
                    File = entry?.file,
                };
                if (graph == null || _failedThisRound.Contains(kv.Key) || !graph.Contains(kv.Key))
                {
                    status.Failed.Add(failure);
                    continue;
                }
                var roots = _failedThisRound
                    .Where(failed => graph.DependsTransitively(kv.Key, failed))
                    .ToList();
                if (roots.Count == 0) status.Failed.Add(failure); // 本轮未刷新且无上游失败解释：按现状上报
                else status.Blocked.Add(new BlockedInfo { Assembly = kv.Key, BlockedBy = roots });
            }
            return status;
        }

        /// <summary>该程序集是否为"本轮因上游失败被跳过"；是则给出根因列表。</summary>
        internal static bool TryGetBlocked(string assemblyName, out List<string> blockedBy)
        {
            blockedBy = new List<string>();
            foreach (var blocked in Status().Blocked)
            {
                if (blocked.Assembly != assemblyName) continue;
                blockedBy = blocked.BlockedBy;
                return true;
            }
            return false;
        }

        // internal 化：headless 直接驱动（Player 域路径过滤用例）。静态构造的订阅在
        // batchmode 下被 IsSubprocess 守卫跳过，测试不依赖它。
        internal static void Handle(string assemblyName, CompilerMessage[] messages)
        {
            // Player 脚本编译共用本事件，实参是 Player 输出目录（Temp/<out>/Foo.dll）——
            // Player defines 的编译错误（编辑器域 #if 剪掉、不存在的错误）不得进编辑器台账
            if (!CompileWindowLedger.IsEditorScriptAssemblyEvent(assemblyName)) return;
            var errors = messages?.Where(m => m.type == CompilerMessageType.Error).ToList() ?? new();
            // 事件实参是 dll 路径形态（"Library/ScriptAssemblies/Foo.dll"），台账统一存裸程序集名
            var name = NormalizeAssemblyName(assemblyName);
            if (errors.Count > 0)
                Record(name, errors.Count, Sanitize(errors[0].message), errors[0].file);
            else
                Clear(name);
        }

        internal static void Record(string assemblyName, int count, string firstMessage, string? file = null)
        {
            var store = Load();
            // 存储层统一单行化（防注入路径绕过 Handle 的 Sanitize）
            store[assemblyName] = new Entry { count = count, first = Sanitize(firstMessage), at = DateTime.Now.ToString("o"), file = file };
            Save(store);
            _failedThisRound.Add(assemblyName); // 本轮的失败事实（Status() 据此区分当前失败与历史条目）
        }

        internal static void Clear(string assemblyName)
        {
            _failedThisRound.Remove(assemblyName);
            var store = Load();
            if (!store.Remove(assemblyName)) return;
            Save(store);
        }

        public static bool TryGet(string assemblyName, out int errorCount, out string firstMessage)
        {
            errorCount = 0;
            firstMessage = "";
            if (!Load().TryGetValue(assemblyName, out var e) || e == null) return false;
            errorCount = e.count;
            firstMessage = e.first;
            return true;
        }

        public static List<string> AssembliesWithErrors() => Load().Keys.ToList();

        /// <summary>
        /// 惰性清扫，三条规则（run_tests/scan_test/裁决查询前调用）：
        /// ① 程序集被删除：既不在当前编译清单、Library/ScriptAssemblies 又没有 dll 的条目剔除
        ///   （不清扫则陈旧记录会让 scan_test 的 compile_errors 跨重启误报）；
        /// ② R1b 死锁边（2026-10-30 消费侧验收）：错误引用的源文件已从盘上删除——此时 Bee 空转
        ///   （内容哈希驱动，删文件后源集与上次成功编译一致 → 无重编译 → 无成功事件 → 永不剪枝），
        ///   台账残留导致 run_tests 永久拒绝。文件不在即剪，"删除即修复"当场生效。
        ///   旧记录（file 为 null）跳过规则②。
        /// ③ NU-56（2026-11-25）：本轮 NotRequired（产物与上次成功一致 = 当前源无错）且未被上游
        ///   失败阻塞 → 剪枝。只在轮次活跃、图已知且包含该程序集、其引用集完整时生效——否则
        ///   "未被阻塞"不可判，保留条目（防陈旧 dll 上的假绿）。失败构建里被跳过的下游也可能发
        ///   NotRequired，故必须先排除被阻塞者。
        /// </summary>
        public static void PruneStale()
        {
            var store = Load();
            if (store.Count == 0) return;
            var known = new HashSet<string>(
                CompilationPipeline.GetAssemblies().Select(a => a.name),
                StringComparer.Ordinal);
            var projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            var dllDir = Path.Combine(projectRoot, "Library", "ScriptAssemblies");
            AssemblyGraph? graph = _roundActive ? AssemblyGraphProvider.Current : null;
            var changed = false;
            foreach (var name in store.Keys.ToList())
            {
                var entry = store[name];
                // 规则②：引用文件已删除 → 剪枝（比规则①先判——文件删除是更明确的"已处理"信号）
                var entryFile = entry?.file;
                if (!string.IsNullOrEmpty(entryFile) &&
                    !File.Exists(Path.Combine(projectRoot, entryFile!)))
                {
                    store.Remove(name);
                    changed = true;
                    continue;
                }
                // 规则③：本轮已验证无错且未被阻塞 → 剪枝
                if (_roundActive && _notRequiredThisRound.Contains(name) && !_failedThisRound.Contains(name) &&
                    graph != null && graph.Contains(name) && !graph.ReferencesUnknown(name) &&
                    !_failedThisRound.Any(failed => graph.DependsTransitively(name, failed)))
                {
                    store.Remove(name);
                    changed = true;
                    continue;
                }
                if (known.Contains(name)) continue;
                if (File.Exists(Path.Combine(dllDir, name + ".dll"))) continue;
                store.Remove(name);
                changed = true;
            }
            if (changed) Save(store);
        }

        private static Dictionary<string, Entry> Load()
        {
            try
            {
                if (!File.Exists(StorePath)) return new();
                return JsonConvert.DeserializeObject<Dictionary<string, Entry>>(File.ReadAllText(StorePath))
                       ?? new();
            }
            catch
            {
                // 存储损坏按空台账起步（fail-open：防线退回 total==0 警告层，绝不因台账自身故障阻塞测试）
                return new();
            }
        }

        private static void Save(Dictionary<string, Entry> store)
        {
            try
            {
                var dir = Path.GetDirectoryName(StorePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(StorePath, JsonConvert.SerializeObject(store, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CompileErrorLedger] store write failed (defenses degrade to total==0 warning): {ex.Message}");
            }
        }

        private static string NormalizeAssemblyName(string s)
        {
            var slash = s.LastIndexOf('/');
            var file = slash >= 0 ? s[(slash + 1)..] : s;
            return file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? file[..^4] : s;
        }

        private static string Sanitize(string message) => message.Replace('\n', ' ').Replace('\r', ' ');
    }
}
